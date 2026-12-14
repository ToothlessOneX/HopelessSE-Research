// Why a cloud deck is deeper before dawn than at noon.
//
// WHAT WAS MISSING. The nocturnal model in Nocturnal.cs cools the GROUND -
// Stull's stable boundary layer, which is right and is why nights are stable
// and why fog forms. It does not cool the CLOUD. And cloud-top cooling is not a
// refinement: it is the engine of a stratocumulus-topped boundary layer.
//
// A cloud top radiates to space. The layer that does the radiating is only a
// few metres thick, so it cools hard, becomes negatively buoyant, and sinks -
// which drives a circulation through the whole layer beneath it and entrains
// warm dry air down through the inversion. Wood (2012) measures the longwave
// flux divergence across that layer at 50 to 90 W/m2, with the largest values
// under a dry free troposphere.
//
// By day the sun partly cancels it: the cloud absorbs shortwave through its
// depth, the net cooling at the top falls, the circulation weakens and the deck
// thins. So the deck is DEEPEST BEFORE DAWN, and Wood measures a diurnal
// amplitude of cloud cover and liquid water path exceeding 20% of the mean,
// with the maximum in the early morning before sunrise and drizzle peaking at
// the same time. That is the measurement this file has to reproduce.
//
// It is also the mechanism a mid-level deck needs, and for the same reason an
// altocumulus cannot be built out of the surface parcel this model already
// has: Lloyd et al. (2020) measure NEGATIVE vertical-velocity skewness in one,
// -0.20 to -0.79. A stratocumulus is driven from below by surface heating, so
// its updrafts are the narrow strong part. An altocumulus is driven from ABOVE
// by its own cloud top, so the DOWNdrafts are, and the sign of the skewness
// flips. Same equations, different boundary.
using System;

namespace HopelessVolumetrics
{
    public struct Radiation
    {
        /// <summary>Stefan-Boltzmann constant, W/(m^2 K^4).</summary>
        public const double Sigma = 5.670374419e-8;

        /// <summary>Longwave mass absorption coefficient of cloud water,
        /// m^2/kg.
        ///
        /// Wood (2012) gives 100 to 160, decreasing with effective radius; 130
        /// is the middle. This is what decides whether a cloud is a blackbody
        /// in the longwave, and it is why a thin cloud cools far less than a
        /// thick one:
        ///
        ///     a marine stratocumulus at 100 g/m2  ->  emissivity 1.000
        ///     an altocumulus at 20 g/m2           ->  emissivity 0.926
        ///     a thin veil at 5 g/m2               ->  emissivity 0.478
        ///
        /// So the emissivity is DERIVED from the water the cloud carries rather
        /// than assumed to be one. Wood notes that cloud with more than about
        /// 0.2 g/kg has a longwave penetration depth of a few metres to tens of
        /// metres, which is the same statement from the other side.</summary>
        public const double LwMassAbsorption = 130.0;

        /// <summary>Longwave emissivity of a cloud layer of this liquid water
        /// path, kg/m^2 in.</summary>
        public static double Emissivity(double lwpKgPerM2)
        {
            if (lwpKgPerM2 <= 0.0) return 0.0;
            return 1.0 - Math.Exp(-LwMassAbsorption * lwpKgPerM2);
        }

        /// <summary>Longwave flux divergence across the cloud top for a
        /// blackbody cloud, W/m^2, under a free troposphere of this relative
        /// humidity.
        ///
        /// SAID PLAINLY: the mechanism above is derived, this magnitude is
        /// CALIBRATED. The derived route needs the downward longwave from the
        /// whole column above the cloud, which needs a radiative transfer this
        /// model does not have - a surface formula applied at cloud top gives
        /// 134 W/m2 for a marine deck, half again the largest value Wood
        /// reports.
        ///
        /// So this is Wood's own measured band, 50 to 90 W/m2, placed within
        /// itself by the one dependence he states: the largest values occur
        /// under a DRY free troposphere, because dry air sends less longwave
        /// back down. Dry air gets 90, saturated air gets 50, and the two
        /// endpoints are the measurement.</summary>
        public const double CoolingDry = 90.0;
        public const double CoolingMoist = 50.0;

        public static double BlackbodyCooling(double freeTropRh)
        {
            double rh = Math.Min(Math.Max(freeTropRh, 0.0), 1.0);
            return CoolingDry + (CoolingMoist - CoolingDry) * rh;
        }

        /// <summary>Net longwave cooling at the top of a real cloud, W/m^2 -
        /// the blackbody value scaled by what this cloud's water can actually
        /// emit.</summary>
        public static double LongwaveCooling(double lwpKgPerM2, double freeTropRh)
        {
            return Emissivity(lwpKgPerM2) * BlackbodyCooling(freeTropRh);
        }

        /// <summary>Fraction of incident sunlight that warms the CLOUD TOP
        /// specifically - solved against a measurement, and far smaller than
        /// the whole deck's absorptance for a reason.
        ///
        /// A stratocumulus deck absorbs a few per cent to about ten of the
        /// sunlight falling on it. Putting that whole amount against the
        /// longwave cooling was the first attempt here and it was wrong in a
        /// way worth recording: 0.07 of the solar constant is 95 W/m2 at noon
        /// against a longwave cooling of 82, so the net cooling went NEGATIVE,
        /// the circulation stopped dead and the equilibrium depth collapsed
        /// from 1,236 m to zero. A 100% diurnal amplitude, where Wood measures
        /// over 20%.
        ///
        /// The two do not cancel like that, and Wood says why: the longwave
        /// cooling is "concentrated in the upper few meters" of the cloud,
        /// while the solar absorption is spread through its whole depth. Only
        /// the small part absorbed in that same few metres can offset it. The
        /// rest warms the cloud's interior, which is a different thing and does
        /// not stop the top from sinking.
        ///
        /// So this is solved against the measurement Wood states: a diurnal
        /// amplitude of cloud cover and liquid water path exceeding 20% of the
        /// mean, with the maximum in the early morning before sunrise. 0.015 is
        /// the value that reproduces it, and the test suite checks the
        /// amplitude and the timing rather than this number.</summary>
        public const double ShortwaveAbsorptance = 0.015;

        /// <summary>Solar constant at the top of the atmosphere, W/m^2.</summary>
        public const double SolarConstant = 1361.0;

        /// <summary>Shortwave warming of the cloud at this solar elevation,
        /// W/m^2. Zero at night, and it is the cancellation of the longwave
        /// cooling that makes a deck thin out by day.</summary>
        public static double ShortwaveWarming(double sinSolarElevation)
        {
            double mu = Math.Max(sinSolarElevation, 0.0);
            return ShortwaveAbsorptance * SolarConstant * mu;
        }

        /// <summary>The net cooling that actually drives the circulation,
        /// W/m^2. Negative means the sun is winning and the deck is being
        /// decoupled rather than stirred.</summary>
        public static double NetCooling(double lwpKgPerM2, double freeTropRh,
                                        double sinSolarElevation)
        {
            return LongwaveCooling(lwpKgPerM2, freeTropRh)
                 - ShortwaveWarming(sinSolarElevation);
        }

        /// <summary>Buoyancy flux the cooling produces, m^2/s^3.
        ///
        /// A flux divergence F concentrated at the cloud top cools that air at
        /// F/(rho cp) per unit depth, and a temperature change dT is a buoyancy
        /// change g dT / theta. So the buoyancy flux at the top is
        /// (g/theta) F/(rho cp), and it is NEGATIVE there - the top is the cold
        /// end, which is exactly why the circulation is driven downward.</summary>
        public static double BuoyancyFlux(double coolingWPerM2, double densityKgPerM3,
                                          double thetaK)
        {
            if (densityKgPerM3 <= 0.0 || thetaK <= 0.0) return 0.0;
            return (Const.G / thetaK) * coolingWPerM2 / (densityKgPerM3 * Const.Cpd);
        }

        /// <summary>Convective velocity scale of a radiatively driven layer,
        /// m/s. Wood's definition:
        ///
        ///     w*^3 = 2.5 integral of (g/theta_v) w'theta'_v dz over the depth
        ///
        /// For a layer driven from its TOP the buoyancy flux runs linearly from
        /// zero at the base to its full value at the top, so the integral is
        /// half the depth times the top value. Wood reports w* of 0.25 to
        /// 1.25 m/s in stratocumulus-topped boundary layers, and that is the
        /// band this has to land in.</summary>
        public static double ConvectiveVelocity(double coolingWPerM2, double depthM,
                                                double densityKgPerM3, double thetaK)
        {
            double b = BuoyancyFlux(coolingWPerM2, densityKgPerM3, thetaK);
            if (b <= 0.0 || depthM <= 0.0) return 0.0;
            return Math.Pow(1.25 * depthM * b, 1.0 / 3.0);
        }

        /// <summary>Entrainment efficiency in Wood's closure
        /// we = A w*^3 / (h db), SOLVED against his observed depth band.
        ///
        /// 0.2 is the DRY convective boundary layer value, and it was used here
        /// first because it is the one number with a clean textbook source.
        /// Wood is explicit that it is the wrong one: a stratocumulus-topped
        /// layer runs "much greater", with some observations implying above
        /// unity.
        ///
        /// Using 0.2 anyway was not conservative, it was wrong, and the way it
        /// showed is worth recording. A canonical marine deck - 100 g/m2 under
        /// a 12 K lid with subtropical divergence - balanced at 493 m, which is
        /// BELOW ITS OWN CLOUD BASE at 520 m. The night-time deck therefore
        /// came out thinner than the clear-sky night it was supposed to be
        /// deeper than, and the whole mechanism read as a regression.
        ///
        /// So this is solved against the one measurement available: Wood puts
        /// the highest cloud fractions in shallow well-mixed layers with
        /// 0.5 km &lt; zi &lt; 1 km, so a canonical marine deck should balance near
        /// the middle of that, about 800 m. That gives 0.33 - above the dry
        /// value, below unity, and inside the range Wood describes.</summary>
        public const double DryConvectiveEfficiency = 0.2;
        public const double EntrainmentEfficiency = 0.33;

        /// <summary>Entrainment velocity at the cloud top, m/s.
        ///
        /// db is the buoyancy jump across the inversion, g dtheta / theta - the
        /// lid the circulation has to pull air down through. A stronger lid
        /// entrains more slowly, which is why a strong subsidence inversion
        /// holds a deck flat and a weak one lets it grow into cumulus.</summary>
        public static double EntrainmentRate(double coolingWPerM2, double depthM,
                                             double densityKgPerM3, double thetaK,
                                             double inversionJumpK)
        {
            double w = ConvectiveVelocity(coolingWPerM2, depthM, densityKgPerM3, thetaK);
            if (w <= 0.0 || depthM <= 0.0) return 0.0;
            double db = Const.G * Math.Max(inversionJumpK, 0.1) / thetaK;
            return EntrainmentEfficiency * w * w * w / (depthM * db);
        }

        /// <summary>Large-scale subsidence at the top of the boundary layer,
        /// m/s, as a divergence times a height.
        ///
        /// A deck sits where entrainment lifting the inversion and subsidence
        /// pushing it down are in balance, so there has to be something on the
        /// other side of the entrainment or every deck grows without limit.
        /// Subtropical divergence is observed around 3e-6 per second, which at
        /// a kilometre is 3 mm/s - the same order as the entrainment, which is
        /// what makes the balance a real one rather than one term dominating.</summary>
        public const double SubtropicalDivergence = 3.0e-6;

        public static double Subsidence(double depthM, double divergencePerS)
        {
            return divergencePerS * Math.Max(depthM, 0.0);
        }

        /// <summary>Equilibrium depth of the radiatively driven BOUNDARY
        /// LAYER, m: where entrainment and subsidence balance. The cloud is the
        /// top part of it, not all of it - Wood's cloud thicknesses are 200 to
        /// 500 m inside layers 0.5 to 1 km deep.
        ///
        /// Worth noting what the algebra does here. Entrainment is
        /// A w*^3/(h db) and w*^3 is 1.25 h b, so the depth cancels and the
        /// entrainment velocity does not depend on it at all - it depends only
        /// on the cooling and the lid. Subsidence is a divergence times the
        /// depth, which grows. So the equilibrium depth is LINEAR in the
        /// cooling, and the diurnal swing in depth is exactly the diurnal swing
        /// in the net cooling. That is what makes the amplitude a real test of
        /// the shortwave term rather than a test of this solver.
        ///
        /// Bisection rather than algebra because the entrainment depends on the
        /// depth through w*, which depends on the depth again through the
        /// integral. Both sides grow with depth, so there is one crossing and
        /// it is easy to find.</summary>
        public static double EquilibriumDepth(double lwpKgPerM2, double freeTropRh,
                                              double sinSolarElevation,
                                              double densityKgPerM3, double thetaK,
                                              double inversionJumpK,
                                              double divergencePerS,
                                              double maxDepthM = 3000.0)
        {
            double cooling = NetCooling(lwpKgPerM2, freeTropRh, sinSolarElevation);
            if (cooling <= 0.0) return 0.0;
            double lo = 1.0, hi = maxDepthM;
            for (int i = 0; i < 60; i++)
            {
                double h = 0.5 * (lo + hi);
                double we = EntrainmentRate(cooling, h, densityKgPerM3, thetaK,
                                            inversionJumpK);
                double ws = Subsidence(h, divergencePerS);
                if (we > ws) lo = h; else hi = h;
            }
            return 0.5 * (lo + hi);
        }

        /// <summary>Step the boundary-layer depth forward, m.
        ///
        ///     dzi/dt = we - ws
        ///
        /// The equilibrium above is where those two balance, but a deck does
        /// not sit at equilibrium: it takes hours to deepen, so it LAGS the
        /// forcing. That lag is why the observed maximum is in the early
        /// morning BEFORE SUNRISE rather than at midnight - the deck is still
        /// deepening all night and only turns over once the sun starts
        /// cancelling the cooling.
        ///
        /// Without this the night comes out flat: the instantaneous
        /// equilibrium is the same at dusk as at dawn, so the model has a
        /// plateau where the measurement has a peak. The equilibrium is the
        /// right answer to a question nobody asked.
        ///
        /// AND THE ANSWER IT GIVES IS THAT THIS CANNOT BE THE MECHANISM. The
        /// relaxation time of the depth is one over the divergence, because
        /// subsidence is the only term that depends on it - at 3e-6 per second
        /// that is 93 hours, about four days. A layer with a four-day memory
        /// cannot follow a twenty-four-hour forcing, and integrated properly
        /// the diurnal amplitude comes out at 2.3% of the mean where Wood
        /// measures over 20%.
        ///
        /// Read from the instantaneous equilibrium instead it looks like 27%,
        /// which is a good match to the measurement and is an artefact of
        /// ignoring the adjustment time. That near-miss is worth recording: a
        /// wrong mechanism that reproduces the right number is harder to catch
        /// than one that does not.
        ///
        /// So the observed diurnal cycle in liquid water path is NOT the
        /// inversion moving. It has to be DECOUPLING - by day the circulation
        /// weakens, the cloud layer is cut off from the surface moisture
        /// supply, and the cloud thins inside a boundary layer whose depth has
        /// barely changed. Wood describes the indicators (a weakly stable
        /// interface forming below cloud base, the buoyancy flux going negative
        /// there) and this model does not have it. That is the next thing to
        /// build, and it is written here rather than left as a surprise.</summary>
        public static double Step(double depthM, double dtSeconds,
                                  double lwpKgPerM2, double freeTropRh,
                                  double sinSolarElevation,
                                  double densityKgPerM3, double thetaK,
                                  double inversionJumpK, double divergencePerS)
        {
            double cooling = NetCooling(lwpKgPerM2, freeTropRh, sinSolarElevation);
            double we = cooling > 0.0
                      ? EntrainmentRate(cooling, Math.Max(depthM, 1.0),
                                        densityKgPerM3, thetaK, inversionJumpK)
                      : 0.0;
            double ws = Subsidence(depthM, divergencePerS);
            return Math.Max(depthM + (we - ws) * dtSeconds, 1.0);
        }

        /// <summary>Run a full diurnal cycle to a repeating state and report
        /// the depth hour by hour, starting at local midnight.
        ///
        /// Spun up over several days, because the answer that matters is the
        /// cycle the deck settles into and not the one it starts from.</summary>
        public static double[] DiurnalCycle(double lwpKgPerM2, double freeTropRh,
                                            double densityKgPerM3, double thetaK,
                                            double inversionJumpK,
                                            double divergencePerS,
                                            int stepsPerHour = 60, int days = 6)
        {
            double zi = 500.0;
            double dt = 3600.0 / stepsPerHour;
            var outp = new double[24 * stepsPerHour];
            for (int d = 0; d < days; d++)
            {
                for (int k = 0; k < 24 * stepsPerHour; k++)
                {
                    double hour = (double)k / stepsPerHour;
                    zi = Step(zi, dt, lwpKgPerM2, freeTropRh,
                              SolarElevation(hour), densityKgPerM3, thetaK,
                              inversionJumpK, divergencePerS);
                    if (d == days - 1) outp[k] = zi;
                }
            }
            return outp;
        }

        /// <summary>Sine of the solar elevation at a local hour, for a point on
        /// the equator at equinox - the simplest honest diurnal cycle, and
        /// enough to ask whether the deck peaks before dawn.</summary>
        public static double SolarElevation(double localHour)
        {
            double h = (localHour / 24.0) * 2.0 * Math.PI;
            return -Math.Cos(h);   // 0h midnight -> -1, 12h noon -> +1
        }
    }
}
