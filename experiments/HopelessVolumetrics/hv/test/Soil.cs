// Soil.cs - the slow path to the river: a store that fills, drains for months,
// and remembers last week well enough to decide whether this week floods.
using System;
using HopelessVolumetrics;

static class SoilTests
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
        Console.WriteLine("SOIL  where the water goes when it soaks in");

        // ---- the capacity is a measured loam -------------------------------
        {
            Ok("the root zone holds what a metre of loam holds between field"
               + " capacity and the wilting point",
               Soil.CapacityMm > 120.0 && Soil.CapacityMm < 200.0,
               Soil.CapacityMm.ToString("F0")
               + " mm; measured plant-available water for loams is 120 to 200"
               + " mm a metre, and it is the same loam the infiltration"
               + " capacity describes");
            Ok("and the recession constant is one a real hydrograph gives",
               Soil.RecessionDays >= 10.0 && Soil.RecessionDays <= 60.0,
               Soil.RecessionDays.ToString("F0") + " days - measurable off the"
               + " straight part of a log-discharge recession");
        }

        // ---- A RIVER THAT KEEPS RUNNING ------------------------------------
        {
            var s = new SoilState();
            // Fill it with a wet week, then stop the rain entirely.
            for (int h = 0; h < 24 * 7; h++)
                Soil.Step(ref s, 2.0, 0.0, 0.0, 1.0);
            double filled = s.WaterMm;

            // EQUAL intervals, or the ratio test below means nothing: days
            // 1, 31 and 61 are thirty apart, and the first version of this
            // check compared 29 days against 60 and squared it, which made a
            // correct exponential look 7 per cent wrong.
            double day1 = 0.0, day31 = 0.0, day61 = 0.0, day90 = 0.0;
            double total = 0.0;
            for (int d = 0; d < 90; d++)
            {
                double q = 0.0;
                for (int h = 0; h < 24; h++)
                {
                    var r = Soil.Step(ref s, 0.0, 0.0, 0.0, 1.0);
                    q += r.BaseflowMm; total += r.TotalRunoffMm;
                }
                if (d == 0) day1 = q;
                if (d == 30) day31 = q;
                if (d == 60) day61 = q;
                if (d == 89) day90 = q;
            }
            Ok("THE RIVER IS STILL RUNNING THREE MONTHS AFTER THE LAST RAIN,"
               + " which is the entire reason for this file - with no store it"
               + " stopped the hour the rain did",
               day90 > 0.0 && day1 > day31 && day31 > day90,
               "baseflow " + day1.ToString("F2") + " mm/day on day 1, "
               + day31.ToString("F2") + " on day 31, "
               + day90.ToString("F2") + " on day 90; "
               + total.ToString("F0") + " mm delivered out of a store of "
               + filled.ToString("F0") + " mm");

            // The decay has to be the exponential it claims to be: a constant
            // ratio over equal intervals.
            double r1 = day31 / day1, r2 = day61 / day31;
            double want = Math.Exp(-30.0 * 24.0 / (Soil.RecessionDays * 24.0));
            Ok("and the recession is the exponential the constant claims: over"
               + " thirty days it falls by exp(-30/30) = 1/e, twice over,"
               + " which is what Darcy's law on a draining column gives",
               Math.Abs(r1 - want) / want < 0.01
               && Math.Abs(r2 - want) / want < 0.01,
               "it fell to " + r1.ToString("F4") + " over days 1-31 and "
               + r2.ToString("F4") + " over days 31-61, against exp(-1) = "
               + want.ToString("F4") + " - the same ratio over equal"
               + " intervals, which is what makes it a LINEAR reservoir and"
               + " what makes RecessionDays a measurement rather than a knob");
        }

        // ---- the integral, and the rate it is built from -------------------
        {
            // THE WHOLE POINT OF A CLOSED FORM: the answer must not depend on
            // how finely time is chopped. Stepped forward as rate x time, a
            // step as long as the recession constant drains the entire store.
            var a = new SoilState(); a.WaterMm = Soil.CapacityMm;
            var b = new SoilState(); b.WaterMm = Soil.CapacityMm;
            Soil.Step(ref a, 0.0, 0.0, 0.0, 720.0);            // one 30-day step
            for (int h = 0; h < 720; h++)
                Soil.Step(ref b, 0.0, 0.0, 0.0, 1.0);          // 720 hourly ones
            Ok("ONE THIRTY-DAY STEP AND 720 HOURLY STEPS LEAVE THE SAME WATER"
               + " IN THE GROUND - the drainage is integrated, not stepped"
               + " forward, so the result is not an artefact of the step"
               + " length",
               Math.Abs(a.WaterMm - b.WaterMm) < 0.01
               && a.WaterMm > 0.3 * Soil.CapacityMm,
               a.WaterMm.ToString("F3") + " mm against "
               + b.WaterMm.ToString("F3") + " mm, both from "
               + Soil.CapacityMm.ToString("F0")
               + ". Stepped forward, the single step would have drained the"
               + " store dry and the hourly ones would not.");

            // And the published rate has to be the same mechanism as the
            // water Step actually removes, or a consumer reads one number
            // while the model uses another.
            double rate = Soil.BaseflowMmPerHour(100.0);
            double shortStep = Soil.DrainedMm(100.0, 0.01) / 0.01;
            Ok("the baseflow rate a consumer can read is the same mechanism as"
               + " the water the step removes, in the short-step limit",
               Math.Abs(rate - shortStep) / rate < 1e-4,
               rate.ToString("F6") + " mm/h against "
               + shortStep.ToString("F6") + " mm/h from the integral");
        }

        // ---- ANTECEDENT MOISTURE: THE SAME STORM, TWICE --------------------
        {
            // Identical storms. The only difference is what the week before
            // did. Nothing in the code is told to treat them differently.
            var dry = new SoilState();
            var wet = new SoilState();
            for (int h = 0; h < 24 * 10; h++)       // ten wet days
                Soil.Step(ref wet, 1.5, 0.0, 0.0, 1.0);

            double dryRunoff = 0.0, wetRunoff = 0.0;
            double dryIn = 0.0, wetIn = 0.0;
            for (int h = 0; h < 6; h++)             // 5 mm/h for six hours
            {
                var a = Soil.Step(ref dry, 5.0, 0.0, 0.0, 1.0);
                var b = Soil.Step(ref wet, 5.0, 0.0, 0.0, 1.0);
                dryRunoff += a.TotalRunoffMm; wetRunoff += b.TotalRunoffMm;
                dryIn += a.InfiltratedMm; wetIn += b.InfiltratedMm;
            }
            Ok("THE SAME 30 MM STORM FLOODS ONE CATCHMENT AND NOT THE OTHER,"
               + " because one of them was already full - the first thing a"
               + " flood forecaster looks at, and it is not written anywhere,"
               + " it comes out of having somewhere to remember last week",
               wetRunoff > dryRunoff * 1.5,
               "30 mm onto dry ground gives " + dryRunoff.ToString("F1")
               + " mm of runoff (" + dryIn.ToString("F1") + " soaked in);"
               + " onto ground already at "
               + (100.0 * wet.Wetness).ToString("F0") + " per cent it gives "
               + wetRunoff.ToString("F1") + " mm (" + wetIn.ToString("F1")
               + " soaked in)");
            Ok("and saturation excess is what did it - the soil was full, not"
               + " the rain too hard",
               wet.Wetness > 0.9,
               "the wet column is at " + (100.0 * wet.Wetness).ToString("F0")
               + " per cent of capacity, so there was nowhere left to put it");
        }

        // ---- frozen ground -------------------------------------------------
        {
            var s = new SoilState();
            var r = Soil.Step(ref s, 0.0, 3.0, 0.0, 2.0, true);
            Ok("meltwater onto FROZEN ground does not fill the store at all -"
               + " it cannot get in, so it all goes to the river",
               Math.Abs(r.QuickflowMm - 6.0) < 1e-9
               && r.InfiltratedMm == 0.0 && s.WaterMm == 0.0,
               r.QuickflowMm.ToString("F2") + " mm of 6 ran off, "
               + r.InfiltratedMm.ToString("F2") + " soaked in: " + r.Why);
        }

        // ---- drought -------------------------------------------------------
        {
            var s = new SoilState();
            s.WaterMm = Soil.CapacityMm;
            double first = 0.0, last = 0.0;
            for (int d = 0; d < 60; d++)
            {
                double et = 0.0;
                for (int h = 0; h < 24; h++)
                    et += Soil.Step(ref s, 0.0, 0.0, 5.0, 1.0).EvapotranspiredMm;
                if (d == 0) first = et;
                if (d == 59) last = et;
            }
            Ok("a drought deepens slowly and then quickly: a plant cannot pull"
               + " water it can no longer reach",
               first > last * 3.0 && last >= 0.0,
               "the soil gave up " + first.ToString("F2")
               + " mm on the first day of a 5 mm/day demand and "
               + last.ToString("F2") + " mm on the sixtieth, at "
               + (100.0 * s.Wetness).ToString("F0") + " per cent of capacity");
            Ok("and it never goes negative, however long the drought",
               s.WaterMm >= 0.0, s.WaterMm.ToString("F3") + " mm left");

            // AND NOT ON A COARSE STEP EITHER. At hourly steps the stress
            // curve alone keeps the store positive, because it shrinks the
            // demand faster than the demand can empty it. On the long steps a
            // spin-up uses it does not: a 30-day step at an ordinary 5 mm/day
            // asks for 150 mm from a store that holds 180 and has already
            // drained most of it. That is the case the cap is for.
            var coarse = new SoilState();
            coarse.WaterMm = Soil.CapacityMm;
            var cr = Soil.Step(ref coarse, 0.0, 0.0, 5.0, 720.0);
            double asked = 5.0 * 720.0 / 24.0;
            Ok("A SINGLE 30-DAY STEP CANNOT EVAPORATE MORE WATER THAN THE"
               + " GROUND HOLDS - the stress curve is not enough on its own"
               + " once a step is long",
               coarse.WaterMm >= 0.0
               && cr.EvapotranspiredMm <= Soil.CapacityMm
               && Math.Abs(Soil.CapacityMm - cr.TotalRunoffMm
                           - cr.EvapotranspiredMm - coarse.WaterMm) < 1e-9,
               asked.ToString("F0") + " mm asked for, "
               + cr.EvapotranspiredMm.ToString("F1") + " mm taken, "
               + cr.BaseflowMm.ToString("F1") + " mm drained, "
               + coarse.WaterMm.ToString("F1")
               + " mm left - and the books still balance");

            // The stress curve itself, at a stated wetness - the gradual part,
            // which the end-of-drought numbers above cannot distinguish from
            // a store that simply ran out.
            Ok("a soil at a quarter of capacity supplies only half the demand,"
               + " because the curve is linear below the stress threshold -"
               + " not all of it until the moment it is empty",
               Math.Abs(Soil.StressFactor(0.25 * Soil.CapacityMm) - 0.5) < 1e-9
               && Soil.StressFactor(0.60 * Soil.CapacityMm) == 1.0,
               "at 25 per cent the factor is "
               + Soil.StressFactor(0.25 * Soil.CapacityMm).ToString("F2")
               + " and at 60 per cent it is "
               + Soil.StressFactor(0.60 * Soil.CapacityMm).ToString("F2")
               + ", with the threshold at "
               + Soil.StressThreshold.ToString("F2"));
            var mid = new SoilState();
            mid.WaterMm = 0.25 * Soil.CapacityMm;
            double got = Soil.Step(ref mid, 0.0, 0.0, 5.0, 24.0)
                             .EvapotranspiredMm;
            Ok("and a whole day of a 5 mm demand on that soil takes about"
               + " half, not five",
               got > 1.8 && got < 2.8,
               got.ToString("F2") + " mm taken of 5 mm asked for");
        }

        // ---- THE BOOKS -----------------------------------------------------
        {
            var s = new SoilState();
            var rnd = new Random(5);
            double arrived = 0.0, left = 0.0;
            for (int h = 0; h < 24 * 365; h++)
            {
                double rain = rnd.NextDouble() < 0.12
                    ? rnd.NextDouble() * 6.0 : 0.0;
                double melt = rnd.NextDouble() < 0.04
                    ? rnd.NextDouble() * 2.0 : 0.0;
                var r = Soil.Step(ref s, rain, melt, 3.0, 1.0);
                arrived += rain + melt;
                left += r.TotalRunoffMm + r.EvapotranspiredMm;
            }
            double imbalance = arrived - left - s.WaterMm;
            Ok("A YEAR OF WATER IS ACCOUNTED FOR TO THE MILLIMETRE - fast"
               + " runoff, slow runoff, vapour, and what is still in the"
               + " ground",
               Math.Abs(imbalance) < 1e-9,
               arrived.ToString("F0") + " mm arrived, " + left.ToString("F0")
               + " mm left, " + s.WaterMm.ToString("F0")
               + " mm still held. Imbalance " + imbalance.ToString("F6")
               + " mm");
        }

        // ---- the multiplier, folded in without changing the contract -------
        {
            Ok("with an empty store the multiplier is exactly what the bridge"
               + " published before, so the field's MEANING has not changed -"
               + " only the number behind it got better",
               Math.Abs(Soil.RunoffMultiplier(
                            WeatherField.RunoffFractionFrom(8.0, 0.0) * 8.0, 0.0)
                        - WeatherField.RunoffMultiplierFrom(8.0, 0.0)) < 1e-12,
               "8 mm/h of rain, no baseflow: "
               + WeatherField.RunoffMultiplierFrom(8.0, 0.0).ToString("F6"));
            Ok("and baseflow raises it on a day with no rain at all",
               Soil.RunoffMultiplier(0.0, 0.2) > 1.0,
               "0.2 mm/h of baseflow reads x"
               + Soil.RunoffMultiplier(0.0, 0.2).ToString("F3")
               + " - a river running in a dry August");
        }

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " SOIL CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
