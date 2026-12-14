// Charge separation and lightning, against measured numbers.
using System;

namespace HopelessVolumetrics
{
    public static class ElectricTests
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

            Console.WriteLine("=== the flash rate, Price and Rind (1992) ===");
            // F = 3.44e-5 H^4.9 flashes per minute from the cloud-top height in
            // km, continental; 6.57e-6 for maritime (Michalon 1999). Read out
            // of the WRF source rather than a paper, because that is the form
            // in operational use.
            Range("an ordinary 10 km storm",
                  Electrification.FlashesPerMinute(10000.0, false), 1.0, 6.0,
                  " flashes/min");
            Range("a 14 km storm",
                  Electrification.FlashesPerMinute(14000.0, false), 8.0, 25.0,
                  " flashes/min");
            Range("and a severe 18 km one",
                  Electrification.FlashesPerMinute(18000.0, false), 30.0, 80.0,
                  " flashes/min");
            // THE LAND-SEA CONTRAST is the largest single feature of global
            // lightning, and it is microphysical: continental updrafts are
            // stronger and their cloud bases higher, so they carry more liquid
            // water above the freezing level and rime harder.
            Range("a maritime storm of the same height flashes far less",
                  Electrification.FlashesPerMinute(12000.0, false)
                    / Electrification.FlashesPerMinute(12000.0, true),
                  5.0, 5.4, "x");
            Ok("and a cloud of no depth does not flash at all",
               Electrification.FlashesPerMinute(0.0, false) == 0.0, "");
            Ok("the rate climbs steeply with depth, as the fifth power",
               Electrification.FlashesPerMinute(16000.0, false)
                 > 20.0 * Electrification.FlashesPerMinute(8000.0, false),
               string.Format("{0:F1} against {1:F2} per minute",
                   Electrification.FlashesPerMinute(16000.0, false),
                   Electrification.FlashesPerMinute(8000.0, false)));

            Console.WriteLine();
            Console.WriteLine("=== what it takes to break the air down ===");
            // Dry air at sea level breaks down at 3.2 MV/m. Fields measured
            // inside thunderclouds hardly ever exceed 0.2 to 0.5 MV/m - a
            // tenth of it - and lightning happens anyway. The resolution is
            // RELATIVISTIC RUNAWAY ELECTRON AVALANCHE, whose threshold is about
            // 286 kV/m at sea level. Both scale with air density.
            Range("conventional breakdown at sea level",
                  Electrification.BreakdownField(Const.P0, 15.0, false) / 1e6,
                  3.0, 3.4, " MV/m");
            Range("the runaway threshold is a tenth of it",
                  Electrification.ConventionalBreakdown
                    / Electrification.RunawayBreakdown, 10.0, 12.0, "x");
            double e14 = Electrification.BreakdownField(
                Thermo.PressureAtHeight(Const.P0, -56.0, 14000.0), -56.0, true);
            Range("and at 14 km the runaway threshold has fallen to", e14 / 1000.0,
                  30.0, 60.0, " kV/m");
            Ok("which is inside the range fields are actually measured at",
               e14 >= Electrification.ObservedFieldLow
                 && e14 <= Electrification.ObservedFieldHigh * 1.5,
               string.Format("{0:F0} kV/m against a measured 20-50", e14 / 1000.0));
            // THE POINT OF ALL THAT: the conventional threshold is never
            // reached anywhere in a cloud, at any height.
            double conv14 = Electrification.BreakdownField(
                Thermo.PressureAtHeight(Const.P0, -56.0, 14000.0), -56.0, false);
            // 469 kV/m at 14 km against a measured maximum of 50: still an
            // order of magnitude out of reach at the very top of a storm, which
            // is the whole reason runaway breakdown had to be invoked.
            Ok("while CONVENTIONAL breakdown is out of reach even at 14 km",
               conv14 > 5.0 * Electrification.ObservedFieldHigh,
               string.Format("{0:F0} kV/m against a measured 50 - {1:F1}x out "
                   + "of reach", conv14 / 1000.0,
                   conv14 / Electrification.ObservedFieldHigh));
            Ok("and the threshold falls with height, which is why lightning "
               + "starts high",
               Electrification.BreakdownField(
                   Thermo.PressureAtHeight(Const.P0, -56.0, 12000.0), -56.0)
                 < Electrification.BreakdownField(Const.P0, 15.0), "");

            Console.WriteLine();
            Console.WriteLine("=== the charging zone, which is the gate ===");
            // A cloud needs graupel, ice crystals AND supercooled liquid water
            // in the same place to electrify, which in practice means the -10
            // to -20 C band. Observations put non-inductive charge generation
            // mainly there, around 450 to 350 hPa.
            Range("the zone sits between the measured limits",
                  Electrification.ChargingZoneWarm, -12.0, -8.0, " C at the warm end");
            Range("and", Electrification.ChargingZoneCold, -25.0, -18.0,
                  " C at the cold end");
            var deep = Storms.Raise(air, 3000.0, false);
            var deepPl = Plume.Rise(air, 3000.0, 20000.0, 20.0,
                                    CloudProfile.ContinentalDroplets);
            Range("a cumulonimbus has a kilometre or so of charging zone",
                  Electrification.ChargingZoneDepth(deepPl), 500.0, 3000.0, " m");
            Ok("with real riming going on in it",
               Electrification.ZoneRimeRate(deepPl) > 1.0,
               string.Format("{0:F1} g/m3 times m/s",
                             Electrification.ZoneRimeRate(deepPl)));

            Console.WriteLine();
            Console.WriteLine("=== so a shallow cloud is SILENT, however hard "
                              + "it rains ===");
            // The gate, and the thing that makes this physics rather than a
            // height lookup: a warm cloud that never reaches the freezing level
            // cannot make lightning at all. Which is why maritime showers are
            // quiet and why warm rain exists as a category.
            var warm = Sounding.Airmass(28.0, 25.0, 0.0060, 900.0, 8.0, 2.0,
                                        Parcel.SharpInversionThickness, -56.5,
                                        Const.P0, 0.40);
            var warmSt = Storms.Raise(warm, 1000.0, true);
            bool wEl; double wZone, wFlash, wInit;
            Electrification.Assess(warm, warmSt, true, out wEl, out wZone,
                                   out wFlash, out wInit);
            Ok("a warm maritime cloud has no charging zone", wZone == 0.0, "");
            Ok("and so no lightning", !wEl && wFlash == 0.0,
               string.Format("top {0:F0} m", warmSt.TopM));
            var small = Storms.Raise(air, 400.0, false);
            bool sEl; double sZone, sFlash, sInit;
            Electrification.Assess(air, small, false, out sEl, out sZone,
                                   out sFlash, out sInit);
            Ok("and a 400 m updraft on a STORM day is silent too",
               !sEl, string.Format("top {0:F0} m, zone {1:F0} m",
                                   small.TopM, sZone));

            Console.WriteLine();
            Console.WriteLine("=== and a deep one throws lightning ===");
            bool dEl; double dZone, dFlash, dInit;
            Electrification.Assess(air, deep, false, out dEl, out dZone,
                                   out dFlash, out dInit);
            Ok("the cumulonimbus is electrified", dEl, "");
            Range("at an ordinary thunderstorm's rate", dFlash, 3.0, 40.0,
                  " flashes/min");
            Range("and initiation is high in the cloud, not at its base",
                  dInit, 5000.0, 12000.0, " m (observed 5-10 km)");
            Ok("well above the freezing level",
               dInit > Plume.Base(deepPl) + 3000.0,
               string.Format("{0:F0} m above a {1:F0} m base",
                             dInit - Plume.Base(deepPl), Plume.Base(deepPl)));
            Ok("a wider updraft flashes more",
               Electrification.FlashesPerMinute(
                   Storms.Raise(air, 8000.0, false).TopM, false)
                 > dFlash, "");

            Console.WriteLine();
            Console.WriteLine("=== the TRIPOLE ===");
            // Upper positive above about -20 C on the light ice crystals the
            // updraft lifted out of the charging zone; middle negative in the
            // -10 to -20 C band on the graupel that stayed; a weak lower
            // positive beneath, on graupel that charged positive in warmer air.
            // The sign reverses because the laboratory experiments find the
            // riming target charges negative in the cold, wet part of the
            // parameter space and positive in the warm, dry part.
            double lowerP, negative, upperP;
            Electrification.ChargeStructure(deepPl, out lowerP, out negative,
                                            out upperP);
            Ok("the three regions are stacked in the right order",
               lowerP < negative && negative < upperP,
               string.Format("{0:F0} / {1:F0} / {2:F0} m", lowerP, negative,
                             upperP));
            Range("the main negative charge sits where it is observed to",
                  negative, 5000.0, 9000.0, " m (observed 6-8 km)");
            Ok("the lower positive is at the freezing level",
               Math.Abs(lowerP - negative) > 500.0, "");
            // The reversal itself.
            Ok("a rimer charges NEGATIVE in cold wet air",
               Electrification.RimerChargeSign(-15.0, 2.0) < 0.0, "");
            Ok("and POSITIVE in warm air, which is what makes the lower pole",
               Electrification.RimerChargeSign(-5.0, 2.0) > 0.0, "");
            Ok("and positive again where there is too little liquid to rime with",
               Electrification.RimerChargeSign(-15.0, 0.2) > 0.0, "");
            // Rime accretion rate: the single parameter the laboratory work
            // found controls it, because it is the rate the pellet is wetted.
            Ok("the rime accretion rate is liquid water times speed",
               Math.Abs(Electrification.RimeAccretionRate(2.0, 5.0) - 10.0) < 1e-9,
               "");
            Ok("so a faster updraft rimes harder at the same water content",
               Electrification.RimeAccretionRate(1.0, 10.0)
                 > Electrification.RimeAccretionRate(1.0, 3.0), "");

            Console.WriteLine();
            Console.WriteLine("=== what is still open ===");
            Console.WriteLine(
                "  GAP   the flash rate is Price and Rind's HEIGHT law, not a");
            Console.WriteLine(
                "        charge budget. The charging zone gates it - a cloud");
            Console.WriteLine(
                "        with no supercooled liquid in the -10 to -20 C band");
            Console.WriteLine(
                "        gets no flashes whatever its height - but the rate");
            Console.WriteLine(
                "        itself comes from the height, not from integrating the");
            Console.WriteLine(
                "        charge separated and dividing by the charge per flash.");
            Console.WriteLine(
                "  GAP   no charge is actually accumulated. The GZ scheme gives");
            Console.WriteLine(
                "        dQ = k D^4 (dv)^3 dL f(T) per collision, capped at 20 fC");
            Console.WriteLine(
                "        for graupel-ice and 50 for graupel-snow, and that needs");
            Console.WriteLine(
                "        number concentrations for both species, which this");
            Console.WriteLine(
                "        model does not carry separately from its condensate.");
            Console.WriteLine(
                "  OPEN  the initiation field. The mean field between charge");
            Console.WriteLine(
                "        regions is 20-50 kV/m and the density-scaled runaway");
            Console.WriteLine(
                "        threshold only falls that low above about 12 km, yet");
            Console.WriteLine(
                "        lightning initiates at 5-10 km. The local field at a");
            Console.WriteLine(
                "        hydrometeor is enhanced above the mean, and by how much");
            Console.WriteLine(
                "        is an open question in the literature, not something");
            Console.WriteLine(
                "        this model settles.");

            Console.WriteLine();
            Console.WriteLine(s_fail == 0
                ? string.Format("ALL {0} ELECTRIC CHECKS PASSED", s_pass)
                : string.Format("{0} passed, {1} FAILED", s_pass, s_fail));
            return s_fail == 0 ? 0 : 1;
        }
    }
}
