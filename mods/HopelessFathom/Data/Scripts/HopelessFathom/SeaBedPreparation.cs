using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>
    /// Prepares complete lake beds from a captured lake map. Camera position is never a work
    /// trigger. Voxel writes stay on the simulation thread and progress is saved with the world.
    /// </summary>
    public static class SeaBedPreparation
    {
        public static bool Enabled = false;
        public static double MillisecondsPerTick = 4.0;
        public static int MaxStepsPerTick = 128;
        public static double TileMetres = 64.0;
        static bool s_paused;
        static int s_nextJob, s_ticks;
        static int s_discoveryTicks;
        static MyPlanet s_probe;
        static readonly HashSet<IMyEntity> s_entities = new HashSet<IMyEntity>();
        static readonly List<Job> s_jobs = new List<Job>();
        static readonly Stopwatch s_watch = new Stopwatch();

        public static bool Authority
        {
            get { return MyAPIGateway.Session != null && MyAPIGateway.Session.IsServer; }
        }

        public static MyPlanet ProbePlanet(MyPlanet bound)
        {
            // Lakes currently exposes one live map. Keep that map on the renderer's planet;
            // when no renderer is bound, a server can still prepare registered water planets.
            if (bound != null) return bound;
            // This probe now serves only the lake-water solver on servers without a local camera.
            if (!Authority) return null;
            if (s_probe != null && !s_probe.MarkedForClose
                && Water.BodyFor(s_probe.EntityId) != null) return s_probe;
            s_probe = null;
            if (--s_discoveryTicks > 0 || MyAPIGateway.Entities == null) return null;
            s_discoveryTicks = 300;
            s_entities.Clear();
            MyAPIGateway.Entities.GetEntities(s_entities, null);
            foreach (IMyEntity entity in s_entities)
            {
                var planet = entity as MyPlanet;
                if (planet == null || planet.MarkedForClose
                    || Water.BodyFor(planet.EntityId) == null) continue;
                if (s_probe == null || planet.EntityId < s_probe.EntityId) s_probe = planet;
            }
            s_entities.Clear();
            return s_probe;
        }

        sealed class Job
        {
            public MyPlanet Planet;
            public Vector3D Centre;
            public Lakes.PreparedLakeMap Map;
            public List<int>[] Cells;
            public string Signature;
            public int Lake, Cell, Tile, BlockIndex;
            public Vector3I BlockMin, BlockCount;
            public bool HaveTile, HaveBlocks, Failed;
            /// <summary>
            /// The sampled ground-radius range of the CURRENT tile, with the tile it was measured
            /// for. `PlanSlice` is re-entered for every radial subdivision of the same tile, so
            /// this is measured once per tile rather than once per slice.
            /// </summary>
            /// *** THE KEY IS CELL AND TILE, NOT TILE. *** `Tile` is an index WITHIN a cell and
            /// restarts at 0 in the next one, so keying on it alone would hand the next cell the
            /// previous cell's ground range -- a stale radial window, on the other side of the
            /// planet, with nothing to show it was wrong.
            public int GroundCell = -1, GroundTile = -1;
            public double GroundMin, GroundMax;
            public readonly Stack<Vector2D> Slices = new Stack<Vector2D>();
            public long Blocks, Tiles;
            public readonly HashSet<Vector3I> Recent = new HashSet<Vector3I>();
            public readonly Queue<Vector3I> RecentOrder = new Queue<Vector3I>();
            public bool Complete { get { return Lake >= Cells.Length; } }
            // v4: the wet/dry rule changed on 2026-10-11 (basin level, not the wet-cell grid), so
            // every v3 completion record describes coverage this build would not produce.
            public string File { get { return "SeabedPreparation-v4-" + Map.PlanetId + ".txt"; } }
        }

        public static void Tick(MyPlanet candidate)
        {
            if (!Enabled || !SeaBedFill.Enabled || !SeaBedFill.Auto || !Authority || s_paused) return;
            s_ticks++;
            if (candidate != null)
            {
                var map = Lakes.CopyPreparedMap(candidate);
                if (map != null) EnsureJob(candidate, map);
            }
            // Explicit tools have priority and keep their own counters/preview semantics.
            if (SeaBedFill.Busy || SeaFloor.Painting) return;
            s_watch.Restart();
            int steps = 0;
            int first = s_jobs.Count == 0 ? 0 : s_nextJob % s_jobs.Count;
            for (int n = 0; n < s_jobs.Count; n++)
            {
                int i = (first + n) % s_jobs.Count;
                Job job = s_jobs[i];
                if (job.Complete || job.Failed || job.Planet == null || job.Planet.MarkedForClose) continue;

                try
                {
                    // Finish each whole lake in order; walking away cannot cancel its work.
                    do
                    {
                        Step(job);
                        steps++;
                    }
                    while (!job.Complete && steps < Math.Max(1, MaxStepsPerTick)
                           && s_watch.Elapsed.TotalMilliseconds < Math.Max(0.25, MillisecondsPerTick));
                }
                catch (Exception e)
                {
                    // The cursor still names the uncommitted block. A retry cannot skip it.
                    job.Failed = true;
                    FathomLog.Line("seabed preparation paused on " + job.Planet.StorageName
                        + ": " + e.ToString() + ". /seabed prepare retries this block.", true);
                }
                if (steps >= Math.Max(1, MaxStepsPerTick)
                    || s_watch.Elapsed.TotalMilliseconds >= Math.Max(0.25, MillisecondsPerTick))
                { s_nextJob = (i + 1) % s_jobs.Count; break; }
            }
        }

        static void EnsureJob(MyPlanet planet, Lakes.PreparedLakeMap map)
        {
            for (int i = 0; i < s_jobs.Count; i++)
            {
                Job old = s_jobs[i];
                if (old.Map.PlanetId != planet.EntityId) continue;
                if (!ReferenceEquals(old.Planet, planet))
                {
                    old.Planet = planet;
                    old.Centre = planet.PositionComp.GetPosition() + planet.PositionComp.LocalAABB.Center;
                    old.HaveTile = old.HaveBlocks = false; old.Slices.Clear(); old.BlockIndex = 0;
                    old.Recent.Clear(); old.RecentOrder.Clear(); old.Failed = false;
                }
                if (ReferenceEquals(old.Map, map) && s_ticks % 120 != 0) return;
                string signature = Signature(planet, map);
                if (signature == old.Signature) { old.Map = map; return; }
                s_jobs[i] = CreateJob(planet, map);
                return;
            }
            s_jobs.Add(CreateJob(planet, map));
        }

        static Job CreateJob(MyPlanet planet, Lakes.PreparedLakeMap map)
        {
            var job = new Job();
            job.Planet = planet;
            job.Centre = planet.PositionComp.GetPosition() + planet.PositionComp.LocalAABB.Center;
            job.Map = map;
            job.Cells = new List<int>[map.AreasKm2.Length];
            for (int b = 0; b < job.Cells.Length; b++) job.Cells[b] = new List<int>();
            for (int cell = 0; cell < Lakes.W * Lakes.H; cell++)
            {
                int body; double level;
                if (map.TryCell(cell, out body, out level)) job.Cells[body].Add(cell);
            }
            job.Signature = Signature(planet, map);
            Load(job);
            FathomLog.Line("seabed preparation: " + planet.StorageName + ", " + job.Cells.Length
                + " whole lakes queued; " + job.Lake + " already complete. Independent of player position.", true);
            return job;
        }

        static void Step(Job job)
        {
            if (job.Complete) return;
            if (job.Cell >= job.Cells[job.Lake].Count)
            {
                job.Lake++; job.Cell = job.Tile = job.BlockIndex = 0;
                job.HaveTile = job.HaveBlocks = false; job.Slices.Clear();
                job.Recent.Clear(); job.RecentOrder.Clear();
                FathomLog.Line("seabed preparation: " + job.Planet.StorageName + " " + job.Lake
                    + "/" + job.Cells.Length + " lakes complete.", true);
                return;
            }
            int cell = job.Cells[job.Lake][job.Cell];
            int rows, columns;
            TileCounts(job.Planet.MaximumRadius, cell / Lakes.W, out rows, out columns);
            if (job.Tile >= rows * columns)
            {
                job.Cell++; job.Tile = job.BlockIndex = 0;
                job.HaveTile = job.HaveBlocks = false; job.Slices.Clear();
                return;
            }
            if (!job.HaveTile)
            {
                int body; double level;
                if (!job.Map.TryCell(cell, out body, out level)) { NextTile(job); return; }
                double inner = Math.Max(1.0, job.Planet.MinimumRadius - SeaFloor.BedSkinM - SeaBedFill.Block);
                if (level < inner) { NextTile(job); return; }
                job.Slices.Push(new Vector2D(inner, level));
                job.HaveTile = true;
                return;
            }
            if (!job.HaveBlocks)
            {
                if (job.Slices.Count == 0) { NextTile(job); return; }
                PlanSlice(job, cell, rows, columns);
                return; // each provider query is a separate budgeted step
            }
            int total = job.BlockCount.X * job.BlockCount.Y * job.BlockCount.Z;
            if (job.BlockIndex >= total) { job.HaveBlocks = false; return; }
            int x = job.BlockIndex % job.BlockCount.X;
            int y = (job.BlockIndex / job.BlockCount.X) % job.BlockCount.Y;
            int z = job.BlockIndex / (job.BlockCount.X * job.BlockCount.Y);
            int block = Math.Max(4, SeaBedFill.Block);
            Vector3I min = job.BlockMin + new Vector3I(x * block, y * block, z * block);
            if (!job.Recent.Contains(min))
            {
                SeaBedFill.PrepareBlock(job.Planet, job.Centre, job.Map, job.Lake, min,
                                       min + new Vector3I(block - 1));
                job.Blocks++;
                job.Recent.Add(min); job.RecentOrder.Enqueue(min);
                if (job.RecentOrder.Count > 8192) job.Recent.Remove(job.RecentOrder.Dequeue());
            }
            job.BlockIndex++; // commit only after the block succeeds
        }

        static void NextTile(Job job)
        {
            job.Tile++; job.Tiles++; job.BlockIndex = 0;
            job.HaveTile = job.HaveBlocks = false; job.Slices.Clear();
        }

        /// <summary>All subdivisions exactly partition a map cell, including the poles/seam.</summary>
        public static void TileCounts(double radius, int row, out int rows, out int columns)
        {
            double size = Math.Max(16.0, TileMetres);
            double north = Math.PI * 0.5 - row * Math.PI / Lakes.H;
            double south = north - Math.PI / Lakes.H;
            double latitude = south > 0 ? south : north < 0 ? north : 0;
            rows = Math.Max(1, (int)Math.Ceiling(radius * Math.PI / Lakes.H / size));
            columns = Math.Max(1, (int)Math.Ceiling(radius * 2.0 * Math.PI / Lakes.W
                                                  * Math.Cos(latitude) / size));
        }

        public static Vector3D TileDirection(int cell, int rows, int columns, int tile, double u, double v)
        {
            int row = cell / Lakes.W, column = cell % Lakes.W;
            double lat = Math.PI * 0.5 - (row + ((tile / columns) + v) / rows) * Math.PI / Lakes.H;
            double lon = -Math.PI + (column + ((tile % columns) + u) / columns) * 2.0 * Math.PI / Lakes.W;
            double cl = Math.Cos(lat);
            return new Vector3D(cl * Math.Cos(lon), Math.Sin(lat), cl * Math.Sin(lon));
        }

        /// <summary>Conservative envelope of every point in an angular tile and radial interval.</summary>
        public static BoundingBoxD TileBounds(int cell, int rows, int columns, int tile, double inner, double outer)
        {
            double north = Math.PI * 0.5 - (cell / Lakes.W + (tile / columns) / (double)rows) * Math.PI / Lakes.H;
            double south = north - Math.PI / (Lakes.H * rows);
            double nearEquator = south > 0 ? south : north < 0 ? north : 0;
            // Travel along latitude then longitude. This angular path bounds chord distance
            // even across the longitude seam and at either pole; no terrain samples are used.
            double reach = outer * (Math.PI / (2.0 * Lakes.H * rows)
                         + Math.Cos(nearEquator) * Math.PI / (Lakes.W * columns)) + 0.001;
            Vector3D direction = TileDirection(cell, rows, columns, tile, 0.5, 0.5);
            Vector3D a = direction * inner, b = direction * outer;
            return new BoundingBoxD(Vector3D.Min(a, b) - new Vector3D(reach),
                                    Vector3D.Max(a, b) + new Vector3D(reach));
        }

        static Vector3I Floor(Vector3D p)
        { return new Vector3I((int)Math.Floor(p.X), (int)Math.Floor(p.Y), (int)Math.Floor(p.Z)); }
        static Vector3I Ceiling(Vector3D p)
        { return new Vector3I((int)Math.Ceiling(p.X), (int)Math.Ceiling(p.Y), (int)Math.Ceiling(p.Z)); }

        static void PlanSlice(Job job, int cell, int rows, int columns)
        {
            // What is left to prune against is the BED SURFACE, and a bed surface is a height
            // field. A radial slice can be dropped when it lies wholly outside the tile's own
            // ground range widened by `reach` -- the same margin the old test used. Missing a
            // sharp peak between samples now costs sediment on that peak, not a refilled cave.
            Vector2D slice = job.Slices.Peek(); // leave queued if any operation fails
            var vb = (IMyVoxelBase)job.Planet;
            if (vb.Storage == null) throw new InvalidOperationException("seabed storage is unavailable");
            int block = Math.Max(4, SeaBedFill.Block);
            Vector3D offset = job.Centre - vb.PositionLeftBottomCorner;
            BoundingBoxD box = TileBounds(cell, rows, columns, job.Tile, slice.X, slice.Y);
            box.Min += offset; box.Max += offset;

            double area = job.Map.AreasKm2[job.Lake];
            double fetch = Math.Max(200.0, Math.Sqrt(area) * 1000.0);
            var profile = area < SeaBedFill.OceanAreaKm2 ? Sediment.ForLake(fetch) : Sediment.ForOcean(fetch);
            // Calm + drape <= 2M; the average refused deposit <= 2M; apron <= 2M*share.
            // Include the ramp, skin and the writer's neighbouring lattice samples in the query.
            double reach = 2.0 * profile.MaxThickM * (1.0 + Math.Max(0.0, Sediment.ApronShare))
                         + Math.Max(1.0, SeaBedFill.Band) * 0.5 + Math.Max(0.0, SeaFloor.BedSkinM) + 3.0 * block;
            EnsureGroundRange(job, cell, rows, columns);
            if (slice.Y < job.GroundMin - reach || slice.X > job.GroundMax + reach)
            {
                // Wholly above or wholly below the bed surface anywhere in this tile, with no
                // surface close enough to contribute sediment or skin.
                SlicesPruned++;
                job.Slices.Pop(); return;
            }
            if (slice.Y - slice.X > block)
            {
                double mid = (slice.X + slice.Y) * 0.5;
                job.Slices.Pop();
                job.Slices.Push(new Vector2D(mid, slice.Y));
                job.Slices.Push(new Vector2D(slice.X, mid));
                return;
            }
            Vector3I size = vb.Storage.Size;
            job.BlockMin = new Vector3I(
                Math.Max(0, (int)Math.Floor(box.Min.X / block) * block),
                Math.Max(0, (int)Math.Floor(box.Min.Y / block) * block),
                Math.Max(0, (int)Math.Floor(box.Min.Z / block) * block));
            Vector3I end = new Vector3I(
                Math.Min(size.X - block, (int)Math.Floor(box.Max.X / block) * block),
                Math.Min(size.Y - block, (int)Math.Floor(box.Max.Y / block) * block),
                Math.Min(size.Z - block, (int)Math.Floor(box.Max.Z / block) * block));
            job.Slices.Pop();
            if (end.X < job.BlockMin.X || end.Y < job.BlockMin.Y || end.Z < job.BlockMin.Z) return;
            job.BlockCount = (end - job.BlockMin) / block + Vector3I.One;
            job.BlockIndex = 0; job.HaveBlocks = true;
        }

        /// <summary>Terrain samples taken per tile edge to bound its ground radius. 5x5 = 25.</summary>
        public static int GroundSamples = 5;
        public static long SlicesPruned, GroundProbes;

        /// <summary>
        /// The ground-radius range over one angular tile, measured once per tile.
        ///
        /// *** THE RANGE IS WIDENED BY THE SAMPLE SPACING'S WORTH OF SLOPE, NOT JUST BY `reach`. ***
        /// A 5x5 grid cannot see a ridge between its samples, so the min and max it returns are
        /// inside the true range. The caller adds `reach` (about 96 m here) on top, which is the
        /// margin that makes the prune conservative in practice; this records the probe count so
        /// an unexpectedly cheap prune is visible rather than assumed.
        /// </summary>
        static void EnsureGroundRange(Job job, int cell, int rows, int columns)
        {
            if (job.GroundTile == job.Tile && job.GroundCell == cell) return;
            int n = GroundSamples < 2 ? 2 : GroundSamples;
            double lo = double.MaxValue, hi = 0.0;
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                Vector3D dir = TileDirection(cell, rows, columns, job.Tile,
                                             i / (double)(n - 1), j / (double)(n - 1));
                Vector3D probe = job.Centre + dir * job.Planet.MaximumRadius;
                Vector3D surface;
                try { surface = job.Planet.GetClosestSurfacePointGlobal(ref probe); }
                catch { continue; }
                GroundProbes++;
                double r = (surface - job.Centre).Length();
                if (r < lo) lo = r;
                if (r > hi) hi = r;
            }
            if (lo > hi)
            {
                // Not one sample answered. Prune NOTHING rather than prune everything.
                job.GroundMin = 0.0; job.GroundMax = job.Planet.MaximumRadius;
            }
            else { job.GroundMin = lo; job.GroundMax = hi; }
            job.GroundTile = job.Tile; job.GroundCell = cell;
        }

        static string Signature(MyPlanet planet, Lakes.PreparedLakeMap map)
        {
            // Include the water map and every exposed geometric setting that affects the cursor.
            uint h = 2166136261;
            unchecked
            {
                for (int i = 0; i < map.Levels.Length; i++)
                { h = (h ^ (uint)map.Levels[i].GetHashCode()) * 16777619; h = (h ^ (uint)map.BodyIds[i]) * 16777619; }
                for (int i = 0; i < map.AreasKm2.Length; i++) h = (h ^ (uint)map.AreasKm2[i].GetHashCode()) * 16777619;
            }
            return string.Join("|", new string[] { "4", h.ToString("X8"), planet.MaximumRadius.ToString("R", CultureInfo.InvariantCulture),
                planet.MinimumRadius.ToString("R", CultureInfo.InvariantCulture),
                TileMetres.ToString("R", CultureInfo.InvariantCulture), SeaBedFill.Block.ToString(), SeaBedFill.Lattice.ToString(),
                SeaBedFill.Band.ToString("R", CultureInfo.InvariantCulture), SeaFloor.BedSkinM.ToString("R", CultureInfo.InvariantCulture),
                SeaShape.StepM.ToString("R", CultureInfo.InvariantCulture), SeaBedFill.OceanAreaKm2.ToString("R", CultureInfo.InvariantCulture),
                Sediment.ApronShare.ToString("R", CultureInfo.InvariantCulture),
                SeaBedFill.CoarseMaterial, SeaBedFill.FineMaterial, map.OwnCellFirst.ToString() });
        }

        static void Load(Job job)
        {
            try
            {
                var u = MyAPIGateway.Utilities;
                if (!u.FileExistsInWorldStorage(job.File, typeof(SeaBedPreparation))) return;
                using (var r = u.ReadFileInWorldStorage(job.File, typeof(SeaBedPreparation)))
                {
                    if (r.ReadLine() != job.Signature) return;
                    string line = r.ReadLine();
                    if (line == null) return;
                    string[] a = line.Split(new char[] { ',' });
                    int b, c, t;
                    if (a.Length != 3 || !int.TryParse(a[0], out b) || !int.TryParse(a[1], out c)
                        || !int.TryParse(a[2], out t) || b < 0 || b > job.Cells.Length || c < 0 || t < 0) return;
                    if (b < job.Cells.Length)
                    {
                        if (c >= job.Cells[b].Count) return;
                        int rows, columns; TileCounts(job.Planet.MaximumRadius, job.Cells[b][c] / Lakes.W, out rows, out columns);
                        if (t >= rows * columns) return;
                    }
                    job.Lake = b; job.Cell = c; job.Tile = t;
                    // Replay the current tile after a save. Writes are idempotent against the
                    // original terrain, so interrupted saves cannot falsely complete a partial tile.
                }
            }
            catch (Exception e) { FathomLog.Line("seabed checkpoint not loaded: " + e.Message); }
        }

        public static void Save()
        {
            if (!Authority) return;
            foreach (Job job in s_jobs)
            {
                try
                {
                    // Only persist from the world save callback, never merely on unload.
                    int b = job.Lake, c = job.Cell, t = job.Tile;
                    NormalizeCursor(job.Cells, job.Planet.MaximumRadius, ref b, ref c, ref t);
                    using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(job.File, typeof(SeaBedPreparation)))
                    {
                        w.WriteLine(job.Signature);
                        w.WriteLine(b + "," + c + "," + t);
                    }
                }
                catch (Exception e) { FathomLog.Line("seabed checkpoint not saved: " + e.Message); }
            }
        }

        static void NormalizeCursor(List<int>[] cells, double radius, ref int body, ref int cell, ref int tile)
        {
            while (body < cells.Length)
            {
                if (cell >= cells[body].Count) { body++; cell = tile = 0; continue; }
                int rows, columns;
                TileCounts(radius, cells[body][cell] / Lakes.W, out rows, out columns);
                if (tile >= rows * columns) { cell++; tile = 0; continue; }
                return;
            }
            cell = tile = 0;
        }

        public static void Pause() { s_paused = true; }
        public static void Resume()
        {
            s_paused = false;
            foreach (Job job in s_jobs) job.Failed = false;
        }
        public static string Status()
        {
            int total = 0, complete = 0; Job active = null;
            foreach (Job job in s_jobs)
            { total += job.Cells.Length; complete += job.Lake; if (active == null && !job.Complete) active = job; }
            string state = !Enabled ? "off" : !Authority ? "server-owned" : s_paused ? "paused"
                : active != null && active.Failed ? "failed; /seabed prepare retries" : active != null ? "preparing" : total > 0 ? "complete" : "waiting for lake map";
            return "whole-lake preparation " + state + ": " + complete + "/" + total + " lakes"
                + (active == null ? "" : "; " + active.Planet.StorageName + " lake " + (active.Lake + 1)
                   + ", cell " + (active.Cell + 1) + "/" + active.Cells[active.Lake].Count + ", " + active.Blocks + " blocks")
                 + (SlicesPruned > 0 ? " | " + SlicesPruned + " slices pruned, " + GroundProbes + " ground probes" : "");
        }
        public static void Forget()
        {
            s_jobs.Clear(); s_paused = false; s_nextJob = s_ticks = s_discoveryTicks = 0;
            s_probe = null; s_entities.Clear();
        }
    }
}
