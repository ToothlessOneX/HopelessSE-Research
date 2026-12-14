// Moist-air thermodynamics. No game types, no rendering, no tuning constants.
// Everything here is a textbook relation with a named source, because the whole
// point is that the cloud is DERIVED from this rather than drawn to look right.
using System;

namespace HopelessVolumetrics
{
    /// <summary>Physical constants. SI unless a name says otherwise.</summary>
    public static class Const
    {
        public const double G = 9.80665;        // m/s^2
        public const double Rd = 287.058;       // J/(kg K), dry air
        public const double Rv = 461.495;       // J/(kg K), water vapour
        public const double Eps = Rd / Rv;      // 0.622, ratio of molar masses
        public const double Cpd = 1005.0;       // J/(kg K), dry air at constant pressure
        public const double Lv = 2.501e6;       // J/kg, latent heat of vaporisation at 0 C
        public const double RhoWater = 1000.0;  // kg/m^3
        public const double P0 = 1013.25;       // hPa, standard sea-level pressure
        public const double T0 = 288.15;        // K, standard sea-level temperature

        /// <summary>Dry adiabatic lapse rate, g/cp = 9.76 K/km.</summary>
        public const double DryLapse = G / Cpd;
    }

    public static class Thermo
    {
        /// <summary>Saturation vapour pressure over liquid water, hPa, T in Celsius.
        /// Bolton (1980) eq. 10; within 0.1% over -35..+35 C.</summary>
        public static double SaturationVapourPressure(double tC)
        {
            return 6.112 * Math.Exp(17.67 * tC / (tC + 243.5));
        }

        /// <summary>Saturation vapour pressure over ICE, hPa, T in Celsius.
        ///
        /// Alduchov and Eskridge (1996), the improved Magnus form over ice:
        /// 6.1115 exp(22.452 T / (T + 272.55)), accurate well past -80 C.
        ///
        /// THIS IS NOT A REFINEMENT OF THE LIQUID FORMULA, it is a different
        /// curve, and the gap between them is what makes high cloud possible.
        /// Ice holds vapour less tightly than water does, so cold air can be
        /// SUPERSATURATED WITH RESPECT TO ICE while still unsaturated with
        /// respect to liquid:
        ///
        ///     at   0 C   e_i / e_w = 1.000
        ///     at -20 C             = 0.820
        ///     at -40 C             = 0.676
        ///     at -55 C             = 0.584
        ///
        /// So air at 60% relative humidity, which would make no liquid cloud at
        /// any temperature, is ice-supersaturated at -55 C and grows cirrus.
        /// With only the liquid curve in the model there was no way to express
        /// that, which is why there was no high cloud - not because nothing
        /// drew it, but because nothing could form it.</summary>
        public static double SaturationVapourPressureIce(double tC)
        {
            return 6.1115 * Math.Exp(22.452 * tC / (tC + 272.55));
        }

        /// <summary>Saturation mixing ratio over ice at (T, p), kg/kg.</summary>
        public static double SaturationMixingRatioIce(double tC, double pHpa)
        {
            return MixingRatio(pHpa, SaturationVapourPressureIce(tC));
        }

        /// <summary>Ratio of ice to liquid saturation vapour pressure. One at
        /// the freezing point, falling steadily below it - this single number is
        /// the whole reason cirrus exists.</summary>
        public static double IceToLiquidSaturation(double tC)
        {
            double w = SaturationVapourPressure(tC);
            if (w <= 0.0) return 1.0;
            return SaturationVapourPressureIce(tC) / w;
        }

        /// <summary>Relative humidity with respect to ICE, given the relative
        /// humidity with respect to liquid water. Above one, ice grows.</summary>
        public static double RelativeHumidityOverIce(double rhLiquid, double tC)
        {
            double r = IceToLiquidSaturation(tC);
            return r > 0.0 ? rhLiquid / r : rhLiquid;
        }

        /// <summary>Density of bulk ice, kg/m^3. Crystals are not solid blocks
        /// of it, but the optical relation wants the density of the substance
        /// the mass is made of.</summary>
        public const double RhoIce = 917.0;

        /// <summary>Inverse of the above: the temperature at which vapour pressure
        /// e (hPa) saturates. This is the dew point.</summary>
        public static double DewPointFromVapourPressure(double eHpa)
        {
            if (eHpa <= 0.0) return double.NegativeInfinity;
            double l = Math.Log(eHpa / 6.112);
            return 243.5 * l / (17.67 - l);
        }

        /// <summary>Dew point from temperature and relative humidity (0..1).</summary>
        public static double DewPoint(double tC, double rh)
        {
            if (rh <= 0.0) return double.NegativeInfinity;
            return DewPointFromVapourPressure(SaturationVapourPressure(tC) * Math.Min(rh, 1.0));
        }

        /// <summary>Mass of vapour per mass of dry air, kg/kg.</summary>
        public static double MixingRatio(double pHpa, double eHpa)
        {
            double d = pHpa - eHpa;
            if (d <= 1e-6) return 0.0;
            return Const.Eps * eHpa / d;
        }

        /// <summary>Saturation mixing ratio at (T, p).</summary>
        public static double SaturationMixingRatio(double tC, double pHpa)
        {
            return MixingRatio(pHpa, SaturationVapourPressure(tC));
        }

        /// <summary>Air density, kg/m^3, including the vapour contribution.</summary>
        public static double AirDensity(double tC, double pHpa, double eHpa)
        {
            double tK = tC + 273.15;
            // p = rho_d Rd T + rho_v Rv T, with pressures in Pa
            double pd = (pHpa - eHpa) * 100.0;
            double pv = eHpa * 100.0;
            return pd / (Const.Rd * tK) + pv / (Const.Rv * tK);
        }

        /// <summary>Height of the lifting condensation level above the surface, metres.
        /// Espy's rule: the dry adiabat cools at ~9.8 K/km while the dew point falls at
        /// ~1.8 K/km, so the 8 K/km gap closes at 125 m per K of spread.</summary>
        public static double LiftingCondensationLevel(double tC, double dewC)
        {
            double spread = tC - dewC;
            if (spread <= 0.0) return 0.0;
            return 125.0 * spread;
        }

        /// <summary>Saturated (moist) adiabatic lapse rate, K/m, at temperature T and
        /// pressure p. Standard form; reduces toward the dry rate as vapour vanishes.</summary>
        public static double MoistLapseRate(double tC, double pHpa)
        {
            double tK = tC + 273.15;
            double ws = SaturationMixingRatio(tC, pHpa);
            double num = 1.0 + (Const.Lv * ws) / (Const.Rd * tK);
            double den = Const.Cpd + (Const.Lv * Const.Lv * ws * Const.Eps) / (Const.Rd * tK * tK);
            return Const.G * num / den;
        }

        /// <summary>Pressure at a height above a reference level, hypsometric, hPa.</summary>
        public static double PressureAtHeight(double pBaseHpa, double tMeanC, double dz)
        {
            double tK = tMeanC + 273.15;
            return pBaseHpa * Math.Exp(-Const.G * dz / (Const.Rd * tK));
        }

        /// <summary>How fast the saturation mixing ratio climbs with
        /// temperature, per kelvin. Clausius-Clapeyron: dqs/dT = qs L / (Rv
        /// T^2).</summary>
        public static double SaturationSlope(double tC, double pHpa)
        {
            double tK = tC + 273.15;
            double qs = SaturationMixingRatio(tC, pHpa);
            return qs * Const.Lv / (Const.Rv * tK * tK);
        }

        /// <summary>SATURATION ADJUSTMENT: move water between vapour and cloud
        /// until the parcel's temperature and its humidity agree.
        ///
        /// THIS HAS TO BE SOLVED AND NOT ITERATED NAIVELY, and the naive
        /// version is a trap worth describing because it looks right and is
        /// silently inert. Condense the excess, release its latent heat, and
        /// the parcel is now WARMER - so it is no longer saturated, and the
        /// obvious next pass evaporates every drop of it straight back and
        /// cools the parcel to exactly where it started. Alternating passes do
        /// not converge on the answer; they oscillate between two wrong ones,
        /// and the parcel crosses a mountain on a dry adiabat with its cloud
        /// flickering on and off. Measured, before this existed: a parcel
        /// lifted 1,200 m came out 6.5 K too cold and shed no water at all.
        ///
        /// What is actually wanted is the dC that satisfies
        ///
        ///     q - dC = q_s(T + L dC / cp,  p)
        ///
        /// and Newton's method on it converges in two steps because the
        /// derivative is just -1 - (L/cp) dq_s/dT. The bounds are physical:
        /// no more vapour can condense than there is, and no more cloud can
        /// evaporate than there is.</summary>
        public static void SaturationAdjust(ref double tC, ref double q,
                                            ref double ql, double pHpa,
                                            int iterations = 6)
        {
            double k = Const.Lv / Const.Cpd;
            for (int i = 0; i < iterations; i++)
            {
                double qs = SaturationMixingRatio(tC, pHpa);
                double f = q - qs;
                if (Math.Abs(f) < 1e-10) return;
                if (f < 0.0 && ql <= 0.0) return;        // dry and subsaturated
                double step = f / (1.0 + k * SaturationSlope(tC, pHpa));
                if (step > q) step = q;                  // cannot condense more than there is
                if (step < -ql) step = -ql;              // nor evaporate more than there is
                if (Math.Abs(step) < 1e-12) return;
                q -= step;
                ql += step;
                tC += k * step;
            }
        }

        /// <summary>Psychrometric constant, hPa per K: cp*p/(eps*L) with the
        /// pressure factored out, so the constant is per hPa of pressure.
        /// 6.53e-4 /K is the value in every psychrometric table.</summary>
        public const double PsychrometricPerHpa = 6.53e-4;

        /// <summary>WET-BULB temperature, C: what a thermometer with a wet
        /// sock reads, which is what the air cools to when rain evaporates
        /// into it.
        ///
        /// THE REASON THIS MATTERS IS SNOW. Whether what falls out of a cloud
        /// is rain or snow is decided by the wet bulb and not by the dry bulb,
        /// because a melting snowflake sits in its own evaporatively cooled
        /// skin of air: snow falls through air several degrees above freezing
        /// and reaches the ground, provided that air is dry enough that its
        /// wet bulb is still near zero. Forecasting it off the dry bulb turns
        /// every marginal snow event into rain.
        ///
        /// Solved rather than approximated: e_s(Tw) - e = gamma * p * (T - Tw)
        /// is monotone in Tw, so thirty bisections nail it to a thousandth of
        /// a degree.</summary>
        public static double WetBulb(double tC, double dewC, double pHpa)
        {
            if (dewC >= tC) return tC;
            double e = SaturationVapourPressure(dewC);
            double lo = dewC, hi = tC;
            for (int i = 0; i < 40; i++)
            {
                double mid = 0.5 * (lo + hi);
                double f = SaturationVapourPressure(mid) - e
                         - PsychrometricPerHpa * pHpa * (tC - mid);
                if (f > 0.0) hi = mid; else lo = mid;
            }
            return 0.5 * (lo + hi);
        }

        /// <summary>Volume extinction coefficient of a cloud, per metre.
        ///
        /// tau = 3 * LWP / (2 * rho_w * r_eff), so per unit depth
        /// sigma = 3 * LWC / (2 * rho_w * r_eff).
        ///
        /// This is why the renderer must not carry a tuned "density" number: the
        /// opacity of a cloud is fixed by how much water is in it and how big the
        /// droplets are, both of which the simulation already knows.</summary>
        public static double ExtinctionCoefficient(double lwcKgPerM3, double effRadiusM)
        {
            if (effRadiusM <= 0.0) return 0.0;
            return 3.0 * lwcKgPerM3 / (2.0 * Const.RhoWater * effRadiusM);
        }

        /// <summary>Optical depth through a slab of given thickness.</summary>
        public static double OpticalDepth(double lwcKgPerM3, double effRadiusM, double thicknessM)
        {
            return ExtinctionCoefficient(lwcKgPerM3, effRadiusM) * thicknessM;
        }
    }
}
