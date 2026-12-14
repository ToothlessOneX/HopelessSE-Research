// TerrainRefine.cs (2026-11-07). HOPELESS COSMOS: the ground BELOW the 368 m plan, made by the same processes, not by shapes. Overlord: "I saw
// mountains that formed as pyramids instead of real detailed faces" -- under the plan the ground was the plan's cells joined by straight
// lines plus noise; no process ran there. The earth-accurate spec: "Simulate processes, not shapes"; "Each feature appears at its real range
// of sizes, from a small gully to the Grand Canyon".
//
// A TILE (n x n cells of `cell` metres on the tangent plane round a centre) is refined by:
//   1. start: the plan's height, bicubic (Catmull-Rom) between the plan's cell centres, plus fractal relief (Huang & Turcotte 1989 k^-2
//      spectrum, as CosmosPlanet's detail) scaled by the plan's ruggedness -- the rock before this scale's erosion;
//   2. uplift U and, step by step for T years:
//      - fluvial incision, the stream-power law E = K A^m S^n, m = 0.5, n = 1 (Whipple & Tucker 1999), solved implicitly down the D8
//        receiver tree (Braun & Willett 2013, FastScape) -- the same solver as the plan, at this scale;
//      - hillslope transport, nonlinear creep q = Kd S / (1 - (S/Sc)^2), Sc = 1.25 (Roering, Kirchner & Dietrich 1999): slopes steepen to the
//        critical gradient and no further (rock faces stop at ~51 deg; scree runs to it);
//   3. kept: the plan's own large-scale height plus this tile's high-passed result (what the processes made BELOW the plan's scale), so
//      the tile agrees with its neighbours, the plan's rivers and the coast.
// GAME CHOICE (until measured against real relief): U, K, T below; they set how deeply the valleys cut at this scale.
using System; using System.Collections.Generic; using VRageMath;

static class TerrainRefine
{
    public const double M = 0.5, NEXP = 1.0, SC = 1.25; public static double A_CHANNEL = Env("COSMOS_ACH", 1e5);   // A_CHANNEL: channel heads at 1e3..1e5 m2 (Montgomery & Dietrich 1988, Nature 336): spread above it, one path below
    static double Env(string k, double d) { var v = Environment.GetEnvironmentVariable(k); return v == null ? d : double.Parse(v, System.Globalization.CultureInfo.InvariantCulture); }
    /// <summary>2026-11-08 DEPOSITION (the Overlord: "the answer for the erosion problem is adding another process"): the erosion-deposition law
    /// dh/dt = U - K A^m S + (G / A) Qs (Davy & Lague 2009, JGR 114 F03007; solved with the stream-power step as Yuan et al. 2019, JGR 124,
    /// "A new efficient method to solve the stream power law model taking into account sediment deposition"): Qs, the sediment the rivers
    /// carry, is the material eroded upstream; a share G/A of it is laid down at each cell. G (dimensionless) ~1 for rivers (Davy & Lague
    /// 2009; Yuan 2019 Fig. 2: G 0..10); in steady state the channels stand (1 + G) times steeper, and where the slope falls the sediment
    /// fills the valley floors -- floodplains, fans. 0: detachment-limited (the old solver).</summary>
    public static double G_DEP = Env("COSMOS_GDEP", 1.0);   // ON (2026-11-09, the Overlord: "finish adding processes and stop turning them off. they exist for a reason"); COSMOS_GDEP=0 = detachment-limited (comparison only)
    /// <summary>2026-11-09 THE SEA FLOOR (the Overlord: finish the processes): the sediment the rivers bring to the coast is laid down there and
    /// spread over the sea floor by marine diffusion (Yuan, Braun, Guerit et al. 2019, EPSL 524, 115728: continental erosion linked to marine
    /// transport, FastScape's marine component), with a diffusivity that falls off below the wave base and across the shoreline as Landlab's
    /// SimpleSubmarineDiffuser: D = D0 f1 f2, f1 = 1 above the wave base hw, exp(-(depth - hw) / hw) below it; f2 = (tanh(depth / Rt) + 1) / 2
    /// (Rt: the tidal range). Defaults as that component (D0 100 m2/yr, hw 60 m, Rt 2 m) -- GAME CHOICE until measured against a real shelf.
    /// Solved implicitly (backward Euler, split by direction: a tridiagonal solve per row, then per column) -- stable at the processes' step
    /// (33 kyr; the explicit limit at 31 m cells is 2.4 yr), and it moves sediment only between sea cells (no flux onto land or out of the tile).</summary>
    public static double SEA_D0 = Env("COSMOS_SEA_D0", 100), SEA_WAVEBASE = Env("COSMOS_SEA_HW", 60), SEA_TIDE = Env("COSMOS_SEA_RT", 2);
    public static bool SEA_ON = Environment.GetEnvironmentVariable("COSMOS_SEAFLOOR") != "0";   // ON; COSMOS_SEAFLOOR=0 = the old untouched sea floor (comparison only)
    [ThreadStatic] public static long SeaDeposited; [ThreadStatic] public static int SeaSteps;
    // ---- 2026-11-09 THE REMAINING PROCESSES, all at once (the Overlord: "add them all now ... you can tune the processes afterwards. tuning
    // them each alone isnt going to look right"). Every value cited; GAME CHOICE where we chose; all ON; tuned together on the finished planet.
    /// <summary>GLACIERS. Where the ground stands over the equilibrium-line altitude (ELA) ice accumulates; the ice is routed down the same
    /// receiver tree as the water (balance flux), and erodes its bed as E = Kg u_b (Hallet 1979; Humphrey & Raymond 1994: Kg ~ 1e-4), u_b
    /// from the ice flux over the cell's width and the ice's thickness, the thickness from perfect plasticity H = tau_y / (rho_i g S) (Nye
    /// 1952; tau_y 100 kPa). ELA: the summer temperature there follows the rain, P = 645 + 296 T + 9 T^2 (P mm/yr, T C: Ohmura, Kasser &
    /// Funk 1992), the warmest month at sea level from the climate step, cooled 6.5 K/km. Mass balance b = beta (z - ELA), beta 0.007 /yr,
    /// at most 2 m/yr (Oerlemans 2001, Glaciers and Climate Change). GLACIAL CLIMATE: one step in GLACIAL_EVERY is a glacial maximum, 6.1 K
    /// colder (Tierney et al. 2020, Nature 584: LGM global cooling 6.1 K) -- GAME CHOICE, the share of time at full glacial (~20 %).</summary>
    public static bool GLACIERS = Environment.GetEnvironmentVariable("COSMOS_GLACIERS") != "0";
    public static double GL_KG = Env("COSMOS_GL_KG", 1e-4), GL_TAU = 1e5, GL_BETA = Env("COSMOS_GL_BETA", 0.007), GL_BMAX = 2.0, GL_COOL = Env("COSMOS_GL_COOL", 6.1), GL_UMAX = Env("COSMOS_GL_UMAX", 100);
    public static int GLACIAL_EVERY = (int)Env("COSMOS_GL_EVERY", 5), GL_WIDTH = (int)Env("COSMOS_GL_WIDTH", 4);   // GL_WIDTH: box radius in cells (2 passes: ~250 m half width at 31 m cells) -- GAME CHOICE inside Harbor 1992's troughs
    /// <summary>COASTS (once, after the run: the present sea level has stood since ~6.5 ka -- Lambeck et al. 2014, PNAS 111). A rock coast
    /// (the ground rises over 10 m within 100 m of the sea) is cut back to a shore platform at -1 m, as wide as the cliff retreat rate x 6,500 yr;
    /// the rate by rock strength, medians 2.9 / 10 / 23 cm/yr for hard / medium / weak rock (Premaillon, Regard, Dewez & Auda 2018, Earth Surf.
    /// Dynam. 6, 651) -- the rock strength is the landslides' (SlidePhi). A gentle coast takes Dean's equilibrium beach profile, depth A x^(2/3),
    /// A 0.1 m^(1/3) (fine sand 0.2 mm: Dean 1991, J. Coastal Res. 7), out to the depth of closure, 10 m (Hallermeier 1981).</summary>
    public static bool COAST = Environment.GetEnvironmentVariable("COSMOS_COAST") != "0";
    public static double CO_FETCH = Env("COSMOS_CO_FETCH", 2000), CO_WSTAR = Env("COSMOS_CO_WSTAR", 100), CO_STAND = 6500, CO_RATE = 0.10, CO_PLATFORM = -1, CO_DEAN_A = 0.1, CO_CLOSURE = 10, CO_ROCKY = 10;
    /// <summary>DUNES (once, after the run). In deserts (the aridity index P/PET under 0.2, not frozen, ground flatter than 5 %) the top SAND0 metres are
    /// sand, moved by Werner's slab model (Werner 1995, Geology 23, 1107): a slab picked at random hops L cells downwind and stays with
    /// probability 0.6 on sand, 0.4 on bare ground, always in the lee shadow (15 deg); sand slopes over the angle of repose (34 deg) avalanche.
    /// The wind is the climate step's (trade easterlies, westerlies, polar easterlies). GAME CHOICE: SAND0 10 m, slab 1 m, hop 5 cells, passes.</summary>
    public static bool DUNES = Environment.GetEnvironmentVariable("COSMOS_DUNES") != "0";
    public static double DU_SAND0 = Env("COSMOS_DU_SAND", 10), DU_SLAB = 1, DU_RAIN = 0.25; public static int DU_HOP = 5, DU_PASSES = (int)Env("COSMOS_DU_PASSES", 6);
    [ThreadStatic] public static double[] WarmSea, RainY, PetY;   // PetY: potential evaporation (m/yr): the desert is arid by P/PET (UNEP aridity index under 0.2: arid and hyper-arid, Middleton & Thomas 1997)
    public static double DU_ARID = Env("COSMOS_DU_ARID", 0.2);
    [ThreadStatic] static int _unusedClimate;          // per cell of the grid Solve runs on: warmest month at sea level (C), rain (m/yr)
    [ThreadStatic] public static int WindDi, WindDj;               // the wind's grid step (toward which it blows)
    public static long IceCells, CliffCells, BeachCells, DuneMoves, DuneCells;   // probes, all tiles (Interlocked)
    /// <summary>2026-11-08: the LANDSLIDE threshold (bedrock hillslopes fail over it), apart from the creep law's Sc 1.25 (Roering 1999, soil):
    /// the same as the plan's own (PlanRivers.S_THRESH 0.58, 30 deg: mean slopes in active ranges, Montgomery & Brandon 2002) so the tiles'
    /// steady state under the plan's uplift is the plan's -- with 1.25 the tiles rose to 5,169 m over a plan of 1,645 m (2026-11-08, peak 0).</summary>
    public static double SC_LS = Env("COSMOS_SCLS", SC);
    /// <summary>2026-11-08 BEDROCK LANDSLIDES, episodic (the pyramid fix: the deterministic clamp to SC_LS is a distance transform from the
    /// valleys -- under strong uplift every face stood on it as one plane, a pyramid; scan FACETS 24.5 %, faces at 55 deg). Campforts et al.
    /// 2020 (GMD 13, 3863, "HyLands"; Landlab BedrockLandslider): at a cell steeper than the friction slope tan(phi) to its lowest neighbour,
    /// failure is possible (Culmann wedge): critical height Hc = 4 C / (rho g) * sin(beta) cos(phi) / (1 - cos(beta - phi)); a slide starts
    /// with probability (H / Hc) * dt / t_LS (H: the cell's height over its lowest neighbour); the failure plane rises from the cell at the
    /// mean of the slope and the friction slope, (tan beta + tan phi) / 2, and every connected cell upslope standing over it is cut down to it
    /// -- a scar, narrow on a straight face, that the rivers then follow (gullies, spurs). Defaults as HyLands: tan(phi) 1, C 1e4 Pa,
    /// rho 2700, t_LS 1e5 yr. The debris is carried off (the plan's rivers take it on). SC_LS stays as the backstop (rock faces).
    /// 0 (off) until it passes the quality gate; tests: COSMOS_SLIDES=1. Random draws hashed from SlideSeed, the cell and the step
    /// (the same tile, the same slides).</summary>
    public static bool SLIDES = Environment.GetEnvironmentVariable("COSMOS_SLIDES") != "0";   // ON (2026-11-08, approved); COSMOS_SLIDES=0 = the old clamp
    public static double LS_PHI = Env("COSMOS_LS_PHI", 0.7), LS_C = Env("COSMOS_LS_C", 1e4), LS_T = Env("COSMOS_LS_T", 1e5);
    [ThreadStatic] public static long SlideSeed; [ThreadStatic] public static int SlideCount;
    /// <summary>Per-cell multiplier on tan(phi) (null: 1): ROCK MASS STRENGTH varies from place to place (joints, weathering, rock type --
    /// Selby 1980 rock mass strength classes; Schmidt & Montgomery 1995: hillslope-scale strength sets threshold relief), so the slides stop at
    /// different slopes and the faces stay broken (one friction slope everywhere cut every face to one plane: scan FACETS 28 %).</summary>
    [ThreadStatic] public static double[] SlidePhi;
    public static double LS_SIGMA = Env("COSMOS_LS_SIGMA", 0.3), DF_E = Env("COSMOS_DF_E", 5), DF_S = Env("COSMOS_DF_S", 0.1);
    public static double ENVELOPE = Env("COSMOS_ENV", 0.58), ENV_REACH = Env("COSMOS_ENV_REACH", 368);   // the steepest the broad ground stands over a plan river (Montgomery & Brandon 2002 threshold), and how far from the river that holds (one plan cell; GAME CHOICE)
    [ThreadStatic] public static double YearsLocal;   // a caller's own run length (NaN or 0: Years)
    public static double KEEP_SIGMA = Env("COSMOS_KEEP", 1.5 * 368), U = 0, K = Env("COSMOS_K", 1e-5), Kd = Env("COSMOS_KD", 0.01), Years = Env("COSMOS_YEARS", 1.0e6), Dt = Env("COSMOS_DT", 3.333e4), TOP_L = 2048;   // m/yr, /yr (m = 0.5), m^2/yr, yr

    public sealed class Tile { public int N; public double Cell; public Vector3D Centre, E1, E2; public float[] Before, After, Plan; public string Note; }

    public static bool NoMfd = Environment.GetEnvironmentVariable("TR_NOMFD") != null; public static int PAD = Environment.GetEnvironmentVariable("TR_PAD") != null ? int.Parse(Environment.GetEnvironmentVariable("TR_PAD")) : 64;   // cells of margin each side: the processes run on the padded tile, the centre is kept (fixed edges never show)
    public static Tile Refine(CosmosPlanet P, Vector3D centre, int nOut, double cell, int seed)
    {
        var full = RefineRaw(P, centre, nOut + 2 * PAD, cell, seed); int n = full.N;
        var t = new Tile { N = nOut, Cell = cell, Centre = full.Centre, E1 = full.E1, E2 = full.E2, Note = full.Note, Before = new float[nOut * nOut], After = new float[nOut * nOut], Plan = new float[nOut * nOut] };
        for (int j = 0; j < nOut; j++) for (int i = 0; i < nOut; i++) { int a = i + nOut * j, b = (i + PAD) + n * (j + PAD); t.Before[a] = full.Before[b]; t.After[a] = full.After[b]; t.Plan[a] = full.Plan[b]; }
        return t;
    }
    static Tile RefineRaw(CosmosPlanet P, Vector3D centre, int n, double cell, int seed)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var t = new Tile { N = n, Cell = cell, Centre = Vector3D.Normalize(centre) }; t.E1 = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(t.Centre)); t.E2 = Vector3D.Cross(t.Centre, t.E1);
        Func<int, int, Vector3D> dir = (i, j) => Vector3D.Normalize(t.Centre * P.R + t.E1 * ((i + 0.5 - n / 2.0) * cell) + t.E2 * ((j + 0.5 - n / 2.0) * cell));
        var plan = new double[n * n]; var h = new double[n * n]; var rug = new double[n * n];
        for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
        {
            var d = dir(i, j); plan[i + n * j] = P.PlanHeight(d); rug[i + n * j] = P.Ruggedness(d);
            h[i + n * j] = plan[i + n * j] + P.FractalRelief(d, cell, seed, TOP_L) * rug[i + n * j];
        }
        t.Before = Array.ConvertAll(h, v => (float)v); t.Plan = Array.ConvertAll(plan, v => (float)v);
        // ---- the processes (the shared solver: the same as the game's tiles)
        var fixedB = new bool[n * n]; for (int c = 0; c < n * n; c++) { int i = c % n, j = c / n; fixedB[c] = i == 0 || j == 0 || i == n - 1 || j == n - 1 || plan[c] <= 0; }
        int steps = Solve(h, fixedB, n, cell);
        int N2 = n * n;
        // ---- keep the plan's scale, add what the processes made below it
        // what the processes made, its broad level pulled back to the plan's: the difference (plan - h) smoothed over KEEP_SIGMA is added --
        // valleys and ridges up to a few km stay (a mountain's faces are 1-3 km apart), the plan's broad height, coast and rivers stay
        var diff = new double[N2]; for (int c = 0; c < N2; c++) diff[c] = plan[c] - h[c];
        var corr = Blur(diff, n, KEEP_SIGMA / cell);
        var after = new float[N2]; double relief = 0;
        for (int c = 0; c < N2; c++) { after[c] = (float)(h[c] + corr[c]); relief = Math.Max(relief, Math.Abs(after[c] - plan[c])); }
        t.After = after;
        t.Note = n + " x " + n + " cells of " + cell.ToString("0.#") + " m, " + steps + " steps of " + Dt.ToString("0") + " yr (K " + K + ", m " + M + ", Kd " + Kd + ", Sc " + SC + "): detail below the plan's scale up to " + relief.ToString("0") + " m; " + sw.ElapsedMilliseconds + " ms";
        return t;
    }

    /// <summary>The processes on a grid: Years of stream power (implicit, the receiver tree from the base levels up; drainage area spread
    /// over every lower neighbour (Quinn et al. 1991, exponent 1) on the hillslopes, one path from a channel head A_CHANNEL on) and hillslopes
    /// (linear creep Kd, explicit at its stable step, then landslides: no slope over Sc to a lower neighbour -- the long-run behaviour of Roering
    /// 1999's nonlinear creep, which is flux-limited at Sc). fixedB: base levels (the sea, rivers, the margin's edge) -- not moved. Returns
    /// the steps run.</summary>
    public static int Solve(double[] h, bool[] fixedB, int n, double cell, double[] uplift = null, double[] kmul = null, double[] kdmul = null, bool[] sea = null)   // kmul, kdmul (2026-11-08, CosmosControl): per-cell multipliers on K and Kd; null: 1
    {
        int N2 = n * n; var rcv = new int[N2]; var dist = new double[N2]; var area = new double[N2]; var stack = new int[N2]; var ndon = new int[N2]; var donors = new int[N2 * 8]; var st = new int[N2];
        int[] off = { 1, -1, n, -n, n + 1, -n + 1, n - 1, -n - 1 }; double d2 = cell * 1.41421356; double[] dd = { cell, cell, cell, cell, d2, d2, d2, d2 };
        int steps = Math.Max(1, (int)Math.Round((YearsLocal > 0 ? YearsLocal : Years) / Dt)); double kdt = K * Dt;
        double kdMax = 1; if (kdmul != null) foreach (var v in kdmul) if (v > kdMax) kdMax = v;
        var hPrev = new double[N2]; var qs = new double[N2]; double c2 = cell * cell;
        var dh = new double[N2]; int sub = Math.Max(1, (int)Math.Ceiling(Dt * Kd * kdMax * 4.5 / (cell * cell))); double ds = Dt / sub, kc = Kd * ds / (cell * cell);
        double[] seaBed = null; if (sea != null && SEA_ON) seaBed = (double[])h.Clone();   // the sea floor's rock: diffusion moves only the sediment on it
        for (int s = 0; s < steps; s++)
        {
            if (uplift != null) for (int c = 0; c < N2; c++) if (!fixedB[c]) h[c] += uplift[c] * Dt;
            for (int c = 0; c < N2; c++)
            {
                rcv[c] = c; dist[c] = cell; ndon[c] = 0; if (fixedB[c]) continue;
                double best = 0, hc = h[c];
                for (int k = 0; k < 8; k++) { int q = c + off[k]; double sl = (hc - h[q]) / dd[k]; if (sl > best) { best = sl; rcv[c] = q; dist[c] = dd[k]; } }
            }
            for (int c = 0; c < N2; c++) if (rcv[c] != c) { int r = rcv[c]; donors[r * 8 + ndon[r]++] = c; }
            int top = 0;
            for (int c = 0; c < N2; c++) if (rcv[c] == c) { int sp = 0; st[sp++] = c; while (sp > 0) { int x = st[--sp]; stack[top++] = x; for (int k = 0; k < ndon[x]; k++) st[sp++] = donors[x * 8 + k]; } }
            for (int c = 0; c < N2; c++) area[c] = cell * cell;
            for (int k = N2 - 1; k >= 0; k--)
            {
                int c = stack[k]; if (rcv[c] == c) continue; if (area[c] >= A_CHANNEL) { area[rcv[c]] += area[c]; continue; }
                double tot = 0, hc = h[c]; for (int q2 = 0; q2 < 8; q2++) { double sl = (hc - h[c + off[q2]]) / dd[q2]; if (sl > 0) tot += sl; }
                if (tot <= 0) { area[rcv[c]] += area[c]; continue; }
                double a = area[c] / tot; for (int q2 = 0; q2 < 8; q2++) { int q = c + off[q2]; double sl = (hc - h[q]) / dd[q2]; if (sl > 0) area[q] += a * sl; }
            }
            if (G_DEP > 0) Array.Copy(h, hPrev, N2);
            for (int k = 0; k < N2; k++)
            {
                int c = stack[k], r = rcv[c]; if (r == c) continue;
                double f = kdt * (kmul != null ? kmul[c] : 1) * Math.Sqrt(area[c]) / dist[c];                                     // m = 0.5
                double hn = (h[c] + f * h[r]) / (1 + f); if (hn < h[r]) hn = h[r] + 1e-6; h[c] = hn;
            }
            // deposition: the sediment eroded this step carried down the receiver tree (donors before receivers); a share G/A laid down at each
            // cell -- never over the lowest cell draining to it (no dams: a raised cell would turn its donors into a pit); held cells (rivers,
            // the sea, lakes, the edge) take it away (the plan's rivers carry it on)
            if (G_DEP > 0)
            {
                Array.Clear(qs, 0, N2);
                for (int k = N2 - 1; k >= 0; k--)
                {
                    int c = stack[k], r = rcv[c]; double qin = qs[c];
                    if (fixedB[c] || r == c) continue;
                    double dep = G_DEP * qin / area[c];
                    double cap = double.PositiveInfinity; for (int q = 0; q < ndon[c]; q++) { double hd = h[donors[c * 8 + q]]; if (hd < cap) cap = hd; }
                    if (h[c] + dep > cap - 1e-3) dep = Math.Max(0, cap - 1e-3 - h[c]);
                    dep = Math.Min(dep, qin / c2);   // not more than arrived
                    h[c] += dep;
                    qs[r] += qin + Math.Max(0, hPrev[c] - h[c] + dep) * c2 - dep * c2;   // what arrived + this cell's erosion - what it kept
                }
            }
            // glaciers (GLACIERS above): balance ice flux down the receiver tree, erosion E = Kg u_b
            if (GLACIERS && WarmSea != null && RainY != null)
            {
                double cool = GLACIAL_EVERY > 0 && s % GLACIAL_EVERY == 0 ? GL_COOL : 0;
                if (_qi == null || _qi.Length < N2) _qi = new double[N2]; var qi = _qi; Array.Clear(qi, 0, N2);
                for (int k = N2 - 1; k >= 0; k--)
                {
                    int c = stack[k]; if (sea != null && sea[c]) continue;
                    double P = RainY[c] * 1000, Ts = (-296 + Math.Sqrt(296.0 * 296 - 36 * (645 - P))) / 18;      // Ohmura et al. 1992
                    double ela = (WarmSea[c] - cool - Ts) / PlanClimate.LAPSE;
                    double b = Math.Min(GL_BMAX, GL_BETA * (h[c] - ela));
                    qi[c] = Math.Max(0, qi[c] + b * c2);
                    int r = rcv[c]; if (r != c && qi[c] > 0) qi[r] += qi[c];
                }
                long ice = 0; if (_ge == null || _ge.Length < N2) _ge = new double[N2]; var ge = _ge; Array.Clear(ge, 0, N2);
                for (int c = 0; c < N2; c++)
                {
                    if (qi[c] <= 0 || fixedB[c]) continue; int r = rcv[c]; ice++;
                    double S = Math.Max(0.02, r != c ? (h[c] - h[r]) / dist[c] : 0.02), H = Math.Min(1000, GL_TAU / (917 * 9.81 * S));
                    double u = Math.Min(GL_UMAX, qi[c] / (cell * H));
                    ge[c] = GL_KG * u * Dt;
                }
                // a glacier is as wide as its ice, not one cell: the erosion spread across GL_WIDTH cells each side (a parabola-like U bed --
                // valley width/depth 4-10 for glacial troughs, Harbor 1992, GSA Bull. 104) -- without it, a 31 m slot 300 m deep (2026-11-09
                // full scan: 9,166 steps over 6 m in 2 m, 4,224 spikes). Two box passes (~ a Gaussian), the eroded volume kept.
                if (ice > 0)
                {
                    double tot0 = 0; for (int c = 0; c < N2; c++) tot0 += ge[c];
                    BoxBlur(ge, n, GL_WIDTH); BoxBlur(ge, n, GL_WIDTH);
                    double tot1 = 0; for (int c = 0; c < N2; c++) if (!fixedB[c]) tot1 += ge[c];
                    double k2 = tot1 > 0 ? tot0 / tot1 : 0;
                    for (int c = 0; c < N2; c++) if (!fixedB[c] && ge[c] > 0) h[c] -= ge[c] * k2;
                }
                System.Threading.Interlocked.Add(ref IceCells, ice);
            }
            // the sea floor: what the rivers brought to a sea cell is laid down there, then spread by marine diffusion (SEA_D0 above)
            if (sea != null && SEA_ON)
            {
                if (G_DEP > 0) for (int c = 0; c < N2; c++) if (sea[c] && qs[c] > 0) { double t = qs[c] / c2; if (h[c] + t > 0) t = Math.Max(0, -h[c]); h[c] += t; SeaDeposited += (long)(t * c2); }
                SeaDiffuse(h, sea, n, cell, Dt, seaBed); SeaSteps++;
            }
            // linear creep (explicit, stable), then landslides to Sc
            for (int q3 = 0; q3 < sub; q3++)
            {
                for (int c = 0; c < N2; c++) { if (fixedB[c]) { dh[c] = 0; continue; } dh[c] = kc * (kdmul != null ? kdmul[c] : 1) * (h[c + 1] + h[c - 1] + h[c + n] + h[c - n] - 4 * h[c]); }
                for (int c = 0; c < N2; c++) h[c] += dh[c];
            }
            if (SLIDES) Slides(h, fixedB, n, cell, off, dd, s);
            // the backstop: no slope over SC_LS. One raster pass (the old path) carries a lowering forward through the whole grid but only one
            // cell backward a step -- under slides and debris flows a 300 m slot stood one cell from its bank (TILEDBG gradient 10.7) and the
            // faces took the pass's direction (stripes). With SLIDES: forward and backward sweeps until nothing moves (all directions alike)
            for (int pass = 0; pass < (SLIDES ? 64 : 1); pass++)
            {
                double moved = 0;
                for (int t = 0; t < N2; t++)
                {
                    int c = (pass & 1) == 0 ? t : N2 - 1 - t;
                    if (fixedB[c]) continue; double lim = h[c];
                    for (int k = 0; k < 8; k++) { double v = h[c + off[k]] + SC_LS * dd[k]; if (v < lim) lim = v; }
                    if (h[c] - lim > moved) moved = h[c] - lim; h[c] = lim;
                }
                if (moved < 1e-3) break;
            }
        }
        return steps;
    }

    [ThreadStatic] static double[] _sd, _sa, _sb, _sc, _sr, _sx, _qi, _ge, _bb;
    /// <summary>A box blur of radius r cells, rows then columns (in place).</summary>
    static void BoxBlur(double[] a, int n, int r)
    {
        if (r <= 0) return; if (_bb == null || _bb.Length < n) _bb = new double[n];
        for (int dir = 0; dir < 2; dir++)
            for (int line = 0; line < n; line++)
            {
                double sum = 0; int cnt = 0;
                Func<int, int> at = t => dir == 0 ? t + n * line : line + n * t;
                for (int t = 0; t < Math.Min(n, r + 1); t++) { sum += a[at(t)]; cnt++; }
                for (int t = 0; t < n; t++)
                {
                    _bb[t] = sum / cnt;
                    int add = t + r + 1, rem = t - r;
                    if (add < n) { sum += a[at(add)]; cnt++; }
                    if (rem >= 0) { sum -= a[at(rem)]; cnt--; }
                }
                for (int t = 0; t < n; t++) a[at(t)] = _bb[t];
            }
    }
    /// <summary>The processes that act on the present landscape once, after the run (COAST, DUNES above). sea: the sea cells; seed: the draws.</summary>
    public static void Finish(double[] h, bool[] fixedB, bool[] sea, int n, double cell, long seed)
    {
        int N2 = n * n;
        if (COAST && sea != null)
        {
            // distance to the sea (chamfer, 2 passes) and, for land, the nearest sea cell; for sea, the nearest land
            var dl = new double[N2]; var ds = new double[N2]; var src = new int[N2]; var srcS = new int[N2];
            for (int c = 0; c < N2; c++) { bool coastSea = false, coastLand = false; int i = c % n, j = c / n;
                if (i > 0 && j > 0 && i < n - 1 && j < n - 1) { foreach (int q in new[] { c + 1, c - 1, c + n, c - n }) { if (sea[c] && !sea[q]) coastSea = true; if (!sea[c] && sea[q]) coastLand = true; } }
                dl[c] = coastLand ? cell : double.PositiveInfinity; ds[c] = coastSea ? cell : double.PositiveInfinity; src[c] = coastLand ? c : -1;
                srcS[c] = -1; if (coastSea) foreach (int q in new[] { c + 1, c - 1, c + n, c - n }) if (!sea[q]) { srcS[c] = q; break; } }
            int[] off = { -1, -n, -n - 1, -n + 1 }; double d2 = cell * Math.Sqrt(2); double[] w = { cell, cell, d2, d2 };
            for (int pass = 0; pass < 2; pass++)
            {
                for (int t = 0; t < N2; t++)
                {
                    int c = pass == 0 ? t : N2 - 1 - t, i = c % n, j = c / n; if (i == 0 || j == 0 || i == n - 1 || j == n - 1) continue;
                    for (int q = 0; q < 4; q++)
                    {
                        int m = pass == 0 ? c + off[q] : c - off[q];
                        if (!sea[c] && !sea[m] && dl[m] + w[q] < dl[c]) { dl[c] = dl[m] + w[q]; src[c] = src[m]; }
                        if (sea[c] && sea[m] && ds[m] + w[q] < ds[c]) { ds[c] = ds[m] + w[q]; srcS[c] = srcS[m]; }
                    }
                }
            }
            // EXPOSURE: waves need open water to grow (fetch-limited wave height grows with the fetch: SPM 1984, CERC Shore Protection Manual,
            // ch. 3) -- an inlet or a fjord a few cells wide gets no cut cliff (2026-11-09 render: flat steps cut up a narrow inlet). The share
            // of sea within CO_FETCH of the coast cell (two box passes of the sea mask): no cut under 0.35, full over 0.65. GAME CHOICE limits.
            var expo = new double[N2]; for (int c = 0; c < N2; c++) expo[c] = sea[c] ? 1 : 0;
            int fr = Math.Max(1, (int)Math.Round(CO_FETCH / cell / 2)); BoxBlur(expo, n, fr); BoxBlur(expo, n, fr);
            // each coast cell: rock or beach by how fast the ground rises inland (the land cell 100 m in); the platform width by rock strength
            var rocky = new bool[N2];
            for (int c = 0; c < N2; c++) if (!sea[c] && dl[c] <= cell * 1.01) { int i = c % n, j = c / n; double up = 0;
                for (int dj = -4; dj <= 4; dj++) for (int di = -4; di <= 4; di++) { int ii = i + di, jj = j + dj; if (ii < 0 || jj < 0 || ii >= n || jj >= n) continue; int m = ii + n * jj; if (!sea[m] && dl[m] <= 100 + cell) up = Math.Max(up, h[m]); }
                rocky[c] = up > CO_ROCKY; }
            for (int c = 0; c < N2; c++)
            {
                if (fixedB[c] && !sea[c]) continue;
                if (!sea[c])
                {
                    int sc = src[c]; if (sc < 0 || !rocky[sc]) continue;
                    double phi = SlidePhi != null ? SlidePhi[sc] : 1, rate = Math.Max(0.029, Math.Min(0.23, CO_RATE / (phi * phi)));   // stronger rock retreats slower, within the published medians 2.9 .. 23 cm/yr
                    double ex = Math.Max(0, Math.Min(1, (expo[sc] - 0.35) / 0.3)); if (ex <= 0) continue; rate *= ex;
                    // the retreat slows as the platform widens (the waves spend their energy crossing it: Sunamura 1992, Geomorphology of Rocky
                    // Coasts; Trenhaile 2000, Mar. Geol. 166): R = R0 exp(-W / W*), so W(t) = W* ln(1 + R0 t / W*). 2026-11-09 full scan with the
                    // straight R0 x 6,500 yr: platforms up to 1.5 km, 1,500 km2 of land cut away. W* CO_WSTAR: GAME CHOICE
                    double wid = CO_WSTAR * Math.Log(1 + rate * CO_STAND / CO_WSTAR);
                    if (dl[c] <= wid && h[c] > CO_PLATFORM) { h[c] = CO_PLATFORM; System.Threading.Interlocked.Increment(ref CliffCells); }
                }
                else if (!double.IsInfinity(ds[c]))
                {
                    double x = ds[c] - cell / 2, target = -CO_DEAN_A * Math.Pow(Math.Max(0, x), 2.0 / 3); if (target < -CO_CLOSURE || h[c] < -CO_CLOSURE) continue;   // the profile reaches only the sand above the depth of closure
                    // a beach: only where the nearest shore is not rock (a rock coast's sea floor is its platform)
                    if (srcS[c] >= 0 && rocky[srcS[c]]) continue;
                    h[c] = target; System.Threading.Interlocked.Increment(ref BeachCells);
                }
            }
        }
        // the cut cliffs stand no steeper than the rock does (the landslides' limit SC_LS: a cliff over it fails -- 2026-11-09 full scan: walls
        // of 250 m in one cell where the platform was cut): the backstop sweeps, as in Solve
        if (COAST && sea != null)
        {
            int[] off8 = { 1, -1, n, -n, n + 1, -n + 1, n - 1, -n - 1 }; double dg = cell * Math.Sqrt(2); double[] dd8 = { cell, cell, cell, cell, dg, dg, dg, dg };
            for (int pass = 0; pass < 64; pass++)
            {
                double moved = 0;
                for (int t = 0; t < N2; t++)
                {
                    int c = (pass & 1) == 0 ? t : N2 - 1 - t, i = c % n, j = c / n; if (i == 0 || j == 0 || i == n - 1 || j == n - 1 || fixedB[c] || sea[c]) continue;
                    double lim = h[c]; for (int k = 0; k < 8; k++) { double v = h[c + off8[k]] + SC_LS * dd8[k]; if (v < lim) lim = v; }
                    if (h[c] - lim > moved) moved = h[c] - lim; h[c] = lim;
                }
                if (moved < 1e-3) break;
            }
        }
        if (DUNES && RainY != null && WarmSea != null && (WindDi != 0 || WindDj != 0))
        {
            var sand = new double[N2]; int nd = 0;
            for (int j = 1; j < n - 1; j++) for (int i = 1; i < n - 1; i++)
            {
                int c = i + n * j; if (fixedB[c] || (sea != null && sea[c]) || h[c] <= 0) continue;
                if ((PetY != null ? RainY[c] / Math.Max(1e-3, PetY[c]) >= DU_ARID : RainY[c] >= DU_RAIN) || WarmSea[c] - PlanClimate.LAPSE * h[c] <= 0) continue;
                double sl = Math.Max(Math.Abs(h[c + 1] - h[c - 1]), Math.Abs(h[c + n] - h[c - n])) / (2 * cell); if (sl > 0.05) continue;
                sand[c] = DU_SAND0; nd++;
            }
            System.Threading.Interlocked.Add(ref DuneCells, nd);
            if (nd > 0)
            {
                var rng = new Random((int)(seed ^ (seed >> 32))); int step = WindDi + n * WindDj; double tanSh = Math.Tan(15 * Math.PI / 180), tanRep = Math.Tan(34 * Math.PI / 180);
                double stepLen = cell * Math.Sqrt(WindDi * WindDi + WindDj * WindDj);
                long moves = (long)(DU_PASSES * nd * DU_SAND0 / DU_SLAB);
                Func<int, bool> inside = c => { int i = c % n, j = c / n; return i > 0 && j > 0 && i < n - 1 && j < n - 1; };
                Func<int, bool> shadow = c => { double top = h[c]; for (int k = 1; k <= 20; k++) { int u = c - k * step; if (!inside(u)) break; if (h[u] - k * stepLen * tanSh > top) return true; } return false; };
                Action<int> avalanche = c0 =>
                {
                    for (int it = 0; it < 20; it++)
                    {
                        int best = -1; double worst = tanRep;
                        foreach (int q in new[] { c0 + 1, c0 - 1, c0 + n, c0 - n }) { if (!inside(q)) continue; double sl = (h[c0] - h[q]) / cell; if (sl > worst && sand[c0] > 0) { worst = sl; best = q; } }
                        if (best < 0) return; double mv = Math.Min(sand[c0], (h[c0] - h[best] - tanRep * cell) / 2); if (mv <= 0) return;
                        h[c0] -= mv; sand[c0] -= mv; h[best] += mv; sand[best] += mv; c0 = best;
                    }
                };
                for (long mvn = 0; mvn < moves; mvn++)
                {
                    int c = rng.Next(N2); if (sand[c] < DU_SLAB || shadow(c)) continue;
                    h[c] -= DU_SLAB; sand[c] -= DU_SLAB; avalanche(c);
                    int at = c;
                    for (int hop = 0; hop < 200; hop++)
                    {
                        int nx = at + DU_HOP * step; if (!inside(nx) || fixedB[nx] || (sea != null && sea[nx])) break;   // the edge, a river, the sea: it stays where it is
                        at = nx;
                        double p = shadow(at) ? 1 : sand[at] > 0 ? 0.6 : 0.4;
                        if (rng.NextDouble() < p) break;
                    }
                    h[at] += DU_SLAB; sand[at] += DU_SLAB; avalanche(at); System.Threading.Interlocked.Increment(ref DuneMoves);
                }
            }
        }
    }

    /// <summary>One step of marine diffusion over the sea cells (see SEA_D0): backward Euler along the rows, then along the columns.</summary>
    public static void SeaDiffuse(double[] h, bool[] sea, int n, double cell, double dt, double[] rock = null)
    {
        int N2 = n * n; double[] before = rock != null ? (double[])h.Clone() : null; if (_sd == null || _sd.Length < N2) { _sd = new double[N2]; _sa = new double[n]; _sb = new double[n]; _sc = new double[n]; _sr = new double[n]; _sx = new double[n]; }
        var D = _sd;
        for (int c = 0; c < N2; c++)
        {
            if (!sea[c]) { D[c] = 0; continue; }
            double depth = -h[c], f1 = depth <= SEA_WAVEBASE ? 1 : Math.Exp(-(depth - SEA_WAVEBASE) / SEA_WAVEBASE), f2 = SEA_TIDE > 0 ? (Math.Tanh(depth / SEA_TIDE) + 1) / 2 : (depth >= 0 ? 1 : 0);
            D[c] = SEA_D0 * f1 * f2;
        }
        double k = dt / (cell * cell);
        for (int dir = 0; dir < 2; dir++)
        {
            int step = dir == 0 ? 1 : n;
            for (int line = 0; line < n; line++)
            {
                for (int t = 0; t < n; t++)
                {
                    int c = dir == 0 ? t + n * line : line + n * t;
                    double dw = 0, de = 0;
                    if (sea[c])
                    {
                        if (t > 0 && sea[c - step]) dw = 0.5 * (D[c] + D[c - step]);
                        if (t < n - 1 && sea[c + step]) de = 0.5 * (D[c] + D[c + step]);
                    }
                    _sa[t] = -k * dw; _sc[t] = -k * de; _sb[t] = 1 + k * (dw + de); _sr[t] = h[c];
                }
                // Thomas algorithm (diagonally dominant: _sb >= 1 + |_sa| + |_sc|)
                for (int t = 1; t < n; t++) { double m = _sa[t] / _sb[t - 1]; _sb[t] -= m * _sc[t - 1]; _sr[t] -= m * _sr[t - 1]; }
                _sx[n - 1] = _sr[n - 1] / _sb[n - 1];
                for (int t = n - 2; t >= 0; t--) _sx[t] = (_sr[t] - _sc[t] * _sx[t + 1]) / _sb[t];
                for (int t = 0; t < n; t++) { int c = dir == 0 ? t + n * line : line + n * t; if (sea[c]) h[c] = _sx[t]; }
            }
        }
        // only the SEDIMENT moves (FastScape's marine layer; the rock under it does not diffuse -- without this the shelf's rock ran down
        // the slope: the coast fell 150-245 m in 1 Myr, Lab probe 2026-11-09): no cell below its rock; what the floor added back is taken
        // from the cells that gained, in proportion, so the sediment is conserved
        if (rock == null) return;
        double added = 0, gained = 0;
        for (int c = 0; c < N2; c++) { if (!sea[c]) continue; if (h[c] < rock[c]) { added += rock[c] - h[c]; h[c] = rock[c]; } else if (h[c] > before[c]) gained += h[c] - before[c]; }
        if (added <= 0 || gained <= 0) return;
        double f = Math.Min(1, added / gained);
        for (int c = 0; c < N2; c++) if (sea[c] && h[c] > before[c]) h[c] -= f * (h[c] - before[c]);
    }

    static void Slides(double[] h, bool[] fixedB, int n, double cell, int[] off, double[] dd, int step)
    {
        int N2 = n * n; double phi = Math.Atan(LS_PHI), hcK = 4 * LS_C / (2700 * 9.81), pdt = Dt / LS_T;
        var stack = new List<int>(); var seen = new HashSet<int>();
        for (int c = 0; c < N2; c++)
        {
            int i = c % n, j = c / n; if (fixedB[c] || i == 0 || j == 0 || i == n - 1 || j == n - 1) continue;
            double best = 0, H = 0; for (int k = 0; k < 8; k++) { double dh = h[c] - h[c + off[k]], sl = dh / dd[k]; if (sl > best) { best = sl; H = dh; } }
            double tphi = SlidePhi != null ? LS_PHI * SlidePhi[c] : LS_PHI; phi = Math.Atan(tphi);
            if (best <= tphi) continue;
            double beta = Math.Atan(best), hc = hcK * Math.Sin(beta) * Math.Cos(phi) / Math.Max(1e-9, 1 - Math.Cos(beta - phi));
            double p = H / hc * pdt; ulong x = unchecked((ulong)SlideSeed * 0x9E3779B97F4A7C15UL) ^ ((ulong)c * 0xBF58476D1CE4E5B9UL) ^ ((ulong)step * 0x94D049BB133111EBUL);
            x ^= x >> 31; x *= 0xD6E8FEB86659FD93UL; x ^= x >> 32; double u = (x >> 11) * (1.0 / 9007199254740992.0);
            if (u >= p) continue;
            // the failure plane from c, slope (tan beta + tan phi) / 2; cut every connected cell upslope that stands over it
            double tp = (best + tphi) / 2, h0 = h[c]; int ci = i, cj = j; stack.Clear(); seen.Clear(); stack.Add(c); seen.Add(c); int cut = 0; double cutVol = 0;
            while (stack.Count > 0)
            {
                int q = stack[stack.Count - 1]; stack.RemoveAt(stack.Count - 1);
                for (int k = 0; k < 8; k++)
                {
                    int m = q + off[k]; int mi = m % n, mj = m / n; if (mi <= 0 || mj <= 0 || mi >= n - 1 || mj >= n - 1 || fixedB[m] || seen.Contains(m)) continue;
                    double dist = cell * Math.Sqrt((mi - ci) * (mi - ci) + (mj - cj) * (mj - cj)), plane = h0 + tp * dist;
                    if (h[m] <= plane || h[m] <= h[q]) continue;   // upslope only, and only what stands over the plane
                    seen.Add(m); cutVol += (h[m] - plane) * cell * cell; h[m] = plane; stack.Add(m); cut++;
                }
            }
            if (cut > 0) SlideCount++;
            if (cut > 0 && DF_E > 0)
            {
                // the slide's debris runs out as a DEBRIS FLOW down the steepest path (Stock & Dietrich 2003, WRR 39 1089 and 2006, GSA Bull 118:
                // in steep channels, A < ~1 km2, S > ~0.1, valleys are cut by debris flows, not by water -- the process that dissects threshold
                // faces into dense first-order valleys): it scours the bed while the path is steeper than DF_S, deposits where it is not (a fan),
                // and leaves at a held cell (a river takes it on). GAME CHOICE (no calibrated law at this scale yet): scour DF_E m a pass at
                // slope 1, rising with the flow's volume as V^0.3 (Stock & Dietrich 2006: incision rises with the debris-flow frequency and size)
                int px = c; double V = cutVol; for (int g = 0; g < 4 * n && V > 0; g++)
                {
                    int pxi = px % n, pxj = px / n; if (pxi <= 0 || pxj <= 0 || pxi >= n - 1 || pxj >= n - 1 || fixedB[px]) break;
                    int nx = -1; double sl = 0; for (int k = 0; k < 8; k++) { double v = (h[px] - h[px + off[k]]) / dd[k]; if (v > sl) { sl = v; nx = px + off[k]; } }
                    if (nx < 0) { h[px] += Math.Min(V / (cell * cell), 1.0); break; }   // a pit: fill a little, stop
                    if (sl > DF_S)
                    {
                        double e = DF_E * (sl - DF_S) * Math.Pow(V / 1e4, 0.3); e = Math.Min(e, (h[px] - h[nx]) * 0.5); h[px] -= e; V += e * cell * cell;
                    }
                    else
                    {
                        double dep = Math.Min(V / (cell * cell), Math.Max(0, (DF_S - sl) * dd[0])); h[px] += dep; V -= dep * cell * cell;
                    }
                    px = nx;
                }
            }
        }
    }

    static void Creep(double[] h, int n, double cell, double dt)
    {
        // q = Kd S / (1 - (S/Sc)^2) on each face; the flux capped where S nears Sc (Roering 1999; Perron 2011's capped form for stability)
        double maxD = Kd / (1 - 0.95 * 0.95); int sub = Math.Max(1, (int)Math.Ceiling(dt * maxD * 4 / (cell * cell))); double ds = dt / sub;
        var dh = new double[h.Length];
        for (int s = 0; s < sub; s++)
        {
            Array.Clear(dh, 0, dh.Length);
            for (int j = 1; j < n - 1; j++) for (int i = 1; i < n - 1; i++)
            {
                int c = i + n * j;
                foreach (int q in new[] { c + 1, c + n })
                {
                    double S = (h[c] - h[q]) / cell, a = Math.Abs(S), ratio = Math.Min(0.95, a / SC), flux = Kd * S / (1 - ratio * ratio);
                    if (a > SC) flux += Math.Sign(S) * (a - SC) * cell * cell / ds * 0.5 / cell;   // over the critical slope: it fails (talus) to Sc
                    dh[c] -= flux / cell * ds; dh[q] += flux / cell * ds;
                }
            }
            for (int j = 1; j < n - 1; j++) for (int i = 1; i < n - 1; i++) h[i + n * j] += dh[i + n * j];
        }
    }

    public static double[] Blur(double[] h, int n, double sigma)
    {
        int r = (int)Math.Ceiling(sigma * 2.5); var w = new double[2 * r + 1]; double sum = 0; for (int k = -r; k <= r; k++) { w[k + r] = Math.Exp(-k * k / (2 * sigma * sigma)); sum += w[k + r]; }
        for (int k = 0; k < w.Length; k++) w[k] /= sum;
        var a = new double[h.Length]; var b = new double[h.Length];
        for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) { double v = 0; for (int k = -r; k <= r; k++) v += w[k + r] * h[Math.Max(0, Math.Min(n - 1, i + k)) + n * j]; a[i + n * j] = v; }
        for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) { double v = 0; for (int k = -r; k <= r; k++) v += w[k + r] * a[i + n * Math.Max(0, Math.Min(n - 1, j + k))]; b[i + n * j] = v; }
        return b;
    }
}
