// Nocturnal.cs - what happens to the sky after the sun goes down.
//
// Reported from the game: "clouds have different appearances at night... right
// now the clouds are thick in my sky... during the night it is also possible
// for clouds to settle to the ground and become fog if it is cold, the night
// sky then becomes clear."
//
// That is three separate pieces of real physics, and the model had none of
// them. It carried ONE airmass with a fixed 1,500 m daytime mixed layer, so
// the sky at midnight was the sky at noon.
//
// WHAT ACTUALLY HAPPENS
//
// After sunset the ground stops absorbing sunlight and keeps radiating heat
// away to space. The air in contact with it cools, and because cold air is
// dense it does not rise: the deep, well-mixed convective layer of the
// afternoon collapses into a shallow STABLE layer, typically only 20 to 500 m
// deep. Above it the air keeps the lapse rate it had during the day - the
// RESIDUAL LAYER - but it is cut off from the surface.
//
// Three consequences follow, and they are exactly what was reported:
//
//   1. Convection stops. Fair-weather cumulus have nothing feeding them and
//      dissipate; the sky CLEARS. Observed: cumulus over land peaks just
//      after noon (Eastman and Warren 2014).
//   2. The surface air cools toward its dew point. Cloud base comes DOWN.
//   3. If it reaches the dew point, cloud base reaches the ground - that is
//      fog. Observed: fog and stratiform cloud peak near sunrise.
//
// SOURCES
//
// Stull, Practical Meteorology, ch.18 (stable boundary layer) and ch.6.8
// (fog). The same constant a = 0.15 appears in both, because fog depth and
// stable-layer depth are the same process measured two ways. Every equation
// below is numbered as Stull numbers it, and the test suite reproduces his
// worked examples.
//
// Eastman and Warren (2014), "Diurnal Cycles of Cumulus, Cumulonimbus,
// Stratus, Stratocumulus and Fog" for which way round the cycle runs.
//
// Pure simulation. No game types, no dependencies, ASCII only.
using System;

namespace HopelessVolumetrics
{
    public struct Nocturnal
    {
        /// <summary>Stull's empirical constant, m^(1/4) s^(1/4). It appears in
        /// eq. 18.4 for stable-layer depth and again in eq. 6.10 for fog
        /// onset - the same number, because they are the same process.</summary>
        public const double StullA = 0.15;

        /// <summary>Kinematic surface heat flux on a CLEAR night, K m/s.
        /// Negative: heat leaves the ground. Stull's worked examples use
        /// -0.02 (ch.6.8) and -0.041 K m/s, the latter noted as about
        /// -50 W/m2 (ch.18).</summary>
        public const double ClearNightFlux = -0.03;

        /// <summary>How much cloud cover suppresses that cooling, 0..1, as the
        /// fraction remaining under complete overcast.
        ///
        /// SAID PLAINLY: the mechanism is sourced, the magnitude is not. Cloud
        /// radiates longwave back down, so the net loss at the surface falls -
        /// low cloud gives the greatest downwelling longwave and clear sky the
        /// least. I could not find a measured W/m2 pair to pin the ratio, so
        /// this is set to reproduce the OBSERVED OUTCOME instead: fog forms on
        /// clear calm nights and not on cloudy ones, and Stull notes that "for
        /// most cases, fog never happens because night ends first."
        ///
        /// This is the feedback that makes a clear night cold and a cloudy
        /// night mild, and it is why the two skies diverge as the night runs.</summary>
        public const double OvercastFluxFraction = 0.15;

        /// <summary>Wind in the residual layer, m/s - Stull's M_RL.</summary>
        public double WindSpeed;
        /// <summary>Hours since sunset.</summary>
        public double Hours;
        /// <summary>Cloud cover overhead, 0..1.</summary>
        public double CloudCover;

        public double Seconds { get { return Math.Max(Hours, 0.0) * 3600.0; } }

        // ---- the equations, as Stull states them -------------------------
        // Exposed as statics taking explicit arguments so the test suite can
        // feed them his published worked examples directly and check the
        // numbers that appear in the book. An equation that only ever runs
        // inside the model cannot be checked against its source.

        /// <summary>Stull eq. 18.4. e-folding depth of the stable layer, m.</summary>
        public static double StableEFoldDepth(double windMs, double tSeconds)
        {
            return StullA * Math.Pow(Math.Max(windMs, 0.01), 0.75)
                   * Math.Sqrt(Math.Max(tSeconds, 0.0));
        }

        /// <summary>Stull eq. 18.5. Surface cooling, K, from cumulative
        /// cooling Q_Ak in K m and the e-folding depth in m.</summary>
        public static double SurfaceCoolingFrom(double cumulativeKm, double eFoldM)
        {
            return eFoldM > 1e-6 ? cumulativeKm / eFoldM : 0.0;
        }

        /// <summary>Stull eq. 6.10. Seconds after sunset until fog begins.</summary>
        public static double FogOnsetSeconds(double windMs, double spreadK,
                                             double heatFlux)
        {
            if (spreadK <= 0.0) return 0.0;
            if (heatFlux >= -1e-12) return double.MaxValue;
            return StullA * StullA * Math.Pow(Math.Max(windMs, 0.01), 1.5)
                   * spreadK * spreadK / (heatFlux * heatFlux);
        }

        /// <summary>Stull eq. 6.11. Fog depth, m, for t greater than t_o.</summary>
        public static double FogDepthAt(double windMs, double tSeconds,
                                        double onsetSeconds)
        {
            if (onsetSeconds <= 0.0 || tSeconds <= onsetSeconds) return 0.0;
            return StullA * Math.Pow(Math.Max(windMs, 0.01), 0.75)
                   * Math.Sqrt(tSeconds)
                   * Math.Log(Math.Sqrt(tSeconds / onsetSeconds));
        }

        /// <summary>Surface heat flux for this night, K m/s.</summary>
        public double HeatFlux
        {
            get
            {
                double c = Math.Min(Math.Max(CloudCover, 0.0), 1.0);
                return ClearNightFlux * (1.0 - c * (1.0 - OvercastFluxFraction));
            }
        }

        /// <summary>Stull eq. 18.4: e-folding depth of the stable layer, m.
        /// Grows as the square root of time and as wind to the 3/4 power - so
        /// a windy night builds a deep, weakly cooled layer and a calm night a
        /// shallow, sharply cooled one.</summary>
        public double EFoldingDepth
        {
            get { return StableEFoldDepth(WindSpeed, Seconds); }
        }

        /// <summary>Depth of the stable boundary layer, m. Stull: about five
        /// e-folding depths. Usually 20 to 500 m.</summary>
        public double Depth { get { return 5.0 * EFoldingDepth; } }

        /// <summary>Stull eq. 18.1b: cumulative cooling, K m.</summary>
        public double CumulativeCooling { get { return HeatFlux * Seconds; } }

        /// <summary>Stull eq. 18.5: how much the surface air has cooled, K
        /// (negative).</summary>
        public double SurfaceCooling
        {
            get { return SurfaceCoolingFrom(CumulativeCooling, EFoldingDepth); }
        }

        /// <summary>Stull eq. 18.3: cooling at a height above ground, K.</summary>
        public double CoolingAt(double heightM)
        {
            double he = EFoldingDepth;
            if (he <= 1e-6) return 0.0;
            return SurfaceCooling * Math.Exp(-Math.Max(heightM, 0.0) / he);
        }

        /// <summary>Stull eq. 6.10: hours after sunset at which fog begins.
        ///
        ///     t_o = a^2 * M^(3/2) * (T_RL - T_d)^2 / F_H^2
        ///
        /// Returns a very large number when fog cannot form. Note how hard it
        /// is: the dew point depression is SQUARED, so dry air pushes fog past
        /// the end of the night, and so does wind. Stull: "for most cases, fog
        /// never happens because night ends first."</summary>
        public double FogOnsetHours(double residualTempC, double dewPointC)
        {
            double sec = FogOnsetSeconds(WindSpeed, residualTempC - dewPointC,
                                         HeatFlux);
            return sec >= double.MaxValue ? double.MaxValue : sec / 3600.0;
        }

        /// <summary>Stull eq. 6.11: depth of the fog layer, m, once it has
        /// formed. Zero before onset.</summary>
        public double FogDepth(double residualTempC, double dewPointC)
        {
            double t0 = FogOnsetHours(residualTempC, dewPointC);
            // Air already at its dew point is fogging from the first moment.
            if (t0 <= 0.0) return Hours > 0.0 ? EFoldingDepth : 0.0;
            return FogDepthAt(WindSpeed, Seconds, t0 * 3600.0);
        }

        /// <summary>Turn a daytime airmass into what it becomes after this
        /// much of the night has passed.
        ///
        /// The mixed layer is replaced by the stable layer, which is both the
        /// new inversion height and the new inversion strength - a nocturnal
        /// inversion IS the cap. The surface cools, which lowers the
        /// condensation level, and if the cooling reaches the dew point the
        /// condensation level is the ground.
        ///
        /// What falls out of this, with no extra rule: a daytime cumulus deck
        /// whose base is at 1,000 m finds its inversion down at 200 m, so the
        /// base is above the cap, the ascent has nothing to lift it, and
        /// CloudTop returns the base - a clear night sky.</summary>
        /// <summary>Does fog actually form tonight, by Stull eq. 6.10?</summary>
        public bool Fogs(double dayTempC, double dewPointC)
        {
            return FogOnsetHours(dayTempC, dewPointC) <= Hours;
        }

        public Sounding Apply(Sounding day)
        {
            Sounding night = day;
            double cool = SurfaceCooling;                 // negative
            night.SurfaceTemp = day.SurfaceTemp + cool;

            // DEW AND FOG ARE NOT THE SAME THING, and conflating them made the
            // model fog on almost every clear night.
            //
            // Cooling at constant pressure conserves the mixing ratio, so the
            // dew point holds steady until the air saturates. On a typical
            // clear night the surface DOES reach its dew point - that is why
            // dew is ordinary and fog is not. What happens next decides which:
            //
            //   - If the cooled layer is too shallow or too brief, the water
            //     comes out onto the ground as dew. Stull notes that this
            //     DRIES THE AIR, lowering the dew point and holding fog off.
            //   - Only when the cooling reaches deep enough for long enough
            //     does the water stay suspended, and that is fog. Eq. 6.10 is
            //     the criterion, and it is what decides here.
            if (Fogs(day.SurfaceTemp, day.SurfaceDewPoint))
            {
                // Saturated through a layer: the condensation level is the
                // ground.
                night.SurfaceDewPoint = night.SurfaceTemp;
            }
            else
            {
                // Dew, not fog. The surface may touch saturation, but the
                // water is being deposited rather than suspended, so the air
                // stays a hair short of it.
                night.SurfaceDewPoint = Math.Min(day.SurfaceDewPoint,
                                                 night.SurfaceTemp - 0.5);
            }

            night.InversionHeight = Math.Max(Depth, 10.0);
            // The stable layer IS the inversion: its strength is how much
            // colder the surface is than the residual layer above it.
            night.InversionStrength = Math.Max(-cool, 0.1);
            night.InversionThickness = Math.Max(EFoldingDepth, 5.0);

            // Nothing is driving thermals any more. What lifting remains comes
            // from the flow, not from the surface.
            night.TriggerEnergy = Math.Min(day.TriggerEnergy, 0.5);
            return night;
        }

        /// <summary>Density of air at a height, kg/m^3, for the radiative
        /// calculation. Rough, and it only has to be.</summary>
        static double DensityAt(double tC, double zM)
        {
            double p = Thermo.PressureAtHeight(Const.P0, tC, zM);
            return Thermo.AirDensity(tC, p, Thermo.SaturationVapourPressure(tC) * 0.8);
        }

        /// <summary>Liquid water path a deck would have to carry to radiate as
        /// a blackbody - about 30 g/m^2 at Wood's absorption coefficient, which
        /// is a deck of 200 m or so. Below it the cloud top cools less and the
        /// whole mechanism weakens.</summary>
        public const double BlackbodyLwp = 0.030;

        /// <summary>A NIGHT UNDER CLOUD IS NOT THE SAME NIGHT.
        ///
        /// The clear-sky Apply above collapses the boundary layer into a
        /// shallow stable layer on Stull's equations, and under a clear sky
        /// that is right: the ground is the radiating surface, it cools, and
        /// the air above it stops mixing. That is why nights are stable and why
        /// fog forms.
        ///
        /// With an optically thick deck overhead it is wrong, and wrong in the
        /// most visible way. THE GROUND IS NO LONGER THE RADIATING SURFACE -
        /// the cloud top is. The deck intercepts the ground's longwave and
        /// sends most of it back down, so the surface barely cools; and the
        /// cloud top radiates to space instead, cools hard, sinks, and keeps
        /// the whole layer stirred all night. The layer does not collapse. It
        /// DEEPENS, because nothing is damping the circulation any more and the
        /// sun is not there to cancel it.
        ///
        /// That is the difference between a night that ends in fog and a night
        /// that ends in broken cloud still overhead at dawn, and the model had
        /// only the first of them.
        ///
        /// The deck has to be thick enough to do it: the mechanism runs on the
        /// cloud's own longwave emissivity, so a thin veil cannot drive it, and
        /// Radiation.Emissivity is what decides. A broken or thin deck gets a
        /// blend between the two nights rather than a switch, because a sky
        /// four tenths covered really is part way between.</summary>
        public Sounding Apply(Sounding day, CloudProfile deck)
        {
            Sounding stable = Apply(day);

            double depth = Math.Max(deck.TopM - deck.BaseM, 0.0);
            if (depth <= 0.0) return stable;

            // The deck's own water path, from the profile the renderer uses.
            double lwp = 0.0;
            const int n = 200;
            for (int i = 0; i < n; i++)
                lwp += deck.LwcAt(deck.BaseM + depth * (i + 0.5) / n) * (depth / n);

            // How much of the mechanism this deck can actually drive: its
            // longwave emissivity, times how much of the sky it covers.
            double drive = Radiation.Emissivity(lwp) * Math.Min(Math.Max(CloudCover, 0.0), 1.0);
            if (drive <= 0.01) return stable;

            double tTop = day.EnvTempAt(deck.TopM);
            double rho = DensityAt(tTop, deck.TopM);
            double thetaK = day.SurfaceTemp + 273.15;

            // STEP the inversion through the night rather than jumping it to
            // the radiative equilibrium, and the difference is not small.
            //
            // The equilibrium is where entrainment and subsidence balance, and
            // the layer relaxes toward it over one divergence time - about four
            // days. Over one eight-hour night it moves a METRE OR SO. Setting
            // it to the equilibrium instead gave the deck a 40 m overnight
            // deepening and a 23% rise in liquid water path, which matches
            // Wood's measured amplitude almost exactly and is an artefact of
            // pretending the layer has no memory.
            //
            // So the top barely moves, and the overnight thickening of the deck
            // comes from the BASE instead: the surface cools, its condensation
            // level falls, and the cloud grows downward into the space that
            // opens up. Which is what "cloud thickness and liquid water path
            // peak in the early morning" describes.
            double zi = day.InversionHeight;
            int steps = 48;
            double dt = Math.Max(Hours, 0.0) * 3600.0 / steps;
            for (int k = 0; k < steps; k++)
                zi = Radiation.Step(zi, dt, lwp,
                                    day.FreeTropRh > 0.0 ? day.FreeTropRh : 0.30,
                                    -1.0,          // night: no sun
                                    rho, thetaK,
                                    Math.Max(day.InversionStrength, 0.5),
                                    Radiation.SubtropicalDivergence);
            if (zi <= 0.0) return stable;

            Sounding mixed = day;
            // The surface hardly cools, because the deck is sending its own
            // longwave back down. Whatever cooling the clear-sky model computed
            // is what is left over after the deck has taken its share.
            mixed.SurfaceTemp = day.SurfaceTemp
                              + (stable.SurfaceTemp - day.SurfaceTemp) * (1.0 - drive);
            mixed.SurfaceDewPoint = Math.Min(stable.SurfaceDewPoint, mixed.SurfaceTemp);
            // The layer stays mixed to the radiative equilibrium depth, under
            // the day's own subsidence lid rather than a surface inversion.
            mixed.InversionHeight = Math.Max(zi, deck.BaseM + 20.0);
            mixed.InversionStrength = day.InversionStrength;
            mixed.InversionThickness = day.InversionThickness;
            // The circulation is driven from the cloud top, so there IS still
            // energy to lift air - which is the whole point. w*^2/2 is what the
            // cloud-top cooling provides.
            double cool = Radiation.NetCooling(
                lwp, day.FreeTropRh > 0.0 ? day.FreeTropRh : 0.30, -1.0);
            double w = Radiation.ConvectiveVelocity(cool, zi, rho, thetaK);
            mixed.TriggerEnergy = Math.Max(0.5 * w * w, 0.1);

            // Blend: a broken deck is part way between the two nights.
            Sounding outp = stable;
            outp.SurfaceTemp = stable.SurfaceTemp
                             + (mixed.SurfaceTemp - stable.SurfaceTemp) * drive;
            outp.SurfaceDewPoint = Math.Min(
                stable.SurfaceDewPoint
                  + (mixed.SurfaceDewPoint - stable.SurfaceDewPoint) * drive,
                outp.SurfaceTemp);
            outp.InversionHeight = stable.InversionHeight
                + (mixed.InversionHeight - stable.InversionHeight) * drive;
            outp.InversionStrength = stable.InversionStrength
                + (mixed.InversionStrength - stable.InversionStrength) * drive;
            outp.InversionThickness = stable.InversionThickness
                + (mixed.InversionThickness - stable.InversionThickness) * drive;
            outp.TriggerEnergy = stable.TriggerEnergy
                + (mixed.TriggerEnergy - stable.TriggerEnergy) * drive;
            return outp;
        }
    }
}
