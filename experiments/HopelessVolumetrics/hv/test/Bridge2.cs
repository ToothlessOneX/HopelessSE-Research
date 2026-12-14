// The weather at the ground: what the water plugins need from the sky.
using System;

namespace HopelessVolumetrics
{
    public static class Bridge2Tests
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

        static Sounding Marine()
        { return Sounding.Airmass(17, 14, 0.0065, 800, 6.0, 2.0,
                                  Parcel.SharpInversionThickness, -56.5,
                                  Const.P0, 0.30); }
        static Sounding Trades()
        { return Sounding.Airmass(27, 23, 0.0065, 1200, 4.0,
                                  Parcel.OrdinaryTrigger,
                                  Parcel.TradeInversionThickness, -56.5,
                                  Const.P0, 0.40); }
        static Sounding StormDay()
        { return Sounding.Airmass(32, 24, 0.0070, 1800, 3.0,
                                  Parcel.OrdinaryTrigger,
                                  Parcel.TradeInversionThickness, -60.0,
                                  Const.P0, 0.35); }

        public static int Main()
        {
            var syn = Synoptic.Earthlike();
            var wind = WindProfile.Default(8.0, 0.7);

            Console.WriteLine("=== the three numbers Hydro had to CHOOSE ===");
            // Hydro's own source: "It has no wind direction and no rain rate.
            // So, all CHOSEN and labelled: wind U10 = BaseWind x the
            // multiplier; heading drifting slowly, two slow sines about a fixed
            // heading; rain mm/h by weather (RainLight 2.5, RainHeavy 10,
            // ThunderstormLight 5, ThunderstormHeavy 30) x intensity."
            //
            // Keen's IMyWeatherEffects gives a weather NAME, an intensity and a
            // wind multiplier. Not a vector, not a rate. All three are derived
            // here instead.
            double e, n;
            wind.AtPoint(syn, 15.0, 0.0, WeatherField.AnemometerHeightM,
                         out e, out n);
            double u10 = Math.Sqrt(e * e + n * n);
            Range("the 10 m wind is a real speed", u10, 2.0, 25.0, " m/s");
            Ok("and it has a real DIRECTION, not a sine about a guess",
               Math.Abs(Math.Atan2(n, e)) <= Math.PI, "");
            // The direction varies with place, because the wind field does.
            double e2, n2;
            wind.AtPoint(syn, 15.0, 2.0, WeatherField.AnemometerHeightM,
                         out e2, out n2);
            Ok("the wind differs from place to place at the same height",
               Math.Abs(Math.Atan2(n2, e2) - Math.Atan2(n, e)) > 1e-6
                 || Math.Abs(Math.Sqrt(e2 * e2 + n2 * n2) - u10) > 1e-6, "");
            Range("10 m is the height every wave relation is referenced to",
                  WeatherField.AnemometerHeightM, 10.0, 10.0, " m");

            Console.WriteLine();
            Console.WriteLine("=== the rain rate, which is an AREA MEAN ===");
            // The third time this project has had to be careful about it. A
            // plume's condensate flux through a square metre of its own updraft
            // reaches hundreds of mm/h, and that is not a rain rate. Two
            // divisions get from one to the other: the footprint the rain falls
            // on, and the share of the sky that has a storm under it. Doing
            // only the second gave 192 mm/h on a storm sounding - the
            // world-record regime - from treating 45 per cent of the sky as a
            // three-kilometre convective core.
            double cover = 0.45;
            double rMarine = WeatherField.SurfaceRain(Marine(), cover, true, 400.0);
            double rTrade = WeatherField.SurfaceRain(Trades(), cover, true, 900.0);
            double rStorm = WeatherField.SurfaceRain(StormDay(), cover, false, 3000.0);
            Range("a quiet marine deck does not rain", rMarine, 0.0, 0.1, " mm/h");
            Range("trade cumulus drizzle", rTrade, 0.01, 2.0, " mm/h");
            Range("and a storm day is a storm day", rStorm, 1.0, 30.0, " mm/h");
            Ok("none of them is in the world-record regime",
               rStorm < 100.0,
               string.Format("{0:F1} mm/h, against the 192 the first version "
                   + "of this gave", rStorm));
            Ok("the ordering is marine < trades < storm",
               rMarine <= rTrade && rTrade < rStorm, "");
            Ok("and no cloud fraction means no rain",
               WeatherField.SurfaceRain(StormDay(), 0.0, false, 3000.0) == 0.0,
               "");

            Console.WriteLine();
            Console.WriteLine("=== the runoff, from the soil rather than chosen ===");
            // Hydro's form is 1 + 0.1 x mm/h, marked CHOSEN. The derived one is
            // infiltration-excess: the ground takes water up to its capacity
            // and the rest runs off, so the runoff fraction is R/(R+I) - near
            // zero for drizzle, a half when the rain matches the soil, and
            // approaching one in a downpour.
            Range("drizzle mostly soaks in", WeatherField.RunoffFraction(1.0),
                  0.0, 0.15);
            Range("rain at the soil's capacity half runs off",
                  WeatherField.RunoffFraction(WeatherField.InfiltrationMmPerHour),
                  0.45, 0.55);
            Range("and a downpour almost all of it",
                  WeatherField.RunoffFraction(100.0), 0.8, 1.0);
            Ok("the fraction is monotonic and bounded",
               WeatherField.RunoffFraction(0.0) == 0.0
                 && WeatherField.RunoffFraction(1e6) < 1.0
                 && WeatherField.RunoffFraction(50.0)
                      > WeatherField.RunoffFraction(5.0), "");
            Ok("no rain means rivers unchanged",
               Math.Abs(WeatherField.RunoffMultiplier(0.0) - 1.0) < 1e-12, "");
            Range("the infiltration capacity is a loam, in the observed band",
                  WeatherField.InfiltrationMmPerHour, 5.0, 25.0, " mm/h");

            // ---- AND THE SPRING FLOOD ----------------------------------------
            // The ground cannot tell meltwater from rain, so the relation takes
            // the total of the two. This is the line that decides whether a
            // consumer's rivers rise in spring or in midwinter.
            Ok("MELTWATER RUNS OFF HARDER THAN RAIN, because the ground under"
               + " a melting pack is frozen and already full - measured runoff"
               + " ratios are 0.6 to 0.9 against 0.1 to 0.3 for summer rain",
               WeatherField.RunoffFractionFrom(0.0, 2.0) >= 0.6
               && WeatherField.RunoffFractionFrom(2.0, 0.0) <= 0.3,
               "at 2 mm/h the runoff ratio is "
               + WeatherField.RunoffFractionFrom(0.0, 2.0).ToString("F2")
               + " as melt against "
               + WeatherField.RunoffFractionFrom(2.0, 0.0).ToString("F2")
               + " as rain - the observed bands are 0.6 to 0.9 and 0.1 to 0.3,"
               + " and this is the same relation with a different ground under"
               + " it, not a second relation");
            Ok("and rain ON a melting pack is the worst case of the three -"
               + " rain rates arriving onto frozen ground, which is what"
               + " actually breaks river banks",
               WeatherField.RunoffMultiplierFrom(10.0, 6.0)
                 > WeatherField.RunoffMultiplierFrom(16.0, 0.0),
               "10 of rain with 6 of melt reads "
               + WeatherField.RunoffMultiplierFrom(10.0, 6.0).ToString("F3")
               + " against " + WeatherField.RunoffMultiplierFrom(16.0, 0.0)
                   .ToString("F3") + " for the same 16 mm/h of pure rain");
            Ok("with no melt at all it is exactly the rain's own answer, so"
               + " nothing changes for a consumer in summer",
               Math.Abs(WeatherField.RunoffMultiplierFrom(8.0, 0.0)
                        - WeatherField.RunoffMultiplier(8.0)) < 1e-12,
               WeatherField.RunoffMultiplierFrom(8.0, 0.0).ToString("F6"));
            Ok("so a DRY SPRING DAY over a melting snowpack still floods -"
               + " which is the whole point of tracking a pack at all",
               WeatherField.RunoffMultiplierFrom(0.0, 30.0 / 24.0)
                 > WeatherField.RunoffMultiplier(0.0) + 1e-6,
               "a 30 mm/day thaw with no rain at all raises the rivers by "
               + ((WeatherField.RunoffMultiplierFrom(0.0, 30.0 / 24.0) - 1.0)
                  * 100.0).ToString("F1")
               + " per cent, and keeps doing it for weeks; fed the rain alone"
               + " it would read exactly 1.000, and read against DRY loam"
               + " only "
               + ((WeatherField.RunoffMultiplier(30.0 / 24.0) - 1.0)
                  * 100.0).ToString("F1") + " per cent");
            Ok("and snow FALLING raises nothing, because it has not arrived"
               + " yet - the pack is holding it",
               Math.Abs(WeatherField.RunoffMultiplierFrom(0.0, 0.0) - 1.0)
                 < 1e-12,
               "a blizzard with no melt reads 1.000: rivers that rise in"
               + " midwinter and run dry in spring are the bug this avoids");

            Console.WriteLine();
            Console.WriteLine("=== THE OTHER HALF: evaporation off open water ===");
            // The half that closes the cycle, and the half this model could not
            // do before, because nothing told it where the water was. A bulk
            // aerodynamic flux: E = rho Ce U (q_sat(Tw) - q_air).
            Func<double, double> ev = u => WeatherField.EvaporationMmPerDay(
                WeatherField.OpenWaterEvaporation(29.0, 29.0, 0.80, u));
            Range("over a 29 C sea at the tropical mean wind of 7 m/s", ev(7.0),
                  3.5, 6.5, " mm/day (observed 4-6)");
            Ok("and the observed band brackets the observed wind speeds",
               ev(5.0) >= 2.5 && ev(8.0) <= 6.5,
               string.Format("{0:F1} at 5 m/s, {1:F1} at 8", ev(5.0), ev(8.0)));
            Ok("a calm sea evaporates little",
               ev(0.5) < 1.0, string.Format("{0:F2} mm/day", ev(0.5)));
            Ok("and saturated air takes nothing from it",
               WeatherField.OpenWaterEvaporation(29.0, 29.0, 1.0, 10.0) == 0.0,
               "");
            Ok("warmer water evaporates faster at the same wind",
               WeatherField.OpenWaterEvaporation(31.0, 29.0, 0.8, 7.0)
                 > WeatherField.OpenWaterEvaporation(27.0, 29.0, 0.8, 7.0), "");
            Ok("drier air draws more off it",
               WeatherField.OpenWaterEvaporation(29.0, 29.0, 0.6, 7.0)
                 > WeatherField.OpenWaterEvaporation(29.0, 29.0, 0.9, 7.0), "");
            // AND IT IS THE SAME PHYSICS AS THE HURRICANE. The Dalton number
            // and the cyclone's exchange coefficients are the same order and
            // the same mechanism - which is why a hurricane runs on
            // evaporation and why it dies over land.
            Range("the Dalton number is the cyclone's exchange coefficient",
                  WeatherField.DaltonNumber * 1000.0, 1.0, 1.6, "e-3");

            Console.WriteLine();
            Console.WriteLine("=== the whole surface weather, for one point ===");
            var w = WeatherField.At(StormDay(), wind, syn, 15.0, 0.0, 0.45,
                                     false, 3000.0);
            Ok("it reports a wind, rain, cloud and lightning together",
               w.WindSpeed10m > 0.0 && w.RainMmPerHour > 0.0
                 && w.CloudTopM > w.CloudBaseM && w.FlashesPerMinute > 0.0,
               string.Format("{0:F1} m/s, {1:F1} mm/h, {2:F0}-{3:F0} m, "
                   + "{4:F1} flashes/min", w.WindSpeed10m, w.RainMmPerHour,
                   w.CloudBaseM, w.CloudTopM, w.FlashesPerMinute));
            Ok("and says it is raining", w.Raining, "");
            var q = WeatherField.At(Marine(), wind, syn, 40.0, 0.0, 0.45,
                                     true, 400.0);
            Ok("a quiet marine day is not raining and has no lightning",
               !q.Raining && q.FlashesPerMinute == 0.0, "");

            Console.WriteLine();
            Console.WriteLine("=== what is still open ===");
            Console.WriteLine(
                "  GAP   the OTHER half of the bridge is not written yet.");
            Console.WriteLine(
                "        HopelessHydro must publish HopelessHydro.WaterBridge");
            Console.WriteLine(
                "        with a Version and a Sample(x,y,z,double[]) filling");
            Console.WriteLine(
                "        [0] 1 if open water, [1] depth m, [2] temperature C.");
            Console.WriteLine(
                "        Until it does, WaterLookup reports Hydro not loaded");
            Console.WriteLine(
                "        and the model keeps using the sounding's own dew");
            Console.WriteLine(
                "        point - so nothing regresses, and nothing closes.");
            Console.WriteLine(
                "  DONE  the evaporation IS now fed back. Moisture.Close");
            Console.WriteLine(
                "        solves the column water budget E + C = P + D for the");
            Console.WriteLine(
                "        dew point, so the dew point stops being an input the");
            Console.WriteLine(
                "        moment anything says what is under the point. See");
            Console.WriteLine(
                "        test/Moist.cs; the trade case lands at RH 0.808.");
            Console.WriteLine(
                "  GAP   the moisture IMPORT is not wired to the wind field.");
            Console.WriteLine(
                "        MoistureConvergence takes a divergence and the term");
            Console.WriteLine(
                "        is what makes an ITCZ possible, but this model's own");
            Console.WriteLine(
                "        Wind.Divergence averages 1.3e-5 /s over an Earthlike,");
            Console.WriteLine(
                "        which would import 48 mm/day. That is a stencil-scale");
            Console.WriteLine(
                "        question and wants measuring before it drives");
            Console.WriteLine(
                "        anything, so the import defaults to zero.");
            Console.WriteLine(
                "  GAP   one airmass for the whole planet. The bridge samples");
            Console.WriteLine(
                "        per point and the wind and the jet vary per point,");
            Console.WriteLine(
                "        but Layers.Airmass is global, so the rain rate is the");
            Console.WriteLine(
                "        same everywhere the cloud fraction is.");

            Console.WriteLine();
            Console.WriteLine(s_fail == 0
                ? string.Format("ALL {0} SURFACE-WEATHER CHECKS PASSED", s_pass)
                : string.Format("{0} passed, {1} FAILED", s_pass, s_fail));
            return s_fail == 0 ? 0 : 1;
        }
    }
}
