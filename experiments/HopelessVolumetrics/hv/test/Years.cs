// Years.cs - the calendar, the seasons, the 50-year loop, the cached
// climatology and the forecast that reads them.
using System;
using System.Collections.Generic;
using HopelessVolumetrics;

static class YearTests
{
    static int pass = 0, fail = 0;

    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine(("  " + (ok ? "PASS" : "FAIL") + "  " + label)
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    const double R = 60000.0;
    const double DayLen = 7200.0;
    const double Y = 365.0;
    const double Tilt = 23.44;

    static void Main()
    {
        Console.WriteLine("YEARS  the calendar, the seasons and the loop");

        // ---- the calendar ------------------------------------------------
        var dupes = new HashSet<string>();
        int dup = 0;
        var monthDays = new int[13];
        for (int d = 0; d < (int)Y; d++)
        {
            var x = Calendar.At(d + 0.4, 0.4, 45.0, Y, Tilt);
            if (!dupes.Add(Calendar.ShortDate(x))) dup++;
            monthDays[x.Month]++;
        }
        // AND THE FRACTIONAL CASE, which is how the fault actually appeared:
        // 195.58 and 196.00 are different days and must not carry the same
        // label. Sweeping whole days alone misses it, as a break test showed.
        int fracDup = 0; string fracSample = "";
        for (double d = 0.0; d < Y - 1.0; d += 1.0)
            for (double f = 0.0; f < 0.99; f += 0.17)
            {
                var a = Calendar.At(d + f, 0.0, 45.0, Y, Tilt);
                var b = Calendar.At(d + 1.0 + f, 0.0, 45.0, Y, Tilt);
                if (Calendar.ShortDate(a) == Calendar.ShortDate(b))
                {
                    fracDup++;
                    if (fracSample.Length == 0)
                        fracSample = "day " + (d + f).ToString("F2") + " and "
                            + (d + 1.0 + f).ToString("F2") + " both \""
                            + Calendar.ShortDate(a) + "\"";
                }
            }
        Ok("every day of the year gets its OWN date", dup == 0,
           dupes.Count + " distinct labels for " + (int)Y + " days; two days"
           + " once shared one, because the month length is not an integer and"
           + " the label was taken from a fractional day");
        Ok("and two consecutive days never share one, whatever the hour",
           fracDup == 0,
           fracDup == 0 ? "checked at six times of day through the year"
                        : fracSample);
        int sum = 0; bool lens = true;
        for (int m = 1; m <= 12; m++)
        { sum += monthDays[m];
          if (monthDays[m] < 28 || monthDays[m] > 32) lens = false; }
        Ok("the months are 28 to 32 days and add up to the year",
           lens && sum == (int)Y,
           "sum " + sum);
        Ok("the clock reads as a clock",
           Calendar.ClockString(0.0) == "00:00"
           && Calendar.ClockString(0.5) == "12:00"
           && Calendar.ClockString(0.25) == "06:00"
           && Calendar.ClockString(0.99999) == "00:00",
           "and midnight does not come out as 24:00");

        // ---- the season, and that it is DERIVED ---------------------------
        var jan = Calendar.At(0.0, 0.5, 45.0, Y, Tilt);
        var jul = Calendar.At(182.0, 0.5, 45.0, Y, Tilt);
        var janS = Calendar.At(0.0, 0.5, -45.0, Y, Tilt);
        Ok("January is WINTER in the north and SUMMER in the south",
           jan.SeasonName == "winter" && janS.SeasonName == "summer",
           jan.MonthName + ": " + jan.SeasonName + " at 45N, "
           + janS.SeasonName + " at 45S");
        Ok("and July is the other way round",
           jul.SeasonName == "summer"
           && Calendar.At(182.0, 0.5, -45.0, Y, Tilt).SeasonName == "winter",
           "");
        Ok("the declination is deepest in the north at the solstice, not at"
           + " new year",
           Math.Abs(DayCycle.SolarDeclinationDeg(355.0, Y) + Tilt) < 0.1,
           "day 355 gives " + DayCycle.SolarDeclinationDeg(355.0, Y)
               .ToString("F2") + " deg - Earth's solstice is 21 December,"
           + " which is day 355");
        Ok("with no tilt there are no seasons at all",
           Calendar.At(90.0, 0.5, 45.0, Y, 0.0).SeasonName == "no seasons"
           && Math.Abs(DayCycle.SolarDeclinationDeg(90.0, Y, 0.0)) < 1e-12,
           "");

        // ---- the seasonal temperature cycle -------------------------------
        double eqRange = Math.Abs(
            DayCycle.SeasonalMeanTempC(0.0, 182.0, Y, 15.0, 0.0)
            - DayCycle.SeasonalMeanTempC(0.0, 0.0, Y, 15.0, 0.0));
        double midRange = Math.Abs(
            DayCycle.SeasonalMeanTempC(45.0, 182.0, Y, 15.0, 0.0)
            - DayCycle.SeasonalMeanTempC(45.0, 0.0, Y, 15.0, 0.0));
        double seaRange = Math.Abs(
            DayCycle.SeasonalMeanTempC(45.0, 182.0, Y, 15.0, 1.0)
            - DayCycle.SeasonalMeanTempC(45.0, 0.0, Y, 15.0, 1.0));
        Ok("the TROPICS barely have a season", eqRange < 4.0,
           eqRange.ToString("F1") + " K at the equator; observed tropical"
           + " annual ranges are 1 to 3 - a wet season, not a summer");
        Ok("a continental midlatitude swings twenty degrees or more",
           midRange > 18.0 && midRange < 32.0,
           midRange.ToString("F1") + " K at 45 degrees; observed continental"
           + " interiors run 20 to 30");
        Ok("and the ocean at the same latitude barely a fifth of it",
           seaRange > 3.0 && seaRange < 9.0 && seaRange < 0.4 * midRange,
           seaRange.ToString("F1") + " K; observed midlatitude ocean is 5 to 8"
           + " - which is the whole difference between a maritime climate and"
           + " a continental one");
        Ok("the hemispheres are exactly opposed",
           Math.Abs(DayCycle.SeasonalMeanTempC(45.0, 0.0, Y, 15.0, 0.0)
                    + DayCycle.SeasonalMeanTempC(-45.0, 0.0, Y, 15.0, 0.0)
                    - 30.0) < 1e-9, "");
        // THE LAG, which is the same constant as the afternoon's.
        double warmest = 0.0, best = -999.0;
        for (double d = 0.0; d < Y; d += 0.25)
        {
            double t = DayCycle.SeasonalMeanTempC(45.0, d, Y, 15.0, 0.0);
            if (t > best) { best = t; warmest = d; }
        }
        double lagDays = warmest - 172.0;      // 172 is the June solstice
        Ok("the warmest part of the year is SIX WEEKS AFTER the solstice",
           lagDays > 30.0 && lagDays < 60.0,
           "day " + warmest.ToString("F0") + ", which is "
           + lagDays.ToString("F0") + " days = "
           + (lagDays / Y).ToString("F3") + " of a year, against the pi/4 ="
           + " 0.125 the heat equation gives - the SAME constant as the"
           + " afternoon lag, because it is the same mechanism");

        // ---- daylight -----------------------------------------------------
        Ok("a polar winter has no daylight and a polar summer no night",
           Calendar.DaylightHours(80.0, -Tilt) < 0.1
           && Calendar.DaylightHours(80.0, Tilt) > 23.9,
           "0 h and 24 h at 80 degrees");
        Ok("and the equator has twelve hours all year",
           Math.Abs(Calendar.DaylightHours(0.0, Tilt) - 12.0) < 0.3
           && Math.Abs(Calendar.DaylightHours(0.0, -Tilt) - 12.0) < 0.3, "");
        double rise, set;
        Calendar.SunTimes(80.0, Tilt, out rise, out set);
        Ok("a sun that never sets is reported as such, not as a time",
           rise < 0.0 && set < 0.0, "");

        // ---- THE FIFTY-YEAR LOOP -----------------------------------------
        var wind = WindProfile.Default(12.0, 0.0);
        Func<double, bool, Synoptic> at = (t, quantise) =>
        {
            var s = Synoptic.Earthlike();
            s.PlanetRadiusM = R;
            s.DayLengthSeconds = DayLen;
            s.SteeringWindMs = wind.SpeedAtPoint(s, 45.0, 0.0,
                Synoptic.SteeringFraction * wind.TropopauseM);
            if (quantise) s.QuantiseForLoop(Climatology.LoopYears, Y, 45.0);
            s.ElapsedSeconds = t;
            return s;
        };
        double loop = Climatology.LoopYears * Y * DayLen;
        double worstQ = 0.0, worstU = 0.0, worstHalf = 0.0;
        for (double lon = 0.0; lon < 2.0 * Math.PI; lon += 0.21)
        {
            double a0 = at(0.0, true).JetAxisTilted(lon, 1.0, 45.0);
            worstQ = Math.Max(worstQ, Math.Abs(
                at(loop, true).JetAxisTilted(lon, 1.0, 45.0) - a0));
            worstHalf = Math.Max(worstHalf, Math.Abs(
                at(loop * 0.5 + 997.0, true).JetAxisTilted(lon, 1.0, 45.0)
                - a0));
            double u0 = at(0.0, false).JetAxisTilted(lon, 1.0, 45.0);
            worstU = Math.Max(worstU, Math.Abs(
                at(loop, false).JetAxisTilted(lon, 1.0, 45.0) - u0));
        }
        Ok("THE WEATHER PATTERN RETURNS EXACTLY AFTER FIFTY YEARS",
           worstQ < 1e-6,
           "worst difference " + worstQ.ToString("E2")
           + " degrees over the whole longitude circle");
        Ok("and without the quantisation it does NOT",
           worstU > 1.0,
           worstU.ToString("F1") + " degrees out - so the loop is something"
           + " the quantisation buys, not something that was true anyway");
        Ok("while half way through the loop it is somewhere else entirely,"
           + " so the period is the loop and not shorter",
           worstHalf > 1.0, worstHalf.ToString("F1") + " degrees");
        var sq = at(0.0, true);
        double rel = 0.0;
        for (int k = 4; k <= 6; k++)
        {
            var q1 = at(1.0, true); var u1 = at(1.0, false);
            double p0 = sq.WavePhase(k, 1.0, 45.0);
            double rq = Math.Abs(p0 - q1.WavePhase(k, 1.0, 45.0));
            double ru = Math.Abs(at(0.0, false).WavePhase(k, 1.0, 45.0)
                                 - u1.WavePhase(k, 1.0, 45.0));
            rel = Math.Max(rel, Math.Abs(rq - ru) / Math.Max(ru, 1e-30));
        }
        Ok("and it costs a speed change of parts per million", rel < 1e-4,
           "worst " + rel.ToString("E2")
           + " relative - six orders below anything the wave speed is known"
           + " to");

        // ---- Rossby dispersion -------------------------------------------
        var sp = at(0.0, false);
        Ok("SHORT waves travel faster than long ones, as c = U - beta/K^2"
           + " says", sp.PhaseSpeed(6, 45.0) > sp.PhaseSpeed(4, 45.0),
           "k=4 " + sp.PhaseSpeed(4, 45.0).ToString("F3") + ", k=6 "
           + sp.PhaseSpeed(6, 45.0).ToString("F3") + " m/s");
        var earth = Synoptic.Earthlike();
        earth.PlanetRadiusM = 6.371e6;
        earth.DayLengthSeconds = 86400.0;
        earth.SteeringWindMs = 20.0;
        var small = earth; small.PlanetRadiusM = R; small.DayLengthSeconds = DayLen;
        double betaEarth = 20.0 - earth.PhaseSpeed(5, 45.0);
        double betaSmall = 20.0 - small.PhaseSpeed(5, 45.0);
        Ok("the retarding beta term SCALES WITH THE PLANET, so a small world's"
           + " waves just ride the flow",
           betaEarth > 5.0 * betaSmall,
           "Earth " + betaEarth.ToString("F2") + " m/s of retardation against"
           + " a 60 km planet's " + betaSmall.ToString("F2")
           + " - beta goes as 1/a and K as 1/a, so beta/K^2 goes as a");
        Ok("and the pattern was FROZEN before any of this: zero elapsed time"
           + " leaves it exactly where the phase put it",
           at(0.0, true).JetAxisTilted(1.0, 1.0, 45.0)
             == Synoptic.Earthlike().JetAxisTilted(1.0, 1.0, 45.0),
           "Phase was set once in Earthlike() and nothing ever changed it");

        // ---- the cached climatology ---------------------------------------
        Climatology.Open(R, DayLen, 22.0, Y, Tilt);
        Ok("the table opens with nothing computed", Climatology.Fills == 0
           && Climatology.Ready && Climatology.Cells > 10000,
           Climatology.Cells + " cells");
        var c1 = Climatology.At(45.0, 0.5, 12.0, 0.0);
        long after = Climatology.Fills;
        var c2 = Climatology.At(45.0, 0.5, 12.0, 0.0);
        Ok("a repeat lookup computes nothing and returns the same answer",
           Climatology.Fills == after
           && c1.SurfaceTempC == c2.SurfaceTempC
           && c1.InversionHeightM == c2.InversionHeightM,
           after + " cells computed for the first lookup, none for the second");
        // THE STEP IS AT THE BAND EDGE, and comparing two points inside one
        // band cannot see it - which a break test proved by removing the
        // interpolation entirely and failing nothing. Sweep ACROSS the edges
        // and measure the largest jump against the whole span.
        double prevT = Climatology.At(44.0, 0.5, 12.0, 0.0).SurfaceTempC;
        double biggestJump = 0.0, span;
        for (double lat = 44.2; lat <= 56.0; lat += 0.2)
        {
            double t = Climatology.At(lat, 0.5, 12.0, 0.0).SurfaceTempC;
            biggestJump = Math.Max(biggestJump, Math.Abs(t - prevT));
            prevT = t;
        }
        span = Math.Abs(Climatology.At(56.0, 0.5, 12.0, 0.0).SurfaceTempC
                        - Climatology.At(44.0, 0.5, 12.0, 0.0).SurfaceTempC);
        Ok("and it interpolates, so crossing a band edge is smooth",
           biggestJump < 0.2 * span,
           "largest jump in 0.2 degrees of latitude is "
           + biggestJump.ToString("F3") + " K against "
           + span.ToString("F2") + " K across the whole sweep - the table is"
           + " banded every five degrees and without interpolation the step"
           + " is the whole band");
        // THE SEASON HAS TO BE IN THE TABLE.
        var wJan = Climatology.At(45.0, 0.58, 10.0, 0.0);
        var wJul = Climatology.At(45.0, 0.58, 190.0, 0.0);
        Ok("THE TABLE HAS A SEASON IN IT - January and July differ",
           wJul.SurfaceTempC - wJan.SurfaceTempC > 10.0
           && wJul.InversionHeightM > 1.5 * wJan.InversionHeightM,
           string.Format("{0:F1} C and {1:F0} m in January against {2:F1} C"
               + " and {3:F0} m in July", wJan.SurfaceTempC,
               wJan.InversionHeightM, wJul.SurfaceTempC,
               wJul.InversionHeightM));
        Ok("and the southern hemisphere's is inverted",
           Climatology.At(-45.0, 0.58, 10.0, 0.0).SurfaceTempC
             > Climatology.At(-45.0, 0.58, 190.0, 0.0).SurfaceTempC,
           "January is the warm one at 45S");
        bool physical = true; string bad = "";
        for (double lat = -85.0; lat <= 85.0; lat += 17.0)
            for (double doy = 5.0; doy < Y; doy += 60.0)
                for (double fr = 0.1; fr < 1.0; fr += 0.3)
                {
                    var x = Climatology.At(lat, fr, doy, lat > 0.0 ? 1.0 : 0.0);
                    if (double.IsNaN(x.SurfaceTempC)
                        || x.SurfaceTempC < -90.0 || x.SurfaceTempC > 70.0
                        || x.InversionHeightM < 50.0
                        || x.InversionHeightM > 6000.0
                        || x.DewPointC > x.SurfaceTempC + 1e-6)
                    { physical = false; bad = "lat " + lat + " doy " + doy; }
                }
        Ok("and everything it returns is physical, dew point included",
           physical, bad.Length > 0 ? bad : "across every latitude, season and"
                                            + " hour sampled");

        // ---- the forecast and the screen ---------------------------------
        var ctx = Climatology.Context;
        double dn = 195.583;
        var now = Forecast.At(0.0, 45.0, 0.3, dn, 0.0, double.NaN, Y, Tilt,
                               wind, ctx);
        var hourly = Forecast.Hourly(12, 2.0, 45.0, 0.3, dn, 0.0,
                                      double.NaN, Y, Tilt, wind, ctx);
        var daily = Forecast.Daily(5, 3.0, 45.0, 0.3, dn, 0.0, double.NaN,
                                    Y, Tilt, wind, ctx);
        Ok("the forecast spans five days", daily.Count == 5, "");
        var seen = new HashSet<string>();
        foreach (var d in daily) seen.Add(Calendar.ShortDate(d.Date));
        Ok("and each of them is a DIFFERENT day", seen.Count == 5,
           seen.Count + " distinct dates; they once repeated the first,"
           + " because the day number and the day fraction were separate"
           + " arguments that could disagree");
        bool varies = false;
        for (int i = 1; i < hourly.Count; i++)
            if (Math.Abs(hourly[i].CloudCover - hourly[0].CloudCover) > 0.05)
                varies = true;
        Ok("THE WEATHER CHANGES THROUGH THE FORECAST - fronts actually pass",
           varies,
           "cover goes " + hourly[0].CloudCover.ToString("F2") + " to "
           + hourly[hourly.Count - 1].CloudCover.ToString("F2")
           + " over twelve hours");
        bool sane = true;
        foreach (var h in hourly)
            if (h.CloudCover < 0.0 || h.CloudCover > 1.0
                || h.DewPointC > h.TempC + 1e-6
                || h.RainMmPerHour < 0.0 || h.WindSpeedMs < 0.0) sane = false;
        Ok("and every hour of it is physical", sane, "");

        var rep = Report.Build(45.0, dn, Y, Tilt, Climatology.LoopYears,
                                now, hourly, daily);
        int widest = 0; string widestLine = "";
        foreach (var line in rep.AllLines())
            if (line != null && line.Length > widest)
            { widest = line.Length; widestLine = line; }
        Ok("EVERY LINE FITS AN LCD", widest <= WeatherReport.Columns,
           "widest is " + widest + " of " + WeatherReport.Columns
           + " columns" + (widest > WeatherReport.Columns
               ? ": \"" + widestLine + "\"" : "")
           + "; miscounted twice before a test measured it");
        Ok("the wind is reported as the direction it comes FROM",
           Report.WindFrom(0.0) == "W" && Report.WindFrom(Math.PI) == "E",
           "a wind blowing east is a westerly, and everyone who sails will"
           + " notice if it is not");
        Ok("cloud is reported in eighths, as observations are",
           Report.Oktas(0.0) == "0/8" && Report.Oktas(1.0) == "8/8"
           && Report.Oktas(0.5) == "4/8", "");
        Ok("and the Beaufort force matches the scale's own thresholds",
           Report.Beaufort(0.0) == 0 && Report.Beaufort(5.0) == 3
           && Report.Beaufort(20.0) == 8 && Report.Beaufort(40.0) == 12,
           "calm 0, gentle breeze 3, gale 8, hurricane 12");

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " YEAR AND FORECAST CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
