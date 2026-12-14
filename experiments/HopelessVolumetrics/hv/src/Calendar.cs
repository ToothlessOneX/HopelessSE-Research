// A calendar for a world that has not got one.
//
// WHAT IS PHYSICS HERE AND WHAT IS CONVENTION, because the two are mixed and
// the difference matters.
//
// PHYSICS: the day. Space Engineers rotates its sun on a configurable period,
// so day length is a real reading - MyVisualScriptLogicProvider
// .SunRotationGetDayLength() - and the day number is elapsed game time over
// it. That is a COUNT, which is exactly what David said: no calendar exists,
// but a count does.
//
// PHYSICS: the season. Give a planet a year length and an axial tilt and the
// subsolar latitude follows, and with it the jet, the three surface belts and
// the intertropical convergence zone - all of which this model already hangs
// off the subsolar latitude. DayCycle.SolarDeclinationDeg is that.
//
// CONVENTION: the months. A month is a human bookkeeping unit descended from
// the moon, and a Space Engineers planet has no moon. Twelve equal divisions
// of the year is no more derived than any other number; it is chosen because
// it is legible, and it is labelled as chosen. The MONTH NAMES likewise.
//
// CONVENTION, AND THE ONE WORTH ARGUING ABOUT: the year length. Nothing in the
// game supplies an orbit, so a year is a number somebody picks. 365 days is the
// default because it makes the seasons behave the way a player's intuition
// expects - a long slow swing - rather than because the planet has an orbit of
// that period. A world that wants a fast season sets a short year and gets one.
using System;

namespace HopelessVolumetrics
{
    /// <summary>A date on a planet, as a calendar would report it.</summary>
    public struct PlanetDate
    {
        public int Year;          // 1-based, like a calendar
        public int Month;         // 1-based
        public int DayOfMonth;    // 1-based
        public double DayOfYear;  // 0-based, fractional
        public double DayNumber;  // 0-based since the world began, fractional
        public double DayFraction; // 0 at midnight, 0.5 at local noon
        public double DeclinationDeg;
        public string MonthName;
        public string SeasonName;
    }

    public static class Calendar
    {
        /// <summary>Days in a year. CHOSEN - see the file comment. Nothing in
        /// Space Engineers supplies an orbit, so this is the one number a world
        /// has to be told.</summary>
        public const double DefaultYearDays = 365.0;

        /// <summary>Divisions of the year. Twelve, because it is legible, not
        /// because anything derives it: a month is a lunar unit and these
        /// planets have no moon.</summary>
        public const int MonthsPerYear = 12;

        /// <summary>Names for those divisions. Earth's, because the game's
        /// planets are Earthlike and a player reading a screen should not have
        /// to learn a new vocabulary to know whether to expect snow.</summary>
        public static readonly string[] MonthNames = {
            "January", "February", "March", "April", "May", "June",
            "July", "August", "September", "October", "November", "December"
        };

        public static readonly string[] MonthShort = {
            "Jan", "Feb", "Mar", "Apr", "May", "Jun",
            "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"
        };

        /// <summary>Season at a given declination and hemisphere.
        ///
        /// DERIVED, unlike the month. A season is which way the sun is leaning
        /// and how fast it is moving, so the four of them are the two zero
        /// crossings and the two extremes of the declination - and they come
        /// out opposite in the two hemispheres without being told to, because
        /// the sign of the latitude does it.</summary>
        public static readonly string[] SeasonNames =
            { "winter", "spring", "summer", "autumn" };

        /// <summary>Season at a date and a latitude. DERIVED - see
        /// DayCycle.SeasonIndex, which takes it from the quadrants of the
        /// declination cycle rather than by quartering the calendar, so the
        /// hemispheres come out opposite without being told.</summary>
        public static string Season(double dayOfYear, double yearDays,
                                     double latDeg, double obliquityDeg)
        {
            if (obliquityDeg <= 0.01) return "no seasons";
            return SeasonNames[DayCycle.SeasonIndex(dayOfYear, yearDays,
                                                     latDeg)];
        }

        /// <summary>Turn a day count into a date.
        ///
        /// The month lengths are the year divided twelve ways, so a 365-day
        /// year gives months of 30.4 days and the day-of-month runs 1 to 31.
        /// Deliberately NOT Earth's irregular month lengths: those encode
        /// Roman politics, and reproducing them on another planet would be
        /// imitating a historical accident rather than keeping a
        /// convention.</summary>
        public static PlanetDate At(double dayNumber, double dayFraction,
                                     double latDeg,
                                     double yearDays = DefaultYearDays,
                                     double obliquityDeg
                                         = DayCycle.EarthObliquityDeg)
        {
            var d = new PlanetDate();
            double y = Math.Max(yearDays, 1.0);
            double dn = Math.Max(dayNumber, 0.0);
            d.DayNumber = dn;
            d.DayFraction = dayFraction - Math.Floor(dayFraction);
            double years = dn / y;
            d.Year = (int)Math.Floor(years) + 1;
            d.DayOfYear = dn - Math.Floor(years) * y;
            // THE LABELS COME FROM THE WHOLE DAY, not the fractional one.
            // Month lengths are the year divided twelve ways, which is 30.417
            // days for a 365-day year - not an integer - so computing the
            // day-of-month from a fractional day-of-year lets two DIFFERENT
            // days carry the same label: day 195.58 and day 196.00 both came
            // out "14 July", and the five-day outlook printed its first date
            // twice. Flooring first gives every whole day its own name.
            double monthLen = y / MonthsPerYear;
            double whole = Math.Floor(d.DayOfYear);
            int m = (int)Math.Floor(whole / monthLen);
            if (m < 0) m = 0;
            if (m >= MonthsPerYear) m = MonthsPerYear - 1;
            d.Month = m + 1;
            d.MonthName = MonthNames[m];
            d.DayOfMonth = (int)(whole - Math.Floor(m * monthLen)) + 1;
            d.DeclinationDeg = DayCycle.SolarDeclinationDeg(d.DayOfYear, y,
                                                             obliquityDeg);
            d.SeasonName = Season(d.DayOfYear, y, latDeg, obliquityDeg);
            return d;
        }

        /// <summary>The clock as a readable time of day. Hours and minutes of
        /// the world's own day, however long that is - so a two-hour day still
        /// reads 00:00 to 23:59 and noon is still the middle of it.</summary>
        public static string ClockString(double dayFraction)
        {
            double f = dayFraction - Math.Floor(dayFraction);
            int mins = (int)Math.Round(f * 24.0 * 60.0);
            if (mins >= 24 * 60) mins -= 24 * 60;
            return string.Format("{0:00}:{1:00}", mins / 60, mins % 60);
        }

        /// <summary>A short date, for a screen with little room.</summary>
        public static string ShortDate(PlanetDate d)
        {
            return string.Format("{0} {1} Y{2}", d.DayOfMonth,
                                  MonthShort[Math.Max(d.Month - 1, 0)], d.Year);
        }

        /// <summary>Sunrise and sunset as day fractions, or -1 if the sun does
        /// not cross the horizon at all - which happens, and a polar screen
        /// should say so rather than print a time.</summary>
        public static void SunTimes(double latDeg, double declDeg,
                                     out double rise, out double set,
                                     int steps = 2880)
        {
            rise = -1.0; set = -1.0;
            for (int i = 0; i < steps; i++)
            {
                double f0 = (double)i / steps;
                double f1 = (double)(i + 1) / steps;
                double a = DayCycle.SinElevation(latDeg, declDeg, f0);
                double b = DayCycle.SinElevation(latDeg, declDeg, f1);
                if (a <= 0.0 && b > 0.0) rise = f1;
                if (a > 0.0 && b <= 0.0) set = f1;
            }
        }

        /// <summary>Hours of daylight, which is what a season actually feels
        /// like. Zero in a polar night and the whole day in a polar
        /// summer.</summary>
        public static double DaylightHours(double latDeg, double declDeg,
                                            int steps = 2880)
        {
            int up = 0;
            for (int i = 0; i < steps; i++)
                if (DayCycle.SinElevation(latDeg, declDeg,
                                           (i + 0.5) / steps) > 0.0) up++;
            return 24.0 * up / steps;
        }
    }
}
