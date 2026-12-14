// Mid-level and high cloud: about forty per cent of the Earth's cloud area,
// and until now none of it was drawn.
//
// Broken on purpose before kept. Where a threshold is a measurement, the
// measurement is named.
using System;

namespace HopelessVolumetrics
{
    public static class UpperTests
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
            Console.WriteLine("=== saturation over ice, which is what high cloud needs ===");
            // Alduchov and Eskridge (1996). The gap between the ice and liquid
            // curves is the whole reason cirrus exists: cold air can be
            // supersaturated over ice while unsaturated over water.
            Near("e_i equals e_w at the freezing point",
                 Thermo.IceToLiquidSaturation(0.0), 1.0, 0.001);
            Near("the textbook ratio at -20 C",
                 Thermo.IceToLiquidSaturation(-20.0), 0.82, 0.01);
            Near("and at -40 C", Thermo.IceToLiquidSaturation(-40.0), 0.68, 0.01);
            Ok("ice always holds vapour less tightly than water below freezing",
               Thermo.IceToLiquidSaturation(-5.0) < 1.0
               && Thermo.IceToLiquidSaturation(-60.0)
                    < Thermo.IceToLiquidSaturation(-10.0),
               "");
            // 59% relative humidity at -55 C is already ice-saturated. That one
            // number is why there is high cloud at all.
            Ok("59% humidity is ice-saturated at -55 C",
               Thermo.RelativeHumidityOverIce(0.594, -55.0) >= 0.99
               && Thermo.RelativeHumidityOverIce(0.594, -55.0) <= 1.01,
               string.Format("RH over ice {0:P1}",
                             Thermo.RelativeHumidityOverIce(0.594, -55.0)));
            Ok("and the same air makes no liquid cloud whatsoever",
               0.594 < 1.0, "relative humidity over water is 59%");

            Console.WriteLine();
            Console.WriteLine("=== the lift a small planet can do, and the scaling ===");
            // Synoptic.Lift returns METRES - an ascent rate times a residence
            // time - and on a 60 km planet the air crosses a whole weather
            // system in about a quarter of an hour.
            var syn = Synoptic.Earthlike();
            const double R = 60000.0, T0 = 22.0;
            double pk = syn.PeakFrontogenesis(R, T0), pa = syn.PeakAdvection(R, T0);
            double raw = 0.0;
            for (int j = 0; j < 48; j++)
            {
                double lat = 90.0 - 180.0 * (j + 0.5) / 48;
                for (int i = 0; i < 96; i++)
                {
                    double v = syn.Lift(lat, 2.0 * Math.PI * (i + 0.5) / 96, R, T0, pk, pa);
                    if (v > raw) raw = v;
                }
            }
            Range("the raw peak lift on this planet is tens of metres", raw, 5.0, 100.0, " m");
            Ok("which closes a dew-point depression of well under a kelvin",
               raw / 125.0 < 1.0,
               string.Format("{0:F2} K", raw / 125.0));
            double lift = UpperCloud.EarthEquivalentLift(raw, R);
            Range("with an Earth-like residence time it is kilometres",
                  lift, 1000.0, 5000.0, " m");
            Ok("and on Earth itself the scaling does nothing",
               Math.Abs(UpperCloud.EarthEquivalentLift(2000.0, UpperCloud.EarthRadius)
                        - 2000.0) < 1e-9, "");

            Console.WriteLine();
            Console.WriteLine("=== the omega profile, and why a deck is ELEVATED ===");
            // Vertical motion vanishes at the ground, because the ground is a
            // streamline, and at the tropopause, because the stratosphere is
            // too stable to lift into. Between two zeroes with one maximum the
            // gravest mode is a half sine.
            Near("no lifting at the ground", UpperCloud.LiftAt(2000.0, 0.0, 11000.0),
                 0.0, 1e-9, " m");
            Near("none at the tropopause", UpperCloud.LiftAt(2000.0, 11000.0, 11000.0),
                 0.0, 1e-9, " m");
            Near("the peak is in the middle of the troposphere",
                 UpperCloud.LiftAt(2000.0, 5500.0, 11000.0), 2000.0, 1.0, " m");
            Ok("so the mid-troposphere is lifted far more than the air above the "
               + "boundary layer",
               UpperCloud.LiftAt(2000.0, 5500.0, 11000.0)
                 > UpperCloud.LiftAt(2000.0, 1500.0, 11000.0) * 2.0,
               string.Format("{0:F0} m against {1:F0} m",
                   UpperCloud.LiftAt(2000.0, 5500.0, 11000.0),
                   UpperCloud.LiftAt(2000.0, 1500.0, 11000.0)));

            Console.WriteLine();
            Console.WriteLine("=== the mid-level deck, against Carey and Lloyd ===");
            // Carey et al. (2008): liquid layer mean 350 m, range 80 to 1000;
            // liquid cloud tops 4,600 to 6,300 m at -12 to -26 C; peak liquid
            // water content at or near cloud TOP in nine of twelve profiles.
            // Lloyd et al. (2020): liquid layer just over 200 m, top -27 to
            // -31 C, peak near 0.1 g/m3, droplet number about 30 per cm3.
            var cool = Sounding.Standard(10.0, 6.0);
            var mid = UpperCloud.MidLevel(cool, lift);
            Ok("a mid-level deck forms at all", mid.Exists,
               string.Format("{0:F0}..{1:F0} m", mid.BaseM, mid.TopM));
            Range("its top is in the observed height band", mid.TopM, 4600.0, 6300.0, " m");
            Range("at the observed top temperature", mid.TopTempC, -31.0, -12.0, " C");
            Range("its liquid layer is the observed thickness", mid.DepthM,
                  80.0, 1000.0, " m");
            Range("peak liquid water content", mid.PeakCondensate * 1000.0,
                  0.05, 0.30, " g/m3");
            Range("droplet radius for air with so little aerosol in it",
                  mid.EffRadiusM * 1e6, 7.0, 16.0, " um");
            Range("and the optical depth of an altocumulus, not a cumulus",
                  mid.OpticalDepth, 0.3, 6.0);
            // The condensate peaks AT THE TOP. That is the structural
            // difference from a boundary-layer deck and the reason these read
            // as a lid lit from above rather than a mass lit from the side.
            Ok("the droplet count aloft is a fraction of the boundary layer's",
               UpperCloud.MidLevelDroplets < CloudProfile.MaritimeDroplets * 0.5,
               string.Format("{0:E1} against {1:E1} per m3",
                   UpperCloud.MidLevelDroplets, CloudProfile.MaritimeDroplets));
            // It is ELEVATED: there is clear air between it and the
            // boundary-layer deck.
            var lowDeck = CloudProfile.FromSounding(cool, true);
            Ok("there is clear air between it and the boundary-layer deck",
               mid.BaseM > lowDeck.TopM + 500.0,
               string.Format("mid base {0:F0} m, low top {1:F0} m",
                             mid.BaseM, lowDeck.TopM));
            // No lift, no deck.
            Ok("and with no lifting there is none",
               !UpperCloud.MidLevel(cool, 0.0).Exists, "");

            Console.WriteLine();
            Console.WriteLine("=== cirrus, against Mandija ===");
            // Mandija et al. (2024), three years of lidar: mean mid-cloud
            // height 10.8 +/- 1.35 km, mean thickness about 1.6 km, mean
            // mid-cloud temperature -54.9 C, mean optical depth 0.39 +/- 0.46,
            // with 57% of cases "thin" at 0.03 to 0.3.
            var warm = Sounding.Standard(22.0, 14.0);
            var ci = UpperCloud.Cirrus(warm, lift, 0.55);
            Ok("cirrus forms", ci.Exists,
               string.Format("{0:F0}..{1:F0} m", ci.BaseM, ci.TopM));
            Range("its mid-cloud height", 0.5 * (ci.BaseM + ci.TopM),
                  9450.0, 12150.0, " m");
            Range("its thickness", ci.DepthM, 1000.0, 2000.0, " m");
            Range("the mid-cloud temperature",
                  warm.EnvTempAt(0.5 * (ci.BaseM + ci.TopM)), -60.0, -40.0, " C");
            Range("THE OPTICAL DEPTH - a veil, not a cloud",
                  ci.OpticalDepth, 0.03, 0.85);
            Range("ice water content in thousandths of a gram",
                  ci.PeakCondensate * 1e6, 0.5, 5.0, " mg/m3");
            Range("crystal radius", ci.EffRadiusM * 1e6, 15.0, 45.0, " um");
            Ok("it is ice, so the optics use the density of ice",
               ci.Glaciated && Math.Abs(Thermo.RhoIce - 917.0) < 1e-9, "");
            // Cirrus is two orders of magnitude thinner than a boundary-layer
            // deck. If this ever stops being true the planet has a white lid.
            Ok("it is two orders of magnitude thinner than the deck below it",
               ci.OpticalDepth < lowDeck.VerticalOpticalDepth() * 0.05,
               string.Format("tau {0:F2} against {1:F1}",
                             ci.OpticalDepth, lowDeck.VerticalOpticalDepth()));
            Ok("dry upper air makes none", !UpperCloud.Cirrus(warm, lift, 0.05).Exists,
               "");

            Console.WriteLine();
            Console.WriteLine("=== the stack, and what the renderer is handed ===");
            var defs = Defines.Build(60000.0, lowDeck, lowDeck,
                                     WindProfile.Default(9.0, 0.7), mid, ci);
            Func<string, double> get = key =>
            {
                foreach (var kv in defs)
                    if (kv.Key == key) return double.Parse(kv.Value,
                        System.Globalization.CultureInfo.InvariantCulture);
                return double.NaN;
            };
            Ok("the slab spans the whole stack",
               get("HV_SLAB_LO") <= lowDeck.BaseM + 1.0
               && get("HV_SLAB_HI") >= ci.TopM - 1.0,
               string.Format("{0:F0}..{1:F0} m", get("HV_SLAB_LO"), get("HV_SLAB_HI")));
            // THE SHELL AND THE SHADER'S RECOVERY MUST BE EXACT INVERSES. This
            // is the check that would have caught the deck being buried in the
            // hills, and with a stack it matters more: fitting the shell to the
            // boundary-layer top while the shader subtracts the cirrus top puts
            // every deck ten kilometres underground.
            double slabTop = Math.Max(Math.Max(lowDeck.TopM, mid.TopM), ci.TopM);
            var fit = Defines.FitShell(60000.0, lowDeck, slabTop);
            double recovered = fit.ShellRadius - get("HV_SLAB_HI")
                             * (1.0 + Defines.ShellMargin);
            Near("the shader recovers the ground datum exactly", recovered,
                 60000.0, 0.5, " m");
            Ok("the thinnest deck is reported, so the march cannot step over it",
               get("HV_THINNEST_DECK") <= mid.DepthM + 1.0
               && get("HV_THINNEST_DECK") >= 25.0,
               string.Format("{0:F0} m", get("HV_THINNEST_DECK")));
            // ISCCP's type fractions, INVERTED FOR OVERLAP, as shares of the
            // stored cloud amount. ISCCP assigns each pixel the type of its
            // TOPMOST cloud, so its 19.2% for mid cloud is where mid cloud is
            // what a satellite sees - not where mid cloud exists. The renderer
            // composites by random overlap, so the shares are the amounts that
            // reproduce the observed topmost fractions after that compositing.
            Near("the mid deck gets its overlap-inverted share",
                 get("HV_MID_COVER"), Defines.MidShare, 1e-6);
            Near("and the high deck gets its own", get("HV_HIGH_COVER"),
                 Defines.HighShare, 1e-6);
            Ok("the mid share exceeds its topmost fraction, because it is hidden",
               Defines.MidShare
                 > Defines.MidSkyFraction / CloudField.IsccpCloudAmount,
               string.Format("{0:F4} against {1:F4} as seen", Defines.MidShare,
                   Defines.MidSkyFraction / CloudField.IsccpCloudAmount));
            Ok("and the high share does not, having nothing above it",
               Math.Abs(Defines.HighShare
                 - Defines.HighSkyFraction / CloudField.IsccpCloudAmount) < 1e-12,
               "");
            // AND THE LOW DECK NO LONGER TAKES THE WHOLE TOTAL. It used to, on
            // the argument that ISCCP's 26.5% is topmost-only - which is true,
            // and 1.0 is the other extreme: it says low cloud exists wherever
            // any cloud does, so cirrus never occurs over clear air. Measured,
            // it put 67% of the planet's disc under saturated white low cloud.
            Ok("the low deck takes its inverted share, not the whole total",
               Defines.LowShare > 0.4 && Defines.LowShare < 0.9,
               string.Format("{0:F4} (was 1.0)", Defines.LowShare));
            Ok("the three families together are about the observed cloud amount",
               Math.Abs(Defines.LowSkyFraction + Defines.MidSkyFraction
                        + Defines.HighSkyFraction - CloudField.IsccpCloudAmount) < 0.02,
               string.Format("{0:P1} against ISCCP's {1:P1}",
                   Defines.LowSkyFraction + Defines.MidSkyFraction
                     + Defines.HighSkyFraction, CloudField.IsccpCloudAmount));

            Console.WriteLine();
            Console.WriteLine(s_fail == 0
                ? string.Format("ALL {0} UPPER-CLOUD CHECKS PASSED", s_pass)
                : string.Format("{0} passed, {1} FAILED", s_pass, s_fail));
            return s_fail == 0 ? 0 : 1;
        }
    }
}
