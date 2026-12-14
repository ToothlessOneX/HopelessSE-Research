// How big the clouds are, and therefore how the sky looks.
//
// A single cloud is not a sky. The previous model computed one profile from one
// airmass and handed the renderer one optical depth, so every cloud on the
// planet was identical and the planet came out uniformly white. Earth does not
// look like that: measured from a full-disc image, about a fifth of the visible
// disc reads as bright cloud and the rest is clear air or a faint veil.
//
// The reason is that clouds come in a RANGE of sizes, and because an entraining
// plume's depth is set by its radius (see Plume.cs), a range of sizes is a
// range of depths, and a range of depths is a range of optical depths. So the
// spread does not have to be invented. It comes from a measured distribution:
//
//     Stull, Practical Meteorology, eq. 6.6 - cloud sizes are LOGNORMAL,
//
//         f(X) = [dX / (sqrt(2 pi) X ln S)] exp[ -(ln(X/L))^2 / (2 (ln S)^2) ]
//
//     with a location parameter L of about 1000 m and a spread parameter S of
//     about 0.5 - which enters as the width in log space directly, see Spread -
//     giving a dominant width near 800 m and a long right-hand tail of a few
//     very large clouds.
//
// That tail is the whole visual point. The many small clouds are shallow and
// thin; the rare large ones are the deep bright towers. One airmass produces
// both.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    /// <summary>One cloud in a population: what it is, and what it looks like.</summary>
    public struct CloudMember
    {
        public double RadiusM;       // plume radius, m
        public double BaseM;         // m above the surface
        public double TopM;          // m above the surface
        public double WaterPath;     // kg/m^2
        public double OpticalDepth;  // dimensionless, straight up
        public double PeakW;         // m/s
        public double Weight;        // share of the population BY NUMBER
        public double AreaWeight;    // share of the cloudy AREA
        public double DepthM { get { return Math.Max(TopM - BaseM, 0.0); } }
    }

    public static class CloudSize
    {
        /// <summary>Stull eq. 6.6 location parameter, m. The size the
        /// distribution is centred on.</summary>
        public const double LocationM = 1000.0;

        /// <summary>Stull eq. 6.6 spread parameter, dimensionless - and it is
        /// the WIDTH IN LOG SPACE DIRECTLY, not the logarithm of anything.
        ///
        /// This was read wrong first, and Stull's own sample table is what
        /// caught it. The chapter prints the equation with "ln S_X" in the
        /// denominator, so the first reading here used |ln 0.5| = 0.693. His
        /// tabulated f then came out wrong by four orders of magnitude at the
        /// small end: f(50 m) should be 2.558e-8 and this produced 1.01e-4.
        ///
        /// Solving his table for the width gives 0.5 exactly. Checked against a
        /// second point to be sure: f(250)/f(550) is 0.0958 in his table and
        /// 0.0963 from this function. And the mode then lands at
        /// L*exp(-0.25) = 778 m, which is the "about 800 m" his text quotes -
        /// with |ln S| it would be 618 m, and his text would be wrong.
        ///
        /// Three independent agreements, so the table wins over my reading of
        /// the equation. Said at length because the number looks like a typo
        /// and is not.</summary>
        public const double Spread = 0.5;

        /// <summary>The most common cloud width, m: the mode of the lognormal,
        /// which is L*exp(-Spread^2) = 778 m for Stull's parameters. His text
        /// quotes "about 800 m", which is how the Spread reading was settled.</summary>
        public static double ModeWidthM
        {
            get { return LocationM * Math.Exp(-Spread * Spread); }
        }

        /// <summary>Spacing between convective cells, m.
        ///
        /// DERIVED FROM THE TWO NUMBERS THE MODEL ALREADY HAS rather than
        /// chosen. Cells of width w covering a fraction f of the sky must sit
        /// on a lattice of pitch w/sqrt(f): the area per cell is w^2/f, so the
        /// pitch is its square root. With Stull's 778 m mode and the ISCCP
        /// cloud amount that is about 950 m, and at the 30 per cent coverage a
        /// trade-cumulus field actually has, 1.4 km - which is the observed
        /// cumulus spacing, and lands there without being told.</summary>
        public static double SpacingM(double coverFraction)
        {
            double f = Math.Min(Math.Max(coverFraction, 0.01), 1.0);
            return ModeWidthM / Math.Sqrt(f);
        }

        /// <summary>Relative number of clouds of width X, per unit width.
        ///
        /// Written WITHOUT the dX factor Stull folds in, so this is a density
        /// and the caller multiplies by its own bin width. Keeping dX out of it
        /// is what lets the same function be used with any binning.</summary>
        public static double Density(double widthM)
        {
            if (widthM <= 0.0) return 0.0;
            double a = Math.Log(widthM / LocationM) / Spread;
            return Math.Exp(-0.5 * a * a)
                   / (Math.Sqrt(2.0 * Math.PI) * widthM * Spread);
        }

        /// <summary>Build a population of clouds from one airmass.
        ///
        /// Widths are binned logarithmically from 50 m to 20 km, because that is
        /// how the distribution is shaped - a linear sweep spends almost all its
        /// bins in a tail that holds almost no clouds.
        ///
        /// Two weights come out, and confusing them is easy and wrong:
        ///
        ///   - Weight is the share BY NUMBER. Small clouds dominate it.
        ///   - AreaWeight is the share of the cloudy area, proportional to
        ///     width squared. Large clouds dominate it.
        ///
        /// What a camera sees is the area weight. What a count of clouds reports
        /// is the number weight. The optical-depth statistics a satellite
        /// retrieval publishes are per unit AREA, so those are the ones to
        /// compare against.</summary>
        public static List<CloudMember> Population(Sounding s, bool maritime = true,
                                                   int bins = 24,
                                                   double minWidthM = 50.0,
                                                   double maxWidthM = 20000.0)
        {
            var list = new List<CloudMember>();
            double n = Math.Max(bins, 2);
            double lo = Math.Log(minWidthM), hi = Math.Log(maxWidthM);
            double dropletN = maritime ? CloudProfile.MaritimeDroplets
                                       : CloudProfile.ContinentalDroplets;

            double wSum = 0.0, aSum = 0.0;
            for (int i = 0; i < n; i++)
            {
                double f0 = Math.Exp(lo + (hi - lo) * i / n);
                double f1 = Math.Exp(lo + (hi - lo) * (i + 1) / n);
                double width = 0.5 * (f0 + f1);
                double count = Density(width) * (f1 - f0);
                if (count <= 0.0) continue;

                var pl = Plume.Rise(s, width * 0.5, 20000.0, 20.0, dropletN);
                double top = Plume.Top(pl);
                double bas = Plume.Base(pl);
                if (double.IsNaN(bas) || top <= bas) continue;

                double tau = 0.0;
                foreach (var l in pl)
                {
                    if (l.Lwc <= 0.0) continue;
                    double re = DropletRadius(l.Lwc, dropletN, l.Temp);
                    tau += Thermo.ExtinctionCoefficient(l.Lwc, re) * 20.0;
                }

                double area = count * width * width;
                wSum += count; aSum += area;
                list.Add(new CloudMember
                {
                    RadiusM = width * 0.5, BaseM = bas, TopM = top,
                    WaterPath = Plume.WaterPath(pl), OpticalDepth = tau,
                    PeakW = Plume.PeakW(pl), Weight = count, AreaWeight = area
                });
            }
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                m.Weight = wSum > 0.0 ? m.Weight / wSum : 0.0;
                m.AreaWeight = aSum > 0.0 ? m.AreaWeight / aSum : 0.0;
                list[i] = m;
            }
            return list;
        }

        /// <summary>Effective radius from the condensate present, with the
        /// glaciation switch. Same relation CloudProfile uses; kept here so a
        /// population can be scored without building a CloudProfile.</summary>
        public static double DropletRadius(double lwc, double dropletN, double tC)
        {
            if (tC <= Plume.GlaciationTemp) return CloudProfile.IceRadius;
            if (lwc <= 0.0 || dropletN <= 0.0) return 0.0;
            double rv = Math.Pow(3.0 * lwc / (4.0 * Math.PI * Const.RhoWater * dropletN),
                                 1.0 / 3.0);
            double liquid = rv * CloudProfile.EffectiveToVolumeRadius;
            // Mixed phase between 0 C and the glaciation temperature: the
            // crystals are already present and already larger.
            double frozen = Math.Min(Math.Max(-tC / -Plume.GlaciationTemp, 0.0), 1.0);
            return liquid * (1.0 - frozen) + CloudProfile.IceRadius * frozen;
        }

        /// <summary>Fraction of the cloudy AREA whose optical depth exceeds a
        /// threshold. This is the number satellite retrievals publish, and it is
        /// the measurement this whole file exists to be judged against:
        /// Marchand et al. (2010) find only about a fifth of North Pacific low
        /// cloud exceeds optical depth 9.4.</summary>
        public static double AreaFractionAbove(List<CloudMember> pop, double tau)
        {
            double a = 0.0;
            foreach (var m in pop) if (m.OpticalDepth > tau) a += m.AreaWeight;
            return a;
        }

        /// <summary>Area-weighted mean optical depth of a population.</summary>
        public static double MeanOpticalDepth(List<CloudMember> pop)
        {
            double s = 0.0;
            foreach (var m in pop) s += m.AreaWeight * m.OpticalDepth;
            return s;
        }

        /// <summary>Area-weighted mean liquid water path, kg/m^2. ISCCP's global
        /// mean cloud water path is 65.8 g/m^2.</summary>
        public static double MeanWaterPath(List<CloudMember> pop)
        {
            double s = 0.0;
            foreach (var m in pop) s += m.AreaWeight * m.WaterPath;
            return s;
        }


        /// <summary>Fractal dimension of the boundary of a binary field, by
        /// PERIMETER SCALING - Stull eq. 6.7 measured the way he describes
        /// measuring a cloud shadow, which is to look at the same shape at
        /// several resolutions and see how fast its outline lengthens.
        ///
        ///     D = slope of log P against log(1/k)
        ///
        /// where k is the coarsening factor and P is the number of edges
        /// between an inside cell and an outside cell. A smooth outline has
        /// P proportional to 1/k and gives D = 1; an outline that keeps
        /// revealing new wiggles as you look closer lengthens faster.
        ///
        /// A STRAIGHT BOX COUNT WAS TRIED FIRST AND IT LIED. Counting tiles
        /// that straddle the boundary gave D = 0.75 for a plain disc, where the
        /// answer has to be 1, because on a digitised circle the staircase runs
        /// flat for several pixels and small tiles along those runs come out
        /// entirely inside or entirely outside. The bias was almost exactly the
        /// size of the signal being looked for - it reported 0.77 for the
        /// coverage field, so the field looked as smooth as a circle and the
        /// circle looked fractal. That is why the test below checks the
        /// measuring instrument against two shapes whose dimension is known
        /// before it is pointed at anything.
        ///
        /// WHY THIS IS HERE. A cloud field is not a smooth shape. Stull reports
        /// an OBSERVED cloud-shadow perimeter dimension of 1.35, and gets 1.32
        /// from his own box count, calling that "about right for a cloud". Measured on
        /// this model's synoptic coverage field it comes out at 1.012 - the
        /// outline of a circle. It is
        /// a real, change-sensitive measurement of whether a coverage field is
        /// organised like a sky: near 1.0 means too smooth, near 2.0 means
        /// noise.</summary>
        public static double FractalDimension(Func<int, int, bool> inside,
                                              int nx, int ny,
                                              int[] coarsenBy = null)
        {
            if (coarsenBy == null) coarsenBy = new int[] { 1, 2, 4, 8 };
            int m = 0;
            double sx = 0.0, sy = 0.0, sxx = 0.0, sxy = 0.0;
            foreach (int k in coarsenBy)
            {
                if (k < 1 || nx / k < 8 || ny / k < 8) continue;
                int w = nx / k, h = ny / k;
                var f = new bool[w, h];
                for (int j = 0; j < h; j++)
                    for (int i = 0; i < w; i++)
                    {
                        // Majority vote, so coarsening smooths rather than
                        // samples. Point sampling would keep the fine detail
                        // and flatten the slope toward 1 whatever the shape.
                        int yes = 0;
                        for (int b = 0; b < k; b++)
                            for (int a = 0; a < k; a++)
                                if (inside(i * k + a, j * k + b)) yes++;
                        f[i, j] = yes * 2 > k * k;
                    }
                int p = 0;
                for (int j = 0; j < h; j++)
                    for (int i = 0; i < w; i++)
                    {
                        if (i + 1 < w && f[i, j] != f[i + 1, j]) p++;
                        if (j + 1 < h && f[i, j] != f[i, j + 1]) p++;
                    }
                double lr = Math.Log(1.0 / k);
                double lp = Math.Log(Math.Max(p, 1));
                sx += lr; sy += lp; sxx += lr * lr; sxy += lr * lp; m++;
            }
            if (m < 2) return 0.0;
            double den = m * sxx - sx * sx;
            if (Math.Abs(den) < 1e-12) return 0.0;
            return (m * sxy - sx * sy) / den;
        }

        /// <summary>Observed cloud-shadow perimeter fractal dimension, Stull
        /// eq. 6.7. The target a coverage field has to hit.</summary>
        public const double ObservedPerimeterDimension = 1.35;

        /// <summary>Number-weighted mean width, m. Stull's sample application
        /// puts the dominant width near 800 m.</summary>
        public static double MeanWidth(List<CloudMember> pop)
        {
            double s = 0.0;
            foreach (var m in pop) s += m.Weight * m.RadiusM * 2.0;
            return s;
        }
    }
}
