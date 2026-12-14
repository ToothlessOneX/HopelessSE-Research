// An ENTRAINING plume, which is what a cumulus actually is.
//
// WHY THIS FILE EXISTS, measured rather than argued.
//
// Parcel.Lift raised a sealed parcel: it mixed dry air into the LIQUID WATER
// but never into the TEMPERATURE, so the parcel stayed as warm as an undilute
// moist adiabat all the way up. Nothing could stop it. Every airmass with any
// moisture in it reached the tropopause, and the numbers that came out were
// these:
//
//     22 C / 14 C maritime     deck  700 m   LWP    444 g/m2   tau    50
//     15 C / 13 C marine       deck 6650 m   LWP 18,302 g/m2   tau  1044
//     30 C / 25 C tropical     deck 13375 m  LWP 42,617 g/m2   tau  2455
//
// Against measurement every one of those is wrong by one to three orders of
// magnitude. ISCCP's global mean cloud water path is 65.8 g/m2 and its global
// mean optical thickness is 3.9 (Rossow and Schiffer 1999, Table 5). Wood's
// stratocumulus review puts marine liquid water path at 40-150 g/m2. Marchand
// et al. (2010) find that of North Pacific low cloud only about a fifth
// exceeds optical depth 9.4. The model had every cloud in the top ISCCP bin,
// the bin that on Earth holds the 2.6% of the sky that is deep convection.
//
// The missing physics is that entrainment DILUTES BUOYANCY. A cumulus draws in
// air from outside; that air is drier, so liquid water evaporates into it; the
// evaporation cools the parcel; the parcel loses the temperature excess that
// was lifting it, and it stops. This is why the sky is mostly full of shallow
// cloud on a day that parcel theory says should produce towers.
//
// The classical closure is the one every convection scheme still uses:
//
//     epsilon = 0.2 / R
//
// a fractional entrainment rate per metre set by the plume's radius - Simpson
// and Wiggert (1969), Simpson (1971), Siebesma and Cuijpers (1995), and still
// the form Grell and Freitas (2014) use in WRF. A narrow plume entrains
// strongly and dies shallow; a wide one barely entrains and reaches the
// tropopause. So CLOUD DEPTH FOLLOWS FROM CLOUD WIDTH, and because cloud width
// is observed to be lognormally distributed (Stull, Practical Meteorology,
// eq. 6.6), the spread of optical depths across a sky is not something this
// model has to invent. It falls out.
//
// That is the whole reason this replaces a tuning fraction with a mechanism.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    /// <summary>One level of an entraining plume.</summary>
    public struct PlumeLevel
    {
        public double Height;      // m above the surface
        public double Pressure;    // hPa
        public double Temp;        // C, the plume
        public double EnvTemp;     // C, the air it is rising through
        public double Qv;          // kg/kg vapour in the plume
        public double Ql;          // kg/kg condensed liquid in the plume
        public double Lwc;         // kg/m^3 of condensed liquid water
        public double Buoyancy;    // m/s^2, from VIRTUAL temperature and water loading
        public double W;           // m/s, vertical velocity
        public double Rain;        // kg/kg removed as precipitation in this step
    }

    public static class Plume
    {
        /// <summary>The entrainment constant in epsilon = c / R.
        ///
        /// 0.2 is the traditional value, traced to Simpson and Wiggert (1969)
        /// and Simpson (1971) and restated by Siebesma and Cuijpers (1995). It
        /// is not a free parameter of this model: it is the number operational
        /// convection schemes use, and it is the only entrainment number here.</summary>
        public const double EntrainConstant = 0.2;

        /// <summary>Coefficient on the entrainment drag term in the vertical
        /// velocity equation, d(w^2)/dz = 2 B - 2 b epsilon w^2.
        ///
        /// Published values span 0.5 to 2 (Neggers et al. 2009 and Sakradzija
        /// et al. 2016 use 1/2; Han et al. 2017 uses 0.4; Suselj et al. 2013
        /// uses 1.5; Jakob and Siebesma 2003 uses 2). Several studies use 1,
        /// and that is what is used here: the middle of the published range
        /// and the value that needs no justification beyond "the drag is the
        /// momentum the entrained air did not have".</summary>
        public const double DragCoefficient = 1.0;

        /// <summary>Kessler (1969) warm-rain autoconversion threshold, kg/kg.
        ///
        /// Below about a gram of liquid per kilogram of air the droplets are
        /// too small and too far apart to collide usefully, and the cloud holds
        /// its water. Above it, collision and coalescence start turning cloud
        /// droplets into raindrops, and the rain leaves. This is the mechanism
        /// that stops a rising plume accumulating every gram it ever condensed.
        ///
        /// 0.001 kg/kg with a rate of 0.001 per second is the Kessler scheme as
        /// it is still implemented - these are the published constants, not
        /// fitted numbers.</summary>
        public const double AutoconversionThreshold = 1.0e-3;

        /// <summary>Kessler autoconversion rate, per second.</summary>
        public const double AutoconversionRate = 1.0e-3;

        /// <summary>Suspended condensate ceiling once the cloud has glaciated,
        /// kg/m^3 - an OBSERVATIONAL BOUND, said plainly.
        ///
        /// Ice does not stay up the way water does. There are of order a
        /// thousand ice nuclei per cubic metre against a hundred million cloud
        /// droplets, so the same water substance forms a few large crystals
        /// instead of a mist of small ones, and large crystals aggregate and
        /// fall. Measurement: Carey et al. (2008) found glaciated mid-level
        /// cloud with maximum liquid water content below 0.02 g/m^3, and the
        /// supercooled altocumulus of Lloyd et al. (2020) peaked near
        /// 0.1 g/m^3 of liquid with ice water content roughly an order of
        /// magnitude lower again.
        ///
        /// 0.1 g/m^3 is the top of that observed band. This is NOT a derivation
        /// - a derivation needs ice nucleation, crystal habit and aggregation,
        /// none of which this model has - and it is labelled as a bound for the
        /// same reason ObservedMaxLwc is.</summary>
        public const double GlaciatedMaxCondensate = 1.0e-4;

        /// <summary>Temperature at which this model treats the condensate as
        /// fully glaciated, C. Lloyd et al. (2020) infer ice production in
        /// altocumulus at about -30 C, and Carey et al. (2008) find liquid
        /// tops no colder than about -26 C.</summary>
        public const double GlaciationTemp = -30.0;

        /// <summary>Radius of an ordinary fair-weather cumulus, m.
        ///
        /// Stull's cloud size distribution (eq. 6.6) has a location parameter
        /// of 1000 m and a dominant WIDTH near 800 m, so the dominant radius is
        /// about 400 m. This is the default plume, and it is what a sky full of
        /// cumulus humilis is made of.</summary>
        public const double TypicalRadius = 400.0;

        /// <summary>Fractional entrainment rate per metre for a plume of this
        /// radius. The inverse length that decides how deep a cloud gets.</summary>
        public static double EntrainmentRate(double radiusM)
        {
            if (radiusM <= 0.0) return double.PositiveInfinity;
            return EntrainConstant / radiusM;
        }

        /// <summary>Morrison's constant in the buoyancy-pressure factor,
        /// usually taken as 0.8.</summary>
        public const double PressureAlpha = 0.8;

        /// <summary>How much of its buoyancy an updraft actually gets to use.
        ///
        /// A rising column has to push the air above it out of the way, and the
        /// non-hydrostatic pressure field that does the pushing acts back on
        /// the column. Morrison (2016), as written in the ARM updraft-dynamics
        /// note:
        ///
        ///     w^2 = w_B^2 / (1 + (H/R)^2 / (2 alpha^2))
        ///
        /// H the depth of the buoyant region, R the updraft radius. A TALL
        /// NARROW column is strongly suppressed and a WIDE one is barely
        /// touched, which is the whole reason severe storms have wide updrafts
        /// and an ordinary shower does not.
        ///
        /// Applied here with H as the depth of positive buoyancy SO FAR, which
        /// is causal: the pressure field responds to the buoyant region that
        /// exists, and that region grows as the plume grows.</summary>
        public static double BuoyancyPressureFactor(double radiusM,
                                                     double buoyantDepthM)
        {
            if (radiusM <= 0.0 || buoyantDepthM <= 0.0) return 1.0;
            double ar = buoyantDepthM / radiusM;
            return 1.0 / (1.0 + ar * ar / (2.0 * PressureAlpha * PressureAlpha));
        }

        /// <summary>Liquid water static energy, J/kg. Conserved both under moist
        /// adiabatic ascent and under mixing, which is exactly why the plume is
        /// integrated in this variable instead of in temperature.</summary>
        public static double LiquidStaticEnergy(double tC, double zM, double ql)
        {
            return Const.Cpd * (tC + 273.15) + Const.G * zM - Const.Lv * ql;
        }

        /// <summary>Recover temperature and condensate from (s_l, q_t, p, z).
        ///
        /// Unsaturated is the easy case. Saturated needs the temperature at
        /// which the vapour the air can hold, plus the latent heat released by
        /// the rest condensing, adds up to the energy the parcel has. Bisection,
        /// because it cannot diverge and this runs a few hundred times per
        /// cloud, not per pixel.</summary>
        public static void SaturationAdjust(double sl, double qt, double pHpa,
                                            double zM, out double tC, out double ql)
        {
            double dry = (sl - Const.G * zM) / Const.Cpd - 273.15;
            double qsDry = Thermo.SaturationMixingRatio(dry, pHpa);
            if (qt <= qsDry) { tC = dry; ql = 0.0; return; }

            // f(T) = cp*T + g*z - Lv*(qt - qs(T,p)) - sl, increasing in T.
            double lo = dry, hi = dry + 60.0;
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (lo + hi);
                double qs = Thermo.SaturationMixingRatio(mid, pHpa);
                double f = LiquidStaticEnergy(mid, zM, Math.Max(qt - qs, 0.0)) - sl;
                if (f > 0.0) hi = mid; else lo = mid;
            }
            tC = 0.5 * (lo + hi);
            ql = Math.Max(qt - Thermo.SaturationMixingRatio(tC, pHpa), 0.0);
        }

        /// <summary>Virtual temperature including water loading, K.
        ///
        /// Vapour is lighter than dry air and condensate is dead weight, so a
        /// cloud is buoyed by one and dragged down by the other. Parcel.Lift
        /// used dry temperature plus a loading term bolted on; this is the
        /// standard definition, and the difference matters most in exactly the
        /// humid tropical air where the old model was worst.</summary>
        public static double VirtualTemp(double tC, double qv, double ql)
        {
            return (tC + 273.15) * (1.0 + 0.608 * qv - ql);
        }

        /// <summary>Raise an entraining plume of the given radius and record it.
        ///
        /// The integration stops where the plume stops: w^2 falls to zero. That
        /// is the cloud top, and nothing else has to decide it.</summary>
        public static List<PlumeLevel> Rise(Sounding s, double radiusM,
                                            double topM = 20000.0, double stepM = 20.0,
                                            double dropletNumber
                                                = CloudProfile.MaritimeDroplets)
        {
            var outp = new List<PlumeLevel>();
            double eps = EntrainmentRate(radiusM);

            double p = s.SurfacePressure;
            double z = 0.0;
            double qt = s.SurfaceMixingRatio;
            double sl = LiquidStaticEnergy(s.SurfaceTemp, 0.0, 0.0);
            // THE TRIGGER'S WORK IS DELIVERED OVER THE LAYER IT LIFTS, not
            // injected at the ground.
            //
            // TriggerEnergy is the work available to the rising air, J/kg, and
            // the model used to hand all of it over at z = 0 as w^2 = 2E. For
            // an ordinary trigger - 60 J/kg, which is what Stull's table 14-4
            // says breaks a cap - that is 11 m/s AT THE SURFACE, and nothing
            // in the atmosphere does that. A gust front lifts air at 1 to 5
            // m/s; a trade cumulus updraft is 1 to 3; the number was the right
            // ENERGY arriving in the wrong place.
            //
            // It cost more than it looks. The drag term is
            // DragCoefficient * eps * w^2, so a plume starting at 11 m/s
            // instead of 2 dissipates thirty times as much to drag through the
            // subcloud layer - exactly where a small cloud's fate is decided.
            //
            // A trigger - a gust front, a sea breeze, a hill - does its work
            // against the air's own negative buoyancy all the way from the
            // surface to where the air becomes buoyant on its own, so the work
            // is spread over that depth. The ENERGY is unchanged, which is why
            // Stull's cap-breaking calibration survives this: it is the same
            // 60 J/kg, arriving as a force over 600 m instead of a kick at one
            // point. Measured, the cloud tops move by 0 to 60 m and the
            // surface updraft goes from 10.95 m/s to nothing, while a quiet
            // airmass now DERIVES a 1.8 m/s cloud-base updraft where trade
            // cumulus are observed at 1 to 3.
            double liftDepth = Math.Max(Parcel.CloudBase(s), 100.0);
            double triggerAccel = Math.Max(s.TriggerEnergy, 0.0) / liftDepth;
            double w2 = 0.0;
            double buoyantDepth = 0.0;

            // The coalescence ceiling as a MIXING RATIO. CloudProfile derives
            // the liquid water content at which this air's droplets reach the
            // rainout radius; dividing by a representative air density turns it
            // into the kg/kg the plume integrates in.
            double rainoutQl = Math.Min(dropletNumber > 0.0
                ? dropletNumber * (4.0 / 3.0) * Math.PI * Const.RhoWater
                  * Math.Pow(CloudProfile.RainoutRadius
                             / CloudProfile.EffectiveToVolumeRadius, 3.0)
                : CloudProfile.ObservedMaxLwc,
                CloudProfile.ObservedMaxLwc) / 1.1;

            while (z <= topM + 1e-9)
            {
                double tC, ql;
                SaturationAdjust(sl, qt, p, z, out tC, out ql);
                double qv = Math.Max(qt - ql, 0.0);

                double envT = s.EnvTempAt(z);
                double envQ = s.EnvMixingRatioAt(z, p);
                double tvP = VirtualTemp(tC, qv, ql);
                double tvE = VirtualTemp(envT, envQ, 0.0);
                double b = Const.G * (tvP - tvE) / tvE;

                // Vapour pressure from the vapour actually present: invert
                // qv = eps e / (p - e). Using the saturation value instead
                // would overstate the density of unsaturated air.
                double e = p * qv / (Const.Eps + qv);
                double rho = Thermo.AirDensity(tC, p, e);
                outp.Add(new PlumeLevel
                {
                    Height = z, Pressure = p, Temp = tC, EnvTemp = envT,
                    Qv = qv, Ql = ql, Lwc = ql * rho,
                    Buoyancy = b, W = Math.Sqrt(Math.Max(w2, 0.0))
                });

                // The plume slows under its own drag and under the momentum the
                // entrained air did not bring with it. When w^2 reaches zero it
                // has arrived, and the cloud ends there.
                if (b > 0.0) buoyantDepth += stepM;
                double bEff = b > 0.0
                    ? b * BuoyancyPressureFactor(radiusM, buoyantDepth) : b;
                // The trigger pushes until the air is above the layer it was
                // lifting, and not after: a gust front cannot keep accelerating
                // a parcel that has left the boundary layer.
                double push = z < liftDepth ? triggerAccel : 0.0;
                double w2Next = w2 + 2.0 * stepM
                              * (bEff + push - DragCoefficient * eps * w2);
                if (w2Next <= 0.0) break;

                // PRECIPITATION. Water that leaves as rain is gone: it is
                // subtracted from the plume's total water, so it no longer
                // weighs the plume down and no longer counts toward the cloud's
                // liquid water path. Two removals, and they are different
                // things:
                //
                //   - Kessler autoconversion, a RATE. The faster the plume
                //     rises the less time the droplets have to coalesce, which
                //     is why a violent updraft carries water aloft and a slow
                //     stratiform ascent drizzles it out.
                //
                //   - The coalescence ceiling, an instantaneous CAP. Once the
                //     droplets reach the rainout radius the excess cannot stay
                //     suspended at all.
                if (ql > 0.0)
                {
                    double wNow = Math.Sqrt(Math.Max(w2, 1e-6));
                    double dt = stepM / wNow;              // residence time, s
                    double auto_ = AutoconversionRate
                                 * Math.Max(ql - AutoconversionThreshold, 0.0) * dt;
                    double removed = Math.Min(auto_, ql);
                    // Glaciation. Below the glaciation temperature the
                    // condensate is ice, and ice falls out, so far less of it
                    // stays suspended. Blended from 0 C down to -30 C rather
                    // than switched, because a mixed-phase cloud is a real
                    // state and not a boundary.
                    double frozen = Math.Min(Math.Max(-tC / -GlaciationTemp, 0.0), 1.0);
                    double qlCap = rainoutQl * (1.0 - frozen)
                                 + (GlaciatedMaxCondensate / 1.1) * frozen;
                    if (ql - removed > qlCap) removed = ql - qlCap;
                    if (removed > 0.0)
                    {
                        // The water leaves; the HEAT IT ALREADY RELEASED DOES
                        // NOT. s_l = cp T + g z - Lv ql, so taking ql out
                        // without putting that Lv back would cool the plume by
                        // the latent heat of the rain it just shed, which is
                        // backwards - this is the pseudoadiabatic process, and
                        // the whole point of it is that the condensate goes and
                        // the warmth stays. Getting this wrong stopped a
                        // tropical tower at 4,220 m instead of letting it reach
                        // the tropopause.
                        qt -= removed;
                        ql -= removed;
                        sl += Const.Lv * removed;
                        // Report it. The water the plume sheds does not vanish
                        // from the atmosphere: it falls through the air below
                        // and some of it evaporates there, which is one of the
                        // terms that sets free-tropospheric humidity. Humidity
                        // reads this field; without it the rain was simply
                        // deleted.
                        var shed = outp[outp.Count - 1];
                        shed.Rain = removed;
                        outp[outp.Count - 1] = shed;
                    }
                }

                // Mixing. Both of these are linear in the mixing fraction,
                // which is the reason for carrying s_l and q_t rather than
                // temperature and vapour.
                double slEnv = LiquidStaticEnergy(envT, z, 0.0);
                double mix = Math.Min(eps * stepM, 1.0);
                sl += -mix * (sl - slEnv);
                qt += -mix * (qt - envQ);

                double tNext = s.EnvTempAt(z + stepM);
                p = Thermo.PressureAtHeight(p, 0.5 * (envT + tNext), stepM);
                z += stepM;
                w2 = w2Next;
            }
            return outp;
        }

        /// <summary>Where the plume ran out of upward motion, m. The cloud top.</summary>
        public static double Top(List<PlumeLevel> plume)
        {
            double top = 0.0;
            foreach (var l in plume) if (l.Height > top) top = l.Height;
            return top;
        }

        /// <summary>Lowest level carrying condensate, m. The cloud base, measured
        /// from the plume rather than assumed, so entrainment drying of the
        /// sub-cloud layer shows up here instead of being ignored.</summary>
        public static double Base(List<PlumeLevel> plume)
        {
            foreach (var l in plume) if (l.Ql > 1e-7) return l.Height;
            return double.NaN;
        }

        /// <summary>Liquid water path through the plume, kg/m^2.</summary>
        public static double WaterPath(List<PlumeLevel> plume, double stepM = 20.0)
        {
            double lwp = 0.0;
            foreach (var l in plume) lwp += l.Lwc * stepM;
            return lwp;
        }

        /// <summary>Peak vertical velocity, m/s. A fair-weather cumulus runs a
        /// couple of metres a second; a severe updraft tens.</summary>
        public static double PeakW(List<PlumeLevel> plume)
        {
            double w = 0.0;
            foreach (var l in plume) if (l.W > w) w = l.W;
            return w;
        }
    }
}
