// The SHAPE of a cloud field, as opposed to where the weather is.
//
// WHY THIS FILE EXISTS, measured rather than argued.
//
// The synoptic model produces frontal bands, a storm track and an ITCZ, and
// all of that is right. But the EDGE of the cloud it produces is smooth.
// Measured with CloudSize.FractalDimension, the boundary of the thresholded
// synoptic coverage field comes out at 1.012 - which is the fractal dimension
// of the outline of a circle.
//
// A real cloud edge is not smooth. Lovejoy (1982) related individual cloud and
// rain perimeters to their areas as p proportional to a^(D/2) and found a
// CONSTANT D from 1 km to 1000 km, three orders of magnitude of scale
// invariance. The canonical value since is D = 1.35 +/- 0.05, about 4/3
// (Siebesma and Jonker 2000; Christensen and Driver 2021), and Stull's own box
// count of a cloud shadow gives 1.32. Later work finds it varies by cloud
// type - cirrus 1.37, trade cumulus 1.28, cumulonimbus 1.18 - and the much
// higher figures in the older literature (1.56 to 1.77 for large clouds) are
// now attributed to counting interior holes and to clouds truncated by the
// edge of the image rather than to a real break in scale invariance.
//
// So the roughness is not a free parameter. For a scale-invariant field with
// Hurst exponent H, the LEVEL SETS have fractal dimension
//
//     D = 2 - H
//
// which inverts to H = 2 - D. Lovejoy's 1.35 therefore means H = 0.65, and
// nothing in this file gets to choose that. The test suite raises fields at
// several H and measures the dimension that comes back out: at H = 0.65 it
// measures 1.347 at 64% cover and 1.337 at 35% cover, against the predicted
// 1.350 - and independent of the cover, which matters, because the roughness
// of a cloud edge should not depend on how cloudy the day is.
//
// This is Schneider's structure from the other end. His cloudscape is a 2D
// weather map plus a low-frequency shape noise plus a high-frequency detail
// noise; this supplies the scale-invariant part of the weather map, with the
// exponent pinned by a measurement instead of by eye.
using System;

namespace HopelessVolumetrics
{
    /// <summary>A scale-invariant coverage field, and the synoptic pattern it
    /// decorates.</summary>
    public struct CloudField
    {
        /// <summary>Canonical cloud-perimeter fractal dimension. Lovejoy
        /// (1982), held from 1 km to 1000 km; 1.35 +/- 0.05, about 4/3.</summary>
        public const double LovejoyDimension = 1.35;

        /// <summary>Per-type perimeter dimensions, for when a field knows what
        /// kind of cloud it is made of. Cirrus is the most ragged and a
        /// cumulonimbus the most solid, which is the right way round: a thin
        /// ice veil is shredded by the shear it lives in, and a convective
        /// mass has a surface held together by its own circulation.</summary>
        public const double CirrusDimension = 1.37;          // Batista-Tomas (2016)
        public const double CumulonimbusDimension = 1.18;    // same
        public const double TradeCumulusDimension = 1.28;     // Zhao and Di Girolamo (2007)

        /// <summary>Hurst exponent whose level sets have the given fractal
        /// dimension. The whole derivation, in one line.</summary>
        public static double HurstFor(double perimeterDimension)
        {
            double h = 2.0 - perimeterDimension;
            return Math.Min(Math.Max(h, 0.05), 0.95);
        }

        /// <summary>Octaves of the scale-invariant field, for a map of a given
        /// width in texels.
        ///
        /// Lovejoy's scale invariance runs from 1 km to 1000 km, which is ten
        /// doublings, so ten octaves is the span the measurement supports.
        /// But octaves finer than the map can hold do not add detail - they
        /// ALIAS, and aliased noise is white noise, which drives the measured
        /// fractal dimension toward 2 and away from the exponent that was so
        /// carefully derived.
        ///
        /// That is not hypothetical. With a fixed ten octaves starting at
        /// wavenumber 8, the finest octave was 4,096 cycles around the planet
        /// sampled on a 512-texel map - eight times past Nyquist - and the
        /// field measured 1.566 where the Hurst exponent predicts 1.35. The
        /// roughness was right and the sampling was wrong, and the two are
        /// indistinguishable from the number alone.
        ///
        /// So the count stops at the last octave whose finest feature is still
        /// two texels across, and never above the ten Lovejoy's measurement
        /// supports.
        ///
        /// The arithmetic has to be done in CYCLES AROUND THE PLANET, which is
        /// what the map's texels resolve, and not in the lattice units the
        /// noise function works in. A lattice frequency f on a unit sphere is
        /// 2*pi*f cycles round the equator, so forgetting the 2*pi lets through
        /// six times too many octaves: the first version of this method allowed
        /// six at a map width of 512 and the finest was still 1,600 cycles,
        /// three times past Nyquist, and the measured dimension stayed at
        /// 1.546 instead of falling to the 1.35 the exponent predicts.</summary>
        public const int MaxOctaves = 10;

        public static int OctavesFor(int mapWidth)
        {
            int oct = 1;
            while (oct < MaxOctaves
                   && BaseWaveNumber * (1 << oct) * 2 <= mapWidth) oct++;
            return oct;
        }

        /// <summary>Coarsest feature, in CYCLES AROUND THE PLANET.
        ///
        /// Eight cycles is a feature an eighth of the way round, which on a
        /// Space Engineers Earthlike of 60 km radius is about 47 km and on
        /// Earth would be 5,000 km. Either way it is about the size of the
        /// cloud shield of one weather system, which is where the frontal model
        /// stops resolving and the scale-invariant field should take over.
        ///
        /// Worth saying because it bears on Lovejoy: his scale invariance was
        /// measured from 1 km to 1000 km, and a Space Engineers Earthlike is
        /// only 377 km around in total. The whole planet fits inside the range
        /// over which cloud shape is observed to be scale free, so there is no
        /// part of this field that is extrapolating past the measurement.</summary>
        public const int BaseWaveNumber = 8;

        public double Hurst;
        public int Seed;

        /// <summary>How many octaves this field uses. Set from the map width by
        /// OctavesFor, so a field is always sampled at a resolution that can
        /// hold it.</summary>
        public int Octaves;

        public static CloudField Earthlike()
        {
            var f = new CloudField();
            f.Hurst = HurstFor(LovejoyDimension);
            f.Seed = 1982;   // the year, because a seed may as well say something
            f.Octaves = OctavesFor(2048);
            return f;
        }

        /// <summary>Integer hash. Deterministic, no state, no allocation, and
        /// the same on every machine - which a Random is not.</summary>
        static double Hash(int x, int y, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + z * 1274126177
                                + seed * 2147483647);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 8388608.0 - 1.0;   // -1..1
            }
        }

        static double Smooth(double t) { return t * t * (3.0 - 2.0 * t); }

        /// <summary>One octave of value noise on the surface of a sphere,
        /// sampled in 3D so it does not pinch at the poles or seam at the
        /// dateline. A latitude-longitude noise does both, and on a planet both
        /// are visible from orbit.</summary>
        static double Octave(double x, double y, double z, double cycles, int seed)
        {
            // Cycles round the equator to lattice units: a lattice spacing of
            // 1/f on a unit sphere gives 2*pi*f cycles round a great circle.
            double freq = cycles / (2.0 * Math.PI);
            double fx = x * freq, fy = y * freq, fz = z * freq;
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy), z0 = (int)Math.Floor(fz);
            double tx = Smooth(fx - x0), ty = Smooth(fy - y0), tz = Smooth(fz - z0);
            double c = 0.0;
            for (int dz = 0; dz <= 1; dz++)
            {
                double wz = dz == 0 ? 1.0 - tz : tz;
                for (int dy = 0; dy <= 1; dy++)
                {
                    double wy = dy == 0 ? 1.0 - ty : ty;
                    for (int dx = 0; dx <= 1; dx++)
                    {
                        double wx = dx == 0 ? 1.0 - tx : tx;
                        c += wx * wy * wz * Hash(x0 + dx, y0 + dy, z0 + dz, seed);
                    }
                }
            }
            return c;
        }

        /// <summary>The scale-invariant field at a point on the unit sphere,
        /// normalised to roughly unit variance.
        ///
        /// Amplitude falls as 2^(-H k) with frequency doubling each octave,
        /// which is what makes the field scale-invariant with Hurst exponent H
        /// and is the only place H enters.</summary>
        public double Fractal(double x, double y, double z)
        {
            int oct = Octaves > 0 ? Octaves : OctavesFor(2048);
            double sum = 0.0, norm = 0.0, amp = 1.0, freq = BaseWaveNumber;
            for (int k = 0; k < oct; k++)
            {
                sum += amp * Octave(x, y, z, freq, Seed + k * 7919);
                norm += amp * amp;
                amp *= Math.Pow(2.0, -Hurst);
                freq *= 2.0;
            }
            double v = norm > 0.0 ? sum / Math.Sqrt(norm) : 0.0;
            return (v - OctaveMean) / OctaveSd;
        }

        /// <summary>Mean and standard deviation of the octave sum BEFORE this
        /// correction, measured over 200,000 points sampled uniformly on the
        /// sphere.
        ///
        /// Dividing by sqrt(sum of squared amplitudes) makes the octaves
        /// commensurable but does not make the result unit variance, because
        /// one octave of trilinearly interpolated lattice noise is not unit
        /// variance either - the interpolation averages eight independent
        /// values and most of their spread cancels. Measured it comes out at
        /// 0.3798, the same to four figures for 3 octaves and for 10, which is
        /// what makes a single constant legitimate.
        ///
        /// It matters because FractalAmplitude is documented as "one standard
        /// deviation of cloud fraction", and without this the field it
        /// multiplies had a standard deviation of 0.38, so the amplitude was
        /// silently 0.38 of what the comment said. A constant whose name
        /// promises units has to actually be in those units.</summary>
        public const double OctaveSd = 0.3798;
        public const double OctaveMean = -0.0335;

        /// <summary>Same, from latitude and longitude.</summary>
        public double FractalAt(double latDeg, double lonRad)
        {
            double lat = latDeg * Math.PI / 180.0;
            double cl = Math.Cos(lat);
            return Fractal(cl * Math.Cos(lonRad), cl * Math.Sin(lonRad), Math.Sin(lat));
        }

        /// <summary>Standard deviation of the fractal part, in units of cloud
        /// fraction.
        ///
        /// 1.0 means one standard deviation of the scale-invariant field spans
        /// the whole range from clear to overcast. That is CHOSEN, and the
        /// reason is a measurement: cloud fraction observed at a satellite's
        /// own resolution is strongly BIMODAL - a scene is usually nearly clear
        /// or nearly overcast and rarely half - so the field has to spend most
        /// of its time against one clamp or the other. An amplitude much below
        /// 1 gives a smooth grey field that is observed almost nowhere.
        ///
        /// It is the only number in this file that is not solved for, and the
        /// two that are - the offset and the synoptic weight - are solved
        /// against measured constraints with this held fixed.</summary>
        public const double FractalAmplitude = 1.0;

        /// <summary>Lowest and highest mean cloud amount of a grid cell in the
        /// published global map: 19% to 96% (Raschke et al. 2005, Fig. 1).
        ///
        /// NOT a constraint - a PREDICTION, and the test suite checks it as
        /// one. It was tried as a constraint first and it cannot work, because
        /// a scale-invariant field has power at the cell scale too: even with
        /// the synoptic term switched off entirely the cell means already
        /// spanned 22% to 100%, so the solver could satisfy the range by
        /// setting the synoptic weight to ZERO. It did exactly that. The
        /// weather disappeared - subtropics came out cloudier than the ITCZ -
        /// while every number the solver was watching looked correct. A
        /// constraint that both terms can satisfy alone cannot separate
        /// them.</summary>
        public const double CellCoverMin = 0.19;
        public const double CellCoverMax = 0.96;

        /// <summary>Span of ZONAL-mean cloud amount from the subtropical
        /// minimum to the midlatitude maximum, as a fraction.
        ///
        /// This is the constraint that does separate the two terms, and the
        /// reason is that zonal averaging kills one of them: go round a whole
        /// latitude circle and a scale-invariant field averages to its own
        /// mean, while the synoptic pattern survives because it is ORGANISED BY
        /// LATITUDE - that is what an ITCZ, a subtropical belt and a storm
        /// track are.
        ///
        /// Measured: cloud cover near 20 degrees runs 10-15% below the global
        /// mean, and the Southern Hemisphere midlatitude storm region at 60
        /// degrees runs 15-25% above it (Stubenrauch et al. 2013). Taking the
        /// middle of each band off a 67.6% global mean gives about 55% to about
        /// 81%, so a span of about 0.26.</summary>
        public const double ZonalCoverSpan = 0.26;

        /// <summary>ISCCP's global cloud amount. Rossow and Schiffer (1999)
        /// give 67.6% for 1986-93; the ISCCP site gives 66.7% and Raschke et
        /// al. 67% for 1991-95. The constraint the offset is solved against.</summary>
        public const double IsccpCloudAmount = 0.676;

        /// <summary>How the synoptic ascent and the fractal field are weighed
        /// against each other, and where the zero sits. Both are SOLVED, by
        /// Calibrate, against the measured global mean and cell range - never
        /// typed.</summary>
        public double SynopticWeight;
        public double Offset;

        /// <summary>Area-weighted mean and standard deviation of the synoptic
        /// ascent over the whole sphere, so the ascent can be standardised.
        ///
        /// Area weighting is not a nicety. An unweighted mean over a
        /// latitude-longitude grid counts a row of pixels at 80 degrees as
        /// heavily as a row at the equator, where it covers six times the
        /// ground.</summary>
        public static void AscentStats(Synoptic s, double radiusM, double surfaceTemp,
                                       out double mean, out double sd,
                                       int nx = 192, int ny = 96)
        {
            double peak = s.PeakFrontogenesis(radiusM, surfaceTemp);
            double peakAdv = s.PeakAdvection(radiusM, surfaceTemp);
            double sum = 0.0, sum2 = 0.0, w = 0.0;
            for (int j = 0; j < ny; j++)
            {
                double latDeg = 90.0 - 180.0 * (j + 0.5) / ny;
                double cw = Math.Cos(latDeg * Math.PI / 180.0);
                for (int i = 0; i < nx; i++)
                {
                    double lon = 2.0 * Math.PI * (i + 0.5) / nx;
                    double v = s.Lift(latDeg, lon, radiusM, surfaceTemp, peak, peakAdv);
                    sum += cw * v; sum2 += cw * v * v; w += cw;
                }
            }
            mean = w > 0.0 ? sum / w : 0.0;
            double var = w > 0.0 ? sum2 / w - mean * mean : 0.0;
            sd = Math.Sqrt(Math.Max(var, 1e-30));
        }

        /// <summary>Coverage from a STANDARDISED ascent and a position.
        ///
        /// The synoptic ascent sets the local mean - where the weather is - and
        /// the fractal field decides which parts of that neighbourhood are
        /// actually cloudy. Schneider's weather map plus shape noise, with the
        /// weather coming from frontogenesis and the roughness from Lovejoy.
        ///
        /// The ascent enters as a z-score against its own area-weighted mean
        /// and spread, so the two terms are commensurable and the weight
        /// between them means something. Feeding in the raw ascent is what made
        /// the first version's noise invisible.
        ///
        /// The combination is additive BEFORE the clamp and before the texture
        /// is written, which is the safe place for it. Adding a bias after the
        /// mip chain has averaged the map does not survive the averaging and
        /// cost a whole debugging session once; adding structure before the map
        /// is stored does, because a box filter over cloud fraction is itself
        /// the correct coarse-grained cloud fraction.</summary>
        public double Coverage(double ascentZ, double latDeg, double lonRad)
        {
            double v = Offset + SynopticWeight * Math.Tanh(ascentZ)
                     + FractalAmplitude * FractalAt(latDeg, lonRad);
            return Math.Min(Math.Max(v, 0.0), 1.0);
        }

        /// <summary>The synoptic term, BOUNDED.
        ///
        /// tanh, and the bound is the whole point. A linear term in the
        /// standardised ascent can grow without limit, and where it does the
        /// clamp pins the coverage field flat and the cloud edge runs along a
        /// SMOOTH synoptic contour instead of a fractal one. Measured: raising
        /// the weight from 0 to 6 took the zonal span from 0.07 to the measured
        /// 0.25, and took the boundary dimension from 1.302 down to 1.117. The
        /// weather and the shape were in direct competition, and every value of
        /// the weight sacrificed one for the other.
        ///
        /// Bounding it resolves that: the synoptic term can shift the local
        /// MEAN cloud fraction by at most its own amplitude, so the fractal
        /// field keeps authority over the edge everywhere. It is also the more
        /// physical form - cloud fraction saturates, and a front twice as sharp
        /// does not make the sky twice as overcast.</summary>
        public static double SynopticTerm(double ascentZ)
        {
            return Math.Tanh(ascentZ);
        }

        /// <summary>Authority of the synoptic term, in units of cloud fraction.
        ///
        /// 1.0, and the reason is that it is bounded by a tanh: the term can
        /// shift the LOCAL MEAN cloud fraction by at most its own amplitude,
        /// and one whole unit of a fraction is the largest shift that means
        /// anything. The fractal amplitude is also 1.0, so the weather and the
        /// texture have equal authority over the map and neither can erase the
        /// other.
        ///
        /// This was a solved parameter first, bisected against the measured
        /// zonal span of cloud amount, and that had to be abandoned - not
        /// because solving is wrong but because the target is unreachable and a
        /// solver handed an unreachable target returns a number that looks like
        /// an answer. Both failures are recorded in the gap note below, because
        /// a solver that silently runs to the end of its bracket is worse than
        /// no solver at all.</summary>
        public const double SynopticAuthority = 1.0;

        /// <summary>WHAT THE ZONAL STRUCTURE DOES, measured, and it is wrong.
        ///
        /// Earth's cloud amount near 20 degrees runs 10-15% below the global
        /// mean and the midlatitude storm region near 60 degrees runs 15-25%
        /// above it (Stubenrauch et al. 2013), so the zonal span between them
        /// is about +0.26. This model produces about -0.10: the subtropics come
        /// out CLOUDIER than the storm track.
        ///
        /// The mechanism is understood and it is not the noise. Cloud fraction
        /// is a clamped quantity, so its mean is a concave function of the
        /// lifting near the overcast end, and a latitude with STRONG FRONTS AND
        /// STRONG SUBSIDENCE BETWEEN THEM averages out LESS cloudy than a
        /// latitude with uniform weak ascent. The model's 60 degrees has high
        /// ascent VARIANCE, not a high ascent mean - five frontal lobes with
        /// clear air between them - so clamping turns that variance into a
        /// reduction. On Earth the storm track is cloudy between the fronts as
        /// well, because post-frontal air over a cold ocean fills with
        /// stratocumulus, and that cloud is not controlled by synoptic ascent
        /// at all. It is controlled by the boundary layer, and this model has
        /// no mechanism for it.
        ///
        /// There is also no ITCZ. Zonal-mean ascent within 15 degrees of the
        /// equator is four orders of magnitude below the midlatitude value,
        /// because frontogenesis is a midlatitude mechanism and tropical
        /// convergence is driven by the Hadley circulation, which is not
        /// modelled.
        ///
        /// Recorded here rather than hidden in a tuning constant, and held by a
        /// test that asserts the measured value so it cannot drift unnoticed in
        /// either direction.</summary>
        public const double ObservedZonalSpan = 0.26;

        /// <summary>Solve the offset against the one constraint this model can
        /// actually meet: the global area-weighted mean cloud amount.
        ///
        /// The synoptic authority is fixed, for the reasons above, so there is
        /// one unknown and one measurement and the solve is a plain
        /// bisection.</summary>
        public void Calibrate(Synoptic s, double radiusM, double surfaceTemp,
                              double targetMean, int nx = 256, int ny = 128)
        {
            SynopticWeight = SynopticAuthority;
            double peak = s.PeakFrontogenesis(radiusM, surfaceTemp);
            double peakAdv = s.PeakAdvection(radiusM, surfaceTemp);
            double am, asd;
            AscentStats(s, radiusM, surfaceTemp, out am, out asd);

            var t = new double[nx, ny];
            var n = new double[nx, ny];
            var cw = new double[ny];
            for (int j = 0; j < ny; j++)
            {
                double latDeg = 90.0 - 180.0 * (j + 0.5) / ny;
                cw[j] = Math.Cos(latDeg * Math.PI / 180.0);
                for (int i = 0; i < nx; i++)
                {
                    double lon = 2.0 * Math.PI * (i + 0.5) / nx;
                    double z = (s.Lift(latDeg, lon, radiusM, surfaceTemp, peak, peakAdv)
                                - am) / asd;
                    t[i, j] = SynopticTerm(z);
                    n[i, j] = FractalAt(latDeg, lon);
                }
            }

            double oLo = -3.0, oHi = 4.0;
            for (int it = 0; it < 48; it++)
            {
                Offset = 0.5 * (oLo + oHi);
                double sum = 0.0, w = 0.0;
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++)
                    {
                        double v = Offset + SynopticWeight * t[i, j]
                                 + FractalAmplitude * n[i, j];
                        sum += cw[j] * Math.Min(Math.Max(v, 0.0), 1.0);
                        w += cw[j];
                    }
                if (sum / w > targetMean) oHi = Offset; else oLo = Offset;
            }
            Offset = 0.5 * (oLo + oHi);
        }

        /// <summary>Standardised ascent at a point - what Coverage wants.
        /// Handed the planet's own ascent mean and spread so a caller filling a
        /// whole texture computes them once.</summary>
        public static double AscentZ(Synoptic s, double latDeg, double lonRad,
                                     double radiusM, double surfaceTemp,
                                     double peak, double peakAdv,
                                     double ascentMean, double ascentSd)
        {
            double v = s.Lift(latDeg, lonRad, radiusM, surfaceTemp, peak, peakAdv);
            return (v - ascentMean) / Math.Max(ascentSd, 1e-30);
        }
    }
}
