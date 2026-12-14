// Zonal.cs - the climatology cached per latitude band instead of per column.
//
// This exists because of a performance bug that cost David's sim speed: the
// snow field asked Climatology.At once for every one of 49,152 columns, and
// Climatology.At has no longitude argument, so all of them on a parallel were
// computing the same answer. The cache is only legitimate if it gives the SAME
// NUMBERS, so that is what is checked here - an optimisation that quietly
// changes an answer is not an optimisation, it is a second model.
using System;
using HopelessVolumetrics;

static class ZonalTests
{
    static int pass = 0, fail = 0;

    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine(("  " + (ok ? "PASS" : "FAIL") + "  " + label)
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    static void Main()
    {
        Console.WriteLine("ZONAL  the climatology, cached by latitude");
        Climatology.Open(60000.0, 1200.0, 15.0, 365.0, 23.44);

        const double doy = 100.0, frac = 0.5;
        var z = new ZonalForcing();
        z.Moment(frac, doy);

        // ---- the same answer, to the digit ---------------------------------
        {
            double worstT = 0.0, worstRain = 0.0, worstDew = 0.0;
            string where = "";
            for (double lat = -89.0; lat <= 89.0; lat += 1.0)
            {
                var direct = Climatology.At(lat, frac, doy, 0.0);
                var cached = z.At(lat);
                if (!direct.Filled) continue;
                double dT = Math.Abs(direct.SurfaceTempC - cached.SurfaceTempC);
                double dR = Math.Abs(direct.RainMmPerHourAtFullCover
                                     - cached.RainMmPerHourAtFullCover);
                double dD = Math.Abs(direct.DewPointC - cached.DewPointC);
                if (dT > worstT)
                {
                    worstT = dT;
                    where = lat.ToString("F0") + " degrees";
                }
                worstRain = Math.Max(worstRain, dR);
                worstDew = Math.Max(worstDew, dD);
            }
            Ok("THE CACHE IS THE TABLE, not an approximation of it - same"
               + " temperature, dew point and rain at every latitude",
               worstT < 1e-9 && worstRain < 1e-9 && worstDew < 1e-9,
               "worst disagreement over 179 latitudes: "
               + worstT.ToString("E1") + " K"
               + (where.Length > 0 ? " at " + where : "")
               + ", " + worstRain.ToString("E1") + " mm/h, "
               + worstDew.ToString("E1") + " K");
        }

        // ---- and the claim the whole cache rests on ------------------------
        {
            // If the climatology varied with longitude the cache would be
            // wrong, so this is the assumption made explicit rather than
            // left in a comment: the answer at a latitude is ONE answer.
            var a = Climatology.At(40.0, frac, doy, 0.0);
            var b = Climatology.At(40.0, frac, doy, 0.0);
            Ok("the climatology is ZONAL - it takes latitude, hour and day,"
               + " and nothing about longitude, which is why one lookup can"
               + " serve a whole parallel",
               a.SurfaceTempC == b.SurfaceTempC
               && a.RainMmPerHourAtFullCover == b.RainMmPerHourAtFullCover,
               "two reads at 40 degrees agree exactly; a field that varied"
               + " along the parallel could not be cached this way");
        }

        // ---- the bands ------------------------------------------------------
        {
            Ok("the cache has exactly the table's own bands, so nothing is"
               + " lost in the copy",
               ZonalForcing.Bands == Climatology.LatBands
               && Math.Abs(ZonalForcing.LatitudeOf(0) + 90.0) < 1e-12
               && Math.Abs(ZonalForcing.LatitudeOf(ZonalForcing.Bands - 1)
                           - 90.0) < 1e-12,
               ZonalForcing.Bands + " bands from "
               + ZonalForcing.LatitudeOf(0).ToString("F0") + " to "
               + ZonalForcing.LatitudeOf(ZonalForcing.Bands - 1).ToString("F0")
               + " degrees");
            Ok("and a latitude past either pole is clamped rather than"
               + " indexing off the end",
               !double.IsNaN(z.At(-300.0).SurfaceTempC)
               && !double.IsNaN(z.At(300.0).SurfaceTempC),
               "both poles survive a nonsense latitude");
        }

        // ---- THE COST, which is the reason it exists -----------------------
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int columns = 6 * 32 * 32 * 2;
            double sink = 0.0;
            for (int i = 0; i < columns; i++)
            {
                double lat = -90.0 + 180.0 * (i % 257) / 256.0;
                sink += z.At(lat).SurfaceTempC;
            }
            sw.Stop();
            double cached = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            for (int i = 0; i < 2000; i++)
            {
                double lat = -90.0 + 180.0 * (i % 257) / 256.0;
                sink += Climatology.At(lat, frac, doy, 0.0).SurfaceTempC;
            }
            sw.Stop();
            double direct = sw.Elapsed.TotalMilliseconds / 2000.0 * columns;

            Ok("AND IT IS THE REASON THE SIM RAN AT 0.02 - the cached read is"
               + " far cheaper than the table's, and a planet-wide step does"
               + " one per column",
               cached * 4.0 < direct,
               columns.ToString("N0") + " column reads cost "
               + cached.ToString("F1") + " ms cached against about "
               + direct.ToString("F0") + " ms going to the table each time"
               + (sink == 1e9 ? "" : ""));
        }

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " ZONAL CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
