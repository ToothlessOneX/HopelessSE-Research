// The scale-invariant coverage field, and the shape of a cloud edge.
//
// Every check here was broken on purpose before it was kept, and where a
// threshold exists because something was measured, the measurement is in the
// comment.
using System;

namespace HopelessVolumetrics
{
    public static class FieldTests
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

        /// <summary>Threshold a field at a given cover and measure the boundary.</summary>
        static double DimensionAt(double[,] f, int nx, int ny, double cover)
        {
            double lo = double.MaxValue, hi = -double.MaxValue;
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    if (f[i, j] < lo) lo = f[i, j];
                    if (f[i, j] > hi) hi = f[i, j];
                }
            double tl = lo, th = hi;
            for (int k = 0; k < 40; k++)
            {
                double t = 0.5 * (tl + th);
                int c = 0;
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++) if (f[i, j] > t) c++;
                if ((double)c / (nx * ny) > cover) tl = t; else th = t;
            }
            double thr = 0.5 * (tl + th);
            return CloudSize.FractalDimension((i, j) => f[i, j] > thr, nx, ny);
        }

        public static int Main()
        {
            Console.WriteLine("=== the derivation: D = 2 - H ===");
            // The only reason the roughness is not a dial. For a
            // scale-invariant field with Hurst exponent H the level sets have
            // fractal dimension 2 - H, so Lovejoy's measured cloud perimeter
            // dimension of 1.35 fixes H at 0.65 and nothing here chooses it.
            Near("Hurst for Lovejoy's 1.35", CloudField.HurstFor(1.35), 0.65, 1e-12);
            Near("Hurst for a cirrus edge, 1.37",
                 CloudField.HurstFor(CloudField.CirrusDimension), 0.63, 1e-12);
            Near("Hurst for a cumulonimbus edge, 1.18",
                 CloudField.HurstFor(CloudField.CumulonimbusDimension), 0.82, 1e-12);
            Ok("a ragged cirrus edge needs a rougher field than a solid storm",
               CloudField.HurstFor(CloudField.CirrusDimension)
                 < CloudField.HurstFor(CloudField.CumulonimbusDimension),
               "cirrus 1.37 vs cumulonimbus 1.18, Batista-Tomas (2016)");

            Console.WriteLine();
            Console.WriteLine("=== and it comes back out of the field ===");
            // THE CENTRAL CLAIM OF THIS FILE. Raise the field at the derived
            // exponent and measure its boundary. If 2 - H is right, and the
            // field really is scale invariant, the number comes back.
            const int nx = 1024, ny = 512;
            var fld = CloudField.Earthlike();
            fld.Octaves = CloudField.OctavesFor(nx);
            var g = new double[nx, ny];
            for (int j = 0; j < ny; j++)
            {
                double lat = 90.0 - 180.0 * (j + 0.5) / ny;
                for (int i = 0; i < nx; i++)
                    g[i, j] = fld.FractalAt(lat, 2.0 * Math.PI * (i + 0.5) / nx);
            }
            double d50 = DimensionAt(g, nx, ny, 0.50);
            double d25 = DimensionAt(g, nx, ny, 0.25);
            Range("boundary dimension at 50% cover", d50, 1.20, 1.45);
            // Independent of how cloudy the day is, which matters: the
            // roughness of a cloud edge is a property of the turbulence, not of
            // the cloud amount.
            Ok("and it barely moves when the cover changes",
               Math.Abs(d50 - d25) < 0.08,
               string.Format("{0:F3} at 50% vs {1:F3} at 25%", d50, d25));

            Console.WriteLine();
            Console.WriteLine("=== the field is what it says on the tin ===");
            // FractalAmplitude is documented as one standard deviation of
            // cloud fraction. It was silently 0.38 of that, because dividing by
            // the root-sum-square of the octave amplitudes makes the octaves
            // commensurable without making the total unit variance - one octave
            // of trilinearly interpolated lattice noise is not unit variance
            // either. A constant whose name promises units has to be in them.
            double sum = 0.0, sum2 = 0.0;
            int n = 0;
            var rng = new Random(4711);
            for (int k = 0; k < 60000; k++)
            {
                double lat = Math.Asin(rng.NextDouble() * 2.0 - 1.0) * 180.0 / Math.PI;
                double v = fld.FractalAt(lat, rng.NextDouble() * 2.0 * Math.PI);
                sum += v; sum2 += v * v; n++;
            }
            double mean = sum / n, sd = Math.Sqrt(sum2 / n - mean * mean);
            Near("the field has zero mean", mean, 0.0, 0.05);
            Near("and unit standard deviation", sd, 1.0, 0.05);

            Console.WriteLine();
            Console.WriteLine("=== octaves stop at Nyquist ===");
            // Octaves finer than the map can hold do not add detail, they
            // ALIAS, and aliased noise is white noise - which drives the
            // measured dimension toward 2 and away from the exponent. With a
            // fixed ten octaves the finest was eight times past Nyquist and the
            // field measured 1.566 where 1.35 was derived. The roughness was
            // right and the sampling was wrong, and the number alone cannot
            // tell those apart.
            Ok("a wider map affords more octaves",
               CloudField.OctavesFor(2048) > CloudField.OctavesFor(256),
               string.Format("{0} at 2048 vs {1} at 256",
                             CloudField.OctavesFor(2048), CloudField.OctavesFor(256)));
            bool nyquist = true;
            string bad = "";
            foreach (int w in new[] { 128, 256, 512, 1024, 2048, 4096 })
            {
                int oct = CloudField.OctavesFor(w);
                // The octaves used are 2^0 .. 2^(oct-1) of the base, because
                // Fractal doubles AFTER each one. Getting this off by one made
                // the check fail on a map it should pass.
                int finest = CloudField.BaseWaveNumber * (1 << (oct - 1));
                if (finest * 2 > w && oct > 1)
                {
                    nyquist = false;
                    bad = string.Format("width {0}: {1} octaves, finest {2} cycles",
                                        w, oct, finest);
                }
            }
            Ok("the finest octave always spans at least two texels", nyquist,
               bad.Length > 0 ? bad : "checked 128 to 4096");
            Range("and never more octaves than the measurement supports",
                  CloudField.OctavesFor(1 << 20), 1, CloudField.MaxOctaves);

            Console.WriteLine();
            Console.WriteLine("=== no seam, no pinch ===");
            // The noise is sampled as a 3D field at the sphere direction, so
            // there is no dateline to hide and no polar distortion to correct.
            // Generating it in image space has both, and both are visible from
            // orbit.
            double worstSeam = 0.0;
            for (double lat = -85.0; lat <= 85.0; lat += 5.0)
            {
                double a = fld.FractalAt(lat, -Math.PI + 1e-9);
                double b = fld.FractalAt(lat, Math.PI - 1e-9);
                double e = Math.Abs(a - b);
                if (e > worstSeam) worstSeam = e;
            }
            Near("the field matches across the dateline", worstSeam, 0.0, 1e-5);
            // At the pole every longitude is the same point, so the field must
            // agree there too or the map pinches.
            double p0 = fld.FractalAt(90.0, 0.0), p1 = fld.FractalAt(90.0, 3.0);
            Near("and it is single valued at the pole", Math.Abs(p0 - p1), 0.0, 1e-5);

            Console.WriteLine();
            Console.WriteLine("=== calibration against ISCCP ===");
            var syn = Synoptic.Earthlike();
            const double R = 60000.0, T0 = 22.0;
            var cal = CloudField.Earthlike();
            cal.Octaves = CloudField.OctavesFor(512);
            cal.Calibrate(syn, R, T0, CloudField.IsccpCloudAmount, 192, 96);
            double peak = syn.PeakFrontogenesis(R, T0);
            double pa = syn.PeakAdvection(R, T0);
            double am, asd;
            CloudField.AscentStats(syn, R, T0, out am, out asd);
            double cs = 0.0, cw = 0.0;
            int clear = 0, overcast = 0, tot = 0;
            const int mx = 384, my = 192;
            for (int j = 0; j < my; j++)
            {
                double lat = 90.0 - 180.0 * (j + 0.5) / my;
                double w = Math.Cos(lat * Math.PI / 180.0);
                for (int i = 0; i < mx; i++)
                {
                    double lon = 2.0 * Math.PI * (i + 0.5) / mx;
                    double z = CloudField.AscentZ(syn, lat, lon, R, T0, peak, pa, am, asd);
                    double c = cal.Coverage(z, lat, lon);
                    cs += w * c; cw += w; tot++;
                    if (c < 0.05) clear++;
                    if (c > 0.95) overcast++;
                }
            }
            Near("the solved field reproduces the global cloud amount",
                 cs / cw, CloudField.IsccpCloudAmount, 0.01);
            // Observed cloud fraction at a satellite's resolution is strongly
            // bimodal. A field that spends its time in the middle is a field of
            // grey, which is observed almost nowhere - and was exactly what the
            // old weather map did: 95.5% of its texels sat above half cover,
            // between 0.51 and 0.91, so the whole planet read as overcast.
            Ok("and it is bimodal, like the observations",
               (double)(clear + overcast) / tot > 0.4,
               string.Format("{0:P1} clear plus {1:P1} overcast",
                             (double)clear / tot, (double)overcast / tot));
            Ok("the synoptic term cannot erase the fractal one",
               Math.Abs(CloudField.SynopticTerm(50.0)) <= 1.0
               && Math.Abs(CloudField.SynopticTerm(-50.0)) <= 1.0,
               "bounded by tanh; an unbounded term took the dimension from "
               + "1.302 to 1.117");

            Console.WriteLine();
            Console.WriteLine("=== the zonal structure, which is WRONG ===");
            // Recorded as a measurement, not smoothed over. Earth's cloud
            // amount near 20 degrees runs below the global mean and the storm
            // region near 60 above it, a span of about +0.26 (Stubenrauch et
            // al. 2013). This model gives about -0.10: the subtropics come out
            // cloudier than the storm track, because cloud fraction is clamped
            // and a latitude with strong fronts and clear air between them
            // averages out LESS cloudy than one with uniform weak ascent.
            Func<double, double> zonal = latDeg =>
            {
                double t = 0.0;
                for (int i = 0; i < mx; i++)
                {
                    double lon = 2.0 * Math.PI * (i + 0.5) / mx;
                    double z = CloudField.AscentZ(syn, latDeg, lon, R, T0,
                                                  peak, pa, am, asd);
                    t += cal.Coverage(z, latDeg, lon);
                }
                return t / mx;
            };
            double sub = 0.5 * (zonal(20.0) + zonal(-20.0));
            double mid = 0.5 * (zonal(60.0) + zonal(-60.0));
            Console.WriteLine(string.Format(
                "  GAP   zonal span 60 minus 20 is {0:+0.000;-0.000}, "
                + "against a measured {1:+0.00;-0.00}",
                mid - sub, CloudField.ObservedZonalSpan));
            Console.WriteLine(
                "        and the SIGN is not even robust: it comes out -0.099 "
                + "sampled at");
            Console.WriteLine(
                "        2048x1024 and +0.075 at 384x192. A signal whose sign "
                + "depends on the");
            Console.WriteLine(
                "        sampling is weaker than the sampling noise, which is "
                + "the real finding.");
            Console.WriteLine(
                "        The weather map therefore still carries a TYPED zonal "
                + "climatology,");
            Console.WriteLine(
                "        labelled as such, because deleting it would make the "
                + "planet worse");
            Console.WriteLine(
                "        rather than purer.");
            // A ratchet on the magnitude, so the gap can only close. The value
            // is written down on purpose - a ratchet with no recorded baseline
            // is not a ratchet.
            Ok("the span magnitude has not shrunk below the recorded 0.075",
               Math.Abs(mid - sub) >= 0.06,
               string.Format("{0:F3} (recorded 0.075 here, -0.099 at full map "
                   + "resolution, on 2026-10-24)", Math.Abs(mid - sub)));
            Ok("there is still no ITCZ, and that is known",
               Math.Abs(zonal(0.0) - zonal(10.0)) < 0.2,
               "frontogenesis is a midlatitude mechanism; tropical convergence "
               + "is Hadley, which is not modelled");

            Console.WriteLine();
            Console.WriteLine();
            Console.WriteLine("=== the decks' shares INVERT the overlap ===");
            // ISCCP assigns each pixel the type of its TOPMOST cloud, so its
            // 26.5% for low cloud is where low cloud is what a satellite SEES,
            // not where low cloud exists. LowShare used to be 1.0 for that
            // reason - the other extreme, and also wrong: it says low cloud
            // exists everywhere any cloud does, which would mean cirrus never
            // occurs over clear air. Measured, it put 67% of the planet's disc
            // under saturated white low cloud, the low deck alone painting the
            // entire calibrated total. 0.668 of the disc, against an Earth
            // reference of 0.197.
            //
            // The renderer composites by random overlap, so invert that with
            // the same assumption and the amounts come out self-consistent
            // with how the decks are actually stacked.
            double lt = Defines.LowTrueFraction;
            double mt = Defines.MidTrueFraction;
            double ht = Defines.HighTrueFraction;
            Ok("the inversion reproduces ISCCP's topmost low amount",
               Math.Abs(lt * (1 - mt) * (1 - ht) - Defines.LowSkyFraction) < 1e-9,
               (lt * (1 - mt) * (1 - ht)).ToString("F4") + " vs "
               + Defines.LowSkyFraction.ToString("F4"));
            Ok("and its topmost mid amount",
               Math.Abs(mt * (1 - ht) - Defines.MidSkyFraction) < 1e-9,
               (mt * (1 - ht)).ToString("F4"));
            Ok("and high, which has nothing above it to hide it",
               Math.Abs(ht - Defines.HighSkyFraction) < 1e-12, "");
            Ok("and their random overlap is ISCCP's total",
               Math.Abs((1 - (1 - lt) * (1 - mt) * (1 - ht))
                        - CloudField.IsccpCloudAmount) < 0.005,
               (1 - (1 - lt) * (1 - mt) * (1 - ht)).ToString("F4") + " vs "
               + CloudField.IsccpCloudAmount.ToString("F4"));
            // THE EXTERNAL CHECK, which is what makes this a derivation rather
            // than algebra. Layer-based detection from CALIPSO and CloudSat -
            // which counts a column toward every layer in it, overlapped or
            // not - puts low cloud at 44% over ocean and 23% over land.
            Ok("the low amount lands on the observed maritime value",
               Math.Abs(lt - Defines.ObservedLowOverOcean) < 0.03,
               lt.ToString("F4") + " against " 
               + Defines.ObservedLowOverOcean.ToString("F2") + " over ocean, "
               + Defines.ObservedLowOverLand.ToString("F2") + " over land");
            Ok("every layer holds more cloud than a satellite sees of it",
               lt > Defines.LowSkyFraction && mt > Defines.MidSkyFraction,
               string.Format("low {0:F3} vs {1:F3} seen, mid {2:F3} vs {3:F3}",
                   lt, Defines.LowSkyFraction, mt, Defines.MidSkyFraction));
            Ok("and the low deck no longer takes the whole total",
               Defines.LowShare < 0.9 && Defines.LowShare > 0.4,
               Defines.LowShare.ToString("F4") + " (was 1.0)");

            Console.WriteLine(s_fail == 0
                ? string.Format("ALL {0} FIELD CHECKS PASSED", s_pass)
                : string.Format("{0} passed, {1} FAILED", s_pass, s_fail));
            return s_fail == 0 ? 0 : 1;
        }
    }
}
