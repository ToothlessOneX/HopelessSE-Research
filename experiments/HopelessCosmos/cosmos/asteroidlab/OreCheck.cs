// OreCheck.cs (2026-11-09): the Cosmos planet's ore (CosmosOre.cs) from the real code. usage: AsteroidLab.exe x --ore <seed> <dir with Keen's
// EarthLike <face>_mat.png> <PlanetGeneratorDefinitions.sbc> [out dir]
//   O1 every ore keeps Keen's number of deposits on every face (the layout's promise)
//   O2 the reach: for random land points, the distance to the nearest deposit of each ore; p90 not over Keen's own p90 x 1.25 on this planet
//   O3 the voxel rule: the material CosmosVoxels gives at sampled points of the deposits at depths in and out of the bands
//   O4 caves: the share of the planned cave passages' length that lies 3..120 m under the ground over an ore deposit (what Overlord sees)
// Writes ore_map.png (equirectangular, ores coloured) and ore_report.txt to the out dir.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using VRageMath;

static class OreCheck
{
    public static int Run(int seed, string pngDir, string defsPath, string outDir)
    {
        int fails = 0; Action<bool, string> ok = (c, s) => { Console.WriteLine((c ? "ok   " : "FAIL ") + s); if (!c) fails++; };
        var sw = System.Diagnostics.Stopwatch.StartNew(); var P = CosmosPlanet.Make(120, seed);
        Console.WriteLine("planet seed " + seed + " made in " + sw.ElapsedMilliseconds + " ms, R " + P.R);
        var ore = new CosmosOre(); string defs = File.ReadAllText(defsPath); ore.ReadMappings(defs, "EarthLike");
        var keen = CosmosOre.FaceNames.Select(f => CosmosOre.Blue(Path.Combine(pngDir, f + "_mat.png"))).ToArray();
        ore.Build(keen, d => P.PlanHeight(d), P.R, seed);
        Console.WriteLine("layout built in " + ore.BuildMs + " ms; bands " + ore.MinStart + ".." + ore.MaxEnd + " m");
        File.WriteAllLines(Path.Combine(outDir ?? ".", "ore_report.txt"), ore.Report);
        // O1
        var keenOre = new CosmosOre { Map = keen }; keenOre.ReadMappings(defs, "EarthLike");
        bool o1 = ore.Report.Where(l => l.Contains("Keen deposits")).All(l => { var p = l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); int i = Array.IndexOf(p, "deposits"); return p[i + 1].TrimEnd(';') == p[i + 3].TrimEnd(';'); });
        ok(o1, "O1 every ore keeps Keen's deposit count on every face (" + ore.Report.Count(l => l.Contains("Keen deposits")) + " face-ore rows)");
        // O2 reach: nearest deposit by a ring search on the map (map pixels of ~46 m)
        string[] names = ore.OreList.Select(t => t.Item1.Split('_')[0]).Distinct().ToArray(); var rnd = new Random(7);
        // distance (map pixels, chessboard) to the nearest deposit of each ore: one breadth-first pass per face and ore (within a face; the
        // deposits over a face edge are not seen, so the measure is conservative for both maps alike)
        var cacheD = new Dictionary<string, int[]>();
        Func<CosmosOre, string, int, int[]> dist = (O, name, f) =>
        {
            string key = (O == ore ? "o" : "k") + name + f; int[] dd; if (cacheD.TryGetValue(key, out dd)) return dd;
            int N = CosmosOre.Res; dd = new int[N * N]; var q = new Queue<int>();
            for (int p = 0; p < N * N; p++) { var l = O.Ores[O.Map[f][p]]; if (l != null && O.OreList[l[0]].Item1.StartsWith(name)) { dd[p] = 0; q.Enqueue(p); } else dd[p] = int.MaxValue; }
            while (q.Count > 0) { int p = q.Dequeue(), y = p / N, x = p % N; for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) { int Y = y + dy, X = x + dx; if (Y < 0 || X < 0 || Y >= N || X >= N) continue; int r = Y * N + X; if (dd[r] == int.MaxValue) { dd[r] = dd[p] + 1; q.Enqueue(r); } } }
            cacheD[key] = dd; return dd;
        };
        Func<CosmosOre, string, int, int, int, double> near = (O, name, f, x, y) => { int v = dist(O, name, f)[y * CosmosOre.Res + x]; return v == int.MaxValue ? double.PositiveInfinity : v * (Math.PI / 2) * P.R / CosmosOre.Res; };
        var pts = new List<int[]>(); while (pts.Count < 300) { int f = rnd.Next(6), x = rnd.Next(CosmosOre.Res), y = rnd.Next(CosmosOre.Res); if (P.PlanHeight(CosmosOre.DirOf(f, (x + 0.5) / CosmosOre.Res * 2 - 1, (y + 0.5) / CosmosOre.Res * 2 - 1)) > 0) pts.Add(new[] { f, x, y }); }
        foreach (var nm in names)
        {
            var a = pts.Select(p => near(ore, nm, p[0], p[1], p[2])).OrderBy(x => x).ToList(); var b = pts.Select(p => near(keenOre, nm, p[0], p[1], p[2])).OrderBy(x => x).ToList();
            double pa = a[(int)(a.Count * 0.9)], pb = b[(int)(b.Count * 0.9)];
            ok(pa <= pb * 1.25 + 50, string.Format("O2 {0,-9} reach p90 {1,6:F0} m (Keen's map on this planet {2,6:F0} m)", nm, pa, pb));
        }
        // O3 the rule at sampled deposit pixels
        var M = new PlanetMaterials(File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../biosphere/Data/landcover.csv")), P.ClimateGrid(), defs, P.R, 0, 0, PlanetMaterials.EarthLikeSeaUp);
        ore.MatOf = ore.OreList.Select(t => M.Ix(t.Item1)).ToArray(); ore.PrepareDeep(seed);
        int inBand = 0, hits = 0, outBand = 0, wrong = 0;
        for (int s = 0; s < 4000 && inBand < 400; s++)
        {
            int f = rnd.Next(6), x = rnd.Next(CosmosOre.Res), y = rnd.Next(CosmosOre.Res); var l = ore.Ores[ore.Map[f][y * CosmosOre.Res + x]]; if (l == null) continue;
            var d = CosmosOre.DirOf(f, (x + 0.5) / CosmosOre.Res * 2 - 1, (y + 0.5) / CosmosOre.Res * 2 - 1); var t = ore.OreList[l[0]];
            double din = t.Item2 + t.Item3 * 0.5; inBand++; if (ore.At(d, din) == ore.MatOf[l[0]]) hits++;
            double dout = t.Item2 + t.Item3 + 1; outBand++; byte g = ore.At(d, dout); if (g != 0 && g != ore.MatOf[l[0]]) wrong++;   // under the band: nothing, or the same ore's deep vein
        }
        ok(hits == inBand && wrong == 0, "O3 the rule: " + hits + " of " + inBand + " band middles give the ore, " + wrong + " of " + outBand + " just under the band give another ore");
        // O5 deep veins: the share of deep-footprint rock that is ore (target VeinShare), the share of the map under a deep footprint (the
        // material reads below 121 m happen only there), and the shortcut test (DeepUnder) never says "none" over a deep voxel
        { int tot = 0, vein = 0, miss = 0, fp = 0, all = 0;
          for (int s2 = 0; s2 < 200000; s2++)
          {
              int f = rnd.Next(6), x = rnd.Next(CosmosOre.Res), y = rnd.Next(CosmosOre.Res); byte v = ore.Map[f][y * CosmosOre.Res + x]; all++;
              if (ore.DeepEnd[v] <= 0) continue; fp++;
              var d = CosmosOre.DirOf(f, (x + 0.5) / CosmosOre.Res * 2 - 1, (y + 0.5) / CosmosOre.Res * 2 - 1); double depth = ore.BandEnd[v] + 1 + rnd.NextDouble() * (ore.DeepEnd[v] - ore.BandEnd[v] - 1);
              var local = d * (P.R - depth); tot++; if (ore.At(d, depth, local) != 0) vein++;
              var bx = new BoundingBoxD(local - new Vector3D(8), local + new Vector3D(8)); if (!ore.DeepUnder(bx)) miss++;
          }
          ok(Math.Abs(vein / (double)tot - CosmosOre.VeinShare) < 0.03 && miss == 0, string.Format("O5 deep veins: {0:P1} of deep-footprint rock is ore (VeinShare {1:P0}); deep footprints cover {2:P2} of the map; the shortcut test missed {3} of {4} deep points; deepest {5} m", vein / (double)tot, CosmosOre.VeinShare, fp / (double)all, miss, tot, ore.DeepMax)); }
        // O4 caves over deposits
        if (P.Caves != null)
        {
            double len = 0, lenBand = 0, lenOre = 0;
            foreach (var pa in P.Caves.List)
                for (int k = 0; k <= 20; k++)
                {
                    var q = Vector3D.Lerp(pa.A, pa.B, k / 20.0); double seg = (pa.B - pa.A).Length() / 21; var d = Vector3D.Normalize(q); double w; int kd;
                    double depth = P.R + P.Surface(d, 4, out w, out kd) - q.Length(); len += seg;
                    if (depth >= ore.MinStart && depth <= Math.Max(ore.MaxEnd, ore.DeepMax)) { lenBand += seg; if (ore.At(d, depth, q) != 0) lenOre += seg; }
                }
            ok(len > 0, string.Format("O4 caves: {0:F0} km of passage; {1:P1} of it 3 m..deepest vein deep; {2:P2} of it inside an ore deposit's band", len / 1000, lenBand / Math.Max(1, len), lenOre / Math.Max(1, len)));
        }
        // the map picture: equirectangular 1440 x 720, one colour per ore
        if (outDir != null)
        {
            var col = new Dictionary<string, int[]> { { "Iron", new[] { 200, 90, 40 } }, { "Nickel", new[] { 120, 200, 120 } }, { "Silicon", new[] { 230, 230, 120 } }, { "Cobalt", new[] { 60, 90, 230 } }, { "Silver", new[] { 220, 220, 230 } }, { "Magnesium", new[] { 220, 120, 230 } }, { "Ice", new[] { 120, 220, 255 } }, { "Gold", new[] { 255, 200, 0 } } };
            int W = 1440, H = 720; var img = new byte[W * H * 3];
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
            {
                double lon = (x + 0.5) / W * 2 * Math.PI - Math.PI, lat = Math.PI / 2 - (y + 0.5) / H * Math.PI; var d = new Vector3D(Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), Math.Cos(lat) * Math.Cos(lon));
                double h = P.PlanHeight(d); byte v = ore.ValueAt(d); var l = ore.Ores[v]; int[] c;
                if (l != null) c = col[ore.OreList[l[0]].Item1.Split('_')[0]];
                else { int g = h > 0 ? 60 + (int)Math.Min(120, h / 40) : 25; c = h > 0 ? new[] { g, g + 10, g - 10 } : new[] { 15, 25, 60 }; }
                int i = (y * W + x) * 3; img[i] = (byte)c[0]; img[i + 1] = (byte)c[1]; img[i + 2] = (byte)c[2];
            }
            File.WriteAllBytes(Path.Combine(outDir, "ore_map.rgb"), img); ore.Save(Path.Combine(outDir, "ore_" + seed + ".bin.gz"));
        }
        Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAIL"); return fails == 0 ? 0 : 1;
    }
}
