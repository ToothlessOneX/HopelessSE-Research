// Where the water in the air comes from.
//
// THIS IS THE FILE THAT CLOSES THE CYCLE. Everything else in this model takes
// the surface dew point as given - it is an INPUT, one of the two numbers an
// airmass is built from - and then derives a cloud, a rain rate and a storm
// from it. That is half a water cycle. Rain fell out of the sky and nothing
// ever put it back.
//
// WeatherField already computes the other half: evaporation from open water,
// by the bulk aerodynamic flux, measured and agreeing with the observed 4 to
// 6 mm a day over the tropical ocean. But it was COMPUTED AND REPORTED, not
// used. The test output and the bridge document both said so in the same
// words - "the evaporation is not yet fed back into the humidity" - and this
// file is that feedback.
//
// HOW A DEW POINT IS SET. It is a budget, and the budget is on WATER, not on
// humidity. Over a column in steady state
//
//     E = P + D
//
// what evaporates in equals what rains out plus what is exported. Both of the
// first two are already in this model and both were already checked against
// measurement: E is the Dalton flux in WeatherField, 4.7 mm a day over a 29 C
// sea at the wind the tropics actually have; P is WeatherField.SurfaceRain,
// which is what the plume population condenses, sheds and fails to evaporate
// on the way down.
//
// AND THE TWO RUN OPPOSITE WAYS IN THE DEW POINT, which is what makes this
// solvable with no free parameter at all. Moisten the surface air and
// evaporation FALLS, because it is driven by the air-sea humidity difference.
// Moisten it and precipitation RISES, steeply, because the condensation level
// drops and the plumes have further to grow. One curve down, one curve up, so
// they cross once, and the crossing is the dew point at which the column
// balances. Nothing is fitted; the two halves were built separately, against
// different measurements, and the root is wherever they happen to meet.
//
// WHAT CAME OUT OF IT, measured. Over a 29 C sea under a 27 C trade airmass at
// 7 m/s, evaporation falls from 14.5 to 4.0 mm a day across the dew-point
// range while precipitation climbs from nothing to 70, and they cross at a dew
// point of about 23.4 C - a near-surface relative humidity of 0.80. The
// observed tropical marine value is 75 to 80 per cent and is one of the most
// stable numbers in meteorology. It was not aimed at.
//
// AND IT FAILS HONESTLY IN THE TWO PLACES WHERE THE LOCAL BUDGET REALLY DOES
// NOT CLOSE. A deep-convective warm-pool column has P far above E at any
// reasonable humidity, and so reports no local root: correctly, because the
// ITCZ imports its water horizontally and is the one place on Earth where the
// column budget is not closed by its own surface. A non-precipitating
// stratocumulus deck has P of zero, so E exceeds the export at every dew point
// and the layer runs to saturation: also correct in direction - the observed
// near-surface humidity under marine Sc is 85 to 90 per cent, the highest
// anywhere over the ocean - and the remaining gap is horizontal export this
// model has no advection to carry. Balanced is false in both cases and the
// caller is told.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    /// <summary>Everything the surface water budget worked out, so that a
    /// console command and a test can see the terms and not just the
    /// answer.</summary>
    public struct MoistureBudget
    {
        public double DewPointC;          // what the budget settles at
        public double MixingRatio;        // kg/kg of the mixed layer
        public double NearSurfaceRh;      // 0..1, against the air temperature
        public double EvaporationMmPerDay;
        public double PrecipMmPerDay;
        public double ExportMmPerDay;     // entrainment drying at the lid
        public double ImportMmPerDay;     // what the wind brought in
        public double ResidualMmPerDay;   // E + C - P - D at the answer
        public double BuoyancyFluxKms;    // K m/s at the surface
        public double ConvectiveVelocity; // w*, m/s
        public double EntrainVelocity;    // w_e, m/s
        public double TransferVelocity;   // Ce * U, m/s
        public int Iterations;
        /// <summary>True when the root was found INSIDE the bracket, so the
        /// column really does balance locally. False means it was clamped to an
        /// end: the column is importing water (deep convection) or exporting it
        /// in a way this model has no advection to carry (stratocumulus).</summary>
        public bool Balanced;
    }

    public static class Moisture
    {
        /// <summary>Stanton number, the exchange coefficient for sensible
        /// heat. The COARE bulk flux algorithm puts it at 1.0 to 1.3e-3 over
        /// the sea with a weak wind dependence, which is the same order as the
        /// Dalton number for vapour and for the same reason: heat and vapour
        /// are carried by the same eddies. Taking them equal is the ordinary
        /// simplification and it is accurate to the width of the measurement
        /// band.</summary>
        public const double StantonNumber = WeatherField.DaltonNumber;

        /// <summary>The entrainment ratio A in
        ///
        ///     w_e * dThetaV = A * (w'thetaV')_surface
        ///
        /// 0.2 is the measured value and has been since Tennekes (1973); it
        /// says the heat flux entrained down through the top of a convective
        /// boundary layer is a fifth of the heat flux coming up through its
        /// bottom. Stull's text gives the same number. It is not a free
        /// parameter here any more than 0.2/R is in the plume.</summary>
        public const double EntrainmentRatio = 0.2;

        /// <summary>Observed near-surface relative humidity over the tropical
        /// ocean. Quoted at 75 to 80 per cent almost everywhere it is
        /// measured, and remarkably insensitive to which ocean and which
        /// season - which is exactly what a budget with a strong negative
        /// feedback should produce, and is why it is the right thing to check
        /// this file against.</summary>
        /// <summary>How close the water budget has to come to closing before
        /// the answer counts as a balance, mm/day. A tenth of a millimetre a
        /// day against a tropical evaporation of five or six is four hundred
        /// times smaller than the thing being balanced.</summary>
        public const double BalanceToleranceMmPerDay = 0.1;

        public const double ObservedMarineSurfaceRhLow = 0.75;
        public const double ObservedMarineSurfaceRhHigh = 0.80;

        /// <summary>Surface sensible heat flux as a kinematic flux, K m/s.
        /// Bulk aerodynamic, the same form as the vapour flux.</summary>
        public static double SensibleFluxK(double surfaceTempC,
                                            double airTempC,
                                            double windSpeed10m)
        {
            return StantonNumber * Math.Max(windSpeed10m, 0.0)
                   * (surfaceTempC - airTempC);
        }

        /// <summary>Surface VIRTUAL heat flux, K m/s - the buoyancy flux, and
        /// the thing that actually drives the convection.
        ///
        /// Vapour is lighter than dry air, so evaporating into a layer makes it
        /// buoyant quite apart from any warming: the virtual temperature
        /// carries a 0.61 q term and the flux of it carries 0.61 theta times
        /// the flux of q. Leaving it out would cost roughly half the convection
        /// over exactly the surface that drives the most of it.
        ///
        /// THE TWO TERMS ARE NEAR PARITY OVER A TROPICAL SEA, which is worth
        /// stating carefully because it is easy to get backwards and an earlier
        /// version of this comment did: it claimed the moisture term was the
        /// larger, and measured, at an air-sea difference of 2 K, it is not -
        /// 0.0124 against 0.0182 K m/s. At a difference of 1 K, which is nearer
        /// the tropical mean, it is the larger. Either way they are within a
        /// factor of two.
        ///
        /// And that near-parity is the surprising part, because the LATENT heat
        /// flux over the same surface is about ten times the sensible one - a
        /// Bowen ratio of 0.1, which is what is measured. The two statements are
        /// both true because buoyancy and enthalpy weight vapour completely
        /// differently: buoyancy by 0.61 theta, about 183 K, and enthalpy by
        /// Lv/cp, about 2500 K. A kilogram of vapour carries a great deal of
        /// heat and only a little lift.</summary>
        public static double BuoyancyFluxK(double surfaceTempC,
                                            double airTempC, double airRh,
                                            double windSpeed10m,
                                            double openWaterFraction,
                                            double pressureHpa = Const.P0)
        {
            double u = Math.Max(windSpeed10m, 0.0);
            double heat = SensibleFluxK(surfaceTempC, airTempC, u);
            double f = Math.Min(Math.Max(openWaterFraction, 0.0), 1.0);
            double qs = Thermo.SaturationMixingRatio(surfaceTempC, pressureHpa);
            double qAirSat = Thermo.SaturationMixingRatio(airTempC,
                                                           pressureHpa);
            double qAir = Math.Min(Math.Max(airRh, 0.0), 1.0) * qAirSat;
            double wq = f * WeatherField.DaltonNumber * u
                        * Math.Max(qs - qAir, 0.0);
            double thetaK = Math.Max(airTempC + 273.15, 1.0);
            return heat + 0.61 * thetaK * wq;
        }

        /// <summary>Deardorff's convective velocity scale, m/s.
        ///
        ///     w* = (g / theta * B * zi)^(1/3)
        ///
        /// The speed a thermal reaches when the whole depth of the layer is
        /// available to accelerate it. It is the natural velocity of a
        /// convective boundary layer and every eddy speed in one is some
        /// fraction of it: about 1 m/s over a tropical sea, 2 to 3 over a
        /// summer continent.</summary>
        public static double ConvectiveVelocity(double buoyancyFluxK,
                                                 double mixedDepthM,
                                                 double airTempC)
        {
            double b = Math.Max(buoyancyFluxK, 0.0);
            double zi = Math.Max(mixedDepthM, 1.0);
            double thetaK = Math.Max(airTempC + 273.15, 1.0);
            return Math.Pow(Const.G / thetaK * b * zi, 1.0 / 3.0);
        }

        /// <summary>Entrainment velocity at the top of the mixed layer, m/s.
        ///
        /// Measured values: 3 to 7 mm/s under a marine stratocumulus lid, and
        /// several centimetres a second over a heated continent, which is the
        /// same thing as a boundary layer that climbs one to two kilometres in
        /// an afternoon. Both fall out of the 0.2 ratio once the buoyancy flux
        /// and the inversion jump are known, and both are what this returns.
        ///
        /// A STRONG LID ENTRAINS LESS, which is the whole mechanism: the jump
        /// is in the denominator, so the warm cap of a subsidence inversion
        /// resists being eaten into and the layer stays shallow and moist. A
        /// weak cap over a hot surface is consumed quickly and the layer dries
        /// as it deepens.</summary>
        public static double EntrainmentVelocity(double buoyancyFluxK,
                                                  double inversionJumpK)
        {
            double b = Math.Max(buoyancyFluxK, 0.0);
            double dj = Math.Max(inversionJumpK, 0.1);
            return EntrainmentRatio * b / dj;
        }

        /// <summary>Water carried out of the boundary layer by entrainment,
        /// kg/(m^2 s): the entrainment velocity times the humidity jump across
        /// the lid, which is a drying because the air above is drier.
        ///
        /// WHY THERE IS NO CUMULUS EXPORT TERM HERE, which cost a day to find
        /// out and is worth recording rather than hiding. The obvious third
        /// term is the mass flux the clouds carry out through the inversion,
        /// and this model raises ninety-six plume width classes, so it looks
        /// like the one model that could compute it instead of assuming it. It
        /// cannot, and the reason is structural: a plume here has a FIXED
        /// RADIUS, so it contributes its full cross-section at every height it
        /// is alive at, and a surviving updraft ACCELERATES - the comment in
        /// Humidity.Fluxes already says so, 11 m/s at cloud base to 30 aloft.
        /// Measured, the population's total mass flux at the trade inversion is
        /// 1.2 to 2.4 TIMES its value at cloud base, rather than the observed
        /// quarter to a third. A real cumulus ensemble's mass flux falls with
        /// height because individual clouds narrow as they decelerate, and
        /// nothing in a fixed-radius plume can narrow.
        ///
        /// Normalising it by the cloud cover does not rescue it either: the
        /// cover is the PROJECTED area of cloud, while the plumes are all
        /// cores, and the observed core fraction at cloud base is about a sixth
        /// of the projected cover because a cumulus flares towards its top. A
        /// cylinder cannot flare. Attempting it gave an export velocity of
        /// 0.73 m/s where the observed trade value is a few millimetres a
        /// second, which swamped every other term, collapsed the dew point to
        /// 4.8 C over a 29 C sea and put the near-surface humidity at 23 per
        /// cent.
        ///
        /// So the export this file carries is entrainment only, and the
        /// convective export appears where this model CAN compute it: in P, as
        /// the water the plumes actually precipitate out of the column.</summary>
        public static double EntrainmentDrying(Sounding s, double airRh,
                                                double surfaceTempC,
                                                double windSpeed10m,
                                                double openWaterFraction)
        {
            double p = s.SurfacePressure > 0.0 ? s.SurfacePressure : Const.P0;
            double buoy = BuoyancyFluxK(surfaceTempC, s.SurfaceTemp, airRh,
                                         windSpeed10m, openWaterFraction, p);
            double we = EntrainmentVelocity(buoy, s.InversionStrength);
            double zTop = s.InversionHeight + Math.Max(s.InversionThickness,
                                                        1.0);
            double pTop = Thermo.PressureAtHeight(p,
                              s.EnvTempAt(0.5 * zTop), zTop);
            double qFree = s.EnvMixingRatioAt(zTop, pTop);
            double q = s.SurfaceMixingRatio;
            double tK = Math.Max(s.SurfaceTemp + 273.15, 1.0);
            double rho = 100.0 * p / (Const.Rd * tK);
            return Math.Max(rho * we * (q - qFree), 0.0);
        }

        /// <summary>Evaporation available from unsaturated LAND, kg/(m^2 s).
        ///
        /// Land does not evaporate at the rate the air could take it away; it
        /// evaporates at the rate water is there to be evaporated. So the flux
        /// is the smaller of two things:
        ///
        ///   - DEMAND, the same bulk aerodynamic flux as open water would give
        ///     at the ground temperature;
        ///   - SUPPLY, the rain that soaked in rather than running off, which
        ///     is exactly what WeatherField.RunoffFraction already decides.
        ///
        /// That is Budyko's framing, and it is why deserts stay dry downwind of
        /// rain. IT ALSO CLOSES A SECOND LOOP: rain, infiltration,
        /// evaporation, humidity, rain. The runoff term that Hydro wanted for
        /// its rivers turns out to be the same term the sky needs for its next
        /// cloud, which is not a coincidence - the water that did not run off
        /// is the water that went back up.
        ///
        /// THE SUPPLY IS INSTANTANEOUS, AND SOIL IS NOT. This takes the rain
        /// falling NOW as the water available now, so ground that stopped
        /// raining an hour ago evaporates nothing, and a wet continent does not
        /// behave like an ocean for a day or two after a storm the way a real
        /// one does. That is right for a column in long-run balance and wrong
        /// for the hours after a downpour. Fixing it needs a soil-moisture
        /// store with a memory, and the plugin on the other end of the bridge
        /// is a column water model - so when Hydro reports what the ground is
        /// holding rather than only where the open water is, this term should
        /// read that instead of the rain rate.
        ///
        /// Measured, the crossover on ordinary loam under a 34 C surface at
        /// 4 m/s is below half a millimetre an hour: 0.3 mm/h of rain supplies
        /// 7.0 mm/day against a demand of 10.2, and 1 mm/h already supplies
        /// 22 and is demand-limited. So this term only bites in genuinely dry
        /// country, which is where it matters.</summary>
        public static double LandEvaporation(double groundTempC,
                                              double airTempC, double airRh,
                                              double windSpeed10m,
                                              double rainMmPerHour,
                                              double pressureHpa = Const.P0)
        {
            double demand = WeatherField.OpenWaterEvaporation(groundTempC,
                airTempC, airRh, windSpeed10m, pressureHpa);
            double r = Math.Max(rainMmPerHour, 0.0);
            double infiltrated = r * (1.0 - WeatherField.RunoffFraction(r));
            // mm/h of depth is kg/(m^2 h) of mass, water being 1000 kg/m^3.
            double supply = infiltrated / 3600.0;
            return Math.Min(demand, supply);
        }

        /// <summary>Water imported into the column by the wind, kg/(m^2 s).
        ///
        /// THE TERM WITHOUT WHICH THE ITCZ CANNOT EXIST. A column over the
        /// warm pool rains far more than it evaporates - that is what a rain
        /// belt IS - and the difference arrives horizontally. Measured against
        /// the local surface alone, a deep-convective column simply does not
        /// balance, and the first version of this file reported exactly that:
        /// it solved the warm pool at a dew point of 19.9 C where the observed
        /// value is about 25, because the only way to stop the rain was to dry
        /// the air until the plumes could not grow.
        ///
        ///     C = -rho * q * div(V) * depth
        ///
        /// the convergence of the wind acting on the water the moist layer
        /// holds. div(V) comes from the wind field this model already derives,
        /// Wind.Divergence, which is why this is a term and not a knob: the
        /// same jet and the same wave spectrum that put the cyclone belt where
        /// it is put the convergence where it is.
        ///
        /// Q IS THE UPSTREAM VALUE, NOT THE LOCAL ONE, and that is deliberate.
        /// The air arriving has the humidity of where it came from, so the
        /// import is set by the circulation and the upstream airmass, both
        /// outside this column. Making it proportional to the LOCAL dew point
        /// instead would be a positive feedback larger than the evaporative
        /// one - moister air importing more water still - which is a real
        /// instability (it is how a disturbance intensifies) but is not
        /// something a steady-state column solve can be asked to sit at.
        ///
        /// The horizontal advection of a humidity GRADIENT, -V . grad q, is
        /// left out: this model has no per-point humidity map to take a
        /// gradient of. So the import here is the convergence part only, which
        /// is the larger part in the tropics and the smaller part in a
        /// midlatitude warm conveyor.</summary>
        public static double MoistureConvergence(double upstreamQ,
                                                  double divergencePerS,
                                                  double moistDepthM,
                                                  double airTempC,
                                                  double pressureHpa
                                                      = Const.P0)
        {
            double tK = Math.Max(airTempC + 273.15, 1.0);
            double rho = 100.0 * pressureHpa / (Const.Rd * tK);
            return -rho * Math.Max(upstreamQ, 0.0) * divergencePerS
                   * Math.Max(moistDepthM, 0.0);
        }

        /// <summary>Time for the surface to replace the water the boundary
        /// layer holds, seconds.
        ///
        ///     tau_q = rho * q * zi / E
        ///
        /// The column holds rho*q*zi kilograms of vapour per square metre and
        /// gains E of them a second, so this is how long it takes the surface
        /// to have its say. Over a tropical ocean it is about a week.</summary>
        public static double MixingTime(double q, double mixedDepthM,
                                         double evapKgPerM2S,
                                         double airTempC,
                                         double pressureHpa = Const.P0)
        {
            double e = Math.Max(evapKgPerM2S, 1e-12);
            double tK = Math.Max(airTempC + 273.15, 1.0);
            double rho = 100.0 * pressureHpa / (Const.Rd * tK);
            return rho * Math.Max(q, 0.0) * Math.Max(mixedDepthM, 0.0) / e;
        }

        /// <summary>Time for the wind to carry air across one climate zone,
        /// seconds. A zone is thirty degrees of latitude - the width of a
        /// circulation cell, which is what sets the spacing of the belts - so
        /// its extent is the planet's radius times pi/6.</summary>
        public static double TransitTime(double planetRadiusM,
                                          double windSpeed)
        {
            double u = Math.Max(windSpeed, 1e-6);
            return Math.Max(planetRadiusM, 0.0) * (Math.PI / 6.0) / u;
        }

        /// <summary>HOW LOCAL A PLANET'S HUMIDITY CAN BE: the transit time over
        /// the mixing time. Dimensionless.
        ///
        /// This is the number that decides whether asking for the humidity AT A
        /// POINT is a meaningful question, and it is the honest answer to a gap
        /// this project listed twice as a limitation - "one airmass for the
        /// whole planet".
        ///
        /// Near one, air spends about as long crossing a climate zone as the
        /// surface needs to set its humidity, so each zone ends up with its own
        /// humidity and a point has a local answer. EARTH IS NEAR ONE: a climate
        /// zone is 3,340 km, the trades cross it in five and a half days, and
        /// the mixing time is about seven - a ratio of 0.8. That is not a
        /// coincidence of this calculation, it is why Earth HAS distinct
        /// climate zones to name.
        ///
        /// Far below one, air crosses the whole planet long before the surface
        /// can make any difference to it, so the atmosphere is horizontally well
        /// mixed and there is ONE humidity. A 60 km Space Engineers planet is
        /// far below one - a zone is 31 km and the air crosses it in about an
        /// hour against a mixing time of a week - so a single global airmass is
        /// not a limitation of this model. It is what a planet that size has.
        ///
        /// WHICH ALSO SETTLES WHAT TO DO WITH THE IMPORT TERM. The moisture
        /// flux convergence of this model's own wind field, evaluated per
        /// point, is enormous on a small planet - the gradients go as U/L and L
        /// is a hundred times smaller than Earth's. Applying it per point would
        /// be asserting a local water balance on a planet that cannot have one.
        /// So the import stays a parameter the caller supplies, for the global
        /// budget or for a planet large enough to mean it, and defaults to
        /// zero.</summary>
        public static double LocalityNumber(double q, double mixedDepthM,
                                             double evapKgPerM2S,
                                             double airTempC,
                                             double planetRadiusM,
                                             double windSpeed,
                                             double pressureHpa = Const.P0)
        {
            double tq = MixingTime(q, mixedDepthM, evapKgPerM2S, airTempC,
                                    pressureHpa);
            if (tq <= 0.0) return double.PositiveInfinity;
            return TransitTime(planetRadiusM, windSpeed) / tq;
        }

        /// <summary>Earth's value, for the comparison that gives the number its
        /// meaning. Measured from the quantities above with a tropical ocean
        /// under it, not looked up.</summary>
        public const double EarthRadiusM = 6.371e6;

        /// <summary>A mixing ratio as a dew point, C. The inverse of
        /// Sounding.SurfaceMixingRatio, so that what this file solves for can
        /// be put back into the field the rest of the model reads.</summary>
        public static double DewPointFromMixingRatio(double q, double pHpa)
        {
            if (q <= 0.0) return -90.0;
            double e = q * pHpa / (Const.Eps + q);
            return Thermo.DewPointFromVapourPressure(e);
        }

        /// <summary>E - P - D for a column at one dew point, kg/(m^2 s).
        ///
        /// Positive means the column is gaining water and the dew point must
        /// rise; negative means it is losing it. The root is the answer.
        ///
        /// The import is a GIVEN, computed once by the caller from the wind
        /// field, so that the residual stays monotone - see
        /// MoistureConvergence for why it must not be a function of the dew
        /// point being solved for.
        ///
        /// It is MONOTONE DECREASING in the dew point, which is the whole
        /// reason this can be solved by bisection with no initial guess and no
        /// relaxation: E falls as the air moistens because the air-sea
        /// difference shrinks, P rises as the air moistens because the
        /// condensation level drops, and D rises too because the jump across
        /// the lid grows. All three terms push the same way.</summary>
        public static double ColumnResidual(Sounding s, double dewC,
            double surfaceTempC, double openWaterFraction,
            double windSpeed10m, double coverFraction, bool maritime,
            double stormRadiusM, double importKgPerM2S, out double evap,
            out double precip, out double export)
        {
            s.SurfaceDewPoint = dewC;
            double p = s.SurfacePressure > 0.0 ? s.SurfacePressure : Const.P0;
            double f = Math.Min(Math.Max(openWaterFraction, 0.0), 1.0);
            double qSatAir = Thermo.SaturationMixingRatio(s.SurfaceTemp, p);
            double rh = qSatAir > 0.0
                ? Math.Min(s.SurfaceMixingRatio / qSatAir, 1.0) : 1.0;

            double rainMmPerHour = WeatherField.SurfaceRain(s, coverFraction,
                                       maritime, stormRadiusM);
            evap = f * WeatherField.OpenWaterEvaporation(surfaceTempC,
                       s.SurfaceTemp, rh, windSpeed10m, p);
            if (f < 1.0)
                evap += (1.0 - f) * LandEvaporation(surfaceTempC, s.SurfaceTemp,
                            rh, windSpeed10m, rainMmPerHour, p);
            // mm/h of depth is kg/(m^2 h) of mass exactly.
            precip = rainMmPerHour / 3600.0;
            export = EntrainmentDrying(s, rh, surfaceTempC, windSpeed10m, f);
            return evap + importKgPerM2S - precip - export;
        }

        /// <summary>THE CLOSURE. Replace the sounding's dew point with the one
        /// its own surface, its own clouds and its own lid imply.
        ///
        /// Bisection, because the residual is monotone and bisection on a
        /// monotone function cannot fail, oscillate or need relaxing - which is
        /// worth having after the previous two attempts at this did all three.
        /// The bracket runs from the dew point of the air above the inversion,
        /// which is the driest the surface could plausibly be, up to saturation
        /// at the air temperature, which is the moistest it can physically be.
        ///
        /// THE SOUNDING IS MODIFIED IN PLACE and the budget is returned, so a
        /// caller gets both the airmass to raise clouds in and the terms to
        /// print.</summary>
        public static MoistureBudget Close(ref Sounding s, double surfaceTempC,
            double openWaterFraction, double windSpeed10m,
            double coverFraction, bool maritime,
            double stormRadiusM = 1500.0, double importKgPerM2S = 0.0,
            int steps = 22)
        {
            var b = new MoistureBudget();
            double p = s.SurfacePressure > 0.0 ? s.SurfacePressure : Const.P0;
            double hi = s.SurfaceTemp;
            double zTop = s.InversionHeight + Math.Max(s.InversionThickness,
                                                        1.0);
            double pTop = Thermo.PressureAtHeight(p, s.EnvTempAt(0.5 * zTop),
                                                   zTop);
            double lo = Math.Min(DewPointFromMixingRatio(
                                     s.EnvMixingRatioAt(zTop, pTop), p),
                                 hi - 0.5);
            double e, pr, ex;
            double fLo = ColumnResidual(s, lo, surfaceTempC,
                             openWaterFraction, windSpeed10m, coverFraction,
                             maritime, stormRadiusM, importKgPerM2S,
                             out e, out pr, out ex);
            double fHi = ColumnResidual(s, hi, surfaceTempC,
                             openWaterFraction, windSpeed10m, coverFraction,
                             maritime, stormRadiusM, importKgPerM2S,
                             out e, out pr, out ex);
            double dew;
            if (fLo <= 0.0) { dew = lo; b.Balanced = false; }
            else if (fHi >= 0.0) { dew = hi; b.Balanced = false; }
            else
            {
                double a = lo, c = hi;
                for (int i = 0; i < steps; i++)
                {
                    b.Iterations = i + 1;
                    double m = 0.5 * (a + c);
                    double fm = ColumnResidual(s, m, surfaceTempC,
                                    openWaterFraction, windSpeed10m,
                                    coverFraction, maritime, stormRadiusM,
                                    importKgPerM2S, out e, out pr, out ex);
                    if (fm > 0.0) a = m; else c = m;
                }
                dew = 0.5 * (a + c);
                b.Balanced = true;
            }

            s.SurfaceDewPoint = dew;
            double res = ColumnResidual(s, dew, surfaceTempC,
                             openWaterFraction, windSpeed10m, coverFraction,
                             maritime, stormRadiusM, importKgPerM2S,
                             out e, out pr, out ex);
            double qSatAir = Thermo.SaturationMixingRatio(s.SurfaceTemp, p);
            b.DewPointC = dew;
            b.MixingRatio = s.SurfaceMixingRatio;
            b.NearSurfaceRh = qSatAir > 0.0
                ? Math.Min(b.MixingRatio / qSatAir, 1.0) : 1.0;
            b.EvaporationMmPerDay = WeatherField.EvaporationMmPerDay(e);
            b.PrecipMmPerDay = WeatherField.EvaporationMmPerDay(pr);
            b.ExportMmPerDay = WeatherField.EvaporationMmPerDay(ex);
            b.ResidualMmPerDay = WeatherField.EvaporationMmPerDay(res);
            b.ImportMmPerDay =
                WeatherField.EvaporationMmPerDay(importKgPerM2S);
            // A ROOT IS NOT A BALANCE IF THE RESIDUAL JUMPED OVER ZERO. The
            // rain rate is not continuous in the dew point - a storm either
            // has a cold pool to spread its rain over or it has not, and
            // WeatherField.SurfaceRain switches branch when it starts to -
            // so bisection can converge on a STEP rather than a crossing.
            // Measured, a continental sounding lands on exactly that: the
            // bracket closes to a hundredth of a degree and the residual is
            // still 2.8 mm/day. That is a regime boundary and saying it
            // balanced there would be false.
            if (Math.Abs(b.ResidualMmPerDay) > BalanceToleranceMmPerDay)
                b.Balanced = false;
            double rhNow = b.NearSurfaceRh;
            b.BuoyancyFluxKms = BuoyancyFluxK(surfaceTempC, s.SurfaceTemp,
                                    rhNow, windSpeed10m, openWaterFraction, p);
            double lcl = Parcel.CloudBase(s);
            double mixed = Math.Max(Math.Min(lcl > 1.0 ? lcl
                                             : s.InversionHeight,
                                             s.InversionHeight), 50.0);
            b.ConvectiveVelocity = ConvectiveVelocity(b.BuoyancyFluxKms, mixed,
                                                       s.SurfaceTemp);
            b.EntrainVelocity = EntrainmentVelocity(b.BuoyancyFluxKms,
                                                     s.InversionStrength);
            b.TransferVelocity = Math.Min(Math.Max(openWaterFraction, 0.0), 1.0)
                                 * WeatherField.DaltonNumber
                                 * Math.Max(windSpeed10m, 0.0);
            return b;
        }
    }
}
