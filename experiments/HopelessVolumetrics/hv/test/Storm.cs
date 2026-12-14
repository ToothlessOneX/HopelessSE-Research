// A cumulonimbus, against measured numbers.
using System;

namespace HopelessVolumetrics
{
    public static class StormTests
    {
        static int s_pass, s_fail;
        static void Ok(string w, bool c, string d = "")
        {
            if (c) s_pass++; else s_fail++;
            Console.WriteLine("  " + (c ? "PASS" : "FAIL") + "  " + w
                              + (d.Length > 0 ? "   " + d : ""));
        }
        static void Range(string w, double g, double lo, double hi, string u = "")
        {
            Ok(w, g >= lo && g <= hi,
               string.Format("got {0:G6} want {1:G4}..{2:G4}{3}", g, lo, hi, u));
        }

        static Sounding StormDay()
        {
            var s = Sounding.Airmass(32.0, 24.0, 0.0070, 1800.0, 3.0,
                                     Parcel.OrdinaryTrigger,
                                     Parcel.TradeInversionThickness, -60.0,
                                     Const.P0, 0.35);
            Humidity.Equilibrium(ref s, 18000.0, 180, false);
            return s;
        }

        public static int Main()
        {
            var air = StormDay();

            Console.WriteLine("=== a storm is a WIDER PLUME, not a different airmass ===");
            // The structural point. CloudProfile.FromSounding raises a plume of
            // Plume.TypicalRadius, 400 m, so the deck the renderer is handed is
            // always a 400 m cloud - and a 400 m plume cannot get deep however
            // unstable the sounding is.
            var narrow = Storms.Raise(air, 400.0);
            var wide = Storms.Raise(air, 3000.0);
            Ok("a 400 m plume on a storm sounding is not a storm",
               !narrow.Exists || narrow.TopM < 6000.0,
               narrow.TopM.ToString("F0") + " m");
            Ok("and a 3 km plume on the SAME sounding is",
               wide.Exists && wide.TopM > 9000.0,
               wide.BaseM.ToString("F0") + " to " + wide.TopM.ToString("F0") + " m");
            Ok("wider updrafts go deeper, all the way up",
               Storms.Raise(air, 5000.0).TopM > wide.TopM
                 && wide.TopM > Storms.Raise(air, 2000.0).TopM, "");

            Console.WriteLine();
            Console.WriteLine("=== the geometry, against the observed cumulonimbus ===");
            Range("cloud top of a 3 km core", wide.TopM, 9000.0, 20000.0,
                  " m (average thunderstorm 12.2 km, extremes to 20)");
            Range("cloud base", wide.BaseM, 200.0, 4000.0,
                  " m (observed 200-4000)");
            Range("peak updraft", wide.PeakUpdraft, 15.0, 40.0,
                  " m/s (ordinary storms 10-25, severe 30-50)");
            // The overshoot: the updraft coasts above its neutral level on
            // momentum, and that coast is the dome on top of a big anvil.
            Range("the overshoot above neutral buoyancy", wide.OvershootM,
                  300.0, 3000.0, " m");
            Ok("the neutral level is BELOW the top, which is what an overshoot is",
               wide.NeutralM < wide.TopM && wide.NeutralM > wide.BaseM,
               wide.NeutralM.ToString("F0") + " m");
            // The highest crossing, not the first. On a capped sounding the
            // plume goes briefly negative just above cloud base, so taking the
            // first crossing reported the neutral level as 1,260 m for every
            // plume from 2 to 16 km wide - and an overshoot of 8 to 15 km with
            // it. Nonsense that looked like a result until the same number came
            // back five times running.
            Ok("and it is not the first buoyancy crossing above cloud base",
               wide.NeutralM > wide.BaseM + 4000.0,
               (wide.NeutralM - wide.BaseM).ToString("F0") + " m above the base");
            Ok("a bigger storm overshoots further",
               Storms.Raise(air, 8000.0).OvershootM > wide.OvershootM, "");

            Console.WriteLine();
            Console.WriteLine("=== the cold pool, solved as a balance ===");
            // Accumulating the evaporative cooling over the cell's life gives
            // 23 K against an observed 1.5 to 8 - because cold air runs out
            // from under the storm. The deficit is set by residence time, and
            // residence time by the speed the pool leaves at, so the two have
            // to be solved together. A colder pool leaves faster and so stays
            // less cold: a negative feedback, and no tuned strength.
            Range("temperature deficit", wide.ColdPoolDeficit,
                  Storms.ObservedDeficitLow, Storms.ObservedDeficitHigh,
                  " K (outflow studies span 1.5-8.0)");
            Range("gust front speed", wide.GustFrontSpeed, 4.0, 20.0,
                  " m/s (observed 5-20)");
            Ok("a bigger storm makes a colder pool and a faster gust front",
               Storms.Raise(air, 8000.0).ColdPoolDeficit > wide.ColdPoolDeficit
                 && Storms.Raise(air, 8000.0).GustFrontSpeed
                      > wide.GustFrontSpeed, "");
            Ok("the pool is as deep as the subcloud layer it formed in",
               Math.Abs(wide.ColdPoolDepthM - wide.BaseM) < 1.0, "");
            // The feedback that makes the balance a balance.
            double hotDeficit, hotSpeed;
            Storms.ColdPool(wide.SubcloudEvap * 4.0, wide.CoreRadiusM,
                            wide.ColdPoolDepthM, 32.0, out hotDeficit,
                            out hotSpeed);
            Ok("four times the evaporation does NOT give four times the deficit",
               hotDeficit < 3.0 * wide.ColdPoolDeficit,
               string.Format("{0:F2} K against {1:F2}", hotDeficit,
                             wide.ColdPoolDeficit));
            Ok("no rain, no cold pool",
               Storms.GustFront(1000.0, 0.0, 30.0) == 0.0, "");

            Console.WriteLine();
            Console.WriteLine("=== the anvil, from mass conservation alone ===");
            // Everything the updraft lifts past the neutral level spreads out
            // there: pi R^2 w T into a disc of thickness h. No parameter.
            Range("anvil diameter of a single cell",
                  2.0 * wide.AnvilRadiusM / 1000.0, 15.0, 60.0,
                  " km (observed average storm diameter 24)");
            var mcs = Storms.Raise(air, 3000.0, false, 21600.0);
            Range("and of a system that lives six hours",
                  2.0 * mcs.AnvilRadiusM / 1000.0, 60.0, 300.0,
                  " km (an MCS anvil)");
            Ok("the anvil outlives nothing it was not given: longer life, wider anvil",
               mcs.AnvilRadiusM > wide.AnvilRadiusM, "");
            Ok("and it is far wider than the core that built it",
               wide.AnvilRadiusM > 4.0 * wide.CoreRadiusM,
               string.Format("{0:F1} km anvil from a {1:F1} km core",
                             wide.AnvilRadiusM / 1000.0,
                             wide.CoreRadiusM / 1000.0));
            Range("anvil thickness", wide.AnvilThicknessM,
                  Storms.AnvilThinM, Storms.AnvilThickM, " m");
            Ok("a plume with no outflow gets no anvil",
               Storms.AnvilRadius(3000.0, 0.0, 1800.0, 2000.0) == 0.0, "");

            Console.WriteLine();
            Console.WriteLine("=== the rain: the core flux is NOT a surface rate ===");
            // Reading the core flux as a surface rain rate gives 523 mm/h under
            // a 3 km cell and 1,290 under an 8 km one, past anything ever
            // recorded. It is the water flux through one square metre OF THE
            // UPDRAFT, and a 26 m/s updraft carrying 15 g/kg really does carry
            // that much water past a point. The number is right; the question
            // it looks like it answers is not the one it answers.
            Ok("the core flux is far larger than any recorded surface rain rate",
               wide.CoreSurfaceRain > 300.0,
               wide.CoreSurfaceRain.ToString("F0") + " mm/h per unit core area");
            Range("the rain footprint is much wider than the core",
                  wide.RainFootprintM / wide.CoreRadiusM, 2.0, 10.0, "x");
            Range("and what a gauge collects is a thunderstorm's rainfall",
                  wide.RainfallMm, 8.0, 60.0, " mm (observed 10-50)");
            Range("a small cell gives a shower", Storms.Raise(air, 1000.0).RainfallMm,
                  0.2, 8.0, " mm");
            Range("and an 8 km core gives an extreme-rainfall event",
                  Storms.Raise(air, 8000.0).RainfallMm, 60.0, 300.0, " mm");
            Ok("most of the shed water reaches the ground in a storm",
               wide.CoreSurfaceRain > 0.5 * wide.CoreRainRate,
               string.Format("{0:P0} of it", wide.CoreSurfaceRain
                             / wide.CoreRainRate));

            Console.WriteLine();
            Console.WriteLine("=== and the storm's own size is bounded by its inflow ===");
            // Nothing in the plume model stops an updraft growing - wider ones
            // get MORE of their buoyancy - so the limit has to come from
            // outside it: the air has to be gathered from somewhere, and the
            // gust front is what gathers it.
            double limit = Storms.InflowLimitedRadius(wide);
            Range("the inflow reaches several times a single cell's radius",
                  limit / wide.CoreRadiusM, 2.0, 20.0, "x");
            // Which means it does NOT bound a single cell - and that is the
            // measurement, not the assumption I started with. Because the pool
            // balance gives c growing roughly as the cube root of R while the
            // core grows as R, the ratio falls, and there is a crossing - but
            // it is at about 70 km of radius:
            //
            //     core    1 km    gust  5.2 m/s   inflow  9.4 km   9.4x
            //     core    8 km          17.7      32 km            4.0x
            //     core   40 km          32.1      58 km            1.5x
            //     core   80 km          40.7      73 km            0.9x
            //
            // A 140 km-wide convective system is not a cell. It is a mesoscale
            // convective system, which is DEFINED by a precipitation area of
            // 100 km or more in one direction - so the scale at which this
            // model's convection stops being able to feed itself is the scale
            // at which observed convection stops being a storm and becomes a
            // system. That was not put in.
            Ok("but it does bound convection at the MESOSCALE, around 70 km",
               Storms.InflowLimitedRadius(Storms.Raise(air, 40000.0)) > 40000.0
                 && Storms.InflowLimitedRadius(Storms.Raise(air, 80000.0))
                      < 80000.0,
               string.Format("{0:F0} km limit at a 40 km core, {1:F0} km at 80",
                   Storms.InflowLimitedRadius(Storms.Raise(air, 40000.0)) / 1000.0,
                   Storms.InflowLimitedRadius(Storms.Raise(air, 80000.0)) / 1000.0));
            Ok("and the ratio falls monotonically with width, which is why",
               limit / wide.CoreRadiusM
                 > Storms.InflowLimitedRadius(Storms.Raise(air, 20000.0)) / 20000.0,
               "");

            Console.WriteLine();
            Console.WriteLine("=== what is still open ===");
            Console.WriteLine(
                "  GAP   the anvil's THICKNESS is not derived. Everything else");
            Console.WriteLine(
                "        here is; the outflow layer's depth is set by the");
            Console.WriteLine(
                "        stratification it spreads into and this model has no");
            Console.WriteLine(
                "        handle on that, so it is the overshoot bounded to the");
            Console.WriteLine(
                "        1-3 km anvils are observed to be.");
            Console.WriteLine(
                "  GAP   the inflow limit is a DIAGNOSTIC, not fed back. Closing");
            Console.WriteLine(
                "        it would make the storm's width its own output through");
            Console.WriteLine(
                "        the cold pool it made - a fixed point, unmeasured.");
            Console.WriteLine(
                "  GAP   Parcel.OrdinaryTrigger is 60 J/kg, calibrated to break");
            Console.WriteLine(
                "        a cap, and Plume.Rise starts the updraft at sqrt(2E) =");
            Console.WriteLine(
                "        11 m/s from it. That is an energy to overcome CIN, not");
            Console.WriteLine(
                "        a thermal's kinetic energy, and 11 m/s at the surface");
            Console.WriteLine(
                "        is far too fast for a trade cumulus at 1-3 m/s.");

            Console.WriteLine();
            Console.WriteLine(s_fail == 0
                ? string.Format("ALL {0} STORM CHECKS PASSED", s_pass)
                : string.Format("{0} passed, {1} FAILED", s_pass, s_fail));
            return s_fail == 0 ? 0 : 1;
        }
    }
}
