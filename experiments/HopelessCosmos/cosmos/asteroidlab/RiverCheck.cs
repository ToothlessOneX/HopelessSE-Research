// RiverCheck.cs (2026-11-07). HOPELESS COSMOS: does Hopeless Hydro's river water stand in the channels we cut? OFFLINE.
// Replays Hydro's river placement (Hopeless Waters src/Hydro/Hydration.cs, HydrationPlan.Make, the 2026-10-26 "Cities: Skylines way", source
// d398c35 2026-11-05) on this planet's own ground (CosmosPlanet.Surface at 2 m, the ground the game now answers for it): a 2 km region of
// 1024 x 1024 columns on the tangent plane; a spring at each river head inside (moved to the lowest ground within SnapM 190 m); an inflow where
// a reach comes in over the edge (the lowest ground along the edge within SnapM); from each, the water's own path, steepest neighbour by
// neighbour, to the sea, a lake, the edge or a hollow (filled and spilled over its lowest rim); each path column and its half-width square filled
// to Manning's normal depth (n 0.030, the cap 3 m). Then MEASURES where that water stands against our channel: columns inside the cut, spills
// outside it, the water surface against our planned river surface, path steps on the channel.
using System; using System.Collections.Generic; using VRageMath;

static class RiverCheck
{
    // Hydro's constants (Hydration.cs, Basin.cs)
    const double SnapM = 190, MaxPrefill = 3.0, MinPrefill = 0.005, MinPrefillSlope = 1e-4, MinQ = 0.01, Manning = 0.030;
    const int N = 1024; const double Dx = 2.0;
    static double NormalDepth(double Q, double W, double S, double n) { if (!(Q > 0) || !(W > 0) || !(S > 0)) return 0; return Math.Pow(Q * n / (W * Math.Sqrt(S)), 0.6); }

    sealed class Reg
    {
        public CosmosPlanet P; public Vector3D C, E1, E2;
        public Dictionary<int, double> G = new Dictionary<int, double>(); public Dictionary<int, int> K = new Dictionary<int, int>(); public Dictionary<int, double> Wt = new Dictionary<int, double>();
        public Vector3D Dir(double i, double j) { return Vector3D.Normalize(C * P.R + E1 * ((i + 0.5 - N / 2) * Dx) + E2 * ((j + 0.5 - N / 2) * Dx)); }
        public double Ground(int i, int j)
        {
            int key = (i + 4096) * 16384 + (j + 4096); double h;
            if (G.TryGetValue(key, out h)) return h;
            double w; int k; h = P.Surface(Dir(i, j), Dx, out w, out k); G[key] = h; K[key] = k; Wt[key] = w; return h;
        }
        public int KindAt(int i, int j) { Ground(i, j); return K[(i + 4096) * 16384 + (j + 4096)]; }
        public double WaterAt(int i, int j) { Ground(i, j); return Wt[(i + 4096) * 16384 + (j + 4096)]; }
        public bool ToGrid(Vector3D d, out double x, out double y)
        {
            double t = Vector3D.Dot(d, C); x = y = 0; if (t <= 0) return false;
            var p = d * (P.R / t) - C * P.R; x = Vector3D.Dot(p, E1) / Dx + N / 2 - 0.5; y = Vector3D.Dot(p, E2) / Dx + N / 2 - 0.5; return true;
        }
    }

    public static bool Trace = Environment.GetEnvironmentVariable("RC_TRACE") != null; public static int TraceRegion = int.Parse(Environment.GetEnvironmentVariable("RC_TRACE") ?? "-1");
    public static int Run(int seed, int regions)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var P = CosmosPlanet.Make(120, seed); var Gd = P.G; int n = Gd.Count;
        Console.WriteLine("planet seed " + seed + " built in " + sw.ElapsedMilliseconds + " ms; " + P.Segs.Count + " river segments; " + P.CoastalBasinsToSea + " cells of lakes and dry basins at the sea's level made sea");
        var Q = P.Rivers.Q; var down = P.Rivers.Down;
        var up = new List<int>[n]; for (int c = 0; c < n; c++) if (P.Kind[c] == 4 && down[c] >= 0 && P.Kind[down[c]] == 4) { if (up[down[c]] == null) up[down[c]] = new List<int>(); up[down[c]].Add(c); }
        // the regions: centred on river cells, a spread of flows (deterministic)
        var cells = new List<int>(); for (int c = 0; c < n; c++) if (P.Kind[c] == 4) cells.Add(c);
        cells.Sort((a, b) => Q[a].CompareTo(Q[b]));
        long tCols = 0, tIn = 0, tSpill = 0, tSteps = 0, tOn = 0, tPaths = 0; var ends = new Dictionary<string, int>(); var dSurf = new List<double>(); var ratio = new List<double>(); var spillDepth = new List<double>();
        for (int r = 0; r < regions; r++)
        {
            int c0 = cells[(int)((r + 0.5) / regions * cells.Count)];
            var R = new Reg { P = P, C = Gd.Dir[c0] }; R.E1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(R.C)); R.E2 = Vector3D.Cross(R.C, R.E1);
            // the nodes in and near the square
            var near = new List<int>(); double reach = (N * Dx) / P.R * 1.6;
            foreach (int c in cells) if (Vector3D.Dot(Gd.Dir[c], R.C) > Math.Cos(reach) && Q[c] >= MinQ) near.Add(c);
            var starts = new List<int[]>();   // {node, i, j}
            int heads = 0, entries = 0;
            foreach (int v in near)
            {
                double vx, vy; if (!R.ToGrid(Gd.Dir[v], out vx, out vy)) continue; bool inV = vx >= 0 && vy >= 0 && vx < N && vy < N;
                bool anyUp = false; if (up[v] != null) foreach (int u in up[v]) if (Q[u] >= MinQ) anyUp = true;
                if (inV && !anyUp)
                {   // SnapLow: the lowest ground within SnapM
                    int ri = (int)Math.Ceiling(SnapM / Dx), bi = (int)vx, bj = (int)vy; double bh = double.PositiveInfinity;
                    for (int dj = -ri; dj <= ri; dj += 1) for (int di = -ri; di <= ri; di += 1)
                    {
                        if (di * di + dj * dj > ri * ri) continue; int ii = (int)vx + di, jj = (int)vy + dj; if (ii < 0 || jj < 0 || ii >= N || jj >= N) continue;
                        double h = R.Ground(ii, jj); if (h < bh) { bh = h; bi = ii; bj = jj; }
                    }
                    starts.Add(new[] { v, bi, bj }); heads++;
                }
                int d = down[v]; if (d < 0 || P.Kind[d] != 4 || Q[d] < MinQ) continue;
                double dx2, dy2; if (!R.ToGrid(Gd.Dir[d], out dx2, out dy2)) continue; bool inD = dx2 >= 0 && dy2 >= 0 && dx2 < N && dy2 < N;
                if (!inV && inD)
                {   // where the reach comes in over the edge (by steps), then the lowest ground along that edge within SnapM
                    double t = 0; for (int s = 0; s <= 400; s++) { t = s / 400.0; double x = vx + (dx2 - vx) * t, y = vy + (dy2 - vy) * t; if (x >= 0 && y >= 0 && x < N && y < N) break; }
                    int ex = (int)Math.Max(0, Math.Min(N - 1, vx + (dx2 - vx) * t)), ey = (int)Math.Max(0, Math.Min(N - 1, vy + (dy2 - vy) * t));
                    bool alongX = ey == 0 || ey == N - 1; int ri = (int)Math.Ceiling(SnapM / Dx), bi = ex, bj = ey; double bh = double.PositiveInfinity;
                    for (int s = -ri; s <= ri; s++) { int ii = alongX ? ex + s : ex, jj = alongX ? ey : ey + s; if (ii < 0 || jj < 0 || ii >= N || jj >= N) continue; double h = R.Ground(ii, jj); if (h < bh) { bh = h; bi = ii; bj = jj; } }
                    starts.Add(new[] { v, bi, bj }); entries++;
                }
            }
            if (Trace && r == TraceRegion)
            {   // the channel itself: along each reach in the square, the kind and ground across it at its middle
                foreach (int v in near) { int d = down[v]; if (d < 0 || P.Kind[d] != 4) continue; double vx, vy, dx3, dy3; if (!R.ToGrid(Gd.Dir[v], out vx, out vy) || !R.ToGrid(Gd.Dir[d], out dx3, out dy3)) continue;
                    if (vx < 0 || vy < 0 || vx >= N || vy >= N) continue; double mx = (vx + dx3) / 2, my = (vy + dy3) / 2, ux = -(dy3 - vy), uy = dx3 - vx, ul = Math.Sqrt(ux * ux + uy * uy); ux /= ul; uy /= ul;
                    Console.WriteLine("reach node " + v + " Q " + Q[v].ToString("0.00") + " from " + vx.ToString("0") + "," + vy.ToString("0") + " to " + dx3.ToString("0") + "," + dy3.ToString("0") + ", across its middle (2 m steps):");
                    var line = ""; for (int s2 = -60; s2 <= 60; s2 += 2) { int ii = (int)(mx + ux * s2), jj = (int)(my + uy * s2); if (ii < 0 || jj < 0 || ii >= N || jj >= N) continue; line += s2 + ":" + R.Ground(ii, jj).ToString("0.0") + "/" + R.KindAt(ii, jj) + " "; }
                    Console.WriteLine("  " + line);
                    foreach (int s2 in new[] { -20, 0, 20 }) { int ii = (int)(mx + ux * s2), jj = (int)(my + uy * s2); if (ii >= 0 && jj >= 0 && ii < N && jj < N) Console.WriteLine("  at " + s2 + ": " + P.Explain(R.Dir(ii, jj))); } }
                foreach (var st in starts)
                {
                    int v = st[0]; double vx, vy, wx, wy; R.ToGrid(Gd.Dir[v], out vx, out vy); int d = down[v];
                    Console.WriteLine("start node " + v + " at " + st[1] + "," + st[2] + " (node at " + vx.ToString("0") + "," + vy.ToString("0") + ", ground there " + R.Ground((int)vx, (int)vy).ToString("0.0") + " kind " + R.KindAt((int)vx, (int)vy) + ")");
                    if (d >= 0 && R.ToGrid(Gd.Dir[d], out wx, out wy))
                    {
                        string line = "  along the reach (every 10 m): "; double L = Math.Sqrt((wx - vx) * (wx - vx) + (wy - vy) * (wy - vy));
                        for (double m2 = 0; m2 <= Math.Min(L * Dx, 300); m2 += 10)
                        {   // the lowest ground across the line within 30 m (the meandering channel)
                            double t = m2 / Dx / L, cx2 = vx + (wx - vx) * t, cy2 = vy + (wy - vy) * t, ux = -(wy - vy) / L, uy = (wx - vx) / L, lo = 1e9; int lk = -1;
                            for (int q2 = -15; q2 <= 15; q2++) { int ii = (int)(cx2 + ux * q2), jj = (int)(cy2 + uy * q2); if (ii < 0 || jj < 0 || ii >= N || jj >= N) continue; double h = R.Ground(ii, jj); if (h < lo) { lo = h; lk = R.KindAt(ii, jj); } }
                            line += m2 + ":" + lo.ToString("0.0") + "/" + lk + " ";
                        }
                        Console.WriteLine(line);
                    }
                }
            }
            // the water's own path from each start, and the fill
            var fill = new Dictionary<int, double>(); int rSteps = 0, rOn = 0;
            foreach (var st in starts)
            {
                int v = st[0]; double Qv = Q[v], W = Math.Max(CosmosPlanet.CutWidth(Qv), Dx); int half = Math.Max(0, (int)Math.Round(0.5 * W / Dx - 0.5));
                int ci = st[1], cj = st[2], steps = 0; var seen = new HashSet<int>(); string end = null;
                while (steps++ < 4 * N && seen.Add(ci + N * cj))
                {
                    double h0 = R.Ground(ci, cj); int kk = R.KindAt(ci, cj); rSteps++; if (kk == 4) rOn++;
                    if (Trace && r == TraceRegion && steps <= 40) Console.WriteLine("  step " + steps + " col " + ci + "," + cj + " ground " + h0.ToString("0.00") + " kind " + kk + " water " + R.WaterAt(ci, cj).ToString("0.00"));
                    if (h0 < 0 && kk == 1) { end = "sea"; break; }
                    if (kk == 2 && h0 <= R.WaterAt(ci, cj) + 0.5) { end = "lake"; break; }
                    int bi = -1, bj = -1; double bh = h0, bd = 1; bool outward = false;
                    for (int dj = -1; dj <= 1; dj++) for (int di = -1; di <= 1; di++)
                    {
                        if (di == 0 && dj == 0) continue; int ii = ci + di, jj = cj + dj; bool off = ii < 0 || jj < 0 || ii >= N || jj >= N;
                        double dist = (di != 0 && dj != 0) ? 1.41421356 : 1.0, hb = R.Ground(ii, jj);
                        if ((h0 - hb) / dist > (h0 - bh) / bd + 1e-9) { bi = ii; bj = jj; outward = off; bh = hb; bd = dist; }
                    }
                    double slope = bi >= 0 || outward ? Math.Max(MinPrefillSlope, (h0 - bh) / (bd * Dx)) : MinPrefillSlope;
                    double hf = Math.Min(MaxPrefill, NormalDepth(Qv, W, slope, Manning));
                    if (hf >= MinPrefill)
                        for (int dj = -half; dj <= half; dj++) for (int di = -half; di <= half; di++)
                        {
                            int ii = ci + di, jj = cj + dj; if (ii < 0 || jj < 0 || ii >= N || jj >= N) continue; int cc = ii + N * jj; double was;
                            if (!fill.TryGetValue(cc, out was) || hf > was) fill[cc] = hf;
                        }
                    if (outward) { end = "edge"; break; }
                    if (bi < 0)
                    {   // a hollow: flood lowest-first to the rim (as Hydro's Overflow); larger than 4000 columns: a pond, the path ends
                        int over = Overflow(R, ci, cj, seen); if (over < 0) { end = "hollow"; break; }
                        ci = over % N; cj = over / N; continue;
                    }
                    ci = bi; cj = bj;
                }
                if (end == null) end = "hollow"; int e0; ends.TryGetValue(end, out e0); ends[end] = e0 + 1; tPaths++;
            }
            // where it stands against the cut
            int inC = 0, spill = 0;
            foreach (var kv in fill)
            {
                int i = kv.Key % N, j = kv.Key / N; double g = R.Ground(i, j), s = g + kv.Value; int k = R.KindAt(i, j);
                bool at = k == 4; for (int dj = -1; dj <= 1 && !at; dj++) for (int di = -1; di <= 1 && !at; di++) if (i + di >= 0 && j + dj >= 0 && i + di < N && j + dj < N && R.KindAt(i + di, j + dj) == 4) at = true;   // in the cut or one column off it (a 1 m channel falls between 2 m columns)
                if (k == 4) dSurf.Add(s - R.WaterAt(i, j));
                if (at) inC++; else { spill++; spillDepth.Add(kv.Value); }
            }
            // Manning's depth against our cut depth at the region's own channel centre (the plan's flow and the segment's slope)
            tCols += fill.Count; tIn += inC; tSpill += spill; tSteps += rSteps; tOn += rOn;
            Console.WriteLine("region " + r + " [dir:" + R.C.X.ToString("0.000000") + "," + R.C.Y.ToString("0.000000") + "," + R.C.Z.ToString("0.000000") + "] (Q " + Q[c0].ToString("0.00") + " m3/s, cut " + CosmosPlanet.CutWidth(Q[c0]).ToString("0.0") + " x " + PlanRivers.Depth(Q[c0]).ToString("0.00") + " m): " + heads + " springs, " + entries + " inflows; " + fill.Count + " filled columns, " + inC + " at the cut, " + spill + " outside; path steps " + rSteps + ", on the channel " + (rSteps > 0 ? 100.0 * rOn / rSteps : 0).ToString("0") + " %");
        }
        // Manning against the cut over every river segment (slope from the plan's water surface, as Hydro takes it from the manifest)
        foreach (var g in P.Segs) { double S = Math.Max(MinPrefillSlope, (g.La - g.Lb) / Math.Max(1, g.Len)), W = CosmosPlanet.CutWidth(g.Q); double hM = Math.Min(MaxPrefill, NormalDepth(g.Q, W, S, Manning)); ratio.Add(hM / Math.Max(0.01, PlanRivers.Depth(g.Q))); }
        Func<List<double>, double, double> pc = (l, p) => { if (l.Count == 0) return double.NaN; var a = l.ToArray(); Array.Sort(a); return a[Math.Min(a.Length - 1, (int)(p * a.Length))]; };
        Console.WriteLine("ALL: " + tCols + " filled columns, " + (100.0 * tIn / Math.Max(1, tCols)).ToString("0.0") + " % at the cut (in it or one column off), " + (100.0 * tSpill / Math.Max(1, tCols)).ToString("0.0") + " % outside; path steps on the channel " + (100.0 * tOn / Math.Max(1, tSteps)).ToString("0.0") + " %; " + tPaths + " paths end: " + string.Join(", ", System.Linq.Enumerable.Select(ends, kv => kv.Key + " " + kv.Value)));
        Console.WriteLine("water surface minus our planned river surface (in the cut): p10 " + pc(dSurf, 0.1).ToString("0.00") + ", median " + pc(dSurf, 0.5).ToString("0.00") + ", p90 " + pc(dSurf, 0.9).ToString("0.00") + " m");
        Console.WriteLine("fill depth outside the cut: median " + pc(spillDepth, 0.5).ToString("0.00") + ", p90 " + pc(spillDepth, 0.9).ToString("0.00") + " m");
        Console.WriteLine("Hydro's Manning depth / our cut depth over " + ratio.Count + " segments: p10 " + pc(ratio, 0.1).ToString("0.00") + ", median " + pc(ratio, 0.5).ToString("0.00") + ", p90 " + pc(ratio, 0.9).ToString("0.00") + "; over 1 (water over the cut's depth): " + (100.0 * ratio.FindAll(x => x > 1).Count / ratio.Count).ToString("0") + " %");
        // LAKES (2026-11-07, Waters lowered lakes "to its rim"): ground in the ring two cells out from each lake against its level -- the
        // points under the level outside a river channel are leaks (64 points a ring cell, the first 600 rim cells); with and without the rim
        var rims = P.RimLevel;
        for (int pass = 0; pass < 2; pass++)
        {
            P.RimLevel = pass == 0 ? rims : null; Console.Write(pass == 0 ? "WITH the closed rim -- " : "WITHOUT it -- ");
            var lakeCells = new List<int>(); for (int c = 0; c < n; c++) if (P.Kind[c] == 2) lakeCells.Add(c);
            var ring1 = new Dictionary<int, float>(); foreach (int c in lakeCells) for (int k = 0; k < 8; k++) { int m = Gd.Nb[c * 8 + k]; if (P.Kind[m] == 2) continue; float was; if (!ring1.TryGetValue(m, out was) || P.Fill[c] > was) ring1[m] = P.Fill[c]; }
            var ring2 = new Dictionary<int, float>(); foreach (var kv in ring1) for (int k = 0; k < 8; k++) { int m = Gd.Nb[kv.Key * 8 + k]; if (P.Kind[m] == 2 || ring1.ContainsKey(m)) continue; float was; if (!ring2.TryGetValue(m, out was) || kv.Value > was) ring2[m] = kv.Value; }
            long pts = 0, leak = 0; int cellsLeaky = 0, cellsDone = 0;
            foreach (var kv in ring2)
            {
                if (cellsDone++ >= 600) break; var cd = Gd.Dir[kv.Key]; var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(cd)); var e2 = Vector3D.Cross(cd, e1); bool any = false;
                for (int j = 0; j < 8; j++) for (int i = 0; i < 8; i++)
                {
                    var d = Vector3D.Normalize(cd * P.R + e1 * ((i - 3.5) * 46) + e2 * ((j - 3.5) * 46)); double w; int k; double g = P.Surface(d, 4, out w, out k); pts++;
                    if (g < kv.Value && k != 4 && k != 2 && k != 1) { leak++; any = true; }
                }
                if (any) cellsLeaky++;
            }
            Console.WriteLine("LAKE RIMS: " + ring2.Count + " rim cells (two cells out), " + cellsDone + " sampled at 64 points: " + leak + " of " + pts + " points under their lake's level outside a channel (" + (100.0 * leak / Math.Max(1, pts)).ToString("0.0") + " %), " + cellsLeaky + " cells with a leak");
        }
        P.RimLevel = rims;
        // WATERS' LAKE TEST, replayed (Hopeless Waters src/Water/SheetLakes.Manifest.cs, ScanBodies + ClosedBasin, source d398c35): the lake's
        // outline from the manifest's mask on a 125 m scan, the tile = the outline's box two scan steps wider, cells max(4, size/400) m; spill
        // from a priority flood off every edge cell; the lake's level = min(the manifest's, the spill at its deepest standing water); wet cells
        // joined under it. Reports lowered and dry lakes.
        {
            var mf = CosmosManifest.Write(P, "HopelessCosmos", -0.01); HopelessWorlds.Manifest man; using (var ms = new System.IO.MemoryStream(mf)) man = HopelessWorlds.Manifest.Read(ms);
            int lakesDone = 0, kept = 0, lowered = 0, dry = 0; double lowSum = 0; var notes = new List<string>();
            for (int L = 0; L < man.Lakes.Length && lakesDone < 60; L++)
            {
                if (!(man.Lakes[L].Area > 0)) continue; lakesDone++;
                var cdir = man.Lakes[L].Dir; double scan = 125; int sn = 64; // an 8 km window round the lake's deepest point
                var e1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(cdir)); var e2 = Vector3D.Cross(cdir, e1);
                Func<double, double, Vector3D> wdir = (x, y) => Vector3D.Normalize(cdir * P.R + e1 * ((x - sn / 2.0) * scan) + e2 * ((y - sn / 2.0) * scan));
                int bx0 = 99999, by0 = 99999, bx1 = -1, by1 = -1;
                for (int y = 0; y < sn; y++) for (int x = 0; x < sn; x++) if (man.LakeAt(wdir(x + 0.5, y + 0.5)) == L) { bx0 = Math.Min(bx0, x); by0 = Math.Min(by0, y); bx1 = Math.Max(bx1, x); by1 = Math.Max(by1, y); }
                if (bx1 < 0) { dry++; notes.Add("lake " + L + ": not on its own mask"); continue; }
                int x0 = Math.Max(0, bx0 - 2), y0 = Math.Max(0, by0 - 2), x1 = Math.Min(sn - 1, bx1 + 2), y1 = Math.Min(sn - 1, by1 + 2);
                double size = Math.Max(x1 - x0 + 1, y1 - y0 + 1) * scan, cell = Math.Max(4, Math.Min(32, Math.Round(size / 400))); int tn = (int)Math.Ceiling(size / cell);
                var tc = wdir((x0 + x1 + 1) * 0.5, (y0 + y1 + 1) * 0.5); var t1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(tc)); var t2 = Vector3D.Cross(tc, t1);
                var ground = new float[tn * tn]; var mask = new bool[tn * tn];
                for (int y = 0; y < tn; y++) for (int x = 0; x < tn; x++)
                {
                    var d = Vector3D.Normalize(tc * P.R + t1 * ((x + 0.5 - tn / 2.0) * cell) + t2 * ((y + 0.5 - tn / 2.0) * cell)); double w; int k;
                    ground[x + tn * y] = (float)P.Surface(d, cell, out w, out k); mask[x + tn * y] = man.LakeAt(d) == L;
                }
                float level = (float)(man.Lakes[L].Level - P.R);
                var spill = new float[tn * tn]; for (int i = 0; i < spill.Length; i++) spill[i] = float.PositiveInfinity;
                var heap = new SortedSet<Tuple<float, int>>();
                for (int y = 0; y < tn; y++) for (int x = 0; x < tn; x++) if (x == 0 || y == 0 || x == tn - 1 || y == tn - 1) { int i = x + tn * y; spill[i] = ground[i]; heap.Add(Tuple.Create(spill[i], i)); }
                while (heap.Count > 0)
                {
                    var t = heap.Min; heap.Remove(t); int i = t.Item2; float s2 = t.Item1; if (s2 > spill[i]) continue; int x = i % tn, y = i / tn;
                    for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx, yy = y + dy; if ((dx == 0 && dy == 0) || xx < 0 || yy < 0 || xx >= tn || yy >= tn) continue; int j = xx + tn * yy;
                        float nx = ground[j] > s2 ? ground[j] : s2; if (nx < spill[j]) { spill[j] = nx; heap.Add(Tuple.Create(nx, j)); }
                    }
                }
                int sd = -1; float best = 0;
                for (int i = 0; i < spill.Length; i++) { if (!mask[i]) continue; float w2 = Math.Min(level, spill[i]), dd = w2 - ground[i]; if (dd > best) { best = dd; sd = i; } }
                if (sd < 0 || best < 0.5f) { dry++; if (notes.Count < 8) notes.Add("lake " + L + ": no closed basin (deepest standing water " + best.ToString("0.00") + " m, tile " + (size / 1000).ToString("0.0") + " km)"); continue; }
                float lv = Math.Min(level, spill[sd]);
                if (lv < level - 0.05f && Environment.GetEnvironmentVariable("RC_LAKE") == L.ToString())
                {   // the way out: from the deepest water, flood under the manifest's level to the tile's edge; print the path's cells by kind
                    var prev = new int[tn * tn]; for (int i = 0; i < prev.Length; i++) prev[i] = -2; var q = new Queue<int>(); q.Enqueue(sd); prev[sd] = -1; int exit = -1;
                    while (q.Count > 0 && exit < 0) { int i = q.Dequeue(), x = i % tn, y = i / tn; if (x == 0 || y == 0 || x == tn - 1 || y == tn - 1) { exit = i; break; }
                        for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) { int xx = x + dx, yy = y + dy; if (xx < 0 || yy < 0 || xx >= tn || yy >= tn) continue; int j = xx + tn * yy; if (prev[j] != -2 || ground[j] >= level) continue; prev[j] = i; q.Enqueue(j); } }
                    Console.WriteLine("lake " + L + " level " + level.ToString("0.0") + ", tile " + tn + " x " + cell + " m: the way out (cell: ground / our kind / mask / plan cell kind):");
                    var path = new List<int>(); for (int i = exit; i >= 0; i = prev[i]) path.Add(i); path.Reverse(); string line = "";
                    for (int k2 = 0; k2 < path.Count; k2 += Math.Max(1, path.Count / 25)) { int i = path[k2]; var d = Vector3D.Normalize(tc * P.R + t1 * ((i % tn + 0.5 - tn / 2.0) * cell) + t2 * ((i / tn + 0.5 - tn / 2.0) * cell)); double w; int kk; double g = P.Surface(d, cell, out w, out kk); int pcl = Gd.CellOf(d);
                        line += (i % tn) + "," + (i / tn) + ":" + g.ToString("0.0") + "/" + kk + "/" + (mask[i] ? "M" : "-") + "/plan" + P.Kind[pcl] + "(H " + P.H[pcl].ToString("0") + " F " + P.Fill[pcl].ToString("0") + (float.IsNaN(P.RimLevel[pcl]) ? "" : " rim " + P.RimLevel[pcl].ToString("0")) + ")  "; }
                    Console.WriteLine("  " + line);
                }
                if (lv < level - 0.05f) { lowered++; lowSum += level - lv; if (notes.Count < 8) notes.Add("lake " + L + ": lowered " + (level - lv).ToString("0.0") + " m (tile " + (size / 1000).ToString("0.0") + " km)"); } else kept++;
            }
            Console.WriteLine("WATERS' LAKE TEST on " + lakesDone + " lakes: kept at the manifest's level " + kept + ", lowered " + lowered + (lowered > 0 ? " (mean " + (lowSum / lowered).ToString("0.0") + " m)" : "") + ", no basin " + dry + (notes.Count > 0 ? " -- " + string.Join("; ", notes) : ""));
        }
        Console.WriteLine("total " + sw.ElapsedMilliseconds + " ms");
        return 0;
    }

    static int Overflow(Reg R, int ci, int cj, HashSet<int> seen)
    {
        var heap = new SortedSet<Tuple<double, int>>(); var inq = new HashSet<int>(); int c = ci + N * cj; double h0 = R.Ground(ci, cj);
        heap.Add(Tuple.Create(h0, c)); inq.Add(c); int count = 0; double level = h0;
        while (heap.Count > 0 && count++ < 4000)
        {
            var t = heap.Min; heap.Remove(t); int x = t.Item2 % N, y = t.Item2 / N; level = Math.Max(level, t.Item1);
            if (t.Item1 < level - 1e-6 && !seen.Contains(t.Item2)) return t.Item2;   // lower than the rim passed: the way on
            for (int dj = -1; dj <= 1; dj++) for (int di = -1; di <= 1; di++)
            {
                int ii = x + di, jj = y + dj; if (ii < 0 || jj < 0 || ii >= N || jj >= N) continue; int cc = ii + N * jj; if (!inq.Add(cc)) continue;
                heap.Add(Tuple.Create(R.Ground(ii, jj), cc));
            }
        }
        return -1;
    }
}
