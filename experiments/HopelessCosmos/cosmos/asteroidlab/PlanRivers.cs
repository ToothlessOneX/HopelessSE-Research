// PlanRivers.cs (2026-11-07). HOPELESS COSMOS PLANET GENERATOR, STEP 3: EROSION, DRAINAGE, LAKES AND RIVERS on the plan grid. Game-free.
// Overlord 2026-11-07: rivers are off in Hopeless Waters because a heightmap planet cannot hold a river; this plan makes them at generation.
// Method after Hopeless Infinity's Rivers.java (0.21.0), ported, with fluvial erosion added:
//   DRAINAGE  Priority-Flood with an epsilon (Barnes, Lehman & Mulla 2014, Computers & Geosciences 62) from the world ocean and every sea:
//             each land cell gets the cell it drains to; closed hollows are filled to their spill point on the way.
//   EROSION   the stream-power law dh/dt = -K A^m S^n, n = 1, m = 0.5, solved implicitly down the drainage order (Braun & Willett 2013,
//             Geomorphology 180-181, "FastScape"); the land rises by nothing (no uplift: the plates already made the relief). GAME CHOICE:
//             K x time = KT (m^0, per the cell scale) chosen so the large rivers cut valleys of a few hundred metres; printed.
//   WATER     runoff from step 2 (Fu/Budyko on Hargreaves), summed downstream: Q m3/s per cell.
//   LAKES     cells filled deeper than LAKE_MIN = 2 m over their ground; each connected hollow is a LAKE when what flows into it in a year is at
//             least what its surface evaporates (PET x area: a lake full to its spill point, or none -- simplified), else a DRY BASIN (salt
//             flat where warm), the end of its water (endorheic).
//   RIVERS    cells with Q >= Q_MIN carry a channel to their drain cell. Bankfull width 7.2 Q^0.5 m, depth 0.27 Q^0.39 m (Moody & Troutman 2002,
//             ESPL 27). Q_MIN: width 1 m (GAME CHOICE: the bottom of the stream band, as ProcSys v3 used).
// CHECKS printed: Hack's law L ~ A^h, h ~ 0.6 (Hack 1957; Rigon et al. 1996 0.5-0.6); Horton's bifurcation ratio Rb 3-5 (Strahler 1957).
using System; using System.Collections.Generic; using System.Linq; using VRageMath;

sealed class PlanRivers
{
    public double[] H, Fill; public float[] Q; public int[] Down; public int[] Order; public byte[] Kind;   // Kind: 0 land, 1 sea, 2 lake, 3 dry basin, 4 river
    public int[] Strahler; public List<int> Segs = new List<int>();     // river cells (each draws a channel to Down[c])
    public double KT = 0.0, ErodedMaxM, ErodedMeanM; public int Iter;
    public const double EPS = 0.01, LAKE_MIN = 2, M = 0.5, W_A = 7.2, W_B = 0.5, D_A = 0.27, D_B = 0.39, WIDTH_MIN = 1;
    public static double Width(double q) { return W_A * Math.Pow(q, W_B); }
    public static double Depth(double q) { return D_A * Math.Pow(q, D_B); }
    public static double QMin { get { return Math.Pow(WIDTH_MIN / W_A, 1 / W_B); } }

    static void Flood(PlanGrid G, double[] h, bool[] outlet, double eps, double[] fill, int[] down, int[] order, out int no)
    {
        int C = G.Count; var done = new bool[C]; no = 0; for (int c = 0; c < C; c++) down[c] = -1;
        var pq = new SortedSet<long>();   // (fill as sortable bits << 0 combined): use a heap of (double, int)
        var heap = new BinHeap(C);
        for (int c = 0; c < C; c++) if (outlet[c]) { done[c] = true; fill[c] = h[c]; order[no++] = c; }
        for (int c = 0; c < C; c++) if (outlet[c]) for (int k = 0; k < 8; k++) { int m = G.Nb[c * 8 + k]; if (done[m]) continue; done[m] = true; fill[m] = Math.Max(h[m], Math.Max(0, h[c]) + eps); down[m] = c; heap.Push(fill[m], m); }
        while (heap.Count > 0)
        {
            int c = heap.Pop(); order[no++] = c;
            for (int k = 0; k < 8; k++) { int m = G.Nb[c * 8 + k]; if (done[m]) continue; done[m] = true; fill[m] = Math.Max(h[m], fill[c] + eps); down[m] = c; heap.Push(fill[m], m); }
        }
    }

    public static PlanRivers Build(PlanetPlan.Result r, PlanClimate cl, double kt, int iters)
    {
        var G = r.G; int C = G.Count; var pr = new PlanRivers { H = new double[C], Fill = new double[C], Q = new float[C], Down = new int[C], Order = new int[C], Kind = new byte[C], KT = kt, Iter = iters };
        var outlet = new bool[C]; for (int c = 0; c < C; c++) { pr.H[c] = r.Elev[c]; outlet[c] = r.Water[c] >= 0 && r.Water[c] < 1000; }   // the ocean and its seas
        var h0 = (double[])pr.H.Clone(); var A = new double[C]; int no;
        double[] L = new double[C];
        // EROSION. With the plan's rock uplift (2026-11-07, process-true mountains): UP_YEARS of uplift against stream power (K_ROCK, m 0.5,
        // implicit) and threshold hillslopes, in steps of UP_DT -- the mountains' heights come out of the balance. Without: the old KT steps.
        // The uplift run shapes only the RELIEF over the continents' ranked base (it never cuts under it: the lowlands' own slow wearing --
        // sediment-covered, low-gradient, held up by isostasy -- is not modelled; without this floor 2.5 Myr at bedrock K wore the continents
        // down to the sea, land 111,973 -> 17,834 cells, 2026-11-07); then the old KT valley cutting runs as before.
        bool up = r.Uplift != null; int upSteps = up ? (int)Math.Round(UP_YEARS / UP_DT) : 0; var baseH = (double[])pr.H.Clone();
        for (int it = 0; it < upSteps + iters; it++)
        {
            bool upPhase = it < upSteps;
            if (upPhase) for (int c = 0; c < C; c++) if (!outlet[c]) pr.H[c] += r.Uplift[c] * UP_DT;
            Flood(G, pr.H, outlet, EPS, pr.Fill, pr.Down, pr.Order, out no);
            if (upPhase) Rho8(G, pr.Fill, outlet, pr.Down, it);
            for (int c = 0; c < C; c++) A[c] = G.Area[c];
            for (int k = no - 1; k >= 0; k--) { int c = pr.Order[k], d = pr.Down[c]; if (d >= 0) A[d] += A[c]; }
            double dt = upPhase ? K_ROCK * UP_DT : kt / iters;
            for (int k = 0; k < no; k++)
            {
                int c = pr.Order[k], d = pr.Down[c]; if (d < 0 || outlet[c]) continue;
                double len = G.R * Math.Acos(MathHelper.Clamp(Vector3D.Dot(G.Dir[c], G.Dir[d]), -1, 1)); L[c] = len;
                if (pr.H[c] <= pr.H[d]) continue;                              // in a filled hollow: no slope, no cut
                double F = dt * Math.Pow(A[c], M) / len;
                pr.H[c] = (pr.H[c] + F * pr.H[d]) / (1 + F);
            }
            ThresholdSlope(G, pr.H, outlet, 1, ref pr.ThresholdM);
            if (upPhase) for (int c = 0; c < C; c++) if (!outlet[c] && pr.H[c] < baseH[c]) pr.H[c] = baseH[c];
        }
        pr.ThresholdPasses = ThresholdSlope(G, pr.H, outlet, 200, ref pr.ThresholdM);
        double emax = 0, esum = 0, la = 0; for (int c = 0; c < C; c++) if (!outlet[c] && r.Elev[c] >= 0) { double e = h0[c] - pr.H[c]; emax = Math.Max(emax, e); esum += e * G.Area[c]; la += G.Area[c]; }
        pr.ErodedMaxM = emax; pr.ErodedMeanM = la > 0 ? esum / la : 0;
        // FINAL DRAINAGE: with the epsilon (routing) and the lake levels
        Flood(G, pr.H, outlet, EPS, pr.Fill, pr.Down, pr.Order, out no);
        for (int c = 0; c < C; c++) pr.Kind[c] = outlet[c] ? (byte)1 : (byte)0;
        // LAKES by the water budget
        var runY = new double[C]; for (int c = 0; c < C; c++) runY[c] = outlet[c] ? 0 : cl.RunoffM[c] * G.Area[c];   // m3 a year
        var acc = (double[])runY.Clone(); for (int k = no - 1; k >= 0; k--) { int c = pr.Order[k], d = pr.Down[c]; if (d >= 0) acc[d] += acc[c]; }
        var mark = new int[C]; int lakes = 0, dry = 0;
        for (int c0 = 0; c0 < C; c0++)
        {
            if (pr.Kind[c0] != 0 || pr.Fill[c0] - pr.H[c0] <= LAKE_MIN || mark[c0] != 0) continue;
            var cells = new List<int>(); var st = new Stack<int>(); st.Push(c0); mark[c0] = 1;
            while (st.Count > 0) { int c = st.Pop(); cells.Add(c); for (int k = 0; k < 8; k++) { int m = G.Nb[c * 8 + k]; if (mark[m] == 0 && pr.Kind[m] == 0 && pr.Fill[m] - pr.H[m] > LAKE_MIN) { mark[m] = 1; st.Push(m); } } }
            double inflow = cells.Max(c => acc[c]), evap = cells.Sum(c => cl.PetM[c] * G.Area[c]);
            byte kind = inflow >= evap ? (byte)2 : (byte)3; foreach (var c in cells) pr.Kind[c] = kind; if (kind == 2) lakes++; else dry++;
        }
        // FLOW (m3/s), downstream; a dry basin keeps its water
        for (int c = 0; c < C; c++) pr.Q[c] = (float)(runY[c] / 3.15576e7);
        for (int k = no - 1; k >= 0; k--) { int c = pr.Order[k], d = pr.Down[c]; if (d < 0 || pr.Kind[c] == 1 || pr.Kind[c] == 3) continue; pr.Q[d] += pr.Q[c]; }
        double qmin = QMin;
        for (int c = 0; c < C; c++) if (pr.Kind[c] == 0 && pr.Q[c] >= qmin && pr.Down[c] >= 0) { pr.Kind[c] = 4; pr.Segs.Add(c); }
        // STRAHLER order on the river cells
        pr.Strahler = new int[C]; var maxIn = new int[C]; var cntMax = new int[C];
        for (int k = no - 1; k >= 0; k--)
        {
            int c = pr.Order[k]; if (pr.Kind[c] != 4) continue;
            int s = maxIn[c] == 0 ? 1 : (cntMax[c] >= 2 ? maxIn[c] + 1 : maxIn[c]); pr.Strahler[c] = s;
            int d = pr.Down[c]; if (d < 0 || pr.Kind[d] != 4) continue;
            if (s > maxIn[d]) { maxIn[d] = s; cntMax[d] = 1; } else if (s == maxIn[d]) cntMax[d]++;
        }
        pr.Lakes = lakes; pr.Dry = dry;
        return pr;
    }
    public int Lakes, Dry;

    /// <summary>2026-11-07 THRESHOLD HILLSLOPES (overlord chose "process-true" heights: the planet had Earth's height distribution on a planet
    /// 1/106 of Earth's size -- the plan's land slopes median 0.21, 6.8 % over the critical 1.25, up to 13 -- and erosion could only cut such
    /// mountains to planar faces: pyramids). Where rivers cut faster than hillslopes can follow, the slopes stand at a threshold and landslides
    /// take the rest: mean slopes in active ranges hold near 30 deg whatever the uplift (Montgomery & Brandon 2002, EPSL 201; Burbank et al.
    /// 1996, Nature 379). Here: no land cell stands more than S_THRESH x distance over any neighbour; worked up from the base levels (the
    /// drainage order: each cell after the cells it drains to), `passes` times or until nothing moves. Returns the passes used; adds the metres
    /// removed to removed.</summary>
    public const double S_THRESH = 0.58;   // tan 30 deg
    /// <summary>Bedrock erodibility for the stream-power law with m = 0.5 (m^0 / yr: Stock & Montgomery 1999, JGR 104, 1e-7..1e-4 by rock and
    /// climate; 1e-5 mid-range); the uplift run's length and step (a 10 km river answers in ~0.3 Myr at this K: 2.5 Myr is near steady state).</summary>
    public const double K_ROCK = 1e-5, UP_YEARS = 2.5e6, UP_DT = 5e4;
    public double ThresholdM; public int ThresholdPasses;
    static int ThresholdSlope(PlanGrid G, double[] H, bool[] outlet, int passes, ref double removed)
    {
        int C = G.Count, p = 0;
        for (; p < passes; p++)
        {
            double moved = 0;
            for (int c = 0; c < C; c++)
            {
                if (outlet[c] || H[c] <= 0) continue; double lim = H[c];
                for (int k = 0; k < 8; k++) { int m = G.Nb[c * 8 + k]; if (m == c) continue; double dm = G.R * Math.Acos(MathHelper.Clamp(Vector3D.Dot(G.Dir[c], G.Dir[m]), -1, 1)); double v = (outlet[m] ? Math.Max(0, H[m]) : H[m]) + S_THRESH * dm; if (v < lim) lim = v; }   // a sea neighbour counts at sea level: land slopes meet the sea there, not on its floor
                if (lim < H[c]) { moved += H[c] - lim; H[c] = lim; }
            }
            removed += moved; if (moved < 1e-3) { p++; break; }
        }
        return p;
    }

    /// <summary>2026-11-07 RHO8 (Fairfield & Leymarie 1991, Water Resources Research 27): each cell drains to one of its LOWER neighbours on the
    /// filled surface, chosen at random with the chance its slope's share -- over the uplift run's many steps no grid direction is favoured.
    /// (The flood's own receivers -- the neighbour each cell was reached from, the fill spreading out from the outlets in grid-shaped fronts --
    /// cut the plan's valleys straight along the grid's axes and diagonals: WaterScene, 2026-11-07.) Deterministic: seeded by the step.
    /// The flood's order stays valid: with its epsilon every lower neighbour comes earlier in it.</summary>
    static void Rho8(PlanGrid G, double[] fill, bool[] outlet, int[] down, int step)
    {
        int C = G.Count;
        System.Threading.Tasks.Parallel.For(0, C, c =>
        {
            if (outlet[c] || down[c] < 0) return;
            double tot = 0; var sl = new double[8];
            for (int k = 0; k < 8; k++) { int m = G.Nb[c * 8 + k]; if (m == c) continue; double dm = G.R * Math.Acos(MathHelper.Clamp(Vector3D.Dot(G.Dir[c], G.Dir[m]), -1, 1)); double s = (fill[c] - fill[m]) / Math.Max(1, dm); if (s > 0) { sl[k] = s; tot += s; } }
            if (tot <= 0) return;
            uint hsh = (uint)(c * 73856093) ^ (uint)(step * 19349663); hsh ^= hsh >> 13; hsh *= 0x5bd1e995; hsh ^= hsh >> 15;
            double r = (hsh & 0xFFFFFF) / (double)0x1000000 * tot;
            for (int k = 0; k < 8; k++) { if (sl[k] <= 0) continue; r -= sl[k]; if (r <= 0) { down[c] = G.Nb[c * 8 + k]; return; } }
        });
    }

    /// <summary>Hack's exponent: over every river cell, fit log(main-stream length upstream) against log(drainage area).</summary>
    public double HackExponent(PlanGrid G)
    {
        int C = G.Count; var area = new double[C]; var len = new double[C];
        for (int k = Order.Length - 1; k >= 0; k--)
        {
            int c = Order[k]; if (Kind[c] == 1) continue; area[c] += G.Area[c]; int d = Down[c]; if (d < 0) continue;
            area[d] += area[c];
            double l = len[c] + G.R * Math.Acos(MathHelper.Clamp(Vector3D.Dot(G.Dir[c], G.Dir[d]), -1, 1)); if (l > len[d]) len[d] = l;
        }
        double sx = 0, sy = 0, sxx = 0, sxy = 0; int n = 0;
        for (int c = 0; c < C; c++) if (Kind[c] == 4 && len[c] > 0) { double x = Math.Log(area[c]), y = Math.Log(len[c]); sx += x; sy += y; sxx += x * x; sxy += x * y; n++; }
        return n > 2 ? (n * sxy - sx * sy) / (n * sxx - sx * sx) : double.NaN;
    }
}

/// <summary>A binary min-heap of (key, cell).</summary>
sealed class BinHeap
{
    double[] k; int[] v; public int Count;
    public BinHeap(int cap) { k = new double[cap + 1]; v = new int[cap + 1]; }
    public void Push(double key, int val)
    {
        if (Count + 1 >= k.Length) { Array.Resize(ref k, k.Length * 2); Array.Resize(ref v, v.Length * 2); }
        int i = ++Count; k[i] = key; v[i] = val;
        while (i > 1 && k[i / 2] > k[i]) { Swap(i, i / 2); i /= 2; }
    }
    public int Pop()
    {
        int top = v[1]; k[1] = k[Count]; v[1] = v[Count]; Count--; int i = 1;
        while (true) { int l = 2 * i, r = l + 1, m = i; if (l <= Count && k[l] < k[m]) m = l; if (r <= Count && k[r] < k[m]) m = r; if (m == i) break; Swap(i, m); i = m; }
        return top;
    }
    void Swap(int a, int b) { var tk = k[a]; k[a] = k[b]; k[b] = tk; var tv = v[a]; v[a] = v[b]; v[b] = tv; }
}
