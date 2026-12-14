// The day, and the year: the airmass as a function of where you are and when.
//
// WHY THIS FILE EXISTS. Everything else in this model derives a cloud, a rain
// rate, a storm and a lightning flash rate from an AIRMASS - a surface
// temperature, a dew point, a lid, a trigger. And in the game that airmass was
// Sounding.Standard(22, 14): one mild continental afternoon, at every latitude,
// forever. Not because the physics could not make anything else, but because
// nothing ever handed it a different day. Layers.SetAirmass existed, did the
// right thing, and was called from nowhere.
//
// WHAT THE GAME ACTUALLY PROVIDES, checked rather than assumed:
//
//     MySector.DirectionToSunNormalized          the sun, and it rotates
//     MyVisualScriptLogicProvider
//         .SunRotationGetDayLength()             how long a day is
//         .SunRotationGetCurrentTime()           where in it we are
//     MySession.Static.ElapsedGameTime           total elapsed
//     MyGamePruningStructure.GetClosestPlanet()   which planet, and where
//
// So time of day is real and available. What a Space Engineers planet does NOT
// have is a year: the sun rotates about a fixed axis, so the subsolar latitude
// never moves and there are no seasons at all. That part is an addition rather
// than a reading, and it is marked as one.
//
// THE CHAIN, and every link is either standard or already in this model:
//
//   sun elevation -> insolation -> surface temperature (lagged)
//     -> buoyancy flux (Moisture, already) -> boundary-layer growth
//     -> trigger energy from w* (Moisture, already) -> the airmass
//
// and at night it hands over to Nocturnal, which was already written and
// already wired.
using System;

namespace HopelessVolumetrics
{
    public static class DayCycle
    {
        /// <summary>Solar constant, W/m^2. Earth's measured value; a different
        /// star or orbit is a different number and it is an input.</summary>
        public const double SolarConstant = 1361.0;

        /// <summary>Clear-sky transmittance of the direct beam at the zenith.
        /// Measured: about 1000 W/m^2 arrives at sea level with the sun
        /// overhead against 1361 at the top of the atmosphere, so 0.70 to 0.75.
        /// The exponent below is the Meinel form and this is its zenith
        /// value.</summary>
        public const double ZenithTransmittance = 0.7;

        /// <summary>Observed diurnal temperature range over DRY LAND, K. Ten
        /// to fifteen over a continent, and this is the middle. It is a
        /// property of the surface - how fast heat soaks into it - not of the
        /// atmosphere.</summary>
        public const double LandDiurnalRangeK = 12.0;

        /// <summary>And over OPEN WATER, K. Measured sea-surface diurnal ranges
        /// are a few tenths of a kelvin: water mixes, so the heat is spread
        /// through metres of it instead of centimetres, and the thermal
        /// admittance is some thirty times a soil's. This single contrast is
        /// most of why continents have weather and oceans have climate.
        /// </summary>
        public const double WaterDiurnalRangeK = 0.4;

        /// <summary>Phase lag of the surface temperature behind the sun, as a
        /// fraction of the day.
        ///
        /// NOT FITTED - it is the classical result. Force a semi-infinite solid
        /// with a sinusoid and its surface temperature lags by pi/4 of the
        /// cycle, which on a twenty-four hour day is three hours. The observed
        /// daily maximum is at two to three in the afternoon rather than at
        /// local noon, and that is this number.</summary>
        public const double TemperatureLagFraction = 0.125;   // pi/4 of 2*pi

        /// <summary>Tennekes' correction to pure encroachment. A convective
        /// layer does not only warm into the air above, it entrains some of it
        /// downward too, which deepens it by a further factor of (1 + 2A) with
        /// A the 0.2 entrainment ratio Moisture already uses. The same 0.2,
        /// because it is the same process.</summary>
        public const double EncroachmentFactor = 1.0 + 2.0 * Moisture.EntrainmentRatio;

        /// <summary>Optical air mass along the solar beam, relative to the
        /// zenith path.
        ///
        /// 1/sin(elevation) for a flat atmosphere, which diverges at the
        /// horizon. Kasten and Young's fit does not, and is the standard:
        /// their denominator keeps the air mass finite at about 38 at the
        /// horizon, which is what is measured.</summary>
        public static double AirMass(double sinElevation)
        {
            double s = Math.Min(Math.Max(sinElevation, -1.0), 1.0);
            double elevDeg = Math.Asin(s) * 180.0 / Math.PI;
            if (elevDeg <= -5.0) return double.PositiveInfinity;
            double denom = s + 0.50572
                           * Math.Pow(Math.Max(elevDeg + 6.07995, 1e-6), -1.6364);
            return denom > 1e-9 ? 1.0 / denom : double.PositiveInfinity;
        }

        /// <summary>Direct-beam clear-sky transmittance at this sun elevation.
        /// 0.7 raised to the air mass to the 0.678, the Meinel form, which is
        /// why a low sun is so much dimmer than its elevation alone
        /// suggests.</summary>
        public static double BeamTransmittance(double sinElevation)
        {
            double m = AirMass(sinElevation);
            if (double.IsInfinity(m)) return 0.0;
            return Math.Pow(ZenithTransmittance, Math.Pow(m, 0.678));
        }

        /// <summary>Insolation on a horizontal surface, W/m^2 - the energy that
        /// actually drives the day. Zero with the sun below the horizon, so
        /// this is the switch between the day side of the cycle and the
        /// night.</summary>
        public static double Insolation(double sinElevation,
                                         double cloudFactor = 1.0,
                                         double solarConstant = SolarConstant)
        {
            if (sinElevation <= 0.0) return 0.0;
            return solarConstant * sinElevation * BeamTransmittance(sinElevation)
                   * Math.Min(Math.Max(cloudFactor, 0.0), 1.0);
        }

        /// <summary>Diurnal temperature range at a point, K: the land value
        /// where there is no water and the water value where it is all sea.
        /// Hydro is what says which.</summary>
        public static double DiurnalRangeK(double openWaterFraction)
        {
            double f = Math.Min(Math.Max(openWaterFraction, 0.0), 1.0);
            return LandDiurnalRangeK + (WaterDiurnalRangeK - LandDiurnalRangeK) * f;
        }

        /// <summary>Surface temperature at a time of day, C.
        ///
        /// A sinusoid about the daily mean, of the measured range, LAGGED by an
        /// eighth of a day. dayFraction is 0 at midnight and 0.5 at local noon,
        /// which is what the game's own clock gives.
        ///
        /// The lag is the whole reason the hottest part of a day is not the
        /// sunniest, and getting it from the heat equation rather than from
        /// taste is what makes the afternoon storm happen at the right
        /// time.</summary>
        public static double SurfaceTempC(double meanTempC, double rangeK,
                                           double dayFraction)
        {
            double f = dayFraction - Math.Floor(dayFraction);
            double phase = 2.0 * Math.PI * (f - 0.5 - TemperatureLagFraction);
            return meanTempC + 0.5 * rangeK * Math.Cos(phase);
        }

        /// <summary>Potential-temperature gradient of the air a growing
        /// boundary layer has to eat into, K/m.
        ///
        /// A layer deepens by warming until it matches the air above, so what
        /// resists it is the POTENTIAL temperature gradient, not the actual
        /// one: the dry adiabat minus the environmental lapse rate. A neutral
        /// environment resists nothing and the layer runs away; a strong
        /// inversion stops it dead. This is the single number that decides
        /// whether an afternoon gets 500 m of boundary layer or 3 km.</summary>
        public static double PotentialGradient(double envLapseKPerM)
        {
            return Math.Max(Const.DryLapse - envLapseKPerM, 1e-5);
        }

        /// <summary>Depth of the convective boundary layer after a given
        /// cumulative surface buoyancy flux, m.
        ///
        ///     zi = sqrt(2 (1 + 2A) * integral(B dt) / gamma)
        ///
        /// Encroachment with Tennekes' entrainment correction: everything the
        /// surface has put in has to have gone into warming a layer of depth zi
        /// against the gradient above it, and the arithmetic of that triangle
        /// is the square root.
        ///
        /// MEASURED, with nothing fitted: a continental morning at a mean
        /// buoyancy flux of 0.1 K m/s over six hours, under a 6.5 K/km
        /// environment, gives 1,354 m. Observed continental afternoon boundary
        /// layers are one to two kilometres deep.</summary>
        public static double EncroachmentDepth(double cumulativeFluxKms,
                                                double potentialGradientKPerM)
        {
            double c = Math.Max(cumulativeFluxKms, 0.0);
            double g = Math.Max(potentialGradientKPerM, 1e-6);
            return Math.Sqrt(2.0 * EncroachmentFactor * c / g);
        }

        /// <summary>Net longwave loss from the ground on a CLEAR night or day,
        /// W/m^2. The ground radiates to a cold sky and gets less back; the
        /// measured clear-sky net loss is 70 to 100 over land, and cloud cuts
        /// it sharply because a cloud base radiates back at nearly the ground's
        /// own temperature. Nocturnal.OvercastFluxFraction already carries that
        /// same mechanism for the night side.</summary>
        public const double ClearSkyNetLongwave = 85.0;

        /// <summary>Share of the net radiation that goes into the GROUND
        /// rather than into the air. Measured at about a tenth over vegetated
        /// land and more over bare rock; it is the term that makes the
        /// afternoon lag the sun and the one the surface itself stores.
        /// </summary>
        public const double GroundHeatFraction = 0.1;

        /// <summary>Bowen ratio - sensible heat flux over latent - for dry
        /// land and for open water.
        ///
        /// Over water it is about a tenth, and that is not taken from a table:
        /// test/Moist.cs MEASURES 0.108 from this model's own bulk fluxes over
        /// a tropical sea. Over dry land it runs 2 to 5, because there is
        /// little water to evaporate and almost all the energy has to leave as
        /// heat. Those two numbers are why a desert afternoon boils and an
        /// ocean afternoon does not.</summary>
        public const double LandBowenRatio = 3.0;
        public const double WaterBowenRatio = 0.1;

        /// <summary>Sensible heat flux into the air, W/m^2, from the surface
        /// energy balance.
        ///
        /// THE LINK THAT WAS MISSING, and the first attempt at this file did
        /// not have it: it took a surface-air temperature difference as given
        /// and fed that to the bulk formula, so the heat flux came out at
        /// 0.016 K m/s at five in the morning and 0.016 at noon - constant,
        /// including in the dark. The temperature difference is an OUTPUT of
        /// the energy balance, not an input to it.
        ///
        ///     Rnet      = (1 - albedo) * S - net longwave
        ///     available = Rnet * (1 - ground share)
        ///     H         = available * Bowen / (1 + Bowen)
        ///
        /// Every term is measured: the longwave loss, the ground share, and the
        /// two Bowen ratios. Night gives a NEGATIVE Rnet, which is correct -
        /// the ground loses heat and the layer goes stable, which is where
        /// Nocturnal takes over.</summary>
        /// <summary>Net radiation at the surface, W/m^2: what is absorbed of
        /// the sun, less what the ground radiates away.
        ///
        /// This was written inside SensibleFlux, which was the only thing that
        /// needed it. The snowpack needs exactly the same number - its melt is
        /// an energy balance, and the energy is this - so it is one function
        /// now rather than the same three lines in two places. Cloud cuts the
        /// longwave loss, which is why a cloudy night does not frost, and it
        /// is the same OvercastFluxFraction the night model uses.
        ///
        /// Night gives a NEGATIVE answer, which is correct and is what lets a
        /// pack take on cold content after dark.</summary>
        public static double NetRadiation(double insolation, double albedo,
                                           double cloudCover)
        {
            double a = Math.Min(Math.Max(albedo, 0.0), 1.0);
            double cc = Math.Min(Math.Max(cloudCover, 0.0), 1.0);
            double lw = ClearSkyNetLongwave
                        * (1.0 - cc * (1.0 - Nocturnal.OvercastFluxFraction));
            return (1.0 - a) * Math.Max(insolation, 0.0) - lw;
        }

        public static double SensibleFlux(double insolation,
                                           double albedo,
                                           double openWaterFraction,
                                           double cloudCover = 0.0)
        {
            double a = Math.Min(Math.Max(albedo, 0.0), 1.0);
            double f = Math.Min(Math.Max(openWaterFraction, 0.0), 1.0);
            double cc = Math.Min(Math.Max(cloudCover, 0.0), 1.0);
            // Cloud cuts the longwave loss, which is why a cloudy night does
            // not frost. The same OvercastFluxFraction the night model uses - one constant for
            // one mechanism, rather than two numbers for the same physics.
            double rnet = NetRadiation(insolation, a, cc);
            double avail = rnet * (1.0 - GroundHeatFraction);
            double bowen = LandBowenRatio
                           + (WaterBowenRatio - LandBowenRatio) * f;
            return avail * bowen / (1.0 + bowen);
        }

        /// <summary>That flux as a KINEMATIC buoyancy flux, K m/s, which is
        /// what the entrainment and the convective velocity scale want.
        /// Dividing by rho and the specific heat is all it is.</summary>
        public static double BuoyancyFluxK(double sensibleWPerM2,
                                            double airTempC,
                                            double pressureHpa = Const.P0)
        {
            double tK = Math.Max(airTempC + 273.15, 1.0);
            double rho = 100.0 * pressureHpa / (Const.Rd * tK);
            return sensibleWPerM2 / Math.Max(rho * Const.Cpd, 1e-9);
        }

        /// <summary>Thermal kinetic energy available to trigger convection,
        /// J/kg.
        ///
        /// Half of w* squared, because that is what the kinetic energy of a
        /// thermal moving at the convective velocity scale IS. The plume model
        /// takes TriggerEnergy and distributes it over the lifting layer, so
        /// this is the quantity it wants. An airmass afternoon gives a few
        /// J/kg; Stull's table of what it takes to break a cap puts a gust
        /// front at twenty to sixty, which is a different and stronger
        /// mechanism than a thermal and belongs to storms rather than to the
        /// day.</summary>
        public static double TriggerFromConvection(double wStar)
        {
            double w = Math.Max(wStar, 0.0);
            return 0.5 * w * w;
        }


        /// <summary>Cumulative surface buoyancy flux from sunrise to a time of
        /// day, K m.
        ///
        /// Integrated over the KNOWN solar curve rather than accumulated frame
        /// by frame, which matters for a game: join a world at four in the
        /// afternoon and the boundary layer should be the one four in the
        /// afternoon deserves, not one starting from nothing. The integral of a
        /// curve you can write down needs no history.</summary>
        public static double CumulativeSinceSunrise(double latDeg,
            double declDeg, double dayFraction, double meanTempC,
            double rangeK, double albedo, double openWaterFraction,
            double cloudCover, int steps = 96)
        {
            double cum = 0.0;
            double dt = 86400.0 / steps;
            for (int i = 0; i < steps; i++)
            {
                double f = (i + 0.5) / steps;
                if (f > dayFraction) break;
                double s = SinElevation(latDeg, declDeg, f);
                double ins = Insolation(s, 1.0 - 0.6 * cloudCover);
                double t = SurfaceTempC(meanTempC, rangeK, f);
                double h = SensibleFlux(ins, albedo, openWaterFraction,
                                         cloudCover);
                double b = BuoyancyFluxK(h, t);
                // A NEGATIVE FLUX WIPES THE SLATE rather than subtracting.
                // The nocturnal stable layer is not a shallower convective
                // layer, it is a different thing, and Nocturnal models it; the
                // convective layer genuinely starts again at sunrise.
                if (b > 0.0) cum += b * dt; else cum = 0.0;
            }
            return cum;
        }

        /// <summary>Dew-point depression - how far the dew point sits below
        /// the air temperature, K - for dry land and for open water.
        ///
        /// MEASURED, AND IT REPLACED AN ARBITRARY EIGHT. The first version of
        /// Airmass set the dew point at the temperature less eight degrees
        /// everywhere, and over the sea that is simply wrong: it put the
        /// condensation level at 1,000 m under a 604 m marine inversion, so the
        /// model produced NO CLOUD over an ocean - which is the one surface
        /// that is reliably cloudy. The test caught it by asking whether a
        /// marine airmass and a continental one make different clouds and
        /// finding that neither made any.
        ///
        /// Over the open ocean the near-surface relative humidity is 75 to 85
        /// per cent, which is a depression of two to four degrees. Over a humid
        /// continent it is eight to twelve, and over a desert twenty or more.
        /// The same open-water fraction that sets the diurnal range and the
        /// Bowen ratio sets this, because it is the same fact about the surface.
        ///
        /// It is a FIRST GUESS either way. Moisture.Close replaces it with the
        /// value the column's own water budget implies as soon as anything
        /// knows the surface temperature - and then the eight, or the three, is
        /// gone.</summary>
        public const double LandDepressionK = 12.0;
        public const double WaterDepressionK = 3.0;

        /// <summary>Daytime lid strength, K. Over water a subsidence inversion
        /// is strong and sharp; over a heated continent the cap is weaker
        /// because the growing layer has been eating into it all day. Observed
        /// jumps run from a few K to about fifteen.</summary>
        public const double MarineLidK = 8.0;
        public const double ContinentalLidK = 4.0;

        /// <summary>THE AIRMASS FOR A PLACE AND A TIME.
        ///
        /// This is the function that was missing - not the physics, which was
        /// all here, but the one call that turns a latitude and a clock into
        /// the Sounding everything else in the model consumes. It lives in src/
        /// rather than in the plugin so the test suite can check the whole
        /// chain with no game assemblies at all; the plugin's job is only to
        /// read the sun and the planet and pass them in.
        ///
        /// The dew point set here is a first guess from the surface type - see
        /// LandDepressionK. Moisture.Close replaces it with the value the
        /// column's own water budget implies as soon as anything knows what is
        /// under the point.</summary>
        public static Sounding Airmass(double latDeg, double lonRad,
            double dayFraction, double declDeg, double meanTempC,
            double openWaterFraction, double cloudCover,
            double envLapse = 0.0065)
        {
            double water = Math.Min(Math.Max(openWaterFraction, 0.0), 1.0);
            double range = DiurnalRangeK(water);
            double tsfc = SurfaceTempC(meanTempC, range, dayFraction);
            double albedo = water > 0.5 ? 0.06 : 0.20;
            double sinEl = SinElevation(latDeg, declDeg, dayFraction);
            double ins = Insolation(sinEl, 1.0 - 0.6 * cloudCover);
            double h = SensibleFlux(ins, albedo, water, cloudCover);
            double b = BuoyancyFluxK(h, tsfc);
            double cum = CumulativeSinceSunrise(latDeg, declDeg, dayFraction,
                             meanTempC, range, albedo, water, cloudCover);
            double zi = Math.Max(EncroachmentDepth(cum,
                                     PotentialGradient(envLapse)), 60.0);
            double wstar = ConvectiveVelocityFor(b, zi, tsfc);
            double trigger = Math.Max(TriggerFromConvection(wstar), 0.1);
            double lid = water > 0.5 ? MarineLidK : ContinentalLidK;
            double dep = LandDepressionK
                         + (WaterDepressionK - LandDepressionK) * water;
            return Sounding.Airmass(tsfc, tsfc - dep, envLapse, zi, lid,
                                     trigger, 100.0);
        }

        /// <summary>Moisture.ConvectiveVelocity, named here so Airmass reads as
        /// one chain. Same function, no second definition.</summary>
        public static double ConvectiveVelocityFor(double buoyancyFluxK,
            double mixedDepthM, double airTempC)
        {
            return Moisture.ConvectiveVelocity(buoyancyFluxK, mixedDepthM,
                                                airTempC);
        }

        // -------- the year, which a Space Engineers planet does not have ----

        /// <summary>Earth's axial tilt, degrees. The reason Earth has seasons
        /// and a planet whose sun rotates about a fixed axis does not.</summary>
        public const double EarthObliquityDeg = 23.44;

        /// <summary>Solar declination - the latitude the sun is overhead at -
        /// on a given day, degrees.
        ///
        /// AN ADDITION, SAID PLAINLY. The game rotates its sun about one fixed
        /// axis, so the subsolar latitude never changes and the planet has no
        /// seasons. This is what a season WOULD be: the declination swings
        /// sinusoidally between the tropics over a year, zero at the equinoxes.
        /// Both the obliquity and the year length are planet parameters, not
        /// readings, and nothing in the game supplies either.
        ///
        /// It earns its place because the rest of this model already rides on
        /// the subsolar latitude: move it and the jet, the three surface belts
        /// and the intertropical convergence zone all move with it, which is
        /// what a season does.</summary>
        public static double SolarDeclinationDeg(double dayOfYear,
                                                  double yearDays,
                                                  double obliquityDeg
                                                      = EarthObliquityDeg)
        {
            double y = Math.Max(yearDays, 1e-6);
            double f = ((dayOfYear + NewYearAfterSolsticeDays * y / 365.0) / y);
            f -= Math.Floor(f);
            // MINUS A COSINE, so day zero is deep NORTHERN WINTER and the
            // declination climbs from there. The first version used a sine,
            // which put day zero at the northward equinox - and with Earth's
            // month names on top of it, the screen read "1 January, spring".
            // A calendar whose names disagree with its own seasons is worse
            // than no names at all.
            return -obliquityDeg * Math.Cos(2.0 * Math.PI * f);
        }

        /// <summary>Days from the northern winter solstice to new year.
        ///
        /// A CONVENTION, and only there so the month names mean what a player
        /// expects. Earth's solstice falls about ten days before 1 January, so
        /// putting new year ten days after the solstice makes January the
        /// coldest month in the north and July the warmest - which is the whole
        /// reason for having names rather than numbers.</summary>
        public const double NewYearAfterSolsticeDays = 10.0;

        /// <summary>Which season a date is in, from the declination's own
        /// phase rather than by quartering the calendar.
        ///
        /// DERIVED: a season is which way the sun is leaning and which way it
        /// is going. Winter is the declination at its most negative, spring is
        /// it crossing zero upward, and so on - so the four of them are the
        /// four quadrants of the declination cycle. The hemispheres come out
        /// opposite without being told, because the sign of the latitude does
        /// it.
        ///
        /// Returns 0 winter, 1 spring, 2 summer, 3 autumn, for the hemisphere
        /// the latitude is in.</summary>
        public static int SeasonIndex(double dayOfYear, double yearDays,
                                       double latDeg)
        {
            double y = Math.Max(yearDays, 1e-6);
            double f = ((dayOfYear + NewYearAfterSolsticeDays * y / 365.0) / y);
            f -= Math.Floor(f);
            // f = 0 is the northern winter solstice; quadrants from there.
            int q = (int)Math.Floor(f * 4.0) & 3;
            if (latDeg < 0.0) q = (q + 2) & 3;   // the other hemisphere
            return q;
        }

        /// <summary>Sine of the solar elevation from latitude, declination and
        /// the hour angle. The standard astronomical relation, and the check on
        /// it is that at an equinox the sun rises at six and sets at eighteen
        /// at every latitude.</summary>
        public static double SinElevation(double latDeg, double declDeg,
                                           double dayFraction)
        {
            double lat = latDeg * Math.PI / 180.0;
            double dec = declDeg * Math.PI / 180.0;
            double h = 2.0 * Math.PI * (dayFraction - 0.5);   // 0 at noon
            return Math.Sin(lat) * Math.Sin(dec)
                 + Math.Cos(lat) * Math.Cos(dec) * Math.Cos(h);
        }

        /// <summary>Annual temperature range over dry land and over open
        /// water, K, at the reference latitude.
        ///
        /// MEASURED, and the land-sea contrast is the same fact as the diurnal
        /// one: a continental interior at 45 degrees swings about 25 K from
        /// midwinter to midsummer and the open ocean at the same latitude about
        /// 6. Water mixes, so the heat spreads through metres of it, and its
        /// thermal admittance is some thirty times a soil's - which is why
        /// maritime climates are mild and continental ones are not.</summary>
        public const double LandAnnualRangeK = 25.0;
        public const double WaterAnnualRangeK = 6.0;

        /// <summary>Latitude the annual ranges above are quoted at.</summary>
        public const double AnnualRangeRefLatDeg = 45.0;

        /// <summary>Peak-to-peak swing of the daily-mean insolation over a year
        /// at a latitude, W/m^2 - the forcing the seasonal temperature cycle
        /// responds to.
        ///
        /// This is what makes the seasonal amplitude a FUNCTION OF LATITUDE
        /// rather than a constant: the equator barely swings, so the tropics
        /// have a wet season instead of a summer, while a polar latitude swings
        /// from nothing to more than the equator ever gets.</summary>
        public static double InsolationSwing(double latDeg, double yearDays,
                                              double obliquityDeg
                                                  = EarthObliquityDeg,
                                              int steps = 24)
        {
            double lo = double.MaxValue, hi = -double.MaxValue;
            for (int i = 0; i < steps; i++)
            {
                double doy = yearDays * (i + 0.5) / steps;
                double dec = SolarDeclinationDeg(doy, yearDays, obliquityDeg);
                double v = DailyMeanInsolation(latDeg, dec, 48);
                if (v < lo) lo = v;
                if (v > hi) hi = v;
            }
            return hi - lo;
        }

        /// <summary>THE SEASONAL MEAN TEMPERATURE at a latitude and a date, C.
        ///
        /// THE MODEL HAD NO SEASONAL TEMPERATURE CYCLE AT ALL, and tabulating
        /// the climatology is what exposed it: 45 degrees north came out at
        /// 15.4 C in January and 15.4 C in July. The boundary layer varied -
        /// 919 m against 2,387 - because the insolation varied, but the
        /// temperature did not, because Synoptic.Temperature knows about
        /// latitude and the jet meander and nothing about the date.
        ///
        /// THE SAME DERIVATION AS THE DAY, one scale up. Force a surface with a
        /// sinusoid and it responds lagged by pi/4 of the cycle - an eighth of
        /// a year here, about six weeks, and the observed warmest part of the
        /// northern year is late July against a June solstice. The amplitude is
        /// one measured anchor, the 25 K continental range at 45 degrees,
        /// scaled by how much the insolation at THIS latitude actually swings.
        /// So the tropics come out nearly seasonless and a polar latitude
        /// swings hugely, without either being put in by hand.
        ///
        /// TemperatureLagFraction is reused rather than copied, because it is
        /// the same pi/4 from the same heat equation. One constant, one
        /// mechanism, two timescales.</summary>
        public static double SeasonalMeanTempC(double latDeg,
            double dayOfYear, double yearDays, double annualMeanC,
            double openWaterFraction,
            double obliquityDeg = EarthObliquityDeg)
        {
            if (obliquityDeg <= 0.01) return annualMeanC;
            double water = Math.Min(Math.Max(openWaterFraction, 0.0), 1.0);
            double refSwing = InsolationSwing(AnnualRangeRefLatDeg, yearDays,
                                               obliquityDeg);
            if (refSwing <= 1e-6) return annualMeanC;
            double swing = InsolationSwing(latDeg, yearDays, obliquityDeg);
            double range = (LandAnnualRangeK
                            + (WaterAnnualRangeK - LandAnnualRangeK) * water)
                           * swing / refSwing;
            double y = Math.Max(yearDays, 1e-6);
            double f = ((dayOfYear + NewYearAfterSolsticeDays * y / 365.0) / y);
            f -= Math.Floor(f);
            // f = 0 is the northern winter solstice, so the NORTH is coldest
            // there; the southern hemisphere is the opposite, and the sign of
            // the latitude does it rather than a branch.
            double hemi = latDeg >= 0.0 ? 1.0 : -1.0;
            double phase = 2.0 * Math.PI * (f - TemperatureLagFraction);
            return annualMeanC - hemi * 0.5 * range * Math.Cos(phase);
        }

        /// <summary>Daily mean insolation at a latitude on a given day, W/m^2 -
        /// the quantity that actually sets a climate, averaged over the whole
        /// rotation so the night counts as zero.
        ///
        /// This is what makes a season rather than merely a sun that is higher:
        /// a summer pole gets more energy per day than the equator does,
        /// because it never sets.</summary>
        public static double DailyMeanInsolation(double latDeg, double declDeg,
                                                  int steps = 192)
        {
            double sum = 0.0;
            for (int i = 0; i < steps; i++)
            {
                double f = (i + 0.5) / steps;
                sum += Insolation(SinElevation(latDeg, declDeg, f));
            }
            return sum / steps;
        }
    }
}
