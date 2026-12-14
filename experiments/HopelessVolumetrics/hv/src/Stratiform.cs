// RAIN THAT IS NOT A SHOWER.
//
// THE GAP THIS CLOSES, in the model's own words up to now: "Every millimetre
// in here is CONVECTIVE: it comes from a plume that rose, condensed and shed
// precipitation. The model has no stratiform rain - no gentle all-day drizzle
// out of a frontal surface being lifted over cold air - and in the
// midlatitudes in winter that is most of the rain there is." A cold
// midlatitude week read overcast and dry, and the overcast was real: the
// synoptic field lifts the air, the cover field paints the frontal deck, and
// nothing could rain it out because the condensation level sat above the
// boundary layer and no plume could reach it.
//
// WHAT MAKES THIS RAIN INSTEAD. A front does not lift a bubble a few hundred
// metres across at several metres a second; it lifts a sheet a thousand
// kilometres across at a few centimetres a second, for a day. The rate is
// trivial and the volume is enormous, and the arithmetic that follows is the
// whole of it:
//
//     C = integral over the saturated layer of  rho * w * (-dq_s/dz) dz
//
// Condensation is what the rising air cannot hold any more. Nothing in that
// expression is free: rho, q_s and the moist lapse rate are thermodynamics,
// w is the synoptic ascent the cloud field is already drawn from, and the
// limits are the condensation level and the top of the ascent.
//
// A CHECK OF THE ORDER OF MAGNITUDE, before any code: w = 5 cm/s through a
// 4 km layer whose saturation mixing ratio falls from 3.8 to 0.8 g/kg gives
// rho * w * dq_s = 1.0 * 0.05 * 3.0e-3 = 1.5e-4 kg/(m^2 s), and a kilogram of
// water per square metre is a millimetre, so that is 0.54 mm/h. Observed
// nimbostratus rains at 1 to 3 mm/h. The mechanism is the right size before a
// single constant is chosen.
//
// WHAT REACHES THE GROUND IS NOT WHAT CONDENSES. Most of a stratiform deck is
// cloud droplets that never fall. The conversion is the Wegener-Bergeron-
// Findeisen process: ice crystals in the cold upper part of the deck sit in
// air that is saturated with respect to WATER and therefore supersaturated
// with respect to ICE, so they grow by vapour diffusion while the droplets
// around them evaporate. That growth is a race against the clock - a crystal
// has only the time it takes to fall through the deck - and that race is what
// decides whether a deck rains or just sits there.
//
// So there is no precipitation-efficiency constant in this file. There is a
// growth time, from the diffusional growth equation; a residence time, from
// the deck's depth and the fall speed; and the rest is arithmetic.
using System;

namespace HopelessVolumetrics
{
    public struct StratiformResult
    {
        public bool Present;
        public double BaseM, TopM;
        public double BaseTempC, TopTempC;

        /// <summary>Everything the ascent condenses, mm/h of liquid water.
        /// Most of this stays in the cloud.</summary>
        public double CondensationMmPerHour;

        /// <summary>What leaves the cloud base as precipitation, mm/h.</summary>
        public double CloudBaseMmPerHour;

        /// <summary>What reaches the ground after falling through the air
        /// below, mm/h.</summary>
        public double SurfaceMmPerHour;

        /// <summary>CloudBase / Condensation. Reported rather than chosen.
        /// </summary>
        public double Efficiency;

        /// <summary>Condensation-weighted fraction of the deck that is ice.
        /// </summary>
        public double IceFraction;

        /// <summary>Condensation-weighted mean fall distance to the cloud
        /// base, metres, and the time that takes.</summary>
        public double MeanFallM, MeanResidenceS;

        public double AscentMs;

        /// <summary>How much of it the ground supplied.</summary>
        public double OrographicMs;

        /// <summary>When there is no deck, why not. A screen that says "dry"
        /// should be able to say which of the four reasons it is.</summary>
        public string Why;
    }

    public static class Stratiform
    {
        /// <summary>Latent heat of SUBLIMATION, J/kg, at 0 C. Ice grows
        /// straight out of the vapour, so the vaporisation value in Const is
        /// the wrong one by eleven per cent.</summary>
        public const double Ls = 2.834e6;

        /// <summary>Radius at which a particle stops being cloud and starts
        /// being precipitation, metres.
        ///
        /// A MEASURED ANCHOR, not a derivation: 100 micrometres is the
        /// conventional divide, and it is conventional because it is where the
        /// fall speed stops being negligible against the updraft that made the
        /// particle. Below it a crystal is carried; above it, it falls out.
        /// </summary>
        public const double PrecipRadiusM = 1.0e-4;

        /// <summary>The radius a crystal starts from, metres: a frozen cloud
        /// droplet. Ten micrometres is the mode of a continental cloud droplet
        /// spectrum, and the answer barely depends on it - growth goes as the
        /// SQUARE of the radius, so the first ten micrometres cost one per
        /// cent of the time the last ninety do.</summary>
        public const double NucleusRadiusM = 1.0e-5;

        /// <summary>Locatelli and Hobbs (1974), unrimed aggregates of
        /// dendrites: v = 0.8 D^0.16 m/s with D the maximum dimension in
        /// millimetres. A two millimetre aggregate falls at 0.89 m/s, which is
        /// the one metre a second everyone quotes for snow.</summary>
        public const double SnowFallCoefficient = 0.8;
        public const double SnowFallExponent = 0.16;

        /// <summary>Temperature at which half the condensate is frozen.
        ///
        /// THE SECOND MEASURED ANCHOR. Nothing freezes above 0 C and
        /// everything has frozen by about -38 C, where a pure water droplet
        /// freezes homogeneously with no nucleus at all; between those two the
        /// mixed-phase fraction is an observation, and aircraft campaigns put
        /// the half-way point near -15 C.
        ///
        /// It cannot be derived from first principles here because the primary
        /// ice nucleus count that would give it - Fletcher's exponential - is
        /// known to under-count real ice by two to four orders of magnitude,
        /// since ice multiplies itself by splintering and by aggregation. A
        /// formula that is famously wrong by 10,000 is not a better answer
        /// than a measurement.</summary>
        public const double HalfFreezeTempC = -15.0;
        public const double HomogeneousFreezeTempC = -38.0;

        /// <summary>How much of the condensate at this temperature is ice.
        /// </summary>
        public static double IceFraction(double tC)
        {
            if (tC >= 0.0) return 0.0;
            if (tC <= HomogeneousFreezeTempC) return 1.0;
            // A smooth S between the two fixed ends, half way at -15 C. The
            // width follows from the two ends and the midpoint rather than
            // being a third number: a logistic through (0, ~0) and (-38, ~1)
            // with its centre at -15.
            double k = 4.0 / Math.Abs(HalfFreezeTempC);
            double f = 1.0 / (1.0 + Math.Exp(k * (tC - HalfFreezeTempC)));
            // Pinned to exactly 0 and 1 at the ends so the fraction never
            // leaks ice into a warm cloud.
            double f0 = 1.0 / (1.0 + Math.Exp(k * (0.0 - HalfFreezeTempC)));
            double f1 = 1.0 / (1.0 + Math.Exp(k * (HomogeneousFreezeTempC
                                                   - HalfFreezeTempC)));
            double v = (f - f0) / Math.Max(f1 - f0, 1e-30);
            return v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
        }

        /// <summary>The Bergeron driving force: how much more vapour pressure
        /// the air holds at water saturation than ice can stand, hPa.
        ///
        /// This is the whole of the Wegener-Bergeron-Findeisen process in one
        /// line. It is zero at 0 C, grows as the two saturation curves part,
        /// and PEAKS NEAR -12 C before the vapour runs out - which is why
        /// -12 C is the temperature every cloud physics text names and why a
        /// test in this project asserts it rather than assuming it.</summary>
        public static double WbfDrivingHpa(double tC)
        {
            if (tC >= 0.0) return 0.0;
            return Thermo.SaturationVapourPressure(tC)
                 - Thermo.SaturationVapourPressureIce(tC);
        }

        /// <summary>Supersaturation with respect to ice, for a crystal sitting
        /// in air that is saturated with respect to water. Dimensionless.
        /// </summary>
        public static double IceSupersaturation(double tC)
        {
            if (tC >= 0.0) return 0.0;
            double ei = Thermo.SaturationVapourPressureIce(tC);
            if (ei <= 0.0) return 0.0;
            return Thermo.SaturationVapourPressure(tC) / ei - 1.0;
        }

        /// <summary>The denominator of the diffusional growth equation for
        /// ICE, m s / kg. Same shape as Rain.GrowthDenominator but with the
        /// latent heat of sublimation and the saturation vapour pressure over
        /// ice, because that is the surface the vapour is condensing onto.
        /// </summary>
        public static double IceGrowthDenominator(double tC, double pHpa)
        {
            double tK = tC + 273.15;
            double k = Rain.ThermalConductivity(tC);
            double dv = Rain.VapourDiffusivity(tC, pHpa);
            double ei = Thermo.SaturationVapourPressureIce(tC) * 100.0;  // Pa
            double thermal = Ls * Ls / (k * Const.Rv * tK * tK);
            double vapour = Const.Rv * tK / (ei * dv);
            return thermal + vapour;
        }

        /// <summary>How long a crystal takes to grow from a frozen droplet to
        /// precipitation size by vapour diffusion alone, seconds.
        ///
        /// r dr/dt = S_i / (rho_ice * G_i), so r^2 is linear in time and the
        /// answer is closed form. Returns a very large number where no ice can
        /// grow at all, which the caller reads as "this layer contributes
        /// nothing".</summary>
        public static double CrystalGrowthSeconds(double tC, double pHpa)
        {
            double si = IceSupersaturation(tC);
            if (si <= 0.0) return double.MaxValue;
            double g = IceGrowthDenominator(tC, pHpa);
            double dr2 = PrecipRadiusM * PrecipRadiusM
                       - NucleusRadiusM * NucleusRadiusM;
            return dr2 * Thermo.RhoIce * g / (2.0 * si);
        }

        /// <summary>Fall speed of a snow aggregate of this maximum dimension,
        /// m/s. Dimension in metres.</summary>
        public static double SnowFallSpeed(double dimensionM)
        {
            double dMm = Math.Max(dimensionM, 1e-6) * 1000.0;
            return SnowFallCoefficient * Math.Pow(dMm, SnowFallExponent);
        }

        /// <summary>The fall speed the residence time is measured against: a
        /// snow aggregate at the precipitation threshold, which is about
        /// 0.7 m/s, blended with a drizzle drop's speed where the layer is
        /// warm.</summary>
        public static double FallSpeed(double tC)
        {
            double snow = SnowFallSpeed(2.0 * PrecipRadiusM);
            double drop = Rain.FallSpeed(PrecipRadiusM);
            double ice = IceFraction(tC);
            return ice * snow + (1.0 - ice) * drop;
        }

        /// <summary>Kessler (1969) autoconversion over a residence time: the
        /// warm half of the conversion, and the same scheme and the same two
        /// published constants the plume model already uses, so a stratus deck
        /// and a cumulus turn their liquid into rain by the same rule.
        /// </summary>
        public static double WarmConversion(double qlKgPerKg, double seconds)
        {
            double excess = qlKgPerKg - Plume.AutoconversionThreshold;
            if (excess <= 0.0 || seconds <= 0.0) return 0.0;
            double f = Plume.AutoconversionRate * seconds * excess
                     / Math.Max(qlKgPerKg, 1e-30);
            return f < 0.0 ? 0.0 : (f > 1.0 ? 1.0 : f);
        }

        /// <summary>Highest the ascending sheet is ever taken, metres. A
        /// backstop so the loop ends; the real ceiling is the tropopause,
        /// below.</summary>
        public const double CeilingM = 20000.0;
        public const double StepM = 50.0;

        /// <summary>Where the ascent stops: the tropopause.
        ///
        /// A sheet of air rising at a few centimetres a second does not stop
        /// at an inversion the way a thermal does - it has the whole weight of
        /// a weather system behind it - but it does stop at the tropopause,
        /// where the environment stops cooling with height and there is
        /// nothing left to be buoyant against. The sounding already carries
        /// that temperature as the floor its environment cools to, so the
        /// height follows from the lapse rate rather than being a number.
        ///
        /// It makes almost no difference to the rain, because the saturation
        /// mixing ratio at 8 km is already a thousandth of its value at the
        /// cloud base. It makes all the difference to the REPORTED deck top,
        /// which was coming out at 14 km and -70 C and would have been drawn
        /// that way.</summary>
        public static double TropopauseHeightM(Sounding s)
        {
            double drop = s.SurfaceTemp - s.TropopauseTemp;
            if (drop <= 0.0) return 0.0;
            double lapse = Math.Max(s.EnvLapse, 1e-4);
            return Math.Min(drop / lapse, CeilingM);
        }

        /// <summary>The whole calculation.
        ///
        /// <paramref name="ascentMs"/> is the MID-TROPOSPHERIC vertical
        /// velocity: the mean overturning plus whatever the wave is doing
        /// here, in centimetres a second, not metres. The ascent is not
        /// uniform with height - a circulation has mass coming in at the
        /// bottom and going out at the top, so its vertical motion is zero at
        /// the ground and zero at the tropopause and strongest in between -
        /// and that shape is applied here.
        ///
        /// THERE IS NO "HAS THE AIR BEEN LIFTED FAR ENOUGH" TEST, and the
        /// first version's was wrong. It asked whether Synoptic.Lift, the
        /// distance a parcel rises while crossing a weather system, had
        /// reached the condensation level, and on a 60 km planet that distance
        /// is a few metres because a parcel crosses the whole system in forty
        /// minutes - so nothing could ever rain. But a stratiform deck does
        /// not need air lifted from the ground; it needs a cloud layer and
        /// ascent through it. The condensation integral is its own test: where
        /// there is no saturated layer it returns nothing, without being
        /// asked.</summary>
        public static StratiformResult At(Sounding s, double ascentMs,
                                          bool maritime)
        {
            return At(s, ascentMs, 0.0, maritime);
        }

        /// <summary>The two ascents kept apart, because they have different
        /// shapes with height: the mean circulation's is a half sine and a
        /// front's is very nearly constant through the frontal zone.</summary>
        public static StratiformResult At(Sounding s, double meanAscentMs,
                                          double waveAscentMs, bool maritime)
        {
            return At(s, meanAscentMs, waveAscentMs, 0.0, 1000.0, maritime);
        }

        /// <summary>And with the ground's own lift, which has a third shape
        /// again: strongest at the surface, because that is where the ground
        /// is, and fading over the depth the mountain wave stays coherent
        /// through.</summary>
        public static StratiformResult At(Sounding s, double meanAscentMs,
                                          double waveAscentMs,
                                          double oroAscentMs, double oroScaleM,
                                          bool maritime)
        {
            var r = new StratiformResult();
            double ascentMs = meanAscentMs + waveAscentMs + oroAscentMs;
            r.AscentMs = ascentMs;
            r.OrographicMs = oroAscentMs;
            r.Why = "";

            if (ascentMs <= 0.0)
            { r.Why = "the air here is sinking"; return r; }

            double baseM = Parcel.CloudBase(s);
            if (double.IsNaN(baseM) || baseM < 0.0)
            { r.Why = "no condensation level"; return r; }

            double tropopause = TropopauseHeightM(s);
            if (tropopause <= baseM + StepM)
            { r.Why = "no room above the condensation level"; return r; }

            // The deck's base is the condensation level, and the air there is
            // at the temperature a dry adiabat from the surface gives.
            double tBase = s.SurfaceTemp - Const.DryLapse * baseM;
            double pBase = Thermo.PressureAtHeight(s.SurfacePressure,
                               0.5 * (s.SurfaceTemp + tBase), baseM);
            r.BaseM = baseM;
            r.BaseTempC = tBase;

            double t = tBase, p = pBase;
            double qs = Thermo.SaturationMixingRatio(t, p);
            double ql = 0.0;                 // cloud liquid+ice, kg/kg
            double condTotal = 0.0;          // kg/(m^2 s)
            double precipTotal = 0.0;        // kg/(m^2 s) leaving the base
            double iceWeighted = 0.0, fallWeighted = 0.0, resWeighted = 0.0;
            double topM = baseM, topT = tBase;
            double ceiling = Math.Min(CeilingM, tropopause);

            for (double z = baseM; z < ceiling; z += StepM)
            {
                double tNext = t - Thermo.MoistLapseRate(t, p) * StepM;
                double pNext = Thermo.PressureAtHeight(p,
                                   0.5 * (t + tNext), StepM);
                double qsNext = Thermo.SaturationMixingRatio(tNext, pNext);

                double drop = qs - qsNext;              // kg/kg, positive
                if (drop < 0.0) drop = 0.0;
                double e = Thermo.SaturationVapourPressure(t);
                double rho = Thermo.AirDensity(t, p, e);
                double zc = z + 0.5 * StepM;
                double w = meanAscentMs
                             * Overturning.MeanShape(zc, tropopause)
                         + waveAscentMs
                             * Overturning.WaveShape(zc, tropopause,
                                   Math.Max(s.InversionHeight, 200.0))
                         + oroAscentMs
                             * Orographic.Shape(zc, oroScaleM);
                double cond = rho * w * drop;           // kg/(m^2 s)

                // Everything below 0.01 g/kg of saturation mixing ratio is
                // noise: the integral has converged and the air is
                // effectively dry.
                if (qsNext < 1.0e-5 && z > baseM + StepM)
                { topM = z; topT = t; break; }

                condTotal += cond;
                ql += drop;

                // How long a particle made here has before it leaves the
                // deck.
                double fall = z + 0.5 * StepM - baseM;
                double v = FallSpeed(t);
                double res = v > 0.0 ? fall / v : 0.0;

                double ice = IceFraction(t);
                double tg = CrystalGrowthSeconds(t, p);
                double cold = tg >= double.MaxValue * 0.5 ? 0.0
                            : 1.0 - Math.Exp(-res / tg);
                double warm = WarmConversion(ql, res);
                double eff = ice * cold + (1.0 - ice) * warm;
                if (eff < 0.0) eff = 0.0; else if (eff > 1.0) eff = 1.0;

                double made = cond * eff;
                precipTotal += made;
                ql -= drop * eff;
                if (ql < 0.0) ql = 0.0;

                iceWeighted += cond * ice;
                fallWeighted += cond * fall;
                resWeighted += cond * res;

                t = tNext; p = pNext; qs = qsNext;
                topM = z + StepM; topT = tNext;
            }

            if (condTotal <= 0.0)
            { r.Why = "the ascent condenses nothing"; return r; }

            r.Present = true;
            r.TopM = topM;
            r.TopTempC = topT;
            r.CondensationMmPerHour = condTotal * 3600.0;
            r.CloudBaseMmPerHour = precipTotal * 3600.0;
            r.Efficiency = precipTotal / condTotal;
            r.IceFraction = iceWeighted / condTotal;
            r.MeanFallM = fallWeighted / condTotal;
            r.MeanResidenceS = resWeighted / condTotal;

            // AND THEN IT HAS TO GET DOWN. The same shaft model the convective
            // rain uses: Marshall-Palmer drop sizes, ventilated diffusional
            // shrinking against the real humidity of the air below. A deck
            // raining 1 mm/h into a dry continental afternoon can deliver
            // nothing at all, and that is virga, not a bug.
            r.SurfaceMmPerHour = BelowCloud(s, baseM, r.CloudBaseMmPerHour);
            return r;
        }

        /// <summary>Fall the shaft from the cloud base to the ground and
        /// report what is left, mm/h.</summary>
        public static double BelowCloud(Sounding s, double baseM,
                                        double rateMmPerHour)
        {
            if (rateMmPerHour <= 0.0 || baseM <= 0.0) return rateMmPerHour;
            double dz = 50.0;
            int n = (int)Math.Ceiling(baseM / dz);
            if (n < 1) return rateMmPerHour;
            var shed = new double[n];
            var rate = new double[n];
            var rh = new double[n];
            shed[n - 1] = rateMmPerHour;
            rate[n - 1] = rateMmPerHour;
            for (int i = 0; i < n; i++)
            {
                double z = (i + 0.5) * dz;
                double tC = s.EnvTempAt(z);
                double pz = Thermo.PressureAtHeight(s.SurfacePressure, tC, z);
                double w = s.EnvMixingRatioAt(z, pz);
                double ws = Thermo.SaturationMixingRatio(tC, pz);
                rh[i] = ws > 0.0 ? Math.Min(Math.Max(w / ws, 0.0), 1.0) : 0.0;
            }
            double surface;
            Rain.Evaporate(s, shed, rate, rh, dz, out surface);
            return surface;
        }
    }
}
