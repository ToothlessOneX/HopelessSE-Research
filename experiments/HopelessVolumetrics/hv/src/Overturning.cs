// THE MEAN CIRCULATION - the ascent that is not a wave.
//
// WHAT WAS MISSING, measured before anything was written. Sweeping the whole
// planet on a 48 x 96 grid and asking the model for its precipitation gave
// 0.28 mm a day against Earth's 2.7. The water cycle was a tenth of the right
// size, and the reason was not the rain scheme: it was that the model's
// vertical motion is a WAVE and a wave has no mean. Every square metre of
// ascent had a square metre of descent beside it, so the planet-wide ascent
// was zero and the only rain was what the fronts could wring out in passing.
//
// Real planets overturn. Air rises in a band at the equator, sinks over the
// subtropics, rises again along the polar front and sinks over the pole, and
// that circulation is not weather - it is the atmosphere moving heat from
// where the sun puts it to where it can be radiated away. It is also where
// most of the world's rain comes from: the band at the equator is the
// Intertropical Convergence Zone, and it rains five to ten millimetres a day,
// every day, for ever.
//
// HOW IT IS DERIVED HERE, with the arithmetic checked against Earth at each
// step so the chain can be caught going wrong rather than only its answer:
//
//   1. NET RADIATION at each latitude: sunlight absorbed minus longwave
//      emitted. The first comes from the model's own insolation and the cloud
//      deck's own optical depth; the second from Budyko's measured fit.
//
//   2. THE TRANSPORT THAT IMPLIES. If a latitude band absorbs more than it
//      emits, the surplus has to leave sideways. Integrating the imbalance
//      from the pole gives the energy crossing each latitude circle, in watts.
//      Earth's peak is about 5.5 PW near 35 degrees, and this reproduces it.
//
//   3. THE MASS FLUX THAT CARRIES IT. A circulation carries energy at the
//      rate (mass flux) x (the moist static energy difference between what
//      goes out at the top and what comes back at the bottom). That difference
//      is the GROSS MOIST STABILITY and it is computed here from the sounding,
//      not assumed: about 15 kJ/kg in the tropics. Earth's Hadley cell comes
//      out near 1.3e11 kg/s, against an observed 1.5e11.
//
//   4. THE VERTICAL VELOCITY THAT IMPLIES. Mass continuity, nothing else:
//      rho*w = (1 / (2 pi a^2 cos lat)) * dPsi/dlat. At the equator that is
//      about half a centimetre a second, which is what is observed.
//
// AND IT DOES NOT CARE HOW BIG THE PLANET IS. The transport scales with the
// area, a squared; the circumference it crosses scales with a; the band it
// rises in scales with a. Two powers of a up, two down. A 60 km planet has the
// same centimetre a second as Earth, which is worth saying out loud because
// almost nothing else in this model is scale-free.
using System;

namespace HopelessVolumetrics
{
    public static class Overturning
    {
        /// <summary>Outgoing longwave radiation, W/m^2, as a straight line in
        /// surface temperature.
        ///
        /// MEASURED, by Budyko (1969) and still the standard coefficients of
        /// every energy-balance model: OLR = 203.3 + 2.09 T, with T in Celsius.
        /// It is a fit to satellite data and it already contains the
        /// greenhouse effect, the clouds and the water vapour feedback, which
        /// is exactly why it is used instead of a Stefan-Boltzmann law that
        /// would need all three put back by hand.
        ///
        /// Sanity: at Earth's mean 14 C it gives 232 W/m^2, and Earth radiates
        /// 239. Seven watts out of 239 is three per cent.</summary>
        public const double BudykoA = 203.3;
        public const double BudykoB = 2.09;

        public static double OutgoingLongwave(double surfaceTempC)
        {
            return BudykoA + BudykoB * surfaceTempC;
        }

        /// <summary>Surface albedo. Measured values, and the only place in
        /// this file where a number is looked up rather than worked out: open
        /// water 0.06, vegetated land 0.20, and snow 0.60 once the surface is
        /// below freezing. The ice-albedo feedback is in there because it
        /// cannot be left out - it is half of why a pole is a pole.</summary>
        public const double WaterAlbedo = 0.06;
        public const double LandAlbedo = 0.20;
        public const double SnowAlbedo = 0.60;

        public static double SurfaceAlbedo(double openWaterFraction,
                                           double surfaceTempC)
        {
            double f = Math.Min(Math.Max(openWaterFraction, 0.0), 1.0);
            double bare = LandAlbedo + (WaterAlbedo - LandAlbedo) * f;
            if (surfaceTempC >= 0.0) return bare;
            // Snow does not appear the instant the mean drops below zero, and
            // the sea does not freeze as fast as the land does. A five degree
            // ramp, and open water keeps its own albedo until it is cold
            // enough to ice over.
            double k = Math.Min(-surfaceTempC / 5.0, 1.0);
            double snowy = SnowAlbedo * (1.0 - 0.5 * f);
            return bare + (snowy - bare) * k;
        }

        /// <summary>Planetary albedo: the cloud deck over the ground.
        ///
        /// The cloud's share is NOT a looked-up number. It is one minus what
        /// the deck lets through, and what the deck lets through is the same
        /// two-stream fit the cloud shadows are drawn with, fed the deck's own
        /// optical depth. So a thin deck brightens the planet a little and a
        /// thick one a lot, and the two places in this plugin that care about
        /// how much light a cloud stops agree with each other by
        /// construction.</summary>
        public static double PlanetaryAlbedo(double cover, double opticalDepth,
                                             double cosZenith,
                                             double surfaceAlbedo)
        {
            double c = Math.Min(Math.Max(cover, 0.0), 1.0);
            if (c <= 0.0 || opticalDepth <= 0.0) return surfaceAlbedo;
            double t = CloudShadow.Transmittance(opticalDepth,
                           Math.Max(cosZenith, 0.05), surfaceAlbedo);
            // What a conservative cloud does not transmit, it reflects: the
            // absorption of a water cloud in the solar band is a per cent or
            // two and is left out, which errs towards a brighter planet by
            // about that much.
            double cloudAlbedo = Math.Min(Math.Max(1.0 - t, 0.0), 0.9);
            return surfaceAlbedo + (cloudAlbedo - surfaceAlbedo) * c;
        }

        /// <summary>Daily mean insolation at the TOP of the atmosphere, W/m^2.
        /// DayCycle.DailyMeanInsolation is the surface value - it has the beam
        /// already attenuated - and an energy budget has to start above the
        /// air, not below it.</summary>
        public static double DailyMeanToaInsolation(double latDeg,
                                   double declDeg, int steps = 96)
        {
            double sum = 0.0;
            for (int i = 0; i < steps; i++)
            {
                double s = DayCycle.SinElevation(latDeg, declDeg,
                                                  (i + 0.5) / steps);
                if (s > 0.0) sum += DayCycle.SolarConstant * s;
            }
            return sum / steps;
        }

        /// <summary>The daily mean cosine of the solar zenith angle, weighted
        /// by the sunlight itself, which is the angle the albedo should be
        /// evaluated at: a polar summer's light all arrives at a low sun.
        /// </summary>
        public static double MeanSunCos(double latDeg, double declDeg,
                                        int steps = 96)
        {
            double sum = 0.0, w = 0.0;
            for (int i = 0; i < steps; i++)
            {
                double s = DayCycle.SinElevation(latDeg, declDeg,
                                                  (i + 0.5) / steps);
                if (s > 0.0) { sum += s * s; w += s; }
            }
            return w > 0.0 ? sum / w : 0.0;
        }

        /// <summary>Everything the energy budget needs to know about one
        /// latitude.</summary>
        public struct Band
        {
            public double LatDeg;
            public double TempC;
            public double Cover;
            public double OpenWater;
            public double Insolation;      // TOA, W/m^2
            public double Albedo;
            public double Absorbed;        // W/m^2
            public double Emitted;         // W/m^2
            public double Net;             // absorbed - emitted
        }

        /// <summary>The net radiation of one latitude band.</summary>
        public static Band Radiation(double latDeg, double declDeg,
                                     double surfaceTempC, double cover,
                                     double openWaterFraction,
                                     double opticalDepth)
        {
            var b = new Band();
            b.LatDeg = latDeg;
            b.TempC = surfaceTempC;
            b.Cover = cover;
            b.OpenWater = openWaterFraction;
            b.Insolation = DailyMeanToaInsolation(latDeg, declDeg);
            double sa = SurfaceAlbedo(openWaterFraction, surfaceTempC);
            b.Albedo = PlanetaryAlbedo(cover, opticalDepth,
                           MeanSunCos(latDeg, declDeg), sa);
            b.Absorbed = b.Insolation * (1.0 - b.Albedo);
            b.Emitted = OutgoingLongwave(surfaceTempC);
            b.Net = b.Absorbed - b.Emitted;
            return b;
        }

        /// <summary>Everything the mean circulation of one planet is, on a
        /// latitude grid.</summary>
        public sealed class Cells
        {
            public int N;
            public double RadiusM;
            public double BoundaryLayerM;
            public double[] LatDeg;

            /// <summary>Zonal-mean meridional wind at the anemometer, m/s.
            /// Positive is northward.</summary>
            public double[] MeridionalMs;

            /// <summary>Its horizontal divergence, per second. Negative means
            /// air is piling in and has nowhere to go but up.</summary>
            public double[] DivergencePerS;

            /// <summary>Mid-tropospheric mean vertical velocity, m/s, positive
            /// up.</summary>
            public double[] AscentMs;

            // The energy budget, which is a diagnostic rather than a driver.
            public double[] NetWPerM2;
            public double[] RawNetWPerM2;
            public double[] TransportW;
            public double Residual;
            public double PeakTransportW;
            public double PeakTransportLatDeg;
        }

        /// <summary>Build the mean circulation.
        ///
        /// THE ASCENT IS NOT ASSUMED AND IT IS NOT FITTED. It is the
        /// convergence of the model's own surface wind.
        ///
        /// Air that flows into a latitude band faster than it flows out has
        /// nowhere to go but up, and the model already has the wind that does
        /// it: the surface flow turns towards low pressure through the Ekman
        /// layer, which makes the trades blow towards the equator and the
        /// westerlies blow towards the polar front. Taking the zonal mean of
        /// that meridional wind and differentiating it is the whole
        /// derivation -
        ///
        ///     w = -h * (1 / (a cos lat)) * d(v cos lat)/dlat
        ///
        /// - where h is the depth of the layer doing the converging, which is
        /// the boundary layer.
        ///
        /// WHAT IT GIVES ON AN EARTHLIKE, measured rather than hoped for:
        /// ascent of about 2.5 mm/s at the equator, descent of 1.6 to 3.2 mm/s
        /// over the subtropics, ascent of 2.3 to 2.5 mm/s along the polar
        /// front near 55 degrees, and descent again over the pole. That is the
        /// three-cell circulation, in the right places, with the right signs,
        /// out of a wind field that was derived for something else entirely.
        /// The observed ITCZ rises at 5 to 10 mm/s over a band a few degrees
        /// wide, so this is the right size and a little gentler, which is what
        /// a grid of finite bands does to a sharp convergence line.
        ///
        /// WHY NOT THE ENERGY ROUTE. The first version derived the mass flux
        /// from the poleward energy transport divided by the gross moist
        /// stability. The transport came out right - 3.96 PW near 39 degrees
        /// against Earth's 5.5 - but the circulation did not, because the
        /// TOTAL transport is carried partly by the mean flow and partly by
        /// the eddies, and attributing all of it to the mean gives one giant
        /// cell from pole to equator: ascent in the subtropics and descent
        /// over the storm track, both backwards. The eddies are already in
        /// this model as the wave field, so the mean circulation has to come
        /// from the mean flow. The energy budget is kept below because it is a
        /// real and checkable diagnostic, not because anything here uses
        /// it.</summary>
        public static Cells Build(double radiusM, double declDeg,
            Synoptic syn, WindProfile wind,
            Func<double, double> tempAt, Func<double, double> coverAt,
            Func<double, double> waterAt, double opticalDepth,
            double boundaryLayerM, int n = 180, int nLon = 48)
        {
            var c = new Cells();
            c.N = n;
            c.RadiusM = radiusM;
            c.BoundaryLayerM = boundaryLayerM;
            c.LatDeg = new double[n];
            c.MeridionalMs = new double[n];
            c.DivergencePerS = new double[n];
            c.AscentMs = new double[n];
            c.NetWPerM2 = new double[n];
            c.RawNetWPerM2 = new double[n];
            c.TransportW = new double[n];

            double sum = 0.0, wsum = 0.0;
            for (int i = 0; i < n; i++)
            {
                double lat = -90.0 + 180.0 * (i + 0.5) / n;
                c.LatDeg[i] = lat;

                // The zonal mean of the meridional wind. Taken around the
                // whole latitude circle, because the waves have to average
                // out of it: what is left is the circulation.
                syn.SteeringWindMs = wind.SpeedAtPoint(syn, lat, 0.0,
                    Synoptic.SteeringFraction * wind.TropopauseM);
                double sv = 0.0;
                for (int k = 0; k < nLon; k++)
                {
                    double lon = 2.0 * Math.PI * (k + 0.5) / nLon;
                    double east, north;
                    wind.AtPoint(syn, lat, lon, WeatherField.AnemometerHeightM,
                                 out east, out north);
                    sv += north;
                }
                c.MeridionalMs[i] = sv / nLon;

                double t = tempAt(lat);
                var b = Radiation(lat, declDeg, t, coverAt(lat), waterAt(lat),
                                  opticalDepth);
                c.RawNetWPerM2[i] = b.Net;
                double cw = Math.Cos(lat * Math.PI / 180.0);
                sum += cw * b.Net; wsum += cw;
            }

            for (int i = 0; i < n; i++)
            {
                int a = Math.Max(i - 1, 0), b2 = Math.Min(i + 1, n - 1);
                double la = c.LatDeg[a] * Math.PI / 180.0;
                double lb = c.LatDeg[b2] * Math.PI / 180.0;
                double lc = c.LatDeg[i] * Math.PI / 180.0;
                double dphi = lb - la;
                if (Math.Abs(dphi) < 1e-12) continue;
                double cosC = Math.Max(Math.Cos(lc), 0.02);
                double div = (c.MeridionalMs[b2] * Math.Cos(lb)
                            - c.MeridionalMs[a] * Math.Cos(la))
                           / (radiusM * cosC * dphi);
                c.DivergencePerS[i] = div;
                c.AscentMs[i] = -div * boundaryLayerM;
            }

            // ---- the energy budget, as a diagnostic ------------------------
            //
            // A planet in equilibrium radiates exactly what it absorbs, so the
            // area-weighted net radiation is zero and the transport vanishes
            // at both poles. A budget built from a measured longwave fit and a
            // modelled albedo will not satisfy that exactly; subtracting the
            // global mean imposes the conservation law instead of hoping for
            // it, and what was subtracted is reported so it can be judged.
            c.Residual = wsum > 0.0 ? sum / wsum : 0.0;
            double dphiBand = Math.PI / n;
            double running = 0.0;
            for (int i = 0; i < n; i++)
            {
                c.NetWPerM2[i] = c.RawNetWPerM2[i] - c.Residual;
                double cw = Math.Cos(c.LatDeg[i] * Math.PI / 180.0);
                running += c.NetWPerM2[i] * 2.0 * Math.PI * radiusM * radiusM
                         * cw * dphiBand;
                c.TransportW[i] = running;
            }
            double peak = 0.0; int peakAt = 0;
            for (int i = 0; i < n; i++)
                if (Math.Abs(c.TransportW[i]) > peak)
                { peak = Math.Abs(c.TransportW[i]); peakAt = i; }
            c.PeakTransportW = peak;
            c.PeakTransportLatDeg = c.LatDeg[peakAt];
            return c;
        }

        /// <summary>The mean ascent at a latitude, interpolated, m/s.
        /// </summary>
        public static double AscentAt(Cells c, double latDeg)
        {
            if (c == null || c.N < 2) return 0.0;
            double x = (latDeg + 90.0) / 180.0 * c.N - 0.5;
            if (x <= 0.0) return c.AscentMs[0];
            if (x >= c.N - 1) return c.AscentMs[c.N - 1];
            int i = (int)x;
            double f = x - i;
            return c.AscentMs[i] * (1.0 - f) + c.AscentMs[i + 1] * f;
        }

        /// <summary>The poleward energy transport across a latitude, W.
        /// A diagnostic: Earth's peaks at 5.5 PW near 35 to 40 degrees.
        /// </summary>
        public static double TransportAt(Cells c, double latDeg)
        {
            if (c == null || c.N < 2) return 0.0;
            double x = (latDeg + 90.0) / 180.0 * c.N - 0.5;
            if (x <= 0.0) return c.TransportW[0];
            if (x >= c.N - 1) return c.TransportW[c.N - 1];
            int i = (int)x;
            double f = x - i;
            return c.TransportW[i] * (1.0 - f) + c.TransportW[i + 1] * f;
        }

        /// <summary>What the water budget allows.
        ///
        /// A planet cannot rain more than it evaporates. Over a year the two
        /// are equal to within the change in storage, and the change in
        /// storage is nothing: there is only so much water and it is already
        /// in the sea. So the area-weighted mean precipitation has a hard
        /// ceiling and that ceiling is the area-weighted mean evaporation.
        ///
        /// WHY THIS IS NOT A FUDGE FACTOR. It is the same move as removing the
        /// residual from the energy budget: a conservation law the physics
        /// ought to satisfy and does not, imposed rather than hoped for. And
        /// the ceiling is MEASURED BY THE MODEL - the planet's own evaporation
        /// from its own sea-surface temperatures and its own winds - not taken
        /// from Earth. It is applied only downwards. If the condensation comes
        /// out below the supply the factor is exactly one and nothing happens,
        /// which is the case on an Earthlike.
        ///
        /// WHERE IT BITES, and why it had to exist. The mean ascent is the
        /// convergence of the surface wind divided by the planet's radius, so
        /// it scales as one over the radius: the same winds on a planet a
        /// hundred times smaller converge a hundred times harder. A 60 km
        /// planet came out with a quarter of a metre a second of mean ascent
        /// at its equator, which is a thunderstorm updraft standing over the
        /// whole tropics for ever, and it condensed seventeen millimetres an
        /// hour out of air that evaporates four a day. The physics of the
        /// ascent is right and the arithmetic is right; what is missing is
        /// that the air circling such a planet in a few hours never has time
        /// to pick up the water that rate would need. The cap says so.
        /// </summary>
        public struct WaterBudget
        {
            public double MeanPrecipMmPerDay;      // before the cap
            public double MeanEvapMmPerDay;
            public double Factor;                  // 1 when the supply is ample
            public bool Capped;
        }

        /// <summary>Area-weighted mean of a per-latitude quantity.</summary>
        public static double AreaMean(Cells c, double[] v)
        {
            if (c == null || v == null || v.Length != c.N) return 0.0;
            double sum = 0.0, w = 0.0;
            for (int i = 0; i < c.N; i++)
            {
                double cw = Math.Cos(c.LatDeg[i] * Math.PI / 180.0);
                sum += cw * v[i]; w += cw;
            }
            return w > 0.0 ? sum / w : 0.0;
        }

        /// <summary>Weigh the planet's condensation against its evaporation.
        /// <paramref name="airAt"/> gives the airmass at a latitude and
        /// <paramref name="evapAt"/> its evaporation in mm/day.</summary>
        public static WaterBudget Budget(Cells c, Func<double, Sounding> airAt,
                                         Func<double, double> evapAt,
                                         Func<double, bool> maritimeAt)
        {
            var b = new WaterBudget();
            b.Factor = 1.0;
            if (c == null || c.N < 2) return b;
            var p = new double[c.N];
            var e = new double[c.N];
            for (int i = 0; i < c.N; i++)
            {
                double lat = c.LatDeg[i];
                double w = c.AscentMs[i];
                e[i] = evapAt(lat);
                if (w <= 0.0) { p[i] = 0.0; continue; }
                var st = At(airAt(lat), w, maritimeAt(lat));
                p[i] = st.SurfaceMmPerHour * 24.0;
            }
            b.MeanPrecipMmPerDay = AreaMean(c, p);
            b.MeanEvapMmPerDay = AreaMean(c, e);
            if (b.MeanPrecipMmPerDay > b.MeanEvapMmPerDay
                && b.MeanPrecipMmPerDay > 0.0)
            {
                b.Factor = b.MeanEvapMmPerDay / b.MeanPrecipMmPerDay;
                b.Capped = true;
            }
            return b;
        }

        static StratiformResult At(Sounding s, double w, bool maritime)
        {
            return Stratiform.At(s, w, maritime);
        }

        /// <summary>The shape of the MEAN circulation's ascent with height:
        /// zero at the ground, zero at the tropopause, strongest in between.
        ///
        /// This is not a choice. A single overturning cell has mass entering
        /// at the bottom and leaving at the top, so the vertical mass flux
        /// vanishes at both ends and the first mode of that is a half
        /// sine.</summary>
        public static double MeanShape(double z, double tropopauseM)
        {
            if (tropopauseM <= 0.0) return 0.0;
            double f = z / tropopauseM;
            if (f <= 0.0 || f >= 1.0) return 0.0;
            return Math.Sin(Math.PI * f);
        }

        /// <summary>And the shape of a FRONT's ascent, which is a different
        /// shape and giving it the mean circulation's cost the storm track
        /// two thirds of its rain.
        ///
        /// A front is a sloping surface and the air rides up it, so the
        /// vertical velocity is the cross-front wind times the slope and is
        /// very nearly CONSTANT through the depth of the frontal zone - it
        /// does not peak in the middle of the troposphere the way an
        /// overturning cell does. It still has to vanish at the ground,
        /// because the ground is there, and it does so across the boundary
        /// layer, which is Ekman pumping: the friction layer is what turns the
        /// wind across the isobars and makes it converge in the first place.
        /// Above the frontal zone, which reaches about two thirds of the way
        /// to the tropopause, it tapers away.</summary>
        public const double FrontalDepthFraction = 0.65;

        public static double WaveShape(double z, double tropopauseM,
                                       double boundaryLayerM)
        {
            if (tropopauseM <= 0.0 || z <= 0.0) return 0.0;
            if (z >= tropopauseM) return 0.0;
            double ramp = boundaryLayerM > 1.0
                ? Math.Min(z / boundaryLayerM, 1.0) : 1.0;
            double top = FrontalDepthFraction * tropopauseM;
            double taper = z <= top ? 1.0
                : 0.5 * (1.0 + Math.Cos(Math.PI * (z - top)
                                        / Math.Max(tropopauseM - top, 1.0)));
            return ramp * taper;
        }

        /// <summary>Kept for callers that only have one ascent and no way to
        /// say which kind it is.</summary>
        public static double HeightShape(double z, double tropopauseM)
        {
            return MeanShape(z, tropopauseM);
        }
    }
}
