// The entraining plume, and the cloud size distribution that rides on it.
//
// Every check here was broken on purpose before it was kept. Where a check
// exists because the model was once wrong, the wrong number is in the comment,
// because a threshold with no measurement behind it is a guess wearing a
// test's clothes.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    public static class PlumeTests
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

        static double Lwp(List<PlumeLevel> p) { return Plume.WaterPath(p) * 1000.0; }
        static double Depth(List<PlumeLevel> p)
        {
            double b = Plume.Base(p);
            return double.IsNaN(b) ? 0.0 : Plume.Top(p) - b;
        }

        public static int Main()
        {
            Console.WriteLine("=== the entrainment closure ===");
            // epsilon = 0.2 / R. Simpson and Wiggert (1969), Simpson (1971),
            // Siebesma and Cuijpers (1995); still the form WRF uses through
            // Grell and Freitas (2014). This is the only entrainment number in
            // the model and it is not fitted to anything here.
            Near("epsilon is 0.2/R for a 500 m plume",
                 Plume.EntrainmentRate(500.0), 4.0e-4, 1e-12, " /m");
            Ok("a narrow plume entrains harder than a wide one",
               Plume.EntrainmentRate(100.0) > Plume.EntrainmentRate(1000.0) * 9.0,
               string.Format("{0:E2} vs {1:E2} /m", Plume.EntrainmentRate(100.0),
                             Plume.EntrainmentRate(1000.0)));
            Near("the published constant is 0.2", Plume.EntrainConstant, 0.2, 1e-12);

            Console.WriteLine();
            Console.WriteLine("=== the environment cannot be supersaturated ===");
            // The first version of EnvMixingRatioAt held the mixed layer's
            // mixing ratio constant up to the inversion. Above the condensation
            // level that is supersaturated, because the environment is cooling
            // on the dry adiabat while carrying the same vapour, and handing a
            // plume supersaturated air to entrain is handing it extra water.
            // Every cloud then came back essentially adiabatic: a 100 m plume
            // still carried 353 g/m2.
            var envTest = Sounding.Standard(22.0, 14.0);
            bool neverSuper = true;
            double worstRh = 0.0;
            for (double z = 0.0; z <= 6000.0; z += 25.0)
            {
                double p = Thermo.PressureAtHeight(Const.P0, envTest.SurfaceTemp, z);
                double q = envTest.EnvMixingRatioAt(z, p);
                double qs = Thermo.SaturationMixingRatio(envTest.EnvTempAt(z), p);
                double rh = qs > 0.0 ? q / qs : 0.0;
                if (rh > worstRh) worstRh = rh;
                if (rh > 1.000001) neverSuper = false;
            }
            Ok("environmental relative humidity never exceeds 1", neverSuper,
               string.Format("peak RH {0:P1}", worstRh));
            Ok("and it reaches saturation at the top of the mixed layer",
               worstRh > 0.98, string.Format("peak RH {0:P1}", worstRh));
            // Dry air above the lid is what kills a plume that breaks it.
            double pz = Thermo.PressureAtHeight(Const.P0, 22.0, 3000.0);
            Ok("the free troposphere is dry",
               envTest.EnvMixingRatioAt(3000.0, pz)
                 < envTest.EnvMixingRatioAt(600.0,
                     Thermo.PressureAtHeight(Const.P0, 22.0, 600.0)) * 0.7,
               "");

            Console.WriteLine();
            Console.WriteLine("=== size sets depth, which is the whole point ===");
            // Deep convection needs moist air above the lid to rise through,
            // which is the condition the sealed-parcel model could not express.
            var conv = Sounding.Airmass(30.0, 25.0, 0.0065, 1200.0, 4.0,
                                        Parcel.OrdinaryTrigger, 50.0, -56.5,
                                        Const.P0, 0.70);
            double[] radii = { 100.0, 200.0, 500.0, 1500.0 };
            double prev = 0.0;
            bool growing = true;
            string ladder = "";
            foreach (double r in radii)
            {
                double d = Depth(Plume.Rise(conv, r));
                ladder += string.Format("{0:F0}m->{1:F0}m  ", r, d);
                if (d < prev - 1.0) growing = false;
                prev = d;
            }
            Ok("a wider plume always reaches higher", growing, ladder);
            double dSmall = Depth(Plume.Rise(conv, 100.0));
            double dBig = Depth(Plume.Rise(conv, 1500.0));
            Ok("and the spread is large enough to matter", dBig > dSmall * 4.0,
               string.Format("{0:F0} m vs {1:F0} m", dSmall, dBig));

            Console.WriteLine();
            Console.WriteLine("=== precipitation removes water AND KEEPS THE HEAT ===");
            // s_l = cp T + g z - Lv ql. Rain leaving takes ql with it but not
            // the latent heat it already released, so s_l has to gain Lv*ql
            // back. Leaving that out cooled the plume by the latent heat of its
            // own rain and stopped a tropical tower at 4,220 m instead of
            // letting it reach the tropopause - which is the measurement this
            // check exists to hold.
            var deep = Plume.Rise(conv, 3000.0);
            Range("a severe plume reaches the upper troposphere",
                  Plume.Top(deep), 10000.0, 18000.0, " m");
            Range("and its peak updraft is in the severe band",
                  Plume.PeakW(deep), 20.0, 80.0, " m/s");
            // Nothing suspended may exceed the observational ceiling.
            double peakLwc = 0.0;
            foreach (var l in deep) if (l.Lwc > peakLwc) peakLwc = l.Lwc;
            Ok("suspended water never exceeds the observed ceiling",
               peakLwc <= CloudProfile.ObservedMaxLwc + 1e-9,
               string.Format("{0:F2} g/m3 (observed Cb 1-3)", peakLwc * 1000.0));
            // Above the glaciation temperature far less stays up.
            double aloft = 0.0, warm = 0.0;
            foreach (var l in deep)
            {
                if (l.Temp < Plume.GlaciationTemp - 5.0 && l.Lwc > aloft) aloft = l.Lwc;
                if (l.Temp > 5.0 && l.Lwc > warm) warm = l.Lwc;
            }
            Ok("glaciated condensate is two orders of magnitude thinner",
               aloft > 0.0 && aloft < warm * 0.02,
               string.Format("{0:F3} g/m3 aloft vs {1:F2} g/m3 warm",
                             aloft * 1000.0, warm * 1000.0));

            Console.WriteLine();
            Console.WriteLine("=== against Wood (2012), marine stratocumulus ===");
            // Median deck 320 m, most cases 200-500 m, liquid water path
            // 40-150 g/m2. Under the sealed parcel this same question gave a
            // 6,650 m deck carrying 18,302 g/m2 - fifty times the observed
            // water - and that failure is the reason Plume.cs exists.
            var sc = Sounding.Airmass(15.0, 11.0, 0.0065, 800.0, 12.0,
                                      2.0, 40.0, -56.5, Const.P0, 0.20);
            var scP = Plume.Rise(sc, 400.0);
            Range("deck thickness", Depth(scP), 200.0, 500.0, " m");
            Range("liquid water path", Lwp(scP), 40.0, 150.0, " g/m2");
            Range("cloud base", Plume.Base(scP), 400.0, 700.0, " m");
            Range("and the updraft is gentle, not convective",
                  Plume.PeakW(scP), 0.5, 5.0, " m/s");

            Console.WriteLine();
            Console.WriteLine("=== against Wood's published scaling relations ===");
            // INDEPENDENT OF HOW THIS MODEL IS WRITTEN, which is the point.
            // Wood's note on optical depth relations gives closed forms for an
            // adiabatic layer cloud:
            //
            //     tau    = A Geff^(2/3) Neff^(1/3) h^(5/3),   A = 0.0145
            //     r_e(h) = B Geff^(1/3) Neff^(-1/3) h^(1/3),  B = 0.0620
            //     LWP    = (5/9) rho_w tau r_e(h)
            //
            // with Neff = k Nd and k about 0.8 for marine cloud. None of that
            // appears anywhere in this codebase: the model integrates
            // 3 LWC / (2 rho_w r_e) through a plume it raised itself. So if
            // these come back, the whole chain from condensation to opacity is
            // right, and if they do not, something in it is wrong.
            const double woodA = 0.0145, woodB = 0.0620, marineK = 0.8;
            double worstTau = 0.0, worstLwp = 0.0, worstRe = 0.0;
            bool gammaOk = true;
            string gammaBad = "";
            string ladderW = "";
            foreach (double zi in new double[] { 700, 800, 900, 1000, 1200 })
            {
                var air = Sounding.Airmass(15.0, 11.0, 0.0065, zi, 12.0,
                                           2.0, 40.0, -56.5, Const.P0, 0.20);
                double nd = CloudProfile.MaritimeDroplets;
                var p = Plume.Rise(air, 400.0, 20000.0, 20.0, nd);
                double bas = Plume.Base(p), top = Plume.Top(p), h = top - bas;
                if (h <= 0.0) continue;
                double lwp = Plume.WaterPath(p, 20.0), tau = 0.0, lwcTop = 0.0;
                foreach (var l in p)
                {
                    if (l.Lwc <= 0.0) continue;
                    tau += Thermo.ExtinctionCoefficient(
                        l.Lwc, CloudSize.DropletRadius(l.Lwc, nd, l.Temp)) * 20.0;
                    lwcTop = l.Lwc;
                }
                double reTop = CloudSize.DropletRadius(lwcTop, nd, 15.0);
                // TWO GRADIENTS, because Wood's closed forms want two
                // different things and this test used one for both.
                //
                // His optical depth is a COLUMN INTEGRAL and his expression for
                // it assumes the liquid water rises LINEARLY from the base - an
                // adiabatic, well-mixed profile. The plume's profile is
                // concave: entrainment flattens it toward the top, so at
                // mid-depth it holds about 1.4 times what a straight line
                // through its top would. Handed lwcTop/h the closed form
                // therefore understated tau by 34 per cent, and the test read
                // that as the plume disagreeing with Wood. It is not: with the
                // gradient a LINEAR profile of the same water path would have,
                // 2*LWP/h^2, the agreement is 3.6 per cent. A factor of ten,
                // from comparing like with like.
                //
                // His effective radius is a CLOUD-TOP value, so the top
                // gradient is the right one there and stays.
                double gTop = lwcTop / h;              // kg/m^3 per m, at the top
                double gEff = 2.0 * lwp / (h * h);     // column-mean, LWP-consistent
                double nEff = marineK * nd;
                double wTau = woodA * Math.Pow(gEff, 2.0 / 3.0)
                            * Math.Pow(nEff, 1.0 / 3.0) * Math.Pow(h, 5.0 / 3.0);
                double wRe = woodB * Math.Pow(gTop, 1.0 / 3.0)
                           * Math.Pow(nEff, -1.0 / 3.0) * Math.Pow(h, 1.0 / 3.0);
                double wLwp = (5.0 / 9.0) * Const.RhoWater * tau * reTop;
                worstTau = Math.Max(worstTau, Math.Abs(tau - wTau) / wTau);
                worstLwp = Math.Max(worstLwp, Math.Abs(lwp - wLwp) / wLwp);
                worstRe = Math.Max(worstRe, Math.Abs(reTop - wRe) / wRe);
                // Wood's Fig. 1: the adiabatic condensation rate runs 0.5 to
                // 2.7 g/m3 per km across the whole temperature and pressure
                // range, and varies by only about 20% below 800 hPa.
                double gkm = gTop * 1e6;
                if (gkm < 0.5 || gkm > 2.7)
                {
                    gammaOk = false;
                    gammaBad = string.Format("zi {0:F0}: {1:F2} g/m3/km", zi, gkm);
                }
                ladderW += string.Format("h{0:F0}:{1:F1}/{2:F1}  ", h, tau, wTau);
            }
            Range("optical depth against Wood's closed form", worstTau, 0.0, 0.20);
            // LWP = (5/9) rho_w tau r_e, the standard relation, which also
            // carries an assumption about the profile shape. 8.7 per cent on a
            // concave profile, recorded rather than squeezed.
            Range("liquid water path against Wood's closed form", worstLwp, 0.0, 0.10);
            Range("cloud-top effective radius against Wood's closed form",
                  worstRe, 0.0, 0.05);
            Ok("the condensation rate stays in Wood's measured band", gammaOk,
               gammaBad.Length > 0 ? gammaBad : "0.5..2.7 g/m3 per km throughout");
            Console.WriteLine("        model/Wood optical depth:  " + ladderW);
            // The exponent itself: tau goes as h^(5/3), so doubling the depth
            // multiplies it by 3.17. Testing the EXPONENT rather than the
            // values catches a chain that is right in magnitude and wrong in
            // how it scales, which is the error a single-case check misses.
            var thin = Sounding.Airmass(15.0, 11.0, 0.0065, 700.0, 12.0,
                                        2.0, 40.0, -56.5, Const.P0, 0.20);
            var thick = Sounding.Airmass(15.0, 11.0, 0.0065, 1200.0, 12.0,
                                         2.0, 40.0, -56.5, Const.P0, 0.20);
            var cThin = CloudProfile.FromSounding(thin, true, 400.0);
            var cThick = CloudProfile.FromSounding(thick, true, 400.0);
            double hThin = cThin.TopM - cThin.BaseM, hThick = cThick.TopM - cThick.BaseM;
            double tauRatio = cThick.VerticalOpticalDepth() / cThin.VerticalOpticalDepth();
            double expected = Math.Pow(hThick / hThin, 5.0 / 3.0);
            Ok("and optical depth really does go as depth to the 5/3",
               Math.Abs(tauRatio - expected) / expected < 0.15,
               string.Format("{0:F2}x for {1:F2}x the depth; h^(5/3) predicts {2:F2}x",
                             tauRatio, hThick / hThin, expected));
            // k = (r_vol/r_e)^3. Wood puts it near 0.8 for marine cloud, so
            // r_e is about 1.077 r_vol; this model carries 1.1, which is
            // k = 0.751 - inside the marine range, at its edge, and worth
            // knowing rather than discovering later.
            double kHere = 1.0 / Math.Pow(CloudProfile.EffectiveToVolumeRadius, 3.0);
            Range("the effective-to-volume ratio implies a marine k", kHere, 0.70, 0.90,
                  string.Format(" (Wood: 0.8, so r_e = 1.077 r_vol; here {0:F3})",
                                CloudProfile.EffectiveToVolumeRadius));

            Console.WriteLine();
            Console.WriteLine("=== Stull eq. 6.6, the cloud size distribution ===");
            // f(X) lognormal, location 1000 m, spread 0.5, dominant width near
            // 800 m, long right-hand tail. Stull's own sample application sums
            // f over 50..4950 m in 100 m bins and gets 0.999.
            double sum = 0.0, modeW = 0.0, modeF = 0.0;
            for (double x = 50.0; x <= 4950.0; x += 100.0)
            {
                double f = CloudSize.Density(x) * 100.0;
                sum += f;
                if (f > modeF) { modeF = f; modeW = x; }
            }
            // EVERY VALUE STULL PRINTS, to four figures. This is the check
            // that caught the equation being read wrong: the chapter writes
            // "ln S_X" in the denominator, so the first version used
            // |ln 0.5| = 0.693 and f(50 m) came out as 1.01e-4 against his
            // 2.558e-8 - four orders of magnitude, at the end of the
            // distribution where most of the clouds are by number. Solving his
            // table for the width gives 0.5 exactly, and the mode then lands
            // where his text says it does.
            double[] sx = { 50, 150, 250, 350, 450, 550 };
            double[] sf = { 2.558e-8, 0.0004, 0.0068, 0.0252, 0.0495, 0.0710 };
            bool table = true;
            string offBy = "";
            for (int i = 0; i < sx.Length; i++)
            {
                double got = CloudSize.Density(sx[i]) * 100.0;
                double tol = Math.Max(sf[i] * 0.01, 5e-5);
                if (Math.Abs(got - sf[i]) > tol)
                {
                    table = false;
                    offBy = string.Format("X={0:F0}: {1:E4} vs {2:E4}", sx[i], got, sf[i]);
                }
            }
            Ok("Stull's tabulated f(X) comes back value for value", table,
               offBy.Length > 0 ? offBy : "all six within 1%");
            Near("his sum over 50..4950 m comes back", sum, 0.999, 0.01);
            Near("and the dominant width is where he puts it", modeW, 800.0, 100.0, " m");
            Near("which is the analytic mode L*exp(-S^2)",
                 modeW,
                 CloudSize.LocationM * Math.Exp(-CloudSize.Spread * CloudSize.Spread),
                 60.0, " m");
            Ok("the tail is long: a few clouds are very much bigger",
               CloudSize.Density(5000.0) > 0.0
               && CloudSize.Density(5000.0) < CloudSize.Density(800.0) * 0.1,
               string.Format("f(5000)/f(800) = {0:P2}",
                             CloudSize.Density(5000.0) / CloudSize.Density(800.0)));
            var pop = CloudSize.Population(conv, true);
            Ok("a population covers many size classes", pop.Count >= 15,
               pop.Count + " classes");
            double wSum = 0.0, aSum = 0.0;
            foreach (var m in pop) { wSum += m.Weight; aSum += m.AreaWeight; }
            Near("the number weights sum to one", wSum, 1.0, 1e-9);
            Near("and so do the area weights", aSum, 1.0, 1e-9);
            // Small clouds dominate the COUNT; big ones dominate the AREA. A
            // camera sees the area. Confusing the two is how a model ends up
            // claiming a sky of tiny clouds looks like a sky of towers.
            CloudMember smallest = pop[0], largest = pop[pop.Count - 1];
            Ok("small clouds outnumber large ones",
               CloudSize.Density(300.0) > CloudSize.Density(3000.0),
               "");
            Ok("but large ones hold most of the cloudy area",
               largest.AreaWeight > smallest.AreaWeight,
               string.Format("{0:P2} vs {1:P2} of area for {2:F0} m vs {3:F0} m",
                             largest.AreaWeight, smallest.AreaWeight,
                             largest.RadiusM * 2.0, smallest.RadiusM * 2.0));
            // The spread the renderer needs: one airmass, many optical depths.
            double tauLo = double.MaxValue, tauHi = 0.0;
            foreach (var m in pop)
            {
                if (m.OpticalDepth < tauLo) tauLo = m.OpticalDepth;
                if (m.OpticalDepth > tauHi) tauHi = m.OpticalDepth;
            }
            Ok("ONE airmass produces a wide range of optical depths",
               tauHi > tauLo * 10.0,
               string.Format("tau {0:F1} to {1:F1} across the population",
                             tauLo, tauHi));

            Console.WriteLine();
            Console.WriteLine("=== Stull eq. 6.7, the shape of the cloud boundary ===");
            // First: does the box counter work at all? A disc has a smooth
            // perimeter, so its dimension is 1. Without this check a broken
            // counter would make the weather-field number below meaningless,
            // in either direction.
            double dDisc = CloudSize.FractalDimension(
                (i, j) => { double x = i - 256.0, y = j - 256.0;
                            return x * x + y * y < 200.0 * 200.0; }, 512, 512);
            Near("a disc's perimeter is a smooth line, D = 1", dDisc, 1.0, 0.1);
            // And a field of independent random pixels is as space-filling as a
            // boundary can get, so its dimension is 2. The counter has to span
            // the whole range or it cannot distinguish smooth from rough.
            var rng = new Random(20261024);
            var noise = new bool[256, 256];
            for (int j = 0; j < 256; j++)
                for (int i = 0; i < 256; i++) noise[i, j] = rng.NextDouble() < 0.5;
            double dNoise = CloudSize.FractalDimension((i, j) => noise[i, j], 256, 256);
            Near("salt and pepper fills the plane, D = 2", dNoise, 2.0, 0.1);
            Ok("so the counter spans smooth to rough", dNoise > dDisc * 1.7,
               string.Format("{0:F2} vs {1:F2}", dNoise, dDisc));

            // KNOWN GAP, measured. Not a pass or a fail: the number itself.
            var syn = Synoptic.Earthlike();
            const double planetR = 60000.0, surfT = 22.0;
            double pk = syn.PeakFrontogenesis(planetR, surfT);
            double pa = syn.PeakAdvection(planetR, surfT);
            const int fx = 512, fy = 256;
            var lift = new double[fx, fy];
            double flo = double.MaxValue, fhi = -double.MaxValue;
            for (int j = 0; j < fy; j++)
            {
                double lat = 90.0 - 180.0 * (j + 0.5) / fy;
                for (int i = 0; i < fx; i++)
                {
                    double lon = 2.0 * Math.PI * (i + 0.5) / fx;
                    double v = syn.Lift(lat, lon, planetR, surfT, pk, pa);
                    lift[i, j] = v;
                    if (v < flo) flo = v;
                    if (v > fhi) fhi = v;
                }
            }
            // Threshold wherever gives the measured 64% mean cover, so the
            // dimension is not an artefact of a convenient cut.
            double tl = flo, th = fhi;
            for (int k = 0; k < 40; k++)
            {
                double t = 0.5 * (tl + th);
                int c = 0;
                for (int j = 0; j < fy; j++)
                    for (int i = 0; i < fx; i++) if (lift[i, j] > t) c++;
                if ((double)c / (fx * fy) > 0.64) tl = t; else th = t;
            }
            double thr = 0.5 * (tl + th);
            double dField = CloudSize.FractalDimension((i, j) => lift[i, j] > thr, fx, fy);

            // And the same field WITH the scale-invariant part added, which is
            // what the weather map now actually stores.
            var fractal = CloudField.Earthlike();
            fractal.Octaves = CloudField.OctavesFor(fx);
            double am2, asd2;
            CloudField.AscentStats(syn, planetR, surfT, out am2, out asd2);
            var both = new double[fx, fy];
            for (int j = 0; j < fy; j++)
            {
                double lat = 90.0 - 180.0 * (j + 0.5) / fy;
                for (int i = 0; i < fx; i++)
                {
                    double lon = 2.0 * Math.PI * (i + 0.5) / fx;
                    both[i, j] = (lift[i, j] - am2) / asd2
                               + CloudField.FractalAmplitude * fractal.FractalAt(lat, lon);
                }
            }
            double blo = double.MaxValue, bhi = -double.MaxValue;
            for (int j = 0; j < fy; j++)
                for (int i = 0; i < fx; i++)
                {
                    if (both[i, j] < blo) blo = both[i, j];
                    if (both[i, j] > bhi) bhi = both[i, j];
                }
            double btl = blo, bth = bhi;
            for (int k = 0; k < 40; k++)
            {
                double t = 0.5 * (btl + bth);
                int c = 0;
                for (int j = 0; j < fy; j++)
                    for (int i = 0; i < fx; i++) if (both[i, j] > t) c++;
                if ((double)c / (fx * fy) > 0.64) btl = t; else bth = t;
            }
            double dBoth = CloudSize.FractalDimension(
                (i, j) => both[i, j] > 0.5 * (btl + bth), fx, fy);

            Console.WriteLine(string.Format(
                "  the frontal pattern on its own has a boundary dimension of "
                + "{0:F3} - the", dField));
            Console.WriteLine(
                "  outline of a circle. With the scale-invariant field over it: "
                + string.Format("{0:F3},", dBoth));
            Console.WriteLine(string.Format(
                "  against Lovejoy's measured {0:F2}. See test/Field.cs for the "
                + "derivation.", CloudSize.ObservedPerimeterDimension));
            Ok("the frontal pattern alone really is as smooth as a circle",
               dField < 1.08,
               string.Format("{0:F3}", dField));
            Ok("and adding the scale-invariant field roughens it a long way",
               dBoth > dField + 0.2,
               string.Format("{0:F3} -> {1:F3}, target {2:F2}",
                             dField, dBoth, CloudSize.ObservedPerimeterDimension));

            Console.WriteLine();
            Console.WriteLine("=== the compact profile still tracks the plume ===");
            // The renderer evaluates CloudProfile, not the integration, so the
            // two have to agree. They do for shallow cloud and they do NOT for
            // a 12 km tower, where the compact form's single exponential cannot
            // represent cap-then-glaciate. Bounded here rather than hidden.
            var shallowP = Plume.Rise(sc, 400.0, 20000.0, 20.0,
                                      CloudProfile.MaritimeDroplets);
            var shallowC = CloudProfile.FromSounding(sc, true, 400.0);
            Range("shallow cloud: worst-point error",
                  shallowC.WorstErrorAgainstPlume(shallowP), 0.0, 0.15);
            var deepC = CloudProfile.FromSounding(conv, true, 3000.0);
            // RATCHETED DOWN from 0.6, where it carried a note calling the
            // error large and known. Fitting the compact profile's slope as
            // well as its two entrainment parameters took the deep case from
            // 0.479 to 0.158 - three times better - so the contract follows it
            // down. The remaining error is where a deep plume's water falls
            // away near its top, which the single exponential cannot bend to.
            Range("deep cloud: worst-point error",
                  deepC.WorstErrorAgainstPlume(deep), 0.0, 0.25);
            Ok("the compact form agrees on where the cloud is, at least",
               Math.Abs(deepC.BaseM - Plume.Base(deep)) < 25.0
               && Math.Abs(deepC.TopM - Plume.Top(deep)) < 25.0,
               string.Format("base {0:F0}/{1:F0}, top {2:F0}/{3:F0} m",
                             deepC.BaseM, Plume.Base(deep),
                             deepC.TopM, Plume.Top(deep)));

            Console.WriteLine();
            Console.WriteLine();
            Console.WriteLine("=== the updraft the air actually starts with ===");
            // TriggerEnergy is the WORK available to the rising air, J/kg, and
            // where that work arrives matters as much as how much of it there
            // is. The model used to hand all of it over at z = 0 as w^2 = 2E,
            // and for Stull's ordinary 60 J/kg trigger that is 11 m/s AT THE
            // SURFACE. Nothing in the atmosphere does that: a gust front lifts
            // air at 1 to 5 m/s and a trade cumulus updraft is 1 to 3.
            //
            // These checks live here, with the plume, because the fault was
            // here and because only the humidity suite caught it when it was
            // reverted - which means the plume's own tests were blind to an
            // eleven metre per second error in their first sample.
            var quietAir = Sounding.Airmass(27.0, 23.0, 0.0065, 1200.0, 4.0, 2.0,
                                            Parcel.TradeInversionThickness,
                                            -56.5, Const.P0, 0.40);
            var triggered = Sounding.Airmass(27.0, 23.0, 0.0065, 1200.0, 4.0,
                                             Parcel.OrdinaryTrigger,
                                             Parcel.TradeInversionThickness,
                                             -56.5, Const.P0, 0.40);
            var quietPl = Plume.Rise(quietAir, 400.0, 20000.0, 20.0,
                                     CloudProfile.MaritimeDroplets);
            var trigPl = Plume.Rise(triggered, 400.0, 20000.0, 20.0,
                                    CloudProfile.MaritimeDroplets);
            Ok("the air starts at rest and is accelerated, not kicked",
               quietPl.Count > 0 && quietPl[0].W < 0.5,
               string.Format("{0:F2} m/s at the surface", quietPl[0].W));
            Ok("and that holds however hard the trigger is",
               trigPl.Count > 0 && trigPl[0].W < 0.5,
               string.Format("{0:F2} m/s at the surface with a {1:F0} J/kg trigger",
                             trigPl[0].W, Parcel.OrdinaryTrigger));
            double cbQ = Parcel.CloudBase(quietAir), wQ = 0.0, wT = 0.0;
            foreach (var l in quietPl) if (l.Height >= cbQ) { wQ = l.W; break; }
            foreach (var l in trigPl) if (l.Height >= cbQ) { wT = l.W; break; }
            Range("a quiet airmass DERIVES a trade cumulus updraft", wQ,
                  1.0, 3.0, " m/s at cloud base (observed 1-3)");
            Range("and a triggered one a forced-ascent updraft", wT,
                  5.0, 15.0, " m/s at cloud base");
            Ok("a harder trigger gives a faster cloud-base updraft", wT > wQ, "");
            // THE ENERGY IS UNCHANGED, which is the whole reason Stull's
            // cap-breaking calibration survives this. Measured, the cloud tops
            // moved by 0 to 60 m.
            Ok("and the cap still breaks, which is what the energy is for",
               Plume.Top(trigPl) > Plume.Top(quietPl),
               string.Format("{0:F0} m against {1:F0} m",
                             Plume.Top(trigPl), Plume.Top(quietPl)));
            // The trigger stops pushing once the air has left the layer it was
            // lifting: a gust front cannot keep accelerating a parcel that is
            // already at 8 km.
            double wMax = 0.0, wAtCb = 0.0;
            foreach (var l in trigPl)
            {
                if (l.Height >= cbQ && wAtCb == 0.0) wAtCb = l.W;
                wMax = Math.Max(wMax, l.W);
            }
            Ok("the trigger does not keep pushing above the layer it lifted",
               wMax < 4.0 * Math.Max(wAtCb, 0.1),
               string.Format("peak {0:F1} m/s against {1:F1} at cloud base",
                             wMax, wAtCb));

            Console.WriteLine();
            Console.WriteLine(s_fail == 0
                ? string.Format("ALL {0} PLUME CHECKS PASSED", s_pass)
                : string.Format("{0} passed, {1} FAILED", s_pass, s_fail));
            return s_fail == 0 ? 0 : 1;
        }
    }
}
