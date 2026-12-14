// Snow.cs - the snowpack: a store with a mass balance, not a texture.
using System;
using HopelessVolumetrics;

static class SnowTests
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
        Console.WriteLine("SNOW  accumulation, ageing, melt and the water it lets go");

        // ---- what falls ---------------------------------------------------
        {
            Ok("fresh snow is mostly air", Snowpack.FreshDensity(-5.0) > 50.0
               && Snowpack.FreshDensity(-5.0) < 150.0,
               Snowpack.FreshDensity(-5.0).ToString("F0")
               + " kg/m3 at -5 C; measured fresh snow is 50 to 150");
            Ok("and the lightest snow falls where the crystals are dendrites",
               Snowpack.FreshDensity(-15.0) < Snowpack.FreshDensity(-1.0),
               Snowpack.FreshDensity(-15.0).ToString("F0") + " at -15 C"
               + " against " + Snowpack.FreshDensity(-1.0).ToString("F0")
               + " near freezing - the same statement as the depth ratio the"
               + " forecast prints, not a second number");
            var s = new SnowState();
            Snowpack.Step(ref s, 10.0, 0.0, -5.0, -5.0, 0.8, 3.0, -50.0, -20.0,
                          1.0);
            Ok("ten millimetres of water arrives as more than a hundred of"
               + " depth", s.DepthMm > 100.0,
               s.SweMm.ToString("F0") + " mm of water, "
               + s.DepthMm.ToString("F0") + " mm deep at "
               + s.DensityKgM3.ToString("F0") + " kg/m3");
        }

        // ---- albedo ---------------------------------------------------------
        {
            Ok("fresh snow is the brightest thing on a planet",
               Math.Abs(Snowpack.Albedo(0.0, -5.0) - 0.85) < 1e-9,
               "0.85, and a dark ocean is 0.06");
            Ok("and it darkens as it sits",
               Snowpack.Albedo(14.0, -5.0) < Snowpack.Albedo(1.0, -5.0),
               Snowpack.Albedo(1.0, -5.0).ToString("F2") + " after a day, "
               + Snowpack.Albedo(14.0, -5.0).ToString("F2")
               + " after a fortnight");
            Ok("three times as fast once it is melting, because the grains"
               + " coarsen and the dirt comes to the top",
               Snowpack.Albedo(3.0, 0.0) < Snowpack.Albedo(3.0, -10.0) - 0.1,
               "after three days: " + Snowpack.Albedo(3.0, 0.0).ToString("F2")
               + " melting against "
               + Snowpack.Albedo(3.0, -10.0).ToString("F2") + " cold");
        }

        // ---- cold content ----------------------------------------------------
        {
            double cc = Snowpack.ColdContentMJ(300.0, -10.0);
            Ok("a cold pack has to be warmed before a drop of it can run off",
               cc > 5.0 && cc < 8.0,
               cc.ToString("F2") + " MJ/m2 for a metre of snow at -10 C - "
               + (cc * 1e6 / 100.0 / 3600.0).ToString("F0")
               + " hours at 100 W/m2 before the first millimetre");
            Ok("and a pack already at zero has none",
               Snowpack.ColdContentMJ(300.0, 0.0) == 0.0, "");

            var s = new SnowState();
            s.SweMm = 200.0; s.DensityKgM3 = 300.0;
            s.ColdContentMJ = Snowpack.ColdContentMJ(200.0, -10.0);
            var r = Snowpack.Step(ref s, 0.0, 0.0, 0.0, 2.0, 0.6, 3.0, 150.0,
                                  20.0, 6.0);
            Ok("so the first warm morning after a cold snap melts nothing",
               r.MeltMm == 0.0 && s.ColdContentMJ > 0.0,
               "six hours at " + r.NetEnergyWPerM2.ToString("F0")
               + " W/m2 went into warming the pack: " + r.Why);
        }

        // ---- melt -------------------------------------------------------------
        {
            Ok("the melt is an energy balance, not a degree-day factor",
               Math.Abs(Snowpack.MeltMmPerHour(100.0) - 1.077) < 0.01,
               "100 W/m2 melts "
               + Snowpack.MeltMmPerHour(100.0).ToString("F2")
               + " mm an hour, which is "
               + (Snowpack.MeltMmPerHour(100.0) * 24).ToString("F0")
               + " mm a day - what a snow course measures in spring");
            Ok("and nothing melts when the books do not balance",
               Snowpack.MeltMmPerHour(-50.0) == 0.0, "");
            Ok("warm rain on snow brings its own heat",
               Snowpack.RainHeatWPerM2(10.0, 5.0) > 50.0,
               Snowpack.RainHeatWPerM2(10.0, 5.0).ToString("F0")
               + " W/m2 from 10 mm/h of rain at 5 C");
        }

        // ---- A WHOLE SEASON, and the mass has to balance ----------------------
        {
            var s = new SnowState();
            double fell = 0.0, rained = 0.0, out_ = 0.0, subl = 0.0;
            for (int day = 0; day < 160; day++)
            {
                bool winter = day < 60;
                double tAir = winter ? -8.0 + 4.0 * Math.Sin(day * 0.3)
                                     : -6.0 + 0.30 * (day - 60);
                double snow = (winter && day % 3 == 0) ? 1.2 : 0.0;
                double rain = (!winter && day > 120 && day % 7 == 0) ? 2.0 : 0.0;
                double alb = s.Exists ? Snowpack.Albedo(s.AgeDays, tAir) : 0.2;
                double sw = (80.0 + 2.6 * day) * (1.0 - alb);
                var r = Snowpack.Step(ref s, snow, rain,
                            Math.Min(tAir, 0.0), tAir, 0.7, 4.0, sw - 60.0,
                            8.0 * Math.Max(tAir, -10.0), 24.0);
                fell += r.SnowfallMm; rained += r.RainOnSnowMm;
                out_ += r.OutflowMm; subl += r.SublimationMm;
            }
            double imbalance = (fell + rained) - (out_ + subl + s.SweMm);
            Ok("A WINTER'S WATER COMES OUT IN SPRING, to the millimetre",
               Math.Abs(imbalance) < 0.5,
               fell.ToString("F0") + " mm of snow and "
               + rained.ToString("F0") + " of rain in; "
               + out_.ToString("F0") + " out, " + subl.ToString("F0")
               + " sublimated, " + s.SweMm.ToString("F0")
               + " left. Imbalance " + imbalance.ToString("F4")
               + " mm - that closure is the whole point of tracking water"
               + " equivalent rather than depth");
            Ok("and it is gone by the end of the thaw", s.SweMm < 1.0,
               s.SweMm.ToString("F2") + " mm left");
            Ok("the pack got deep enough to be worth having",
               fell > 300.0, fell.ToString("F0")
               + " mm of water equivalent over a winter");
        }

        // ---- the order of the seasons -----------------------------------------
        {
            // The same water as rain, and as snow, and when each reaches the
            // river.
            var s = new SnowState();
            double winterOut = 0.0, springOut = 0.0;
            for (int day = 0; day < 120; day++)
            {
                bool winter = day < 60;
                double tAir = winter ? -8.0 : -8.0 + 0.40 * (day - 60);
                double alb = s.Exists ? Snowpack.Albedo(s.AgeDays, tAir) : 0.2;
                var r = Snowpack.Step(ref s, winter ? 2.0 : 0.0, 0.0,
                            Math.Min(tAir, 0.0), tAir, 0.7, 4.0,
                            (90.0 + 2.0 * day) * (1.0 - alb) - 60.0,
                            8.0 * Math.Max(tAir, -10.0), 24.0);
                if (winter) winterOut += r.OutflowMm;
                else springOut += r.OutflowMm;
            }
            Ok("A SNOWY WINTER SENDS ALMOST NOTHING TO THE RIVER",
               winterOut < 1.0, winterOut.ToString("F2")
               + " mm over sixty days of snowfall");
            double share = springOut / Math.Max(springOut + winterOut, 1e-9);
            Ok("and the spring sends essentially all of it at once",
               share > 0.995 && springOut > 500.0,
               (share * 100).ToString("F2") + " per cent of the whole"
               + " period's outflow came in the thaw: "
               + springOut.ToString("F0")
               + " mm in the thaw. A hydrology fed by precipitation alone has"
               + " rivers that rise in midwinter and run dry in spring, which"
               + " is backwards: the spring flood IS the snowpack.");
        }

        // ---- settling -----------------------------------------------------------
        {
            var cold = new SnowState();
            var warm = new SnowState();
            Snowpack.Step(ref cold, 24.0, 0.0, -20.0, -20.0, 0.7, 2.0, -60.0,
                          -30.0, 1.0);
            Snowpack.Step(ref warm, 24.0, 0.0, -1.0, -1.0, 0.7, 2.0, -60.0,
                          -5.0, 1.0);
            double c0 = cold.DensityKgM3;
            for (int d = 0; d < 10; d++)
            {
                Snowpack.Step(ref cold, 0.0, 0.0, -20.0, -20.0, 0.7, 2.0,
                              -60.0, -30.0, 24.0);
                Snowpack.Step(ref warm, 0.0, 0.0, -1.0, -1.0, 0.7, 2.0, -60.0,
                              -5.0, 24.0);
            }
            Ok("snow settles, and a warm pack settles far faster than a cold"
               + " one",
               cold.DensityKgM3 > c0
               && warm.DensityKgM3 > cold.DensityKgM3 * 1.8
               && cold.DensityKgM3 < 250.0,
               "after ten days: " + cold.DensityKgM3.ToString("F0")
               + " kg/m3 at -20 C against " + warm.DensityKgM3.ToString("F0")
               + " at -1 C, both from about " + c0.ToString("F0")
               + ". A pack at -20 C barely creeps at all; one at freezing is"
               + " half way to solid in a week.");
            Ok("and never past what a settled spring pack reaches",
               cold.DensityKgM3 <= Snowpack.MaxDensity + 1e-9
               && warm.DensityKgM3 <= Snowpack.MaxDensity + 1e-9,
               "ceiling " + Snowpack.MaxDensity.ToString("F0") + " kg/m3");
        }

        // ---- layering -----------------------------------------------------
        {
            // A settled pack with a dusting of the lightest snow on top is
            // still a settled pack: densities combine by DEPTH, not by mass.
            var pack = new SnowState();
            pack.SweMm = 200.0; pack.DensityKgM3 = 400.0;
            double before = pack.DensityKgM3;
            Snowpack.Step(ref pack, 2.0, 0.0, -15.0, -15.0, 0.7, 2.0, -60.0,
                          -20.0, 1.0);
            Ok("a dusting of fresh snow does not turn a settled pack back into"
               + " powder",
               pack.DensityKgM3 > before * 0.75
               && pack.DensityKgM3 < before,
               "2 mm of 56 kg/m3 snow on 200 mm at "
               + before.ToString("F0") + " leaves "
               + pack.DensityKgM3.ToString("F0")
               + " kg/m3; resetting it to the fresh value would say "
               + Snowpack.FreshDensity(-15.0).ToString("F0"));

            // Rain on a COLD pack freezes in it. The mass stays, the river
            // stays low, and the pack gets denser without getting deeper.
            var cold2 = new SnowState();
            cold2.SweMm = 100.0; cold2.DensityKgM3 = 300.0;
            cold2.ColdContentMJ = Snowpack.ColdContentMJ(100.0, -10.0);
            double d0 = cold2.DepthMm, cc0 = cold2.ColdContentMJ;
            var ice = Snowpack.Step(ref cold2, 0.0, 4.0, -8.0, 1.0, 0.8, 2.0,
                          -40.0, -5.0, 1.0);
            Ok("rain on a cold pack FREEZES INTO IT instead of running off -"
               + " the midwinter thaw that builds an ice lens, not a flood",
               Math.Abs(ice.RefreezeMm - 4.0) < 1e-6
               && ice.OutflowMm < 1e-9
               && Math.Abs(cold2.SweMm - 104.0) < 1e-6
               && cold2.ColdContentMJ < cc0
               && cold2.DensityKgM3 > 311.0,
               "4 mm of rain onto a pack at -10 C: "
               + ice.RefreezeMm.ToString("F2") + " mm froze in, "
               + ice.OutflowMm.ToString("F2") + " mm ran out, the store went"
               + " 100 -> " + cold2.SweMm.ToString("F1") + " mm and the"
               + " density 300 -> " + cold2.DensityKgM3.ToString("F0")
               + " kg/m3 at the same depth (" + d0.ToString("F0")
               + " mm); settling on its own over one hour would only have"
               + " reached 301. " + ice.Why);

            // Enough refrozen rain takes a thin pack PAST the settling
            // asymptote, and from there settling must not pull it back: a
            // relaxation towards 500 would fluff an ice layer into snow.
            var lens = new SnowState();
            lens.SweMm = 50.0; lens.DensityKgM3 = 450.0;
            lens.ColdContentMJ = Snowpack.ColdContentMJ(50.0, -20.0);
            Snowpack.Step(ref lens, 0.0, 20.0, -18.0, 1.0, 0.8, 2.0,
                          -40.0, -5.0, 1.0);
            double dense = lens.DensityKgM3;
            Snowpack.Step(ref lens, 0.0, 0.0, -18.0, -18.0, 0.8, 2.0,
                          -40.0, -5.0, 24.0);
            Ok("and a pack driven past 500 kg/m3 by refrozen rain stays there"
               + " - settling compacts, it never fluffs",
               dense > Snowpack.MaxDensity
               && lens.DensityKgM3 >= dense - 1e-9,
               "the ice lens reached " + dense.ToString("F0")
               + " kg/m3 and a day of settling left it at "
               + lens.DensityKgM3.ToString("F0")
               + "; relaxing towards " + Snowpack.MaxDensity.ToString("F0")
               + " would have read " + (dense + (Snowpack.MaxDensity - dense)
                   * (1.0 - Math.Exp(-1.0 / (Snowpack.SettleDays
                      / Math.Max(Math.Exp(-1.8), 0.05))))).ToString("F0"));

            // Only what the cold content cannot hold runs through, and once
            // the pack is at zero it all does.
            var ripe = new SnowState();
            ripe.SweMm = 100.0; ripe.DensityKgM3 = 450.0;
            var rr = Snowpack.Step(ref ripe, 0.0, 3.0, 0.0, 5.0, 0.9, 2.0,
                         150.0, 30.0, 2.0);
            Ok("but a ripe pack with no cold content left passes rain straight"
               + " through, on top of its own meltwater",
               ripe.ColdContentMJ == 0.0 && rr.RefreezeMm == 0.0
               && rr.MeltMm > 0.0
               && Math.Abs(rr.OutflowMm - (rr.MeltMm + 6.0)) < 1e-6,
               rr.OutflowMm.ToString("F2") + " mm out = "
               + rr.MeltMm.ToString("F2") + " mm melt + 6 mm rain: "
               + rr.Why);
        }

        // ---- sublimation ---------------------------------------------------------
        {
            double dry = Snowpack.SublimationMmPerHour(-10.0, -8.0, 0.2, 8.0);
            double damp = Snowpack.SublimationMmPerHour(-10.0, -8.0, 0.95, 8.0);
            Ok("snow goes straight to vapour in cold dry wind", dry > 0.0,
               (dry * 24).ToString("F2")
               + " mm/day at 20 per cent humidity in an 8 m/s wind");
            Ok("and barely at all when the air is already saturated",
               damp < dry * 0.5, (damp * 24).ToString("F3") + " mm/day");
            // ICE saturation, not water saturation. At -5 C the two differ by
            // 0.2 hPa, and in that gap sits air that is drying a water surface
            // while depositing frost on a snow one. Measured: es_ice 4.02,
            // es_water 4.22, air 4.12 hPa.
            Ok("and NOT AT ALL in the band where the air is below WATER"
               + " saturation but above ICE saturation - the pack is gaining"
               + " frost there, and only the ice form knows it",
               Snowpack.SublimationMmPerHour(-5.0, -2.0, 0.78, 8.0) == 0.0
               && WeatherField.OpenWaterEvaporation(-5.0, -2.0, 0.78, 8.0,
                      Const.P0) > 0.0,
               "snow at -5 C under air at -2 C and 78 per cent: the water-based"
               + " bulk formula still reads "
               + (WeatherField.OpenWaterEvaporation(-5.0, -2.0, 0.78, 8.0,
                      Const.P0) * 3600.0 * 24.0).ToString("F3")
               + " mm/day of loss, and the ice form correctly reads none");
        }

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " SNOW CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
