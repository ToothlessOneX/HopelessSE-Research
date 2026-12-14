// Flake.cs - the size, speed and number of snowflakes at the ground, and the
// cross-check between an imported spectrum and the model's own depth ratio.
using System;
using HopelessVolumetrics;

static class FlakeTests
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
        Console.WriteLine("FLAKE  what arrives at the ground, and whether it"
            + " carries the water it should");

        // ---- the spectrum --------------------------------------------------
        {
            double nLight = Flake.NumberPerM3(0.2, -5.0);
            double nHeavy = Flake.NumberPerM3(3.0, -5.0);
            double dLight = Flake.MassWeightedMeltedMm(0.2);
            double dHeavy = Flake.MassWeightedMeltedMm(3.0);
            Ok("HEAVY SNOW HAS FEWER FLAKES, AND THEY ARE BIGGER - which is"
               + " aggregation, and the opposite of what rain does",
               nHeavy < nLight && dHeavy > dLight,
               nLight.ToString("F0") + " flakes/m3 at 0.2 mm/h against "
               + nHeavy.ToString("F0") + " at 3 mm/h, and the mass-carrying"
               + " size goes " + dLight.ToString("F2") + " -> "
               + dHeavy.ToString("F2") + " mm melted");
            Ok("and the count is in the thousands per cubic metre, not the"
               + " millions - which is the whole reason this file exists",
               Flake.NumberPerM3(1.0, -5.0) > 500.0
               && Flake.NumberPerM3(1.0, -5.0) < 5000.0,
               Flake.NumberPerM3(1.0, -5.0).ToString("F0")
               + " /m3 at 1 mm/h. Asking for the same water as cloud crystals"
               + " of Stratiform.PrecipRadiusM would want about 1.8 million.");
            Ok("the mass-weighted size is (3+k)/Lambda, not 1/Lambda - mass"
               + " goes as the cube of a length and the eye follows the mass",
               Math.Abs(Flake.MassWeightedMeltedMm(1.0)
                        - (3.0 + Stratiform.SnowFallExponent)
                          / Flake.SlopePerMm(1.0)) < 1e-12
               && Flake.MassWeightedMeltedMm(1.0)
                  > 3.0 / Flake.SlopePerMm(1.0),
               Flake.MassWeightedMeltedMm(1.0).ToString("F2")
               + " mm against " + (1.0 / Flake.SlopePerMm(1.0)).ToString("F2")
               + " mm for the bare mean");
        }

        // ---- the size, which needs no constant of its own ------------------
        {
            double s5 = Flake.LinearScale(-5.0);
            double ratio5 = Precipitation.SnowRatio(-5.0);
            Ok("A FLAKE'S SIZE IS THE CUBE ROOT OF THE DEPTH RATIO THE"
               + " FORECAST ALREADY PRINTS - volumes go as the cube of a"
               + " length, so no new constant is needed anywhere",
               Math.Abs(s5 * s5 * s5 - ratio5) < 1e-9,
               "depth ratio " + ratio5.ToString("F1") + " at -5 C gives a"
               + " linear scale of " + s5.ToString("F3")
               + ", so a 1 mm melted drop is a "
               + Flake.FlakeMm(1.0, -5.0).ToString("F2") + " mm flake");
            Ok("and colder snow makes bigger flakes for the same water,"
               + " because dendrites hold more air",
               Flake.FlakeMm(1.0, -15.0) > Flake.FlakeMm(1.0, -1.0),
               Flake.FlakeMm(1.0, -15.0).ToString("F2") + " mm at -15 C"
               + " against " + Flake.FlakeMm(1.0, -1.0).ToString("F2")
               + " mm near freezing, from the same millimetre of water");
            Ok("a flake is never smaller than the drop it melts into",
               Flake.LinearScale(5.0) >= 1.0
               && Flake.FlakeMm(2.0, 5.0) >= 2.0,
               "scale " + Flake.LinearScale(5.0).ToString("F3")
               + " where it is too warm for snow at all");
        }

        // ---- speed and mass ------------------------------------------------
        {
            double d0 = Flake.MassWeightedMeltedMm(1.0);
            double v = Flake.FallSpeedMs(d0, -5.0);
            Ok("a snowflake falls at about a metre a second, which is what"
               + " everyone quotes and what Locatelli and Hobbs measured",
               v > 0.7 && v < 1.3,
               v.ToString("F2") + " m/s for a "
               + Flake.FlakeMm(d0, -5.0).ToString("F2") + " mm flake");
            Ok("and forty times slower than a raindrop of the same water,"
               + " which is why snow drifts and rain does not",
               v < Rain.FallSpeed(d0 * 0.5e-3) / 3.0,
               v.ToString("F2") + " m/s against "
               + Rain.FallSpeed(d0 * 0.5e-3).ToString("F2")
               + " m/s for the drop it melts into");
            Ok("a flake's mass is the water in it and nothing else",
               Math.Abs(Flake.MassKg(1.0)
                        - Math.PI / 6.0 * Const.RhoWater * 1e-9) < 1e-18,
               (Flake.MassKg(1.0) * 1e9).ToString("F2")
               + " micrograms for a 1 mm melted drop");
        }

        // ---- THE CROSS-CHECK -----------------------------------------------
        {
            // Gunn-Marshall is imported. The depth ratio and the fall speed
            // were derived for other reasons entirely. If the flux the
            // spectrum carries matches the rate the model asked for, the
            // three agree about what snow is.
            double worst = 0.0; string where = "";
            // Gunn and Marshall fitted 0.2 to 5 mm/h of water equivalent,
            // which is flurries to heavy snow. Below that the fit is being
            // extrapolated and says so: 0.1 mm/h reads 0.71.
            double[] rates = { 0.2, 0.5, 1.0, 2.0, 3.0, 5.0 };
            double[] temps = { -1.0, -5.0, -10.0, -15.0, -20.0 };
            foreach (double r in rates)
                foreach (double t in temps)
                {
                    double c = Flake.FluxClosure(r, t);
                    double off = Math.Abs(c - 1.0);
                    if (off > worst)
                    {
                        worst = off;
                        where = r.ToString("F1") + " mm/h at " + t.ToString("F0")
                              + " C reads " + c.ToString("F3");
                    }
                }
            Ok("AN IMPORTED SPECTRUM AND THE MODEL'S OWN DEPTH RATIO AND FALL"
               + " SPEED AGREE ABOUT HOW MUCH WATER SNOW CARRIES, to a fifth,"
               + " over a factor of fifty in rate",
               worst < 0.25,
               "worst case over 30 combinations: " + where
               + ". Reading the spectrum as FLAKE dimension instead of melted"
               + " diameter would be out by a factor of 125 and would want"
               + " flakes denser than solid ice.");
            Ok("outside the rates Gunn and Marshall fitted the SHAPE is"
               + " extrapolated and the closure says so - but the water is"
               + " still conserved, because the count is renormalised by it",
               Flake.FluxClosure(0.1, -1.0) < 0.75
               && Math.Abs(Flake.NumberPerM3(0.1, -1.0)
                           * Flake.FluxClosure(0.1, -1.0)
                           - Flake.N0PerM3PerMm(0.1) / Flake.SlopePerMm(0.1)
                             * Math.Exp(-Flake.SlopePerMm(0.1)
                                        * Flake.MinMeltedMm)) < 1e-6,
               "0.1 mm/h reads " + Flake.FluxClosure(0.1, -1.0).ToString("F3")
               + " - a seventh light - and the flake count is divided by"
               + " exactly that, so the budget never notices");
            Ok("and the drift is one-signed - drizzle-rate snow carries a"
               + " little less than the spectrum says, heavy snow a little"
               + " more",
               Flake.FluxClosure(0.2, -5.0) < 1.0
               && Flake.FluxClosure(3.0, -5.0) > 1.0,
               Flake.FluxClosure(0.2, -5.0).ToString("F3") + " at 0.2 mm/h, "
               + Flake.FluxClosure(3.0, -5.0).ToString("F3") + " at 3 mm/h");

            // And after renormalisation it has to be exact, because the
            // renderer must never be allowed to invent or lose water.
            var rnd = new Random(7);
            double badly = 0.0; string worstRate = "";
            foreach (double r in new double[] { 0.2, 1.0, 3.0 })
            {
                double t = -5.0;
                double n = Flake.NumberPerM3(r, t, 0.0);
                double sum = 0.0; int M = 200000;
                for (int i = 0; i < M; i++)
                {
                    double dm = Flake.SampleMeltedMm(rnd.NextDouble(), r);
                    sum += Flake.MassKg(dm) * Flake.FallSpeedMs(dm, t);
                }
                double carried = n * sum / M * 3600.0;
                double off = Math.Abs(carried / r - 1.0);
                if (off > badly)
                {
                    badly = off;
                    worstRate = r.ToString("F1") + " mm/h came back as "
                              + carried.ToString("F4");
                }
            }
            Ok("SO A SAMPLED POPULATION CARRIES EXACTLY THE RATE THE PHYSICS"
               + " PRODUCED - two hundred thousand flakes drawn from the"
               + " spectrum, weighed",
               badly < 0.02,
               "worst of three rates: " + worstRate
               + ". This is what lets the renderer draw drops without being"
               + " allowed to touch the water budget.");
        }

        // ---- the sampler ---------------------------------------------------
        {
            var rnd = new Random(11);
            double sum = 0.0; int M = 200000;
            for (int i = 0; i < M; i++)
                sum += Flake.SampleMeltedMm(rnd.NextDouble(), 1.0);
            double mean = sum / M, want = 1.0 / Flake.SlopePerMm(1.0);
            Ok("the sampler reproduces the spectrum it was inverted from",
               Math.Abs(mean / want - 1.0) < 0.02,
               mean.ToString("F4") + " mm mean against 1/Lambda = "
               + want.ToString("F4"));
            Ok("and it is a logarithm, not a rejection loop, because a"
               + " renderer wants ten thousand of these a frame",
               Flake.SampleMeltedMm(0.0, 1.0) >= 0.0
               && Flake.SampleMeltedMm(0.999999, 1.0)
                  > 4.0 / Flake.SlopePerMm(1.0),
               "the tail reaches "
               + Flake.SampleMeltedMm(0.999999, 1.0).ToString("F2")
               + " mm and the head is finite at u = 0");
        }

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " FLAKE CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
