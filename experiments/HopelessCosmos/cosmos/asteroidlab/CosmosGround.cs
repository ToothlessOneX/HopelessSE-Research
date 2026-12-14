// CosmosGround.cs (2026-11-07). HOPELESS COSMOS: THE GROUND OF A GENERATED PLANET, AT ANY DETAIL. Game-free (VRageMath only); the same file is
// compiled into AsteroidLab (offline checks) and the Hopeless Cosmos plugin (the game reads its voxels from it).
//
// THE PLAN (steps 1-3, PlanetPlan / PlanClimate / PlanRivers) is made once, on a 368 m grid. This class answers, for any point, the ground
// height there, the water standing over it and what that water is:
//   large scale  the eroded plan height, bilinear between the cells' centres;
//   detail       octaves from DETAIL_TOP = 512 m down to the voxel size, amplitude ~ wavelength^0.5 (Earth's topography spectrum ~ k^-2:
//                Huang & Turcotte 1989, JGR 94) scaled by ruggedness (0.1 on plains, 1 in mountains: Hopeless Infinity Terrain.java,
//                600 m of relief at a 200 km wavelength in mountains);
//   rivers       every plan river cell is a channel segment to the cell it drains to. Across it: a bed (bankfull width 7.2 Q^0.5, depth 0.27
//                Q^0.39: Moody & Troutman 2002) whose sides rise to the bank 1 m over the water, a valley floor out to max(4 W, 150 m), and valley
//                sides blending back to the land (walls ~ 35 deg, max VALLEY_MAX). Meanders: wavelength 12.7 W (Frasson et al. 2019),
//                amplitude 0.17 of it, plus 5 % and 3 % bends of the segment. Ported from Hopeless Infinity Rivers.java (0.21.0).
//   lakes        a lake cell's water stands at its spill level; the ground under it is its bed. A dry basin's floor is flat at that level.
// The water surface of the river is the plan's filled height (falling to the sea), so water and channel come from one plan.
using System; using System.Collections.Generic; using VRageMath;

sealed class CosmosPlanet
{
    public double R; public int Seed; public PlanGrid G; public PlanetPlan.Result Plan; public PlanClimate Climate; public PlanRivers Rivers;
    public float[] H, Fill; public byte[] Kind;
    public static double KT_PLAN = Environment.GetEnvironmentVariable("COSMOS_KT") != null ? double.Parse(Environment.GetEnvironmentVariable("COSMOS_KT")) : 0.3; public const double CUT_MIN = 4, BANK_RUN_MIN = 1, BANK_RUN_K = 0.25, CONFINED_LO = 0.02, CONFINED_HI = 0.04, FLOOR_SLOPE = 0.01, DETAIL_TOP = 512, VALLEY_K = 2.1, VALLEY_MAX = 1500, MEANDER_L = 12.7, MEANDER_A = 0.17, BUCKET_M = 600;
    readonly Noise3 _detail;
    public sealed class Seg { public bool HasUp; public int A, B; public Vector3D Pa, Pb; public double Q, La, Lb, Da, Db, Len, W, D, PhA, PhB, PhC; }
    public readonly List<Seg> Segs = new List<Seg>();
    readonly Dictionary<long, int[]> _buckets = new Dictionary<long, int[]>();
    public long BuildMs, TPlan, TClimate, TRivers, TCaves, TFine; public TerrainTiles Fine; public CosmosControl Control;   // Control (2026-11-08): the processes' settings per plan cell, by rules
    public CosmosCaves Caves;

    /// <summary>2026-11-08: the fine terrain tiles in the plugin. When on, the first load of a world builds them (measured here: 1,296 tiles in
    /// 1,294 s on 2 cores; cache 85 MB) and caches them per seed; later loads read the cache (0.8 s). OFF until the Overlord decides.</summary>
    public static bool LIFT_OLD = Environment.GetEnvironmentVariable("COSMOS_LIFT_OLD") != null;   // 2026-11-08 A/B: the old discontinuous river lift
    public static bool FineInPlugin = true;   // ON (2026-11-09, the Overlord: "finish adding processes and stop turning them off. they exist for a reason")
    public static CosmosPlanet Make(double diamKm, int seed, double kt = -1, int iters = 20)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew(); if (kt < 0) kt = KT_PLAN;
        var p = new CosmosPlanet(diamKm * 500, seed);
        p.Plan = PlanetPlan.Build(p.R, 256, seed); p.G = p.Plan.G; p.TPlan = sw.ElapsedMilliseconds;
        p.Climate = PlanClimate.Build(p.Plan); p.TClimate = sw.ElapsedMilliseconds;
        p.Rivers = PlanRivers.Build(p.Plan, p.Climate, kt, iters); p.TRivers = sw.ElapsedMilliseconds;
        int C = p.G.Count; p.H = new float[C]; p.Fill = new float[C]; p.Kind = p.Rivers.Kind;
        for (int c = 0; c < C; c++) { p.H[c] = (float)p.Rivers.H[c]; p.Fill[c] = (float)p.Rivers.Fill[c]; }
        // 2026-11-07 (RiverCheck replaying Waters' lake test: every lowered lake traced ran out into the sea at level 0): a lake or dry basin
        // filled to the sea's datum spills into the sea at 0 m -- the sea floods it: it is an inlet or a lagoon, not a lake. It becomes sea.
        int toSea = 0;
        for (int c = 0; c < C; c++) if ((p.Kind[c] == 2 || p.Kind[c] == 3) && p.Fill[c] <= SEA_FILL_EPS) { p.Kind[c] = 1; p.Fill[c] = 0; toSea++; }
        p.CoastalBasinsToSea = toSea;
        p.BuildSegments(); p.BuildRims();
        p.Control = new CosmosControl(p);
        var foc = Environment.GetEnvironmentVariable("COSMOS_FINE_FOCUS");
        if (foc != null) { var q = foc.Split(','); TerrainTiles.Focus = Vector3D.Normalize(new Vector3D(double.Parse(q[0]), double.Parse(q[1]), double.Parse(q[2]))); TerrainTiles.FocusM = double.Parse(q[3]); }
#if COSMOS_PLUGIN
        if (FineInPlugin || Environment.GetEnvironmentVariable("COSMOS_FINE_TEST") != null) {   // 2026-11-08 the plugin builds them when FineInPlugin, cached per seed (TerrainTiles.CacheDir); COSMOS_FINE_TEST: the offline tools built as the plugin see them
#else
        if (Environment.GetEnvironmentVariable("COSMOS_NOFINE") == null) {
#endif
            p.Fine = new TerrainTiles(p, seed); p.TFine = sw.ElapsedMilliseconds; }   // the ground below the plan, by the processes (2026-11-07)
        p.Caves = CosmosCaves.Plan(p, seed); p.TCaves = sw.ElapsedMilliseconds;
        p.BuildMs = sw.ElapsedMilliseconds;
        return p;
    }
    /// <summary>2026-11-07 (game log 10:59: Hopeless Waters lowered lake 57 by 36.5 m and lake 46 by 55.3 m "to its rim" and found them
    /// 0 km2 wet): a lake's level is the plan's spill level on the 368 m grid, but the detail cut notches in its rim below it. A lake's level is
    /// its lowest rim, so the rim is closed: in the ring of cells just outside the cells round a lake (the shore ring is water where its ground
    /// lies under the level), ground under the level is raised to the level + RIM_FREEBOARD. River channels still cut through it (the outlet).
    /// RimLevel: that level per cell, NaN where no lake is two cells away.</summary>
    public float[] RimLevel; public int CoastalBasinsToSea; public const float SEA_FILL_EPS = 1.0f;   // GAME CHOICE: the plan's flood fill climbs a few cm a cell; a lake under 1 m over the sea at a coast is the sea
    public const double RIM_FREEBOARD = 1.0;
    void BuildRims()
    {
        int C = G.Count; RimLevel = new float[C]; var ring1 = new float[C];
        for (int c = 0; c < C; c++) { RimLevel[c] = float.NaN; ring1[c] = float.NaN; }
        for (int c = 0; c < C; c++) if (Kind[c] == 2) for (int k = 0; k < 8; k++) { int n = G.Nb[c * 8 + k]; if (Kind[n] == 2) continue; if (float.IsNaN(ring1[n]) || Fill[c] > ring1[n]) ring1[n] = Fill[c]; }
        for (int n = 0; n < C; n++) if (!float.IsNaN(ring1[n])) for (int k = 0; k < 8; k++) { int m = G.Nb[n * 8 + k]; if (Kind[m] == 2 || !float.IsNaN(ring1[m])) continue; if (float.IsNaN(RimLevel[m]) || ring1[n] > RimLevel[m]) RimLevel[m] = ring1[n]; }
    }
    CosmosPlanet(double r, int seed) { R = r; Seed = seed; _detail = new Noise3(seed * 31 + 7); }

    void BuildSegments()
    {
        int C = G.Count; var dist = new double[C]; var order = Rivers.Order;
        for (int k = 0; k < order.Length; k++) { int c = order[k], d = Rivers.Down[c]; if (d < 0 || Kind[c] == 1 || Kind[c] == 3) { dist[c] = 0; continue; } dist[c] = dist[d] + Arc(G.Dir[c], G.Dir[d]) * R; }
        var rnd = new Random(Seed * 13 + 5);
        foreach (var c in Rivers.Segs)
        {
            int d = Rivers.Down[c]; double q = Rivers.Q[c];
            var s = new Seg { A = c, B = d, Pa = G.Dir[c], Pb = G.Dir[d], Q = q, La = Math.Max(0, Fill[c]), Lb = Kind[d] == 1 ? 0 : Math.Max(0, Fill[d]), Da = dist[c], Db = dist[d],
                              Len = Arc(G.Dir[c], G.Dir[d]) * R, W = CutWidth(q), D = PlanRivers.Depth(q), PhA = rnd.NextDouble() * 6.283, PhB = rnd.NextDouble() * 6.283, PhC = rnd.NextDouble() * 6.283 };
            int id = Segs.Count; Segs.Add(s);
            double reach = Math.Max(4 * s.W, 150) + VALLEY_MAX + 0.12 * s.Len + 2.5 * s.W;
            var lo = Vector3D.Min(s.Pa, s.Pb) * R - new Vector3D(reach); var hi = Vector3D.Max(s.Pa, s.Pb) * R + new Vector3D(reach);
            for (long x = (long)Math.Floor(lo.X / BUCKET_M); x <= (long)Math.Floor(hi.X / BUCKET_M); x++)
            for (long y = (long)Math.Floor(lo.Y / BUCKET_M); y <= (long)Math.Floor(hi.Y / BUCKET_M); y++)
            for (long z = (long)Math.Floor(lo.Z / BUCKET_M); z <= (long)Math.Floor(hi.Z / BUCKET_M); z++)
            {
                long key = Key(x, y, z); int[] old; _buckets.TryGetValue(key, out old);
                var nw = old == null ? new int[1] : new int[old.Length + 1]; if (old != null) Array.Copy(old, nw, old.Length); nw[nw.Length - 1] = id; _buckets[key] = nw;
            }
        }
        var fed = new HashSet<int>(); foreach (var g in Segs) fed.Add(g.B); foreach (var g in Segs) g.HasUp = fed.Contains(g.A);
    }
    static long Key(long x, long y, long z) { return ((x & 0x1FFFFF) << 42) | ((y & 0x1FFFFF) << 21) | (z & 0x1FFFFF); }
    static double Arc(Vector3D a, Vector3D b) { return Math.Acos(MathHelper.Clamp(Vector3D.Dot(a, b), -1, 1)); }
    static double Smooth(double a, double b, double x) { double t = MathHelper.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }

    /// <summary>The ground before rivers and lakes: plan height + detail with wavelengths down to 'voxel' metres.</summary>
    /// <summary>The plan's height, bicubic (TerrainRefine's start).</summary>
    public double PlanHeight(Vector3D d) { return G.SampleCubic(H, d); }
    /// <summary>The plan's ruggedness at a direction: 0.1 on plains .. 1 in mountains (as Raw), times 600 m at the 200 km wavelength.</summary>
    public double Ruggedness(Vector3D d) { double e = G.Sample(H, d); return e > 0 ? 0.1 + 0.9 * Smooth(300, 3000, e) : 0.1 + 0.15 * Smooth(0, -30, e); }
    /// <summary>Raw's fractal relief for a ruggedness of 1, from DETAIL_TOP down to the given size.</summary>
    public double FractalRelief(Vector3D d, double voxel, int seed, double top = DETAIL_TOP)
    {
        double sum = 0; int o = 0;
        for (double L = DETAIL_TOP; L < top; L *= 2) o--;                                  // longer octaves get their own offsets (o < 0)
        for (double L = top; L >= Math.Max(2, voxel); L /= 2, o++) { double k = R / L; sum += 600 * Math.Sqrt(L / 200000) * _detail.At(d.X * k + o * 13.1, d.Y * k - o * 7.7, d.Z * k + o * 3.3); }
        return sum;
    }
    /// <summary>The ground before the fine processes (and where no tile is: the sea): the plan bicubic + fractal relief to the tiles' cell.</summary>
    public double Start(Vector3D d) { return PlanHeight(d) + FractalRelief(d, Fine != null ? Fine.CellM : 30, Seed, TerrainRefine.TOP_L) * Ruggedness(d); }
    public double Raw(Vector3D d, double voxel)
    {
        if (Fine != null)
        {
            // the processes' ground (TerrainTiles), and under its cell the fractal relief's own octaves down to the voxel
            double mk; double hf = Fine.Height(d, Start, out mk), rg = Ruggedness(d), fs = 0; int fo = 20;
            for (double L = 16; L >= Math.Max(2, voxel); L /= 2, fo++) { double k = R / L; fs += 600 * Math.Sqrt(L / 200000) * _detail.At(d.X * k + fo * 13.1, d.Y * k - fo * 7.7, d.Z * k + fo * 3.3); }
            return hf + fs * rg * mk;   // 2026-11-08: mk 0 on the held channel and valley floor (TerrainTiles' mask), so the octaves under the tiles' cell cut no pits beside a river
        }
        double e = G.Sample(H, d);
        double rug = e > 0 ? 0.1 + 0.9 * Smooth(300, 3000, e) : 0.1 + 0.15 * Smooth(0, -30, e);
        double a0 = 600 * rug, sum = 0; int o = 0;
        for (double L = DETAIL_TOP; L >= Math.Max(2, voxel); L /= 2, o++)
        {
            double k = R / L; sum += a0 * Math.Sqrt(L / 200000) * _detail.At(d.X * k + o * 13.1, d.Y * k - o * 7.7, d.Z * k + o * 3.3);
        }
        return e + sum;
    }

    /// <summary>The ground height (m over R) at a direction, the water level over it (NaN none) and what the water is (0 none, 1 sea or
    /// river into the sea's datum, 2 lake, 3 dry basin floor, 4 river channel).</summary>
    [ThreadStatic] public static System.Text.StringBuilder Trace;
    struct SegVal { public int Id; public double Tt, WPast, WKeep, Lvl, Wd, S, R, V, Rv; public bool Behind; }
    [ThreadStatic] static SegVal[] _sv;   // 2026-11-08 diagnosis (--probe): what each segment does to this point
    public double Surface(Vector3D d, double voxel, out double water, out int kind)
    {
        double h0 = Raw(d, voxel), cap = double.PositiveInfinity, capV = double.PositiveInfinity, lift = double.NegativeInfinity, shoreM = h0; water = double.NaN; kind = 0;
        // lakes and dry basins: the cell's own, or a neighbour's whose level this ground lies under (the shore follows the ground)
        int c = G.CellOf(d);
        for (int k = -1; k < 8; k++)
        {
            int m = k < 0 ? c : G.Nb[c * 8 + k]; if (Kind[m] != 2 && Kind[m] != 3) continue; double lvl = Fill[m]; if (h0 - lvl < shoreM) shoreM = h0 - lvl; if (h0 >= lvl) continue;
            if (Kind[m] == 2) { if (double.IsNaN(water) || lvl > water) { water = lvl; kind = 2; } } else if (kind != 2) { cap = Math.Min(cap, lvl); kind = 3; }
        }
        // (0.3.9's closed lake rim, raised cell by cell, is gone: WaterScene showed it as square terraces, and RiverCheck measured it doing
        // nothing -- 0.3 % of rim points leaked with it and without; the lakes were sea inlets)
        int[] ids; var p = d * R;
        // 2026-11-10 TWO PASSES (Prof / CcdCheck: vertical steps of 2.2 m, 21 m and 159 m where one rule's zone ended while another's went
        // on): pass 0 raises the river floors over the detail (lift, base h0); pass 1 cuts the channels and valleys into THAT ground (outer =
        // max(h0, lift)): a valley's wall rises from its bank to the ground round it -- raised or not -- and fades to it at the zone's edge.
        double hb = h0, outer = h0;
        if (_buckets.TryGetValue(Key((long)Math.Floor(p.X / BUCKET_M), (long)Math.Floor(p.Y / BUCKET_M), (long)Math.Floor(p.Z / BUCKET_M)), out ids))
          {
            // 2026-11-10 (Bench, the Overlord asked how fast this build is: the ground function 4.7 -> 7.6 us, the river shaping 3.0 -> 5.8 us):
            // the two passes measured each segment twice (its projection, its ends, its meander sines). Each segment near the point is measured
            // ONCE into SV (the same numbers), then the passes read them.
            var sv = _sv ?? (_sv = new SegVal[64]); int nsv = 0;
            foreach (var id in ids)
            {
                var g = Segs[id]; double tt, side; if (!Local(g, d, out tt, out side)) continue;
                // 2026-11-07 (RiverCheck): behind its upstream end a fed segment carves nothing -- its own level is lower than the river there, and
                // its valley widening cut the reach above under that reach's water (a 15 % mountain stream: 141 m of ground beside a 165 m river)
                // 2026-11-10 CONTINUOUS ENDS (CcdCheck seed 2: a 2.2 m vertical step in open land -- the ground jumped where a point crossed a
                // segment's end plane: the lift switched from the along rule to the round-the-end rule, and a fed segment's whole effect stopped
                // dead behind its upstream end). Past an end the change is now blended over FADE m (max(2 W, 8 m)): no step anywhere.
                double over = Overshoot(g, d), fade = Math.Max(2 * g.W, 8), wPast = Smooth(over / fade);   // 0 on the segment, 1 a fade past an end
                bool behind = g.HasUp && tt <= 0 && Behind(g, d); double wKeep = behind ? 1 - wPast : 1;      // behind the upstream end: fades out
                if (behind && wKeep <= 0) continue;
                double lvl = g.La + (g.Lb - g.La) * tt, D = g.Da + (g.Db - g.Da) * tt, Wd = g.W;
                double ends = Ends(tt);
                // the valley's axis: the segment with its slow bends; the meander belt round it (amplitude MEANDER_A x MEANDER_L x W, Frasson 2019);
                // the channel swings inside the belt (D: the distance along the river, so the meanders run on across segments). 2026-11-07
                // (WaterScene): steep confined channels do not meander (Montgomery & Buffington 1997: cascade and step-pool beds), so the belt
                // shrinks with confinement; the valley and the raised ground are measured from the BELT, not the channel -- measured from the
                // channel, every meander was copied hundreds of metres out as ribs.
                double S = Math.Max(0, g.La - g.Lb) / Math.Max(1, g.Len), conf = MathHelper.Clamp((S - CONFINED_LO) / (CONFINED_HI - CONFINED_LO), 0, 1);
                double axis = Math.Sin(Math.PI * tt) * g.Len * (0.05 * Math.Sin(2 * Math.PI * tt + g.PhA) + 0.03 * Math.Sin(6 * Math.PI * tt + g.PhB));
                double belt = (1 - conf) * ends * MEANDER_A * MEANDER_L * Wd;
                double off = axis + belt * Math.Sin(2 * Math.PI * D / (MEANDER_L * Wd) + g.PhC);
                // the valley floor's half width: a floodplain (max(4 W, 150 m)) on gentle rivers, none on steep ones -- cascade and step-pool channels
                // (slope over ~0.03-0.04) are confined, the walls come down to the channel; pool-riffle and plane-bed rivers (under ~0.02) have
                // floodplains (Montgomery & Buffington 1997, GSA Bulletin 109). 2026-11-07, RiverCheck: on a 150 m floor beside a 2 m channel Hydro's
                // water ran down the floor, not the channel. GAME CHOICE: the blend between 0.02 and 0.04.
                double r = Math.Abs(side - off), V = Wd + (1 - conf) * (Math.Max(4 * Wd, 150) - Wd);
                double rv = Math.Max(0, Math.Abs(side - axis) - belt);                // the distance from the meander belt: the valley's own
                if (nsv == sv.Length) { Array.Resize(ref sv, sv.Length * 2); _sv = sv; }
                sv[nsv++] = new SegVal { Id = id, Tt = tt, WPast = wPast, WKeep = wKeep, Behind = behind, Lvl = lvl, Wd = Wd, S = S, R = r, V = V, Rv = rv };
            }
          for (int pass = Fine != null ? 1 : 0; pass < (LIFT_OLD ? 1 : 2); pass++)   // with the tiles the lift pass does nothing (the floors are theirs)
          {
            bool liftPass = pass == 0;
            if (pass == 1)
            {
                double lf = lift; if (!(h0 < 0 || kind == 2 || kind == 3) && lf > h0 && shoreM < SHORE_FADE) { double ks = Math.Max(0, shoreM) / SHORE_FADE; lf = h0 + (lf - h0) * ks * ks * (3 - 2 * ks); }
                outer = h0 < 0 || kind == 2 || kind == 3 ? h0 : Math.Max(h0, lf);
            }
            for (int q = 0; q < nsv; q++)
            {
                var e = sv[q]; int id = e.Id; var g = Segs[id]; double tt = e.Tt, wPast = e.WPast, wKeep = e.WKeep, lvl = e.Lvl, Wd = e.Wd, S = e.S, r = e.R, V = e.V, rv = e.Rv; bool behind = e.Behind;
                if (r < Wd / 2 && !behind && !liftPass)   // (the lift pass reaches the channel too: its floor meets the bank there with no step)
                {
                    // 2026-11-07 (RiverCheck): a flat bed, rising to the bank top (water + 1 m) over the outer BANK_RUN -- Hydro's 2 m columns along a
                    // curved bed read it at random depths (pits of ~1 m against a 0.02 m fall per column) and the water left over the rims
                    double run = Math.Max(BANK_RUN_MIN, BANK_RUN_K * Wd), inner = Wd / 2 - run, kb = r <= inner ? 0 : (r - inner) / run;
                    double bed = lvl - g.D + (g.D + 1) * (kb * kb * (3 - 2 * kb));
                    cap = Math.Min(cap, bed); if (double.IsNaN(water) || lvl > water) water = lvl; kind = 4;
                }
                else if (Fine != null)
                {
                    if (liftPass) continue;
                    // 2026-11-08 REBUILD (the Overlord: "Rebuild the weak stage"): with the tiles, the valley and its floor are the processes' --
                    // TerrainTiles holds the channel line and the floor as base levels and the hillslopes erode to them. Here only the channel's own
                    // banks: the tiles' 31 m cells cannot draw a cut a few metres wide, so the ground comes down to the bank top over 1.5 cells
                    double bank = lvl + 1, reach = 1.5 * Fine.CellM, rb = r - Wd / 2;
                    if (h0 > bank && rb < reach) { double k4 = rb / reach; cap = Math.Min(cap, bank + (h0 - bank) * (k4 * k4 * (3 - 2 * k4))); }
                }
                else
                {
                    double bank = lvl + 1, Vb = Math.Max(V, Math.Min(VALLEY_MAX, VALLEY_K * (outer - bank)));
                    if (!liftPass && rv < V + Vb) { double k2 = rv < V ? 0 : (rv - V) / Vb, blend = bank + (outer - bank) * (k2 * k2 * (3 - 2 * k2)); double cv = Math.Max(bank, blend); if (cv < outer) cv = outer + (cv - outer) * wKeep; capV = Math.Min(capV, cv); if (Trace != null) Trace.Append(" [cap seg " + id + " lvl " + lvl.ToString("0.0") + " rv " + rv.ToString("0.0") + " V " + V.ToString("0") + " Vb " + Vb.ToString("0") + " -> " + Math.Max(bank, blend).ToString("0.0") + "]"); }
                    // 2026-11-07 (RiverCheck: Hopeless Hydro's water left the channel at 99.8 % of its columns): the river is the lowest ground of its
                    // valley -- lower ground beside a river captures it (avulsion) -- so land the detail put under the bank is raised to a floor
                    // rising FLOOR_SLOPE away from the river out to V, then faded back to the land over LOW_FADE x V
                    // the zone: half the detail's longest wavelength (DETAIL_TOP / 2: the detail's own hollows lie within it), faded over as much
                    // again; the raised ground falls to the channel at twice the river's slope (1 % at least) so its water runs to the channel, not
                    // down the valley beside it (GAME CHOICE: x2)
                    double LZ = Math.Max(V, DETAIL_TOP / 2);
                    // 2026-11-07 (WaterScene WS_PROBE, peak 0): only along the segment, never round its ends -- past its lower end a segment's
                    // level is held at that end's while the river below falls on (15 % mountain streams), and the lift raised discs of 100 m round
                    // every node: crescents down the valleys. The next segment lifts its own reach.
                    bool past = tt <= 0 || tt >= 1;   // round an end: only the valley floor itself (V), so the junction has no gap
                    // 2026-11-08 CONTINUOUS (Bench --lodstep: land a few cm under the bank was raised to the floor -- up to 50 m higher -- and land a
                    // few cm over it was not, so the ground jumped by up to 60 m wherever the detail crossed the bank height: walls at full detail and
                    // pops at every change of detail level, the fine detail being part of h0). Now the floor is the LOWEST the ground stands in the
                    // zone (the final ground is max(h0, lift)): land under the floor is raised to it, land over it is kept, with no step between. Round
                    // a segment's end the floor fades out over V..2V as along it over LZ..2LZ (it stopped dead at V). LIFT_OLD: the old rule (A/B).
                    if (!LIFT_OLD && liftPass)
                    {   // the along rule and the round-the-end rule, blended by wPast; each gives h0 (no lift) outside its own zone
                        double cross0 = Math.Min(Math.Max(FLOOR_SLOPE, 2 * S), 2 * FLOOR_SLOPE);
                        double fA = bank + cross0 * Math.Max(0, Math.Min(rv, LZ) - Wd / 2), kA = rv < LZ ? 0 : (rv - LZ) / LZ, rA = rv < 2 * LZ ? (rv < LZ ? fA : fA + (hb - fA) * (kA * kA * (3 - 2 * kA))) : hb;
                        double fP = bank + cross0 * Math.Max(0, Math.Min(rv, V) - Wd / 2), kP = rv < V ? 0 : (rv - V) / V, rP = rv < 2 * V ? fP + (hb - fP) * (kP * kP * (3 - 2 * kP)) : hb;
                        double raisedB = rA + (rP - rA) * wPast; if (raisedB > hb) raisedB = hb + (raisedB - hb) * wKeep;
                        if (Trace != null) Trace.Append(" [lift seg " + id + " lvl " + lvl.ToString("0.0") + " rv " + rv.ToString("0.0") + " past " + wPast.ToString("0.00") + " -> " + raisedB.ToString("0.0") + "]");
                        if (raisedB > lift) lift = raisedB;
                    }
                    bool liftOn = LIFT_OLD && !liftPass && (h0 < bank && rv < (past ? V : LZ * 2));
                    if (liftOn)
                    {
                        double cross = LIFT_OLD ? Math.Max(FLOOR_SLOPE, 2 * S) : Math.Min(Math.Max(FLOOR_SLOPE, 2 * S), 2 * FLOOR_SLOPE);   // 2026-11-08: at most 2 % (a floor is a gentle river's; x2 S on a steep stream stood the "floor" 200 m over the hillside 260 m out -- scan: walls 579 -> 716)
                        double floorV = bank + cross * Math.Max(0, Math.Min(rv, past ? V : LZ) - Wd / 2), k3 = rv < LZ ? 0 : (rv - LZ) / LZ, s3 = k3 * k3 * (3 - 2 * k3);
                        double kp = rv < V ? 0 : (rv - V) / V, sp = kp * kp * (3 - 2 * kp);
                        double raised = past ? (LIFT_OLD ? floorV : floorV + (h0 - floorV) * sp) : rv < LZ ? floorV : floorV + (h0 - floorV) * s3;
                        if (LIFT_OLD && past) floorV = bank + cross * Math.Max(0, Math.Min(rv, LZ) - Wd / 2);
                        if (LIFT_OLD) raised = past ? floorV : rv < LZ ? floorV : floorV + (h0 - floorV) * s3;
                        if (Trace != null) Trace.Append(" [lift seg " + id + " lvl " + lvl.ToString("0.0") + " rv " + rv.ToString("0.0") + " -> " + raised.ToString("0.0") + "]");
                        if (raised > lift) lift = raised;
                    }
                }
            }
          }
          }
        // not into the sea, a lake or a dry basin (the mouths keep their coast). 2026-11-10 CONTINUOUS (Prof seed 2: a 9.2 m step at the shore
        // -- the river floor's lift stopped dead where the ground went under the sea's level: the coast fins): the lift fades out over the
        // last SHORE_FADE m of height above the nearest water level, so the ground meets the shore with no wall.
        if (h0 < 0 || kind == 2 || kind == 3) lift = double.NegativeInfinity;
        else if (!LIFT_OLD && lift > h0 && shoreM < SHORE_FADE) { double ks = Math.Max(0, shoreM) / SHORE_FADE; lift = h0 + (lift - h0) * ks * ks * (3 - 2 * ks); }
        // 2026-11-10 CONTINUOUS (CcdCheck seed 2, the same 2.2 m step): the valley's cut capped the river's raised floor INSIDE its zone and
        // not outside it, so the ground jumped at the zone's edge. Now the valley cuts the detail first, the floor is raised over that, and only
        // the channel (and the lakes' and basins' levels) cap the result: every part fades to the plain ground at its own edge.
        double h = LIFT_OLD ? Math.Min(Math.Max(h0, lift), Math.Min(cap, capV)) : Math.Min(Math.Min(Math.Max(h0, lift), capV), cap);
        if (h < 0 && double.IsNaN(water)) { water = 0; kind = 1; }                  // the sea's datum is 0 m
        return h;
    }

    /// <summary>2026-11-07 (overlord: "the depth is something I mentioned specifically ... there is even a spot to tune that": Hopeless Hydro's
    /// LEVEL source, which holds the water's surface at a target both ways). The river channels within halfM of a centre, as points every
    /// stepM along each channel's own line (its bends and meanders): the point (unit direction), the river's planned water surface there
    /// (m over R: bed + its depth, 0.27 Q^0.39, Moody & Troutman 2002), the cut's width and the flow. Hydro holds its river at these.</summary>
    public struct RiverPoint { public Vector3D Dir; public double Level, Width, Q, Depth, Floor; }   // Floor (2026-11-08): the valley floor's half width round the channel line (the floodplain V + the meander belt; Montgomery & Buffington 1997)
    public List<RiverPoint> RiverPoints(Vector3D centre, double halfM, double stepM)
    {
        var o = new List<RiverPoint>(); centre.Normalize(); double ang = (halfM + 400) / R;
        for (int id = 0; id < Segs.Count; id++)
        {
            var g = Segs[id]; if (Vector3D.Dot(Vector3D.Normalize(g.Pa + g.Pb), centre) < Math.Cos(ang + g.Len / R)) continue;
            int n = Math.Max(2, (int)Math.Ceiling(g.Len / stepM)); var ab = g.Pb - g.Pa;
            double S = Math.Max(0, g.La - g.Lb) / Math.Max(1, g.Len), conf = MathHelper.Clamp((S - CONFINED_LO) / (CONFINED_HI - CONFINED_LO), 0, 1);
            for (int k = 0; k < n; k++)
            {
                double tt = (k + 0.5) / n, ends = Ends(tt), D = g.Da + (g.Db - g.Da) * tt;
                double axis = Math.Sin(Math.PI * tt) * g.Len * (0.05 * Math.Sin(2 * Math.PI * tt + g.PhA) + 0.03 * Math.Sin(6 * Math.PI * tt + g.PhB));
                double belt = (1 - conf) * ends * MEANDER_A * MEANDER_L * g.W, off = axis + belt * Math.Sin(2 * Math.PI * D / (MEANDER_L * g.W) + g.PhC);
                // the point at the segment's tt, moved sideways by off (Local's side: +side is along -(pp . cross)/|cross|, the cross of ab and the point)
                var on = Vector3D.Normalize(g.Pa + ab * tt); var cr = Vector3D.Cross(ab, on); cr.Normalize();
                var p = Vector3D.Normalize(on * R + cr * off);   // Local: side = -dot(on - s, cr) R / dist: s = on + cr off / R gives side = off (checked: WaterScene counts the points in the cut)
                if (Vector3D.Dot(p, centre) < Math.Cos(halfM * 1.42 / R)) continue;
                double V = g.W + (1 - conf) * (Math.Max(4 * g.W, 150) - g.W);
                o.Add(new RiverPoint { Dir = p, Level = g.La + (g.Lb - g.La) * tt, Width = g.W, Q = g.Q, Depth = g.D, Floor = V + belt });
            }
        }
        return o;
    }

    /// <summary>Diagnosis (RiverCheck): every segment the point's bucket holds, with where the point lies against it.</summary>
    public string Explain(Vector3D d)
    {
        var sb = new System.Text.StringBuilder(); int[] ids; var p = d * R; double h0 = Raw(d, 2);
        sb.Append("h0 " + h0.ToString("0.00") + " cell " + G.CellOf(d) + " kind " + Kind[G.CellOf(d)] + " fill " + Fill[G.CellOf(d)].ToString("0.00") + "; ");
        if (!_buckets.TryGetValue(Key((long)Math.Floor(p.X / BUCKET_M), (long)Math.Floor(p.Y / BUCKET_M), (long)Math.Floor(p.Z / BUCKET_M)), out ids)) return sb + "no bucket";
        foreach (var id in ids)
        {
            var g = Segs[id]; double tt, side; bool ok = Local(g, d, out tt, out side);
            double lvl = g.La + (g.Lb - g.La) * tt, Wd = g.W, ends = Ends(tt);
            double off = Math.Sin(Math.PI * tt) * g.Len * (0.05 * Math.Sin(2 * Math.PI * tt + g.PhA) + 0.03 * Math.Sin(6 * Math.PI * tt + g.PhB)) + ends * MEANDER_A * MEANDER_L * Wd * Math.Sin(2 * Math.PI * (g.Da + (g.Db - g.Da) * tt) / (MEANDER_L * Wd) + g.PhC);   // (the belt's confinement not shown)
            sb.Append("[seg " + id + " " + g.A + "->" + g.B + " ok " + ok + " tt " + tt.ToString("0.00") + " side " + side.ToString("0.0") + " off " + off.ToString("0.0") + " lvl " + lvl.ToString("0.00") + " W " + Wd.ToString("0.0") + "] ");
        }
        return sb.ToString();
    }

    bool Local(Seg g, Vector3D s, out double tt, out double side)
    {
        var ab = g.Pb - g.Pa; double L2 = ab.LengthSquared(); tt = 0; side = 0; if (L2 < 1e-24) return false;
        tt = Vector3D.Dot(s - g.Pa, ab) / L2;
        if (tt < 0 || tt > 1) { var e = tt < 0 ? g.Pa : g.Pb; tt = tt < 0 ? 0 : 1; side = Arc(e, s) * R; return true; }
        var cr = Vector3D.Cross(ab, s); double cl = cr.Length(); if (cl < 1e-18) return false;
        var pp = g.Pa + ab * tt - s; side = -Vector3D.Dot(pp, cr) / cl * R; return true;
    }
    /// <summary>The cut's width: the channel's own (Moody & Troutman) but never under CUT_MIN = two of Hopeless Hydro's 2 m columns (GAME CHOICE,
    /// 2026-11-07: a narrower cut falls between Hydro's columns and holds none of its water; a 1 m voxel cannot hold a 7 cm stream either).</summary>
    public static double CutWidth(double q) { return Math.Max(CUT_MIN, PlanRivers.Width(q)); }
    public static double SHORE_FADE = 3.0;   // m (GAME CHOICE: about a river's bank height, so a mouth keeps its floor to the last few metres)
    static bool Behind(Seg g, Vector3D s) { return Vector3D.Dot(s - g.Pa, g.Pb - g.Pa) < 0; }
    /// <summary>How far past the segment's nearer end the point lies, along the segment (m; 0 on the segment).</summary>
    double Overshoot(Seg g, Vector3D s) { var ab = g.Pb - g.Pa; double L2 = ab.LengthSquared(); if (L2 < 1e-24) return 0; double t = Vector3D.Dot(s - g.Pa, ab) / L2; return t < 0 ? -t * g.Len : t > 1 ? (t - 1) * g.Len : 0; }
    static double Smooth(double x) { x = Math.Max(0, Math.Min(1, x)); return x * x * (3 - 2 * x); }
    static double Ends(double t) { double k = Math.Min(1, Math.Min(t, 1 - t) / 0.15); return k * k * (3 - 2 * k); }

    /// <summary>Biosphere's climate grid made from this planet's own climate (equirectangular, Water's lat/lon convention).</summary>
    public HopelessBiosphere.Core.ClimateGrid ClimateGrid(int W = 512, int Hh = 256)
    {
        var g = new HopelessBiosphere.Core.ClimateGrid { W = W, H = Hh, Lapse = (float)PlanClimate.LAPSE, Mean = new float[W * Hh], Elev = new float[W * Hh], Rain = new float[W * Hh], Warm = new float[W * Hh] };
        for (int j = 0; j < Hh; j++) for (int i = 0; i < W; i++)
        {
            double lat = (0.5 - (j + 0.5) / Hh) * Math.PI, lon = (i + 0.5) / W * 2 * Math.PI - Math.PI;
            var d = new Vector3D(Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), -Math.Cos(lat) * Math.Cos(lon)); int c = G.CellOf(d), q = j * W + i;
            g.Mean[q] = Climate.MeanC[c]; g.Warm[q] = Climate.WarmC[c]; g.Rain[q] = Climate.RainM[c]; g.Elev[q] = Math.Max(0, Plan.Elev[c]);
        }
        return g;
    }
}

