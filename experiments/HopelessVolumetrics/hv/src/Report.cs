// The forecast as lines of text, narrow enough to read on an LCD.
//
// IN src/ RATHER THAN IN THE PLUGIN, so the test suite can check the wording
// and the widths with no game assemblies at all. A screen that prints "clear"
// when it is raining is as wrong as a model that rains when it should not, and
// it should be caught the same way.
//
// TWENTY-FIVE CHARACTERS IS THE BUDGET. A Space Engineers LCD at a font size
// anyone can read from a cockpit fits about that, and a layout that needs sixty
// is a layout nobody reads. Every line here is built to it and the tests check
// it, because "it looked fine on my 4K monitor" is how unreadable screens
// happen.
using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessVolumetrics
{
    public class WeatherReport
    {
        public string Clock;
        public string DateLine;
        public string PlaceLine;
        public string SunLine;
        public string NowTemp;
        public string NowSky;
        public string NowWind;
        public double DayNumber;
        public int LoopYears;
        public List<string> HourLines = new List<string>();
        public List<string> DayLines = new List<string>();

        /// <summary>Width an LCD can show at a readable size.</summary>
        public const int Columns = 25;

        /// <summary>Every line, for a test to measure.</summary>
        public IEnumerable<string> AllLines()
        {
            yield return Clock + "  " + DateLine;
            yield return PlaceLine;
            yield return SunLine;
            yield return NowTemp;
            yield return NowSky;
            yield return NowWind;
            foreach (var h in HourLines) yield return h;
            foreach (var d in DayLines) yield return d;
        }
    }

    public static class Report
    {
        /// <summary>Cloud cover in EIGHTHS, which is how cloud amount is
        /// actually reported and written on every real observation. "6/8" says
        /// more in three characters than "0.74" does in four.</summary>
        public static string Oktas(double cover)
        {
            int o = (int)Math.Round(Math.Min(Math.Max(cover, 0.0), 1.0) * 8.0);
            return o + "/8";
        }

        /// <summary>A compass point from a heading. Sixteen of them, because
        /// eight is too coarse to tell a wind shift and thirty-two is more
        /// precision than the model has.</summary>
        public static readonly string[] Compass = {
            "E", "ENE", "NE", "NNE", "N", "NNW", "NW", "WNW",
            "W", "WSW", "SW", "SSW", "S", "SSE", "SE", "ESE"
        };

        /// <summary>The direction a wind blows FROM, which is the meteorological
        /// convention and the opposite of the vector. A screen that says a
        /// northerly is blowing south has got it backwards, and everyone who
        /// sails or flies will notice.</summary>
        public static string WindFrom(double headingRad)
        {
            double from = headingRad + Math.PI;
            int i = (int)Math.Round(from / (2.0 * Math.PI) * 16.0) & 15;
            return Compass[i];
        }

        /// <summary>Beaufort force, because it says what a wind DOES rather
        /// than what it measures. The thresholds are the scale's own, in m/s.
        /// </summary>
        public static readonly double[] BeaufortMs =
            { 0.5, 1.5, 3.3, 5.5, 8.0, 10.8, 13.9, 17.2, 20.7, 24.5, 28.4,
              32.6 };

        public static int Beaufort(double speedMs)
        {
            for (int i = 0; i < BeaufortMs.Length; i++)
                if (speedMs < BeaufortMs[i]) return i;
            return 12;
        }

        /// <summary>Build the whole report.</summary>
        public static WeatherReport Build(double latDeg, double dayNumber,
            double yearDays, double obliquityDeg, int loopYears,
            HourOutlook now, List<HourOutlook> hourly,
            List<DayOutlook> daily)
        {
            double dayFraction = dayNumber - Math.Floor(dayNumber);
            var r = new WeatherReport();
            var date = Calendar.At(dayNumber, dayFraction, latDeg, yearDays,
                                    obliquityDeg);
            r.DayNumber = dayNumber;
            r.LoopYears = loopYears;
            r.Clock = Calendar.ClockString(dayFraction);
            r.DateLine = Calendar.ShortDate(date) + " " + date.SeasonName;
            r.PlaceLine = string.Format("{0:F1}{1}  sun {2:F0} deg",
                Math.Abs(latDeg), latDeg >= 0.0 ? "N" : "S",
                Math.Asin(Math.Max(Math.Min(now.SunElevationSin, 1.0), -1.0))
                * 180.0 / Math.PI);

            double rise, set;
            Calendar.SunTimes(latDeg, date.DeclinationDeg, out rise, out set);
            r.SunLine = rise < 0.0 || set < 0.0
                ? (now.SunElevationSin > 0.0 ? "sun never sets"
                                              : "sun never rises")
                : "up " + Calendar.ClockString(rise)
                  + "  dn " + Calendar.ClockString(set);

            r.NowTemp = string.Format("{0,5:F1}C  dew {1,5:F1}C",
                now.TempC, now.DewPointC);
            r.NowSky = string.Format("cloud {0}  base {1:F0}m",
                Oktas(now.CloudCover), now.CloudBaseM);
            string rain = now.RainMmPerHour >= 0.05
                ? string.Format("{0:F1}mm/h", now.RainMmPerHour) : "dry";
            r.NowWind = string.Format("{0,4:F1}m/s {1,-3} F{2}  {3}",
                now.WindSpeedMs, WindFrom(now.WindHeadingRad),
                Beaufort(now.WindSpeedMs), rain);

            if (hourly != null)
                foreach (var h in hourly)
                {
                    if (h.HoursAhead <= 0.0) continue;
                    r.HourLines.Add(string.Format("{0}{1,5:F0}C {2} {3,4:F1}m/s{4}",
                        Calendar.ClockString(h.DayFraction), h.TempC,
                        Oktas(h.CloudCover), h.WindSpeedMs,
                        h.Storm ? " T" : (h.RainMmPerHour >= 0.05 ? " r"
                                                                   : "")));
                }

            if (daily != null)
                foreach (var d in daily)
                {
                    // TWENTY-FIVE COLUMNS, counted rather than eyeballed:
                    // six for the date, a space, SEVEN for the two
                    // temperatures and the slash between them, a space, and
                    // ten for the words. Counted wrong twice - twenty-eight
                    // first, then twenty-six, because I called the
                    // temperature field six characters when the slash makes
                    // it seven. A test now measures every line.
                    string dline = (Calendar.MonthShort[
                        Math.Max(d.Date.Month - 1, 0)] + " "
                        + d.Date.DayOfMonth);
                    if (dline.Length > 6) dline = dline.Substring(0, 6);
                    string words = d.Summary.Length > 10
                        ? d.Summary.Substring(0, 10) : d.Summary;
                    r.DayLines.Add(string.Format("{0,-6} {1,3:F0}/{2,3:F0}"
                        + " {3,-10}", dline, d.MaxTempC, d.MinTempC, words));
                }
            return r;
        }
    }
}
