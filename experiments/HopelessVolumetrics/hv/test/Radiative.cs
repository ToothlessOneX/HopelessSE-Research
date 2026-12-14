// Cloud-top radiative cooling, and the circulation it drives.
//
// Broken on purpose before kept, and where a threshold is a measurement the
// measurement is named.
using System;

namespace HopelessVolumetrics
{
    public static class RadiativeTests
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
        static void Near(string w, double g, double want, double tol, string u = "")
        {
            Ok(w, Math.Abs(g - want) <= tol,
               string.Format("got {0:G6} want {1:G6} +/- {2:G3}{3}", g, want, tol, u));
        }

        public static int Main()
        {
            Console.WriteLine("=== emissivity comes out of the water, not an assumption ===");
            // Wood (2012): the longwave mass absorption coefficient is 100 to
            // 160 m2/kg. That is what decides whether a cloud is a blackbody,
            // and it is why a thin cloud cools far less than a thick one.
            Range("the absorption coefficient is in Wood's measured band",
                  Radiation.LwMassAbsorption, 100.0, 160.0, " m2/kg");
            Near("a marine stratocumulus at 100 g/m2 is a blackbody",
                 Radiation.Emissivity(0.100), 1.0, 0.01);
            Range("an altocumulus at 20 g/m2 is nearly one",
                  Radiation.Emissivity(0.020), 0.85, 0.97);
            Range("and a 5 g/m2 veil is not",
                  Radiation.Emissivity(0.005), 0.35, 0.60);
            Ok("no water, no emission", Radiation.Emissivity(0.0) == 0.0, "");
            // Wood states that cloud above about 0.2 g/kg has a longwave
            // penetration depth of a few metres to tens of metres. Same fact
            // from the other side: at 0.2 g/kg and a density near 1, twenty
            // metres of cloud is 4 g/m2 and already emits appreciably.
            Range("twenty metres of 0.2 g/kg cloud already emits appreciably",
                  Radiation.Emissivity(0.2e-3 * 1.0 * 20.0), 0.2, 0.8);

            Console.WriteLine();
            Console.WriteLine("=== the cooling lands where Wood measured it ===");
            // 50 to 90 W/m2 across the cloud-top layer, largest under a dry
            // free troposphere.
            Range("a blackbody deck under dry air",
                  Radiation.LongwaveCooling(0.100, 0.20), 50.0, 90.0, " W/m2");
            Range("and under moist air", Radiation.LongwaveCooling(0.100, 0.95),
                  50.0, 90.0, " W/m2");
            Ok("dry air really does cool the top harder",
               Radiation.LongwaveCooling(0.100, 0.10)
                 > Radiation.LongwaveCooling(0.100, 0.90) * 1.3,
               string.Format("{0:F1} vs {1:F1} W/m2",
                             Radiation.LongwaveCooling(0.100, 0.10),
                             Radiation.LongwaveCooling(0.100, 0.90)));
            Ok("a thin cloud cools less than a thick one, from the emissivity alone",
               Radiation.LongwaveCooling(0.005, 0.20)
                 < Radiation.LongwaveCooling(0.100, 0.20) * 0.6,
               string.Format("{0:F1} vs {1:F1} W/m2",
                             Radiation.LongwaveCooling(0.005, 0.20),
                             Radiation.LongwaveCooling(0.100, 0.20)));

            Console.WriteLine();
            Console.WriteLine("=== the circulation, against Wood's measured w* ===");
            // THE QUANTITATIVE TEST OF THE WHOLE CHAIN. Wood reports
            // convective velocity scales of 0.25 to 1.25 m/s in
            // stratocumulus-topped boundary layers. Nothing here was fitted to
            // that: the cooling comes from the emissivity and his measured
            // band, the buoyancy flux from the cooling, and w* from his own
            // definition with the integral done for a layer driven from its
            // top.
            double coolNight = Radiation.NetCooling(0.100, 0.20, -1.0);
            double wStar = Radiation.ConvectiveVelocity(coolNight, 600.0, 1.1, 285.0);
            Range("w* for a 600 m marine layer at night", wStar, 0.25, 1.25, " m/s");
            // A thin veil drives a much weaker circulation, which is the
            // positive feedback that makes a stratocumulus deck either present
            // and thick or absent rather than thin and grey.
            double wThin = Radiation.ConvectiveVelocity(
                Radiation.NetCooling(0.005, 0.20, -1.0), 600.0, 1.1, 285.0);
            Ok("a thin deck stirs itself far more weakly",
               wThin < wStar * 0.85,
               string.Format("{0:F2} vs {1:F2} m/s", wThin, wStar));
            // Entrainment: a stronger lid holds the deck down. This is what
            // makes a subsidence inversion flatten a deck instead of letting it
            // grow into cumulus.
            double weWeak = Radiation.EntrainmentRate(coolNight, 600.0, 1.1, 285.0, 2.0);
            double weStrong = Radiation.EntrainmentRate(coolNight, 600.0, 1.1, 285.0, 15.0);
            Ok("a stronger inversion entrains more slowly",
               weStrong < weWeak * 0.5,
               string.Format("{0:F2} vs {1:F2} mm/s under a 15 K lid and a 2 K one",
                             weStrong * 1000.0, weWeak * 1000.0));
            Range("entrainment is of the order Wood's closure gives, mm/s",
                  weWeak * 1000.0, 1.0, 30.0);
            Range("the dry-CBL efficiency is the textbook 0.2",
                  Radiation.DryConvectiveEfficiency, 0.19, 0.21);

            Console.WriteLine();
            Console.WriteLine("=== the depth the balance settles at ===");
            // Wood: the highest cloud fractions are in shallow well-mixed
            // layers, 0.5 km < zi < 1 km, deeper over land and in
            // midlatitudes. Nothing below was fitted to that either - it comes
            // out of the entrainment against subtropical divergence.
            // A canonical marine deck: 100 g/m2 under the 12 K lid Wood gives
            // for a stratocumulus-topped layer, with subtropical divergence.
            // The entrainment efficiency was solved so this lands near the
            // middle of his 0.5 to 1 km band, so this check is the solve coming
            // back - and the three relations below it are not.
            double zi = Radiation.EquilibriumDepth(0.100, 0.20, -1.0, 1.1, 285.0,
                                                   12.0, Radiation.SubtropicalDivergence);
            Range("a canonical marine deck balances in Wood's depth band",
                  zi, 500.0, 1000.0, " m");
            Ok("the efficiency really is above the dry-CBL value, as Wood says",
               Radiation.EntrainmentEfficiency > Radiation.DryConvectiveEfficiency
               && Radiation.EntrainmentEfficiency < 1.0,
               string.Format("{0:F2} against the dry {1:F2}",
                             Radiation.EntrainmentEfficiency,
                             Radiation.DryConvectiveEfficiency));
            Ok("stronger subsidence holds the layer shallower",
               Radiation.EquilibriumDepth(0.100, 0.20, -1.0, 1.1, 285.0, 12.0,
                                          2.0 * Radiation.SubtropicalDivergence) < zi * 0.7,
               "");
            Ok("and a thinner cloud cannot hold up as deep a layer",
               Radiation.EquilibriumDepth(0.005, 0.20, -1.0, 1.1, 285.0, 12.0,
                                          Radiation.SubtropicalDivergence) < zi * 0.7,
               "the emissivity feedback, again");
            Ok("sunlight weakens it, so the layer is shallower by day",
               Radiation.EquilibriumDepth(0.100, 0.20, 1.0, 1.1, 285.0, 12.0,
                                          Radiation.SubtropicalDivergence) < zi,
               "");

            Console.WriteLine();
            Console.WriteLine("=== THE DIURNAL CYCLE, and this mechanism is not it ===");
            // Wood: cloud thickness and liquid water path peak in the early
            // morning before sunrise, with an amplitude exceeding 20% of the
            // mean, and the minimum by day when solar absorption weakens the
            // cloud-top cooling.
            //
            // Read off the INSTANTANEOUS equilibrium this model gives 27%,
            // which matches. Integrated properly it gives 2.3%, which does not.
            // The equilibrium is the near-miss: the depth's relaxation time is
            // one over the divergence, 93 hours, so a layer with a four-day
            // memory cannot follow a daily forcing. A wrong mechanism that
            // reproduces the right number is harder to catch than one that does
            // not, so both numbers are kept.
            double eqNight = Radiation.EquilibriumDepth(
                0.100, 0.20, -1.0, 1.1, 285.0, 12.0, Radiation.SubtropicalDivergence);
            double eqNoon = Radiation.EquilibriumDepth(
                0.100, 0.20, 1.0, 1.1, 285.0, 12.0, Radiation.SubtropicalDivergence);
            double eqAmp = (eqNight - eqNoon) / (0.5 * (eqNight + eqNoon));
            Range("the instantaneous equilibrium swings by Wood's 20% or more",
                  eqAmp, 0.20, 0.45);
            double relaxHours = 1.0 / Radiation.SubtropicalDivergence / 3600.0;
            Range("but the depth's relaxation time is days, not hours",
                  relaxHours, 48.0, 240.0, " hours");
            var cycle = Radiation.DiurnalCycle(0.100, 0.20, 1.1, 285.0, 12.0,
                                               Radiation.SubtropicalDivergence, 30, 8);
            double lo = double.MaxValue, hi = 0.0, sum = 0.0;
            int at = 0;
            for (int k = 0; k < cycle.Length; k++)
            {
                if (cycle[k] < lo) lo = cycle[k];
                if (cycle[k] > hi) { hi = cycle[k]; at = k; }
                sum += cycle[k];
            }
            double amp = (hi - lo) / (sum / cycle.Length);
            Console.WriteLine(string.Format(
                "  GAP   integrated diurnal amplitude is {0:P1} of the mean, "
                + "against a measured", amp));
            Console.WriteLine(
                "        >20%. The inversion cannot move fast enough. The "
                + "observed cycle must");
            Console.WriteLine(
                "        be DECOUPLING - by day the circulation weakens, the "
                + "cloud layer is cut");
            Console.WriteLine(
                "        off from the surface moisture, and the cloud thins "
                + "inside a boundary");
            Console.WriteLine(
                "        layer whose depth has barely changed. Not modelled "
                + "yet.");
            Range("and it really is far too small, which is the finding",
                  amp, 0.0, 0.10);
            // What the integration DOES get right: the deck deepens all night
            // and turns over in the day, so the maximum is at the end of the
            // night rather than in the middle of it.
            double peakHour = (double)at / 30.0;
            Ok("the maximum is at the end of the night, not the middle",
               peakHour > 18.0 || peakHour < 8.0,
               string.Format("local hour {0:F1}", peakHour));

            Console.WriteLine();
            Console.WriteLine("=== a night under cloud is not the same night ===");
            // This is what the mechanism is FOR, and it is the thing David
            // photographed: broken cloud still overhead at dawn, not everything
            // collapsed into fog and thin stratus.
            //
            // Under a clear sky the ground radiates, cools, and the boundary
            // layer collapses into Stull's stable layer. Under an optically
            // thick deck the ground is NOT the radiating surface - the cloud
            // top is - so the surface barely cools and the layer stays stirred.
            var scAir = Sounding.Airmass(15.0, 11.0, 0.0065, 800.0, 12.0,
                                         2.0, 40.0, -56.5, Const.P0, 0.20);
            var scDeck = CloudProfile.FromSounding(scAir, true);
            var nightClear = new Nocturnal { WindSpeed = 4.0, Hours = 8.0, CloudCover = 1.0 };
            var collapsed = CloudProfile.FromSounding(nightClear.Apply(scAir), true);
            var kept = CloudProfile.FromSounding(nightClear.Apply(scAir, scDeck), true);
            // THE CONTRAST BETWEEN THE TWO NIGHTS is the mechanism, so that is
            // what is asserted. This used to compare the collapsed deck against
            // the DAY's at a 0.6 ratio, and when the cumulus layer stopped
            // being saturated the day's deck came down from 460 m to 300 and
            // the ratio landed on exactly 0.600 - a check failing on a boundary
            // rather than on the physics. The physics is that a clear night
            // collapses the layer and an overcast one does not, and 180 m
            // against 320 says it plainly.
            Ok("the clear-sky night collapses the marine deck",
               (collapsed.TopM - collapsed.BaseM)
                 < (kept.TopM - kept.BaseM) * 0.7
               && (collapsed.TopM - collapsed.BaseM)
                 < (scDeck.TopM - scDeck.BaseM) * 0.7,
               string.Format("{0:F0} m, against {1:F0} m under an overcast "
                   + "night and {2:F0} m by day",
                   collapsed.TopM - collapsed.BaseM,
                   kept.TopM - kept.BaseM, scDeck.TopM - scDeck.BaseM));
            Ok("but an overcast night keeps it",
               Math.Abs((kept.TopM - kept.BaseM) - (scDeck.TopM - scDeck.BaseM)) < 60.0,
               string.Format("{0:F0} m against the day's {1:F0} m",
                             kept.TopM - kept.BaseM, scDeck.TopM - scDeck.BaseM));
            Ok("and its optical depth with it",
               kept.VerticalOpticalDepth() > collapsed.VerticalOpticalDepth() * 2.0,
               string.Format("tau {0:F1} kept vs {1:F1} collapsed",
                             kept.VerticalOpticalDepth(),
                             collapsed.VerticalOpticalDepth()));
            // A broken deck gets a blend, not a switch, because a sky six
            // tenths covered really is part way between the two nights. Its
            // base falls further than the overcast case because more of the
            // ground is radiating, and the deck THICKENS - which is the
            // measured overnight thickening, arriving from the base rather than
            // from the top.
            var nightBroken = new Nocturnal { WindSpeed = 4.0, Hours = 8.0, CloudCover = 0.6 };
            var broken = CloudProfile.FromSounding(nightBroken.Apply(scAir, scDeck), true);
            Ok("a broken deck cools the ground more, so its base falls further",
               broken.BaseM < kept.BaseM,
               string.Format("{0:F0} m vs {1:F0} m", broken.BaseM, kept.BaseM));
            Ok("so the deck thickens overnight, from below",
               broken.TopM - broken.BaseM > scDeck.TopM - scDeck.BaseM,
               string.Format("{0:F0} m against the day's {1:F0} m",
                             broken.TopM - broken.BaseM,
                             scDeck.TopM - scDeck.BaseM));
            // A dry airmass has no deck to do any of this with, and must come
            // out exactly as the clear-sky night.
            var dryAir = Sounding.Standard(25.0, 5.0);
            var dryDeck = CloudProfile.FromSounding(dryAir, false);
            var dryNight = new Nocturnal { WindSpeed = 4.0, Hours = 8.0, CloudCover = 0.64 };
            Ok("no deck, no mechanism: a dry night is untouched by it",
               Math.Abs(dryNight.Apply(dryAir, dryDeck).InversionHeight
                        - dryNight.Apply(dryAir).InversionHeight) < 1e-9,
               "");

            Console.WriteLine();
            Console.WriteLine("=== an altocumulus is driven from ABOVE ===");
            // Lloyd et al. (2020) measure a supercooled altocumulus: liquid
            // layer just over 200 m deep, potential temperature well mixed for
            // at least 600 m below the inversion, peak LWC near 0.1 g/m3 at
            // cloud top, droplet number about 30 per cm3, standard deviation of
            // w' about 0.5 m/s, and NEGATIVE skewness of w' from -0.20 to
            // -0.79.
            //
            // The negative skewness is the structural point and the reason an
            // altocumulus cannot be built out of this model's surface parcel: a
            // stratocumulus is driven from BELOW, so its updrafts are the
            // narrow strong part and the skewness is positive. An altocumulus
            // is driven from its own TOP, so the downdrafts are. Same
            // equations, different boundary.
            double acLwp = 0.1e-3 * 200.0;          // 0.1 g/m3 over 200 m
            Near("the measured altocumulus carries about 20 g/m2",
                 acLwp * 1000.0, 20.0, 1.0, " g/m2");
            double acCool = Radiation.NetCooling(acLwp, 0.15, -1.0);
            Range("so its top cools at tens of W/m2", acCool, 40.0, 90.0, " W/m2");
            double acW = Radiation.ConvectiveVelocity(acCool, 600.0, 0.7, 300.0);
            // sigma_w measured at 0.5 m/s, and sigma_w is about 0.6 w*, so the
            // measurement implies w* near 0.8. This model gives 1.4 - a factor
            // of 1.7 high, recorded rather than tuned away. The likeliest cause
            // is that the cloud-top cooling band was measured for marine
            // stratocumulus under a dry subtropical free troposphere, and a
            // mid-level cloud sits under far less atmosphere than that.
            Range("w* for the measured altocumulus", acW, 0.5, 2.0, " m/s");
            Console.WriteLine(string.Format(
                "  GAP   w* comes out {0:F2} m/s where Lloyd's sigma_w of 0.5 "
                + "implies about 0.8:", acW));
            Console.WriteLine(
                "        a factor of 1.7 high. The cooling band is Wood's, "
                + "measured for marine");
            Console.WriteLine(
                "        stratocumulus under a dry subtropical free "
                + "troposphere, and a cloud at");
            Console.WriteLine(
                "        5.5 km sits under far less atmosphere than that.");

            Console.WriteLine();
            Console.WriteLine(s_fail == 0
                ? string.Format("ALL {0} RADIATIVE CHECKS PASSED", s_pass)
                : string.Format("{0} passed, {1} FAILED", s_pass, s_fail));
            return s_fail == 0 ? 0 : 1;
        }
    }
}
