// PlanClimate.cs (2026-11-07). HOPELESS COSMOS PLANET GENERATOR, STEP 2: CLIMATE on the plan grid. Game-free.
// Every formula is a published one (the same sources Hopeless Waters' climate cites); GAME CHOICE marks what is ours.
//   TEMPERATURE  annual mean T = T0 + T2 P2(sin lat), T2 = -28.0 C, T0 = 14.97 C (North et al. 1981, Rev. Geophys. 19), minus 6.5 K/km over
//                the sea (ICAO standard atmosphere). Warmest month = mean + 12 C x |sin lat| (North 1981 seasonal amplitude 8-16 C).
//   WIND         the general circulation's surface winds: trade easterlies 0-30 deg, westerlies 30-60, polar easterlies 60-90 (the three-cell
//                model; e.g. Hartmann, Global Physical Climatology, ch. 6).
//   RAIN         the zonal mean (GPCP: 2.1 m/yr at the equator, 0.65 at 25 deg, 1.1 at 45-50, 0.15 at the poles) times the MOISTURE the
//                wind still carries here: it starts at 1 over the sea, and on the way in it is (a) rained out with distance over land and
//                (b) wrung out by every metre the air is lifted (orographic rain: the windward side gets it, the lee is dry -- a rain shadow).
//                GAME CHOICE, the two lengths, CALIBRATED (2026-11-07, seed 1) so the land's mean rain and runoff match Earth's: land decay
//                e-fold LAND_DECAY = 30 % of the circumference, lift e-fold 3,500 m. With the land's recycling (below): land rain 0.83 m/yr
//                (Earth ~0.8), runoff 0.20 (Earth ~0.3). Before recycling was added the same values gave 0.81 / 0.26 but rain only in strips.
//                The windward side gets the rain the lift wrings out.
//   EVAPORATION  Hargreaves reference ET (FAO-56 eq. 52) with the top-of-atmosphere radiation (FAO-56 eqs. 21-25) and a 12 C day range
//                (GAME CHOICE, a mid-latitude typical value).
//   RUNOFF       P x (1 - E/P), E/P from Fu's form of Budyko's curve, w = 2.6 (Zhang et al. 2004).
// CHECKS (the run prints them): land mean rain against Earth's ~0.8 m/yr over land (Trenberth et al. 2007: 113,000 km3 on ~1.5e8 km2);
// land mean runoff against ~0.3 m/yr (Oki & Kanae 2006: ~40,000 km3 off ~1.3e8 km2 of ice-free land); the biome shares through Hopeless
// Biosphere's own Whittaker table.
using System; using System.Linq; using VRageMath;

sealed class PlanClimate
{
    public float[] MeanC, WarmC, RainM, PetM, RunoffM, Moist;
    public const double RECYCLE = 0.40, T0 = 14.97, T2 = -28.0, LAPSE = 0.0065, SEASON = 12, DAY_RANGE = 12, FU_W = 2.6;
    public static double LAND_DECAY = Env("COSMOS_LAND_DECAY", 0.3), LIFT_EFOLD = Env("COSMOS_LIFT_EFOLD", 3500);
    public static double EnvD(string n, double d) { return Env(n, d); }
    static double Env(string n, double d) { var v = Environment.GetEnvironmentVariable(n); double x; return v != null && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x) ? x : d; }

    public static double ZonalPrecipM(double latDeg)
    {
        double a = Math.Abs(latDeg);
        double[] L = { 0, 10, 20, 25, 30, 40, 47, 55, 65, 75, 90 };
        double[] P = { 2.10, 1.75, 0.95, 0.65, 0.70, 0.95, 1.10, 0.95, 0.55, 0.25, 0.15 };
        for (int i = 1; i < L.Length; i++) if (a <= L[i]) { double t = (a - L[i - 1]) / (L[i] - L[i - 1]); return P[i - 1] + t * (P[i] - P[i - 1]); }
        return P[P.Length - 1];
    }
    static double Ra(double latRad, int day)
    {
        double dr = 1 + 0.033 * Math.Cos(2 * Math.PI * day / 365), dec = 0.409 * Math.Sin(2 * Math.PI * day / 365 - 1.39);
        double x = -Math.Tan(latRad) * Math.Tan(dec), ws = x >= 1 ? 0 : x <= -1 ? Math.PI : Math.Acos(x);
        return Math.Max(0, 24 * 60 / Math.PI * 0.0820 * dr * (ws * Math.Sin(latRad) * Math.Sin(dec) + Math.Cos(latRad) * Math.Cos(dec) * Math.Sin(ws)));
    }
    static double RaYear(double latRad) { double s = 0; for (int m = 0; m < 12; m++) s += Ra(latRad, 15 + 30 * m); return s / 12; }
    static double HargreavesM(double tC, double raMJ) { if (tC <= -17.8) return 0; return Math.Max(0, 0.0023 * (tC + 17.8) * Math.Sqrt(DAY_RANGE) * raMJ * 0.408) * 365.25 / 1000; }
    static double FuEvapShare(double pet, double p) { if (p <= 0) return 1; double phi = Math.Max(0, pet) / p; return Math.Max(0, Math.Min(1, 1 + phi - Math.Pow(1 + Math.Pow(phi, FU_W), 1 / FU_W))); }

    /// <summary>The surface wind's direction (unit, tangent) at a place: east or west by latitude band (the planet's axis is +Y, east = +Y x d).</summary>
    public static Vector3D Wind(Vector3D d)
    {
        double lat = Math.Abs(MathHelper.ToDegrees(Math.Asin(MathHelper.Clamp(d.Y, -1, 1))));
        var east = Vector3D.Cross(Vector3D.Up, d); if (east.LengthSquared() < 1e-12) return Vector3D.Zero; east.Normalize();
        return lat < 30 || lat >= 60 ? -east : east;                   // easterlies blow TOWARD the west
    }

    public static PlanClimate Build(PlanetPlan.Result r)
    {
        var G = r.G; int C = G.Count; var k = new PlanClimate { MeanC = new float[C], WarmC = new float[C], RainM = new float[C], PetM = new float[C], RunoffM = new float[C], Moist = new float[C] };
        double step = Math.PI / 2 / G.N * G.R, decay = LAND_DECAY * 2 * Math.PI * G.R, maxTrace = 3 * decay;
        System.Threading.Tasks.Parallel.For(0, C, c =>
        {
            var d = G.Dir[c]; double sinLat = d.Y, lat = MathHelper.ToDegrees(Math.Asin(MathHelper.Clamp(sinLat, -1, 1)));
            double h = Math.Max(0, r.Elev[c]);
            double mean = T0 + T2 * 0.5 * (3 * sinLat * sinLat - 1) - LAPSE * h;
            k.MeanC[c] = (float)mean; k.WarmC[c] = (float)(mean + SEASON * Math.Abs(sinLat));
            // moisture: walk UPWIND until the sea (or the trace limit), then come back downwind adding land distance and lift
            double moist = 1, landRun = 0, liftWind = 0;
            if (r.Elev[c] >= 0)
            {
                var p = d; double prevH = h; var path = new System.Collections.Generic.List<double>();
                double travelled = 0; bool sea = false;
                while (travelled < maxTrace)
                {
                    var w = Wind(p); if (w.LengthSquared() < 0.5) break;
                    var q = Vector3D.Normalize(p * Math.Cos(step / G.R) - w * Math.Sin(step / G.R));   // one cell upwind
                    int cq = G.CellOf(q); double hq = r.Elev[cq]; travelled += step;
                    if (hq < 0) { sea = true; break; }
                    path.Add(hq); p = q;
                }
                // downwind from the coast (or the trace's far end) to here: each cell rains out by distance, each rise wrings out by lift
                double prev = sea ? 0 : (path.Count > 0 ? path[path.Count - 1] : h);
                for (int i = path.Count - 1; i >= -1; i--)
                {
                    double hh = i >= 0 ? path[i] : h; landRun += step;
                    double rise = Math.Max(0, hh - prev); liftWind = rise; moist *= Math.Exp(-step / decay) * Math.Exp(-rise / LIFT_EFOLD); prev = hh;
                }
                if (!sea) moist *= Math.Exp(-maxTrace / decay);          // no sea upwind within the trace: as dry as the trace's far end
            }
            k.Moist[c] = (float)moist;
            double zon = ZonalPrecipM(lat);
            // RECYCLING: ~40 % of the rain on land is water the land itself evaporated (van der Ent et al. 2010, Water Resour. Res. 46), so the
            // interior never dries to the advected moisture alone. (2026-11-07: without it, and with a windward boost of 1 % per metre of
            // rise, the rain fell in thin strips on the windward coasts and the interiors were desert.)
            double rain = r.Elev[c] < 0 ? zon : zon * (RECYCLE + (1 - RECYCLE) * moist);
            k.RainM[c] = (float)rain;
            double pet = HargreavesM(mean, RaYear(Math.Abs(MathHelper.ToRadians(lat))));
            k.PetM[c] = (float)pet;
            k.RunoffM[c] = r.Elev[c] < 0 ? 0f : (float)(rain * (1 - FuEvapShare(pet, rain)));
        });
        return k;
    }
}
