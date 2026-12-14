using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** THE LOCAL SURFACE RADIUS, PER POINT. INTERPOLATED, NOT SNAPPED. ***
    ///
    /// The gate this replaced took ONE GetClosestSurfacePointGlobal at the centre of a 192 m
    /// region and used that single radius for three decisions: sky, depth limit, and -- worst --
    /// the depth every segment in the box sits at, which is what the seal uses to decide whether
    /// a passage may break the surface. One value for a 192 m box is wrong by however much the
    /// ground moves across 192 m, which on a hillside is more than the 50 m seal itself.
    ///
    /// *** AND THEN THIS FILE MADE THE SAME MISTAKE AT 64 m INSTEAD OF 192 m. ***
    ///
    /// The first version of this class cached on a 64 m lattice and returned THE CELL'S OWN
    /// CENTRE VALUE for every point in the cell. That is a piecewise-constant surface: a
    /// staircase. Measured (2026-10-09, 60,000 points, offline harness, on a surface deliberately
    /// SMOOTHER than EarthLike, so these are floors and not estimates):
    ///
    ///     error against the real surface      snapped  p50 1.88  p90 5.70  max 23.70 m
    ///                                       trilinear  p50 0.76  p90 1.96  max  6.71 m
    ///     JUMP between two points 1 m apart    snapped  p99 4.38  max 29.20 m
    ///                                       trilinear  p99 0.32  max  0.52 m
    ///
    /// A 29 m discontinuity in `depth`, against a 50 m seal, across an invisible grid line. That
    /// is not a tuning error, it is two different caves meeting at a cell boundary: the seal
    /// opens on one side and closes on the other, so a passage rising to daylight is cut off by a
    /// wall of rock that follows the LATTICE instead of the ground. Owner, 2026-10-09:
    /// *"cave mouths do not connect to the ground"*.
    ///
    /// It also put the finder's markers in the air. `CaveFinder` builds its surface point as
    /// `dir * Radius(q)`, so a snapped radius places the GPS at the altitude of a point up to
    /// half a cell diagonal away -- floating above the hillside, or buried inside it. Owner:
    /// *"the command is useless if the gps leads to nothing"*.
    ///
    /// *** THE ANSWER WAS ALREADY IN THIS CODEBASE. ***
    /// `CaveSampler.SurfaceAt` -- the plugin's own, the thing that worked -- reads the SAME 64 m
    /// lattice and TRILINEARLY INTERPOLATES eight corners, and its cache drops the OLDEST entry
    /// with a comment explaining why wiping the whole map is wrong. This class snapped, and wiped.
    /// Both are now the plugin's way. Nothing here is invented; it is the shape that shipped.
    ///
    /// Two further corrections that came with it, both measured rather than assumed:
    ///
    ///   * THE PROBE NOW STARTS OUTSIDE THE TERRAIN, at MaximumRadius. It used to start at
    ///     AverageRadius, which on an EarthLike is 3,900 m BELOW a peak -- and
    ///     GetClosestSurfacePointGlobal from inside a mountain returns the nearest point on the
    ///     surface, which can be sideways on a cliff face rather than straight up.
    ///
    ///   * A CORNER THAT CANNOT BE ANSWERED POISONS THE WHOLE CELL, so it is not blended. The
    ///     0-means-do-not-carve contract is preserved: if any corner is 0, the answer is 0.
    ///     Blending a zero into a radius would invent a surface 60 km out of place.
    ///
    /// `Interpolate` keeps the old behaviour reachable without a rebuild, per the standing rule
    /// that a changed path leaves the previous one beside it.
    /// </summary>
    public class SurfaceGrid
    {
        public const float Spacing = 64f;
        public const int   MaxEntries = 8192;

        /// <summary>False restores the pre-2026-10-09 snapped read. Kept as the fallback only.</summary>
        public static bool Interpolate = true;

        readonly MyPlanet _planet;
        readonly Vector3D _centre;
        readonly float _probeR;      // where the probe is fired from: outside every peak
        readonly float _latticeR;    // the sphere the 64 m lattice lives on, so Spacing means 64 m AT THE GROUND
        Dictionary<long, float> _cache;
        long[] _order;
        int _head, _count;
        public long Queries, Misses;

        public SurfaceGrid(MyPlanet planet)
        {
            _planet = planet;
            _centre = planet.PositionComp.GetPosition();
            // Outside every peak, so the closest surface point is the radial one.
            //
            // AverageRadius AND NOT MaximumRadius, deliberately. MaximumRadius would say exactly
            // what this needs, but the member-level whitelist cannot be settled offline: neither
            // `MaximumRadius` nor `AverageRadius` appears anywhere in probekit's whitelist, and
            // `AverageRadius` is proven to work because the shipped build is using it right now.
            // So that search cannot distinguish them and is not evidence either way, and a
            // property that fails the in-game whitelist is a compile failure, not a fallback.
            // 1.25 clears any HillParams SE generates (EarthLike's Max is 0.12), and probing from
            // further out costs nothing -- the call projects down the radial either way.
            float av = 0f;
            try { av = (float)planet.AverageRadius; } catch { av = 0f; }
            _latticeR = av;
            _probeR = av * 1.25f;
        }

        // ================= WHAT KIND OF AREA IS THIS? =================

        Dictionary<long, byte> _zone;       // lattice cell -> (byte)CaveClimate.Zone
        long[] _zOrder; int _zHead, _zCount;
        MyStorageData _zData;
        public long ZoneQueries, ZoneMisses, ZoneFromGround, ZoneFromLatitude;

        /// <summary>
        /// *** THE CLIMATE OF THE GROUND OVERHEAD, ON THE SAME LATTICE AS THE RADIUS. ***
        ///
        /// Owner, 2026-10-10: *"painting grass isnt realistic in a snowy area"*.
        ///
        /// The honest source for "what kind of area is this" is the material the game has
        /// ALREADY PAINTED on the surface above -- not a re-implementation of Keen's 217
        /// height/latitude/slope rules, which would be a second copy of someone else's table and
        /// would be wrong for every non-vanilla planet, including the owner's own
        /// ProceduralSystems generators and a friend's hand-tuned worlds that shipped.
        ///
        /// ONE VOXEL READ PER 64 m LATTICE CELL, cached and never revised. The read walks a
        /// short radial column just under the surface and takes the TOPMOST SOLID voxel, which
        /// skips a mouth that has already been carved there -- otherwise the answer could come
        /// from our own paint instead of the ground, and the system would be reading its own
        /// output back in.
        ///
        /// When the ground cannot answer -- no storage, a modded material that is not in the
        /// known list, nothing solid in the column -- it falls through to the measured latitude
        /// band rather than to grass. Falling back to grass is the bug.
        /// </summary>
        public CaveClimate.Zone ZoneAt(Vector3 rel)
        {
            float r = rel.Length();
            if (r < 1f) return CaveClimate.Zone.Unknown;
            ZoneQueries++;
            if (_zone == null) _zone = new Dictionary<long, byte>();

            // Same projection as the radius read, so the two agree about which cell a point is
            // in. The class is CATEGORICAL, so it SNAPS to its cell -- the rule about caches
            // having to interpolate is about continuous quantities, and a material is not one.
            Vector3 onSphere = rel * (_latticeR / r);
            int ix = (int)Math.Floor(onSphere.X / Spacing);
            int iy = (int)Math.Floor(onSphere.Y / Spacing);
            int iz = (int)Math.Floor(onSphere.Z / Spacing);
            long k = Key(ix, iy, iz);
            byte got;
            if (_zone.TryGetValue(k, out got)) return (CaveClimate.Zone)got;
            ZoneMisses++;

            // *** PROBE THE CELL'S OWN CENTRE, NOT THE POINT THAT ASKED. ***
            // Keyed per cell either way, but probing the asking point makes the answer depend on
            // which voxel inside the cave happened to ask first, so a reload could classify the
            // cell differently and repaint the cave. One fixed direction per cell is
            // deterministic, and it is also the direction LEAST likely to sit inside a mouth
            // that has already been carved -- which is the other way this could read our own
            // paint back in instead of the ground.
            var centreDir = new Vector3((ix + 0.5f) * Spacing, (iy + 0.5f) * Spacing, (iz + 0.5f) * Spacing);
            float cdl = centreDir.Length();
            var probeAt = cdl > 1f ? centreDir * (_latticeR / cdl) : rel;

            var z = ReadGroundZone(ref probeAt, probeAt.Length());
            if (z == CaveClimate.Zone.Unknown)
            {
                float sr = Radius(probeAt);
                z = CaveClimate.FromLatitude(ref probeAt, sr > 0f ? sr : _latticeR, _latticeR);
                ZoneFromLatitude++;
            }
            else ZoneFromGround++;

            RememberZone(k, (byte)z);
            return z;
        }

        void RememberZone(long key, byte v)
        {
            if (_zOrder == null) _zOrder = new long[MaxEntries];
            if (_zCount >= MaxEntries)
            {
                _zone.Remove(_zOrder[_zHead]);
                _zOrder[_zHead] = key;
                _zHead = (_zHead + 1) % MaxEntries;
            }
            else { _zOrder[_zCount] = key; _zCount++; }
            _zone[key] = v;
        }

        /// <summary>
        /// The topmost solid voxel in a short radial column under the surface, as a climate zone.
        /// `Unknown` if the column cannot be read or holds nothing we recognise.
        /// </summary>
        CaveClimate.Zone ReadGroundZone(ref Vector3 rel, float r)
        {
            if (!CaveClimate.TableReady) return CaveClimate.Zone.Unknown;
            float sr = Radius(rel);
            if (sr <= 0f) return CaveClimate.Zone.Unknown;

            var vb = _planet as IMyVoxelBase;
            if (vb == null) return CaveClimate.Zone.Unknown;
            var st = vb.Storage;
            if (st == null) return CaveClimate.Zone.Unknown;

            Vector3 up = rel / r;
            // Four metres of column, starting one metre down. Keen's own top layer is 5 m deep,
            // so this stays inside the layer that decides what the ground LOOKS like rather than
            // dropping into the band underneath it.
            Vector3D top = _centre + (Vector3D)(up * (sr - 1f));
            Vector3D bot = _centre + (Vector3D)(up * (sr - 4f));
            Vector3D oA = top - vb.PositionLeftBottomCorner;
            Vector3D oB = bot - vb.PositionLeftBottomCorner;

            var a = new Vector3I((int)Math.Floor(oA.X), (int)Math.Floor(oA.Y), (int)Math.Floor(oA.Z));
            var b = new Vector3I((int)Math.Floor(oB.X), (int)Math.Floor(oB.Y), (int)Math.Floor(oB.Z));
            var min = Vector3I.Min(a, b);
            var max = Vector3I.Max(a, b);
            var size = st.Size;
            if (min.X < 0 || min.Y < 0 || min.Z < 0) return CaveClimate.Zone.Unknown;
            if (max.X >= size.X || max.Y >= size.Y || max.Z >= size.Z) return CaveClimate.Zone.Unknown;

            try
            {
                if (_zData == null) _zData = new MyStorageData();
                var dim = max - min + Vector3I.One;
                _zData.Resize(dim);
                st.ReadRange(_zData, MyStorageDataTypeFlags.ContentAndMaterial, 0, min, max);

                // Walk DOWN the radial and take the first solid voxel. Stepping the line rather
                // than scanning the box matters: the box corners can sit in a neighbouring
                // cliff, and the question is about the ground directly overhead.
                for (int step = 0; step <= 12; step++)
                {
                    float d = 1f + step * 0.25f;
                    if (d > 4f) break;
                    Vector3D p = _centre + (Vector3D)(up * (sr - d)) - vb.PositionLeftBottomCorner;
                    var v = new Vector3I((int)Math.Floor(p.X), (int)Math.Floor(p.Y), (int)Math.Floor(p.Z)) - min;
                    if (v.X < 0 || v.Y < 0 || v.Z < 0) continue;
                    if (v.X >= dim.X || v.Y >= dim.Y || v.Z >= dim.Z) continue;
                    int idx = _zData.ComputeLinear(ref v);
                    // *** THE RENDERER'S OWN THRESHOLD, NOT ZERO. *** 0x7F is where the mesher
                    // puts the isosurface, so "solid" has to mean at or above it; a voxel at
                    // content 40 is air you can walk through and its material is meaningless.
                    if (_zData.Content(idx) < 0x7F) continue;
                    var z = CaveClimate.ZoneOfByte(_zData.Material(idx));
                    if (z != CaveClimate.Zone.Unknown) return z;
                }
            }
            catch { return CaveClimate.Zone.Unknown; }
            return CaveClimate.Zone.Unknown;
        }

        public string ZoneReport()
        {
            return "climate: " + ZoneQueries + " asked, " + ZoneMisses + " read, "
                 + ZoneFromGround + " from the ground, " + ZoneFromLatitude + " from latitude";
        }

        static long Key(int x, int y, int z)
        {
            // Mask each index before widening: a negative component sign-extends and floods the
            // field above it, which silently collides half the planet with the other half.
            return ((long)(uint)(x & 0x1FFFFF) << 42)
                 | ((long)(uint)(y & 0x1FFFFF) << 21)
                 |  (long)(uint)(z & 0x1FFFFF);
        }

        /// <summary>Keep a corner, dropping the OLDEST when full -- never wiping the lot. A wipe
        /// re-queries the planet for corners computed moments ago, and one `/caverns find 8000`
        /// sweep covers about 62,500 cells against a cap of 8,192, so the wipe fired repeatedly:
        /// 59,899 misses were recorded in a single sweep in the owner's 2026-10-09 session.</summary>
        void Remember(long key, float v)
        {
            if (_order == null) _order = new long[MaxEntries];
            if (_count >= MaxEntries)
            {
                _cache.Remove(_order[_head]);
                _order[_head] = key;
                _head = (_head + 1) % MaxEntries;
            }
            else { _order[_count] = key; _count++; }
            _cache[key] = v;
        }

        /// <summary>The surface radius at one lattice corner, cached.</summary>
        float Corner(int ix, int iy, int iz)
        {
            long k = Key(ix, iy, iz);
            float got;
            if (_cache.TryGetValue(k, out got)) return got;
            Misses++;

            var at = new Vector3(ix * Spacing, iy * Spacing, iz * Spacing);   // a lattice point; only its DIRECTION is used
            float al = at.Length();
            float res = 0f;
            // al < 1 is the lattice point AT THE PLANET CENTRE. It has no direction, so there is
            // no surface along it; answering 0 makes the whole cell decline rather than return a
            // NaN that every "cannot answer" guard would wave through.
            bool failed = false;
            if (al >= 1f && _probeR > 1f)
            {
                Vector3D probe = _centre + (Vector3D)(at / al * _probeR);
                try
                {
                    Vector3D surf = _planet.GetClosestSurfacePointGlobal(probe);
                    res = (float)(surf - _centre).Length();
                    if (!(res > 0f)) failed = true;     // also catches NaN: `NaN > 0` is false
                }
                catch { res = 0f; failed = true; Throws++; }
            }

            // *** A FAILURE IS NOT A MEASUREMENT, SO IT DOES NOT GO IN THE CACHE. ***
            //
            // `catch { res = 0f; }` followed by an unconditional `Remember` meant one exception
            // from `GetClosestSurfacePointGlobal` -- a planet mid-load, a transient -- was
            // written into the lattice as a real answer of zero and returned for every later
            // query along that direction until the cache evicted it. Zero is the contract's
            // "cannot answer", so every caller then treated that direction as un-carvable: a
            // permanently sky-classified region, from one bad call.
            //
            // The ONE zero worth keeping is the lattice point at the planet centre, which has no
            // direction and genuinely has no surface along it, for ever. That is the
            // `al < 1f` case and it is cached on purpose.
            if (failed) { Failures++; return 0f; }
            Remember(k, res);
            return res;
        }

        /// <summary>
        /// Surface radius along the direction of `rel` (planet-relative metres). 0 if the planet
        /// cannot answer, which callers must treat as "do not carve here" rather than as depth 0.
        /// </summary>
        /// <summary>Surface queries that threw, and queries that could not be answered. Both are
        /// now uncached, so these counts are the honest retry load rather than a one-off.</summary>
        public long Throws, Failures;

        /// <summary>
        /// *** A FROZEN SURFACE, SO THE CAVE FIELD CAN BE EVALUATED OFF THE GAME THREAD. ***
        ///
        /// `Radius` is the one engine call hiding inside the cave field: `CaveSampler.Density`
        /// asks it for the local surface radius, it answers from a 64 m lattice cache, and a miss
        /// goes to `GetClosestSurfacePointGlobal`. That single dependency is what pins 387,584
        /// field evaluations per region to the game thread, at `VoxelCarve.BudgetMs = 6.0` of a
        /// 16.7 ms frame -- a 36% duty cycle on one core, measured in the owner's own log at
        /// **16.1 seconds per 192 m region** across seven world loads.
        ///
        /// A region is 192 m and the lattice is 64 m, so a region only ever touches a handful of
        /// lattice corners. Snapshot them on the game thread and the field becomes PURE.
        ///
        /// *** IT IS THE SAME ARITHMETIC, NOT A SECOND COPY OF IT. *** `At` below is `Radius`
        /// line for line -- the same projection to `_latticeR`, the same `Spacing` division, the
        /// same poisoned-corner rule, the same `CaveNoise.Lerp3` -- with the dictionary lookup
        /// replaced by an array read of the very values that dictionary would have returned. Two
        /// implementations of an interpolation are two answers to one question, and this project
        /// has paid for that mistake once already today.
        ///
        /// *** IT FAILS SAFE OUTSIDE ITS BOX. *** `At` answers 0f for any direction the snapshot
        /// does not cover, and 0f is already this class's "cannot answer": `VoxelCarve` declines
        /// to carve on it. A worker handed a short table therefore carves nothing, rather than
        /// carving against a surface 60 km out of place.
        /// </summary>
        public sealed class Frozen
        {
            readonly float _latticeR;
            readonly Vector3I _min, _dim;
            readonly float[] _s;
            public int Corners { get { return _s.Length; } }
            public Vector3I Min { get { return _min; } }
            public Vector3I Dim { get { return _dim; } }

            public Frozen(float latticeR, Vector3I min, Vector3I dim, float[] corners)
            { _latticeR = latticeR; _min = min; _dim = dim; _s = corners; }

            float C(int ix, int iy, int iz)
            {
                int x = ix - _min.X, y = iy - _min.Y, z = iz - _min.Z;
                if (x < 0 || y < 0 || z < 0 || x >= _dim.X || y >= _dim.Y || z >= _dim.Z) return 0f;
                return _s[(z * _dim.Y + y) * _dim.X + x];
            }

            /// <summary>The surface radius in this direction, from the snapshot. 0f = cannot answer.</summary>
            public float At(Vector3 rel)
            {
                float r = rel.Length();
                if (r < 1f) return 0f;
                if (_latticeR <= 1f) return 0f;
                Vector3 onSphere = (rel / r) * _latticeR;

                float gx = onSphere.X / Spacing, gy = onSphere.Y / Spacing, gz = onSphere.Z / Spacing;
                int cx = (int)Math.Floor(gx), cy = (int)Math.Floor(gy), cz = (int)Math.Floor(gz);

                if (!Interpolate) return C(cx, cy, cz);

                float s000 = C(cx,     cy,     cz    );
                float s100 = C(cx + 1, cy,     cz    );
                float s010 = C(cx,     cy + 1, cz    );
                float s110 = C(cx + 1, cy + 1, cz    );
                float s001 = C(cx,     cy,     cz + 1);
                float s101 = C(cx + 1, cy,     cz + 1);
                float s011 = C(cx,     cy + 1, cz + 1);
                float s111 = C(cx + 1, cy + 1, cz + 1);

                if (s000 <= 0f || s100 <= 0f || s010 <= 0f || s110 <= 0f ||
                    s001 <= 0f || s101 <= 0f || s011 <= 0f || s111 <= 0f) return 0f;

                return CaveNoise.Lerp3(s000, s100, s010, s110, s001, s101, s011, s111,
                                       gx - cx, gy - cy, gz - cz);
            }
        }

        /// <summary>
        /// Snapshot every lattice corner a box of `halfM` about `centreRel` can reach.
        /// **GAME THREAD ONLY** -- a miss here is an engine terrain query, which is the whole
        /// point: they are all paid here so none is paid on a worker.
        ///
        /// The bound comes from projecting the box's eight corners and padding by 2 cells. The
        /// sphere bulges outside the hull of the projected corners, but over a 192 m box at a
        /// 60 km radius that sag is 192^2/(8 x 60000) = 0.08 m against a 128 m pad.
        /// </summary>
        public Frozen Freeze(Vector3 centreRel, float halfM)
        {
            if (_cache == null) _cache = new Dictionary<long, float>();
            if (_latticeR <= 1f) return new Frozen(_latticeR, Vector3I.Zero, Vector3I.Zero, new float[0]);

            int lox = int.MaxValue, loy = int.MaxValue, loz = int.MaxValue;
            int hix = int.MinValue, hiy = int.MinValue, hiz = int.MinValue;
            for (int k = 0; k < 8; k++)
            {
                var corner = centreRel + new Vector3((k & 1) != 0 ? halfM : -halfM,
                                                     (k & 2) != 0 ? halfM : -halfM,
                                                     (k & 4) != 0 ? halfM : -halfM);
                float cl = corner.Length();
                if (cl < 1f) continue;
                Vector3 onSphere = (corner / cl) * _latticeR;
                int ix = (int)Math.Floor(onSphere.X / Spacing);
                int iy = (int)Math.Floor(onSphere.Y / Spacing);
                int iz = (int)Math.Floor(onSphere.Z / Spacing);
                if (ix < lox) lox = ix; if (ix > hix) hix = ix;
                if (iy < loy) loy = iy; if (iy > hiy) hiy = iy;
                if (iz < loz) loz = iz; if (iz > hiz) hiz = iz;
            }
            if (lox > hix) return new Frozen(_latticeR, Vector3I.Zero, Vector3I.Zero, new float[0]);

            const int Pad = 2;                       // +1 for the trilinear +1 corner, +1 for the sag
            lox -= Pad; loy -= Pad; loz -= Pad;
            hix += Pad; hiy += Pad; hiz += Pad;

            var min = new Vector3I(lox, loy, loz);
            var dim = new Vector3I(hix - lox + 1, hiy - loy + 1, hiz - loz + 1);
            var arr = new float[dim.X * dim.Y * dim.Z];
            for (int z = 0; z < dim.Z; z++)
                for (int y = 0; y < dim.Y; y++)
                    for (int x = 0; x < dim.X; x++)
                        arr[(z * dim.Y + y) * dim.X + x] = Corner(lox + x, loy + y, loz + z);
            Freezes++; FrozenCorners += arr.Length;
            return new Frozen(_latticeR, min, dim, arr);
        }

        public static long Freezes, FrozenCorners, FreezeChecks, FreezeMismatches;
        public static float FreezeWorstError;

        /// <summary>
        /// GAME-THREAD SELF-CHECK: does the snapshot answer exactly what the live grid answers?
        /// Offline I can prove the indexing and the interpolation, but only the running game has
        /// a real lattice -- so the proof that matters is taken here and reported in the log.
        /// </summary>
        public void CheckFreeze(Frozen f, Vector3 rel)
        {
            if (f == null) return;
            float a = Radius(rel), b = f.At(rel);
            FreezeChecks++;
            float e = Math.Abs(a - b);
            if (e > 0f)
            {
                FreezeMismatches++;
                if (e > FreezeWorstError) FreezeWorstError = e;
            }
        }

        public float Radius(Vector3 rel)
        {
            float r = rel.Length();
            if (r < 1f) return 0f;
            Queries++;
            if (_cache == null) _cache = new Dictionary<long, float>();

            // *** PROJECT TO THE SPHERE FIRST, THEN INTERPOLATE ON IT. ***
            //
            // The surface radius is a function of DIRECTION ALONE -- this class has said so since
            // it was written -- so the read must not depend on how far out the caller happened to
            // be. Projecting first makes the input magnitude irrelevant and keeps two callers at
            // different depths in the same direction in exact agreement, which is the property
            // the depth cull and the seal both rely on.
            //
            // THE PLUGIN'S OWN LATTICE READ DOES NOT DO THIS -- it keys on the raw position -- and
            // that is a real hazard, not a style difference. Measured: hand it a unit direction
            // and all three indices floor to zero, the corner IS the origin, Normalize(zero) is
            // NaN, and the NaN propagates silently. `NaN <= 0f` is false, so every downstream
            // guard of the form "cannot answer" passes it straight through: the finder reported
            // 16,605 samples and 0 hits, and nothing anywhere threw. So this keeps the plugin's
            // INTERPOLATION, which is the part that was right, and keeps the projection, which is
            // the part this class had right. Neither alone is correct.
            if (_latticeR <= 1f) return 0f;
            Vector3 onSphere = (rel / r) * _latticeR;

            float gx = onSphere.X / Spacing, gy = onSphere.Y / Spacing, gz = onSphere.Z / Spacing;
            int cx = (int)Math.Floor(gx), cy = (int)Math.Floor(gy), cz = (int)Math.Floor(gz);

            if (!Interpolate) return Corner(cx, cy, cz);   // the old snapped read: fallback only

            float s000 = Corner(cx,     cy,     cz    );
            float s100 = Corner(cx + 1, cy,     cz    );
            float s010 = Corner(cx,     cy + 1, cz    );
            float s110 = Corner(cx + 1, cy + 1, cz    );
            float s001 = Corner(cx,     cy,     cz + 1);
            float s101 = Corner(cx + 1, cy,     cz + 1);
            float s011 = Corner(cx,     cy + 1, cz + 1);
            float s111 = Corner(cx + 1, cy + 1, cz + 1);

            // One unanswerable corner poisons the cell. Do not blend a zero into a radius: that
            // invents a surface 60 km out of place, which is worse than declining to carve.
            if (s000 <= 0f || s100 <= 0f || s010 <= 0f || s110 <= 0f ||
                s001 <= 0f || s101 <= 0f || s011 <= 0f || s111 <= 0f) return 0f;

            return CaveNoise.Lerp3(s000, s100, s010, s110, s001, s101, s011, s111,
                                   gx - cx, gy - cy, gz - cz);
        }
    }
}
