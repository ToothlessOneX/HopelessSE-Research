// GroundScan.cs (2026-11-08). HOPELESS COSMOS: THE DETECTION SCAN of the ground (the world spec: "A scanner that confirms each checklist item
// actually appears ... Anything missing points to a process you haven't modelled"; the Overlord, 2026-11-08: find faults planet-wide, not by
// looking at one spot). Every land point of an equal-angle grid (SPACING m) on the whole planet is read with the plugin's own
// CosmosPlanet.Surface at the 1 m voxel, with its neighbours:
//   STEP     the largest height change to the 4 points 2 m away. Over STEP_MAX (6 m in 2 m: 72 deg) is a wall the processes never make
//            (the tiles' critical slope is Sc 1.25 = 51 deg; Roering et al. 1999) -- a seam, a cut or a cliff of a shape rule
//   SPIKE    the height against the mean of the 8 points 16 m round it. Over SPIKE_MAX (20 m) is a lone bump or pit
//   SLOPE    the gradient over 16 m (the steepest of the ring's 4 axes), degrees: its share over 35 and 50 deg and its median per relief class --
//            compared with DiBiase et al. 2012 (ESPL 37): mean slopes 16-20 deg at 40-100 m/Ma, 28-34 deg at 150-500, 36-43 deg at 500-1000
// Output: totals, faults per km2, the worst FAULTS points (with their directions: lab render cosmos HW_TARGET=dir:... shows them), the slope
// table, and a fault map (scan_map.bin: equirectangular count of faults) for map.py.
// usage: AsteroidLab.exe x --scan <seed> [spacing m] [out dir]
using System; using System.Collections.Generic; using System.Linq; using System.Threading.Tasks; using VRageMath;

static class GroundScan
{
    static readonly bool RawOnly = Environment.GetEnvironmentVariable("SCAN_RAW") != null;   // the heights dump holds Raw (the ground before the river stage): lab diff then sees the tiles alone
    public static double STEP_MAX = 6, SPIKE_MAX = 20, FACET_RMS = 1.0;
    static readonly bool FACET = Environment.GetEnvironmentVariable("SCAN_FACET") != "0";   // the pyramid detector (17 more reads a steep point; SCAN_FACET=0 off)
    static long facetN, facetHit; static List<double> facetRms = new List<double>(); const int FAULTS = 40, MW = 720, MH = 360;

    public static int Run(int seed, double spacing, string outDir)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var P = CosmosPlanet.Make(120, seed); double R = P.R;
        Console.WriteLine("SCAN planet seed " + seed + " made in " + sw.ElapsedMilliseconds + " ms; fine tiles: " + (P.Fine != null ? P.Fine.Note : "none"));
        int n = (int)Math.Ceiling(Math.PI / 2 * R / spacing);
        // SCAN_FOCUS (tests): "x,y,z,metres" or "peak:<k>,metres" (the k-th highest summit of the plan, 20 km apart, as the renderer's peak:k) --
        // only the points within that distance (with COSMOS_FINE_FOCUS at the same place: a quick test of a process change on ~40 tiles)
        Vector3D fc = Vector3D.Zero; double fcos = -2; var sf = Environment.GetEnvironmentVariable("SCAN_FOCUS");
        if (sf != null)
        {
            var q = sf.Split(',');
            if (q[0].StartsWith("peak:")) { int kk = int.Parse(q[0].Substring(5)); var seen = new List<Vector3D>(); foreach (int c in Enumerable.Range(0, P.G.Count).OrderByDescending(c => P.H[c])) { if (seen.Any(v => Vector3D.Dot(v, P.G.Dir[c]) > Math.Cos(20000 / R))) continue; seen.Add(P.G.Dir[c]); if (seen.Count > kk) break; } fc = seen[kk]; fcos = Math.Cos(double.Parse(q[1]) / R); }
            else { fc = Vector3D.Normalize(new Vector3D(double.Parse(q[0]), double.Parse(q[1]), double.Parse(q[2]))); fcos = Math.Cos(double.Parse(q[3]) / R); }
            Console.WriteLine("SCAN focus dir:" + fc.X.ToString("0.000000") + "," + fc.Y.ToString("0.000000") + "," + fc.Z.ToString("0.000000") + " within " + (Math.Acos(fcos) * R).ToString("0") + " m");
        }
        long land = 0, steps = 0, spikes = 0, over35 = 0, over50 = 0; var faults = new List<Tuple<double, string>>(); var map = new int[MW * MH];
        var slopeByBand = new List<double>[6]; for (int b = 0; b < 6; b++) slopeByBand[b] = new List<double>();
        double[] bandTop = { 300, 800, 1300, 1800, 2500, 1e9 };
        // DiBiase et al. 2012 (ESPL 37, San Gabriel Mts): MEAN hillslope angle by erosion rate (m/Ma) -- in steady state the erosion rate is the
        // rock uplift, so the points are binned by the plan's uplift field (CosmosControl.U): 0-40 m/Ma (no value), 40-100: 16-20 deg, 100-150
        // (no value), 150-500: 28-34 deg, 500-1000: 36-43 deg, over 1000 (threshold hillslopes: 36-43 deg and no further, Montgomery & Brandon 2002)
        double[] uTop = { 40, 100, 150, 500, 1000, 1e9 }; string[] uRef = { "no value", "16-20", "no value", "28-34", "36-43", "36-43 (threshold)" };
        var slopeByU = new List<double>[6]; for (int b = 0; b < 6; b++) slopeByU[b] = new List<double>();
        var hgt = new float[6 * n * n]; var zone = new byte[6 * n * n]; var edit = new byte[6 * n * n]; var flt = new byte[6 * n * n]; for (int q = 0; q < hgt.Length; q++) hgt[q] = float.NaN;
        var zF = new long[3, 3];   // [zone: 0 held floor, 1 its ramp, 2 away from the rivers][land, steps, spikes] (zones from the tiles' mask; all 2 without tiles)
        object lk = new object(); sw.Restart();
        Parallel.For(0, 6 * n, row =>
        {
            int f = row / n, j = row % n; long lLand = 0, lSteps = 0, lSpikes = 0, l35 = 0, l50 = 0; var lFaults = new List<Tuple<double, string>>(); var lSlope = new List<double>[6]; for (int b = 0; b < 6; b++) lSlope[b] = new List<double>(); var lU = new List<double>[6]; for (int b = 0; b < 6; b++) lU[b] = new List<double>();
            for (int i = 0; i < n; i++)
            {
                var d = PlanGrid.At(f, (i + 0.5) / n * 2 - 1, (j + 0.5) / n * 2 - 1); double plan = P.PlanHeight(d); if (plan < -20) continue; if (fcos > -2 && Vector3D.Dot(d, fc) < fcos) continue;
                double w; int k; double h0 = P.Surface(d, 1, out w, out k); if (h0 < 0 && k == 1) continue;   // the sea floor: not scanned here
                lLand++; hgt[row * n + i] = (float)(RawOnly ? P.Raw(d, 1) : h0); int zn = P.Fine == null ? 2 : (P.Fine.Mask(d) < 0.02 ? 0 : P.Fine.Mask(d) < 0.98 ? 1 : 2); zone[row * n + i] = (byte)zn; if (P.Fine != null) edit[row * n + i] = (byte)P.Fine.Edited(d);
                var t1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var t2 = Vector3D.Cross(d, t1);
                Func<double, double, double> at = (a, b) => { double w2; int k2; return P.Surface(Vector3D.Normalize(d + (t1 * a + t2 * b) / R), 1, out w2, out k2); };
                double e = at(2, 0), wv = at(-2, 0), nn = at(0, 2), s = at(0, -2);
                double step = Math.Max(Math.Max(Math.Abs(e - h0), Math.Abs(wv - h0)), Math.Max(Math.Abs(nn - h0), Math.Abs(s - h0)));
                double r0 = at(16, 0), r1 = at(-16, 0), r2 = at(0, 16), r3 = at(0, -16), r4 = at(11.3, 11.3), r5 = at(-11.3, -11.3), r6 = at(11.3, -11.3), r7 = at(-11.3, 11.3);
                double mean = (r0 + r1 + r2 + r3 + r4 + r5 + r6 + r7) / 8, spike = h0 - mean;
                double g = Math.Max(Math.Max(Math.Abs(r0 - r1), Math.Abs(r2 - r3)), Math.Max(Math.Abs(r4 - r5), Math.Abs(r6 - r7))) / 32, slope = Math.Atan(g) * 180 / Math.PI;
                if (slope > 35) l35++; if (slope > 50) l50++;
                // 2026-11-08 FACET (the pyramid detector): a plane fitted to the centre, the 16 m ring and a 64 m ring (17 points, 128 m across);
                // a point on a slope over 20 deg whose points stand within FACET_RMS of that plane is on a planar face. Real mountain faces at this
                // scale carry gullies, spurs and scars (their 128 m residual is metres); the threshold clamp's pyramids are planes to cm
                if (FACET && slope > 20)
                {
                    double[] xs = { 0, 16, -16, 0, 0, 11.3, -11.3, 11.3, -11.3, 64, -64, 0, 0, 45.3, -45.3, 45.3, -45.3 }, ys = { 0, 0, 0, 16, -16, 11.3, -11.3, -11.3, 11.3, 0, 0, 64, -64, 45.3, -45.3, -45.3, 45.3 };
                    var zs = new double[17]; zs[0] = h0; zs[1] = r0; zs[2] = r1; zs[3] = r2; zs[4] = r3; zs[5] = r4; zs[6] = r5; zs[7] = r6; zs[8] = r7; for (int q = 9; q < 17; q++) zs[q] = at(xs[q], ys[q]);
                    double sx2 = 0, sy2 = 0, sxy = 0, sxz = 0, syz = 0, sz = 0; for (int q = 0; q < 17; q++) { sx2 += xs[q] * xs[q]; sy2 += ys[q] * ys[q]; sxy += xs[q] * ys[q]; sxz += xs[q] * zs[q]; syz += ys[q] * zs[q]; sz += zs[q]; }
                    double det = sx2 * sy2 - sxy * sxy, ga = (sxz * sy2 - syz * sxy) / det, gb = (syz * sx2 - sxz * sxy) / det, z0 = sz / 17, rss = 0;   // the points are centred (sum x = sum y = 0)
                    for (int q = 0; q < 17; q++) { double r = zs[q] - (z0 + ga * xs[q] + gb * ys[q]); rss += r * r; }
                    double rms = Math.Sqrt(rss / 17); lock (facetRms) { facetN++; if (rms < FACET_RMS) facetHit++; facetRms.Add(rms); }
                }
                int band = 0; while (plan > bandTop[band]) band++; lSlope[band].Add(slope);
                if (P.Plan.Uplift != null) { double um = P.G.Sample(P.Plan.Uplift, d) * 1e6; int ub = 0; while (um > uTop[ub]) ub++; lU[ub].Add(slope); }
                bool fs = step > STEP_MAX, fp = Math.Abs(spike) > SPIKE_MAX;
                if (fs) lSteps++; if (fp) lSpikes++; flt[row * n + i] = (byte)((fs ? 1 : 0) | (fp ? 2 : 0));
                lock (zF) { zF[zn, 0]++; if (fs) zF[zn, 1]++; if (fp) zF[zn, 2]++; }
                if (fs || fp)
                {
                    double lat = Math.Asin(MathHelper.Clamp(d.Y, -1, 1)), lon = Math.Atan2(d.X, -d.Z); int mi = (int)((lon + Math.PI) / (2 * Math.PI) * MW) % MW, mj = Math.Min(MH - 1, (int)((Math.PI / 2 - lat) / Math.PI * MH));
                    System.Threading.Interlocked.Increment(ref map[mi + MW * mj]);
                    lFaults.Add(Tuple.Create(Math.Max(step / STEP_MAX, Math.Abs(spike) / SPIKE_MAX), (fs ? "STEP " + step.ToString("0.0") + " m in 2 m" : "") + (fp ? (fs ? ", " : "") + "SPIKE " + spike.ToString("+0.0;-0.0") + " m" : "") + " at dir:" + d.X.ToString("0.000000") + "," + d.Y.ToString("0.000000") + "," + d.Z.ToString("0.000000") + " (ground " + h0.ToString("0.0") + ", kind " + k + ", plan " + plan.ToString("0") + ")"));
                }
            }
            lock (lk)
            {
                land += lLand; steps += lSteps; spikes += lSpikes; over35 += l35; over50 += l50; faults.AddRange(lFaults);
                for (int b = 0; b < 6; b++) { slopeByBand[b].AddRange(lSlope[b]); slopeByU[b].AddRange(lU[b]); }
                if (faults.Count > 20000) { faults = faults.OrderByDescending(t => t.Item1).Take(FAULTS * 10).ToList(); }
            }
        });
        double km2 = land * spacing * spacing / 1e6;
        Console.WriteLine("SCAN " + land + " land points every " + spacing + " m (" + km2.ToString("0") + " km2) in " + (sw.ElapsedMilliseconds / 1000.0).ToString("0") + " s");
        Console.WriteLine("SCAN FAULTS: steps over " + STEP_MAX + " m in 2 m: " + steps + " (" + (steps / km2).ToString("0.00") + " per km2); spikes over " + SPIKE_MAX + " m: " + spikes + " (" + (spikes / km2).ToString("0.00") + " per km2)");
        Console.WriteLine("SCAN SLOPES (16 m): over 35 deg " + (100.0 * over35 / Math.Max(1, land)).ToString("0.0") + " %, over 50 deg " + (100.0 * over50 / Math.Max(1, land)).ToString("0.00") + " %");
        if (facetN > 0) { facetRms.Sort(); Console.WriteLine("SCAN FACETS (planar faces: slope over 20 deg, 128 m plane fit within " + FACET_RMS + " m): " + (100.0 * facetHit / facetN).ToString("0.0") + " % of " + facetN + " steep points; plane-fit residual median " + facetRms[facetRms.Count / 2].ToString("0.00") + " m, 10% " + facetRms[facetRms.Count / 10].ToString("0.00") + " m"); }
        string[] names = { "plan 0-300 m", "300-800", "800-1300", "1300-1800", "1800-2500", "2500+" };
        for (int b = 0; b < 6; b++)
        {
            var l = slopeByBand[b]; if (l.Count == 0) continue; l.Sort();
            Console.WriteLine("SCAN SLOPE " + names[b] + ": " + l.Count + " points, median " + l[l.Count / 2].ToString("0.0") + " deg, mean " + l.Average().ToString("0.0") + ", 90% " + l[(int)(l.Count * 0.9)].ToString("0.0"));
        }
        string[] zn2 = { "held floor", "floor ramp", "away" };
        for (int z = 0; z < 3; z++) if (zF[z, 0] > 0) Console.WriteLine("SCAN ZONE " + zn2[z] + ": " + zF[z, 0] + " points, steps " + zF[z, 1] + " (" + (zF[z, 1] / (zF[z, 0] * spacing * spacing / 1e6)).ToString("0.000") + " per km2), spikes " + zF[z, 2] + " (" + (zF[z, 2] / (zF[z, 0] * spacing * spacing / 1e6)).ToString("0.000") + " per km2)");
        for (int b = 0; b < 6; b++)
        {
            var l = slopeByU[b]; if (l.Count == 0) continue;
            Console.WriteLine("SCAN SLOPE uplift " + (b == 0 ? 0 : uTop[b - 1]) + "-" + (b == 5 ? "max" : uTop[b].ToString()) + " m/Ma: " + l.Count + " points, MEAN " + l.Average().ToString("0.0") + " deg (DiBiase 2012: " + uRef[b] + ")");
        }
        foreach (var t in faults.OrderByDescending(t => t.Item1).Take(FAULTS)) Console.WriteLine("SCAN FAULT " + t.Item2);
        if (outDir != null)
        {
            System.IO.Directory.CreateDirectory(outDir);
            var b = new byte[MW * MH * 4]; Buffer.BlockCopy(map, 0, b, 0, b.Length); System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, "scan_map.bin"), b);
            var hb = new byte[hgt.Length * 4]; Buffer.BlockCopy(hgt, 0, hb, 0, hb.Length); System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, "scan_heights.f32"), hb);   // per grid point (NaN: not scanned) -- lab diff compares two runs
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, "scan_zone.u8"), zone);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, "scan_edit.u8"), edit); System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, "scan_fault.u8"), flt);   // fault per point: 1 step, 2 spike   // 1 rebuilt tile, 2 its join band, 0 untouched (lab diff: the edge check)
        }
        return 0;
    }
}
