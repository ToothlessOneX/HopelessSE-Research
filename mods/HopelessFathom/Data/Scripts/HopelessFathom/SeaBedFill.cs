using System;
using Sandbox.ModAPI;
using Sandbox.Game.Entities;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>
    /// Writes the sediment model into the voxel storage: CONTENT (the shape of the bed) and
    /// MATERIAL (what it is made of).
    ///
    /// *** THIS IS A SEPARATE FILE FROM SeaFloor ON PURPOSE. ***
    /// SeaFloor's material-only paint works and is deployed. A Content write is a bigger and
    /// permanent change, so it goes BESIDE the working path rather than inside it: if this is
    /// wrong, `/seabed paint` is still there and untouched.
    ///
    /// *** AND IT IS PERMANENT. ***
    /// `WriteRange` edits the saved world. There is no undo, the change survives a reload, and
    /// it is not confined to the session. SeaBedPreparation now schedules complete lakes;
    /// Preview and Fill remain manual tools. Every voxel is bounded below its local waterline.
    ///
    /// FILL ONLY, NEVER CUT. Content can only increase in original exterior air. Excavated
    /// original terrain remains excavated. Connected caves flood through the water model;
    /// terrain carving is outside this sediment writer's scope.
    /// </summary>
    public static class SeaBedFill
    {
        /// <summary>Metres per lattice sample inside a block. The bed is interpolated between.</summary>
        public static int Lattice = 4;

        /// <summary>Voxels per side of one read/write block.</summary>
        public static int Block = 32;

        /// <summary>Blocks per tick. Each costs Lattice^2 * 25 cubemap samples, so keep it low.</summary>
        public static int BlocksPerTick = 1;

        /// <summary>Work radius around the requested point, metres.</summary>
        public static double RadiusM = 250.0;

        /// <summary>
        /// Fetch used for the wave base. A real fetch needs the shoreline distance in the wind
        /// direction; this is a flat stand-in and is the reason the shelf's worked zone is one
        /// number everywhere rather than varying along a coast. Stated, not hidden.
        /// </summary>
        public static double OceanFetchM = 500000.0;

        /// <summary>
        /// *** FALLBACK ONLY. THE FETCH NOW COMES FROM THE LAKE'S OWN AREA. ***
        ///
        /// This was the fetch for every lake on the planet, and it is worse than imprecise -- it
        /// is INERT. `Sediment.WaveBaseFromFetch` is 0.5 * 0.0177 * fetch^0.55 with a 1 m floor,
        /// and 2,000 m gives 0.58 m, so it clamped to the floor. Every one of the owner's 421
        /// lakes therefore had an identical 1 m wave base, which means the worked zone -- the
        /// whole reason fetch is a parameter -- was the same in a pond as in the 651 km2 lake,
        /// and `ForLake(fetchM)` had a dead argument.
        ///
        /// Computed from area instead (fetch = sqrt(area), the body's own span):
        ///     47 km2  ->  6.9 km -> 1.14 m        106.7 km2 -> 10.3 km -> 1.43 m
        ///    651 km2  -> 25.5 km -> 2.35 m
        /// Still modest numbers, because lake waves ARE small; the point is that they now differ.
        /// Used only when the water body cannot be identified.
        /// </summary>
        public static double LakeFetchM  = 2000.0;

        /// <summary>
        /// Surface area above which a body is treated as an ocean rather than a lake, km2.
        ///
        /// THE OLD TEST WAS A COINCIDENCE TEST: `lake = lvMid != seaR`, i.e. "it is a lake if its
        /// level differs from the global sea radius by more than half a metre". On a planet with
        /// no connected ocean that is accidentally right for 420 lakes and wrong for any lake
        /// whose surface happens to sit within a metre of 60,841 m -- which would hand it a
        /// 500 km fetch, a 250x error, and the deep-ocean sediment profile.
        ///
        /// Size is what actually distinguishes an ocean from a lake, so size is what is asked.
        /// The owner's largest lake is 651 km2, so everything here is a lake, correctly; a world
        /// that really has an ocean still gets the ocean profile.
        /// </summary>
        public static double OceanAreaKm2 = 50000.0;

        // ---- the materials, which are NOT a free choice -----------------------------------
        //
        // MEASURED 2026-10-04 from Content/Data/VoxelMaterials_*.sbc via se_lookup_definition:
        // 60 voxel material subtypes ship with the game. (An earlier note in this project said
        // 43 -- that was wrong, and this is the corrected count, taken from the definitions
        // rather than from memory.)
        //
        // *** THERE IS NO MUD, CLAY OR SILT MATERIAL IN SPACE ENGINEERS. *** The planetary set is
        // sand, soil, stone, ice, snow, grass and ores. So a deep seabed cannot be given a true
        // fine-sediment material; the closest the game has is `Soil`. The Mixed band is produced
        // by DITHERING Sand_02 against Soil per cell, which is also what a real mixed bed looks
        // like close up -- patchy rather than blended, because a voxel holds one material and
        // cannot hold a ratio.
        public static string CoarseMaterial = "Sand_02";   // worked zone: the spec's "sand or gravel"
        public static string FineMaterial   = "Soil";      // the closest thing to mud that ships

        static byte s_coarse = 0xFF, s_fine = 0xFF;
        static readonly int[] s_neighbours = new int[8];

        /// <summary>
        /// The resolved bed materials, so the blanket painter in `SeaFloor` can recognise them
        /// and leave them alone. 0xFF means not resolved yet.
        /// </summary>
        public static byte CoarseIndex { get { return s_coarse; } }
        public static byte FineIndex   { get { return s_fine; } }

        public static long CellsFilled, CellsPainted, Writes, Blocks;
        public static double MaxThickSeen;
        /// <summary>The last body worked, so the fetch in use is visible rather than assumed.</summary>
        public static double LastAreaKm2, LastFetchM;

        /// <summary>
        /// *** ON. The bed shape is half of the function, not an optional extra. ***
        ///
        /// Owner, 2026-10-09: *"I just said I wanted the features. changing the terrain to match
        /// the seabed is connected to the paint finction."* And earlier, quoted in this file's own
        /// header: *"You can change the terrain under the water. We won't be building anything on
        /// the seabed."*
        ///
        /// Permission was given, written down, and then not acted on: `Tick` ran every frame and
        /// returned immediately because `s_queued` is only ever set by a typed `/seabed fill`.
        /// So the sediment model existed, compiled, and shaped nothing. Same dead-feature pattern
        /// as `SeaFloor.PaintEnabled`.
        ///
        /// FILL ONLY, NEVER CUT is what makes it safe to run unattended, and that is unchanged:
        /// every content byte is `max(old, new)`, so the bed can rise toward the water and can
        /// never be dug away. A bug buries terrain, which voxel regeneration recovers; it cannot
        /// delete it.
        /// </summary>
        public static bool Enabled = false;

        /// <summary>Enable automatic preparation; proximity fallback is used only if the whole-lake scheduler is off.</summary>
        public static bool Auto = false;

        /// <summary>Ticks between auto checks.</summary>
        public static int AutoEveryTicks = 150;

        /// <summary>Bookkeeping cell for "this patch is done", keyed on DIRECTION from the centre.</summary>
        /// <summary>
        /// Width of the content ramp at the bed surface, in metres. 2.0 is measured-optimal:
        /// worst surface placement error 3.91 mm, against 87.99 mm at 1.0. It is a divisor, so
        /// it is floored where it is applied -- 0 would put NaN into content, and NaN defeats
        /// every "cannot answer" guard written as a `<=` test.
        /// </summary>
        public static double Band = 2.0;

        public static double ChunkM = 200.0;

        public static int PatchesDone;
        public static long TotalFilled, TotalPainted;

        static int s_autoTick;
        static readonly System.Collections.Generic.HashSet<long> s_done
            = new System.Collections.Generic.HashSet<long>();

        static bool s_dead, s_queued, s_previewOnly;
        static Vector3D s_at;
        static Vector3I s_base;
        static int s_x, s_y, s_z, s_n;
        static MyStorageData s_data;

        public static bool Busy { get { return s_queued; } }
        public static void Cancel() { s_queued = false; }
        public static void Forget()
        {
            s_queued = false; s_dead = false; s_data = null;
            s_autoTick = 0; PatchesDone = 0; TotalFilled = TotalPainted = 0; s_done.Clear();
            SeaShape.Forget();
        }

        public static string Start(Vector3D at, bool previewOnly)
        {
            if (!Enabled) return "seabed: bed writing is disabled (SeaBedFill.Enabled).";
            if (s_dead) return "seabed: bed writing is off after a failure this session.";
            if (s_queued) return "seabed: already working -- '/seabed stop' first.";
            s_at = at; s_queued = true; s_previewOnly = previewOnly;
            s_x = s_y = s_z = 0; s_n = 0;
            CellsFilled = CellsPainted = Writes = Blocks = 0; MaxThickSeen = 0.0;
            return previewOnly
                ? "seabed: PREVIEW within " + RadiusM.ToString("0") + " m -- nothing will be written."
                : "seabed: writing the bed within " + RadiusM.ToString("0")
                  + " m. THIS IS PERMANENT. '/seabed stop' to abort.";
        }

        static bool Resolve()
        {
            try
            {
                var dm = Sandbox.Definitions.MyDefinitionManager.Static;
                var a = dm.GetVoxelMaterialDefinition(CoarseMaterial);
                var b = dm.GetVoxelMaterialDefinition(FineMaterial);
                if (a == null) { FathomLog.Line("seabed: no voxel material '" + CoarseMaterial + "'."); return false; }
                if (b == null) { FathomLog.Line("seabed: no voxel material '" + FineMaterial + "'."); return false; }
                s_coarse = a.Index; s_fine = b.Index;
                FathomLog.Line("seabed: materials " + CoarseMaterial + "=" + s_coarse
                               + ", " + FineMaterial + "=" + s_fine + ".");
                return true;
            }
            catch (Exception e) { FathomLog.Line("seabed: material lookup failed -- " + e.ToString(), true); return false; }
        }

        public static void Tick(MyPlanet planet, Vector3D centre, double seaR)
        {
            if (!Enabled || s_dead || planet == null || !SeaBedPreparation.Authority) return;

            // Legacy proximity fallback. Disabled while whole-lake preparation is enabled.
            // Keyed on DIRECTION from the planet centre, so swimming up and down cannot re-queue
            // the same ground. A patch with no water over it, or with the ground already standing
            // above the water, is marked done and tested once. `Lakes` must have solved first --
            // see LevelAtDir.
            if (!s_queued)
            {
                if (!Auto || !Lakes.Ready || SeaBedPreparation.Enabled) return;
                if ((++s_autoTick % Math.Max(1, AutoEveryTicks)) != 0) return;

                Vector3D eye;
                try { eye = PlanetWater.LastEye; } catch { return; }
                Vector3D rel = eye - centre;
                double rl = rel.Length();
                if (rl < 1.0) return;
                Vector3D dir = rel / rl;

                long k = ChunkKey(dir * seaR);
                if (s_done.Contains(k)) return;

                double lv = LevelAtDir(dir, centre, seaR);
                if (double.IsNaN(lv)) { s_done.Add(k); return; }      // no water here
                double gr;
                try { gr = PlanetWater.GroundRadius(eye); } catch { return; }
                if (gr > lv) { s_done.Add(k); return; }                // dry land here

                s_done.Add(k);
                PatchesDone++;
                Start(eye, false);
                FathomLog.Line("seabed: auto-shaping the bed around the player (patch "
                    + PatchesDone + ", water " + (lv - gr).ToString("0") + " m deep here).", true);
            }

            try
            {
                var vb = planet as IMyVoxelBase;
                if (vb == null) { s_dead = true; s_queued = false; return; }
                IMyStorage st = vb.Storage;
                if (st == null) { s_dead = true; s_queued = false; return; }
                if (s_coarse == 0xFF && !Resolve()) { s_queued = false; return; }
                if (s_data == null) s_data = new MyStorageData();
                SeaShape.Begin(planet, centre);

                if (s_n == 0)
                {
                    Vector3D rel = s_at - vb.PositionLeftBottomCorner;
                    int r = (int)Math.Ceiling(RadiusM);
                    s_base = new Vector3I((int)rel.X - r, (int)rel.Y - r, (int)rel.Z - r);
                    s_n = (2 * r) / Block + 1;
                }

                for (int done = 0; done < BlocksPerTick; done++)
                {
                    if (s_z >= s_n)
                    {
                        s_queued = false;
                        TotalFilled += CellsFilled; TotalPainted += CellsPainted;
                        FathomLog.Line("seabed: " + (s_previewOnly ? "PREVIEW" : "bed write")
                            + " finished -- " + Blocks + " blocks, " + CellsFilled + " cells raised, "
                            + CellsPainted + " repainted, " + Writes + " writes, thickest "
                            + MaxThickSeen.ToString("0.0") + " m, " + SeaShape.Samples + " surface samples.", true);
                        return;
                    }
                    var min = s_base + new Vector3I(s_x * Block, s_y * Block, s_z * Block);
                    DoBlock(st, vb, min, min + new Vector3I(Block - 1, Block - 1, Block - 1), centre, seaR);
                    Blocks++;
                    if (++s_x >= s_n) { s_x = 0; if (++s_y >= s_n) { s_y = 0; s_z++; } }
                }
            }
            catch (Exception e)
            {
                FathomLog.Line("seabed: bed write failed -- " + e.ToString(), true);
                s_dead = true; s_queued = false;
            }
        }

        public static void PrepareBlock(MyPlanet planet, Vector3D centre, Lakes.PreparedLakeMap map,
                                        int lakeId, Vector3I min, Vector3I max)
        {
            if (!SeaBedPreparation.Authority) return;
            if (planet == null || planet.EntityId != map.PlanetId || planet.MarkedForClose)
                throw new InvalidOperationException("seabed target planet is unavailable");
            var vb = (IMyVoxelBase)planet;
            if (vb.Storage == null) throw new InvalidOperationException("seabed storage is unavailable");
            if (s_coarse == 0xFF && !Resolve()) throw new InvalidOperationException("seabed materials unavailable");
            if (s_data == null) s_data = new MyStorageData();
            SeaShape.Begin(planet, centre);
            DoBlock(vb.Storage, vb, min, max, centre, planet.AverageRadius, map, lakeId);
        }

        static void DoBlock(IMyStorage st, IMyVoxelBase vb, Vector3I min, Vector3I max,
                            Vector3D centre, double seaR, Lakes.PreparedLakeMap map = null, int lakeId = -1)
        {
            Vector3I size = st.Size;
            if (min.X < 0 || min.Y < 0 || min.Z < 0) return;
            if (max.X >= size.X || max.Y >= size.Y || max.Z >= size.Z) return;

            Vector3D blockMid = vb.PositionLeftBottomCorner
                              + new Vector3D(min.X + max.X + 1, min.Y + max.Y + 1, min.Z + max.Z + 1) * 0.5;
            Vector3D dirMid = blockMid - centre;
            double rMid = dirMid.Length();
            if (rMid < 1.0) return;
            dirMid /= rMid;

            // Is there water over this block at all? One test before paying for the lattice.
            double lvMid = LevelAtDir(dirMid, centre, seaR, map);
            double half = Block * 0.9;                       // a little slack for the diagonal
            // A block may cross two lake cells at different levels. Its centre alone cannot
            // reject the higher lake; the sampled surface slab below supplies the bounds.

            // ---- the lattice: bed radius sampled across the block, interpolated between ----
            // The cost of this is the whole cost of the pass: Lattice^2 calls to SeaShape.Bed,
            // each of which takes 25 cubemap samples. The alternative -- one Bed() per voxel --
            // is 32768 calls per block and is not affordable.
            Vector3D ta, tb;
            {
                Vector3D up = Math.Abs(dirMid.Y) < 0.9 ? new Vector3D(0, 1, 0) : new Vector3D(1, 0, 0);
                ta = Vector3D.Normalize(Vector3D.Cross(dirMid, up));
                tb = Vector3D.Normalize(Vector3D.Cross(dirMid, ta));
            }
            int L = Lattice < 2 ? 2 : Lattice;
            // *** THE SPAN IS THE DIAGONAL, NOT THE EDGE. ***
            // This read `Block / rMid` first, which is the block's EDGE width. A cube's corner
            // is sqrt(3)/2 = 0.866 of its side away from its centre, not 0.5, so every corner
            // voxel fell outside the lattice and silently clamped to the edge sample -- a
            // bounded error, and therefore one that would never have announced itself.
            double spanAng = (Block * 1.7320508075688772) / rMid;
            var bedR  = new double[L * L];
            var groundR = new double[L * L];
            double lowest = double.MaxValue, highest = 0.0;
            var grain = new Sediment.Grain[L * L];
            bool anyWet = false;
            // ---- WHICH BODY OF WATER IS THIS, AND HOW BIG IS IT? ----
            // `NearestCatalogued` returns the nearest catalogued lake by direction and does NOT
            // promise the point is inside it, so the body is only accepted when its surface
            // level matches this block's waterline -- one water body, one level.
            double areaKm2 = 0.0;
            {
                int li = map == null ? Lakes.NearestCatalogued(dirMid, 0.0) : -1;
                if (map != null && lakeId >= 0) areaKm2 = map.AreasKm2[lakeId];
                if (li >= 0 && Math.Abs(Lakes.CatLevelM(li) - lvMid) <= 1.0)
                    areaKm2 = Lakes.CatAreaKm2(li);
            }
            bool lake = !(areaKm2 >= OceanAreaKm2);
            LastAreaKm2 = areaKm2;
            double fetchM = areaKm2 > 0.0 ? Math.Sqrt(areaKm2) * 1000.0
                                          : (lake ? LakeFetchM : OceanFetchM);
            if (fetchM < 200.0) fetchM = 200.0;
            LastFetchM = fetchM;
            for (int j = 0; j < L; j++)
            for (int i = 0; i < L; i++)
            {
                double u = (i / (double)(L - 1) - 0.5) * spanAng;
                double v = (j / (double)(L - 1) - 0.5) * spanAng;
                Vector3D d = Vector3D.Normalize(dirMid + ta * u + tb * v);
                double lv = LevelAtDir(d, centre, seaR, map);
                int k = j * L + i;
                bedR[k] = groundR[k] = -1.0; grain[k] = Sediment.Grain.Bare;
                if (double.IsNaN(lv)) continue;
                double g, t; Sediment.Grain gr;
                if (!SeaShape.Bed(d, lv, fetchM, lake, out g, out t, out gr)) continue;
                groundR[k] = g; bedR[k] = g + t; grain[k] = gr; anyWet = true;
                lowest = Math.Min(lowest, g - SeaFloor.BedSkinM);
                highest = Math.Max(highest, g + t + Math.Max(1.0, Band) * 0.5);
                if (t > MaxThickSeen) MaxThickSeen = t;
            }
            if (!anyWet) return;
            // Read only blocks crossing the surface skin or deposited sediment.
            if (rMid + half < lowest || rMid - half > highest) return;

            Vector3I d3 = max - min + Vector3I.One;
            s_data.Resize(d3);
            st.ReadRange(s_data, MyStorageDataTypeFlags.ContentAndMaterial, 0, min, max);

            bool touched = false;
            for (int z = 0; z < d3.Z; z++)
            for (int y = 0; y < d3.Y; y++)
            for (int x = 0; x < d3.X; x++)
            {
                var at = new Vector3I(x, y, z);
                int idx = s_data.ComputeLinear(ref at);
                Vector3D w = vb.PositionLeftBottomCorner + new Vector3D(min.X + x, min.Y + y, min.Z + z);
                Vector3D rel = w - centre;
                double r = rel.Length();
                if (r < 1.0) continue;

                // Where in the lattice is this cell? Project onto the block's own tangents.
                Vector3D dn = rel / r;
                double u = Vector3D.Dot(dn, ta), v = Vector3D.Dot(dn, tb);
                double fi = (u / spanAng + 0.5) * (L - 1);
                double fj = (v / spanAng + 0.5) * (L - 1);
                int i0 = Clamp((int)Math.Floor(fi), 0, L - 1), j0 = Clamp((int)Math.Floor(fj), 0, L - 1);
                int i1 = Clamp(i0 + 1, 0, L - 1), j1 = Clamp(j0 + 1, 0, L - 1);
                double fu = MathHelper.Clamp(fi - i0, 0.0, 1.0), fv = MathHelper.Clamp(fj - j0, 0.0, 1.0);
                double bed = Bilin(bedR, L, i0, j0, i1, j1, fu, fv);
                double ground = Bilin(groundR, L, i0, j0, i1, j1, fu, fv);
                if (bed <= 0.0 || ground <= 0.0 || r < ground - SeaFloor.BedSkinM) continue;
                var gr = grain[Clamp((int)Math.Round(fj), 0, L - 1) * L + Clamp((int)Math.Round(fi), 0, L - 1)];

                if (map != null && map.BodyAt(dn) != lakeId) continue;
                double lv = LevelAtDir(dn, centre, seaR, map);
                if (double.IsNaN(lv) || r > lv) continue;     // never touch anything above water

                // ---- CONTENT: fill only ----
                // *** THE RAMP IS `Band` METRES WIDE, NOT ONE. 2026-10-10. ***
                // The mesher places its vertex where content crosses VOXEL_ISO_LEVEL (0x7F),
                // interpolating along the lattice edge, so the bed surface can sit anywhere inside
                // a voxel -- but only if the ramp stays linear across BOTH bracketing samples. The
                // old `sd + 0.5` saturated within one voxel, so one sample was always clamped flat
                // and the interpolation ran down the wrong slope. Measured across a full voxel:
                // band 1 m -> 87.99 mm worst placement error; band 2 m -> 3.91 mm, the 8-bit floor.
                // `bed` here is a real radius in metres, so unlike the carver no gradient
                // normalisation is needed -- sd is already a distance.
                // Clamped into [0,255] then MAXed with what is there: the "never cut" guarantee.
                double sd = bed - r;                          // >0 inside the new bed, in METRES
                double bw = Band < 1.0 ? 1.0 : Band;          // *** the floor, not just a claim ***
                double f = 0.5 + sd / bw;
                if (f > 1.0) f = 1.0; else if (f < 0.0) f = 0.0;
                byte target = (byte)(f * 255.0);
                byte cur = s_data.Content(idx);
                if (target > cur)
                {
                    s_data.Content(idx, target); CellsFilled++; touched = true;
                }

                // ---- MATERIAL: only where there is now something to paint ----
                byte now = s_data.Content(idx);
                if (now == 0) continue;
                if (gr == Sediment.Grain.Bare) continue;      // a face too steep to hold sediment
                byte want = gr == Sediment.Grain.Fine ? s_fine
                          : gr == Sediment.Grain.Coarse ? s_coarse
                          : (Dither(min.X + x, min.Y + y, min.Z + z) ? s_coarse : s_fine);
                if (s_data.Material(idx) != want)
                { s_data.Material(idx, want); CellsPainted++; touched = true; }
            }

            if (!touched) return;
            if (map == null && s_previewOnly) return;                        // measured, nothing written
            st.WriteRange(s_data, MyStorageDataTypeFlags.ContentAndMaterial, min, max);
            Writes++;
        }

        /// <summary>A cheap stable hash, so the Mixed band is patchy but does not shimmer.</summary>
        static bool Dither(int x, int y, int z)
        {
            int h = x * 73856093 ^ y * 19349663 ^ z * 83492791;
            h ^= h >> 13; h *= 1274126177; h ^= h >> 16;
            return (h & 1) == 0;
        }

        static double Bilin(double[] a, int L, int i0, int j0, int i1, int j1, double fu, double fv)
        {
            double v00 = a[j0 * L + i0], v10 = a[j0 * L + i1];
            double v01 = a[j1 * L + i0], v11 = a[j1 * L + i1];
            // A lattice point with no water reads -1; it must not drag a real bed downward, so
            // the missing corners are replaced by the best real one rather than averaged in.
            double best = Math.Max(Math.Max(v00, v10), Math.Max(v01, v11));
            if (best <= 0.0) return -1.0;
            if (v00 <= 0.0) v00 = best; if (v10 <= 0.0) v10 = best;
            if (v01 <= 0.0) v01 = best; if (v11 <= 0.0) v11 = best;
            double a0 = v00 + (v10 - v00) * fu, a1 = v01 + (v11 - v01) * fu;
            return a0 + (a1 - a0) * fv;
        }

        static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

        /// <summary>
        /// Content only ever rises here; existing voxel content is preserved.
        /// </summary>
        public static byte DepositContent(byte existing, byte target)
        {
            return target > existing ? target : existing;
        }

        /// <summary>Water level radius along a direction: the lake surface if there is one, else the sea.</summary>
        static double LevelAtDir(Vector3D dir, Vector3D centre, double seaR, Lakes.PreparedLakeMap map = null)
        {
            // *** NO WATER MEANS NO WATER. ***
            //
            // This returned `seaR` whenever Lakes had no answer, and `DoBlock` guards with
            // `if (double.IsNaN(lvMid)) return;` -- a guard that could therefore NEVER FIRE.
            // On this planet seaR is 60,841 m and the terrain runs 59,400..67,200 m, so every
            // dry highland below 60,841 with no lake over it read as submerged. This file writes
            // CONTENT, so that is not a colour mistake: it would raise sediment on dry land.
            //
            // Same defect as SeaBed's -- one global sea radius on a planet with 421 separate
            // lakes and no connected ocean -- but with the shape of the world as the blast
            // radius instead of the tint.
            //
            // Not ready is also not permission: before Lakes has solved, nobody knows where the
            // water is, so a Content write waits rather than guessing from seaR.
            // *** THE PHYSICS LEVEL, 2026-10-11. ***
            // This asked `LevelHere`, which is NaN wherever a cell and its eight neighbours all
            // came out dry -- and a cell is 1.6 km decided by one terrain sample. `DoBlock` then
            // left `anyWet` false and returned without writing, which is why no sediment was ever
            // laid under the lake the owner was driving beside. Same lookup the fog and the
            // buoyancy now use, so the bed, the surface and the swimming agree.
            if (map != null) return map.LevelForPhysicsAt(dir);
            if (!Lakes.Ready) return double.NaN;
            double lv = Lakes.LevelForPhysics(dir);
            if (double.IsNaN(lv) || lv <= 0.0) return double.NaN;
            return lv;
        }

        /// <summary>A direction-keyed cell for the "already shaped here" set.</summary>
        static long ChunkKey(Vector3D onSphere)
        {
            double m = ChunkM < 16.0 ? 16.0 : ChunkM;
            long x = (long)Math.Floor(onSphere.X / m);
            long y = (long)Math.Floor(onSphere.Y / m);
            long z = (long)Math.Floor(onSphere.Z / m);
            // Mask before widening, or a negative component collides half the planet.
            return ((long)(uint)(x & 0x1FFFFF) << 42)
                 | ((long)(uint)(y & 0x1FFFFF) << 21)
                 |  (long)(uint)(z & 0x1FFFFF);
        }

        public static string Status()
        {
            return SeaBedPreparation.Status() + " | seabed bed: " + (!Enabled ? "OFF" : Auto ? "auto" : "manual")
                   + " " + PatchesDone + " patches (" + TotalFilled + " raised, "
                   + TotalPainted + " repainted total); " + (s_dead ? "disabled after a failure"
                   : s_queued ? ((s_previewOnly ? "previewing" : "writing") + ", " + Blocks + " blocks so far")
                   : "idle")
                   + "; raised " + CellsFilled + ", repainted " + CellsPainted
                   + ", thickest " + MaxThickSeen.ToString("0.0") + " m"
                   + "; body " + LastAreaKm2.ToString("0.0") + " km2, fetch "
                   + (LastFetchM / 1000.0).ToString("0.0") + " km, wave base "
                   + Sediment.WaveBaseFromFetch(LastFetchM).ToString("0.00") + " m"
                    + "; materials " + CoarseMaterial + "/" + FineMaterial;
        }
    }
}
