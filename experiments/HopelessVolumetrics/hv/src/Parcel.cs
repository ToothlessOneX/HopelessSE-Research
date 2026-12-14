// Lifting a parcel of air and seeing what condenses out of it.
//
// This is where a cloud comes from. Nothing here draws anything: the output is
// liquid water content against height, and the look of the cloud is whatever
// that profile implies once light passes through it.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    /// <summary>One level of a lifted parcel.</summary>
    public struct Level
    {
        public double Height;      // m above the surface
        public double Pressure;    // hPa
        public double Temp;        // C, the parcel
        public double EnvTemp;     // C, the air around it
        public double Lwc;         // kg/m^3 of condensed liquid water
        public double Buoyancy;    // m/s^2, positive means it keeps rising
    }

    /// <summary>The surface air a parcel starts from, and the air it rises through.</summary>
    public struct Sounding
    {
        public double SurfaceTemp;     // C
        public double SurfaceDewPoint; // C
        public double SurfacePressure; // hPa
        public double EnvLapse;        // K/m of the surrounding air
        public double TropopauseTemp;  // C, the floor the environment cools to

        /// <summary>Height of the capping inversion above the surface, metres.
        /// This is an ABSOLUTE height, not a thickness above the cloud base, and
        /// the distinction is the whole point.
        ///
        /// A subsidence inversion sits on the boundary layer like a lid: air
        /// forced upward spreads out underneath it instead of continuing, which
        /// is what gives a stratocumulus deck its flat top. The cloud therefore
        /// fills the gap between the condensation level and the lid, so a high
        /// cloud base under a low inversion gives a THIN deck - and a base above
        /// the inversion gives no cloud at all, which is a clear day.
        ///
        /// This replaced a "MoistDepth" of 1200 m added above the base, which
        /// handed every airmass a 1200 m deck no matter where its base was.
        /// Against measurement that was badly wrong: Wood's stratocumulus review
        /// puts the median marine deck at 320 m thick, most cases 200-500 m,
        /// liquid water path 40-150 g/m2 and optical depth usually under 20. The
        /// model was producing 1080 g/m2 and an optical depth of 148.</summary>
        public double InversionHeight;

        /// <summary>How much warmer the air is above the inversion than the lapse
        /// rate alone would make it, in K. A subsidence inversion is a warm layer,
        /// and that is the whole mechanism: a parcel crossing it finds itself
        /// colder than its surroundings and stops.
        ///
        /// This had to exist because capping the cloud top at the inversion was
        /// not enough. With a straight 6.5 K/km environment and no warm lid, a
        /// humid marine parcel stayed buoyant to 5,825 m and the model built a
        /// tower out of a day that should have produced a 400 m deck. A lid has
        /// to be IN the sounding to stop anything; bolting a limit onto the
        /// answer afterwards just hides the fact that the physics disagrees.
        ///
        /// Stratocumulus-topped boundary layers are observed with jumps of
        /// several K to about 15 K across an interfacial layer Wood (2012)
        /// describes as no more than a few tens of metres thick.</summary>
        public double InversionStrength;

        /// <summary>Depth over which that jump happens, metres.</summary>
        public double InversionThickness;

        /// <summary>Kinetic energy per kilogram the rising air starts with, J/kg,
        /// from whatever is lifting it: surface thermals on a quiet day, a gust
        /// front, a sea breeze or terrain on a disturbed one.
        ///
        /// A well-mixed daytime boundary layer has a convective velocity scale
        /// of order 1-2 m/s, so w^2/2 is a couple of J/kg - that is a quiet
        /// airmass day, and it is the default. A trigger mechanism does far more
        /// work: Stull's table 14-4 says convective inhibition below about
        /// 60 J/kg is "usually small enough for deep convection to form IF
        /// TRIGGERED", 60-100 J/kg needs an exceptionally strong trigger, and
        /// above 100 J/kg triggering is unlikely. So ordinary triggering is
        /// worth around 60 J/kg and an exceptional one around 100, and setting
        /// this field is how a caller says a front or a gust front is present.
        ///
        /// Stull's table is not coded anywhere in this model. It is the
        /// calibration for this one number, and the test suite asserts that the
        /// table's behaviour comes back out of the energy integration.</summary>
        public double TriggerEnergy;

        /// <summary>Relative humidity of the free troposphere above the
        /// inversion, 0..1.
        ///
        /// This field had to exist the moment the plume started entraining. A
        /// cumulus is stopped by the DRYNESS of the air it mixes in, not by its
        /// temperature: dry air evaporates the cloud's liquid water, the
        /// evaporation cools the plume, and the plume loses the buoyancy that
        /// was lifting it. With no environmental humidity in the sounding there
        /// is nothing to do that job, and every cloud reaches the tropopause -
        /// which is exactly what the sealed-parcel model did.
        ///
        /// Air above a subsidence inversion has come DOWN, warming and drying
        /// as it compressed, which is why the layer is both a warm lid and a
        /// dry one. Subtropical free-tropospheric relative humidity is observed
        /// in the 20-40% band; mid-latitude and disturbed air is moister. 0.30
        /// is the quiet subtropical default and callers override it, because a
        /// moist mid-troposphere is precisely what lets convection go deep.</summary>
        public double FreeTropRh;

        /// <summary>Relative humidity of the free troposphere AS A PROFILE,
        /// sampled every RhStepM metres from the ground up. Null means the
        /// airmass has only the single FreeTropRh number.
        ///
        /// This is the hook the fixed point needs. The plume already entrains
        /// through EnvMixingRatioAt, which already takes a height - it simply
        /// had nothing height-dependent to give it. With a profile here, a
        /// plume rising into a dry middle troposphere entrains dry air and
        /// dies, which is what stops a congestus, and the whole trimodal
        /// structure becomes something the model can produce rather than
        /// something it has to be told.
        ///
        /// An array in a struct is shared rather than copied, and that is
        /// deliberate: the humidity profile is a property of the airmass, so
        /// every copy of a sounding should see the same one.</summary>
        public double[] RhProfile;
        public double RhStepM;

        /// <summary>Relative humidity of the free troposphere at a height.
        /// The profile if there is one, the single number if not.</summary>
        public double FreeTropRhAt(double z)
        {
            if (RhProfile == null || RhProfile.Length == 0 || RhStepM <= 0.0)
                return FreeTropRh > 0.0 ? FreeTropRh : 0.30;
            double f = z / RhStepM;
            int i = (int)Math.Floor(f);
            if (i < 0) return RhProfile[0];
            if (i >= RhProfile.Length - 1) return RhProfile[RhProfile.Length - 1];
            double t = f - i;
            return RhProfile[i] * (1.0 - t) + RhProfile[i + 1] * t;
        }


        /// <summary>Mixing ratio of the surface air, kg/kg. Derived from the
        /// dew point, which is the measurement.</summary>
        public double SurfaceMixingRatio
        {
            get
            {
                return Thermo.MixingRatio(SurfacePressure,
                    Thermo.SaturationVapourPressure(SurfaceDewPoint));
            }
        }

        /// <summary>Mixing ratio of the environment at a height, kg/kg.
        ///
        /// Two regimes, and they are the humidity counterpart of the three
        /// temperature regimes above:
        ///
        ///   - BELOW THE INVERSION the layer is well mixed, and well mixed
        ///     means CONSTANT MIXING RATIO, not constant relative humidity.
        ///     The vapour content is the same at the top of the mixed layer as
        ///     at the ground; it is the temperature that falls, which is why
        ///     relative humidity climbs with height and why the condensation
        ///     level sits where it does.
        ///
        ///   - ABOVE IT the air is subsided and dry, at FreeTropRh of its own
        ///     saturation value. The step across the inversion is sharp on
        ///     purpose: that moisture discontinuity is as much a part of a
        ///     stratocumulus lid as the temperature jump, and it is what makes
        ///     a plume that punches the lid die just above it.
        ///
        /// Either way the result is CLAMPED TO SATURATION at the environment's
        /// own temperature, and that clamp is not a detail - it is where the
        /// dilution of a cumulus comes from.
        ///
        /// Without it the mixed layer's constant mixing ratio becomes
        /// supersaturated above the condensation level, because the environment
        /// is cooling on the dry adiabat at 9.8 K/km while holding the same
        /// vapour. Air cannot do that. The clear air between cumuli is at most
        /// saturated, and being COLDER than the cloud it holds LESS water, so
        /// mixing it in takes water out of the plume. The first version of this
        /// method left the clamp out, handed the plume supersaturated air to
        /// entrain, and every cloud came back essentially adiabatic - a 100 m
        /// plume still carried 353 g/m2 of liquid where measurement puts the
        /// upper parts of small cumulus at 20-80% of adiabatic.
        /// </summary>
        public double EnvMixingRatioAt(double z, double pHpa)
        {
            double zi = Math.Max(InversionHeight, 0.0);
            double qSat = Thermo.SaturationMixingRatio(EnvTempAt(z), pHpa);
            double qMixed = Math.Min(SurfaceMixingRatio, qSat);
            double rh = FreeTropRhAt(z);
            double qFree = Math.Min(rh * qSat, qMixed);
            double thick = Math.Max(InversionThickness, 1.0);
            if (z > zi)
            {
                double fAbove = Math.Min((z - zi) / thick, 1.0);
                return qMixed + (qFree - qMixed) * fAbove;
            }

            // THE CUMULUS LAYER'S CLEAR AIR IS NOT SATURATED, and this method
            // used to say it was: below the inversion it returned the
            // mixed-layer mixing ratio clamped to saturation, so from the
            // condensation level up to the lid the environment sat at exactly
            // 100 per cent.
            //
            // The clamp itself is right and load-bearing - without it the
            // mixed layer's constant mixing ratio goes supersaturated above the
            // condensation level, which air cannot do, and every cloud came
            // back essentially adiabatic. But saturation is an UPPER BOUND that
            // was being used as the value, and the consequences ran through the
            // whole model:
            //
            //   - a plume entraining 100%-RH air loses almost no water, so the
            //     deck held 86.9 per cent of its adiabatic water where cumulus
            //     are observed at 20-80;
            //   - small plumes were not diluted either, so a 31 m cumulus came
            //     out 500 m deep - the same depth as an 8 km one - and the
            //     population had no range of DEPTH at all, 500 to 560 m across
            //     a width range of 270 to 1;
            //   - so it had no range of OPTICAL DEPTH either, 36 to 74 where
            //     real low cloud runs from a thin puff to a solid deck, and
            //     every cloudy point on the planet read as saturated white.
            //
            // What the clear air between cumuli actually is: air that has
            // SUBSIDED, because the compensating downward motion of the
            // convection comes from above. So its humidity belongs to the
            // subsidence branch, which this model already computes - and the
            // layer is a transition between the two, saturated where the clouds
            // are rooted at their base and approaching the subsided value at
            // the lid. RICO's soundings put the 2 km trade layer at 56 to 89
            // per cent, not at 100.
            double lcl = Parcel.CloudBase(this);
            if (z <= lcl) return qMixed;
            double span = Math.Max(zi - lcl, thick);
            double f = Math.Min((z - lcl) / span, 1.0);
            return qMixed + (qFree - qMixed) * f;
        }

        /// <summary>Environment temperature at height, C.
        ///
        /// Three regimes, because a real sounding has three:
        ///
        ///   - BELOW THE INVERSION the air is a well-mixed boundary layer, so it
        ///     sits on the DRY ADIABAT. This is what "well mixed" means, and
        ///     leaving it out was a real error: with a single 6.5 or 9.2 K/km
        ///     lapse rate running right down to the ground, the sub-cloud layer
        ///     came out stable and a parcel spent all its energy climbing to its
        ///     own cloud base. Every airmass tested then produced no convection
        ///     whatsoever. InversionHeight is therefore also the mixed-layer
        ///     depth - a kilometre or so on a sunny afternoon, a couple of
        ///     hundred metres on a calm night, which is why nights are stable.
        ///     It ends at the CONDENSATION LEVEL, though, not at the
        ///     inversion - see the next regime, which is why.
        ///
        ///   - THE CUMULUS LAYER, between the condensation level and the
        ///     inversion, lapses at EnvLapse. Running the dry adiabat all the
        ///     way to the inversion was a real error and it is the one that
        ///     made every cloud opaque: a plume on the moist adiabat beside an
        ///     environment on the dry adiabat is 2 K warmer after 500 m, which
        ///     is a violently unstable layer, so EVERY plume - even a 73 m one
        ///     entraining at 5.5 per kilometre - rode straight to the lid and
        ///     filled it. The whole population came out with optical depth
        ///     above 9.4 where Marchand et al. (2010) measure about a fifth.
        ///     A boundary layer with cumulus in it is stabilised BY those
        ///     cumulus: the observed trade-wind cumulus layer lapses at about
        ///     6-7 K/km, near the moist adiabat, and is only conditionally
        ///     unstable. That is what lets small clouds fail to reach the lid.
        ///
        ///   - ACROSS THE INVERSION the air warms by InversionStrength. This is
        ///     the lid, and it has to be in the sounding rather than applied to
        ///     the answer afterwards, because a lid works by making the parcel
        ///     colder than its surroundings.
        ///
        ///   - ABOVE IT the free atmosphere lapses at EnvLapse, until the
        ///     tropopause, where the air stops cooling. Without that floor an
        ///     8.5 K/km environment reached -72 C at 12 km and the model produced
        ///     7,983 J/kg of CAPE, roughly twice anything ever observed.</summary>
        public double EnvTempAt(double z)
        {
            double zi = Math.Max(InversionHeight, 0.0);
            // The SUB-CLOUD layer is the well-mixed part, and it ends at the
            // condensation level, not at the inversion.
            double lcl = Math.Min(
                Thermo.LiftingCondensationLevel(SurfaceTemp, SurfaceDewPoint), zi);
            double dry = Math.Min(Math.Max(z, 0.0), lcl);
            double t = SurfaceTemp - Const.DryLapse * dry;
            // The CUMULUS layer, from the condensation level to the inversion.
            double cu = Math.Min(Math.Max(z, lcl), zi) - lcl;
            t -= EnvLapse * cu;
            if (z > zi)
            {
                t -= EnvLapse * (z - zi);
                double thick = Math.Max(InversionThickness, 1.0);
                t += InversionStrength * Math.Min((z - zi) / thick, 1.0);
            }
            return Math.Max(t, TropopauseTemp);
        }

        /// <summary>Build a complete airmass. Use this rather than an object
        /// initialiser.
        ///
        /// Every field here is load-bearing, and a struct leaves anything you
        /// forget at zero. That cost real debugging time twice in one sitting:
        /// a sounding missing InversionStrength had no lid and grew a 5,825 m
        /// tower out of a marine stratocumulus day, and one missing
        /// TriggerEnergy gave a parcel nothing to rise with, so a sounding
        /// carrying 9,724 J/kg of CAPE reported no convection at all. Both
        /// looked like physics failures and neither was.</summary>
        public static Sounding Airmass(double tC, double dewC, double envLapse,
            double inversionHeight, double inversionK,
            double triggerEnergy = 2.0, double inversionThickness = 50.0,
            double tropopauseTemp = -56.5, double surfacePressure = Const.P0,
            double freeTropRh = 0.30)
        {
            return new Sounding
            {
                SurfaceTemp = tC,
                SurfaceDewPoint = dewC,
                SurfacePressure = surfacePressure,
                EnvLapse = envLapse,
                TropopauseTemp = tropopauseTemp,
                InversionHeight = inversionHeight,
                InversionStrength = inversionK,
                InversionThickness = inversionThickness,
                TriggerEnergy = triggerEnergy,
                FreeTropRh = freeTropRh
            };
        }

        /// <summary>True when every field that the model needs has been set.
        /// A test asserts this for each airmass it builds.</summary>
        public bool IsComplete
        {
            get
            {
                return SurfacePressure > 0.0 && EnvLapse > 0.0
                    && TropopauseTemp < SurfaceTemp && InversionHeight > 0.0
                    && InversionStrength > 0.0 && InversionThickness > 0.0
                    && TriggerEnergy > 0.0
                    && FreeTropRh > 0.0 && FreeTropRh <= 1.0;
            }
        }

        public static Sounding Standard(double tC, double dewC)
        {
            return new Sounding
            {
                SurfaceTemp = tC,
                SurfaceDewPoint = dewC,
                SurfacePressure = Const.P0,
                // 6.5 K/km is the ICAO standard troposphere; between the dry
                // adiabat and the moist one, which is why air can be unstable.
                EnvLapse = 0.0065,
                // ICAO puts the tropopause at -56.5 C.
                TropopauseTemp = -56.5,
                // Wood (2012) finds low-cloud cover greatest for a moderately
                // shallow boundary layer, 0.5 km < zi < 1 km over the subtropical
                // oceans, deeper over land and in midlatitudes. 1.5 km is a
                // continental daytime boundary layer - the airmass this model is
                // asked for most often. It is a property of the airmass, like the
                // temperature and the dew point, and callers override it.
                InversionHeight = 1500.0,
                // A moderate subsidence lid. Observed jumps run from a few K to
                // about 15 K; 6 K is an ordinary continental afternoon.
                InversionStrength = 6.0,
                InversionThickness = 50.0,
                // A 2 m/s thermal: a quiet airmass day with no trigger.
                TriggerEnergy = 2.0,
                // A dry subsided free troposphere, the quiet-weather case.
                FreeTropRh = 0.30
            };
        }
    }

    public static class Parcel
    {
        /// <summary>Entrainment: a real cumulus mixes in dry surrounding air as it
        /// rises, so it never holds the full adiabatic water content. Measured
        /// cumuli run at roughly 20-80% of adiabatic, falling with height as more
        /// air is drawn in. 0 is a sealed parcel, 1 is heavy mixing.</summary>
        public const double DefaultEntrainment = 0.55;

        /// <summary>Work an ordinary trigger mechanism does, J/kg - a front, a
        /// gust front, a sea breeze or a hill. Calibrated to Stull's table 14-4:
        /// this is the value that makes caps below 60 J/kg break and stronger
        /// ones hold, which is what the table says happens.</summary>
        public const double OrdinaryTrigger = 60.0;

        /// <summary>An exceptionally strong trigger. Stull's 60-100 J/kg band.</summary>
        public const double StrongTrigger = 100.0;

        /// <summary>Thickness of a MARINE STRATOCUMULUS inversion, m. Genuinely
        /// tens of metres: the entrainment interface above Sc is one of the
        /// sharpest gradients in the atmosphere, and aircraft work resolves it
        /// at a few tens of metres.</summary>
        public const double SharpInversionThickness = 50.0;

        /// <summary>Thickness of the trades' inversion-like transition, m.
        /// MEASURED, and it replaces a number I guessed.
        ///
        /// EUREC4A dropsondes put the trade wind transition layer at
        /// 151 +/- 77 m in one-hour circle means and 152 +/- 50 m over three
        /// hours, converging on about 150 m as the averaging scale grows, and
        /// consistent with the 100 to 200 m earlier work reported. Said
        /// precisely: that measurement is of the layer between the MIXED-LAYER
        /// top near 555 m and the SUBCLOUD top near 710 m, which is not the
        /// trade inversion aloft - but it is the only directly measured
        /// inversion-like thickness available for this regime, and it says
        /// plainly that the answer is one to two hundred metres. 50 m belongs
        /// to marine stratocumulus and 300 m was mine.
        ///
        /// This parameter is load-bearing. Holding everything else fixed on a
        /// tropical sounding and varying only it:
        ///
        ///     50 m    RH at 2 km 78.5%   22 shallow /  3 congestus / 7 deep
        ///    150 m    RH 55.5%           20 /  5 / 7
        ///    300 m    RH 49.3%           19 /  6 / 7
        ///    800 m    RH 42.6%           17 /  7 / 8
        ///
        /// A thicker lid spreads the detrainment, so the layer above it is
        /// drier, so more plumes get intermediate tops. Both quantities move
        /// monotonically and RICO puts the real 2 km layer at 56 to 89 percent,
        /// which 50 to 150 m brackets - so the measured thickness and the
        /// measured humidity agree, which is the useful part.
        ///
        /// AN EARLIER VERSION OF THIS COMMENT CLAIMED MORE THAN THIS, and was
        /// wrong. It said a 50 m lid gives NO congestus mode at all, because at
        /// the time it gave 28 shallow, 0 congestus, 4 deep. That was an
        /// artefact of the trigger energy being injected at the ground as an
        /// 11 m/s surface updraft: every plume then arrived at the lid with the
        /// same momentum and died in the same 500 m band, which saturated that
        /// band and killed the mode through the virtual-temperature effect.
        /// Delivering the trigger's work over the layer it lifts - which is
        /// what a trigger does - leaves the virtual-temperature mechanism
        /// entirely real and 2.17 K strong, but no longer triggered hard
        /// enough to switch the mode off. The thickness tunes the mode; it does
        /// not gate it.</summary>
        public const double TradeInversionThickness = 150.0;

        /// <summary>Lift a parcel from the surface and record what happens.
        /// Steps in height, because that is what the renderer will ask about.</summary>
        public static List<Level> Lift(Sounding s, double topM, double stepM,
                                       double entrainment = DefaultEntrainment)
        {
            var outp = new List<Level>();
            double lcl = Thermo.LiftingCondensationLevel(s.SurfaceTemp, s.SurfaceDewPoint);

            double t = s.SurfaceTemp;
            double p = s.SurfacePressure;
            double wsAtBase = 0.0;
            bool saturated = false;

            for (double z = 0.0; z <= topM + 1e-9; z += stepM)
            {
                if (z > 0.0)
                {
                    double lapse = saturated ? Thermo.MoistLapseRate(t, p) : Const.DryLapse;
                    double tNext = t - lapse * stepM;
                    p = Thermo.PressureAtHeight(p, 0.5 * (t + tNext), stepM);
                    t = tNext;
                }

                if (!saturated && z >= lcl)
                {
                    saturated = true;
                    wsAtBase = Thermo.SaturationMixingRatio(t, p);
                }

                double lwc = 0.0;
                if (saturated)
                {
                    // Everything the parcel can no longer hold has condensed.
                    double ws = Thermo.SaturationMixingRatio(t, p);
                    double condensed = Math.Max(wsAtBase - ws, 0.0);          // kg/kg
                    double rho = Thermo.AirDensity(t, p, Thermo.SaturationVapourPressure(t));
                    double adiabatic = condensed * rho;                        // kg/m^3

                    // Entrainment grows with depth above the base: the longer the
                    // parcel has been rising, the more dry air it has taken in.
                    double depth = Math.Max(z - lcl, 0.0);
                    double mixed = 1.0 - entrainment * (1.0 - Math.Exp(-depth / 1500.0));
                    lwc = adiabatic * Math.Max(mixed, 0.0);
                }

                double envT = s.EnvTempAt(z);
                // Buoyancy, with WATER LOADING. A parcel is lifted by being warmer
                // than its surroundings and dragged down by the condensed water it
                // is carrying - that weight is why updrafts weaken as a cloud fills
                // with rain, and it is part of why a storm collapses.
                double rhoAir = Thermo.AirDensity(t, p, Thermo.SaturationVapourPressure(t));
                double loading = rhoAir > 0.0 ? lwc / rhoAir : 0.0;
                double b = Const.G * ((t - envT) / (envT + 273.15) - loading);

                outp.Add(new Level
                {
                    Height = z, Pressure = p, Temp = t, EnvTemp = envT,
                    Lwc = lwc, Buoyancy = b
                });
            }
            return outp;
        }

        /// <summary>Cloud base: the LCL. Flat, and shared by every cloud in the
        /// same airmass, which is why cumulus bases line up.</summary>
        public static double CloudBase(Sounding s)
        {
            return Thermo.LiftingCondensationLevel(s.SurfaceTemp, s.SurfaceDewPoint);
        }

        /// <summary>Top of the cloud.
        ///
        /// A lifted parcel goes on condensing for as long as something keeps
        /// lifting it, so "where liquid water exists" is not an answer on its own -
        /// left unbounded it put cloud at 14 km and gave an optical depth of
        /// 15,000. What bounds it is the ascent:
        ///
        ///   - buoyant air rises under its own power to the level of neutral
        ///     buoyancy, and can punch well above the moist layer;
        ///   - air that is merely forced up stops AT the capping inversion,
        ///     which is what flattens a stratocumulus deck.
        ///
        /// The cloud reaches whichever of those is higher.</summary>
        public static double CloudTop(List<Level> profile, Sounding s)
        {
            double baseM = CloudBase(s);
            // The lid is where it is. If the condensation level is above it,
            // nothing is forced into cloud and the sky is clear.
            double forced = Math.Max(s.InversionHeight, baseM);
            double convective = ConvectiveTop(profile, s);
            double top = Math.Max(forced, convective);

            double highestWithWater = 0.0;
            foreach (var l in profile) if (l.Lwc > 1e-6) highestWithWater = l.Height;
            return Math.Min(top, Math.Max(highestWithWater, baseM));
        }

        /// <summary>Convective inhibition, J/kg as a positive magnitude: the work
        /// a parcel must do against negative buoyancy on its way to the level of
        /// free convection. Stull, Practical Meteorology, eq. 14.25. Stull notes
        /// that using temperature in place of virtual temperature, as this does,
        /// can cost up to 35 J/kg.
        ///
        /// The level of free convection is the one the parcel becomes buoyant at
        /// AND STAYS buoyant from, so in a capped sounding it is the crossing
        /// above the cap, not the first one. That distinction is the whole
        /// measurement here: inside a well-mixed boundary layer a parcel turns
        /// buoyant the moment it condenses, so taking the first crossing found
        /// zero negative area beneath it and reported 0 J/kg for every sounding
        /// from a 2 K lid to a 30 K one. Two checks against Stull's table passed
        /// on those zeroes, which is worse than failing.
        ///
        /// If the parcel never becomes buoyant at all there is no LFC and
        /// nothing to inhibit, so this is zero and the air is simply stable.</summary>
        public static double Cin(List<Level> profile)
        {
            // The level of neutral buoyancy is the highest buoyant level; the
            // operative LFC is where the unbroken run up to it begins.
            int lnb = -1;
            for (int i = 0; i < profile.Count; i++)
                if (profile[i].Buoyancy > 0.0 && profile[i].Lwc > 1e-6) lnb = i;
            if (lnb < 0) return 0.0;
            int lfc = lnb;
            while (lfc > 0 && profile[lfc - 1].Buoyancy > 0.0) lfc--;

            double cin = 0.0, prevH = 0.0;
            for (int i = 0; i < lfc; i++)
            {
                double dz = profile[i].Height - prevH;
                prevH = profile[i].Height;
                if (profile[i].Buoyancy < 0.0) cin += -profile[i].Buoyancy * dz;
            }
            return cin;
        }

        /// <summary>How high the rising air actually gets, metres.
        ///
        /// This integrates the updraft's kinetic energy instead of looking for
        /// the level of neutral buoyancy, and the difference matters three times
        /// over:
        ///
        ///   - a cap only stops the air if the air arrives without the energy to
        ///     cross it, which is what convective inhibition physically IS;
        ///   - a thin stable layer does not stop an updraft that already has
        ///     momentum. Looking for the first non-buoyant level let a 50 m, 6 K
        ///     inversion halt a storm carrying 9,410 J/kg of CAPE at 1,475 m;
        ///   - a real updraft overshoots its neutral buoyancy level, which is
        ///     why a thunderstorm anvil has a dome on top of it.
        ///
        /// All three fall out of w^2 += 2*B*dz, stopping where w^2 reaches zero.
        /// Nothing here is calibrated against Stull's CIN table - the table is
        /// used to CHECK this, in the test suite, which is the right way round.
        /// </summary>
        public static double AscentTop(List<Level> profile, Sounding s)
        {
            double w2 = Math.Max(s.TriggerEnergy, 0.0) * 2.0;
            double prevH = 0.0, top = 0.0;
            bool everInCloud = false;
            foreach (var l in profile)
            {
                double dz = l.Height - prevH;
                prevH = l.Height;
                w2 += 2.0 * l.Buoyancy * dz;
                if (w2 <= 0.0) break;
                if (l.Lwc > 1e-6) { top = l.Height; everInCloud = true; }
            }
            return everInCloud ? top : 0.0;
        }

        /// <summary>Kept under its old name because the rest of the model and the
        /// tests speak of the convective top; it is now the ascent top.</summary>
        public static double ConvectiveTop(List<Level> profile, Sounding s)
        {
            return AscentTop(profile, s);
        }

        /// <summary>How cumuliform this cloud is, 0..1: the fraction of its depth
        /// that sits ABOVE the capping inversion.
        ///
        /// The physical difference between a sheet and a tower is not whether
        /// the air is buoyant - inside a well-mixed boundary layer it almost
        /// always is, which is why this used to report 1.00 for a flat marine
        /// deck once the mixed layer was modelled properly. The difference is
        /// whether the convection BROKE OUT of the boundary layer. Air that
        /// stays under the lid has nowhere to go but sideways, and spreads into
        /// a sheet; air that punches through keeps climbing and builds.
        ///
        ///   stratocumulus   entirely below the lid        -> 0.00
        ///   fair-weather cu  just pokes through            -> around 0.25
        ///   cumulonimbus     almost all of it above        -> near 1.00
        /// </summary>
        public static double Cumuliform(List<Level> profile, Sounding s)
        {
            double cloudBase = CloudBase(s);
            double top = CloudTop(profile, s);
            double depth = top - cloudBase;
            if (depth <= 1.0) return 0.0;
            double aboveLid = top - Math.Max(s.InversionHeight, cloudBase);
            return Math.Max(0.0, Math.Min(1.0, aboveLid / depth));
        }

        /// <summary>Convective available potential energy, J/kg: the integral of
        /// positive buoyancy. This is the number the severe-weather thresholds
        /// are quoted against.</summary>
        public static double Cape(List<Level> profile)
        {
            double cape = 0.0;
            for (int i = 1; i < profile.Count; i++)
            {
                double b = profile[i].Buoyancy;
                if (b > 0.0) cape += b * (profile[i].Height - profile[i - 1].Height);
            }
            return cape;
        }
    }
}
