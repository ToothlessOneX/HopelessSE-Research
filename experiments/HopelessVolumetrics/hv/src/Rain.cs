// Rain falling through dry air, and the water it gives back.
//
// WHY THIS FILE EXISTS. Plume.cs sheds condensate as precipitation and then
// forgets it: qt comes down, sl keeps the latent heat, and the water is gone
// from the model. That is right for the plume and wrong for the atmosphere.
// The rain falls several kilometres through air the same plumes have left at
// 10 to 20 percent relative humidity, and in air that dry a millimetre-scale
// drop does not survive the trip. The vapour it leaves behind is one of the
// terms that sets free-tropospheric humidity, and Humidity.cs was missing it.
//
// WHAT IT IS WORTH, measured before it was built. On a tropical sounding the
// population sheds 98 percent of its rain above 2 km, and the rain mass
// falling through 5 km is large enough that total evaporation of it would
// double the moistening the detrainment term supplies, and at 8 to 9 km would
// treble it. Total evaporation is of course not what happens - which is the
// whole reason this is integrated rather than assumed.
//
// NOTHING HERE IS FITTED. The chain is:
//
//   drop size      <- Marshall and Palmer (1948) from the model's own rain rate
//   fall speed     <- Atlas and Ulbrich (1977)
//   evaporation    <- diffusional growth with the latent-heat correction
//   ventilation    <- Pruppacher and Klett, as given by Seifert and Beheng (2006)
//
// and the one quantity that would otherwise have to be chosen - how much of
// the rain evaporates - comes out of the integration, because the evaporation
// rate carries a factor (1 - RH) and RH is the thing being solved for. A dry
// layer evaporates its rain and moistens itself until it stops being dry. That
// is a negative feedback with no free strength, and it is why this closes.
using System;

namespace HopelessVolumetrics
{
    public static class Rain
    {
        /// <summary>Marshall and Palmer (1948) slope, per metre of drop RADIUS:
        ///
        ///     Lambda = 8200 * RR^-0.21      RR in mm/h
        ///
        /// Stull's Practical Meteorology prints it this way (eq 7.33, with
        /// N = (N0/Lambda) exp(-Lambda R) for drops larger than radius R);
        /// the form usually quoted from the original paper is 4.1 RR^-0.21 per
        /// mm of DIAMETER, and 4.1 per mm in diameter is 8200 per m in radius,
        /// so the two agree. Checking that was worth the minute it took: the
        /// radius/diameter factor of two is cubed by the time it reaches a drop
        /// mass.</summary>
        public const double SlopeCoefficient = 8200.0;
        public const double SlopeExponent = -0.21;

        /// <summary>Atlas and Ulbrich (1977): v = 3.78 D^(2/3) m/s, D in mm.
        /// Against Gunn and Kinzer's measurements this gives 3.78 m/s at 1 mm
        /// where they measured 4.03, 6.0 at 2 mm where they measured 6.5, and
        /// 9.5 at 4 mm where they measured 8.8 - within about ten percent
        /// across the whole raindrop range, from one power law.</summary>
        public const double FallSpeedCoefficient = 3.78;
        public const double FallSpeedExponent = 2.0 / 3.0;

        /// <summary>Ventilation, Pruppacher and Klett as written by Seifert and
        /// Beheng (2006):  f = 0.78 + 0.308 Sc^(1/3) Re^(1/2).
        ///
        /// NOT a refinement. A falling drop sweeps out air faster than vapour
        /// can diffuse away from it, and for an ordinary 1 mm drop the factor
        /// is about 4.2 - so leaving it out would have understated the
        /// evaporation by a factor of four and this whole term would have
        /// looked negligible.</summary>
        public const double VentilationA = 0.78;
        public const double VentilationB = 0.308;

        /// <summary>Mass-weighted mean drop radius for a Marshall-Palmer
        /// spectrum, m. With n(a) proportional to exp(-Lambda a) and mass to
        /// a^3, the mass-weighted mean is the ratio of the fourth moment to the
        /// third, which is exactly 4/Lambda - no integration needed.
        ///
        /// It comes out 0.19 mm radius at 0.01 mm/h, 0.79 mm at 10 mm/h and
        /// 1.28 mm at 100 mm/h: drizzle, rain and downpour, from the rain rate
        /// alone.</summary>
        public static double MassWeightedRadius(double rainRateMmPerHour)
        {
            double rr = Math.Max(rainRateMmPerHour, 1e-6);
            double lambda = SlopeCoefficient * Math.Pow(rr, SlopeExponent);
            return 4.0 / Math.Max(lambda, 1e-9);
        }

        /// <summary>Terminal fall speed of a drop of this radius, m/s.</summary>
        public static double FallSpeed(double radiusM)
        {
            double dMm = 2000.0 * Math.Max(radiusM, 0.0);
            return FallSpeedCoefficient * Math.Pow(dMm, FallSpeedExponent);
        }

        /// <summary>Thermal conductivity of air, W/(m K). Linear in temperature
        /// about 0 C, the standard form.</summary>
        public static double ThermalConductivity(double tC)
        {
            return 4.1868e-3 * (5.69 + 0.017 * tC);
        }

        /// <summary>Diffusivity of water vapour in air, m^2/s. Rises steeply
        /// with temperature and inversely with pressure, so a drop at 10 km
        /// evaporates into air that carries vapour away about twice as readily
        /// as at the surface.</summary>
        public static double VapourDiffusivity(double tC, double pHpa)
        {
            double tK = Math.Max(tC + 273.15, 1.0);
            return 2.11e-5 * Math.Pow(tK / 273.15, 1.94)
                 * (Const.P0 / Math.Max(pHpa, 1e-3));
        }

        /// <summary>Dynamic viscosity of air, kg/(m s). Sutherland's law.</summary>
        public static double DynamicViscosity(double tC)
        {
            double tK = Math.Max(tC + 273.15, 1.0);
            return 1.458e-6 * tK * Math.Sqrt(tK) / (tK + 110.4);
        }

        /// <summary>The denominator of the diffusional growth equation,
        ///
        ///     a da/dt = (RH - 1) / (Fk + Fd)
        ///
        /// Fd is how fast vapour can diffuse away from the drop and Fk is how
        /// much the latent heat of evaporation COOLS the drop, which lowers its
        /// own saturation vapour pressure and slows the evaporation down. Fk is
        /// about a third of the total in the middle troposphere, so a drop that
        /// did not have to cool itself would evaporate half again as fast.
        /// Leaving the thermal term out is the classic way to get this wrong.
        /// </summary>
        public static double GrowthDenominator(double tC, double pHpa)
        {
            double tK = Math.Max(tC + 273.15, 1.0);
            double es = 100.0 * Thermo.SaturationVapourPressure(tC);   // Pa
            double dv = VapourDiffusivity(tC, pHpa);
            double k = ThermalConductivity(tC);
            double fd = Const.RhoWater * Const.Rv * tK / Math.Max(dv * es, 1e-30);
            double fk = (Const.Lv / (Const.Rv * tK) - 1.0)
                      * Const.RhoWater * Const.Lv / Math.Max(k * tK, 1e-30);
            return fd + Math.Max(fk, 0.0);
        }

        /// <summary>Ventilation factor for a drop of this radius falling at its
        /// terminal speed through this air.</summary>
        public static double VentilationFactor(double radiusM, double tC,
                                                double pHpa)
        {
            if (radiusM <= 0.0) return VentilationA;
            double tK = Math.Max(tC + 273.15, 1.0);
            double rho = 100.0 * pHpa / (Const.Rd * tK);
            double mu = DynamicViscosity(tC);
            double dv = VapourDiffusivity(tC, pHpa);
            double v = FallSpeed(radiusM);
            double re = 2.0 * rho * radiusM * v / Math.Max(mu, 1e-30);
            double sc = mu / Math.Max(rho * dv, 1e-30);
            return VentilationA + VentilationB * Math.Pow(sc, 1.0 / 3.0)
                                * Math.Sqrt(Math.Max(re, 0.0));
        }

        /// <summary>How much the SQUARE of a drop's radius shrinks over one
        /// metre of fall, m^2 per m.
        ///
        /// The square, because the growth equation is linear in a da and so
        /// integrates cleanly in a^2 - and because a drop that evaporates to
        /// nothing reaches a^2 = 0 at a finite height instead of taking an
        /// infinite number of ever-smaller steps to get there. Integrating the
        /// radius directly, with its 1/a, is how a drop integration turns into
        /// a stiff one.</summary>
        public static double ShrinkRate(double radiusM, double tC, double pHpa,
                                         double rh)
        {
            if (radiusM <= 0.0) return 0.0;
            double sub = 1.0 - Math.Min(rh, 1.0);
            if (sub <= 0.0) return 0.0;
            double fv = VentilationFactor(radiusM, tC, pHpa);
            double v = Math.Max(FallSpeed(radiusM), 1e-6);
            return 2.0 * sub * fv / (GrowthDenominator(tC, pHpa) * v);
        }

        /// <summary>Fall a rain shaft down a column and report the water it
        /// leaves in each level, kg of vapour per kg of the shaft's own mass
        /// flux units - the same units the shed array came in.
        ///
        /// <paramref name="shed"/> is what the clouds hand to the rain at each
        /// level, lowest bin first, in any consistent flux unit.
        /// <paramref name="rainRate"/> is the SAME quantity expressed as a
        /// physical rain rate in mm/h, which is what sets the drop size; it is
        /// carried separately because the flux units above are arbitrary and
        /// Marshall-Palmer is not.
        ///
        /// Returns the evaporated water per level in the flux units of
        /// <paramref name="shed"/>, and leaves what reaches the ground in
        /// <paramref name="surface"/>.</summary>
        public static double[] Evaporate(Sounding s, double[] shed,
                                          double[] rainRate, double[] rh,
                                          double dz, out double surface)
        {
            int n = shed.Length;
            var evap = new double[n];
            double flux = 0.0;       // rain flux passing through, shed's units
            double rate = 0.0;       // the same flux in mm/h
            double a2 = 0.0;         // mass-weighted radius squared, m^2
            for (int i = n - 1; i >= 0; i--)
            {
                // Add what this level sheds, at the drop size its own rain rate
                // implies, mass-weighting the radius into what is already
                // falling.
                if (shed[i] > 0.0)
                {
                    // The drop size goes with the rate of the WHOLE SHAFT at
                    // this level, not with what this one level added to it.
                    //
                    // Marshall-Palmer's rain rate is the rate of the
                    // precipitation that exists, and a drop falling through a
                    // cloud grows by sweeping up the water it passes - which is
                    // why heavy rain has big drops at all. Sizing each level's
                    // contribution by that level's own small increment gave a
                    // convective core raining at 400 mm/h a spectrum of
                    // drizzle drops, and then 99.8 percent of its rain
                    // evaporated: a 400 mm/h core that delivers nothing.
                    rate += rainRate[i];
                    double aNew = MassWeightedRadius(rate);
                    double a = Math.Sqrt(Math.Max(a2, 0.0));
                    double tot = flux + shed[i];
                    a = Math.Max((a * flux + aNew * shed[i])
                                 / Math.Max(tot, 1e-30), aNew);
                    a2 = a * a;
                    flux = tot;
                }
                if (flux <= 0.0 || a2 <= 0.0) continue;

                double z = (i + 0.5) * dz;
                double tC = s.EnvTempAt(z);
                double p = Thermo.PressureAtHeight(s.SurfacePressure, tC, z);
                double shrink = ShrinkRate(Math.Sqrt(a2), tC, p,
                                           i < rh.Length ? rh[i] : 0.0);
                double a2Next = a2 - shrink * dz;
                if (a2Next <= 0.0)
                {
                    // The shaft does not reach the next level down. All of it
                    // becomes vapour here. This is virga, and it is the normal
                    // fate of light rain under a dry mid-troposphere.
                    evap[i] += flux;
                    flux = 0.0; rate = 0.0; a2 = 0.0;
                    continue;
                }
                // Mass goes as the cube of the radius, so as the three-halves
                // power of its square.
                double keep = Math.Pow(a2Next / a2, 1.5);
                double lost = flux * (1.0 - keep);
                evap[i] += lost;
                flux -= lost;
                rate *= keep;
                a2 = a2Next;
            }
            surface = flux;
            return evap;
        }
    }
}
