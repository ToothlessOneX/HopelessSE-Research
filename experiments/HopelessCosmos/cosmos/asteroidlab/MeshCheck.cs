// MeshCheck.cs (2026-11-10): THE COLLISION MESH ADAPTER, measured. usage: AsteroidLab.exe x --meshcheck <seed>
// GroundMesh (surface nets on the ground function) for 8 m cells -- the game's collision cell (MyVoxelPhysicsBody: 8 voxels of 1 m) -- on
// the steepest land and round edits (a 2 m cut, a 0.3 m wall), at 1 / 0.5 / 0.25 / 0.1 m. For each: the gap between the mesh and the
// function (random points on the triangles, searched along the triangle's normal for the surface), the triangles a cell (the game's own
// 1 m mesh has about 2 per 1 m^2 of ground), the build time a cell, and triangles wound the wrong way (normal not into the air).
using System; using System.Collections.Generic; using System.Diagnostics; using VRageMath;
static class MeshCheck
{
    public static int Run(int seed)
    {
        Environment.SetEnvironmentVariable("COSMOS_NOFINE", "1");
        var P = CosmosPlanet.Make(120, seed); var B = new CosmosBounds(P, CosmosBounds.FINE_M, CosmosBounds.FINE_VOX, CosmosBounds.FINE_SLACK);
        var G = new GroundSdf(P, B); var rnd = new Random(seed * 13 + 1); double w; int k = 0;
        Func<Vector3D, double> H = d => P.Surface(d, 1, out w, out k);
        var cand = new List<KeyValuePair<double, Vector3D>>();
        for (int i = 0; i < 8000; i++)
        {
            var d = new Vector3D(rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1); d.Normalize(); double h0 = H(d); if (k != 0 || h0 < 1) continue;
            var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); double s = Math.Abs(H(Vector3D.Normalize(d + e1 / P.R)) - H(Vector3D.Normalize(d - e1 / P.R))) / 2;
            cand.Add(new KeyValuePair<double, Vector3D>(s, d));
        }
        cand.Sort((a, b) => b.Key.CompareTo(a.Key));
        var cells = new List<Vector3D>();
        for (int i = 0; i < 20; i++) { var d = cand[i * 3].Value; cells.Add(d * (P.R + H(d)) - new Vector3D(4)); }
        for (int i = 0; i < 10; i++)
        {   // edits: a 2 m cut and a 0.3 m wall on gentler ground
            var d = cand[cand.Count / 2 + i * 11].Value; var c = d * (P.R + H(d));
            if (i % 2 == 0) G.Add(new GroundSdf.Edit { Seq = i + 1, Op = GroundSdf.Op.Cut, Kind = GroundSdf.Kind.Sphere, A = c, R = 2 });
            else { var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var m = MatrixD.Identity; m.Right = e1; m.Up = d; m.Backward = Vector3D.Cross(d, e1); m.Translation = c + d * 1.2; G.Add(new GroundSdf.Edit { Seq = i + 1, Op = GroundSdf.Op.Fill, Kind = GroundSdf.Kind.Box, A = new Vector3D(-0.15, -1.5, -2.5), B = new Vector3D(0.15, 1.5, 2.5), M = m }); }
            cells.Add(c - new Vector3D(4));
        }
        Console.WriteLine("MESHCHECK seed " + seed + ": " + cells.Count + " cells of 8 m (20 on the steepest land, 10 round edits: 2 m cuts, 0.3 m walls)");
        int fail = 0;
        foreach (double step in new[] { 1.0, 0.5, 0.25, 0.1 })
        {
            int n = (int)Math.Round(8 / step); long tris = 0, wrong = 0, holes = 0; var gaps = new List<double>(); var sw = new Stopwatch();
            foreach (var mn in cells)
            {
                sw.Start(); var M = GroundMesh.Build(G, mn, n, step); sw.Stop();
                tris += M.T.Count / 3;
                for (int t = 0; t < M.T.Count; t += 3)
                {
                    var a = M.V[M.T[t]]; var b = M.V[M.T[t + 1]]; var c = M.V[M.T[t + 2]]; var nrm = Vector3D.Cross(b - a, c - a); double area = nrm.Length(); if (area < 1e-12) continue; nrm /= area;
                    var cen = (a + b + c) / 3; double probe = Math.Max(0.02, step * 0.3);
                    if (G.At(cen + nrm * probe, 1) > 0 && G.At(cen - nrm * probe, 1) <= 0) wrong++;
                    if (rnd.NextDouble() < 150.0 / Math.Max(1, M.T.Count / 3))
                    {   // a random point on it: the surface along the normal within +-step (bisection), else a hole of the mesh
                        double u = rnd.NextDouble(), v = rnd.NextDouble(); if (u + v > 1) { u = 1 - u; v = 1 - v; } var q = a + (b - a) * u + (c - a) * v;
                        double lo = -step, hi = step; double glo = G.At(q + nrm * lo, 1), ghi = G.At(q + nrm * hi, 1);
                        if ((glo > 0) == (ghi > 0)) { holes++; continue; }
                        for (int it = 0; it < 30; it++) { double m = (lo + hi) / 2; double gm = G.At(q + nrm * m, 1); if ((gm > 0) == (glo > 0)) { lo = m; glo = gm; } else hi = m; }
                        gaps.Add(Math.Abs((lo + hi) / 2));
                    }
                }
            }
            gaps.Sort(); Func<double, double> pc = f => gaps.Count == 0 ? double.NaN : gaps[Math.Min(gaps.Count - 1, (int)(f * gaps.Count))];
            bool ok = wrong <= tris / 1000 && (step > 0.3 || pc(0.99) < step * 0.5);
            if (!ok) fail++;
            Console.WriteLine((ok ? "PASS" : "FAIL") + "  MESH " + step + " m: " + (tris / (double)cells.Count).ToString("0") + " triangles a cell, " + (sw.Elapsed.TotalMilliseconds / cells.Count).ToString("0.0") + " ms a cell (CPU); gap to the function median " + (pc(0.5) * 100).ToString("0.0") + " / p99 " + (pc(0.99) * 100).ToString("0.0") + " / max " + (pc(1) * 100).ToString("0.0") + " cm (" + gaps.Count + " points, " + holes + " without the surface within a spacing); wound wrong " + wrong);
        }
        return fail;
    }
}
