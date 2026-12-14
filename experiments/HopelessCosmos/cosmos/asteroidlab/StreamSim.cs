// StreamSim.cs (2026-11-07). HOPELESS COSMOS: voxel STREAMING off the game -- the se-tick-simulator method (D:\Claude\Tools\TickSim) applied
// to the planet's storage reads. Overlord: "we are also hitting a streaming speed problem".
//   REAL CODE: CosmosVoxels.Read (the plugin's own read, the same file) behind the plugin's ReadRangePrefix shortcuts (empty / full boxes:
//   the same tests, copied in Shortcut below -- that is 12 lines of the plugin's CosmosWorld.cs that need the game's request type).
//   REAL DATA: seed 1 at the plugin's size (60 km radius), Biosphere's materials from the game's own definitions.
//   MODEL (labelled): the game's clipmap -- which cells it asks for. A cell is 32 voxels of its LOD (32 x 2^lod m) plus a 1-voxel margin
//   each side (34^3); the game wants, per LOD, the cells within RINGS cell sizes of the player. The worker count is the game's log
//   ("Using processor count: 6"). The mesher is NOT here.
//   Output: per LOD the cells asked, how many were empty/full (shortcut) or read, the read time; the cold start (a player arriving) and the
//   flight (new cells a second against the workers' capacity).
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using VRage.Voxels; using VRageMath;
static class StreamSim
{
    public static int RINGS = 3, MAXLOD = 10, WORKERS = 6;
    public static int Run(int seed, string landcover, string defs, string outTxt)
    {
        var P = CosmosPlanet.Make(120, seed);
        var M = new PlanetMaterials(File.ReadAllText(landcover), P.ClimateGrid(), File.ReadAllText(defs), P.R, 0, 0, PlanetMaterials.EarthLikeSeaUp);
        double hi = -1e9; foreach (var v in P.H) hi = Math.Max(hi, v); int size = 32; while (size < 2 * (P.R + hi + 200)) size *= 2;
        var V = new CosmosVoxels(P, M, new Vector3D(size / 2.0)); V.Stone = M.Ix("Stone");
        if (Environment.GetEnvironmentVariable("SS_BEFORE") == null) V.MakeBounds();
        var o = new StringWriter(); Action<string> say = s => { Console.WriteLine(s); o.WriteLine(s); };
        say("STREAMSIM seed " + seed + ", R " + P.R + " m, storage " + size + " m; MODEL clipmap: cells of 32 x 2^lod m within " + RINGS + " cell sizes of the player, LOD 0.." + MAXLOD + "; " + WORKERS + " workers (game log); mesher NOT modelled");
        // the player: on the ground at a land point near peak 0's region, then 300 m up flying 100 m/s
        var rnd = new Random(3); Vector3D start = Vector3D.Zero; while (true) { var d = BodyShape.RandomDir(rnd); if (P.PlanHeight(d) > 200) { start = d; break; } }
        double w; int k; double g0 = P.Surface(start, 1, out w, out k);
        // warm-up (JIT, the noise tables): not timed
        Ask(V, P, V.C + start * (P.R + g0 + 2), 0, new HashSet<long>(), null);
        // 1. cold start: everything the player on the ground needs
        var have = new HashSet<long>(); var st = new Stats[MAXLOD + 1]; for (int l = 0; l <= MAXLOD; l++) st[l] = new Stats();
        var pos = V.C + start * (P.R + g0 + 2);
        for (int l = 0; l <= MAXLOD; l++) Ask(V, P, pos, l, have, st[l]);
        double tot = 0; say("COLD START on the ground (" + g0.ToString("0") + " m): per LOD cells asked / shortcut empty / full / read, read ms (mean, max)");
        for (int l = 0; l <= MAXLOD; l++) { var s = st[l]; tot += s.Ms; say("  LOD " + l + ": " + s.Asked + " / " + s.Empty + " / " + s.Full + " / " + s.Read + ", " + (s.Read > 0 ? (s.Ms / s.Read).ToString("0.0") : "-") + " ms mean, " + s.Max.ToString("0.0") + " max; total " + s.Ms.ToString("0") + " ms"); }
        say("  all: " + tot.ToString("0") + " ms on one thread = " + (tot / WORKERS / 1000).ToString("0.0") + " s on " + WORKERS + " workers before the ground is whole (reads only)");
        // 2. flight: 300 m up, 100 m/s, 60 s; each second the new cells
        var fwd = Vector3D.Normalize(Vector3D.Cross(start, Vector3D.Up)); double fly = 0, flyMax = 0; int secs = 30;
        for (int t = 1; t <= secs; t++)
        {
            var d = Vector3D.Normalize(start + fwd * (100.0 * t / P.R)); double gg = P.Surface(d, 1, out w, out k); var pp = V.C + d * (P.R + Math.Max(0, gg) + 300);
            var s2 = new Stats(); for (int l = 0; l <= MAXLOD; l++) Ask(V, P, pp, l, have, s2);
            fly += s2.Ms; flyMax = Math.Max(flyMax, s2.Ms);
            if (t <= 3 || t == secs) say("  flight second " + t + ": " + s2.Read + " cells read in " + s2.Ms.ToString("0") + " ms (one thread)");
        }
        say("FLIGHT 100 m/s at 300 m: " + (fly / secs).ToString("0") + " ms of reads a second on one thread (worst " + flyMax.ToString("0") + ") = " + (fly / secs / WORKERS / 10).ToString("0.0") + " % of " + WORKERS + " workers");
        say("PHASES (whole run): ground columns " + V.ColMs.ToString("0") + " ms (" + V.Cols + " columns), materials " + V.MatMs.ToString("0") + " ms (" + V.MatCalls + " calls), voxels " + V.Voxels);
        say("CLASSIFY: by the shell " + V.ByShell + ", by the bounds " + V.ByBounds + ", read " + V.ToRead + (V.Bounds != null ? "; bounds blocks built fine " + V.Bounds.Built + " in " + (V.Bounds.BuildTicks / 10000) + " ms, coarse " + V.BoundsCoarse.Built + " in " + (V.BoundsCoarse.BuildTicks / 10000) + " ms" : " (bounds OFF: BEFORE)") + (Check > 0 ? "; IDENTITY: " + Checked + " shortcut boxes read for real, WRONG " + Wrong : ""));
        if (Compare > 0) say("GRID vs OLD (" + CmpBoxes + " boxes, " + CmpVox + " voxels): solid/air differs at " + CmpSide + " (" + (100.0 * CmpSide / Math.Max(1, CmpVox)).ToString("0.000") + " %), mean |content difference| " + (CmpAbs / Math.Max(1, CmpVox)).ToString("0.00") + " of 255; material differs at " + (100.0 * CmpMat / Math.Max(1, CmpMatN)).ToString("0.00") + " % of non-air voxels");
        File.WriteAllText(outTxt, o.ToString());
        return 0;
    }
    // IDENTITY CHECK: a box the bounds called air or rock, read for real -- every voxel must say the same (Check: 1 box in Check)
    public static int Check = int.Parse(Environment.GetEnvironmentVariable("SS_CHECK") ?? "0"); public static long Wrong, Checked; static int _ck;
    static bool CheckBox(CosmosVoxels V, int lod, Vector3I min, Vector3I max, int cls)
    {
        if (++_ck % Check != 0) return false; Checked++;
        var data = new MyStorageData(MyStorageDataTypeFlags.ContentAndMaterial); data.Resize(max - min + Vector3I.One);
        V.Read(data, MyStorageDataTypeFlags.ContentAndMaterial, Vector3I.Zero, lod, min, max);
        int n = (max - min + Vector3I.One).Size; byte want = cls == 0 ? (byte)0 : (byte)255;
        for (int i = 0; i < n; i++) if (data.Content(i) != want || (cls == 1 && data.Material(i) != V.Stone)) { if (Wrong < 5) Console.WriteLine("  WRONG: lod " + lod + " box " + min + " called " + (cls == 0 ? "air" : "rock") + ", voxel " + i + " content " + data.Content(i) + " mat " + data.Material(i)); return true; }
        return false;
    }
    public static int Compare = int.Parse(Environment.GetEnvironmentVariable("SS_COMPARE") ?? "0"); static int _cmp; static long CmpBoxes, CmpVox, CmpSide, CmpMatN, CmpMat; static double CmpAbs;
    sealed class Stats { public int Asked, Empty, Full, Read; public double Ms, Max; }
    // the cells of one LOD within RINGS cell sizes of the player, asked once each (have)
    static void Ask(CosmosVoxels V, CosmosPlanet P, Vector3D pos, int lod, HashSet<long> have, Stats s)
    {
        int cs = 32 << lod; int r = RINGS; var c = new Vector3I((int)Math.Floor(pos.X / cs), (int)Math.Floor(pos.Y / cs), (int)Math.Floor(pos.Z / cs));
        for (int z = -r; z <= r; z++) for (int y = -r; y <= r; y++) for (int x = -r; x <= r; x++)
        {
            var cell = c + new Vector3I(x, y, z); long key = ((long)lod << 58) | (((long)cell.X & 0x7FFFF) << 38) | (((long)cell.Y & 0x7FFFF) << 19) | ((long)cell.Z & 0x7FFFF);
            if (have.Contains(key)) continue; have.Add(key);
            var min = cell * 32 - Vector3I.One; var max = cell * 32 + new Vector3I(32);   // 34^3 in the LOD's voxels
            if (s != null) s.Asked++;
            double scale = 1 << lod; var box = new BoundingBoxD(new Vector3D(min) * scale, new Vector3D(max + 1) * scale);
            int cls = V.Classify(box, scale);
            if (cls == 0) { if (s != null) s.Empty++; if (Check > 0 && CheckBox(V, lod, min, max, 0)) Wrong++; continue; }
            if (cls == 1) { if (s != null) s.Full++; if (Check > 0 && CheckBox(V, lod, min, max, 1)) Wrong++; continue; }
            var data = new MyStorageData(MyStorageDataTypeFlags.ContentAndMaterial); data.Resize(max - min + Vector3I.One);
            var sw = Stopwatch.StartNew(); V.Read(data, MyStorageDataTypeFlags.ContentAndMaterial, Vector3I.Zero, lod, min, max); double ms = sw.Elapsed.TotalMilliseconds;
            if (s != null) { s.Read++; s.Ms += ms; s.Max = Math.Max(s.Max, ms); }
            if (Compare > 0 && ++_cmp % Compare == 0)
            {
                // the grid read against the old per-voxel asks, voxel by voxel
                var old = new MyStorageData(MyStorageDataTypeFlags.ContentAndMaterial); old.Resize(max - min + Vector3I.One);
                CosmosVoxels.OldColumns = true; V.Read(old, MyStorageDataTypeFlags.ContentAndMaterial, Vector3I.Zero, lod, min, max); CosmosVoxels.OldColumns = false;
                int n = (max - min + Vector3I.One).Size; CmpBoxes++;
                for (int i = 0; i < n; i++) { int a = data.Content(i), b = old.Content(i); CmpVox++; if ((a >= 128) != (b >= 128)) CmpSide++; CmpAbs += Math.Abs(a - b); if (a > 0 && b > 0) { CmpMatN++; if (data.Material(i) != old.Material(i)) CmpMat++; } }
            }
        }
    }
}
// the SLACK measurement: random land cells, the ground sampled densely inside each (at 1, 4 and 32 m voxels) against the cell's own bound
static class BoundsSlack
{
    public static int Run(int seed, int cells)
    {
        var P = CosmosPlanet.Make(120, seed); var B = new CosmosBounds(P, double.Parse(Environment.GetEnvironmentVariable("COSMOS_BOUND_M") ?? "32"), double.Parse(Environment.GetEnvironmentVariable("COSMOS_BOUND_VOX") ?? "1"), 0); double w; int k; var vox = new[] { 1.0, 4, 32, 128 };
        foreach (double vx in vox)
        {
            var rnd = new Random(7); var worst = new List<double>();
            for (int n = 0; n < cells; n++)
            {
                var d = BodyShape.RandomDir(rnd); if (P.PlanHeight(d) < -50) { n--; continue; }
                double lo, hi; B.CellOf(d, out lo, out hi); double e = 0;
                var t1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var t2 = Vector3D.Cross(d, t1);
                for (int i = 0; i < 300; i++)
                {
                    var q = Vector3D.Normalize(d + (t1 * (rnd.NextDouble() - 0.5) + t2 * (rnd.NextDouble() - 0.5)) * (B.CELL_M / P.R));
                    double l2, h2; B.CellOf(q, out l2, out h2); if (l2 != lo || h2 != hi) continue;
                    double g = P.Surface(q, vx, out w, out k); double ee = Math.Max(lo - g, g - hi); if (ee > e) { e = ee; if (ee > 20 && vx == vox[0]) Console.WriteLine("  OVER 20 m: " + ee.ToString("0.0") + " m at dir " + q.X.ToString("0.000000") + "," + q.Y.ToString("0.000000") + "," + q.Z.ToString("0.000000") + " (ground " + g.ToString("0.0") + ", cell " + lo.ToString("0.0") + ".." + hi.ToString("0.0") + ", kind " + k + ")"); }
                }
                worst.Add(e);
            }
            worst.Sort(); Func<double, double> pc = f => worst[Math.Min(worst.Count - 1, (int)(f * worst.Count))];
            Console.WriteLine("BOUNDS SLACK (" + B.CELL_M + " m cells sampled at voxel " + B.SAMPLE_VOX + ") for reads at voxel " + vx + " m over " + worst.Count + " land cells: median " + pc(0.5).ToString("0.0") + ", p99 " + pc(0.99).ToString("0.0") + ", p99.9 " + pc(0.999).ToString("0.0") + ", max " + worst[worst.Count - 1].ToString("0.0") + " m");
        }
        return 0;
    }
}
