// EVERYTHING ONE SCREEN NEEDS, IN ONE OBJECT, BUILT ONCE.
//
// Five pages, up to sixteen screens in a cockpit, and a forecast that costs
// about 350 ms from cold: the model must be asked once and the answer handed
// round. This is that answer. It is also the only thing the layouts in
// WeatherFace.cs are allowed to read, which is why they can be built and
// measured with no game assemblies at all.
//
// The CLOCK is a single number. DayNumber carries both the day count and the
// time of day as its fraction, so there is nothing for a date and a clock to
// disagree about - a bug this project has already had once, when a fractional
// day was turned into a date without flooring it first and 14 July ran for two
// days.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    public sealed class WeatherFrame
    {
        public bool Valid;
        public string Why = "not built";

        public double LatDeg, LonRad;
        public double DayNumber;          // whole part is the day, fraction the time
        public double YearDays, ObliquityDeg;
        public int LoopYears;
        public double PlanetRadiusM, DayLengthSeconds;
        public string PlanetName = "";
        public double OpenWaterFraction;

        public PlanetDate Date;
        public HourOutlook Now;
        public List<HourOutlook> Hourly = new List<HourOutlook>();
        public List<DayOutlook> Daily = new List<DayOutlook>();

        /// <summary>Sunrise and sunset as a fraction of the day, or -1 when the
        /// sun does not do that here today. A polar screen in midwinter has
        /// neither, and must say so rather than print a time it has not got.
        /// </summary>
        public double SunriseFraction = -1.0, SunsetFraction = -1.0;

        public bool PolarDay { get { return SunriseFraction < 0.0 && Now.SunElevationSin > 0.0; } }
        public bool PolarNight { get { return SunriseFraction < 0.0 && Now.SunElevationSin <= 0.0; } }

        public double DayFraction { get { return DayNumber - Math.Floor(DayNumber); } }

        /// <summary>"45.0N", or "12.3S".</summary>
        public string Place
        {
            get
            {
                return Math.Abs(LatDeg).ToString("F1")
                     + (LatDeg >= 0.0 ? "N" : "S");
            }
        }

        /// <summary>Sun elevation in degrees, which is what a screen shows.
        /// </summary>
        public double SunElevationDeg
        {
            get
            {
                double s = Now.SunElevationSin;
                if (s > 1.0) s = 1.0; if (s < -1.0) s = -1.0;
                return Math.Asin(s) * 180.0 / Math.PI;
            }
        }

        /// <summary>The whole frame, from the place and the clock. HOURS and
        /// DAYS are the counts the pages draw: twelve two-hourly steps and five
        /// days. Both are arguments rather than constants so a test can ask for
        /// a short one.</summary>
        public static WeatherFrame Build(double latDeg, double lonRad,
            double dayNumber, double openWaterFraction, double waterTempC,
            double yearDays, double obliquityDeg, int loopYears,
            WindProfile wind, ForecastContext ctx,
            int hours, double hourStep, int days, double dayStep)
        {
            var f = new WeatherFrame();
            try
            {
                f.LatDeg = latDeg;
                f.LonRad = lonRad;
                f.DayNumber = dayNumber;
                f.YearDays = yearDays > 1.0 ? yearDays : Calendar.DefaultYearDays;
                f.ObliquityDeg = obliquityDeg;
                f.LoopYears = loopYears;
                f.OpenWaterFraction = openWaterFraction;
                f.PlanetRadiusM = ctx.PlanetRadiusM;
                f.DayLengthSeconds = ctx.DayLengthSeconds;

                f.Date = Calendar.At(dayNumber, f.DayFraction, latDeg,
                                      f.YearDays, obliquityDeg);
                f.Now = Forecast.At(0.0, latDeg, lonRad, dayNumber,
                            openWaterFraction, waterTempC, f.YearDays,
                            obliquityDeg, wind, ctx);
                f.Hourly = Forecast.Hourly(hours, hourStep, latDeg, lonRad,
                               dayNumber, openWaterFraction, waterTempC,
                               f.YearDays, obliquityDeg, wind, ctx);
                f.Daily = Forecast.Daily(days, dayStep, latDeg, lonRad,
                              dayNumber, openWaterFraction, waterTempC,
                              f.YearDays, obliquityDeg, wind, ctx);

                double rise, set;
                Calendar.SunTimes(latDeg, f.Date.DeclinationDeg, out rise,
                                   out set);
                f.SunriseFraction = rise;
                f.SunsetFraction = set;
                f.Valid = true;
                f.Why = "";
            }
            catch (Exception e)
            {
                f.Valid = false;
                f.Why = e.Message;
            }
            return f;
        }

        /// <summary>The warmest and coldest of the five days, for a chart that
        /// has to put them all on one scale. Widened to at least ten degrees so
        /// a flat week does not get a wildly exaggerated bar.</summary>
        public void DayRange(out double lo, out double hi)
        {
            lo = double.MaxValue; hi = double.MinValue;
            for (int i = 0; i < Daily.Count; i++)
            {
                if (Daily[i].MinTempC < lo) lo = Daily[i].MinTempC;
                if (Daily[i].MaxTempC > hi) hi = Daily[i].MaxTempC;
            }
            if (lo > hi) { lo = 0.0; hi = 10.0; }
            double mid = (lo + hi) * 0.5;
            if (hi - lo < 10.0) { lo = mid - 5.0; hi = mid + 5.0; }
        }

        public void HourRange(out double lo, out double hi)
        {
            lo = Now.TempC; hi = Now.TempC;
            for (int i = 0; i < Hourly.Count; i++)
            {
                if (Hourly[i].TempC < lo) lo = Hourly[i].TempC;
                if (Hourly[i].TempC > hi) hi = Hourly[i].TempC;
            }
            double mid = (lo + hi) * 0.5;
            if (hi - lo < 8.0) { lo = mid - 4.0; hi = mid + 4.0; }
        }

        /// <summary>The heaviest rain in the next twelve hours, for the rain
        /// columns' scale. Floored at light rain so a dry day's rounding noise
        /// is not drawn as a downpour.</summary>
        public double PeakHourRain()
        {
            double m = Forecast.LightRainMmPerHour;
            for (int i = 0; i < Hourly.Count; i++)
                if (Hourly[i].RainMmPerHour > m) m = Hourly[i].RainMmPerHour;
            return m;
        }

        public double PeakHourWind()
        {
            double m = 1.0;
            for (int i = 0; i < Hourly.Count; i++)
                if (Hourly[i].WindSpeedMs > m) m = Hourly[i].WindSpeedMs;
            return m;
        }
    }
}
