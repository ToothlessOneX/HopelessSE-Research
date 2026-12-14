// EditCheck.cs (2026-11-10, the cm ground, step 2's check). usage: AsteroidLab.exe x --editcheck <seed> [landcover.csv] [PlanetGeneratorDefinitions.sbc]
// The ground function with edits (GroundSdf) against the game's own 1 m result for the same cut:
//   BEFORE  our 1 m voxel read (CosmosVoxels.Read, the bytes the game meshes) vs GroundSdf with no edit, along radial lines: where the
//           voxels' content crosses 127.5 (trilinear, as the mesher's surface) and where the function crosses 0 -- the base difference.
//   AFTER   the same voxels cut by the game's own rule (MyShipMiningSystem.ClusterCutOut.CutOutChunk, decompiled 2026-11-10, copied here as
//           the test's oracle: inside r-1 -> 0; the shell -> (d - r + 1) * 127.5, never raised) vs GroundSdf with that sphere as a CUT edit.
// Also the cost: one GroundSdf evaluation with and without edits near, and at cm detail (voxel 0.01).
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using VRage.Voxels; using VRageMath;
static class EditCheck
{
    // EC_GAMECONV=1: the voxels placed as the GAME places them (sample i at position i: MyPlanetShapeProvider.ReadContentRange samples minInLod * lodSize; the native mesher, measured with nmesh: a vertex at the sample index) -- the surface the player sees
    static bool GameConv = Environment.GetEnvironmentVariable("EC_GAMECONV") != "0";   // default: the game's placement (EC_GAMECONV=0: the old half-voxel one)
    static double Content(MyStorageData data, Vector3D q)   // q in the box's voxel units (voxel centres at i + 0.5), trilinear
    {
        var s = data.Size3D; double hc = GameConv ? 0 : 0.5; double fx = q.X - hc, fy = q.Y - hc, fz = q.Z - hc; int x = (int)Math.Floor(fx), y = (int)Math.Floor(fy), z = (int)Math.Floor(fz);
        if (x < 0 || y < 0 || z < 0 || x + 1 >= s.X || y + 1 >= s.Y || z + 1 >= s.Z) return double.NaN;
        double tx = fx - x, ty = fy - y, tz = fz - z, v = 0;
        for (int c = 0; c < 8; c++) { int dx = c & 1, dy = (c >> 1) & 1, dz = (c >> 2) & 1; var p = new Vector3I(x + dx, y + dy, z + dz); v += data.Content(data.ComputeLinear(ref p)) * (dx == 1 ? tx : 1 - tx) * (dy == 1 ? ty : 1 - ty) * (dz == 1 ? tz : 1 - tz); }
        return v;
    }
    static void GameCut(MyStorageData data, Vector3D sphereCentre, float radius)   // the game's CutOutChunk on content (sphere in the box's voxel units)
    {
        var size = data.Size3D; float r1 = (radius + 1f) * (radius + 1f), r2 = radius < 0.5 ? 0f : (radius - 1f) * (radius - 1f);
        for (int z = 0; z < size.Z; z++) for (int y = 0; y < size.Y; y++) for (int x = 0; x < size.X; x++)
        {
            var v = new Vector3((float)(x - sphereCentre.X), (float)(y - sphereCentre.Y), (float)(z - sphereCentre.Z)); float l2 = v.LengthSquared(); if (l2 >= r1) continue;
            var p = new Vector3I(x, y, z); int li = data.ComputeLinear(ref p); byte b = data.Content(li), b2;
            if (l2 < r2) b2 = 0; else { float n5 = (float)Math.Sqrt(l2) - radius; b2 = (byte)((n5 + 1f) * 127.5f); if (b2 >= b) b2 = (byte)(b * n5); }
            if (b2 < b) data.Content(li, b2);
        }
    }
    static double VoxTop(MyStorageData data, Vector3D boxMinLocal, Vector3D dir, double R, double lo, double hi)   // planet-local radial line
    {
        double prev = double.NaN, prevH = double.NaN;
        for (double h = hi; h >= lo; h -= 0.02)
        {
            var q = dir * (R + h) - boxMinLocal; double c = Content(data, q); if (double.IsNaN(c)) { prev = double.NaN; continue; }
            if (!double.IsNaN(prev) && prev < 127.5 && c >= 127.5) return prevH - 0.02 * (127.5 - prev) / (c - prev);
            prev = c; prevH = h;
        }
        return double.NaN;
    }
    static string Stats(List<double> v)
    {
        if (v.Count == 0) return "no lines"; var a = new List<double>(); foreach (var x in v) a.Add(Math.Abs(x)); a.Sort();
        Func<double, double> p = f => a[Math.Min(a.Count - 1, (int)(f * a.Count))];
        return v.Count + " lines: |diff| median " + p(0.5).ToString("0.000") + " / p90 " + p(0.9).ToString("0.000") + " / p99 " + p(0.99).ToString("0.000") + " / max " + a[a.Count - 1].ToString("0.000") + " m";
    }

    public static int Run(int seed, string landcover, string defs)
    {
        Environment.SetEnvironmentVariable("COSMOS_NOFINE", "1");
        var P = CosmosPlanet.Make(120, seed);
        landcover = landcover ?? "/home/claude/wt-perf/projects/biosphere/Data/landcover.csv";
        defs = defs ?? Path.Combine(Environment.GetEnvironmentVariable("LAB_GAME_DATA") ?? "/mnt/user-data/uploads/Data", "PlanetGeneratorDefinitions.sbc");
        var M = new PlanetMaterials(File.ReadAllText(landcover), P.ClimateGrid(), File.ReadAllText(defs), P.R, 0, 0, PlanetMaterials.EarthLikeSeaUp);
        double hiH = -1e9; foreach (var v in P.H) hiH = Math.Max(hiH, v); int size = 32; while (size < 2 * (P.R + hiH + 200)) size *= 2;
        var V = new CosmosVoxels(P, M, new Vector3D(size / 2.0)); V.Stone = M.Ix("Stone"); V.MakeBounds(); int prevCache = CosmosVoxels.CacheMB; CosmosVoxels.CacheMB = 0;
        var rnd = new Random(seed * 7919 + 3); var before = new List<double>(); var after = new List<double>(); var afterIn = new List<double>(); int cells = 0;
        var data = new MyStorageData(); const int N = 24; data.Resize(new Vector3I(N));
        foreach (double radius in new[] { 1.3, 2.5, 4.0 })
            for (int k = 0; k < 12; k++)
            {
                Vector3D d; double w; int kind; double h;
                do { d = new Vector3D(rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1); d.Normalize(); h = P.Surface(d, 1, out w, out kind); } while (kind != 0 || h < 2);
                var c = d * (P.R + h);                                  // planet-local: the cut's centre on the ground
                var stor = c + V.C; var mn = new Vector3I((int)Math.Floor(stor.X) - N / 2, (int)Math.Floor(stor.Y) - N / 2, (int)Math.Floor(stor.Z) - N / 2);
                V.Read(data, MyStorageDataTypeFlags.Content, Vector3I.Zero, 0, mn, mn + new Vector3I(N - 1)); cells++;
                var boxMinLocal = new Vector3D(mn) - V.C;                // planet-local position of the box's voxel corner (0,0,0)
                var G = new GroundSdf(P);
                var e1 = new Vector3D(-d.Y, d.X, 0); if (e1.LengthSquared() < 1e-6) e1 = new Vector3D(1, 0, 0); e1.Normalize(); var e2 = Vector3D.Cross(d, e1);
                var dirs = new List<Vector3D>();
                for (int j = 0; j < 25; j++) { double ox = (j % 5 - 2) * radius * 0.4, oy = (j / 5 - 2) * radius * 0.4; var q = c + e1 * ox + e2 * oy; q.Normalize(); dirs.Add(q); }
                foreach (var q in dirs)
                {
                    double tv = VoxTop(data, boxMinLocal, q, P.R, h - 8, h + 8), tf = G.TopAlong(q, h - 8, h + 8, 1, 0.002);
                    if (!double.IsNaN(tv) && !double.IsNaN(tf)) before.Add(tv - tf);
                }
                GameCut(data, c - boxMinLocal - new Vector3D(Environment.GetEnvironmentVariable("EC_HALF") == "1" ? 0.5 : 0), (float)radius);
                G.Add(new GroundSdf.Edit { Seq = 1, Op = GroundSdf.Op.Cut, Kind = GroundSdf.Kind.Sphere, A = c, R = radius });
                for (int j = 0; j < dirs.Count; j++)
                {
                    var q = dirs[j]; double tv = VoxTop(data, boxMinLocal, q, P.R, h - 8, h + 8), tf = G.TopAlong(q, h - 8, h + 8, 1, 0.002);
                    if (double.IsNaN(tv) || double.IsNaN(tf)) continue; after.Add(tv - tf);
                    var off = q * (P.R + h) - c; if (off.Length() < radius * 0.6) afterIn.Add(tv - tf);   // lines through the hole itself
                }
            }
        Console.WriteLine("EDITCHECK seed " + seed + ", " + cells + " cells of " + N + "^3 at 1 m, sphere cuts r 1.3 / 2.5 / 4 m on the ground");
        Console.WriteLine("BEFORE the mesher's surface (our voxels) vs the function (no edit): " + Stats(before));
        Console.WriteLine("AFTER  the game's 1 m cut vs the function's exact cut: " + Stats(after) + "; through the hole only " + Stats(afterIn));
        // cost
        var G2 = new GroundSdf(P); var dd = new Vector3D(0.3, 0.8, 0.52); dd.Normalize(); double w2; int k2; double h2 = P.Surface(dd, 1, out w2, out k2); var at = dd * (P.R + h2);
        Func<GroundSdf, double, double> us = (g, vox) => { var sw = Stopwatch.StartNew(); int n = 0; double s = 0; while (sw.ElapsedMilliseconds < 600) { s += g.At(at + new Vector3D(n % 7 * 0.01, 0, 0), vox); n++; } return sw.Elapsed.TotalMilliseconds * 1000 / n; };
        double u0 = us(G2, 1); for (int i = 0; i < 2000; i++) G2.Add(new GroundSdf.Edit { Seq = i + 1, Op = GroundSdf.Op.Cut, Kind = GroundSdf.Kind.Sphere, A = at + new Vector3D(rnd.NextDouble() * 400 - 200, rnd.NextDouble() * 400 - 200, rnd.NextDouble() * 400 - 200), R = 2.5 });
        G2.Add(new GroundSdf.Edit { Seq = 3000, Op = GroundSdf.Op.Cut, Kind = GroundSdf.Kind.Sphere, A = at, R = 2.5 });
        double u1 = us(G2, 1), u2 = us(G2, 0.01);
        Console.WriteLine("COST one evaluation: no edits " + u0.ToString("0.00") + " us; 2001 edits in the BVH (one at the point) " + u1.ToString("0.00") + " us; the same at cm detail (voxel 0.01) " + u2.ToString("0.00") + " us");
        CosmosVoxels.CacheMB = prevCache;
        return 0;
    }
}
