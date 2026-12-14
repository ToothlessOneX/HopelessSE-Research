// StandGenSim (prototype 2026-11-03): the stand generator (Core/StandGen.cs) on Keen's REAL EarthLike surface, off the game.
// - Ground: Keen's own planet shape (Tests/KeenShape.cs: his heightmaps + detail texture through the game's MyPlanetShapeProvider code).
// - Biome and ground material: the plugin's own Core/LandCover.cs on Hopeless Water's manifest (biome/earthlike_v7.hhyd), as in game.
// - Spots: the game's own MyRandom (seed per sector) and ComputeRandomItemPosition rule: basisX * rnd(-1,1) + basisY * rnd(-1,1).
//   MODEL: the sector basis is a 200 m square tangent to the planet (the game's GeSectorWorldParameters uses its cube-face grid).
// - Normal: MODEL, from the real surface sampled 0.5 m around the spot (the game's QuerySurfaceParameters returns its own normal).
// - Gap: for each kept tree, the real ground sampled on a ring at the trunk radius; gap = how far the lowest ring point lies under the
//   spot (the game sets the item's origin on the spot, upright). Measured, not assumed.
// Output: <out>/stand_sum.txt, <out>/items_<n>.csv (x east, z north, y up, local metres), <out>/ground_<n>.f32 (height grid, 1 m)
// usage: mono StandGenSim.exe <landcover.csv> <earthlike_v7.hhyd> <out dir> [sectors]      env SPOTS=0.06 BIOME=tropical
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq;
using HopelessBiosphere.Core; using HopelessWorlds; using VRage.Library.Utils; using VRage; using VRageMath;

static class StandGenSim
{
    static List<double> Sorted(List<double> l) { var c = new List<double>(l); c.Sort(); return c; }
    static int Main(string[] a)
    {
        string dir = Environment.GetEnvironmentVariable("TICKSIM_PLANET") ?? "/home/claude/planets/EarthLike", outDir = a[2]; Directory.CreateDirectory(outDir);
        int sectors = a.Length > 3 ? int.Parse(a[3]) : 6; int fail = 0;
        StandGen.SpotsPerM2 = double.Parse(Environment.GetEnvironmentVariable("SPOTS") ?? "0.06");
        var err = LandCover.Load(File.ReadAllText(a[0])); if (err != null) { Console.WriteLine("FAIL landcover: " + err); return 1; }
        Manifest mf; using (var s = File.OpenRead(a[1])) mf = Manifest.Read(s);
        var g = new ClimateGrid { W = mf.ClimW, H = mf.ClimH, Lapse = mf.Lapse, Mean = mf.ClimMean, Elev = mf.ClimElev, Rain = mf.ClimPrecip, Warm = mf.ClimWarm };
        var shape = KeenShape.Make(dir, 2048, 60000f, -0.01f, 0.12f, Path.Combine(dir, "detail4.u8"), 1024, 384f, 5f, 30f, 80f, 0f);
        var surf = KeenShape.Surface(shape, true);
        int biome = LandCover.TropicalRain;
        // Rules. Tropical trees: BCI ~430 stems/ha >= 10 cm (research/tree_roster.md). Clustering: Condit et al. 2000 (nearly every
        // BCI species more aggregated than random); stand size, gaps, floor and slope limits: GAME CHOICE until measured.
        var tree = new StandGen.Rule { Name = "tree", Seed = 11, PerHa = 430, StandM = 22, RadiusM = 9, Floor = 0.35, Empty = 0.12, MaxSlopeDeg = double.Parse(Environment.GetEnvironmentVariable("TREESLOPE") ?? "40") };
        var shrub = new StandGen.Rule { Name = "shrub", Seed = 23, PerHa = 600, StandM = 22, RadiusM = 9, Floor = 0.35, Empty = 0.12, MaxSlopeDeg = 45, Openings = true };
        tree.Seed = 11; shrub.Seed = 11; tree.SpotSalt = 1; shrub.SpotSalt = 2;   // the same lattice: shrubs fill the openings of the tree stands
        StandGen.Prepare(tree); StandGen.Prepare(shrub);
        Console.WriteLine("field mean (measured): tree " + tree.MeanField.ToString("0.000") + ", shrub " + shrub.MeanField.ToString("0.000"));
        double pmaxTree = tree.PerHa / 1e4 / StandGen.SpotsPerM2 / tree.MeanField;   // p at a stand centre (field 1)
        Console.WriteLine("spots " + StandGen.SpotsPerM2 + "/m2 (Keen 0.0034, x" + (StandGen.SpotsPerM2 / 0.0034).ToString("0.0") + "); tree p at a stand centre " + pmaxTree.ToString("0.00") + (pmaxTree > 1 ? " (CAPPED: too few spots)" : ""));

        // tropical land places (random directions, the plugin's own biome)
        var rnd = new Random(5); var sum = new List<string>(); double totTrees = 0, totShrubs = 0, totHa = 0; long steep = 0, spots = 0, onTree = 0, onTreeFlat = 0;
        var centreOff = new List<double>(); var gaps = new List<double>(); var resid = new List<double>(); int over = 0, overFlat = 0, over1 = 0, ringDrop = 0; var overSamples = new List<string>(); var gapBy = new SortedDictionary<int, List<double>>(); var slopes = new List<double>(); double msStand = 0, msGround = 0; var nn = new List<double>();
        for (int n = 0; n < sectors; n++)
        {
            Vector3D d0 = Vector3D.Zero; double h0 = 0;
            for (int t = 0; t < 400000; t++)
            {
                var d = Vector3D.Normalize(new Vector3D(rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1));
                if (mf.Ocean(d) || mf.LakeAt(d) >= 0) continue;
                double r0 = surf(d); if (double.IsNaN(r0)) continue; double hh = r0 - mf.R;
                if (LandCover.BiomeAt(g, d.X * r0, d.Y * r0, d.Z * r0, hh) != biome) continue;
                d0 = d; h0 = r0; break;
            }
            if (d0 == Vector3D.Zero) { Console.WriteLine("SKIP no tropical land found"); return 0; }
            var east = Vector3D.Normalize(Vector3D.Cross(Vector3D.Up, d0)); if (!east.IsValid() || east.LengthSquared() < 0.5) east = Vector3D.Normalize(Vector3D.Cross(Vector3D.Forward, d0));
            var north = Vector3D.Cross(d0, east); var c0 = d0 * h0; Vector3D bx = east * 100, by = north * 100;
            Func<Vector3D, Vector3D> ground = p => { var dd = Vector3D.Normalize(p); return dd * surf(dd); };
            // the game's spot count and positions
            var hg = new double[203 * 203]; for (int j = 0; j < 203; j++) for (int i = 0; i < 203; i++) { var q = ground(c0 + east * (i - 101) + north * (j - 101)); hg[j * 203 + i] = q.Length() - h0; }
            Func<double, double, double> mesh = (x, z) => { double fx = x + 101, fz = z + 101; int i0 = Math.Max(0, Math.Min(201, (int)Math.Floor(fx))), j0 = Math.Max(0, Math.Min(201, (int)Math.Floor(fz))); double tx = fx - i0, tz = fz - j0;
                return (hg[j0 * 203 + i0] * (1 - tx) + hg[j0 * 203 + i0 + 1] * tx) * (1 - tz) + (hg[(j0 + 1) * 203 + i0] * (1 - tx) + hg[(j0 + 1) * 203 + i0 + 1] * tx) * tz; };
            double area = bx.Cross(by).Length() * 4; int count = (int)(area * StandGen.SpotsPerM2);
            var rng = new MyRandom(1000 + n); bool grid = Environment.GetEnvironmentVariable("RANDOM") != "1"; int side = (int)Math.Round(Math.Sqrt(count)); if (grid) count = side * side;
            var rows = new List<string> { "x,z,y,kind,slope_deg,gap_m" }; int trees = 0, shrubs = 0; var treeXY = new List<Vector2D>();
            for (int i = 0; i < count; i++)
            {
                double u, v; if (grid) StandGen.Candidate(i, side, 1000 + n, out u, out v); else { u = rng.NextFloat(-1, 1); v = rng.NextFloat(-1, 1); } var sw = Stopwatch.StartNew();
                var P = ground(c0 + bx * u + by * v); var up = Vector3D.Normalize(P);
                var t1 = Vector3D.Normalize(Vector3D.Cross(up, north)); var t2 = Vector3D.Cross(t1, up);
                var nrm = Vector3D.Normalize(Vector3D.Cross(ground(P + t1 * 0.5) - ground(P - t1 * 0.5), ground(P + t2 * 0.5) - ground(P - t2 * 0.5)));
                if (nrm.Dot(up) < 0) nrm = -nrm;
                int mat = LandCover.Pick(LandCover.BiomeAt(g, P.X, P.Y, P.Z, P.Length() - mf.R), P.X, P.Y, P.Z);
                msGround += sw.Elapsed.TotalMilliseconds; spots++;
                double cs = nrm.Dot(up), sl = Math.Acos(Math.Min(1, cs)) * 180 / Math.PI; string mname = LandCover.Materials[mat];
                bool treeGround = LandCover.BiomeAt(g, P.X, P.Y, P.Z, P.Length() - mf.R) == biome;   // we own the whole surface: trees on every ground of the biome (BCI 430/ha is over the whole plot)
                sw.Restart(); double p; int why = treeGround ? StandGen.Keep(tree, P.X, P.Y, P.Z, cs, out p) : 2; string kind = null;
                if (treeGround) { onTree++; if (why != 1) onTreeFlat++; }
                if (why == 1) steep++;
                if (why == 0) kind = "tree";
                else if (StandGen.Keep(shrub, P.X, P.Y, P.Z, cs, out p) == 0) kind = "shrub";
                msStand += sw.Elapsed.TotalMilliseconds;
                if (kind == null) continue;
                var L = P - c0; double lx = L.Dot(east), lz = L.Dot(north), ly = (P.Length() - h0);
                double gap = 0;
                if (kind == "tree")
                {
                    // the plugin's own ring check (4 extra ground queries per kept tree, the same surface call the game uses): drop the
                    // tree when the ground under its base falls more than sink + 0.9 m anywhere on a 0.6 m ring (a step or a ledge)
                    { double sk = 0.4 * Math.Tan(sl * Math.PI / 180) + 0.05, ga = 0; for (int k = 0; k < 4; k++) { double ang = k * Math.PI / 2 + 0.785; var q = ground(P + (t1 * Math.Cos(ang) + t2 * Math.Sin(ang)) * 0.6); ga = Math.Max(ga, P.Length() - q.Length()); }
                      if (Environment.GetEnvironmentVariable("RING") != "0" && ga > sk + 0.9) { ringDrop++; continue; } }
                    const double trunkR = 0.4;   // GAME: base radius of our tropical trunks; the ring tested
                    double lx0 = (P - c0).Dot(east), lz0 = (P - c0).Dot(north), y0c = P.Length() - h0; double low = mesh(lx0, lz0);
                    for (int k = 0; k < 8; k++) { double ang = k * Math.PI / 4; low = Math.Min(low, mesh(lx0 + Math.Cos(ang) * trunkR, lz0 + Math.Sin(ang) * trunkR)); }
                    gap = y0c - low;                                   // origin over the lowest mesh point under the base ring
                    centreOff.Add(y0c - mesh(lx0, lz0));
                    double sink = trunkR * Math.Tan(sl * Math.PI / 180) + 0.05; double res = gap - sink; if (res > 0.05) { over++; if (sl < 20) overFlat++; } if (res > 0.95) over1++; resid.Add(res);
                    gaps.Add(gap); slopes.Add(sl); int bin = Math.Min(5, (int)(sl / 10)); if (!gapBy.ContainsKey(bin)) gapBy[bin] = new List<double>(); gapBy[bin].Add(gap); trees++; treeXY.Add(new Vector2D(lx, lz));
                }
                else shrubs++;
                rows.Add(string.Format("{0:0.00},{1:0.00},{2:0.000},{3},{4:0.0},{5:0.000}", lx, lz, ly, kind, sl, gap));
            }
            File.WriteAllLines(Path.Combine(outDir, "items_" + n + ".csv"), rows);
            // ground grid 200 x 200 m, 1 m, heights over the sector centre's ground
            {
                var bw = new BinaryWriter(File.Create(Path.Combine(outDir, "ground_" + n + ".f32")));
                for (int j = 0; j <= 200; j++) for (int i = 0; i <= 200; i++) { var q = ground(c0 + east * (i - 100) + north * (j - 100)); bw.Write((float)(q.Length() - h0)); }
                bw.Close();
            }
            // nearest-neighbour spacing of trees (inner 160 m, so edges do not bias it)
            foreach (var p0 in treeXY) { if (Math.Abs(p0.X) > 80 || Math.Abs(p0.Y) > 80) continue; double best = 1e9; foreach (var q in treeXY) { if (q == p0) continue; best = Math.Min(best, (q - p0).LengthSquared()); } nn.Add(Math.Sqrt(best)); }
            double ha = area / 1e4; totHa += ha; totTrees += trees; totShrubs += shrubs;
            sum.Add(string.Format("sector {0}: lat {1:0.0} lon {2:0.0}, ground {3:0} m, {4} spots, {5} trees ({6:0}/ha), {7} shrubs ({8:0}/ha)", n,
                Math.Asin(d0.Y) * 180 / Math.PI, Math.Atan2(d0.X, -d0.Z) * 180 / Math.PI, h0 - mf.R, count, trees, trees / ha, shrubs, shrubs / ha));
            Console.WriteLine(sum.Last());
        }
        gaps.Sort(); slopes.Sort(); nn.Sort();
        Func<List<double>, double, double> Q = (l, q) => l.Count == 0 ? double.NaN : l[Math.Min(l.Count - 1, (int)(q * l.Count))];
        double treeShare = (double)onTree / spots, perHaTreeGround = totTrees / (totHa * onTreeFlat / spots);
        var lines = new List<string>(sum) {
            string.Format("trees {0:0}/ha over all ground; {1:0}/ha on tree ground ({2:0.0} % of spots in the biome). Target 430/ha (BCI)", totTrees / totHa, perHaTreeGround, 100 * treeShare),
            string.Format("trees {0:0}/ha on tree ground that is not too steep (the ground where a tree may stand)", totTrees / (totHa * onTreeFlat / spots)),
            string.Format("shrubs {0:0}/ha", totShrubs / totHa),
            string.Format("tree spacing (nearest neighbour) p10 {0:0.0} m, median {1:0.0} m, p90 {2:0.0} m", Q(nn, 0.1), Q(nn, 0.5), Q(nn, 0.9)),
            string.Format("tree ground slope p50 {0:0.0}, p99 {1:0.0}, max {2:0.0} deg; spots dropped as too steep {3}", Q(slopes, 0.5), Q(slopes, 0.99), slopes.Count > 0 ? slopes.Last() : 0, steep),
            string.Format("tree base gap at 0.4 m radius: p50 {0:0.000} m, p99 {1:0.000} m, max {2:0.000} m", Q(gaps, 0.5), Q(gaps, 0.99), gaps.Count > 0 ? gaps.Last() : 0),
            "tree base gap by ground slope: " + string.Join("; ", gapBy.Select(kv => { kv.Value.Sort(); return string.Format("{0}-{1} deg n={2} p99 {3:0.00} m max {4:0.00} m", kv.Key * 10, kv.Key * 10 + 10, kv.Value.Count, Q(kv.Value, 0.99), kv.Value.Last()); })),
            string.Format("sink rule 0.4 m x tan(slope) + 0.05 m: trees still with a gap > 5 cm: {0} of {1} ({2:0.00} %), {3} of them on slopes under 20 deg", over, gaps.Count, 100.0 * over / Math.Max(1, gaps.Count), overFlat),
            string.Format("with a trunk that goes 1.0 m into the ground under its sunk origin: trees floating {0} of {1} ({2:0.000} %), dropped by the ring check {5}; residual p99 {3:0.00} m, p99.9 {4:0.00} m", over1, gaps.Count, 100.0 * over1 / Math.Max(1, gaps.Count), Q(Sorted(resid), 0.99), Q(Sorted(resid), 0.999), ringDrop),
            string.Format("spot origin vs 1 m ground mesh: p1 {0:0.00}, p50 {1:0.00}, p99 {2:0.00} m (+ = over the mesh)", Q(Sorted(centreOff), 0.01), Q(Sorted(centreOff), 0.5), Q(Sorted(centreOff), 0.99)),
            string.Format("time per spot: stand rule {0:0.0000} ms; ground+normal+material (sim, MODEL of the game's query) {1:0.0000} ms", msStand / spots, msGround / spots) };
        File.WriteAllLines(Path.Combine(outDir, "stand_sum.txt"), lines); foreach (var l in lines.Skip(sum.Count)) Console.WriteLine(l);
        if (Math.Abs(perHaTreeGround - 430) / 430 > 0.15) { Console.WriteLine("FAIL S1 tree density on usable tree ground within 15 % of 430/ha: " + perHaTreeGround.ToString("0")); fail++; } else Console.WriteLine("PASS S1 tree density on usable tree ground within 15 % of 430/ha");
        return fail;
    }
}
