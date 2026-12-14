// A tropical cyclone as a heat engine, against measured numbers.
using System;

namespace HopelessVolumetrics
{
    public static class CycloneTests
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

        public static int Main()
        {
            var syn = Synoptic.Earthlike();
            var wind = WindProfile.Default(8.0, 0.7);

            Console.WriteLine("=== the Carnot efficiency, with To in the DENOMINATOR ===");
            // Emanuel's form is (Ts - To)/To, not the (Ts - To)/Ts a
            // thermodynamics course writes for an engine. The difference is a
            // factor Ts/To, which for a 300 K sea and a 200 K outflow is 1.5 -
            // not a rounding. It is To because the cycle's work is done against
            // surface drag in the inflow and the normalisation that falls out
            // of the angular momentum budget is the cold reservoir.
            double eff = Cyclones.Efficiency(29.0, -70.0);
            Range("efficiency of a 29 C sea against a -70 C outflow", eff,
                  0.40, 0.55);
            double naive = (29.0 - (-70.0)) / (29.0 + 273.15);
            Ok("and it is larger than the naive (Ts-To)/Ts by about Ts/To",
               eff > naive * 1.3,
               string.Format("{0:F3} against {1:F3}", eff, naive));
            Ok("a sea no warmer than the outflow is no engine at all",
               Cyclones.Efficiency(-70.0, -70.0) == 0.0, "");

            Console.WriteLine();
            Console.WriteLine("=== the fuel is LATENT, almost all of it ===");
            // k0* - k = cp(Ts - Ta) + L(q0* - qa). A 1 K air-sea temperature
            // difference is 1,000 J/kg; 20 per cent subsaturation at 29 C is
            // about 13,000. A hurricane runs on evaporation.
            double dis = Cyclones.Disequilibrium(29.0, 29.0,
                Thermo.DewPoint(29.0, 0.80), Const.P0);
            Range("disequilibrium over a 29 C sea at 80% humidity", dis,
                  10000.0, 16000.0, " J/kg");
            Ok("the latent term dwarfs a whole kelvin of sensible heat",
               dis > 5.0 * Const.Cpd * 1.0,
               string.Format("{0:F0} J/kg against {1:F0} for 1 K",
                             dis, Const.Cpd * 1.0));
            Ok("saturated air over the sea is no fuel at all",
               Cyclones.Disequilibrium(29.0, 29.0, 29.0, Const.P0) < 1.0, "");
            Ok("and drier air is more fuel",
               Cyclones.Disequilibrium(29.0, 29.0,
                   Thermo.DewPoint(29.0, 0.70), Const.P0) > dis, "");

            Console.WriteLine();
            Console.WriteLine("=== potential intensity, against the observed bound ===");
            // At the humidity the tropical marine boundary layer actually has -
            // about 80 per cent, not the 91 I first fed it - the bound comes
            // out 73 m/s over a 26.5 C sea and 89 over a 32 C one. Observed
            // potential intensity over the warmest water is 80 to 90 m/s, and
            // the strongest storm ever measured, Patricia in 2015, reached 95.
            Func<double, double> pi = sst => Cyclones.PotentialIntensity(
                sst, -70.0, sst, Thermo.DewPoint(sst, 0.80), Const.P0);
            Range("over a 26.5 C sea, the threshold temperature", pi(26.5),
                  60.0, 85.0, " m/s");
            Range("over a 29 C sea", pi(29.0), 70.0, 92.0, " m/s");
            Range("over an exceptionally warm 32 C sea", pi(32.0), 80.0, 100.0,
                  " m/s");
            Ok("and none of them exceeds the strongest storm ever measured",
               pi(32.0) <= Cyclones.ObservedStrongestMs,
               string.Format("{0:F0} against Patricia's {1:F0} m/s",
                             pi(32.0), Cyclones.ObservedStrongestMs));
            Ok("warmer water is a stronger bound, monotonically",
               pi(31.0) > pi(29.0) && pi(29.0) > pi(26.5), "");
            // THE LARGEST UNCERTAINTY IN THE CALCULATION, said plainly: the
            // exchange-coefficient ratio enters as a square root and the
            // literature spans 0.5 to 1.
            double hi = Cyclones.PotentialIntensity(29.0, -70.0, 29.0,
                Thermo.DewPoint(29.0, 0.80), Const.P0, 1.0);
            double lo = Cyclones.PotentialIntensity(29.0, -70.0, 29.0,
                Thermo.DewPoint(29.0, 0.80), Const.P0, 0.5);
            Range("the Ck/Cd span is a factor 1.41 in the wind", hi / lo,
                  1.38, 1.44, "x");

            Console.WriteLine();
            Console.WriteLine("=== THE GATES, and the belt that emerges from them ===");
            // Three observational thresholds: a sea at 26.5 C or warmer over a
            // mixed layer at least 50 m deep; at least 5 degrees from the
            // equator, because without Coriolis there is nothing to turn the
            // inflow; and less than about 10 m/s of shear between 850 and
            // 250 hPa.
            Range("the sea-temperature threshold", Cyclones.MinSeaTempC,
                  26.0, 27.0, " C");
            Range("the equatorial exclusion", Cyclones.MinLatitudeDeg,
                  4.0, 6.0, " degrees");
            Range("the shear limit", Cyclones.MaxShearMs, 8.0, 12.0, " m/s");
            var atEquator = Cyclones.AssessAt(syn, wind, 1.0, 0.0, 29.0);
            Ok("on the equator a cyclone is impossible however warm the sea",
               !atEquator.Possible && !atEquator.FarEnoughFromEquator
                 && atEquator.PotentialIntensity > 50.0,
               string.Format("potential {0:F0} m/s and still impossible",
                             atEquator.PotentialIntensity));
            var cold = Cyclones.AssessAt(syn, wind, 15.0, 0.0, 22.0);
            Ok("and over cold water it is impossible too",
               !cold.Possible && !cold.SeaWarmEnough, "");
            var shallow = Cyclones.AssessAt(syn, wind, 15.0, 0.0, 29.0, 0.80,
                                            20.0);
            Ok("a warm but SHALLOW layer is not enough - it mixes out",
               !shallow.Possible,
               string.Format("{0:F0} m of warm water against a {1:F0} m minimum",
                             20.0, Cyclones.MinWarmLayerM));

            // THE BELT. Sea temperature from Synoptic, shear from the jet, and
            // the band between them is not put in anywhere.
            int lowEdge = -1, highEdge = -1;
            for (int lat = 0; lat <= 70; lat += 1)
            {
                var c = Cyclones.AssessAt(syn, wind, lat, 0.0, 29.0);
                if (c.Possible)
                { if (lowEdge < 0) lowEdge = lat; highEdge = lat; }
            }
            Range("the belt's equatorward edge", lowEdge, 4.0, 8.0, " degrees");
            Range("and its poleward edge", highEdge, 15.0, 30.0, " degrees");
            Ok("which is the observed genesis band, from two fields built for "
               + "other reasons",
               lowEdge >= 4 && highEdge <= 30,
               string.Format("{0} to {1} degrees; observed genesis is 5 to 20-25",
                             lowEdge, highEdge));
            // The two edges are set by DIFFERENT mechanisms, which is the test
            // that neither was tuned to produce the band.
            var eq = Cyclones.AssessAt(syn, wind, 2.0, 0.0, 29.0);
            var pole = Cyclones.AssessAt(syn, wind, 25.0, 0.0, 29.0);
            Ok("the equatorward edge is Coriolis, not temperature",
               !eq.FarEnoughFromEquator && eq.SeaWarmEnough, "");
            Ok("and the poleward edge is temperature, not Coriolis",
               pole.FarEnoughFromEquator && !pole.SeaWarmEnough,
               string.Format("{0:F1} C at 25 degrees",
                             syn.Temperature(25.0, 0.0, 29.0)));
            // And the jet adds a third barrier in the midlatitudes, measured.
            var mid = Cyclones.AssessAt(syn, wind, 40.0, 0.0, 29.0);
            Ok("and the jet shears the midlatitudes out on top of that",
               !mid.ShearLowEnough && mid.ShearMs > Cyclones.MaxShearMs,
               string.Format("{0:F1} m/s of shear at 40 degrees", mid.ShearMs));
            var trop = Cyclones.AssessAt(syn, wind, 12.0, 0.0, 29.0);
            Ok("while the tropics are quiet enough",
               trop.ShearLowEnough,
               string.Format("{0:F1} m/s at 12 degrees", trop.ShearMs));

            Console.WriteLine();
            Console.WriteLine("=== intensity and pressure ===");
            Range("a possible storm reaches hurricane force",
                  trop.PotentialIntensity * Cyclones.TypicalFractionOfPotential,
                  Cyclones.CategoryWind[0], 90.0, " m/s");
            Ok("and is a major hurricane over this sea",
               trop.SaffirSimpson >= 3,
               "category " + trop.SaffirSimpson.ToString());
            Ok("the Saffir-Simpson ladder is ordered and starts at 33 m/s",
               Cyclones.Category(30.0) == 0 && Cyclones.Category(35.0) == 1
                 && Cyclones.Category(75.0) == 5, "");
            // The pressure relation, and its error, recorded.
            double tip = Cyclones.CentralPressure(85.0, 27.0);
            double pat = Cyclones.CentralPressure(95.0, 27.0);
            Range("Tip's 85 m/s gives a central pressure of", tip,
                  915.0, 940.0, " hPa (measured 870)");
            Ok("so cyclostrophic balance UNDERSTATES the deficit by about a "
               + "third in the strongest storms",
               (Const.P0 - tip) < (Const.P0 - Cyclones.ObservedLowestPressureHpa)
                 && (Const.P0 - tip)
                   > 0.5 * (Const.P0 - Cyclones.ObservedLowestPressureHpa),
               string.Format("{0:F0} hPa of deficit against the {1:F0} measured",
                   Const.P0 - tip,
                   Const.P0 - Cyclones.ObservedLowestPressureHpa));
            Ok("a stronger storm is a deeper low",
               pat < tip, string.Format("{0:F0} against {1:F0} hPa", pat, tip));
            Ok("and no wind is no low",
               Math.Abs(Cyclones.CentralPressure(0.0) - Const.P0) < 1e-9, "");

            Console.WriteLine();
            Console.WriteLine("=== what is still open ===");
            Console.WriteLine(
                "  GAP   the pressure comes from cyclostrophic balance with a");
            Console.WriteLine(
                "        1/r wind profile, and understates the record storms'");
            Console.WriteLine(
                "        deficit by about a third: 95 hPa against Tip's 140,");
            Console.WriteLine(
                "        119 against Patricia's 138. The real profile is");
            Console.WriteLine(
                "        steeper inside the eyewall and the eye is warm-cored.");
            Console.WriteLine(
                "  GAP   Ck/Cd is the largest uncertainty and it is not");
            Console.WriteLine(
                "        resolved: 1.0 and 0.5 are both defended in the");
            Console.WriteLine(
                "        literature and they differ by 1.41 in the wind.");
            Console.WriteLine(
                "  GAP   nothing here is a STORM yet - no eye, no radius of");
            Console.WriteLine(
                "        maximum wind, no track, no spin-up time. This is the");
            Console.WriteLine(
                "        bound and the gates, which is what thermodynamics can");
            Console.WriteLine(
                "        give without simulating the vortex.");
            Console.WriteLine(
                "  GAP   the 50 m warm-layer depth is an INPUT. A real cyclone");
            Console.WriteLine(
                "        mixes the ocean under itself and cools its own fuel,");
            Console.WriteLine(
                "        which is why slow storms weaken. No ocean here.");

            Console.WriteLine();
            Console.WriteLine(s_fail == 0
                ? string.Format("ALL {0} CYCLONE CHECKS PASSED", s_pass)
                : string.Format("{0} passed, {1} FAILED", s_pass, s_fail));
            return s_fail == 0 ? 0 : 1;
        }
    }
}
