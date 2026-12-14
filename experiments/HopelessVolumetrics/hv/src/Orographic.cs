// RAIN ON HILLS, AND DESERTS BEHIND THEM.
//
// THE GAP THIS CLOSES was named in the model's own caveat: "Air forced up the
// windward side of a mountain rains, and the far side is a desert - the single
// biggest control on where it rains on a real planet, and this model lifts air
// with the circulation and with fronts but not with the ground."
//
// It is the biggest one because the numbers are not close. The mean
// circulation lifts air at a few MILLIMETRES a second and a front at a few
// centimetres. A ten metre a second wind blowing up a slope of one in ten
// lifts it at a METRE a second - two orders of magnitude more than anything
// else in this model - and it does it in the same place every single day,
// which is why the wet side of a mountain range is a rainforest and the dry
// side is a desert, year after year, with no weather system involved at all.
//
// THE WHOLE OF THE FORCING IS ONE LINE:
//
//     w = V . grad h
//
// the component of the horizontal wind that is pointed uphill. It is the
// kinematic boundary condition at the ground and it has no parameters. Its
// SIGN is what makes a rain shadow: on the lee slope the same expression is
// negative, the air descends and warms, and the stratiform scheme already
// returns nothing for sinking air.
//
// BUT THE SIGN IS ONLY HALF OF A RAIN SHADOW. The other half is that air
// arriving on the lee side has ALREADY RAINED. It climbed the windward slope,
// condensed, shed the water on somebody else's forest and came down the far
// side as a different airmass - warmer, and far drier. That is not something
// the local wind can know, so this file walks the trajectory upwind, lifts a
// parcel over whatever it finds, and hands back the dew point of the air that
// actually arrives. Everything downstream - the cloud base, the cover, the
// convection, the rain - then follows from an airmass that has been through
// the mountains, because that is what it is.
using System;

namespace HopelessVolumetrics
{
    public struct OroResult
    {
        /// <summary>The local forcing, m/s. Positive is upslope.</summary>
        public double UpslopeMs;

        /// <summary>After blocking: what actually goes over.</summary>
        public double EffectiveMs;

        public double BarrierM;
        public double BruntVaisala;
        public double Froude;
        public double OverFraction;

        /// <summary>How high the forced ascent reaches before the wave loses
        /// coherence, metres.</summary>
        public double ScaleM;

        /// <summary>The upwind history.</summary>
        public double ClimbM, DescentM;

        /// <summary>Water taken out of the air before it got here, kg/kg, and
        /// the same as a fraction of what it started with.</summary>
        public double RainedOutKgPerKg, DryingRatio;

        /// <summary>The dew point of the air that arrives, C. This is the
        /// number the rest of the model should use.</summary>
        public double ArrivingDewPointC;

        /// <summary>And the temperature, which is higher than it was: the
        /// water that condensed left its latent heat behind, and the parcel
        /// came down the far side dry-adiabatically. That is a foehn, and it
        /// is why the lee of a range is warm as well as dry.</summary>
        public double ArrivingTempC;

        /// <summary>The ground height here, metres, and the pressure at it.
        /// </summary>
        public double GroundM, PressureHpa;

        /// <summary>How much warmer the arriving air is than the same airmass
        /// let down to this height with its water intact. A foehn.</summary>
        public double FoehnWarmingK;

        public string Why;
    }

    public static class Orographic
    {
        /// <summary>The local forcing: how fast the ground is rising under
        /// this wind, m/s. No constants.</summary>
        public static double UpslopeMs(double windEast, double windNorth,
                                       double dhdEast, double dhdNorth)
        {
            return windEast * dhdEast + windNorth * dhdNorth;
        }

        /// <summary>Brunt-Vaisala frequency of the upstream air, per second -
        /// how stiffly the atmosphere resists being lifted.
        ///
        /// N^2 = (g/T)(Gamma_dry - Gamma_environment). A standard troposphere
        /// gives 0.011 /s, which is the number every mountain-meteorology
        /// paper uses, and it comes out of the sounding rather than being
        /// one.</summary>
        public static double BruntVaisala(Sounding s)
        {
            double tK = s.SurfaceTemp + 273.15;
            double n2 = Const.G / tK * (Const.DryLapse - s.EnvLapse);
            return n2 > 0.0 ? Math.Sqrt(n2) : 0.0;
        }

        /// <summary>Froude number: the wind's kinetic energy against the work
        /// of climbing the barrier in a stratified fluid.
        ///
        /// Fr = U / (N h). Above one the air goes over the top; below it, the
        /// air has not got the energy and goes AROUND instead, and a mountain
        /// that the air goes around does not make rain on it.</summary>
        public static double Froude(double windMs, double n, double barrierM)
        {
            if (n <= 0.0 || barrierM <= 1.0) return double.MaxValue;
            return Math.Abs(windMs) / (n * barrierM);
        }

        /// <summary>What fraction of the flow surmounts the barrier.
        ///
        /// A parcel carries U^2/2 of kinetic energy and climbing h against a
        /// stratification of N costs N^2 h^2 / 2, so the ratio of what it has
        /// to what it needs is exactly Fr^2. Taking the fraction as
        /// Fr^2/(1+Fr^2) is that ratio expressed as a share: nothing at all
        /// for a tiny Froude number, half at Fr = 1 where the energy exactly
        /// matches, and everything for a fast flow over a small hill. It is an
        /// energy ratio rather than a fitted curve, and the one place it can
        /// be checked - that blocking sets in near Fr = 1 - is where every
        /// observational study puts it.</summary>
        public static double OverFraction(double froude)
        {
            if (froude >= 1e6) return 1.0;
            double f2 = froude * froude;
            return f2 / (1.0 + f2);
        }

        /// <summary>How far up the forced ascent reaches, metres.
        ///
        /// A stratified flow over a hill makes a wave whose vertical
        /// wavelength is 2 pi U / N, and the forced motion stays coherent for
        /// something like the first of those; below that the barrier's own
        /// height is the floor, because air going over a two kilometre ridge
        /// is lifted two kilometres whatever the wave does. A ten metre a
        /// second wind in a standard atmosphere gives U/N = 900 m, which is
        /// the depth of an ordinary orographic cloud.</summary>
        public static double VerticalScaleM(double windMs, double n,
                                            double barrierM)
        {
            double wave = n > 1e-6 ? Math.Abs(windMs) / n : 10000.0;
            return Math.Min(Math.Max(Math.Max(wave, barrierM), 200.0), 12000.0);
        }

        /// <summary>The shape of the forced ascent with height: strongest at
        /// the ground, fading over the scale above.</summary>
        public static double Shape(double z, double scaleM)
        {
            if (scaleM <= 0.0) return 0.0;
            double v = Math.Exp(-z / scaleM);
            return v < 1e-6 ? 0.0 : v;
        }

        /// <summary>How far the air travels while its condensate turns into
        /// precipitation and falls out, metres. Both times come from the same
        /// physics the stratiform scheme uses - a crystal's diffusional growth
        /// and its fall speed - so a mountain's rain and a front's rain are
        /// converted by the same rule.</summary>
        public static double DriftM(double windMs, double cloudTempC,
                                    double depthM)
        {
            double grow = Stratiform.CrystalGrowthSeconds(cloudTempC, 700.0);
            if (grow > 1e6) grow = 1200.0;           // warm cloud: Kessler's scale
            double fall = depthM / Math.Max(Stratiform.FallSpeed(cloudTempC),
                                             0.1);
            return Math.Abs(windMs) * (grow + fall);
        }

        /// <summary>WALK THE AIR IN.
        ///
        /// A parcel is started at the surface the given distance upwind and
        /// carried to here over the terrain in between. It is lifted and
        /// lowered by the ground, it condenses what it cannot hold, it sheds a
        /// share of that as rain, and it warms on the way down by exactly the
        /// latent heat it left behind. What comes out is the airmass that
        /// arrives.
        ///
        /// <paramref name="heightAt"/> is the terrain height in metres at a
        /// distance upwind, zero being here.</summary>
        public static OroResult At(Sounding air, double windEast,
            double windNorth, double dhdEast, double dhdNorth,
            double barrierM, Func<double, double> heightAt, double driftM,
            int steps = 24)
        {
            var r = new OroResult();
            r.Why = "";
            r.ArrivingTempC = air.SurfaceTemp;
            r.ArrivingDewPointC = air.SurfaceDewPoint;

            double wind = Math.Sqrt(windEast * windEast
                                  + windNorth * windNorth);
            r.UpslopeMs = UpslopeMs(windEast, windNorth, dhdEast, dhdNorth);
            r.BarrierM = barrierM;
            r.BruntVaisala = BruntVaisala(air);
            r.Froude = Froude(wind, r.BruntVaisala, barrierM);
            r.OverFraction = OverFraction(r.Froude);
            r.EffectiveMs = r.UpslopeMs * r.OverFraction;
            r.ScaleM = VerticalScaleM(wind, r.BruntVaisala, barrierM);

            if (heightAt == null || driftM <= 0.0 || steps < 2)
            { r.Why = "no terrain upwind"; return r; }

            // ---- the parcel ------------------------------------------------
            // THE AIRMASS IS ANCHORED AT SEA LEVEL, not here. The sounding
            // comes from the latitude, the season and the hour and knows
            // nothing about the ground, so its surface temperature is the
            // airmass's SEA LEVEL temperature and the parcel is put down at
            // whatever height the ground is at, upwind, on a dry adiabat.
            //
            // Anchoring it HERE instead was the first version's mistake and it
            // hid the whole effect: a parcel unwound from a 1,200 m plateau to
            // a 70 m foot came out at 26 C, which can hold anything, so it
            // crossed a 1,400 m ridge without ever saturating and shed 0.7 per
            // cent of its water.
            //
            // It also means the answer carries something the model has never
            // had: high ground is COLD. A parcel that has climbed a kilometre
            // arrives nearly ten degrees cooler, and that is what puts snow on
            // a mountain in a temperate latitude.
            double p0 = air.SurfacePressure;
            double e0 = Thermo.SaturationVapourPressure(air.SurfaceDewPoint);
            double q = Thermo.MixingRatio(p0, e0);
            double q0 = q;
            double hHere = heightAt(0.0);
            double hPrev = heightAt(driftM);
            double t = air.SurfaceTemp - Const.DryLapse * hPrev;
            double dx = driftM / (steps - 1);
            double stepSeconds = wind > 0.1 ? dx / wind : 0.0;
            double ql = 0.0;                       // cloud water carried along
            double qr = 0.0;                       // and rain water in it

            for (int i = steps - 2; i >= 0; i--)
            {
                double dist = dx * i;
                double h = heightAt(dist);
                double dh = h - hPrev;
                if (dh > 0.0) r.ClimbM += dh; else r.DescentM += -dh;

                // MOVE IT DRY, THEN LET THE PHASE CHANGE CORRECT IT.
                //
                // This is a saturation adjustment and it replaced a branch on
                // "is it cloudy, use the moist lapse". That branch was wrong
                // in a way that showed: on the way down, a parcel with cloud
                // left in it was moved along the moist adiabat for a whole
                // step even when its cloud ran out half way, so it arrived in
                // the lee COLDER than the same airmass let straight down -
                // a foehn with the sign reversed.
                //
                // Moving dry and then condensing or evaporating whatever the
                // new temperature demands has no branch to get wrong: where
                // there is plenty of cloud the two together ARE the moist
                // adiabat, and where the cloud runs out the parcel simply
                // carries on dry.
                t -= Const.DryLapse * dh;
                double p = Thermo.PressureAtHeight(p0, t, h);
                if (p <= 1.0) p = 1.0;

                // Then let the phase change correct it, SOLVED rather than
                // alternated - see Thermo.SaturationAdjust for why the obvious
                // way condenses the cloud and evaporates it straight back.
                Thermo.SaturationAdjust(ref t, ref q, ref ql, p);

                // AND WHAT FALLS OUT, which needs TWO species and not one.
                //
                // Acting on the accumulated cloud water rather than on what
                // one step made was the first fix: the first version applied
                // Kessler to a single step's condensate, which never reached
                // his threshold, and a 1,400 m climb shed 0.7 per cent of its
                // water.
                //
                // The second is that autoconversion alone is far too slow, and
                // is KNOWN to be: Kessler's scheme has two terms, and the one
                // that does the work is ACCRETION - raindrops falling through
                // cloud and sweeping the droplets up. Without it a warm
                // orographic cloud sheds a few per cent where a real one sheds
                // a third, because the only way a droplet can leave is by
                // colliding with another droplet of its own size, which is the
                // slowest process in the cloud.
                //
                //     autoconversion  k1 (q_c - q_c0),   k1 = 1e-3 /s
                //     accretion       k2 q_c q_r^0.875,  k2 = 2.2 /s
                //
                // Both are Kessler's published constants, and the first two
                // are the ones the plume model already uses.
                if (stepSeconds > 0.0)
                {
                    double tg = Stratiform.CrystalGrowthSeconds(t, p);
                    double made;
                    if (tg < 1e6)
                    {
                        // Cold cloud: the Bergeron race, on the cloud water.
                        made = ql * (1.0 - Math.Exp(-stepSeconds / tg));
                    }
                    else
                    {
                        double auto_ = Plume.AutoconversionRate
                            * Math.Max(ql - Plume.AutoconversionThreshold, 0.0);
                        double accr = AccretionRate * ql
                            * Math.Pow(Math.Max(qr, 0.0), 0.875);
                        made = (auto_ + accr) * stepSeconds;
                    }
                    if (made > ql) made = ql;
                    if (made < 0.0) made = 0.0;
                    ql -= made;
                    qr += made;

                    // And the rain falls out of the parcel, over the depth of
                    // the cloud at the speed it falls.
                    double v = Stratiform.FallSpeed(t);
                    double depth = Math.Max(r.ScaleM, 200.0);
                    double gone = qr * Math.Min(v * stepSeconds / depth, 1.0);
                    qr -= gone;
                    r.RainedOutKgPerKg += gone;
                }
                hPrev = h;
            }

            // Rain still in the air when the parcel arrives is water that has
            // left the vapour and is not coming back: it counts as lost.
            r.RainedOutKgPerKg += qr;
            r.ArrivingTempC = t;
            double pHere = Thermo.PressureAtHeight(p0, t, hHere);
            double qHere = Math.Max(q, 1e-8);
            r.ArrivingDewPointC = Math.Min(
                Moisture.DewPointFromMixingRatio(qHere, pHere), t);
            r.GroundM = hHere;
            r.PressureHpa = pHere;
            // What the airmass would have been here with no hills in the way:
            // the same parcel let down to this height on a dry adiabat with
            // all its water still in it. The difference is the foehn.
            double plain = air.SurfaceTemp - Const.DryLapse * hHere;
            r.FoehnWarmingK = t - plain;
            r.DryingRatio = q0 > 0.0 ? r.RainedOutKgPerKg / q0 : 0.0;
            if (r.RainedOutKgPerKg > 0.0)
                r.Why = "the air climbed " + r.ClimbM.ToString("F0")
                      + " m and lost " + (r.DryingRatio * 100.0).ToString("F0")
                      + " per cent of its water before it got here";
            else if (r.ClimbM + r.DescentM < 1.0)
                r.Why = "flat upwind";
            else
                r.Why = "the air crossed " + r.ClimbM.ToString("F0")
                      + " m of rise without saturating";
            return r;
        }

        /// <summary>Kessler's accretion constant, per second. Published with
        /// the autoconversion pair the plume model already uses, and it is the
        /// term that actually empties a cloud.</summary>
        public const double AccretionRate = 2.2;

        /// <summary>THE OTHER THING A SLOPE DOES: it sets convection off.
        ///
        /// A thermal has to beat the inhibition on its own, and in this model
        /// it usually cannot - a tropical sounding carries 85 J/kg of it
        /// against 3 J/kg of thermal trigger. A SLOPE does not have to: it
        /// lifts the whole airmass bodily, and the energy that represents is
        /// the work of raising a parcel through a stable layer,
        ///
        ///     E = N^2 dz^2 / 2
        ///
        /// which for a kilometre of climb in a standard atmosphere is 60 J/kg
        /// - the same size as the inhibition it has to beat. That is why
        /// afternoon storms fire over the hills first, everywhere, on every
        /// planet with hills.</summary>
        public static double TriggerEnergyFromLift(double n, double liftM)
        {
            if (n <= 0.0 || liftM <= 0.0) return 0.0;
            return 0.5 * n * n * liftM * liftM;
        }
    }
}
