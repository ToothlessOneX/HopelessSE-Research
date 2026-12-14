using System;
using System.Text;
using Sandbox.Game.Entities;
using VRage.ModAPI;
using Sandbox.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** WHAT SIZE ARE THE VOIDS, MEASURED IN THE CARVED WORLD. ***
    ///
    /// Owner, 2026-10-11: *"Rooms not just connected tubes"*, after *"i see a lot more worm
    /// like caves and that is not what i wnted"*.
    ///
    /// Every metric I proposed before he said that was a TUBE metric -- passage radius,
    /// branch spacing, open fraction. A world flattened to one single width would have
    /// scored perfectly healthy on all of them. That is the second time in one day I aimed
    /// a probe at the wrong invariant, so this one is aimed at the thing he actually named.
    ///
    /// WHAT SEPARATES A ROOM FROM A TUBE, measurably: a tube is large along one axis and
    /// small across it; a room is large in every direction. So the discriminator is the
    /// LARGEST SPHERE THAT FITS at a point -- the inscribed clearance -- together with how
    /// lopsided the clearance is. A 2.6 m worm and a 10 m hall are indistinguishable by
    /// volume, by passage count and by connectivity. They are not remotely alike by
    /// inscribed clearance, which is exactly why that is the measurement.
    ///
    /// *** IT READS VOXELS, NOT THE FIELD. ***
    /// The field is what we INTENDED; the voxels are what he is standing in. Those two have
    /// already diverged once today -- the coarse pass carves a constant 2.6 m sphere and
    /// discards the field's own local radius, so the field says "hall" where the world says
    /// "crawl". Asking the field would have reported rooms that are not there.
    ///
    /// *** AND IT TESTS THE THRESHOLD THE RENDERER USES. ***
    /// Open is content BELOW `MyVoxelConstants.VOXEL_ISO_LEVEL` (0x7F = 127), not content
    /// == 0. Standing rule, learned the hard way: a probe that tests against zero measures
    /// a wall the player cannot see.
    ///
    /// Read-only. It carves nothing and writes nothing.
    /// </summary>
    public static class RoomProbe
    {
        /// <summary>Content at or above this is rock. The RENDERER's wall, not zero.</summary>
        public const byte Iso = 127;

        /// <summary>Cube of voxels read around the sample centre. 128 m at 1 m voxels.</summary>
        public static int BlockM = 128;

        /// <summary>How far a ray will look before giving up, in metres.</summary>
        /// <summary>
        /// How far a ray looks before giving up, metres. Raised from 40 because the owner's
        /// rooms outgrew it: a run came back `p90 22.5, p99 22.5, max 22.5` -- three identical
        /// numbers, which is a CAP reporting itself as a measurement, not a room that happens
        /// to be 22.5 m everywhere.
        /// </summary>
        public static int MaxReachM = 90;

        /// <summary>The tallest step a rover is expected to climb, in metres. The drivable
        /// test is about wheels, so it is set from wheels and not from the eye.</summary>
        public static float RoverStepM = 0.6f;

        /// <summary>
        /// Size bands in metres of INSCRIBED clearance -- the radius of the largest sphere
        /// that fits. Chosen against the body, not pulled out of the air: a character is
        /// about 2 m, so 1.5 m of clearance is a crawl and 3 m is somewhere you stand up.
        /// `BranchRooms` promises chambers at 1.7x to 3.4x the passage radius, so if the
        /// field's passages are a few metres its chambers belong in the 6 m+ bands. That is
        /// the promise this probe is here to audit.
        /// </summary>
        static readonly float[] Bands = new float[5];
        static readonly string[] BandName = new string[6];

        static RoomProbe()
        {
            // Filled element by element: a collection initialiser on a float[] compiles to
            // RuntimeHelpers.InitializeArray, which the whitelist gate denies.
            Bands[0] = 1.5f; Bands[1] = 3f; Bands[2] = 6f; Bands[3] = 12f; Bands[4] = 20f;
            BandName[0] = "crawl   <1.5m";
            BandName[1] = "passage 1.5-3m";
            BandName[2] = "room    3-6m";
            BandName[3] = "hall    6-12m";
            BandName[4] = "cavern  12-20m";
            BandName[5] = "vast    >20m";
        }

        static readonly Vector3I[] Dirs = new Vector3I[26];
        static readonly float[] DirLen = new float[26];

        static void BuildDirs()
        {
            if (DirLen[0] > 0f) return;
            int n = 0;
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (dx == 0 && dy == 0 && dz == 0) continue;
                Dirs[n] = new Vector3I(dx, dy, dz);
                // A diagonal STEP covers more ground than an axial one, so a step count is
                // not a distance. Multiplying by the step's own length is the whole fix.
                DirLen[n] = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                n++;
            }
        }

        /// <summary>
        /// Metres of open space from a voxel along an arbitrary unit direction. Steps one
        /// metre at a time and rounds to the voxel lattice, which is the right resolution
        /// here: the thing being measured is a passage, not a surface finish.
        /// Returns `MaxReachM` when nothing is hit, so an unbounded direction cannot make
        /// the ratio blow up -- it saturates instead, and a saturated reading is visible as
        /// a round number rather than pretending to be a measurement.
        /// </summary>
        static float RayM(int x, int y, int z, Vector3D dir, Vector3I dim)
        {
            for (int k = 1; k <= MaxReachM; k++)
            {
                int vx = x + (int)Math.Round(dir.X * k);
                int vy = y + (int)Math.Round(dir.Y * k);
                int vz = z + (int)Math.Round(dir.Z * k);
                if (vx < 0 || vy < 0 || vz < 0 || vx >= dim.X || vy >= dim.Y || vz >= dim.Z) return k - 1;
                var v = new Vector3I(vx, vy, vz);
                if (s_data.Content(s_data.ComputeLinear(ref v)) >= Iso) return k - 1;
            }
            return MaxReachM;
        }

        static readonly MyStorageData s_data = new MyStorageData();

        /// <summary>
        /// Measure the voids around a point. `samples` open voxels are drawn from the block
        /// and each is measured in 26 directions. Returns a report, and logs it, because
        /// anything the owner is asked to run has to write where this session can read it.
        /// </summary>
        public static string Run(MyPlanet planet, Vector3D at, int samples, int seed)
        {
            if (planet == null) return "rooms: no planet bound";
            // *** THROUGH `MyVoxelBase`, NOT `MyPlanet`. ***
            // `MyPlanet.Storage` hands back `VRage.Game.Voxels.IMyStorage`, which is not
            // whitelisted; the same property reached through `MyVoxelBase` is the
            // `VRage.ModAPI` one, which is. `VoxelCarve` has always done it this way and
            // that is why it passes the gate. The difference is invisible in the source
            // until the gate walks the IL -- the declared type of my variable was already
            // the allowed interface and it made no difference.
            // `MyVoxelBase.Storage` RETURNS `VRage.Game.Voxels.IMyStorage`, which is not
            // whitelisted -- so merely touching that property emits a denied type reference,
            // whatever the variable is declared as. The Mod API interface `IMyVoxelBase`
            // returns the allowed `VRage.ModAPI.IMyStorage` instead. `VoxelCarve` has always
            // gone `planet as IMyVoxelBase` for exactly this reason.
            //
            // Three attempts missed this because I kept reading the SOURCE. Only
            // `ikdasm` on the built assembly named the call:
            //   callvirt ... VRage.Game.Voxels.IMyStorage MyVoxelBase::get_Storage()
            // The standing rule was already written down -- a gate that takes a built
            // artifact must be given one -- and it applies to DIAGNOSING a gate failure too,
            // not just running it.
            IMyVoxelBase vb = planet as IMyVoxelBase;
            if (vb == null) return "rooms: planet is not an IMyVoxelBase";
            IMyStorage st = vb.Storage;
            if (st == null) return "rooms: planet has no storage";
            BuildDirs();

            if (samples < 50) samples = 50;
            if (samples > 20000) samples = 20000;
            // 256 m, up from 192. Owner: *"the last one i ran said you need a larger block.
            // the room is huge"* -- and the probe had told him so itself, 21,494 of 23,494
            // samples running off the edge. Only the content buffer scales here (one byte a
            // voxel, 16 MB at 256^3), so the ceiling can be generous.
            int side = BlockM < 32 ? 32 : (BlockM > 256 ? 256 : BlockM);

            Vector3D corner = vb.PositionLeftBottomCorner;
            Vector3D centre = planet.PositionComp.GetPosition();

            // Voxel coords of the block, centred on `at`.
            Vector3D vAt = at - corner;
            var min = new Vector3I((int)Math.Floor(vAt.X) - side / 2,
                                   (int)Math.Floor(vAt.Y) - side / 2,
                                   (int)Math.Floor(vAt.Z) - side / 2);
            var max = min + new Vector3I(side - 1);

            // *** NO `st.Size` HERE, AND THE GATE IS WHY. ***
            // `VRage.ModAPI.IMyStorage` is whitelisted and `ReadRange` is declared on it,
            // but `Size` is inherited from `VRage.Game.Voxels.IMyStorage`, which is NOT --
            // so the compiler emits the call against the denied interface and the mod would
            // be refused in engine. (Caught by the build gate; it was NOT visible from the
            // declared variable type, which is the same trap as the `MyPlanetStorageProvider`
            // route earlier in this project.)
            //
            // The upper bound is therefore not clamped. That is safe here for a stated
            // reason rather than by luck: the sample is a 128 m block around a character
            // standing on a planet, which is tens of kilometres inside its own storage. A
            // request that did fall outside throws, and the catch below reports it instead
            // of returning numbers nobody should trust.
            if (min.X < 0) min.X = 0;
            if (min.Y < 0) min.Y = 0;
            if (min.Z < 0) min.Z = 0;
            Vector3I dim = max - min + Vector3I.One;
            if (dim.X < 8 || dim.Y < 8 || dim.Z < 8) return "rooms: block outside the storage";

            try
            {
                s_data.Resize(dim);
                st.ReadRange(s_data, MyStorageDataTypeFlags.Content, 0, min, max);
            }
            catch (Exception ex)
            {
                Caverns.Log("roomprobe: ReadRange threw -- " + ex.ToString());
                return "rooms: ReadRange failed (see log)";
            }

            // ---- pass 1: how much of this block is open at all ----
            long openVox = 0, totalVox = (long)dim.X * dim.Y * dim.Z;
            for (int z = 0; z < dim.Z; z++)
            for (int y = 0; y < dim.Y; y++)
            for (int x = 0; x < dim.X; x++)
            {
                var v = new Vector3I(x, y, z);
                if (s_data.Content(s_data.ComputeLinear(ref v)) < Iso) openVox++;
            }
            if (openVox == 0)
                return "rooms: 0 open voxels in " + dim.X + "^3 around here -- nothing carved at this spot";

            // ---- pass 2: sample open voxels and measure the fitting sphere ----
            var counts = new int[6];
            // *** ORIENTED EXTENTS, BECAUSE ANISOTROPY ALONE CANNOT TELL A CANYON FROM A CRACK. ***
            //
            // Owner, 2026-10-11: *"is the rooms command face/orientation aware?"* -- it was
            // not. The 26-direction sweep gives inscribed clearance and a long/short ratio,
            // and a ratio has no direction in it: a tall narrow canyon and a wide flat
            // bedding crack both come back "5.5x elongated" and are nothing alike to look at
            // or to walk through.
            //
            // It also left the two probes incomparable. The conduit network records `HoverW`
            // -- height over width -- per segment, so it states what shape it INTENDED. With
            // no oriented measurement of the carved result there was no way to ask whether a
            // canyon came out as a canyon.
            //
            // So: clearance up and down along the local vertical, clearance across it, and
            // their ratio -- the same quantity the network calls `HoverW`, measured in the
            // voxels.
            int shTube = 0, shCanyon = 0, shCrack = 0;
            double sumHW = 0, sumUp = 0, sumDown = 0;
            double sumIns = 0, sumAniso = 0;
            float maxIns = 0;
            int measured = 0, clipped = 0;
            // Reservoir-free: just probe random cells and keep the ones that are open.
            uint rng = (uint)(seed ^ 0x9E3779B9);
            int tries = 0, maxTries = samples * 400;
            var ins = new float[20001];

            while (measured < samples && tries < maxTries)
            {
                tries++;
                rng = rng * 1664525u + 1013904223u; int x = (int)(rng % (uint)dim.X);
                rng = rng * 1664525u + 1013904223u; int y = (int)(rng % (uint)dim.Y);
                rng = rng * 1664525u + 1013904223u; int z = (int)(rng % (uint)dim.Z);
                var v0 = new Vector3I(x, y, z);
                if (s_data.Content(s_data.ComputeLinear(ref v0)) >= Iso) continue;

                float lo = float.MaxValue, hi = 0f;
                bool hitEdge = false;
                for (int d = 0; d < 26; d++)
                {
                    Vector3I step = Dirs[d];
                    float len = DirLen[d];
                    int k = 1;
                    for (; k <= MaxReachM; k++)
                    {
                        var v = new Vector3I(x + step.X * k, y + step.Y * k, z + step.Z * k);
                        if (v.X < 0 || v.Y < 0 || v.Z < 0 || v.X >= dim.X || v.Y >= dim.Y || v.Z >= dim.Z)
                        { hitEdge = true; break; }
                        if (s_data.Content(s_data.ComputeLinear(ref v)) >= Iso) break;
                    }
                    float dist = (k - 1) * len;
                    if (dist < lo) lo = dist;
                    if (dist > hi) hi = dist;
                }
                // A void that ran off the edge of the block has no measured size, and
                // counting it would report the BLOCK's size as a room. Dropped, and counted
                // so the drop is visible rather than silent.
                if (hitEdge) { clipped++; continue; }

                // ---- oriented pass: up, down, and across the local vertical ----
                {
                    Vector3D wp = corner + new Vector3D(min.X + x, min.Y + y, min.Z + z);
                    Vector3D upD = wp - centre;
                    if (upD.LengthSquared() > 1.0)
                    {
                        upD.Normalize();
                        Vector3D t1 = Vector3D.Cross(upD, new Vector3D(0, 1, 0));
                        if (t1.LengthSquared() < 1e-6) t1 = Vector3D.Cross(upD, new Vector3D(1, 0, 0));
                        t1.Normalize();
                        Vector3D t2 = Vector3D.Cross(upD, t1);

                        float dUp = RayM(x, y, z, upD, dim);
                        float dDn = RayM(x, y, z, -upD, dim);
                        // Four across, averaged: one axis would catch a slot edge-on and call
                        // a crack a tube.
                        float h1 = RayM(x, y, z, t1, dim), h2 = RayM(x, y, z, -t1, dim);
                        float h3 = RayM(x, y, z, t2, dim), h4 = RayM(x, y, z, -t2, dim);
                        float vert = dUp + dDn;
                        float horiz = 0.5f * (h1 + h2 + h3 + h4);
                        if (horiz > 0.3f && vert > 0.3f)
                        {
                            float hw = vert / horiz;
                            sumHW += hw; sumUp += dUp; sumDown += dDn;
                            if (hw > 1.3f) shCanyon++;
                            else if (hw < 0.7f) shCrack++;
                            else shTube++;
                        }
                    }
                }

                ins[measured] = lo;
                sumIns += lo;
                sumAniso += hi / (lo < 0.5f ? 0.5f : lo);
                if (lo > maxIns) maxIns = lo;
                int b = 0;
                while (b < 5 && lo >= Bands[b]) b++;
                counts[b]++;
                measured++;
            }

            if (measured == 0)
                return "rooms: found open voxels but every sample ran off the block edge"
                     + " (clipped " + clipped + "); try a larger BlockM";

            Array.Sort(ins, 0, measured);
            float median = ins[measured / 2];
            float p90 = ins[(int)(measured * 0.90)];
            float p99 = ins[(int)(measured * 0.99)];

            long roomPlus = counts[2] + counts[3] + counts[4] + counts[5];

            // Depth BELOW THE LOCAL SURFACE, which is the axis his complaint is on
            // ("especialy not towards the surface"). Both radii are taken from the planet
            // centre so the subtraction means something.
            double r = (at - centre).Length();
            double sr = 0;
            try { sr = (planet.GetClosestSurfacePointGlobal(at) - centre).Length(); } catch { }
            double below = sr > 1.0 ? sr - r : double.NaN;

            var sb = new StringBuilder();
            sb.Append("ROOMS @ ");
            if (double.IsNaN(below)) sb.Append("depth unknown");
            else if (below >= 0) sb.Append(below.ToString("0")).Append(" m below surface");
            else sb.Append((-below).ToString("0")).Append(" m ABOVE surface");
            sb.Append(" | block ").Append(dim.X).Append("^3, open ")
              .Append((100.0 * openVox / totalVox).ToString("0.0")).Append("% of it");
            sb.Append(" | measured ").Append(measured).Append(" voids");
            if (clipped > 0) sb.Append(" (").Append(clipped).Append(" clipped at the edge, dropped)");
            sb.Append("\n  inscribed clearance: median ").Append(median.ToString("0.0"))
              .Append(" m, p90 ").Append(p90.ToString("0.0"))
              .Append(" m, p99 ").Append(p99.ToString("0.0"))
              .Append(" m, max ").Append(maxIns.ToString("0.0")).Append(" m");
            sb.Append("\n  anisotropy (long/short, NO direction in it): ")
              .Append((sumAniso / measured).ToString("0.00")).Append("  [1 = round, high = elongated]");
            int shN = shTube + shCanyon + shCrack;
            if (shN > 0)
            {
                sb.Append("\n  ORIENTED: H/W mean ").Append((sumHW / shN).ToString("0.00"))
                  .Append("  [compare directly with /caverns network's H/W]")
                  .Append("\n    ").Append((100.0 * shTube / shN).ToString("0")).Append("% tube (0.7-1.3)")
                  .Append(" | ").Append((100.0 * shCanyon / shN).ToString("0")).Append("% CANYON (taller than wide)")
                  .Append(" | ").Append((100.0 * shCrack / shN).ToString("0")).Append("% crack (wider than tall)")
                  .Append("\n    ceiling above mean ").Append((sumUp / shN).ToString("0.0"))
                  .Append(" m, floor below mean ").Append((sumDown / shN).ToString("0.0")).Append(" m");
            }
            sb.Append("\n  ");
            for (int b = 0; b < 6; b++)
            {
                sb.Append(BandName[b]).Append(" ")
                  .Append((100.0 * counts[b] / measured).ToString("0.0")).Append("%");
                if (b < 5) sb.Append(" | ");
            }
            sb.Append("\n  ROOM OR BIGGER (>=3 m): ").Append((100.0 * roomPlus / measured).ToString("0.0"))
              .Append("%");

            // *** READ THIS BEFORE BELIEVING THE HISTOGRAM. ***
            // Samples are drawn uniformly over VOXELS, so the histogram is weighted by
            // VOLUME, not by passage count. One big chamber holds thousands of times the
            // voxels of a crawlway, so a world full of narrow passages plus one hall will
            // report almost entirely "hall". The first run showed 0.0% crawl and 0.0%
            // passage in a block that was 90% open -- that is the bias, not an absence of
            // narrow passages. It answers "where is the open volume", NOT "what sizes of
            // passage exist".
            sb.Append("\n  NOTE: volume-weighted -- this is where the open space IS, not an inventory of passage sizes.");
            if (clipped > measured * 4)
                sb.Append("\n  NOTE: ").Append(clipped).Append(" of ").Append(clipped + measured)
                  .Append(" samples ran off the block edge, so the void here is BIGGER than the ")
                  .Append(dim.X).Append(" m block. Re-run with a larger block for a real size.");

            string s = sb.ToString();
            Caverns.Log("roomprobe: " + s.Replace("\n", " ;; "));
            return s;
        }

        /// <summary>
        /// *** THE FULL SURFACE CENSUS. EVERY FACE, CLASSIFIED BY WHICH WAY IT POINTS. ***
        ///
        /// Owner, 2026-10-11: *"if only there was a way to scan like lidar or laser scanning
        /// in game so you could get a full picture of all the surfaces"*.
        ///
        /// We can do better than LIDAR, because we are not standing in the room looking at
        /// it. A laser scan is limited by line of sight -- it misses everything behind a
        /// pillar, under an overhang or around a bend, and it needs a position to scan FROM.
        /// Reading the voxel field has no occlusion and no vantage point: every face in the
        /// volume is available, including the ones nothing could see.
        ///
        /// And it is a CENSUS, not a sample. `/caverns rooms` draws random voxels and
        /// `/caverns floor` walks a grid; both infer. This visits every voxel in the block
        /// and classifies every face, so the percentages are the percentages.
        ///
        /// A surface voxel is an open voxel with rock among its six neighbours. Its outward
        /// normal is the NEGATIVE gradient of the content field -- content rises into rock,
        /// so the negative gradient points into the void, which is the direction a surface
        /// faces. Dotted with the local vertical that gives the one number this whole day has
        /// been circling:
        ///
        ///     cos(up) > +0.5  -> FLOOR    (faces up; you stand on it, you drive on it)
        ///     cos(up) < -0.5  -> CEILING  (faces down; dripstone hangs from it)
        ///     otherwise       -> WALL     (where the strata and joints are meant to be)
        ///
        /// Roughness is per class and is measured as the mean angle between a face's normal
        /// and its neighbours' -- a true surface-finish number, rather than the step heights
        /// on a grid that we have been inferring floor roughness from all day. A smooth sand
        /// floor and a field of teeth differ enormously here and barely at all in open volume.
        /// </summary>
        public static string SurfaceScan(MyPlanet planet, Vector3D at, int side)
        {
            if (planet == null) return "scan: no planet";
            IMyVoxelBase vb = planet as IMyVoxelBase;
            if (vb == null) return "scan: not an IMyVoxelBase";
            IMyStorage st = vb.Storage;
            if (st == null) return "scan: no storage";

            if (side < 32) side = 32;
            if (side > 192) side = 192;    // 4 bytes a voxel after quantising: about 28 MB

            Vector3D corner = vb.PositionLeftBottomCorner;
            Vector3D centre = planet.PositionComp.GetPosition();
            Vector3D vAt = at - corner;
            var min = new Vector3I((int)Math.Floor(vAt.X) - side / 2,
                                   (int)Math.Floor(vAt.Y) - side / 2,
                                   (int)Math.Floor(vAt.Z) - side / 2);
            if (min.X < 0) min.X = 0;
            if (min.Y < 0) min.Y = 0;
            if (min.Z < 0) min.Z = 0;
            var max = min + new Vector3I(side - 1);
            Vector3I dim = max - min + Vector3I.One;

            try
            {
                s_data.Resize(dim);
                st.ReadRange(s_data, MyStorageDataTypeFlags.Content, 0, min, max);
            }
            catch (Exception ex)
            {
                Caverns.Log("roomprobe scan: ReadRange threw -- " + ex.ToString());
                return "scan: ReadRange failed (see log)";
            }

            // Normals are kept so roughness can compare a face against its neighbours.
            // *** NORMALS QUANTISED TO BYTES, SO A BIG CENSUS FITS. ***
            // Three floats plus a class byte is 13 bytes a voxel: 92 MB at 192^3, which is not
            // worth spending to carry precision a roughness ANGLE cannot use. Signed bytes give
            // about 0.45 degrees of resolution on each axis and cut it to 4 bytes a voxel.
            int nv = dim.X * dim.Y * dim.Z;
            var nx = new sbyte[nv]; var ny = new sbyte[nv]; var nz = new sbyte[nv];
            var cls = new byte[nv];           // 0 none, 1 floor, 2 wall, 3 ceiling
            long nFloor = 0, nWall = 0, nCeil = 0, nOpen = 0;

            for (int z = 1; z < dim.Z - 1; z++)
            for (int y = 1; y < dim.Y - 1; y++)
            for (int x = 1; x < dim.X - 1; x++)
            {
                var v = new Vector3I(x, y, z);
                int idx = s_data.ComputeLinear(ref v);
                if (s_data.Content(idx) >= Iso) continue;
                nOpen++;

                var vxp = new Vector3I(x + 1, y, z); var vxn = new Vector3I(x - 1, y, z);
                var vyp = new Vector3I(x, y + 1, z); var vyn = new Vector3I(x, y - 1, z);
                var vzp = new Vector3I(x, y, z + 1); var vzn = new Vector3I(x, y, z - 1);
                int cxp = s_data.Content(s_data.ComputeLinear(ref vxp));
                int cxn = s_data.Content(s_data.ComputeLinear(ref vxn));
                int cyp = s_data.Content(s_data.ComputeLinear(ref vyp));
                int cyn = s_data.Content(s_data.ComputeLinear(ref vyn));
                int czp = s_data.Content(s_data.ComputeLinear(ref vzp));
                int czn = s_data.Content(s_data.ComputeLinear(ref vzn));

                // A face only exists where rock is adjacent.
                if (cxp < Iso && cxn < Iso && cyp < Iso && cyn < Iso && czp < Iso && czn < Iso) continue;

                // Outward normal = -grad(content): content climbs into rock.
                var nrm = new Vector3(-(cxp - cxn), -(cyp - cyn), -(czp - czn));
                float ln = nrm.Length();
                if (ln < 1e-3f) continue;
                nrm /= ln;

                Vector3D wp = corner + new Vector3D(min.X + x, min.Y + y, min.Z + z);
                Vector3D upD = wp - centre;
                if (upD.LengthSquared() < 1.0) continue;
                upD.Normalize();
                float cosUp = (float)(nrm.X * upD.X + nrm.Y * upD.Y + nrm.Z * upD.Z);

                nx[idx] = (sbyte)(nrm.X * 127f); ny[idx] = (sbyte)(nrm.Y * 127f); nz[idx] = (sbyte)(nrm.Z * 127f);
                if (cosUp > 0.5f) { cls[idx] = 1; nFloor++; }
                else if (cosUp < -0.5f) { cls[idx] = 3; nCeil++; }
                else { cls[idx] = 2; nWall++; }
            }

            long faces = nFloor + nWall + nCeil;
            if (faces == 0) return "scan: no surface in a " + dim.X + "^3 block here -- solid rock or open air";

            // Roughness: mean angle to neighbouring faces of ANY class, per class.
            var sumAng = new double[4]; var cntAng = new long[4];
            for (int z = 1; z < dim.Z - 1; z++)
            for (int y = 1; y < dim.Y - 1; y++)
            for (int x = 1; x < dim.X - 1; x++)
            {
                var v = new Vector3I(x, y, z);
                int idx = s_data.ComputeLinear(ref v);
                byte c = cls[idx];
                if (c == 0) continue;
                double acc = 0; int k = 0;
                for (int dz = -1; dz <= 1; dz++)
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0 && dz == 0) continue;
                    var v2 = new Vector3I(x + dx, y + dy, z + dz);
                    int j = s_data.ComputeLinear(ref v2);
                    if (cls[j] == 0) continue;
                    const float Q = 1f / (127f * 127f);
                    float d = (nx[idx] * nx[j] + ny[idx] * ny[j] + nz[idx] * nz[j]) * Q;
                    if (d > 1f) d = 1f; else if (d < -1f) d = -1f;
                    acc += Math.Acos(d); k++;
                }
                if (k > 0) { sumAng[c] += acc / k; cntAng[c]++; }
            }

            const double Deg = 180.0 / Math.PI;
            var sb = new StringBuilder();
            sb.Append("SURFACE SCAN ").Append(dim.X).Append("^3 -- EVERY face, not a sample");
            sb.Append("\n  ").Append(faces).Append(" surface voxels of ").Append(nOpen).Append(" open");
            sb.Append("\n  FLOOR ").Append((100.0 * nFloor / faces).ToString("0.0"))
              .Append("% | WALL ").Append((100.0 * nWall / faces).ToString("0.0"))
              .Append("% | CEILING ").Append((100.0 * nCeil / faces).ToString("0.0")).Append("%");
            sb.Append("\n  roughness (mean angle between touching faces -- low = smooth):");
            sb.Append("\n    floor   ").Append(cntAng[1] > 0 ? (sumAng[1] / cntAng[1] * Deg).ToString("0.0") : "--").Append(" deg");
            sb.Append("\n    wall    ").Append(cntAng[2] > 0 ? (sumAng[2] / cntAng[2] * Deg).ToString("0.0") : "--").Append(" deg");
            sb.Append("\n    ceiling ").Append(cntAng[3] > 0 ? (sumAng[3] / cntAng[3] * Deg).ToString("0.0") : "--").Append(" deg");
            if (cntAng[1] > 0 && cntAng[2] > 0)
            {
                double fr = sumAng[1] / cntAng[1], wr = sumAng[2] / cntAng[2];
                sb.Append("\n  FLOOR vs WALL roughness: ").Append((fr / wr).ToString("0.00")).Append("x");
                sb.Append(fr > wr * 0.9
                    ? "  <-- the floor is as rough as the wall. Orientation-blind relief." 
                    : "  <-- the floor is calmer than the wall, which is what real caves do.");
            }

            string outp = sb.ToString();
            Caverns.Log("roomprobe scan: " + outp.Replace("\n", " ;; "));
            return outp;
        }

        /// <summary>
        /// *** IS THE FLOOR SPIKY, AND AT WHAT WAVELENGTH. ***
        ///
        /// Owner, 2026-10-11: *"The only thing I would change is making things less spiky
        /// especially the cave floor as it makes it hard to traverse"*.
        ///
        /// There are two candidate causes and they need different fixes, so the probe has to
        /// tell them apart rather than let me pick the one I already believe:
        ///
        ///  (A) SPHERE-PACKING TEETH. The coarse march emits a sphere per 4 m cell at
        ///      `PreRadiusFactor` = 0.65, so radius 2.6 m. Face neighbours are 4 m apart and
        ///      overlap by 1.2 m -- fine. But EDGE diagonals are 4*sqrt(2) = 5.66 m apart and
        ///      two radii only span 5.20 m, so they MISS by 0.46 m; corner diagonals are
        ///      6.93 m apart and miss by 1.73 m. Rock is left standing in every diagonal gap.
        ///      That is a lattice of teeth on a 4 m grid, 0.5 to 1.7 m tall, which is exactly
        ///      what an unwalkable floor feels like. 0.866 is HALF THE CELL DIAGONAL -- the
        ///      value at which corner diagonals touch exactly -- and it is the number he
        ///      already chose on 2026-10-09, sitting unused in `RadiusFactor` because the
        ///      pre-pass path passes `prePass: true` and takes `PreRadiusFactor` instead.
        ///
        ///  (B) FLOOR FURNISHING. Dripstone, breakdown boulders and `FloorLift` deliberately
        ///      put rock back on the floor. Those are features he likes and the complaint is
        ///      traversal, not their existence.
        ///
        /// THE DISCRIMINATOR IS WAVELENGTH. (A) is periodic at the cell step -- 4 m, with a
        /// 5.66 m diagonal beat. (B) is aperiodic. So this reports the autocorrelation of
        /// floor height by lag, and a peak at 4 m convicts the lattice.
        ///
        /// Standing rule, and the reason the lag sweep is here at all: sampling has a
        /// resolution, so check the wavelength before concluding from a handful of points.
        /// </summary>
        public static string FloorScan(MyPlanet planet, Vector3D at, int gridN)
        {
            if (planet == null) return "floor: no planet";
            IMyVoxelBase vb = planet as IMyVoxelBase;
            if (vb == null) return "floor: not an IMyVoxelBase";
            IMyStorage st = vb.Storage;
            if (st == null) return "floor: no storage";

            if (gridN < 8) gridN = 8;
            if (gridN > 96) gridN = 96;

            Vector3D corner = vb.PositionLeftBottomCorner;
            Vector3D centre = planet.PositionComp.GetPosition();
            Vector3D upD = at - centre;
            if (upD.LengthSquared() < 1.0) return "floor: at the planet centre";
            upD.Normalize();

            // Two axes across the local up, so the grid lies in the plane he walks on rather
            // than in voxel space, which is not aligned to gravity anywhere but one spot.
            Vector3D e1 = Vector3D.Cross(upD, new Vector3D(0, 1, 0));
            if (e1.LengthSquared() < 1e-6) e1 = Vector3D.Cross(upD, new Vector3D(1, 0, 0));
            e1.Normalize();
            Vector3D e2 = Vector3D.Cross(upD, e1);

            // One block big enough for the grid plus the vertical search.
            int half = gridN / 2 + 2;
            int vspan = 34;
            int side = (half * 2 + 1) > (vspan * 2 + 1) ? (half * 2 + 1) : (vspan * 2 + 1);
            Vector3D vAt = at - corner;
            var min = new Vector3I((int)Math.Floor(vAt.X) - side / 2,
                                   (int)Math.Floor(vAt.Y) - side / 2,
                                   (int)Math.Floor(vAt.Z) - side / 2);
            if (min.X < 0) min.X = 0;
            if (min.Y < 0) min.Y = 0;
            if (min.Z < 0) min.Z = 0;
            var max = min + new Vector3I(side - 1);
            Vector3I dim = max - min + Vector3I.One;

            try
            {
                s_data.Resize(dim);
                st.ReadRange(s_data, MyStorageDataTypeFlags.Content, 0, min, max);
            }
            catch (Exception ex)
            {
                Caverns.Log("roomprobe floor: ReadRange threw -- " + ex.ToString());
                return "floor: ReadRange failed (see log)";
            }

            // Floor height per column, NaN where no floor was found in range.
            var h = new float[gridN * gridN];
            int found = 0;
            for (int j = 0; j < gridN; j++)
            for (int i = 0; i < gridN; i++)
            {
                Vector3D baseP = at + e1 * (i - gridN / 2) + e2 * (j - gridN / 2);
                float hit = float.NaN;
                bool wasOpen = false;
                // From above the head down to below the feet: the first open-to-rock
                // transition is the floor. Starting IN rock and finding its underside would
                // report a ceiling, so the open run has to come first.
                for (int k = vspan; k >= -vspan; k--)
                {
                    Vector3D p = baseP + upD * k;
                    Vector3D vp = p - corner;
                    var v = new Vector3I((int)Math.Floor(vp.X) - min.X,
                                         (int)Math.Floor(vp.Y) - min.Y,
                                         (int)Math.Floor(vp.Z) - min.Z);
                    if (v.X < 0 || v.Y < 0 || v.Z < 0 || v.X >= dim.X || v.Y >= dim.Y || v.Z >= dim.Z)
                    { wasOpen = false; continue; }
                    bool open = s_data.Content(s_data.ComputeLinear(ref v)) < Iso;
                    if (wasOpen && !open) { hit = k + 1; break; }
                    wasOpen = open;
                }
                h[j * gridN + i] = hit;
                if (!float.IsNaN(hit)) found++;
            }

            if (found < gridN * gridN / 8)
                return "floor: only " + found + " of " + (gridN * gridN)
                     + " columns found a floor here -- stand inside a cave and run it again";

            // Step height between adjacent columns: the number that actually decides whether
            // he can walk. Not RMS roughness -- a smooth 3 m slope and a 3 m wall have the
            // same RMS and only one of them stops you.
            double sumStep = 0; int nStep = 0; float maxStep = 0;
            int bigSteps = 0;
            var steps = new float[2 * gridN * gridN];
            for (int j = 0; j < gridN; j++)
            for (int i = 0; i < gridN; i++)
            {
                float a0 = h[j * gridN + i];
                if (float.IsNaN(a0)) continue;
                if (i + 1 < gridN)
                {
                    float b0 = h[j * gridN + i + 1];
                    if (!float.IsNaN(b0))
                    { float d0 = Math.Abs(a0 - b0); steps[nStep++] = d0; sumStep += d0;
                      if (d0 > maxStep) maxStep = d0; if (d0 >= 1.0f) bigSteps++; }
                }
                if (j + 1 < gridN)
                {
                    float b1 = h[(j + 1) * gridN + i];
                    if (!float.IsNaN(b1))
                    { float d1 = Math.Abs(a0 - b1); steps[nStep++] = d1; sumStep += d1;
                      if (d1 > maxStep) maxStep = d1; if (d1 >= 1.0f) bigSteps++; }
                }
            }
            if (nStep == 0) return "floor: no adjacent floor pairs to compare";
            Array.Sort(steps, 0, nStep);

            // *** AUTOCORRELATION OF THE DIFFERENCED SERIES, NOT OF HEIGHT. ***
            //
            // The first run of this probe reported height correlation 0.94 at 1 m decaying
            // smoothly to 0.86 at 8 m, with no peak, and the verdict line called the lattice
            // excluded. That verdict was not earned: a floor with a strong overall slope or
            // undulation is highly correlated at EVERY short lag, and a 4 m periodic
            // component rides on top of that trend without producing a local maximum. The
            // test could not have detected what it was built to detect.
            //
            // Differencing removes the trend and leaves the periodicity, which is the
            // standard fix and costs nothing. Both series are reported: `h` shows the
            // large-scale shape, `d` is the one the verdict reads.
            var corr = new double[9];
            var dcorr = new double[9];
            for (int lag = 1; lag <= 8; lag++)
            {
                double sx = 0, sy = 0, sxy = 0, sxx = 0, syy = 0; int n = 0;
                for (int j = 0; j < gridN; j++)
                for (int i = 0; i + lag < gridN; i++)
                {
                    float a0 = h[j * gridN + i], b0 = h[j * gridN + i + lag];
                    if (float.IsNaN(a0) || float.IsNaN(b0)) continue;
                    sx += a0; sy += b0; sxy += (double)a0 * b0;
                    sxx += (double)a0 * a0; syy += (double)b0 * b0; n++;
                }
                if (n < 16) { corr[lag] = double.NaN; continue; }
                double mx = sx / n, my = sy / n;
                double cov = sxy / n - mx * my;
                double vx = sxx / n - mx * mx, vy = syy / n - my * my;
                corr[lag] = (vx > 1e-9 && vy > 1e-9) ? cov / Math.Sqrt(vx * vy) : double.NaN;
            }

            // Same sweep over the DIFFERENCED height, which is trend-free.
            for (int lag = 1; lag <= 8; lag++)
            {
                double sx = 0, sy = 0, sxy = 0, sxx = 0, syy = 0; int n = 0;
                for (int j = 0; j < gridN; j++)
                for (int i = 0; i + lag + 1 < gridN; i++)
                {
                    float a0 = h[j * gridN + i], a1 = h[j * gridN + i + 1];
                    float b0 = h[j * gridN + i + lag], b1 = h[j * gridN + i + lag + 1];
                    if (float.IsNaN(a0) || float.IsNaN(a1) || float.IsNaN(b0) || float.IsNaN(b1)) continue;
                    double da = a1 - a0, db = b1 - b0;
                    sx += da; sy += db; sxy += da * db; sxx += da * da; syy += db * db; n++;
                }
                if (n < 16) { dcorr[lag] = double.NaN; continue; }
                double mx = sx / n, my = sy / n;
                double cov = sxy / n - mx * my;
                double vx = sxx / n - mx * mx, vy = syy / n - my * my;
                dcorr[lag] = (vx > 1e-9 && vy > 1e-9) ? cov / Math.Sqrt(vx * vy) : double.NaN;
            }

            var sb = new StringBuilder();
            sb.Append("FLOOR ").Append(gridN).Append("x").Append(gridN)
              .Append(" m, ").Append(found).Append(" columns with a floor");
            sb.Append("\n  step between adjacent metres: mean ").Append((sumStep / nStep).ToString("0.00"))
              .Append(" m, p90 ").Append(steps[(int)(nStep * 0.90)].ToString("0.00"))
              .Append(" m, p99 ").Append(steps[(int)(nStep * 0.99)].ToString("0.00"))
              .Append(" m, max ").Append(maxStep.ToString("0.00")).Append(" m");
            sb.Append("\n  steps >=1 m (a climb, not a stride): ")
              .Append((100.0 * bigSteps / nStep).ToString("0.0")).Append("%");

            // *** CAN A ROVER GET THROUGH? ***
            // Owner, 2026-10-11: *"i also need the ability for players to drive through the
            // caves"*. That is a pass/fail requirement, so it gets a pass/fail number
            // instead of an adjective.
            //
            // A share of gentle steps is NOT the measurement, because a floor can be 90%
            // smooth and still be undrivable if the rough 10% forms a fence across it. What
            // matters is a CONNECTED route, so this flood-fills the drivable columns and
            // reports the largest patch.
            var drivable = new bool[gridN * gridN];
            int drivableN = 0;
            for (int j = 0; j < gridN; j++)
            for (int i = 0; i < gridN; i++)
            {
                float h0 = h[j * gridN + i];
                if (float.IsNaN(h0)) continue;
                bool ok = true;
                for (int dj = -1; dj <= 1 && ok; dj++)
                for (int di = -1; di <= 1 && ok; di++)
                {
                    if (di == 0 && dj == 0) continue;
                    int ii = i + di, jj = j + dj;
                    if (ii < 0 || jj < 0 || ii >= gridN || jj >= gridN) continue;
                    float h1 = h[jj * gridN + ii];
                    if (float.IsNaN(h1)) { ok = false; break; }
                    if (Math.Abs(h1 - h0) > RoverStepM) ok = false;
                }
                if (ok) { drivable[j * gridN + i] = true; drivableN++; }
            }

            int best = 0;
            if (drivableN > 0)
            {
                var seen = new bool[gridN * gridN];
                var stack = new int[gridN * gridN];
                for (int k0 = 0; k0 < gridN * gridN; k0++)
                {
                    if (!drivable[k0] || seen[k0]) continue;
                    int sp = 0, size = 0;
                    stack[sp++] = k0; seen[k0] = true;
                    while (sp > 0)
                    {
                        int k1 = stack[--sp]; size++;
                        int ci = k1 % gridN, cj = k1 / gridN;
                        for (int dj = -1; dj <= 1; dj++)
                        for (int di = -1; di <= 1; di++)
                        {
                            if (di == 0 && dj == 0) continue;
                            int ii = ci + di, jj = cj + dj;
                            if (ii < 0 || jj < 0 || ii >= gridN || jj >= gridN) continue;
                            int k2 = jj * gridN + ii;
                            if (!drivable[k2] || seen[k2]) continue;
                            seen[k2] = true; stack[sp++] = k2;
                        }
                    }
                    if (size > best) best = size;
                }
            }
            sb.Append("\n  DRIVABLE (steps <= ").Append(RoverStepM.ToString("0.0")).Append(" m): ")
              .Append((100.0 * drivableN / (gridN * gridN)).ToString("0.0"))
              .Append("% of columns, largest connected patch ").Append(best).Append(" m2")
              .Append(" of ").Append(gridN * gridN).Append(" m2");
            sb.Append("\n  height autocorr (shape, NOT the verdict):");
            for (int lag = 1; lag <= 8; lag++)
            {
                sb.Append(" ").Append(lag).Append("m=");
                sb.Append(double.IsNaN(corr[lag]) ? "--" : corr[lag].ToString("0.00"));
            }
            sb.Append("\n  DETRENDED autocorr (this is the verdict):");
            for (int lag = 1; lag <= 8; lag++)
            {
                sb.Append(" ").Append(lag).Append("m=");
                sb.Append(double.IsNaN(dcorr[lag]) ? "--" : dcorr[lag].ToString("0.00"));
            }
            sb.Append("\n  VERDICT: ");
            double c4 = dcorr[4], c3 = dcorr[3], c5 = dcorr[5];
            bool peak4 = !double.IsNaN(c4) && !double.IsNaN(c3) && !double.IsNaN(c5)
                         && c4 > c3 && c4 > c5 && c4 > 0.10;
            sb.Append(peak4
                ? "a 4 m periodicity IS present in the detrended floor -- consistent with coarse-pass sphere teeth (0.65 leaves diagonal neighbours unmerged)"
                : "no 4 m periodicity in the detrended floor -- the obstruction is FURNISHING (dripstone/breakdown), not the coarse lattice");

            string outp = sb.ToString();
            Caverns.Log("roomprobe floor: " + outp.Replace("\n", " ;; "));
            return outp;
        }
    }
}
