// CosmosIcebergs.cs (2026-11-07). HOPELESS COSMOS: WHERE a generated planet's icebergs are, and which berg goes there -- overlord: "can we
// work out auto placement of icebergs on our planet?". Game-free (AsteroidLab and the plugin).
// THE BERG ITSELF IS THE OWNER'S GENERATOR's: Hopeless Waters' Iceberg.Make(seed, IceSize, IceShape) (src/Worlds/Iceberg.cs) and, for a
// giant tabular berg, GiantBergProvider(seed, ...) (src/Worlds/GiantBerg.cs). This file gives each berg only: its place (a direction from
// the planet's centre; the box's WaterZ layer goes at sea level), its seed, its IceSize and IceShape (the enums' order), or Giant.
// ("NOT DONE YET ... Placement by climate and sea depth (large bergs ground in shallow water)": the generator's notes, 2026-11-07.)
//
//   1. CALVING COASTS. Icebergs come from glaciers that reach the sea: a coast calves where its land is ice-cap climate, the warmest month
//      under 0 C (Koppen EF; Biosphere's LandCover.Frost uses the same test). Giant tabular bergs come only from ice SHELVES: shelves exist
//      where the mean annual temperature at sea level is -9 C or colder (Morris & Vaughan 2003, Antarctic Research Series 79, 61-68: the
//      ice-shelf limit "closely follows" the -9 C isotherm).
//   2. SIZE CLASS. Iceberg areas follow N(A) ~ A^-1.52 (Tournadre et al. 2016, JGR Oceans 121, 327-349). A length is drawn from that law
//      (area ~ 0.7 L^2) between the bergy bit's 5 m and the very large class's cap (320 m, Iceberg.cs) and gives the IIP class -- only the
//      class is handed on; the generator draws the berg's own size inside it.
//   3. SHAPE. Ship observations of icebergs, 1957-2009 (Romanov, Romanova & Romanov 2012, "Shape and size of Antarctic icebergs derived
//      from ship observation data", Antarctic Science 24, 77-87): weathered 66.9 %, tabular 22.6 %, sloping 5.6 %, pinnacle 3.2 %, dome
//      1.7 %. Tabular -> Tabular, sloping -> Wedge, pinnacle -> Pinnacle, dome -> Domed; weathered -> Blocky and Drydock, half each
//      (GAME CHOICE: the paper has no blocky or drydock class).
//   4. GROUNDING. A berg grounds where the sea is shallower than its keel: the class's greatest height (IIP: small 15, medium 45, large 75,
//      very large 110 m -- Iceberg.cs's cap) times the shape's draft ratio (the generator's: tabular 5, domed 4, pinnacle 2, wedge 5,
//      drydock 1, blocky 5). A grounded berg stays.
//   5. DRIFT. Bergs move at about 0.1 m/s (Robe 2012, in Wagner et al. 2017, "An analytical model of iceberg drift"). No ocean currents
//      yet: the heading wanders and turns from land (GAME CHOICE). The drift is scaled by R / 6371 km so a berg reaches the climate it would
//      reach on Earth (GAME CHOICE: else it would cross this 60 km planet in a day).
//   6. NO MELT (overlord 2026-11-07: "we are not melting my icebergs"). The count: calving for RUN_DAYS at CALVE_PER_KM_YEAR (GAME CHOICE,
//      the overlord's to set).
// Deterministic: the seed. Every number not cited above is a GAME CHOICE.
using System; using System.Collections.Generic; using VRageMath;

static class CosmosIcebergs
{
    public const double SHELF_MEAN_C = -9;            // Morris & Vaughan 2003
    public const double FROST_WARM_C = 0;             // Koppen EF (LandCover.Frost)
    public const double SIZE_SLOPE = 1.52;            // Tournadre et al. 2016
    public const double L_START_MIN = 5, L_START_MAX = 320;   // bergy bit .. very large (Iceberg.cs caps 320 m)
    public const double DRIFT_EARTH = 0.1;            // m/s (Robe 2012)
    // THE COUNT (overlord 2026-11-07: "count based upon available space in the cold regions"): the cold sea's area / KM2_PER_BERG, each berg
    // keeping its own clear water round it (Clear); giants one per GIANT_PER_SHELF_KM of shelf front, at most one per GIANT_KM2 of cold sea.
    public static double COLD_C = 2;                  // the cold sea: mean water at or under 2 C (GAME CHOICE, about where the Antarctic Polar Front lies)
    public static double KM2_PER_BERG = 2;            // GAME CHOICE: one berg per 2 square kilometres of cold sea
    public static double GIANT_PER_SHELF_KM = 40, GIANT_KM2 = 200;   // GAME CHOICE
    public const int MAX_AGE_DAYS = 7300, STEP_DAYS = 5;   // up to 20 years adrift (nothing melts them), one step every 5 days (GAME CHOICE)
    static readonly double[] LMaxC = { 5, 15, 60, 120, 200, 320 };
    /// <summary>The clear water a berg keeps round it (m): 4 of its class's greatest lengths, a giant 1.5 x its 9 km (GAME CHOICE).</summary>
    static double Clear(Berg b) { return b.Giant ? 13500 : 4 * LMaxC[(int)b.Class]; }
    public enum Size { Growler, BergyBit, Small, Medium, Large, VeryLarge }        // the order of Waters' IceSize
    public enum Shape { Tabular, Domed, Pinnacle, Wedge, Drydock, Blocky }         // the order of Waters' IceShape
    static readonly double[] HMax = { 1, 5, 15, 45, 75, 110 };                     // IIP heights; very large capped as Iceberg.cs
    static readonly double[] DraftRatio = { 5, 4, 2, 5, 1, 5 };                    // the generator's height:draft by shape
    public static double Keel(Size s, Shape sh) { return HMax[(int)s] * DraftRatio[(int)sh]; }
    public sealed class Berg { public Vector3D Dir; public double Yaw, AgeDays; public Size Class; public Shape Shape; public int Seed; public bool Giant, Grounded; public int Source; }
    public sealed class Result { public List<Berg> Bergs = new List<Berg>(); public bool[] Calving, Shelf; public float[] SeaMeanC; public double CoastKm, ShelfKm, ColdKm2; public long Calved, Grounded; public string Note; }

    static readonly double[] Lmin = { 0, 5, 15, 61, 121, 200 }, Lmax = { 5, 15, 60, 120, 200, 320 };
    public static Size ClassOf(double l) { for (int k = 5; k >= 0; k--) if (l >= Lmin[k]) return (Size)k; return Size.Growler; }

    public static Result Plan(CosmosPlanet P, int seed)
    {
        var G = P.G; int C = G.Count; var clim = P.ClimateGrid(); var o = new Result { Calving = new bool[C], Shelf = new bool[C], SeaMeanC = new float[C] };
        double cellKm = G.R * Math.PI / 2 / G.N / 1000;
        // 1. the calving coasts and the water's temperature (the climate's mean at sea level, the sea surface's stand-in -- marked)
        for (int c = 0; c < C; c++)
        {
            if (P.Kind[c] != 1) continue; var d = G.Dir[c]; double mean, warm, rain; clim.At(d.X, d.Y, d.Z, 0, out mean, out warm, out rain); o.SeaMeanC[c] = (float)Math.Max(-1.8, mean);
            for (int k = 0; k < 8; k++)
            {
                int m = G.Nb[c * 8 + k]; if (P.Kind[m] == 1 || P.Kind[m] == 2) continue;
                var dm = G.Dir[m]; double mm, wm, rm; clim.At(dm.X, dm.Y, dm.Z, Math.Max(0, P.H[m]), out mm, out wm, out rm);
                if (wm < FROST_WARM_C) { o.Calving[c] = true; if (mean <= SHELF_MEAN_C) o.Shelf[c] = true; break; }
            }
            if (o.Calving[c]) o.CoastKm += cellKm; if (o.Shelf[c]) o.ShelfKm += cellKm;
        }
        var src = new List<int>(); for (int c = 0; c < C; c++) if (o.Calving[c]) src.Add(c);
        var rnd = new Random(seed * 7919 + 13); double scale = G.R / 6371000.0, stepM = DRIFT_EARTH * scale * 86400 * STEP_DAYS;
        // the cold sea: where the bergs may be (overlord 2026-11-07: "count based upon available space in the cold regions")
        var cold = new bool[C]; for (int c = 0; c < C; c++) if (P.Kind[c] == 1 && o.SeaMeanC[c] <= COLD_C) { cold[c] = true; o.ColdKm2 += G.Area[c] / 1e6; }
        int target = src.Count == 0 ? 0 : (int)(o.ColdKm2 / KM2_PER_BERG), giantTarget = src.Count == 0 ? 0 : (int)Math.Min(o.ShelfKm / GIANT_PER_SHELF_KM, o.ColdKm2 / GIANT_KM2);
        var live = new List<Berg>(); var grid = new Dictionary<long, List<Berg>>(); double cellM = 2000;
        Func<Vector3D, long> key = v => { var q = v * G.R / cellM; return ((long)Math.Floor(q.X) & 0xFFFFF) << 40 | ((long)Math.Floor(q.Y) & 0xFFFFF) << 20 | ((long)Math.Floor(q.Z) & 0xFFFFF); };
        Func<Berg, bool> roomFor = nb =>
        {
            double need = Clear(nb); var q = nb.Dir * G.R / cellM; int r = (int)Math.Ceiling((need + 9000) / cellM);
            for (int dz = -r; dz <= r; dz++) for (int dy = -r; dy <= r; dy++) for (int dx = -r; dx <= r; dx++)
            {
                long k2 = ((long)Math.Floor(q.X + dx) & 0xFFFFF) << 40 | ((long)Math.Floor(q.Y + dy) & 0xFFFFF) << 20 | ((long)Math.Floor(q.Z + dz) & 0xFFFFF); List<Berg> l;
                if (grid.TryGetValue(k2, out l)) foreach (var ob in l) if ((ob.Dir - nb.Dir).Length() * G.R < Math.Max(need, Clear(ob))) return false;
            }
            return true;
        };
        int tries = 0, giants = 0, skipped = 0; var shelfSrc = src.FindAll(c => o.Shelf[c]);
        // what each berg is, decided FIRST from the laws (so the room each one needs cannot bias the sizes or shapes); giants first
        var want = new List<Berg>(); for (int i = 0; i < giantTarget && shelfSrc.Count > 0; i++) want.Add(NewBerg(G, shelfSrc[rnd.Next(shelfSrc.Count)], rnd, true)); for (int i = 0; i < target; i++) want.Add(NewBerg(G, src[rnd.Next(src.Count)], rnd, false));
        foreach (var w in want)
        {
            bool placed = false;
            for (int t = 0; t < 12 && !placed; t++)
            {
                tries++; var srcs = w.Giant ? shelfSrc : src; int c0 = t == 0 ? w.Source : srcs[rnd.Next(srcs.Count)];
                var b = new Berg { Dir = G.Dir[c0], Yaw = rnd.NextDouble() * 2 * Math.PI, Source = c0, Giant = w.Giant, Seed = w.Seed, Class = w.Class, Shape = w.Shape };
                if (TryPlace(P, G, b, cold, rnd, stepM, o) && roomFor(b)) { placed = true; live.Add(b); if (b.Giant) giants++; if (b.Grounded) o.Grounded++; List<Berg> lst; long kk = key(b.Dir); if (!grid.TryGetValue(kk, out lst)) grid[kk] = lst = new List<Berg>(); lst.Add(b); }
            }
            if (!placed) skipped++;
        }
        foreach (var b in live) o.Bergs.Add(b);
        o.Calved = live.Count;
        o.Note = "icebergs: calving coast " + o.CoastKm.ToString("0.0") + " km (" + o.ShelfKm.ToString("0.0") + " km of ice shelf), cold sea (<= " + COLD_C + " C) " + o.ColdKm2.ToString("0") + " km2 -> " + target + " bergs + " + giantTarget + " giant wanted, " + live.Count + " placed (" + giants + " giant, " + o.Grounded + " aground, " + skipped + " found no room in 12 tries, " + tries + " tries); drift " + (stepM / STEP_DAYS).ToString("0") + " m/day (planet-scaled)";
        return o;
    }

    /// <summary>One berg's drift from its calving cell for a random age (MAX_AGE_DAYS); false if it never left land.</summary>
    static bool TryPlace(CosmosPlanet P, PlanGrid G, Berg b, bool[] cold, Random rnd, double stepM, Result o)
    {
        double keel = b.Giant ? 300 : Keel(b.Class, b.Shape);   // a giant: GiantBerg.cs's 200..400 m slab (GAME CHOICE 300)
        int steps = (int)(rnd.NextDouble() * MAX_AGE_DAYS / STEP_DAYS); b.AgeDays = steps * (double)STEP_DAYS;
        // 2026-11-08 THE BERG MUST FLOAT IN THE REAL WATER (overlord: "the glacier placement puts them inside land"): the plan cell (368 m)
        // said sea, but a coast cell is half land in the real ground -- bergs went in where the cliff stands. Now the berg's whole footprint
        // (the centre and 8 points round it at its half-length + 20 m) must be under the sea in the ground the game makes (Surface), else
        // the drift goes on; a berg grounds only where all of that is sea and the water at its centre is shallower than its keel.
        double rad = FootR(b), dep0;
        // the drift by the plan's cells (cheap); the real ground only where the berg would stop (aground, or at its age) -- if it does not
        // fit there it drifts on, up to EXTRA_STEPS more
        int total = steps + EXTRA_STEPS;
        for (int s2 = 0; s2 < total; s2++)
        {
            bool stopHere = s2 >= steps; int c = G.CellOf(b.Dir);
            if (stopHere || -P.H[c] < keel)
            {
                int fit = Fits(P, b.Dir, rad, out dep0);
                // floats in water deeper than its keel, or rests aground where the water is just shallower than the keel (a drifting berg
                // stops where its keel first touches: GROUND_MIN x keel .. keel deep) -- not on a beach a few cm under the sea (2026-11-08
                // first try: every berg came to rest in 0-1 m of water)
                if (fit == 2 && (dep0 >= keel || dep0 >= GROUND_MIN * keel)) { if (dep0 < keel) b.Grounded = true; return true; }
            }
            b.Yaw += (rnd.NextDouble() - 0.5) * 3.0;   // the heading wanders (GAME CHOICE: ~90 deg in 5 days, no currents yet)
            var e = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(b.Dir)); var n2 = Vector3D.Cross(b.Dir, e);
            var nd = Vector3D.Normalize(b.Dir + (e * Math.Cos(b.Yaw) + n2 * Math.Sin(b.Yaw)) * (stepM / G.R));
            int nc = G.CellOf(nd);
            if (P.Kind[nc] != 1 || !cold[nc]) { b.Yaw += Math.PI * (0.5 + rnd.NextDouble()); continue; }   // land or warm water ahead: turn (no melting)
            b.Dir = nd;
        }
        return false;
    }

    /// <summary>The berg's footprint radius, m: half its class's greatest length (a giant: half GiantBerg.cs's 9 km) + 20 m clear water.</summary>
    public static double FootR(Berg b) { return (b.Giant ? 4500 : LMaxC[(int)b.Class] / 2) + 20; }
    public static long FitCalls;
    public static int EXTRA_STEPS = 60;
    public static double GROUND_MIN = 0.6;
    /// <summary>2: the centre and 8 points round it at rad are all under the sea in the real ground (CosmosPlanet.Surface, 1 m voxels:
    /// the shore the game meshes); 1: some point is dry or in a lake; 0: the centre is. depth: the sea's depth at the centre, m.</summary>
    public static int Fits(CosmosPlanet P, Vector3D d, double rad, out double depth)
    {
        FitCalls++; double w; int k; depth = 0;
        double h = P.Surface(d, 1, out w, out k); if (h >= 0 || k != 1) return 0;   // kind 1: the sea (Surface: 2 lake, 3 dry basin, 4 river)
        depth = -h;
        var e = Vector3D.Normalize(Vector3D.CalculatePerpendicularVector(d)); var n2 = Vector3D.Cross(d, e); double a = rad / P.G.R;
        for (int q = 0; q < 8; q++)
        {
            double t = q * Math.PI / 4; var dq = Vector3D.Normalize(d + (e * Math.Cos(t) + n2 * Math.Sin(t)) * a);
            double hq = P.Surface(dq, 1, out w, out k); if (hq >= -1 || k != 1) return 1;
        }
        return 2;
    }

    static Berg NewBerg(PlanGrid G, int c, Random rnd, bool giant)
    {
        var b = new Berg { Dir = G.Dir[c], Yaw = rnd.NextDouble() * 2 * Math.PI, Source = c, Giant = giant, Seed = rnd.Next() };
        if (giant) { b.Class = Size.VeryLarge; b.Shape = Shape.Tabular; return b; }
        // the class from the area law (Tournadre et al. 2016) -- inverse transform of the Pareto law on the area, area ~ 0.7 L^2
        double a0 = L_START_MIN * L_START_MIN * 0.7, a1 = L_START_MAX * L_START_MAX * 0.7, k = 1 - SIZE_SLOPE, u = rnd.NextDouble();
        double l = Math.Sqrt(Math.Pow(Math.Pow(a0, k) + u * (Math.Pow(a1, k) - Math.Pow(a0, k)), 1 / k) / 0.7); b.Class = ClassOf(l);
        // the shape from the ship observations (Romanov et al. 2012); weathered split Blocky / Drydock
        double v = rnd.NextDouble() * 100;
        b.Shape = v < 22.6 ? Shape.Tabular : v < 28.2 ? Shape.Wedge : v < 31.4 ? Shape.Pinnacle : v < 33.1 ? Shape.Domed : v < 66.55 ? Shape.Blocky : Shape.Drydock;
        if (b.Class == Size.Growler) b.Shape = Shape.Domed;   // the generator forces growlers to Domed
        return b;
    }
}

// --icebergs <seed> <out.png>: the placement on the whole planet (equirectangular), from the code above
static class IcebergMap
{
    public static int Run(int seed, string outPng)
    {
        var P = CosmosPlanet.Make(120, seed); var sw = System.Diagnostics.Stopwatch.StartNew(); var r = CosmosIcebergs.Plan(P, seed);
        Console.WriteLine("ICEBERGS seed " + seed + " (" + sw.ElapsedMilliseconds + " ms): " + r.Note);
        int onLand = 0; foreach (var b in r.Bergs) { double dd; if (CosmosIcebergs.Fits(P, b.Dir, CosmosIcebergs.FootR(b), out dd) != 2) onLand++; }
        Console.WriteLine("  FOOTPRINT CHECK: " + onLand + " of " + r.Bergs.Count + " bergs touch land or a lake in the real ground (Surface; must be 0); " + CosmosIcebergs.FitCalls + " footprint tests");
        var byClass = new int[6]; foreach (var b in r.Bergs) byClass[(int)b.Class]++;
        Console.WriteLine("  by class growler/bergy bit/small/medium/large/very large: " + string.Join("/", byClass));
        var byShape = new int[6]; foreach (var b in r.Bergs) byShape[(int)b.Shape]++; Console.WriteLine("  by shape tabular/domed/pinnacle/wedge/drydock/blocky: " + string.Join("/", byShape));
        int W = 1024, H = 512; var img = new byte[W * H * 3];
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
        {
            double lat = (0.5 - (y + 0.5) / H) * Math.PI, lon = ((x + 0.5) / W * 2 - 1) * Math.PI;
            var d = new Vector3D(Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), -Math.Cos(lat) * Math.Cos(lon)); int c = P.G.CellOf(d); int o = (y * W + x) * 3;
            if (P.Kind[c] == 1) { double t = MathHelper.Clamp((r.SeaMeanC[c] + 2) / 30, 0, 1); img[o] = (byte)(20 + 60 * t); img[o + 1] = (byte)(50 + 60 * t); img[o + 2] = (byte)(120 + 40 * t); if (r.Shelf[c]) { img[o] = 255; img[o + 1] = 120; img[o + 2] = 0; } else if (r.Calving[c]) { img[o] = 230; img[o + 1] = 40; img[o + 2] = 40; } }
            else { double h = MathHelper.Clamp(P.H[c] / 2500, 0, 1); byte g = (byte)(90 + 110 * h); img[o] = g; img[o + 1] = g; img[o + 2] = g; }
        }
        foreach (var b in r.Bergs)
        {
            var d = b.Dir; double lat = Math.Asin(MathHelper.Clamp(d.Y, -1, 1)), lon = Math.Atan2(d.X, -d.Z); int x = (int)((lon / Math.PI + 1) / 2 * W), y = (int)((0.5 - lat / Math.PI) * H);
            int rad = b.Giant ? 3 : b.Class >= CosmosIcebergs.Size.Large ? 1 : 0; if (b.Grounded) rad = Math.Max(rad, 1);
            for (int dy = -rad; dy <= rad; dy++) for (int dx = -rad; dx <= rad; dx++) { int xx = (x + dx + W) % W, yy = Math.Max(0, Math.Min(H - 1, y + dy)); int o = (yy * W + xx) * 3; img[o] = 255; img[o + 1] = 255; img[o + 2] = 255; }
        }
        System.IO.File.WriteAllBytes(outPng + ".rgb", img);
        return 0;
    }
}
