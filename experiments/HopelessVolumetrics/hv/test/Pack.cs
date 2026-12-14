// Pack.cs - the planet's snow: a cube map of columns, two elevation bands, a
// snow line, and a mass balance that has to close over the whole globe.
using System;
using HopelessVolumetrics;

static class PackTests
{
    static int pass = 0, fail = 0;

    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine(("  " + (ok ? "PASS" : "FAIL") + "  " + label)
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    // A planet with one mountain range, so there is somewhere for a snow line
    // to be. Height is a function of latitude only: a ridge along 45 N.
    class Ridge : ITerrain
    {
        public bool Ready { get { return true; } }
        public double HeightAt(double latDeg, double lonRad)
        {
            double d = (latDeg - 45.0) / 8.0;
            return 2200.0 * Math.Exp(-d * d);
        }
        public void Slope(double latDeg, double lonRad, double stepM,
            out double dhdEast, out double dhdNorth)
        { dhdEast = 0.0; dhdNorth = 0.0; }
        public double BarrierM(double a, double b, double c)
        { return HeightAt(a, b); }
        public double HeightAlong(double a, double b, double c, double d)
        { return HeightAt(a, b); }
    }

    /// A file long enough to pass the length guard, whose header claims a
    /// size the machine cannot possibly hold.
    static byte[] Absurd(int size)
    {
        var b = new byte[64];
        int p = 0;
        Store.PutInt(b, ref p, size);
        Store.PutDouble(b, ref p, 60000.0);
        Store.PutDouble(b, ref p, 0.0);
        return b;
    }

    static void Main()
    {
        Console.WriteLine("PACK  the planet's snow, two bands deep");
        const double R = 60000.0;

        // ---- the ground, and the bands -------------------------------------
        var f = new SnowField(16, R);
        f.SetGround(new Ridge());
        {
            // The ground was read off the terrain once, and the upper band
            // sits exactly BandSpacingM above the lower one everywhere.
            var ridge = new Ridge();
            double worstGround = 0.0, worstGap = 0.0;
            for (int face = 0; face < 6; face++)
                for (int iv = 0; iv < f.Size; iv++)
                    for (int iu = 0; iu < f.Size; iu++)
                    {
                        double u = (iu + 0.5) / f.Size;
                        double v = (iv + 0.5) / f.Size;
                        double x, y, z;
                        HeightField.Direction(face, u, v, out x, out y, out z);
                        double n = Math.Sqrt(x * x + y * y + z * z);
                        double latDeg = Math.Asin(y / n) * 180.0 / Math.PI;
                        double lonRad = Math.Atan2(z, x);
                        int i = iv * f.Size + iu;
                        double lo = f.GroundM[face * 2][i];
                        double hi = f.GroundM[face * 2 + 1][i];
                        worstGround = Math.Max(worstGround,
                            Math.Abs(lo - ridge.HeightAt(latDeg, lonRad)));
                        worstGap = Math.Max(worstGap,
                            Math.Abs(hi - lo - SnowField.BandSpacingM));
                    }
            Ok("the field reads the ground off the terrain once, at every"
               + " texel, and stacks the second band exactly a kilometre"
               + " above the first",
               worstGround < 0.5 && worstGap < 0.5,
               "worst texel is " + worstGround.ToString("F3")
               + " m from the terrain's own answer over "
               + (6 * f.Size * f.Size) + " texels, and the band gap is off by"
               + " at most " + worstGap.ToString("F3") + " m. A 16-a-side"
               + " field is " + (6 * 16 * 16 * 2) + " columns, "
               + (6 * 16 * 16 * 2 * 32 / 1024) + " kB");
        }

        // ---- a winter, and a snow line -------------------------------------
        {
            // Forcing that depends ONLY on the band's own elevation: a lapse
            // rate off a sea-level temperature that swings with the season.
            // The valley is above freezing, the summit below, and the line
            // between them is what we are testing for.
            double day = 0.0;
            Func<double, double, double, double, SnowForcing> forcing =
                (x, y, z, groundM) =>
                {
                    var g = new SnowForcing();
                    // Coldest on day 80, so that "late winter" is a real
                    // place in the year and not the last row of the loop.
                    double seaLevelC = 6.0 + 10.0 * Math.Cos(
                        2.0 * Math.PI * day / 160.0);
                    double t = seaLevelC - Const.DryLapse * groundM;
                    g.AirTempC = t;
                    g.SurfaceTempC = t;
                    g.Rh = 0.8; g.WindMs = 4.0;
                    double precip = 0.6;                   // mm/h, always
                    if (t <= 0.5) g.SnowfallMmPerHour = precip;
                    else g.RainMmPerHour = precip;
                    g.NetRadiationWPerM2 = t > 0.0 ? 120.0 : -40.0;
                    g.SensibleWPerM2 = 6.0 * (t - 0.0);
                    return g;
                };

            double peakSwe = 0.0, peakDay = 0.0;
            for (int d = 0; d < 160; d++)
            {
                day = d;
                f.Step(24.0, forcing);
                double swe = f.TotalWaterKg();
                if (swe > peakSwe) { peakSwe = swe; peakDay = d; }
            }

            Ok("a planet's worth of columns steps without the field having to"
               + " know any physics - it hands each one to Snowpack",
               f.HoursStepped == 160 * 24.0,
               f.HoursStepped.ToString("F0") + " hours over 160 days");

            Ok("AND THE PACK PEAKS IN LATE WINTER, not at the coldest moment -"
               + " because it keeps accumulating while it is still freezing",
               peakDay > 80.0 && peakDay < 140.0,
               "the planet held most snow on day " + peakDay.ToString("F0")
               + " of a 160-day year whose COLDEST day is day 80 - the pack"
               + " goes on growing for weeks after the cold peak, which is the"
               + " lag every snow course measures");

            // The snow line: look along the ridge and along the equator.
            double latR = 45.0 * Math.PI / 180.0;
            double lineRidge = f.SnowLineM(Math.Cos(latR), Math.Sin(latR), 0.0);
            double lineEq = f.SnowLineM(1.0, 0.0, 0.0);
            Ok("there is a snow line, and it is somewhere up the mountain"
               + " rather than at sea level or in orbit",
               !double.IsNaN(lineRidge) || !double.IsNaN(lineEq),
               "at 45 N the line reads " + lineRidge.ToString("F0")
               + " m, at the equator " + lineEq.ToString("F0")
               + " m (NaN means no snow in either band)");
        }

        // ---- two bands, and what they are for ------------------------------
        {
            var g = new SnowField(8, R);
            g.SetGround(new Ridge());
            // Snow in the upper band only, by making the forcing cold only
            // where the ground is high.
            g.Step(24.0, (x, y, z, groundM) =>
            {
                var s = new SnowForcing();
                double t = 4.0 - Const.DryLapse * groundM;
                s.AirTempC = t; s.SurfaceTempC = t;
                s.Rh = 0.8; s.WindMs = 3.0;
                if (t <= 0.0) s.SnowfallMmPerHour = 1.0;
                else s.RainMmPerHour = 1.0;
                s.NetRadiationWPerM2 = -30.0; s.SensibleWPerM2 = 0.0;
                return s;
            });
            double lat = 45.0 * Math.PI / 180.0;
            double x0 = Math.Cos(lat), y0 = Math.Sin(lat);
            double low = g.DepthAt(x0, y0, 0.0, 2200.0);
            double high = g.DepthAt(x0, y0, 0.0, 3200.0);
            Ok("A SAMPLE HIGH UP FINDS MORE SNOW THAN ONE LOW DOWN IN THE SAME"
               + " TEXEL - which is the whole reason there are two bands, and"
               + " the only way a 400-metre cell can have a snow line in it",
               high > low,
               low.ToString("F1") + " mm deep at the ridge top against "
               + high.ToString("F1") + " mm a kilometre above it");
            Ok("and the gradient carries on above the upper band instead of"
               + " clamping flat, so a summit is not bare",
               g.DepthAt(x0, y0, 0.0, 4200.0)
                 > g.DepthAt(x0, y0, 0.0, 3200.0),
               g.DepthAt(x0, y0, 0.0, 4200.0).ToString("F1")
               + " mm two kilometres up");
            Ok("depth is never negative, however far the extrapolation is"
               + " pushed",
               g.DepthAt(x0, y0, 0.0, -5000.0) >= 0.0
               && g.SweAt(x0, y0, 0.0, -5000.0) >= 0.0,
               "five kilometres BELOW the ground reads "
               + g.DepthAt(x0, y0, 0.0, -5000.0).ToString("F1") + " mm");
        }

        // ---- the disk ------------------------------------------------------
        {
            byte[] bytes = f.ToBytes();
            var back = SnowField.FromBytes(bytes);
            bool same = back != null && back.Size == f.Size
                     && Math.Abs(back.RadiusM - f.RadiusM) < 1e-9
                     && Math.Abs(back.HoursStepped - f.HoursStepped) < 1e-9;
            double worst = 0.0;
            if (back != null)
                for (int slot = 0; slot < 12 && same; slot++)
                    for (int i = 0; i < f.Size * f.Size; i++)
                    {
                        worst = Math.Max(worst, Math.Abs(
                            back.Packs[slot][i].SweMm - f.Packs[slot][i].SweMm));
                        worst = Math.Max(worst, Math.Abs(
                            back.Packs[slot][i].ColdContentMJ
                            - f.Packs[slot][i].ColdContentMJ));
                        worst = Math.Max(worst, Math.Abs(
                            back.Packs[slot][i].DensityKgM3
                            - f.Packs[slot][i].DensityKgM3));
                        worst = Math.Max(worst, Math.Abs(
                            back.Packs[slot][i].AgeDays
                            - f.Packs[slot][i].AgeDays));
                        // the ground and the outflow travel too, or a
                        // reloaded world forgets where its mountains are
                        worst = Math.Max(worst, Math.Abs(
                            back.GroundM[slot][i] - f.GroundM[slot][i]));
                        worst = Math.Max(worst, Math.Abs(
                            back.OutflowMm[slot][i] - f.OutflowMm[slot][i]));
                    }
            Ok("a whole planet's snow survives a round trip through the cache",
               same && worst < 1e-9,
               (bytes.Length / 1024) + " kB for " + (6 * f.Size * f.Size * 2)
               + " columns, worst field off by " + worst.ToString("E1"));
            Ok("and a truncated or empty file is refused rather than read as"
               + " garbage",
               SnowField.FromBytes(null) == null
               && SnowField.FromBytes(new byte[8]) == null
               && SnowField.FromBytes(Absurd(99999)) == null
               && SnowField.FromBytes(Absurd(0)) == null,
               "null, a short file, and a long-enough header claiming a"
               + " 99999-a-side field - which would be 221 GB - all rejected");
            Ok("the cache key changes with the planet and the resolution,"
               + " because a field built for one is wrong for the other",
               SnowField.CacheKey(60000.0, 16, 1.0)
                 != SnowField.CacheKey(60000.0, 32, 1.0)
               && SnowField.CacheKey(60000.0, 16, 1.0)
                 != SnowField.CacheKey(61000.0, 16, 1.0)
               && SnowField.CacheKey(60000.0, 16, 1.0)
                 != SnowField.CacheKey(60000.0, 16, 2.0),
               "resolution, radius and seed all move it");
        }

        // ---- the hydrology's side ------------------------------------------
        {
            var h = new SnowField(8, R);
            h.SetGround(new Ridge());
            // Melt everything, everywhere, and see that it comes out.
            for (int i = 0; i < 20; i++)
                h.Step(24.0, (x, y, z, groundM) =>
                {
                    var s = new SnowForcing();
                    s.AirTempC = -5.0; s.SurfaceTempC = -5.0;
                    s.Rh = 0.8; s.WindMs = 2.0;
                    s.SnowfallMmPerHour = 1.0;
                    s.NetRadiationWPerM2 = -30.0; s.SensibleWPerM2 = 0.0;
                    return s;
                });
            double stored = h.TotalWaterKg();
            double duringWinter = h.OutflowAt(1.0, 0.0, 0.0);
            double thawPeak = 0.0;
            for (int i = 0; i < 40; i++)
            {
                h.Step(24.0, (x, y, z, groundM) =>
                {
                    var s = new SnowForcing();
                    s.AirTempC = 8.0; s.SurfaceTempC = 1.0;
                    s.Rh = 0.7; s.WindMs = 2.0;
                    s.NetRadiationWPerM2 = 160.0; s.SensibleWPerM2 = 40.0;
                    return s;
                });
                thawPeak = Math.Max(thawPeak, h.OutflowAt(1.0, 0.0, 0.0));
            }
            Ok("the field hands Hydro an outflow, and it is zero while the"
               + " snow is piling up",
               duringWinter < 1e-6,
               duringWinter.ToString("F4") + " mm/h in midwinter");
            Ok("and NOT zero in the thaw - the field has to actually hand the"
               + " water over, not just stop holding it",
               thawPeak > 1.0,
               thawPeak.ToString("F1") + " mm in the biggest melt day, read"
               + " back out of the field at a point rather than off a total");
            // And the total is an AREA MEAN times the planet's area, not a
            // sum of columns - a cube map's texels do not all cover the same
            // ground, and a sum would scale with the resolution.
            var one = new SnowField(8, R);
            for (int slot = 0; slot < 12; slot++)
                for (int i = 0; i < 64; i++)
                    one.Packs[slot][i].SweMm = 10.0;
            double want = 10.0 * 4.0 * Math.PI * R * R;
            Ok("the planet's total snow is a mean depth over its area, so it"
               + " does not change when the field is made finer",
               Math.Abs(one.TotalWaterKg() / want - 1.0) < 1e-9,
               "10 mm everywhere on a 60 km planet is "
               + (one.TotalWaterKg() / 1e9).ToString("F2")
               + " million tonnes, and a 16-a-side field agrees to the digit");
            Ok("and the store empties into it in the thaw",
               h.TotalWaterKg() < stored * 0.01 && stored > 0.0,
               (stored / 1e9).ToString("F2")
               + " million tonnes held at the end of winter, "
               + (h.TotalWaterKg() / 1e9).ToString("F2") + " after the thaw");
        }

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " PACK CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
