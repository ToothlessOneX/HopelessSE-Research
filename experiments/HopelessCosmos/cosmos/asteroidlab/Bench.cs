// Bench.cs (2026-11-07, rebuilt 2026-11-08). THE COST OF THE STREAMING HOT PATH, measured, not guessed. The Overlord, 2026-11-08: "I feel
// as if you need to improve your tool again if it keeps failing" -- the old bench ran a fixed sample count with no output and passed 10 min.
// Now every measurement runs for a TIME BUDGET (BENCH_MS, default 1500 ms) and prints as it goes, so a run takes ~1 min whatever the machine.
//   GROUND   one ground lookup (CosmosPlanet.Surface) and its parts at random land points: the fractal relief (Raw: one noise call per octave
//            from DETAIL_TOP down to the voxel), the plan height, the cell lookup, one noise call; Surface - Raw = the river/lake/cave shaping
//   READ     the real voxel read (CosmosVoxels.Read, as the game's mesher asks it: content + materials, a 32^3 cell + its 1-voxel border) of
//            random cells ON the ground at LOD 0, 1, 2, 3: ms per read and its phases (ground columns, materials, the rest = per-voxel work)
//   THREADS  the same reads on 1 and on N threads at once (BENCH_THREADS, default the machine's cores): the scaling the game's worker threads get
// usage: AsteroidLab.exe x --bench <seed> [landcover.csv] [PlanetGeneratorDefinitions.sbc]   (inputs found by default: Biosphere's landcover,
// the game's definitions in LAB_GAME_DATA or /mnt/user-data/uploads/Data)
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Threading; using VRage.Voxels; using VRageMath;
static class Bench
{
    static double BudgetMs = double.Parse(Environment.GetEnvironmentVariable("BENCH_MS") ?? "1500");

    /// <summary>Calls f(i) for BudgetMs; returns microseconds per call and the count.</summary>
    static double Time(Func<int, double> f, out int n, double budget = -1)
    {
        if (budget < 0) budget = BudgetMs; var sw = Stopwatch.StartNew(); n = 0; double sink = 0;
        while (sw.Elapsed.TotalMilliseconds < budget) { for (int k = 0; k < 64; k++) sink += f(n++); }
        if (sink == 1.2345) Console.Write("");
        return sw.Elapsed.TotalMilliseconds * 1000 / n;
    }

    public static int Run(int seed, string landcover, string defs)
    {
        var total = Stopwatch.StartNew();
        Console.WriteLine("BENCH seed " + seed + ", budget " + BudgetMs + " ms a measurement; making the planet ..."); Console.Out.Flush();
        bool tiles = Environment.GetEnvironmentVariable("BENCH_TILES") == "1"; if (!tiles) Environment.SetEnvironmentVariable("COSMOS_NOFINE", "1");   // as the plugin runs (FineInPlugin off); BENCH_TILES=1 measures with the tiles
        var P = CosmosPlanet.Make(120, seed);
        Console.WriteLine("BENCH planet made in " + total.ElapsedMilliseconds + " ms (fine tiles: " + (P.Fine != null ? "on" : "off") + ")"); Console.Out.Flush();
        var rnd = new Random(1); var dirs = new Vector3D[8192]; int k = 0;
        while (k < dirs.Length) { var d = Vector3D.Normalize(new Vector3D(rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1)); if (P.PlanHeight(d) > 0) dirs[k++] = d; }
        int m = dirs.Length - 1, n; double w; int kind;
        var noise = new Noise3(5);
        double usNoise = Time(i => noise.At(i * 0.37, i * 0.11, i * 0.73), out n);
        Console.WriteLine("GROUND one noise call " + usNoise.ToString("0.000") + " us (" + n + " calls)"); Console.Out.Flush();
        foreach (double vox in new[] { 1.0, 4, 16, 64 })
        {
            double usS = Time(i => P.Surface(dirs[i & m], vox, out w, out kind), out n);
            double usR = Time(i => P.Raw(dirs[i & m], vox), out n);
            double usP = Time(i => P.PlanHeight(dirs[i & m]), out n);
            double usC = Time(i => P.G.CellOf(dirs[i & m]), out n);
            int oct = 0; for (double L = CosmosPlanet.DETAIL_TOP; L >= Math.Max(2, vox); L /= 2) oct++;
            Console.WriteLine("GROUND voxel " + vox + " m: Surface " + usS.ToString("0.00") + " us = Raw " + usR.ToString("0.00") + " (" + oct + " octaves = " + (oct * usNoise).ToString("0.00") + " us of noise; plan " + usP.ToString("0.00") + ", cell " + usC.ToString("0.00") + ") + river/lake/cave shaping " + (usS - usR).ToString("0.00") + " us");
            Console.Out.Flush();
        }

        // READ: the real voxel read of cells on the ground
        landcover = landcover ?? Path.Combine(AppDir(), "..", "..", "biosphere", "Data", "landcover.csv");
        defs = defs ?? Path.Combine(Environment.GetEnvironmentVariable("LAB_GAME_DATA") ?? "/mnt/user-data/uploads/Data", "PlanetGeneratorDefinitions.sbc");
        if (!File.Exists(landcover) || !File.Exists(defs) || !File.ReadAllText(defs).Contains("<SubtypeId>EarthLike</SubtypeId>"))
        { Console.WriteLine("READ skipped: need landcover.csv (" + landcover + (File.Exists(landcover) ? " ok" : " MISSING") + ") and the game's PlanetGeneratorDefinitions.sbc with EarthLike (" + defs + (File.Exists(defs) ? " has no EarthLike" : " MISSING") + ")"); return 0; }
        var M = new PlanetMaterials(File.ReadAllText(landcover), P.ClimateGrid(), File.ReadAllText(defs), P.R, 0, 0, PlanetMaterials.EarthLikeSeaUp);
        double hi = -1e9; foreach (var v in P.H) hi = Math.Max(hi, v); int size = 32; while (size < 2 * (P.R + hi + 200)) size *= 2;
        var V = new CosmosVoxels(P, M, new Vector3D(size / 2.0)); V.Stone = M.Ix("Stone"); V.MakeBounds();
        { var ore = CosmosOre.FromEnv(File.ReadAllText(defs), M, seed); if (ore != null) { V.SetOre(ore); Console.WriteLine("INFO  ORE on (COSMOS_ORE): bands to " + ore.MaxEnd + " m, deep veins to " + ore.DeepMax + " m"); } }
        var flags = MyStorageDataTypeFlags.ContentAndMaterial;
        Console.WriteLine("INFO  MATERIALS numbered when the planet is made: " + (M.Names.Count - 1) + " (the plugin's Remap covers these; a name numbered later is drawn as Stone)");
        Action<CosmosVoxels> centreReads = VV =>
        // CENTRE (2026-11-08, the Overlord's log 19:19 and 19:22): the voxel at the planet's centre has no direction; it threw IndexOutOfRange in
        // the mesher's read and in voxel ice's write (GetFilteredValue). Read the boxes round the centre at every LOD: no throw, and solid there.
        {
            var data = new MyStorageData(); data.Resize(new Vector3I(34)); int bad = 0, reads = 0; string why = "";
            for (int lod = 0; (32 << lod) <= size; lod++)
            {
                int cc = (size >> 1) >> lod; var c0 = new Vector3I(cc - 16);
                try { VV.Read(data, flags, Vector3I.Zero, lod, c0 - 1, c0 + 32); reads++; var q = new Vector3I(17); if (data.Content(data.ComputeLinear(ref q)) != 255) { bad++; why += " lod " + lod + " not solid"; } }
                catch (Exception e) { bad++; why += " lod " + lod + " " + e.GetType().Name; }
            }
            Console.WriteLine((bad == 0 ? "PASS" : "FAIL") + "  CENTRE the boxes round the planet's centre read at every LOD, solid there (" + reads + " reads)" + why); Console.Out.Flush();
        };
        // IDENTITY (2026-11-08): a hash of the voxels (content and material) of fixed cells at LOD 0-3 -- an optimisation of the read must
        // leave it unchanged (compare two runs' IDENTITY lines). Also the warm-up (the first reads pay the JIT and the grids' allocation).
        // ORDER (2026-11-08): pass 3 on a fresh material table and reader whose FIRST reads are the CENTRE reads (the whole planet in one box), no cache: the same hash, or a read
        // changed what later reads give (it did: the material table numbered names in the order reads first met them).
        ulong[] passHash = new ulong[3]; int cacheKeep = CosmosVoxels.CacheMB;
        for (int pass = 0; pass < 3; pass++)   // pass 2: the same cells again -- from the read cache when it is on (must give the same hash)
        {
            var VI = V;   // pass 3: a fresh table and voxel reader, the centre read first, no cache
            if (pass == 2) { CosmosVoxels.CacheMB = 0; var M2 = new PlanetMaterials(File.ReadAllText(landcover), P.ClimateGrid(), File.ReadAllText(defs), P.R, 0, 0, PlanetMaterials.EarthLikeSeaUp); VI = new CosmosVoxels(P, M2, new Vector3D(size / 2.0)); VI.Stone = M2.Ix("Stone"); VI.MakeBounds(); { var o2 = CosmosOre.FromEnv(File.ReadAllText(defs), M2, seed); if (o2 != null) VI.SetOre(o2); } centreReads(VI); }
            ulong hsh = 1469598103934665603; var data = new MyStorageData(); data.Resize(new Vector3I(34)); long h0 = CosmosVoxels.CacheHits;
            for (int lod = 0; lod < 4; lod++) for (int i = 0; i < 24; i++)
            {
                double sc = 1 << lod; var d = dirs[(i * 131) & m]; double g = P.Surface(d, sc, out w, out kind); var p = d * (P.R + g) + new Vector3D(size / 2.0);
                var c = new Vector3I((int)Math.Floor(p.X / sc / 32) * 32, (int)Math.Floor(p.Y / sc / 32) * 32, (int)Math.Floor(p.Z / sc / 32) * 32);
                VI.Read(data, flags, Vector3I.Zero, lod, c - 1, c + 32);
                for (int q = 0; q < 34 * 34 * 34; q++) unchecked { hsh = (hsh ^ data.Content(q)) * 1099511628211; hsh = (hsh ^ data.Material(q)) * 1099511628211; }
            }
            passHash[pass] = hsh;
            Console.WriteLine("IDENTITY pass " + (pass + 1) + " voxels of 96 cells (lod 0-3): " + hsh.ToString("x16") + " (read cache " + (CosmosVoxels.CacheMB > 0 ? CosmosVoxels.CacheMB + " MB, hits this pass " + (CosmosVoxels.CacheHits - h0) : "off") + ")"); Console.Out.Flush();
        }
        CosmosVoxels.CacheMB = cacheKeep;
        Console.WriteLine((passHash[0] == passHash[1] && passHash[1] == passHash[2] ? "PASS" : "FAIL") + "  ORDER the same cells give the same voxels fresh, from the cache, and after the reads round the centre"); Console.Out.Flush();
        int cacheWas = CosmosVoxels.CacheMB; CosmosVoxels.CacheMB = 0;   // the timings below are of fresh reads
        {   // LATTICE (2026-11-10): the shared lattice against the box's own frame, voxel by voxel over the same 96 cells (no cache)
            bool latWas = CosmosVoxels.SharedLattice; long cells = 0, cDiff = 0, mDiff = 0; int cMax = 0; var a = new MyStorageData(); a.Resize(new Vector3I(34)); var b = new MyStorageData(); b.Resize(new Vector3I(34));
            for (int lod = 0; lod < 4; lod++) for (int i = 0; i < 24; i++)
            {
                double sc = 1 << lod; var d = dirs[(i * 131) & m]; double g = P.Surface(d, sc, out w, out kind); var p = d * (P.R + g) + new Vector3D(size / 2.0);
                var c = new Vector3I((int)Math.Floor(p.X / sc / 32) * 32, (int)Math.Floor(p.Y / sc / 32) * 32, (int)Math.Floor(p.Z / sc / 32) * 32);
                CosmosVoxels.SharedLattice = false; V.Read(a, flags, Vector3I.Zero, lod, c - 1, c + 32); CosmosVoxels.SharedLattice = true; V.Read(b, flags, Vector3I.Zero, lod, c - 1, c + 32);
                for (int q = 0; q < 34 * 34 * 34; q++) { int dd = Math.Abs(a.Content(q) - b.Content(q)); if (dd > 0) cDiff++; if (dd > cMax) cMax = dd; if (a.Material(q) != b.Material(q) && a.Content(q) > 0 && b.Content(q) > 0) mDiff++; cells++; }
            }
            CosmosVoxels.SharedLattice = latWas;
            Console.WriteLine("LATTICE vs the box's own frame: " + cells + " voxels, content differs in " + cDiff + " (" + (100.0 * cDiff / cells).ToString("0.00") + " %), largest by " + cMax + " of 255 (" + (cMax / 255.0).ToString("0.00") + " voxel), material differs in " + mDiff + " solid voxels; lattice now " + (CosmosVoxels.SharedLattice ? "ON" : "off")); Console.Out.Flush();
        }
        foreach (int lod in new[] { 0, 1, 2, 3 })
        {
            double scale = 1 << lod; var cells = new List<Vector3I>();
            for (int i = 0; i < 64; i++)
            {
                var d = dirs[(i * 97) & m]; double g = P.Surface(d, scale, out w, out kind); var p = d * (P.R + g) + new Vector3D(size / 2.0);
                cells.Add(new Vector3I((int)Math.Floor(p.X / scale / 32) * 32, (int)Math.Floor(p.Y / scale / 32) * 32, (int)Math.Floor(p.Z / scale / 32) * 32));
            }
            var data = new MyStorageData(); data.Resize(new Vector3I(34));
            // 2026-11-10 BENCH_AHEAD=1: the bounds built ahead (as the plugin's background thread does round moving entities) before the reads
            if (Environment.GetEnvironmentVariable("BENCH_AHEAD") == "1") { var swA = Stopwatch.StartNew(); int nb = 0; for (int i = 0; i < 64; i++) { var d = dirs[(i * 97) & m]; nb += V.Bounds.BuildAround(d, 1500); if (V.BoundsCoarse != null) nb += V.BoundsCoarse.BuildAround(d, 6000); } Console.WriteLine("AHEAD lod " + lod + ": " + nb + " bound blocks built ahead in " + swA.ElapsedMilliseconds + " ms"); }
            double col0 = V.ColMs, mat0 = V.MatMs, read0 = V.ReadMs; long r0 = V.Reads; double hd0 = CosmosVoxels.HeadMs, bk0 = CosmosVoxels.BrickMs, lp0 = CosmosVoxels.LoopMs; long ba0 = CosmosVoxels.BricksAir, br0 = CosmosVoxels.BricksRock, bm0 = CosmosVoxels.BricksMixed;
            double us = Time(i => { var c = cells[i % cells.Count]; V.Read(data, flags, Vector3I.Zero, lod, c - 1, c + 32); return 0; }, out n, BudgetMs * 2);
            long reads = V.Reads - r0; double ms = us / 1000, col = (V.ColMs - col0) / reads, mat = (V.MatMs - mat0) / reads;
            Console.WriteLine("READ lod " + lod + " (" + (32 * scale) + " m cell): " + ms.ToString("0.00") + " ms a read (" + reads + " reads): ground columns " + col.ToString("0.00") + " ms, materials " + mat.ToString("0.00") + " ms, per-voxel rest " + (ms - col - mat).ToString("0.00") + " ms" + "; bricks air " + (CosmosVoxels.BricksAir - ba0) + ", rock " + (CosmosVoxels.BricksRock - br0) + ", mixed " + (CosmosVoxels.BricksMixed - bm0) + "; bounds/caves/ore head " + ((CosmosVoxels.HeadMs - hd0) / reads).ToString("0.00") + " ms; brick pass " + ((CosmosVoxels.BrickMs - bk0) / reads).ToString("0.00") + " ms, voxel loop " + ((CosmosVoxels.LoopMs - lp0) / reads).ToString("0.00") + " ms (with the columns and materials it asks)" + "; whole read " + ((V.ReadMs - read0) / reads).ToString("0.00") + " ms");
            Console.Out.Flush();
        }
        // A/B at lod 0 (2026-11-08): what each part of the read costs -- content only (the mesher's first read), and the caves off
        {
            var cells0 = new List<Vector3I>();
            for (int i = 0; i < 64; i++) { var d = dirs[(i * 97) & m]; double g = P.Surface(d, 1, out w, out kind); var p = d * (P.R + g) + new Vector3D(size / 2.0); cells0.Add(new Vector3I((int)Math.Floor(p.X / 32) * 32, (int)Math.Floor(p.Y / 32) * 32, (int)Math.Floor(p.Z / 32) * 32)); }
            var data = new MyStorageData(); data.Resize(new Vector3I(34)); var caves = P.Caves;
            Func<MyStorageDataTypeFlags, double> one = fl => Time(i => { var c = cells0[i % cells0.Count]; V.Read(data, fl, Vector3I.Zero, 0, c - 1, c + 32); return 0; }, out n, BudgetMs * 2) / 1000;
            double both = one(MyStorageDataTypeFlags.ContentAndMaterial), cont = one(MyStorageDataTypeFlags.Content), mats = one(MyStorageDataTypeFlags.Material);
            P.Caves = null; double noCaves = one(MyStorageDataTypeFlags.ContentAndMaterial); P.Caves = caves;
            Console.WriteLine("A/B lod 0: content+materials " + both.ToString("0.00") + " ms, content only " + cont.ToString("0.00") + " ms, materials only " + mats.ToString("0.00") + " ms; with the caves off " + noCaves.ToString("0.00") + " ms (caves cost " + (both - noCaves).ToString("0.00") + " ms a read)");
            Console.Out.Flush();
        }
        // THREADS: the same reads, lod 0, on 1 and N threads
        int nt = int.Parse(Environment.GetEnvironmentVariable("BENCH_THREADS") ?? Environment.ProcessorCount.ToString());
        foreach (int th in new[] { 1, nt })
        {
            long done = 0; var sw = Stopwatch.StartNew(); var ts = new Thread[th];
            for (int t = 0; t < th; t++) { int tt = t; ts[t] = new Thread(() => { var data = new MyStorageData(); data.Resize(new Vector3I(34)); int i = tt * 7; while (sw.Elapsed.TotalMilliseconds < BudgetMs * 2) { var d = dirs[(i++ * 97) & m]; double ww; int kk; double g = P.Surface(d, 1, out ww, out kk); var p = d * (P.R + g) + new Vector3D(size / 2.0); var c = new Vector3I((int)Math.Floor(p.X / 32) * 32, (int)Math.Floor(p.Y / 32) * 32, (int)Math.Floor(p.Z / 32) * 32); V.Read(data, flags, Vector3I.Zero, 0, c - 1, c + 32); Interlocked.Increment(ref done); } }); ts[t].Start(); }
            foreach (var t in ts) t.Join();
            Console.WriteLine("THREADS " + th + ": " + (done * 1000.0 / sw.Elapsed.TotalMilliseconds).ToString("0.0") + " lod-0 reads a second (" + (sw.Elapsed.TotalMilliseconds * th / Math.Max(1, done)).ToString("0.00") + " ms a read per thread)");
            Console.Out.Flush();
        }
        Console.WriteLine("BENCH done in " + (total.ElapsedMilliseconds / 1000.0).ToString("0") + " s");
        return 0;
    }
    /// <summary>2026-11-08 THE SHAPE JUMP at each change of detail level (the game has no morphing between levels -- the shaders' voxel_morphing
    /// is never called -- so a level change moves the ground by exactly the difference of the two levels' ground): Surface at voxel v against
    /// voxel v/2 at random land points, split by ruggedness (mountains: Ruggedness over 0.5), and that jump seen from where the game makes the
    /// change (the clipmap's range for the finer level: 96 m x 2^lod, PlanetSettings[2]), as an angle.  usage: --lodstep <seed></summary>
    /// <summary>2026-11-08 (the Overlord: "why isnt the ground loading in?"): READ AT -- the planet's voxels in the 32^3 cells round a
    /// point (m from the planet's centre, world axes, as the path probe logs the camera) at LOD 0-4: how many cells are air, rock and MIXED
    /// (only a mixed cell gives the mesher a surface), and what the ground's height is there. usage: --readat seed x y z</summary>
    public static int ReadAt(int seed, double x, double y, double z)
    {
        var P = CosmosPlanet.Make(120, seed);
        string landcover = Path.Combine(AppDir(), "..", "..", "biosphere", "Data", "landcover.csv");
        string defs = Path.Combine(Environment.GetEnvironmentVariable("LAB_GAME_DATA") ?? "/mnt/user-data/uploads/Data", "PlanetGeneratorDefinitions.sbc");
        var M = new PlanetMaterials(File.ReadAllText(landcover), P.ClimateGrid(), File.ReadAllText(defs), P.R, 0, 0, PlanetMaterials.EarthLikeSeaUp);
        double hi = -1e9; foreach (var v in P.H) hi = Math.Max(hi, v); int size = 32; while (size < 2 * (P.R + hi + 200)) size *= 2;
        var V = new CosmosVoxels(P, M, new Vector3D(size / 2.0)); V.Stone = M.Ix("Stone"); V.MakeBounds();
        var at = new Vector3D(x, y, z); var d = Vector3D.Normalize(at); double w; int kind;
        double g = P.Surface(d, 1, out w, out kind);
        Console.WriteLine("READ AT (" + x + ", " + y + ", " + z + "): " + (at.Length() - P.R).ToString("0.0") + " m over R; the ground there R" + (g >= 0 ? "+" : "") + g.ToString("0.0") + " m (kind " + kind + ", water " + (double.IsNaN(w) ? "none" : w.ToString("0.0")) + "); " + M.Names.Count + " materials");
        var data = new MyStorageData(); data.Resize(new Vector3I(34));
        for (int lod = 0; lod <= 4; lod++)
        {
            double sc = 1 << lod; var p = at + new Vector3D(size / 2.0);
            var c0 = new Vector3I((int)Math.Floor(p.X / sc / 32) * 32, (int)Math.Floor(p.Y / sc / 32) * 32, (int)Math.Floor(p.Z / sc / 32) * 32);
            int air = 0, rock = 0, mixed = 0, wrong = 0; var mats = new System.Collections.Generic.Dictionary<int, int>();
            for (int dz = -1; dz <= 1; dz++) for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
            {
                var c = c0 + new Vector3I(dx, dy, dz) * 32;
                V.Read(data, MyStorageDataTypeFlags.ContentAndMaterial, Vector3I.Zero, lod, c - 1, c + 32);
                int lo = 255, hiC = 0;
                for (int q = 0; q < 34 * 34 * 34; q++) { int cv = data.Content(q); lo = Math.Min(lo, cv); hiC = Math.Max(hiC, cv); if (cv > 0 && cv < 255) { int m = data.Material(q); int k; mats.TryGetValue(m, out k); mats[m] = k + 1; } }
                if (hiC == 0) air++; else if (lo == 255) rock++; else mixed++;
                // what the plugin's ReadRange decides before it reads (CosmosWorld.ReadRangePrefix: V.Classify, the shell and the bounds)
                int cls = V.Classify(new BoundingBoxD(new Vector3D(c - 1) * sc, new Vector3D(c + 33) * sc), sc, true);
                if ((cls == 1 && lo < 255) || (cls == 0 && hiC > 0)) wrong++;
            }
            var top = new System.Collections.Generic.List<string>(); foreach (var kv in mats) top.Add(kv.Key + (kv.Key < M.Names.Count ? "=" + M.Names[kv.Key] : "=?") + "x" + kv.Value);
            Console.WriteLine("  lod " + lod + ": the 27 cells round it: air " + air + ", rock " + rock + ", MIXED " + mixed + "; CLASSIFIED WRONG (answered air/rock before the read, but the voxels say otherwise) " + wrong + "; surface materials " + string.Join(" ", top.GetRange(0, Math.Min(6, top.Count))));
        }
        return 0;
    }

    public static int LodStep(int seed)
    {
        Environment.SetEnvironmentVariable("COSMOS_NOFINE", "1"); var P = CosmosPlanet.Make(120, seed); var rnd = new Random(3); int n = 0;
        var dirs = new List<Vector3D>(); while (dirs.Count < 20000) { var d = Vector3D.Normalize(new Vector3D(rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1)); if (P.PlanHeight(d) > 5) dirs.Add(d); }
        for (int lod = 1; lod <= 8; lod++)
        {
            double v = 1 << lod, w; int k; var mtn = new List<double>(); var low = new List<double>();
            foreach (var d in dirs) { double dh = Math.Abs(P.Surface(d, v, out w, out k) - P.Surface(d, v / 2, out w, out k)); (P.Ruggedness(d) > 0.5 ? mtn : low).Add(dh); }
            Func<List<double>, string> st = l => { if (l.Count == 0) return "none"; l.Sort(); double rms = 0; foreach (var x in l) rms += x * x; rms = Math.Sqrt(rms / l.Count); return "RMS " + rms.ToString("0.00") + " m, 99% " + l[(int)(l.Count * 0.99)].ToString("0.00") + " m, max " + l[l.Count - 1].ToString("0.0") + " m (" + l.Count + " points)"; };
            double range = 96 * Math.Pow(2, lod - 1);
            Console.WriteLine("LODSTEP voxel " + (v / 2) + " -> " + v + " m (the change at ~" + range + " m): mountains " + st(mtn) + "; lowlands " + st(low));
            // the worst points with what the ground is there (kind 0 land, 1 sea, 2 lake, 3 dry basin, 4 river channel) and the shaping's trace
            var worst = new List<Tuple<double, Vector3D>>(); foreach (var d in dirs) { double a1 = P.Surface(d, v, out w, out k), a2 = P.Surface(d, v / 2, out w, out k); if (Math.Abs(a1 - a2) > 5) worst.Add(Tuple.Create(Math.Abs(a1 - a2), d)); }
            worst.Sort((x, y) => y.Item1.CompareTo(x.Item1)); Console.WriteLine("        over 5 m: " + worst.Count + " points");
            foreach (var t in worst.GetRange(0, Math.Min(3, worst.Count)))
            {
                var d = t.Item2; int k1, k2; double w1, w2;
                CosmosPlanet.Trace = new System.Text.StringBuilder(); double s1 = P.Surface(d, v, out w1, out k1); string tr1 = CosmosPlanet.Trace.ToString();
                CosmosPlanet.Trace = new System.Text.StringBuilder(); double s2 = P.Surface(d, v / 2, out w2, out k2); string tr2 = CosmosPlanet.Trace.ToString(); CosmosPlanet.Trace = null;
                Console.WriteLine("        dir:" + d.X.ToString("0.000000") + "," + d.Y.ToString("0.000000") + "," + d.Z.ToString("0.000000") + ": voxel " + v + " -> " + s1.ToString("0.0") + " (kind " + k1 + ", raw " + P.Raw(d, v).ToString("0.0") + ")" + tr1 + " | voxel " + (v / 2) + " -> " + s2.ToString("0.0") + " (kind " + k2 + ", raw " + P.Raw(d, v / 2).ToString("0.0") + ")" + tr2);
            }
            if (mtn.Count > 0) { mtn.Sort(); Console.WriteLine("        mountains 99% seen from " + range + " m: " + (Math.Atan(mtn[(int)(mtn.Count * 0.99)] / range) * 180 / Math.PI).ToString("0.00") + " deg"); }
            Console.Out.Flush();
        }
        return 0;
    }
    static string AppDir() { return Path.GetDirectoryName(typeof(Bench).Assembly.Location); }
}
