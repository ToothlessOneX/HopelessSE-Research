// WindPower.cs - the simulation's wind, in the units a wind turbine expects.
//
// WHY THIS FILE EXISTS
//
// Space Engineers has a wind turbine, and read out of the game's own IL this
// is the whole of its wind model:
//
//     MyPlanet.GetWindSpeed(worldPosition)
//         = GetAirDensity(worldPosition) * Atmosphere.MaxWindSpeed
//
// There is no direction in it, no weather, no time of day, no season and no
// storm. MaxWindSpeed is 80 for every stock planet, and air density falls with
// altitude, so a turbine's output is a function of ALTITUDE ALONE: put it
// higher, get less, forever. SpaceEngineers.Game's MySharedWindComponent calls
// that one method and caches the result per grid, so every turbine on a planet
// is driven by a single number that never changes unless the grid moves.
//
// Meanwhile Wind.cs carries a real field - a meandering jet, an ITCZ, Ekman
// veer through the boundary layer, a diurnal cycle - and Storms.GustFront
// carries the speed of a thunderstorm's outflow. None of it reached the game.
//
// THE UNITS ARE THE WHOLE PROBLEM, and getting this wrong would be worse than
// doing nothing.
//
// 80 is not metres per second. Real surface winds run 0 to about 25 m/s, so
// handing the turbine a physical wind speed would cut every turbine on every
// planet to about a tenth of its output, which players would rightly read as
// the plugin breaking their base. The game's number is a game number and it
// encodes the planet's tuning.
//
// So the mapping preserves the tuning and supplies the variation: the stock
// value is taken to correspond to the planet's MEAN surface wind, and the
// returned speed is the stock value scaled by how this place and this moment
// compare to that mean. A typical day gives exactly what the game gives today.
// A calm gives less. A gust front gives more.
//
// SAID PLAINLY: the mean is a CALIBRATION, in the same sense as the solved
// ISCCP offset in the weather map. What is physical is the ratio - that this
// hillside at this hour is half again as windy as the planet's average - and
// that is the part the simulation computes and the game had no way to know.
using System;

namespace HopelessVolumetrics
{
    public static class WindPower
    {
        /// <summary>MyPlanetAtmosphere.MaxWindSpeed, as every stock planet
        /// definition in PlanetGeneratorDefinitions.sbc sets it. Read from the
        /// game's own data rather than assumed; the patch uses the planet's
        /// own value and this is the fallback and the number the tests are
        /// written against.</summary>
        public const double StockMaxWindSpeed = 80.0;

        /// <summary>How far above the stock value a storm may drive a turbine.
        ///
        /// Not a physical limit - it is a promise to the player that a plugin
        /// cannot make a turbine produce arbitrarily more than the game ever
        /// would. A gust front doubling the output of a wind farm is a strong
        /// event; ten times it would be a bug report.</summary>
        public const double Ceiling = 2.0;

        /// <summary>Beaufort 0 tops out here, m/s: the upper edge of "calm",
        /// smoke rising vertically.
        ///
        /// A FLOOR, and it exists for the player rather than for the physics.
        /// The wind field is smooth and, at a fixed moment, static - so where
        /// two of its branches meet it has a genuine stagnation point.
        /// Measured on an equal-area sample of 13,032 points, 6.05 per cent of
        /// the planet sits below this floor, with a minimum of 0.003 m/s at
        /// 22.9 S 165 E. A real stagnation point drifts and fills in within
        /// the hour; one in a static field is a permanent dead zone, and a
        /// base built there would never make power from wind again. That is a
        /// trap, not a difficulty. Beaufort's own boundary between "calm" and
        /// "light air" is the honest floor.</summary>
        public const double CalmMs = 0.5;

        /// <summary>The surface wind of a TYPICAL place, m/s - the speed the
        /// stock value is taken to correspond to.
        ///
        /// The median on an EQUAL-AREA sample, and the equal-area part is the
        /// whole of the lesson.
        ///
        /// This was first written as a correction to a skew that does not
        /// exist. A diagnostic sampling uniformly in LATITUDE reported a
        /// median of 0.66 of the mean, which would have meant a typical
        /// turbine losing a third of its output the moment this plugin
        /// loaded - so the calibration was moved from the mean to the median
        /// to protect existing bases. Sampling uniformly in latitude
        /// over-weights the poles, where a band covers a fraction of the
        /// ground: the skew was in the measurement, not the field.
        ///
        /// On an equal-area sample of 13,032 points, uniform in sin(latitude):
        ///
        ///     mean 4.54 m/s     median 4.80 m/s     ratio 1.056
        ///     p05  0.42         p25    1.94
        ///     p75  6.85         p95    8.91         p99 9.11
        ///
        /// Mean and median agree to six per cent, so which one calibrates the
        /// stock value barely matters. The median is kept because it is the
        /// robust statistic and because the test now asserts the AGREEMENT,
        /// which is what would break if the sampling were ever got wrong
        /// again.
        ///
        /// Note p99 at 2.01 of the mean: the windiest one per cent of the
        /// planet already reaches the Ceiling below on geography alone. That
        /// is the best site on the planet performing as well as a plugin is
        /// allowed to make it, which is the right place for the cap to
        /// bind.</summary>
        public static double TypicalSurfaceSpeed(WindProfile wind, Synoptic syn,
                                                  double heightM,
                                                  int latBands = 37,
                                                  int lonSteps = 24)
        {
            if (latBands < 2 || lonSteps < 1) return 0.0;
            // Weighted median: sample on an equal-area latitude grid so every
            // sample carries the same weight and the median is a plain one.
            var vals = new System.Collections.Generic.List<double>();
            for (int i = 0; i < latBands; i++)
            {
                // Equal-area in latitude: uniform in sin(lat).
                double sinLat = -1.0 + 2.0 * i / (latBands - 1);
                double lat = Math.Asin(Math.Max(-1.0, Math.Min(1.0, sinLat)))
                           * 180.0 / Math.PI;
                for (int j = 0; j < lonSteps; j++)
                {
                    double lon = -Math.PI + 2.0 * Math.PI * j / lonSteps;
                    vals.Add(wind.SpeedAtPoint(syn, lat, lon, heightM));
                }
            }
            if (vals.Count == 0) return 0.0;
            vals.Sort();
            return vals[vals.Count / 2];
        }

        /// <summary>Area-weighted MEAN surface wind, m/s. Kept because the
        /// difference between it and the median is the finding above, and
        /// test/WindPowerTest.cs asserts that difference rather than trusting
        /// it.</summary>
        public static double MeanSurfaceSpeed(WindProfile wind, Synoptic syn,
                                               double heightM,
                                               int latBands = 37,
                                               int lonSteps = 24)
        {
            if (latBands < 2 || lonSteps < 1) return 0.0;
            double sum = 0.0, weight = 0.0;
            for (int i = 0; i < latBands; i++)
            {
                double lat = -90.0 + 180.0 * i / (latBands - 1);
                double w = Math.Cos(lat * Math.PI / 180.0);
                if (w <= 0.0) continue;
                for (int j = 0; j < lonSteps; j++)
                {
                    double lon = -Math.PI + 2.0 * Math.PI * j / lonSteps;
                    sum += w * wind.SpeedAtPoint(syn, lat, lon, heightM);
                    weight += w;
                }
            }
            return weight > 0.0 ? sum / weight : 0.0;
        }

        /// <summary>The value MyPlanet.GetWindSpeed should return.
        ///
        /// `airDensity` and `maxWindSpeed` are the game's own two factors, kept
        /// so that the altitude behaviour players already know is unchanged -
        /// a turbine in thin air really does get less, and that part of the
        /// stock model is right.
        ///
        /// DEGRADES TO VANILLA rather than to zero whenever the simulation
        /// cannot answer: no mean, no simulated speed, a bad number. A plugin
        /// that silently zeroes a base's power because a float went NaN is
        /// worse than a plugin that does nothing.</summary>
        /// <param name="typicalSpeedMs">TypicalSurfaceSpeed for this planet -
        /// the median, not the mean. See its note.</param>
        public static double TurbineSpeed(double simSpeedMs, double typicalSpeedMs,
                                           double airDensity, double maxWindSpeed)
        {
            double stock = airDensity * maxWindSpeed;
            if (double.IsNaN(stock) || double.IsInfinity(stock)) return 0.0;
            if (!(typicalSpeedMs > 0.0) || double.IsNaN(simSpeedMs)
                || double.IsInfinity(simSpeedMs))
                return stock;                      // the stock answer, unchanged
            return stock * Scale(simSpeedMs, typicalSpeedMs);
        }

        /// <summary>The factor the stock wind speed is multiplied by: how
        /// windy this place and moment are against a typical one.
        ///
        /// The plugin patches MyPlanet.GetWindSpeed as a POSTFIX, so the game
        /// has already worked out its own density * MaxWindSpeed and this is
        /// the only thing the patch needs. Shared with TurbineSpeed above so
        /// the number the tests check is the number the game gets, rather than
        /// two expressions of the same intention that can drift.
        ///
        /// Returns 1.0 - leave the stock value alone - whenever the
        /// simulation cannot answer.</summary>
        public static double Scale(double simSpeedMs, double typicalSpeedMs)
        {
            if (!(typicalSpeedMs > 0.0) || double.IsNaN(simSpeedMs)
                || double.IsInfinity(simSpeedMs))
                return 1.0;
            double ratio = Math.Max(simSpeedMs, CalmMs) / typicalSpeedMs;
            if (ratio < 0.0) ratio = 0.0;
            if (ratio > Ceiling) ratio = Ceiling;
            return ratio;
        }

        /// <summary>What the game would have returned, for comparison and for
        /// the fallback path.</summary>
        public static double StockSpeed(double airDensity, double maxWindSpeed)
        {
            return airDensity * maxWindSpeed;
        }
    }
}
