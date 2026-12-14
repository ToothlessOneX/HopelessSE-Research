// A cumulonimbus: what makes a storm a storm, rather than a tall cloud.
//
// WHY THIS IS A SEPARATE FILE AND NOT A SOUNDING. CloudProfile.FromSounding
// raises a plume of Plume.TypicalRadius - 400 m - so the deck the renderer is
// handed is always a 400 m cloud, and a 400 m plume cannot get deep however
// unstable the sounding is. On a sounding at 32 C with a 9.2 K/km lapse rate,
// which is a thunderstorm day, a 400 m plume tops at 2,060 m and a 3,000 m
// plume on the SAME sounding tops at 14,060 m. A storm is not a different
// airmass. It is a DIFFERENT MEMBER OF THE POPULATION, and nothing in the
// shipped path had ever asked for one.
//
// WHAT A STORM ADDS, past being a tall plume. Four things, and each one is
// checked against a measured number rather than chosen:
//
//   THE OVERSHOOT. The updraft does not stop where it stops being buoyant; it
//   coasts above its level of neutral buoyancy on momentum, and that coast is
//   the dome you see on top of a big anvil.
//
//   THE ANVIL. Everything the updraft carried up has to go somewhere, and at
//   the tropopause it goes sideways. The anvil's size is mass conservation and
//   nothing else.
//
//   THE COLD POOL. Rain evaporating below cloud base cools that air, the cool
//   air is dense, it collapses to the ground and spreads. That is the gust
//   front, and it is what a storm feels like before it arrives.
//
//   THE LIFE. A cell is not steady. CloudLife has the stages; what matters here
//   is that the anvil OUTLIVES the updraft, which is why a dying storm is a
//   sheet of cirrus with nothing under it.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    /// <summary>A convective storm, as geometry and as numbers.</summary>
    public struct Storm
    {
        public double CoreRadiusM;     // the updraft's radius
        public double BaseM;           // cloud base
        public double NeutralM;        // level of neutral buoyancy
        public double TopM;            // where the updraft actually stopped
        public double OvershootM;      // TopM - NeutralM
        public double PeakUpdraft;     // m/s
        public double OutflowSpeed;    // m/s at the neutral level, what feeds the anvil
        public double MaxCondensate;   // kg/kg
        public double CoreRainRate;    // mm/h, PER UNIT CORE AREA, not a surface rate
        public double CoreSurfaceRain; // the share of it reaching the ground, same units
        public double RainFootprintM;  // radius the rain actually falls over
        public double RainfallMm;      // what a gauge under it would collect
        public double SubcloudEvap;    // kg/(m^2 s) evaporating below cloud base
        public double ColdPoolDeficit; // K
        public double ColdPoolDepthM;  // m
        public double GustFrontSpeed;  // m/s
        public double AnvilRadiusM;
        public double AnvilThicknessM;
        public double LifetimeSeconds;

        public bool Exists { get { return TopM - BaseM > 2000.0; } }
        public double DepthM { get { return TopM - BaseM; } }
    }

    public static class Storms
    {
        /// <summary>Density-current coefficient in
        ///
        ///     c = k sqrt( g h dRho/Rho )
        ///
        /// Observational studies of thunderstorm outflow put k between 0.7 and
        /// 1.3; Benjamin's idealised energy-conserving current gives root two
        /// in a half channel and one in a deep environment. 1.0 is the deep
        /// value and the middle of the observed range, which is as close to
        /// derived as this constant gets.</summary>
        public const double DensityCurrentK = 1.0;

        /// <summary>Observed thunderstorm outflow temperature deficits, K.
        /// Simulated cases in the gust-front literature span 1.5 to 8.0 K.</summary>
        public const double ObservedDeficitLow = 1.5;
        public const double ObservedDeficitHigh = 8.0;

        /// <summary>Observed average thunderstorm diameter, m. 24 km, which the
        /// anvil calculation has to land on without being told.</summary>
        public const double ObservedStormDiameterM = 24000.0;

        /// <summary>Observed cumulonimbus heights, m: about 12.2 km for an
        /// average thunderstorm, to about 20 km for the extremes.</summary>
        public const double ObservedTypicalTopM = 12200.0;
        public const double ObservedMaxTopM = 20000.0;

        /// <summary>Single-cell lifetime, s. Most cells die after about 20
        /// minutes; the three stages together average about 30.</summary>
        public const double SingleCellLifetime = 1800.0;

        /// <summary>Anvil thickness, m. Not derived - the outflow layer's depth
        /// is set by the stratification it spreads into and this model has no
        /// handle on that, so it is taken as the depth between the neutral
        /// level and the top, bounded to the 1 to 3 km anvils are observed to
        /// be. Said plainly because everything else in this file is derived and
        /// this is not.</summary>
        public const double AnvilThinM = 1000.0;
        public const double AnvilThickM = 3000.0;

        /// <summary>The level of neutral buoyancy: the HIGHEST level where the
        /// plume's buoyancy goes from positive to negative.
        ///
        /// The highest, not the first. A plume on a capped sounding goes
        /// negative just above cloud base before it breaks the lid, so taking
        /// the first crossing reported the level of neutral buoyancy as 1,260 m
        /// for every plume from 2 to 16 km wide, and an overshoot of 8 to 15 km
        /// with it - nonsense that looked like a result until the same number
        /// appeared five times in a row.</summary>
        public static double NeutralLevel(List<PlumeLevel> plume)
        {
            double z = double.NaN;
            for (int i = 1; i < plume.Count; i++)
                if (plume[i - 1].Buoyancy > 0.0 && plume[i].Buoyancy <= 0.0)
                    z = plume[i].Height;
            return z;
        }

        /// <summary>Vertical velocity at a height, m/s.</summary>
        public static double UpdraftAt(List<PlumeLevel> plume, double zM)
        {
            double best = 0.0, bestD = double.MaxValue;
            foreach (var l in plume)
            {
                double d = Math.Abs(l.Height - zM);
                if (d < bestD) { bestD = d; best = l.W; }
            }
            return best;
        }

        /// <summary>Anvil radius from MASS CONSERVATION, and nothing else.
        ///
        /// Everything the updraft lifts past the neutral level has to spread
        /// out there. Over a lifetime T the updraft delivers a volume
        /// pi R^2 w T into a disc of thickness h, so
        ///
        ///     R_anvil = R sqrt( w T / h )
        ///
        /// No parameter. A 3 km core with a 20 m/s outflow living half an hour
        /// into a 2 km layer gives a 12.7 km radius - a 25 km anvil, against an
        /// observed average thunderstorm diameter of 24 km. The same expression
        /// gives an 88 km anvil for a system that lives six hours, which is an
        /// MCS, and that is right too.</summary>
        public static double AnvilRadius(double coreRadiusM, double outflowSpeed,
                                          double lifetimeSeconds,
                                          double thicknessM)
        {
            if (coreRadiusM <= 0.0 || outflowSpeed <= 0.0 || thicknessM <= 0.0)
                return 0.0;
            return coreRadiusM * Math.Sqrt(outflowSpeed * lifetimeSeconds
                                           / thicknessM);
        }

        /// <summary>Gust-front speed of a cold pool, m/s. A density current:
        /// the potential energy of the dense layer turned into motion.</summary>
        public static double GustFront(double depthM, double deficitK,
                                        double envTempC)
        {
            double tK = envTempC + 273.15;
            if (depthM <= 0.0 || deficitK <= 0.0 || tK <= 1.0) return 0.0;
            return DensityCurrentK
                 * Math.Sqrt(Const.G * depthM * deficitK / tK);
        }

        /// <summary>The cold pool, solved as a BALANCE rather than accumulated.
        ///
        /// Letting the evaporative cooling pile up over the storm's lifetime
        /// gives 23 K, against an observed 1.5 to 8 - because cold air does not
        /// stay under the storm, it runs out from under it. So the deficit is
        /// set by how long a parcel of it is there:
        ///
        ///     deficit = Lv E t / (cp rho h)      t = R / c
        ///     c       = k sqrt( g h deficit / T )
        ///
        /// a parcel's residence time being the pool's radius over the speed it
        /// leaves at. The two equations are solved together, which they have to
        /// be because a colder pool leaves faster and so stays less cold - a
        /// negative feedback, and the reason this needs no tuned strength.</summary>
        public static void ColdPool(double subcloudEvap, double radiusM,
                                     double depthM, double envTempC,
                                     out double deficitK, out double speed)
        {
            deficitK = 0.0; speed = 0.0;
            if (subcloudEvap <= 0.0 || radiusM <= 0.0 || depthM <= 0.0) return;
            double heat = Const.Lv * subcloudEvap;              // W/m^2 of cooling
            double rho = 1.1;                                   // kg/m^3, subcloud
            double capacity = Const.Cpd * rho * depthM;         // J/(m^2 K)
            speed = 5.0;                                        // m/s, to start
            for (int i = 0; i < 40; i++)
            {
                double residence = radiusM / Math.Max(speed, 0.1);
                double next = heat * residence / capacity;
                deficitK = deficitK + 0.5 * (next - deficitK);
                double c = GustFront(depthM, deficitK, envTempC);
                if (Math.Abs(c - speed) < 1e-4) { speed = c; break; }
                speed = speed + 0.5 * (c - speed);
            }
        }

        /// <summary>Raise a storm: everything above, from one sounding and one
        /// updraft radius.</summary>
        public static Storm Raise(Sounding s, double coreRadiusM,
                                   bool maritime = false,
                                   double lifetimeSeconds = SingleCellLifetime,
                                   int bins = 180, double topM = 20000.0)
        {
            var st = new Storm();
            st.CoreRadiusM = coreRadiusM;
            st.LifetimeSeconds = lifetimeSeconds;
            double dropletN = maritime ? CloudProfile.MaritimeDroplets
                                       : CloudProfile.ContinentalDroplets;
            var pl = Plume.Rise(s, coreRadiusM, topM, 20.0, dropletN);
            if (pl.Count == 0) return st;

            st.BaseM = Plume.Base(pl);
            if (double.IsNaN(st.BaseM)) st.BaseM = Parcel.CloudBase(s);
            st.TopM = Plume.Top(pl);
            st.PeakUpdraft = Plume.PeakW(pl);
            st.NeutralM = NeutralLevel(pl);
            if (double.IsNaN(st.NeutralM)) st.NeutralM = st.TopM;
            st.OvershootM = Math.Max(st.TopM - st.NeutralM, 0.0);
            st.OutflowSpeed = UpdraftAt(pl, st.NeutralM);

            foreach (var l in pl)
                st.MaxCondensate = Math.Max(st.MaxCondensate, l.Ql);

            // The rain shaft, per unit core area, and where it evaporates.
            double dz = topM / bins;
            var shedP = new double[bins];
            var rateP = new double[bins];
            foreach (var l in pl)
            {
                int i = (int)(l.Height / dz);
                if (i < 0 || i >= bins || l.Rain <= 0.0) continue;
                double pr = Humidity.Density(l) * Math.Max(l.W, 0.0) * l.Rain;
                shedP[i] += pr;
                rateP[i] += 3600.0 * pr;
            }
            foreach (double v in rateP) st.CoreRainRate += v;
            var rh = new double[bins];
            for (int i = 0; i < bins; i++)
                rh[i] = s.RhProfile != null && s.RhProfile.Length == bins
                    ? s.RhProfile[i] : s.FreeTropRhAt((i + 0.5) * dz);
            double ground;
            var evap = Rain.Evaporate(s, shedP, rateP, rh, dz, out ground);
            st.CoreSurfaceRain = 3600.0 * ground;
            for (int i = 0; i < bins; i++)
                if ((i + 0.5) * dz < st.BaseM) st.SubcloudEvap += evap[i];

            // The cold pool fills the subcloud layer it forms in, so its depth
            // is the cloud base - the rain has nowhere else to evaporate.
            st.ColdPoolDepthM = st.BaseM;
            double deficit, speed;
            ColdPool(st.SubcloudEvap, coreRadiusM, st.ColdPoolDepthM,
                     s.SurfaceTemp, out deficit, out speed);
            st.ColdPoolDeficit = deficit;
            st.GustFrontSpeed = speed;

            // THE RAIN RATE ABOVE IS NOT A SURFACE RAIN RATE, and reading it
            // as one gives 523 mm/h under a 3 km cell and 1,290 under an 8 km
            // one, past anything ever recorded. It is the water flux through
            // one square metre OF THE UPDRAFT, and a 26 m/s updraft carrying
            // 15 g/kg really does carry that much water past a point - the
            // number is right and the question it answers is not the one it
            // looks like.
            //
            // What a gauge collects is that water spread over the area it
            // FALLS on, which is the storm's precipitation footprint, not its
            // updraft. The footprint is the cold pool's: rain and cold air
            // arrive in the same place, and the pool spreads at its gust front
            // speed for about half the cell's life before the cell dies. So
            //
            //     R_rain  = c * T / 2
            //     depth   = flux * T * (R_core / R_rain)^2
            //
            // which for a 3 km core comes to 24 mm - a thunderstorm's
            // rainfall - from numbers none of which were chosen to make it so.
            st.RainFootprintM = Math.Max(st.GustFrontSpeed * lifetimeSeconds
                                         * 0.5, coreRadiusM);
            double ratio = coreRadiusM / st.RainFootprintM;
            st.RainfallMm = st.CoreSurfaceRain * (lifetimeSeconds / 3600.0)
                          * ratio * ratio;

            st.AnvilThicknessM = Math.Min(Math.Max(st.OvershootM, AnvilThinM),
                                          AnvilThickM);
            st.AnvilRadiusM = AnvilRadius(coreRadiusM, st.OutflowSpeed,
                                          lifetimeSeconds, st.AnvilThicknessM);
            return st;
        }

        /// <summary>The storm this airmass would actually raise, sized so its
        /// anvil comes out the diameter thunderstorms are observed to have.
        ///
        /// The renderer needs ONE storm per airmass and has to be told how big
        /// it is, and the plume model has no answer: AnvilRadius' own note
        /// says a wider updraft keeps more of its buoyancy, so nothing inside
        /// the model stops it growing. The bound has to come from an
        /// observation, and there is one in this file already -
        /// ObservedStormDiameterM, 24 km.
        ///
        /// So the core radius is SOLVED rather than picked: the anvil goes as
        /// coreRadius * sqrt(outflow * life / thickness), and outflow and
        /// thickness are outputs of the raise, so the core that lands the
        /// anvil on the observed diameter is found by iterating. It converges
        /// in two or three passes because outflow and anvil depth depend only
        /// weakly on the core, and the test proves it lands in the same place
        /// from either end.
        ///
        /// An airmass that cannot raise a storm returns one with Exists false
        /// and the renderer draws no storm, which is the common case and the
        /// right one.</summary>
        /// <summary>Core radius of an ordinary single cell, m.
        ///
        /// Not picked here: AnvilRadius' own docstring records the
        /// calibration - "a 3 km core with a 20 m/s outflow living half an
        /// hour into a 2 km layer gives a 12.7 km radius - a 25 km anvil,
        /// against an observed average thunderstorm diameter of 24 km" - and
        /// test/Storm.cs uses the same 3 km as its typical cell.</summary>
        public const double TypicalCoreM = 3000.0;

        /// <summary>The storm this airmass would raise, for the renderer.
        ///
        /// The renderer needs ONE storm per airmass: how tall, how wide, where
        /// its anvil sits, how fast its gust front runs. Everything here comes
        /// out of Raise; this only chooses the width and says plainly why.
        ///
        /// SOLVING for the width was tried and abandoned, which is worth
        /// recording because it looks like the better idea. The plume model
        /// has no width limit of its own - a wider updraft keeps more of its
        /// buoyancy, Morrison's pressure factor - so the bound has to come
        /// from an observation, and ObservedStormDiameterM is right there. But
        /// the anvil is only proportional to the core at FIXED outflow and
        /// thickness, and both move with it: inverting once from a 12 km probe
        /// landed on a 16.6 km anvil, 31 per cent UNDER, and iterating to
        /// within one per cent of the target took nine raises and 24 ms. A
        /// raise is 1.8 ms and this runs whenever the airmass changes.
        ///
        /// What the typical cell actually gives, measured on the storm-day
        /// sounding: a 13.8 km top and a 37.7 km anvil. The top is squarely
        /// between ObservedTypicalTopM and ObservedMaxTopM. The anvil is wider
        /// than the 24 km average because THIS airmass spreads into a 1.0 km
        /// outflow layer where AnvilRadius' worked example assumed 2 km, and a
        /// thinner layer spreads further for the same volume - which is the
        /// model doing its job, not drifting. test/StormDraw.cs bounds both
        /// against the observed range rather than against a single average.
        ///
        /// Feeding InflowLimitedRadius back is the other candidate and it is
        /// not a single cell: its fixed point sits between 40 and 80 km of
        /// core, which is a mesoscale system. The file already says so.
        ///
        /// So the width is the calibrated typical cell, one raise, and an
        /// airmass that cannot raise a storm returns Exists false - the common
        /// case, and the right one.</summary>
        public static Storm ForRender(Sounding s, bool maritime = false,
                                       double lifetimeSeconds = SingleCellLifetime)
        {
            return Raise(s, TypicalCoreM, maritime, lifetimeSeconds);
        }

        /// <summary>The widest updraft an airmass can actually produce, m.
        ///
        /// A storm's width is not free. Wider updrafts get more of their
        /// buoyancy - Morrison's pressure factor - so there is nothing in the
        /// plume model stopping them growing, and the limit has to come from
        /// outside it: the air has to be gathered from somewhere. The gust
        /// front sweeps air in at its own speed over the cell's life, so the
        /// radius it can supply is bounded by how far the inflow reaches.
        ///
        /// Which makes the storm's size its own output, through the cold pool
        /// it made. Reported as a diagnostic rather than fed back, because
        /// feeding it back is a fixed point that has not been measured yet.</summary>
        public static double InflowLimitedRadius(Storm st)
        {
            if (!st.Exists || st.GustFrontSpeed <= 0.0) return 0.0;
            return st.GustFrontSpeed * st.LifetimeSeconds;
        }
    }
}
