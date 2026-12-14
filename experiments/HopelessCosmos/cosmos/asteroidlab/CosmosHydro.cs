// CosmosHydro.cs (2026-11-07). HOPELESS COSMOS: Hopeless Hydro's rivers on a Cosmos planet, placed by the planet that made them.
// Game-free; compiled into AsteroidLab's WaterScene (offline, with Waters' own Source type) and into the plugin (in game, through reflection
// on Hydro's plan: a Harmony postfix on HydrationPlan.Make).
//
// Hydro places a river's water by GUESSING where the river is: each spring and inflow moved to the lowest ground within 190 m (SnapM), the
// channel prefilled by walking the steepest ground down from there. On Keen's planets that is all it can do. On ours the river's course is
// known exactly (CosmosPlanet: every channel's line, width, level and flow), and the guess goes wrong: WaterScene, seed 1 region 11
// (2026-11-07), the inflows snapped onto a river's 150 m floodplain -- flat at bank height, as real floodplains are -- and the prefill walked
// straight down it, a wide sheet ~60 m beside the real channel. So for a Cosmos planet:
//   1. every spring, inflow and exit of Hydro's is moved onto the nearest point of our channels (within MOVE_MAX);
//   2. Hydro's walked prefill is replaced by the channel itself: every column in the cut, filled to the river's own surface;
//   3. LEVEL sources -- Hydro's own "/hydro level" mechanism, the depth's tuning point -- every HOLD_STEP along each channel, the target the
//      river's planned surface (bed + its depth), so Hydro holds the river at its depth (overlord: "the depth is something I mentioned
//      specifically").
using System; using System.Collections.Generic; using VRageMath;

static class CosmosHydro
{
    public const double HOLD_STEP = 20, MOVE_MAX = 250, PREFILL_STEP = 1.0;

    /// <summary>A source as Hydro's Source holds it (Kind, I, J, Radius, Rate, Target; Cols/Fill for a "hyd channel").</summary>
    public sealed class Spec { public string Kind; public double I, J, Radius, Rate, Target = double.NaN; public int[] Cols; public float[] Fill; }

    /// <summary>The region's river sources for a Cosmos planet. toGrid: a world-scale point (direction x radius from the centre) to the region's
    /// grid (x, y and the height over the region's reference, as Region.ToGrid); bedAt: a column's ground height over the reference;
    /// hydro: Hydro's own sources as specs (they are moved). Returns: the moved sources, our prefill and our level sources; note: what was done.</summary>
    public static List<Spec> Place(CosmosPlanet P, Vector3D centre, int N, double Dx, Func<Vector3D, double[]> toGrid, Func<int, double> bedAt, List<Spec> hydro, out string note)
    {
        var pts = P.RiverPoints(centre, N * Dx / 2 + 100, PREFILL_STEP); var o = new List<Spec>();
        // the channel's points on the grid: x, y, surface (over the reference), half width, flow
        var gp = new List<double[]>();
        // 2026-11-09: not where the channel runs on under Water's sea or lake (its point's own surface at or under that body's level): Hydro's
        // mouth zone holds the river at the body's level there (MEASURED in the Lab, seed 1 mouth 0: our level sources held the drowned channel's
        // river 1.4 m under the sea, drawn under Water's sea)
        int under = 0;
        foreach (var rp in pts)
        {
            double w; int kd; P.Surface(rp.Dir, 2, out w, out kd);
            if ((kd == 1 || kd == 2) && !double.IsNaN(w) && rp.Level <= w + 0.05) { under++; continue; }
            var g = toGrid(rp.Dir * (P.R + rp.Level)); if (g == null) continue; gp.Add(new[] { g[0], g[1], g[2], Math.Max(Dx, rp.Width / 2), rp.Q });
        }
        // 1. Hydro's springs, inflows and exits onto our channels
        int moved = 0, kept = 0; double movedM = 0;
        foreach (var s in hydro)
        {
            if (s.Kind == "hyd channel") continue;
            if (s.Kind == "hyd spring" || s.Kind == "hyd inflow" || s.Kind == "hyd exit")
            {
                double best = double.MaxValue; double[] bp = null;
                foreach (var p in gp) { double d2 = (p[0] - s.I) * (p[0] - s.I) + (p[1] - s.J) * (p[1] - s.J); if (d2 < best) { best = d2; bp = p; } }
                double dm = Math.Sqrt(best) * Dx;
                if (bp != null && dm <= MOVE_MAX && bp[0] >= 0 && bp[1] >= 0 && bp[0] < N && bp[1] < N)
                {
                    movedM += dm; moved++; s.I = bp[0]; s.J = bp[1];
                    if (s.Kind == "hyd inflow") s.Target = bp[2];                          // an inflow holds the river's own surface where it enters
                }
                else kept++;
            }
            o.Add(s);
        }
        // 2. the prefill: every column within the half width of a channel point, filled to that point's surface
        var fill = new Dictionary<int, float>();
        foreach (var p in gp)
        {
            if (p[0] < -p[3] / Dx || p[1] < -p[3] / Dx || p[0] > N + p[3] / Dx || p[1] > N + p[3] / Dx) continue;
            int r = (int)Math.Ceiling(p[3] / Dx);
            for (int dj = -r; dj <= r; dj++) for (int di = -r; di <= r; di++)
            {
                int i = (int)Math.Floor(p[0]) + di, j = (int)Math.Floor(p[1]) + dj; if (i < 0 || j < 0 || i >= N || j >= N) continue;
                double dx = (i + 0.5 - p[0]) * Dx, dy = (j + 0.5 - p[1]) * Dx; if (dx * dx + dy * dy > p[3] * p[3]) continue;
                int c = i + N * j; double d = p[2] - bedAt(c); if (d <= 0.005) continue; float was; if (!fill.TryGetValue(c, out was) || d > was) fill[c] = (float)d;
            }
        }
        var cols = new int[fill.Count]; var fl = new float[fill.Count]; int k = 0; double m3 = 0; foreach (var kv in fill) { cols[k] = kv.Key; fl[k] = kv.Value; m3 += kv.Value * Dx * Dx; k++; }
        o.Add(new Spec { Kind = "hyd channel", Cols = cols, Fill = fl });
        // 3. the level sources along the channels
        int held = 0; double since = HOLD_STEP;
        for (int q = 0; q < gp.Count; q++)
        {
            var p = gp[q]; since += PREFILL_STEP; if (since < HOLD_STEP) continue; since = 0;
            if (p[0] < 0 || p[1] < 0 || p[0] >= N || p[1] >= N) continue;
            o.Add(new Spec { Kind = "hyd level", I = p[0], J = p[1], Radius = p[3], Rate = Math.Max(1, 2 * p[4]), Target = p[2] }); held++;
        }
        note = "Cosmos river placement: " + moved + " of Hydro's springs/inflows/exits moved onto our channels (" + (moved > 0 ? (movedM / moved).ToString("0") : "0") + " m on average; " + kept + " too far, kept), its walked prefill replaced by our channels (" + cols.Length + " columns, " + m3.ToString("0") + " m3), " + held + " level sources every " + HOLD_STEP + " m holding the rivers at their depth; " + under + " channel points under Water's sea or lakes left to Hydro's mouth zones";
        return o;
    }
}
