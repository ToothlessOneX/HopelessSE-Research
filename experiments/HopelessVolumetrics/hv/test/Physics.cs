// Checks the thermodynamics against published values, not against how it looks.
// If a number here disagrees with a textbook, the model is wrong, not the book.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    public static class PhysicsTests
    {
        static int s_pass, s_fail;

        static void Near(string what, double got, double want, double tol, string unit = "")
        {
            bool ok = Math.Abs(got - want) <= tol;
            if (ok) s_pass++; else s_fail++;
            Console.WriteLine(string.Format("  {0}  {1,-58} got {2,10:F4} want {3,10:F4} +/- {4:G3}{5}",
                ok ? "PASS" : "FAIL", what, got, want, tol, unit));
        }

        static void Range(string what, double got, double lo, double hi, string unit = "")
        {
            bool ok = got >= lo && got <= hi;
            if (ok) s_pass++; else s_fail++;
            Console.WriteLine(string.Format("  {0}  {1,-58} got {2,10:F4} want {3:G4}..{4:G4}{5}",
                ok ? "PASS" : "FAIL", what, got, lo, hi, unit));
        }

        public static int Main()
        {
            Console.WriteLine("=== saturation vapour pressure (Bolton 1980) ===");
            Near("es at 0 C is the triple-point value", Thermo.SaturationVapourPressure(0), 6.112, 0.01, " hPa");
            Near("es at 20 C", Thermo.SaturationVapourPressure(20), 23.4, 0.3, " hPa");
            Near("es at 30 C", Thermo.SaturationVapourPressure(30), 42.4, 0.5, " hPa");
            Near("es at -10 C", Thermo.SaturationVapourPressure(-10), 2.86, 0.1, " hPa");

            Console.WriteLine("=== dew point ===");
            Near("round trip: dew point of saturated air is the air temperature",
                 Thermo.DewPoint(17.3, 1.0), 17.3, 0.01, " C");
            Near("50% RH at 20 C gives the textbook 9.3 C dew point",
                 Thermo.DewPoint(20, 0.5), 9.3, 0.3, " C");

            Console.WriteLine("=== lapse rates ===");
            Near("dry adiabatic lapse rate g/cp", Const.DryLapse * 1000.0, 9.76, 0.02, " K/km");
            Range("moist lapse at 20 C, 1000 hPa (warm, lots of latent heat)",
                  Thermo.MoistLapseRate(20, 1000) * 1000.0, 4.0, 4.9, " K/km");
            Range("moist lapse at -10 C, 700 hPa (cold, approaches the dry rate)",
                  Thermo.MoistLapseRate(-10, 700) * 1000.0, 6.0, 7.6, " K/km");
            bool mono = Thermo.MoistLapseRate(-20, 700) > Thermo.MoistLapseRate(20, 1000);
            Console.WriteLine("  " + (mono ? "PASS" : "FAIL")
                + "  colder air condenses less, so its moist lapse is steeper");
            if (mono) s_pass++; else s_fail++;

            Console.WriteLine("=== cloud base (Espy) ===");
            Near("LCL for a 10 K spread", Thermo.LiftingCondensationLevel(25, 15), 1250, 1, " m");
            Near("LCL for saturated air is the ground", Thermo.LiftingCondensationLevel(15, 15), 0, 1e-9, " m");
            Near("125 m per K is the slope", Thermo.LiftingCondensationLevel(25, 24), 125, 1, " m");

            Console.WriteLine("=== condensed water in a lifted parcel ===");
            var s = Sounding.Standard(25, 15);
            var prof = Parcel.Lift(s, 6000, 20);
            double baseM = Parcel.CloudBase(s);
            Near("cloud base matches the LCL", baseM, 1250, 1, " m");

            // adiabatic LWC rises roughly linearly above base, ~1-2.5 g/m^3 per km
            double lwcAt500 = 0, lwcAt1000 = 0, maxLwc = 0;
            foreach (var l in prof)
            {
                if (Math.Abs(l.Height - (baseM + 500)) < 11) lwcAt500 = l.Lwc;
                if (Math.Abs(l.Height - (baseM + 1000)) < 11) lwcAt1000 = l.Lwc;
                if (l.Lwc > maxLwc) maxLwc = l.Lwc;
            }
            Range("LWC 500 m above base, g/m3", lwcAt500 * 1000.0, 0.4, 1.6, " g/m3");
            Range("LWC 1000 m above base, g/m3", lwcAt1000 * 1000.0, 0.7, 2.6, " g/m3");
            bool grows = lwcAt1000 > lwcAt500;
            Console.WriteLine("  " + (grows ? "PASS" : "FAIL")
                + "  water keeps condensing with height, so LWC grows above the base");
            if (grows) s_pass++; else s_fail++;
            Range("peak LWC is in the observed cumulus range", maxLwc * 1000.0, 0.25, 3.0, " g/m3");

            Console.WriteLine("=== entrainment ===");
            var sealed_ = Parcel.Lift(s, 6000, 20, 0.0);
            double maxSealed = 0; foreach (var l in sealed_) if (l.Lwc > maxSealed) maxSealed = l.Lwc;
            bool less = maxLwc < maxSealed;
            Console.WriteLine("  " + (less ? "PASS" : "FAIL")
                + string.Format("  mixing dry air in lowers LWC ({0:F2} < {1:F2} g/m3)",
                                maxLwc * 1000, maxSealed * 1000));
            if (less) s_pass++; else s_fail++;
            Range("entrained cloud holds a realistic fraction of adiabatic",
                  maxLwc / maxSealed, 0.2, 0.85, "");

            Console.WriteLine("=== optics, derived from the water (no tuning) ===");
            double sigma = Thermo.ExtinctionCoefficient(0.3e-3, 10e-6);
            Near("extinction for 0.3 g/m3 at 10 um effective radius", sigma, 0.045, 0.002, " /m");
            Range("optical depth of a 500 m cumulus", Thermo.OpticalDepth(0.3e-3, 10e-6, 500), 10, 40, "");
            Range("optical depth of a 3 km cumulonimbus at 2 g/m3",
                  Thermo.OpticalDepth(2.0e-3, 12e-6, 3000), 300, 1200, "");
            bool bigger = Thermo.ExtinctionCoefficient(0.3e-3, 5e-6) > Thermo.ExtinctionCoefficient(0.3e-3, 15e-6);
            Console.WriteLine("  " + (bigger ? "PASS" : "FAIL")
                + "  same water in smaller droplets is more opaque (more surface area)");
            if (bigger) s_pass++; else s_fail++;

            Console.WriteLine("=== the environment has a ceiling ===");
            var sd = Sounding.Standard(15, 10);
            Near("environment stops cooling at the tropopause", sd.EnvTempAt(20000), -56.5, 0.01, " C");
            // FOUR regimes, and every boundary between them was once wrong.
            //
            // The sub-cloud layer is a well-mixed boundary layer, so it follows
            // the DRY adiabat. This check used to assert 15 - 6.5 C at 1 km,
            // which was asserting a bug: a stable sub-cloud layer that ate every
            // parcel's energy before it reached its own cloud base.
            //
            // But the dry adiabat does NOT run all the way to the inversion,
            // and asserting that it did was asserting the NEXT bug. A boundary
            // layer with cumulus in it is stabilised by them, so above the
            // condensation level it lapses at the free-atmosphere rate. While
            // the dry adiabat ran to the lid, a plume on the moist adiabat was
            // 2 K warmer than its surroundings after 500 m, so every cloud in
            // the size distribution - down to 73 m across - rode to the lid and
            // filled it, and the whole population came out opaque.
            double lclSd = Thermo.LiftingCondensationLevel(15, 10);   // 625 m
            Near("the SUB-CLOUD layer is dry-adiabatic",
                 sd.EnvTempAt(400), 15 - Const.DryLapse * 400, 0.01, " C");
            Near("the CUMULUS layer above it lapses at EnvLapse, not the dry rate",
                 sd.EnvTempAt(1000),
                 15 - Const.DryLapse * lclSd - sd.EnvLapse * (1000 - lclSd),
                 0.01, " C");
            Near("and the free atmosphere above the lid lapses at EnvLapse",
                 sd.EnvTempAt(sd.InversionHeight + 1000),
                 15 - Const.DryLapse * lclSd
                    - sd.EnvLapse * (sd.InversionHeight - lclSd)
                    - 6.5 + sd.InversionStrength,
                 0.01, " C");
            // The sub-cloud layer really is steeper than the layer above it.
            // Break the LCL split and this is the check that notices.
            double gradBelow = (sd.EnvTempAt(0) - sd.EnvTempAt(lclSd * 0.8)) / (lclSd * 0.8);
            double gradAbove = (sd.EnvTempAt(lclSd * 1.2) - sd.EnvTempAt(1400))
                             / (1400 - lclSd * 1.2);
            bool steeper = gradBelow > gradAbove * 1.3;
            Console.WriteLine("  " + (steeper ? "PASS" : "FAIL")
                + string.Format("  sub-cloud layer is steeper than the cumulus layer "
                    + "({0:F2} vs {1:F2} K/km)", gradBelow * 1000, gradAbove * 1000));
            if (steeper) s_pass++; else s_fail++;
            bool capped = sd.EnvTempAt(30000) == sd.EnvTempAt(20000);
            Console.WriteLine("  " + (capped ? "PASS" : "FAIL")
                + "  it cannot cool without limit (removing this doubled CAPE)");
            if (capped) s_pass++; else s_fail++;

            Console.WriteLine("=== buoyancy and CAPE ===");
            // A parcel starting at the environment's own temperature in a standard
            // 6.5 K/km atmosphere is almost neutral - that air is nearly stable and
            // SHOULD produce next to no CAPE. Instability is what makes storms, so
            // the model has to respond to the environmental lapse rate, not to the
            // surface values alone. (My first version of this test expected hundreds
            // of J/kg from the standard atmosphere, which was the test being wrong.)
            double cape = Parcel.Cape(prof);
            Range("standard atmosphere is near-neutral, so CAPE is tiny", cape, 0, 60, " J/kg");

            // Instability is a property of the LAPSE RATE, not of warmth or
            // humidity. This was Sounding.Standard(30, 22) - warm, humid, and
            // still carrying the 6.5 K/km ICAO standard atmosphere above a 6 K
            // lid, which is a fair-weather-cumulus day whatever the surface
            // temperature. It produced a 780 m cloud and the test called the
            // model wrong. A real severe-weather sounding has a steep mid-level
            // lapse rate and a weak cap, so that is what this says now.
            // ... and a severe-weather day has a TRIGGER. A 2 m/s thermal
            // (the quiet-day default) could not break even this weak cap, so
            // the ascent died at 1,320 m while CAPE read 6,194 J/kg. That is
            // not a model failure, it is what a capped atmosphere does: the
            // energy is there and nothing has released it. Stull's table puts
            // ordinary triggering at around 60 J/kg of work.
            var unstable = Sounding.Airmass(30.0, 22.0, 0.0092, 1200.0, 3.0,
                                            Parcel.OrdinaryTrigger);
            unstable.EnvLapse = 0.0085;                 // steep, as on a storm day
            var uprof = Parcel.Lift(unstable, 12000, 20);
            double ucape = Parcel.Cape(uprof);
            // 30 C with a 22 C dew point under an 8.5 K/km lapse is an extreme
            // sounding, so an extreme number is the right answer here.
            Range("a steep lapse with humid surface air gives real CAPE", ucape, 500, 8000, " J/kg");

            var moderate = Sounding.Standard(28, 18);
            moderate.EnvLapse = 0.0075;
            var mprof = Parcel.Lift(moderate, 12000, 20);
            Range("a moderate summer sounding lands in the thunderstorm band",
                  Parcel.Cape(mprof), 300, 3500, " J/kg");
            bool responds = ucape > cape * 20.0;
            Console.WriteLine("  " + (responds ? "PASS" : "FAIL")
                + string.Format("  CAPE tracks instability ({0:F0} vs {1:F0} J/kg)", ucape, cape));
            if (responds) s_pass++; else s_fail++;

            // Against the operational thresholds researched earlier: >1000 J/kg is
            // thunderstorm territory, >2500 very unstable.
            Console.WriteLine(string.Format("        (that CAPE reads as: {0})",
                ucape < 1000 ? "weak" : ucape < 2500 ? "moderate - thunderstorms"
                : ucape < 3500 ? "very unstable" : "extreme"));
            double top = Parcel.CloudTop(prof, s);
            bool above = top > baseM;
            Console.WriteLine("  " + (above ? "PASS" : "FAIL")
                + string.Format("  cloud top {0:F0} m is above the base {1:F0} m", top, baseM));
            if (above) s_pass++; else s_fail++;

            Console.WriteLine("=== Stull's cap table comes back out of the energy sum ===");
            // Stull, Practical Meteorology, table 14-4. The model codes none of
            // these thresholds; it integrates w^2 += 2*B*dz. If the table drops
            // out anyway, the energy accounting is right.
            //   0 to 20 J/kg   weak cap, triggering easy
            //   20 to 60       moderate cap, best conditions for storms
            //   60 to 100      strong cap, needs an exceptional trigger
            //   over 100       intense cap, triggering unlikely
            double[] lids = { 2.0, 6.0, 12.0, 20.0 };
            double prevTop = double.MaxValue;
            bool monotone = true;
            foreach (double lid in lids)
            {
                var air = Sounding.Airmass(30.0, 22.0, 0.0092, 1200.0, lid,
                                           Parcel.OrdinaryTrigger);
                var pr = Parcel.Lift(air, 14000, 20);
                double cin = Parcel.Cin(pr);
                double tp = Parcel.CloudTop(pr, air);
                Console.WriteLine(string.Format(
                    "        {0,4:F0} K lid -> CIN {1,6:F1} J/kg, top {2,6:F0} m", lid, cin, tp));
                if (tp > prevTop + 1.0) monotone = false;
                prevTop = tp;
            }
            Console.WriteLine("  " + (monotone ? "PASS" : "FAIL")
                + "  a stronger cap never gives a taller cloud");
            if (monotone) s_pass++; else s_fail++;
            {
                // WHERE THE CAP STARTS WINNING.
                //
                // Honest about what this proves: the trigger is SET to Stull's
                // 60 J/kg, so a cap costing more than that holding is not a
                // surprise. What it checks is that the two accountings agree -
                // CIN is a separate integral over the sounding's negative area,
                // while the ascent is an energy walk that also banks buoyancy
                // gained below the cap. They could easily disagree by a factor,
                // and then the model would break caps at the wrong strength.
                // Measured transition: a 53 J/kg cap breaks, a 68 J/kg cap holds.
                double lastBroken = 0.0, firstHeld = double.MaxValue;
                for (double lid = 1.0; lid <= 9.0; lid += 0.5)
                {
                    var air = Sounding.Airmass(30.0, 22.0, 0.0092, 1200.0, lid,
                                               Parcel.OrdinaryTrigger);
                    var pr = Parcel.Lift(air, 14000, 20);
                    double cin = Parcel.Cin(pr);
                    if (Parcel.CloudTop(pr, air) > 6000.0) lastBroken = cin;
                    else if (cin < firstHeld) firstHeld = cin;
                }
                Console.WriteLine(string.Format(
                    "        breaks up to {0:F0} J/kg, holds from {1:F0} J/kg",
                    lastBroken, firstHeld));
                bool band = lastBroken > 40.0 && lastBroken <= 60.0
                            && firstHeld > 60.0 && firstHeld < 110.0;
                Console.WriteLine("  " + (band ? "PASS" : "FAIL")
                    + "  the cap wins right around Stull's 60 J/kg, from both sides");
                if (band) s_pass++; else s_fail++;

                // And a quiet airmass day, with only a 2 m/s thermal, cannot
                // break a cap that an ordinary trigger walks through.
                var quiet = Sounding.Airmass(30.0, 22.0, 0.0092, 1200.0, 4.0, 2.0);
                var trig = Sounding.Airmass(30.0, 22.0, 0.0092, 1200.0, 4.0,
                                            Parcel.OrdinaryTrigger);
                var qp = Parcel.Lift(quiet, 14000, 20);
                var tp2 = Parcel.Lift(trig, 14000, 20);
                double qTop = Parcel.CloudTop(qp, quiet);
                double tTop = Parcel.CloudTop(tp2, trig);
                bool needsTrigger = tTop > qTop * 3.0;
                Console.WriteLine("  " + (needsTrigger ? "PASS" : "FAIL")
                    + string.Format("  the same air needs a trigger to storm"
                        + " ({0:F0} m untriggered, {1:F0} m triggered)", qTop, tTop));
                if (needsTrigger) s_pass++; else s_fail++;
            }

            Console.WriteLine("=== stratiform vs cumuliform falls out of the lid ===");
            double formStable = Parcel.Cumuliform(prof, s);
            double formUnstable = Parcel.Cumuliform(uprof, unstable);
            // Not "is the air buoyant" - inside a mixed layer it nearly always
            // is. The question is whether the cloud got out of the boundary
            // layer, because air trapped under a lid can only spread sideways.
            Range("capped air makes a flat sheet, not a tower", formStable, 0.0, 0.35, "");
            Range("unstable air builds vertically", formUnstable, 0.5, 1.0, "");
            bool split = formUnstable > formStable;
            Console.WriteLine("  " + (split ? "PASS" : "FAIL")
                + string.Format("  cloud FORM is a consequence of the cap ({0:F2} vs {1:F2})",
                                formUnstable, formStable));
            if (split) s_pass++; else s_fail++;
            Console.WriteLine(string.Format("        stable air  -> base {0:F0} m, top {1:F0} m, form {2:F2}",
                baseM, top, formStable));
            Console.WriteLine(string.Format("        unstable    -> base {0:F0} m, top {1:F0} m, form {2:F2}",
                Parcel.CloudBase(unstable), Parcel.CloudTop(uprof, unstable), formUnstable));

            var dry = Sounding.Standard(25, 2);   // big spread, dry air
            Range("drier air puts the cloud base much higher",
                  Parcel.CloudBase(dry), 2500, 3000, " m");

            Console.WriteLine();
            Console.WriteLine(s_fail == 0
                ? string.Format("ALL {0} PHYSICS CHECKS PASSED", s_pass)
                : string.Format("{0} passed, {1} FAILED", s_pass, s_fail));
            return s_fail == 0 ? 0 : 1;
        }
    }
}
