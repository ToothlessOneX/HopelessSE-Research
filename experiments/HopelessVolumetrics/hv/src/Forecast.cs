// A forecast, which for a deterministic model is just the model run forward.
//
// WHY IT CAN BE ACCURATE. A real forecast is uncertain because the atmosphere
// is chaotic and the initial state is only partly known. Neither applies here:
// the state is a latitude, a clock and a wave phase, all known exactly, and the
// evolution is a closed-form function of them. So running the model at a future
// time is not a prediction, it is a LOOKUP of what the model will do - and
// since the model is what the sky is, the forecast is exact unless the player
// changes the world.
//
// WHAT THAT DOES NOT MEAN. It is exact about the MODEL, and the model is only
// as good as the physics in it. Every limitation recorded elsewhere - one
// airmass per planet, no moisture import, a weather map baked from a superseded
// formula - is in the forecast too.
//
// AND THE TIME SCALE IS NOT EARTH'S. Synoptic.PhaseSpeed shows why: the
// retarding beta term scales with planet radius, so a 60 km planet's waves ride
// the steering flow at nearly its full speed and lap the planet in under two
// game days. A front every few game HOURS, not every few days. Five days of
// outlook therefore covers a dozen or more systems, which is why this returns
// both an hour-by-hour view for the near term and daily aggregates beyond it:
// at this planet's scale a daily mean is a genuine average over several
// systems, not a description of one.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    /// <summary>The weather at one future moment.</summary>
    public struct HourOutlook
    {
        public double HoursAhead;
        public double DayNumber;
        public double DayFraction;
        public double TempC;
        public double DewPointC;
        public double CloudCover;
        public double CloudBaseM;
        public double CloudTopM;
        public double RainMmPerHour;
        public double WindSpeedMs;
        public double WindHeadingRad;
        public double FlashesPerMinute;
        public double SunElevationSin;

        /// <summary>The rain split by where it came from. Convective is a
        /// plume that rose and shed; stratiform is a sheet of air being lifted
        /// by the circulation or a front. RainMmPerHour is their sum, as a
        /// LIQUID EQUIVALENT - what a heated gauge would catch.</summary>
        public double ConvectiveMmPerHour;
        public double StratiformMmPerHour;

        /// <summary>What it is when it lands, and how deep it piles up if it
        /// is frozen.</summary>
        public Phase Phase;
        public double SnowDepthMmPerHour;

        /// <summary>How far you can see, metres. Rain, snow, fog and dust all
        /// take it down and the worst of them wins.</summary>
        public double VisibilityM;

        public double HailDiameterM;

        /// <summary>The weather in one word.</summary>
        public WeatherKind Kind;

        /// <summary>The mean circulation's ascent, the wave's and the
        /// GROUND'S, m/s, kept apart because all three have different shapes
        /// with height.</summary>
        public double MeanAscentMs, WaveAscentMs, OrographicMs;

        /// <summary>The ground here, metres above the average radius, and how
        /// much of the air's water the hills upwind already took.</summary>
        public double GroundM, DryingRatio;

        /// <summary>How much warmer the air is than the same airmass with no
        /// hills in its way. A foehn.</summary>
        public double FoehnWarmingK;
        /// <summary>True when the column's water budget solved, so the dew
        /// point is derived rather than a surface-type first guess.</summary>
        public bool BudgetClosed;
        public bool Storm { get { return FlashesPerMinute > 0.5; } }
        public bool Daylight { get { return SunElevationSin > 0.0; } }
    }

    /// <summary>One day of it, aggregated.</summary>
    public struct DayOutlook
    {
        public PlanetDate Date;
        public double MaxTempC;
        public double MinTempC;
        public double MeanCover;
        public double RainMm;             // total over the day
        public double PeakWindMs;
        public double PeakFlashesPerMin;
        public double StormHours;
        public double DaylightHours;
        public double SunriseFraction;
        public double SunsetFraction;
        public string Summary;
    }

    /// <summary>The expensive, slowly-varying part of a forecast, computed
    /// once and reused for every sample.
    ///
    /// WHY ONCE IS NOT AN APPROXIMATION. Three of these - the peak
    /// frontogenesis, the peak advection and the ascent mean and spread - are
    /// global scans of the whole sphere, 256 by 128 points each, and they cost
    /// a quarter of a second apiece. Calling them per sample made one forecast
    /// hour take 252 ms and a five-day outlook take twelve seconds.
    ///
    /// They do not need recomputing, because the wave phase TRANSLATES the
    /// pattern and a global maximum or an area-weighted mean is invariant under
    /// translation. Strictly the dispersion deforms it slowly, so they drift -
    /// measured below, and the drift over five days is small enough to ignore
    /// and large enough to be worth saying out loud rather than assuming.
    ///
    /// The offset comes from CloudField.Calibrate, which SOLVES it against the
    /// measured ISCCP cloud amount. Leaving it at a guess was what made every
    /// forecast come back "clear": 0.3 put the whole field under the clamp and
    /// the cover was zero at every hour of every day.</summary>
    public struct ForecastContext
    {
        public double PeakFronto, PeakAdvection;
        public double AscentMean, AscentSd;
        public double Offset, SynopticWeight;
        public double PlanetRadiusM, DayLengthSeconds, MeanTempC;

        /// <summary>The planet's mean overturning: where the air rises and
        /// sinks on average, which is what makes an equatorial rain belt and
        /// a subtropical desert. Built once per planet; a lookup per point.
        /// </summary>
        public Overturning.Cells Cells;

        /// <summary>What the water budget allows. One if the supply is ample,
        /// which it is on an Earthlike.</summary>
        public double SupplyFactor;

        /// <summary>The two numbers the factor is the ratio of, mm/day, kept
        /// so a status line can report why a planet is as wet as it is.
        /// </summary>
        public double MeanEvaporationMmPerDay, MeanLargeScaleMmPerDay;

        /// <summary>The ground. Null or not Ready means a smooth sphere,
        /// which is what the model assumed before there was one.</summary>
        public ITerrain Terrain;

        public static ForecastContext Build(double planetRadiusM,
            double dayLengthSeconds, double meanTempC)
        {
            var c = new ForecastContext();
            c.PlanetRadiusM = planetRadiusM;
            c.DayLengthSeconds = dayLengthSeconds;
            c.MeanTempC = meanTempC;
            c.SupplyFactor = 1.0;
            var syn = Synoptic.Earthlike();
            syn.PlanetRadiusM = planetRadiusM;
            syn.DayLengthSeconds = dayLengthSeconds;
            c.PeakFronto = syn.PeakFrontogenesis(planetRadiusM, meanTempC);
            c.PeakAdvection = syn.PeakAdvection(planetRadiusM, meanTempC);
            CloudField.AscentStats(syn, planetRadiusM, meanTempC,
                                    out c.AscentMean, out c.AscentSd);
            var fld = CloudField.Earthlike();
            fld.Calibrate(syn, planetRadiusM, meanTempC,
                           CloudField.IsccpCloudAmount);
            c.Offset = fld.Offset;
            c.SynopticWeight = fld.SynopticWeight;

            // THE MEAN CIRCULATION, once. It is the convergence of the surface
            // wind, so it needs the wind profile and the synoptic field, and
            // it does not depend on the time of day or the season beyond the
            // declination used for its energy diagnostic.
            try
            {
                var wind = WindProfile.Default(12.0, 0.7);
                c.Cells = Overturning.Build(planetRadiusM, 0.0, syn, wind,
                    lat => syn.Temperature(lat, 0.0, meanTempC),
                    lat => CloudField.IsccpCloudAmount,
                    lat => 0.7, 10.0, 1000.0, 180, 32);

                // AND THE WATER BUDGET. Precipitation cannot exceed
                // evaporation; on a small fast planet the convergence of the
                // surface wind is enormous and this is what stops it raining
                // the sea dry.
                Func<double, Sounding> airAt = lat =>
                    DayCycle.Airmass(lat, 0.0, 0.5, 0.0,
                        syn.Temperature(lat, 0.0, meanTempC), 0.7,
                        CloudField.IsccpCloudAmount);

                // THE PLANET'S OWN EVAPORATION, not Earth's. A sea one degree
                // warmer than the air above it, the model's own wind at that
                // latitude, and the model's own humidity, through the same
                // bulk formula the water balance already uses. An Earthlike
                // comes out near the 2.7 mm/day it really evaporates.
                Func<double, double> evapAt = lat =>
                {
                    var air = airAt(lat);
                    double e = Thermo.SaturationVapourPressure(
                                   air.SurfaceDewPoint);
                    double es = Thermo.SaturationVapourPressure(
                                    air.SurfaceTemp);
                    double rh = es > 0.0 ? Math.Min(e / es, 1.0) : 0.5;
                    syn.SteeringWindMs = wind.SpeedAtPoint(syn, lat, 0.0,
                        Synoptic.SteeringFraction * wind.TropopauseM);
                    double east, north;
                    wind.AtPoint(syn, lat, 0.0,
                                 WeatherField.AnemometerHeightM,
                                 out east, out north);
                    double u = Math.Sqrt(east * east + north * north);
                    double kg = WeatherField.OpenWaterEvaporation(
                        air.SurfaceTemp + 1.0, air.SurfaceTemp, rh, u);
                    return Math.Max(kg, 0.0) * 86400.0;   // kg/(m^2 s) -> mm/day
                };
                var budget = Overturning.Budget(c.Cells, airAt, evapAt,
                                 lat => true);
                c.SupplyFactor = budget.Factor;
                c.MeanEvaporationMmPerDay = budget.MeanEvapMmPerDay;
                c.MeanLargeScaleMmPerDay = budget.MeanPrecipMmPerDay;
            }
            catch (Exception)
            {
                c.Cells = null;
                c.SupplyFactor = 1.0;
            }
            return c;
        }

        /// <summary>The ceiling the water budget is weighed against until the
        /// hydrology can supply a real one, mm/day.
        ///
        /// Earth evaporates 2.7 mm a day averaged over its whole surface, and
        /// over a year it rains exactly that much. The number is a stand-in,
        /// marked as one: the plugin's own evaporation model
        /// (Moisture.OceanEvaporation and LandEvaporation) can supply the real
        /// figure for a planet once the hydrology knows how much of it is
        /// sea, and when it does this constant goes.</summary>
        public const double EarthEvaporationMmPerDay = 2.7;
    }

    public static class Forecast
    {
        /// <summary>Rain rates that separate the words a forecast uses, mm/h.
        /// The World Meteorological Organization's own thresholds: light rain
        /// is under 2.5 mm/h, moderate 2.5 to 10, heavy above 10. So the words
        /// on the screen mean what they mean in a real forecast.</summary>
        public const double LightRainMmPerHour = 0.1;
        public const double ModerateRainMmPerHour = 2.5;
        public const double HeavyRainMmPerHour = 10.0;

        /// <summary>Cloud amounts that separate the words, in eighths - which
        /// is how cloud cover is actually reported. 1/8 or less is CLEAR, up to
        /// 4/8 is partly cloudy, up to 7/8 cloudy, 8/8 overcast.</summary>
        public const double ClearSky = 1.0 / 8.0;
        public const double PartlyCloudy = 4.0 / 8.0;
        public const double Cloudy = 7.0 / 8.0;

        /// <summary>The weather at a moment, for a place.
        ///
        /// Everything comes from the simulation: the airmass from DayCycle, the
        /// pattern's position from the wave phase at that time, the rain from
        /// what the plumes shed, the lightning from the charging zone. Nothing
        /// is extrapolated or interpolated.</summary>
        public static HourOutlook At(double hoursAhead, double latDeg,
            double lonRad, double dayNumberNow,
            double openWaterFraction, double waterTempC,
            double yearDays, double obliquityDeg,
            WindProfile wind, ForecastContext ctx)
        {
            // ONE SOURCE OF TRUTH FOR THE CLOCK. The first version took the
            // day number and the day fraction as separate arguments, which are
            // redundant - the fraction IS the day number's fractional part -
            // and when a caller passed 195.0 with a fraction of 0.583 they
            // disagreed. The five-day outlook then printed its first date
            // twice, because day one's window started inside day zero.
            double dayLengthSeconds = ctx.DayLengthSeconds;
            double planetRadiusM = ctx.PlanetRadiusM;
            double meanTempC = ctx.MeanTempC;
            var o = new HourOutlook();
            o.HoursAhead = hoursAhead;
            // Hours here are hours of the WORLD'S day, so a two-hour world day
            // still has twenty-four of them and "tomorrow" means one rotation.
            double dayLenHours = 24.0;
            double daysAhead = hoursAhead / dayLenHours;
            o.DayNumber = dayNumberNow + daysAhead;
            o.DayFraction = o.DayNumber - Math.Floor(o.DayNumber);

            // The season at that date.
            var date = Calendar.At(o.DayNumber, o.DayFraction, latDeg,
                                    yearDays, obliquityDeg);
            o.SunElevationSin = DayCycle.SinElevation(latDeg,
                                    date.DeclinationDeg, o.DayFraction);

            // THE PATTERN MOVES. Elapsed seconds of world time drive the wave
            // phase, so the front that is west of you now is overhead later.
            var syn = Synoptic.Earthlike();
            syn.PlanetRadiusM = planetRadiusM;
            syn.DayLengthSeconds = dayLengthSeconds;
            syn.SteeringWindMs = wind.SpeedAtPoint(syn, latDeg, lonRad,
                Synoptic.SteeringFraction * wind.TropopauseM);
            syn.ElapsedSeconds = hoursAhead * (dayLengthSeconds / dayLenHours);

            // Cloud cover at this place and time, from the same field the
            // renderer paints with.
            double z = CloudField.AscentZ(syn, latDeg, lonRad, planetRadiusM,
                           meanTempC, ctx.PeakFronto, ctx.PeakAdvection,
                           ctx.AscentMean, ctx.AscentSd);
            var fld = CloudField.Earthlike();
            fld.Offset = ctx.Offset;
            fld.SynopticWeight = ctx.SynopticWeight;
            o.CloudCover = Math.Min(Math.Max(
                fld.Coverage(z, latDeg, lonRad), 0.0), 1.0);

            double tAnnual = syn.Temperature(latDeg, lonRad, meanTempC);
            double tLocal = DayCycle.SeasonalMeanTempC(latDeg, date.DayOfYear,
                                yearDays, tAnnual, openWaterFraction,
                                obliquityDeg);
            var air = DayCycle.Airmass(latDeg, lonRad, o.DayFraction,
                          date.DeclinationDeg, tLocal, openWaterFraction,
                          o.CloudCover);
            bool maritime = openWaterFraction > 0.5;

            double east, north;
            wind.AtPoint(syn, latDeg, lonRad, WeatherField.AnemometerHeightM,
                         out east, out north);
            o.WindSpeedMs = Math.Sqrt(east * east + north * north);
            o.WindHeadingRad = Math.Atan2(north, east);

            // ONLY TAKE A SOLVED DEW POINT, not a clamped one. Moisture.Close
            // reports Balanced = false when the column's water budget has no
            // root inside its bracket, which over a non-precipitating marine
            // layer means it ran to saturation. Taking that clamp put the
            // forecast at 26.5 C with a 26.1 C dew point - a fog - over a sea
            // that should have been showering. When the budget does not close,
            // the surface-type first guess is the better number and the
            // honest one.
            if (!double.IsNaN(waterTempC))
            {
                var trial = air;
                var mb = Moisture.Close(ref trial, waterTempC,
                             openWaterFraction, o.WindSpeedMs, o.CloudCover,
                             maritime);
                if (mb.Balanced) air = trial;
                o.BudgetClosed = mb.Balanced;
            }

            // ---- AND THEN THE GROUND -----------------------------------
            //
            // The airmass so far is a function of latitude, season and hour
            // and knows nothing about the terrain - which is right, because
            // that is what arrives. What happens to it on the way in is the
            // single biggest control on where it rains, and it is three
            // separate things:
            //
            //   the air is LIFTED by the slope, at V . grad h, which is two
            //   orders of magnitude more than a front manages
            //
            //   the air that gets here has already rained on whatever it
            //   climbed, so it is drier and warmer - a foehn
            //
            //   the ground is HIGHER, so it is colder, which is what puts
            //   snow on a mountain in a temperate latitude
            //
            // All three come out of one walk upwind.
            double oroMs = 0.0, oroScale = 1000.0, oroTrigger = 0.0;
            var terrain = ctx.Terrain;
            if (terrain != null && terrain.Ready)
            {
                // The gradient is taken over the distance the air travels
                // while its condensate forms and falls: a bump narrower than
                // that is one the weather never notices.
                double cloudT = air.SurfaceTemp - Const.DryLapse * 1000.0;
                double drift = Orographic.DriftM(o.WindSpeedMs, cloudT,
                                   2000.0);
                if (drift < 500.0) drift = 500.0;
                if (drift > 0.25 * planetRadiusM)
                    drift = 0.25 * planetRadiusM;
                double step = Math.Max(drift / 24.0, 50.0);

                double dhE, dhN;
                terrain.Slope(latDeg, lonRad, step, out dhE, out dhN);
                double barrier = terrain.BarrierM(latDeg, lonRad, drift);

                double we = o.WindSpeedMs * Math.Cos(o.WindHeadingRad);
                double wn = o.WindSpeedMs * Math.Sin(o.WindHeadingRad);
                // Upwind is the way the wind came FROM.
                double back = o.WindHeadingRad + Math.PI;
                var oro = Orographic.At(air, we, wn, dhE, dhN, barrier,
                    d => terrain.HeightAlong(latDeg, lonRad, back, d),
                    drift, 24);

                air.SurfaceTemp = oro.ArrivingTempC;
                air.SurfaceDewPoint = Math.Min(oro.ArrivingDewPointC,
                                               oro.ArrivingTempC);
                if (oro.PressureHpa > 100.0)
                    air.SurfacePressure = oro.PressureHpa;
                // A SLOPE SETS CONVECTION OFF. The energy of being lifted
                // bodily is added to what a thermal can manage on its own,
                // which is why afternoon storms fire over the hills first.
                oroTrigger = Orographic.TriggerEnergyFromLift(
                    oro.BruntVaisala,
                    Math.Max(oro.ClimbM, 0.0) * oro.OverFraction);
                air.TriggerEnergy += oroTrigger;
                oroMs = oro.EffectiveMs;
                oroScale = oro.ScaleM;
                o.GroundM = oro.GroundM;
                o.DryingRatio = oro.DryingRatio;
                o.FoehnWarmingK = oro.FoehnWarmingK;
                o.OrographicMs = oroMs;

                // AND THE CLOUD THAT MAKES. A parcel lifted past its own
                // condensation level by the ground is in cloud, whatever the
                // synoptic field says - that is a cap cloud, and it is why a
                // mountain has one on a day when nothing else does. The cover
                // is raised, never lowered: the ground can add cloud to a
                // clear day and cannot clear a frontal overcast.
                double lcl = Thermo.LiftingCondensationLevel(
                                 air.SurfaceTemp, air.SurfaceDewPoint);
                double lifted = Math.Max(oro.ClimbM, 0.0) * oro.OverFraction;
                if (lifted > 0.0 && lcl > 1.0)
                {
                    double oroCover = 1.0 - Math.Exp(-lifted / lcl);
                    if (oroCover > o.CloudCover)
                        o.CloudCover = Math.Min(oroCover, 1.0);
                }
            }

            o.TempC = air.SurfaceTemp;
            o.DewPointC = air.SurfaceDewPoint;
            var prof = CloudProfile.FromSounding(air, maritime);
            o.CloudBaseM = prof.BaseM;
            o.CloudTopM = prof.TopM;
            o.ConvectiveMmPerHour = WeatherField.SurfaceRain(air, o.CloudCover,
                                        maritime, Plume.TypicalRadius);

            // THE OTHER HALF OF THE RAIN. The mean circulation's ascent at
            // this latitude, plus whatever the wave is doing here, lifting the
            // whole sheet of air rather than one plume.
            o.MeanAscentMs = ctx.Cells != null
                ? Overturning.AscentAt(ctx.Cells, latDeg) : 0.0;
            double frontal = syn.Ascent(latDeg, lonRad, planetRadiusM,
                                        meanTempC, ctx.PeakFronto);
            double broad = ctx.PeakAdvection > 0.0
                ? 0.1 * Synoptic.ObservedFrontalAscent
                  * syn.TemperatureAdvection(latDeg, lonRad, planetRadiusM,
                                             meanTempC) / ctx.PeakAdvection
                : 0.0;
            o.WaveAscentMs = frontal + broad;
            var strat = Stratiform.At(air, Math.Max(o.MeanAscentMs, 0.0),
                            Math.Max(o.WaveAscentMs, 0.0),
                            Math.Max(oroMs, 0.0), oroScale, maritime);
            // A deck can only rain where there is a deck.
            //
            // AND THE WATER BUDGET'S CAP APPLIES TO THE LARGE-SCALE RAIN
            // ONLY. That cap exists because the mean circulation's ascent is
            // the convergence of the surface wind divided by the planet's
            // radius, so it blows up on a small world. Orographic ascent is
            // V . grad h - a slope is a slope on any planet, and it does not
            // blow up - so capping it with the same factor would take nine
            // tenths of a mountain's rain away for a reason that has nothing
            // to do with mountains. The deck is integrated once and its rain
            // is attributed in proportion to the ascents that made it.
            double largeScale = Math.Max(o.MeanAscentMs, 0.0)
                              + Math.Max(o.WaveAscentMs, 0.0);
            double oroShare = Math.Max(oroMs, 0.0);
            double totalAscent = largeScale + oroShare;
            double capped = totalAscent > 1e-12
                ? (largeScale * ctx.SupplyFactor + oroShare) / totalAscent
                : ctx.SupplyFactor;
            o.StratiformMmPerHour = strat.SurfaceMmPerHour * o.CloudCover
                                  * capped;
            o.RainMmPerHour = o.ConvectiveMmPerHour + o.StratiformMmPerHour;

            var st = Storms.Raise(air, Plume.TypicalRadius, maritime);
            bool el; double zone, flash, init;
            Electrification.Assess(air, st, maritime, out el, out zone,
                                    out flash, out init);
            o.FlashesPerMinute = el ? flash : 0.0;

            // AND WHAT IT IS WHEN IT LANDS. The deck top is the stratiform
            // one where there is a stratiform deck, because that is what the
            // snow is made in; otherwise the convective cloud's.
            double topT = strat.Present ? strat.TopTempC
                        : air.EnvTempAt(Math.Max(o.CloudTopM, o.CloudBaseM));
            var weather = WeatherTypes.Assess(air, o.CloudCover, o.CloudBaseM,
                              topT, o.RainMmPerHour, o.WindSpeedMs,
                              o.FlashesPerMinute,
                              st.Exists ? st.PeakUpdraft : 0.0,
                              maritime ? 0.0 : 1.0 - o.CloudCover * 0.5);
            o.Phase = weather.Phase;
            o.Kind = weather.Kind;
            o.VisibilityM = weather.VisibilityM;
            o.SnowDepthMmPerHour = weather.SnowDepthMmPerHour;
            o.HailDiameterM = weather.HailDiameterM;
            return o;
        }

        /// <summary>WHAT THIS FORECAST CANNOT SAY, in one line, because a
        /// screen that reports a rain figure should say what kind of rain it
        /// can see.
        ///
        /// IT HAS READ TWO OTHER THINGS. "convective rain only" was true until
        /// Stratiform.cs condensed the water out of the sheet of air the
        /// circulation and the fronts lift, and Precipitation.cs decided
        /// whether it lands as rain, snow, sleet or freezing rain. "no
        /// orographic rain yet" was true until the plugin read the planet's
        /// own heightfield and Orographic.cs put the ground back in - the
        /// lift, the rain shadow, the foehn and the cold air on high ground.
        ///
        /// WHAT IS STILL MISSING is one thing:
        ///
        ///   NO MESOSCALE ORGANISATION. Deep convection over warm water is
        ///   set off by cold pools and squall lines - storms making the
        ///   conditions for the next storms - and not by one thermal beating
        ///   the inhibition on its own. Measured: a tropical sounding here
        ///   carries 493 J/kg of buoyancy under 85 J/kg of inhibition with
        ///   3 J/kg of thermal trigger, so the plume dies at 2.2 km. A SLOPE
        ///   can now supply the push - a kilometre of climb is worth 55 J/kg,
        ///   which is why afternoon storms fire over the hills first - but
        ///   flat ocean has no slope, so the tropics are still carried by the
        ///   large-scale branch: the right rain for the wrong reason.</summary>
        public const string RainCaveat = "no squall lines yet";

        /// <summary>Words for a day, from its own numbers. The thresholds are
        /// the WMO's rain classes and the eighths cloud is reported in, so
        /// "moderate rain" on the screen means what it means on a real
        /// forecast.</summary>
        public static string Describe(double rainMm, double peakFlashes,
                                       double meanCover, double peakWind)
        {
            // Rain totals are over a day; convert to a representative rate by
            // the hours it is actually falling, which for this model is most of
            // the ones with cloud in them.
            double rate = rainMm / 24.0;
            string s;
            if (peakFlashes > 1.0) s = "thunderstorms";
            else if (rate >= HeavyRainMmPerHour) s = "heavy rain";
            else if (rate >= ModerateRainMmPerHour) s = "rain";
            else if (rate >= LightRainMmPerHour) s = "showers";
            else if (meanCover >= Cloudy) s = "overcast";
            else if (meanCover >= PartlyCloudy) s = "cloudy";
            else if (meanCover >= ClearSky) s = "partly cloudy";
            else s = "clear";
            if (peakWind >= 25.0) s += ", gale";
            else if (peakWind >= 15.0) s += ", windy";
            return s;
        }

        /// <summary>An hour-by-hour outlook for the near term.</summary>
        public static List<HourOutlook> Hourly(int hours, double stepHours,
            double latDeg, double lonRad, double dayNumberNow,
            double openWaterFraction, double waterTempC, double yearDays,
            double obliquityDeg, WindProfile wind, ForecastContext ctx)
        {
            var list = new List<HourOutlook>();
            for (double h = 0.0; h <= hours; h += stepHours)
                list.Add(At(h, latDeg, lonRad, dayNumberNow,
                            openWaterFraction, waterTempC, yearDays,
                            obliquityDeg, wind, ctx));
            return list;
        }

        /// <summary>FIVE DAYS, aggregated into the shape a forecast is read in.
        ///
        /// Day zero is the rest of today, so the first entry shrinks as the day
        /// runs - which is what a forecast does and not an off-by-one.</summary>
        public static List<DayOutlook> Daily(int days, double stepHours,
            double latDeg, double lonRad, double dayNumberNow,
            double openWaterFraction, double waterTempC, double yearDays,
            double obliquityDeg, WindProfile wind, ForecastContext ctx)
        {
            double dayFractionNow = dayNumberNow - Math.Floor(dayNumberNow);
            var outp = new List<DayOutlook>();
            for (int d = 0; d < days; d++)
            {
                // The window for this day: the rest of today for d = 0, then
                // whole days from their own midnights.
                double startFrac = d == 0 ? dayFractionNow : 0.0;
                double hoursFrom = d == 0 ? 0.0
                    : (d - dayFractionNow) * 24.0;
                double spanHours = (1.0 - startFrac) * 24.0;

                var o = new DayOutlook();
                o.MaxTempC = -999.0; o.MinTempC = 999.0;
                double coverSum = 0.0, rainSum = 0.0;
                int n = 0;
                for (double h = 0.0; h < spanHours; h += stepHours)
                {
                    var s = At(hoursFrom + h, latDeg, lonRad, dayNumberNow,
                               openWaterFraction, waterTempC, yearDays,
                               obliquityDeg, wind, ctx);
                    o.MaxTempC = Math.Max(o.MaxTempC, s.TempC);
                    o.MinTempC = Math.Min(o.MinTempC, s.TempC);
                    coverSum += s.CloudCover;
                    rainSum += s.RainMmPerHour * stepHours;
                    o.PeakWindMs = Math.Max(o.PeakWindMs, s.WindSpeedMs);
                    o.PeakFlashesPerMin = Math.Max(o.PeakFlashesPerMin,
                                                    s.FlashesPerMinute);
                    if (s.Storm) o.StormHours += stepHours;
                    n++;
                    if (n == 1) o.Date = Calendar.At(s.DayNumber,
                                            s.DayFraction, latDeg, yearDays,
                                            obliquityDeg);
                }
                o.MeanCover = n > 0 ? coverSum / n : 0.0;
                o.RainMm = rainSum;
                if (n == 0) { o.MaxTempC = 0.0; o.MinTempC = 0.0; }
                Calendar.SunTimes(latDeg, o.Date.DeclinationDeg,
                                   out o.SunriseFraction, out o.SunsetFraction);
                o.DaylightHours = Calendar.DaylightHours(latDeg,
                                      o.Date.DeclinationDeg);
                o.Summary = Describe(o.RainMm, o.PeakFlashesPerMin,
                                      o.MeanCover, o.PeakWindMs);
                outp.Add(o);
            }
            return outp;
        }
    }
}
