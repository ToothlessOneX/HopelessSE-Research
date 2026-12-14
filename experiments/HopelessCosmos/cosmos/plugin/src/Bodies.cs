// HOPELESS COSMOS -- THE BODIES' NUMBERS.
//
// Real values: NASA NSSDCA Planetary Fact Sheet (https://nssdc.gsfc.nasa.gov/planetary/factsheet/index.html, read 2026-11-07):
//   length of day (h, solar), orbital period (days), obliquity to orbit (deg); and the Sun Fact Sheet
//   (https://nssdc.gsfc.nasa.gov/planetary/factsheet/sunfact.html, read 2026-11-07).
// Scaling (overlord, 2026-11-07, vault Inbox/hopeless-cosmos-2026-11-07.md):
//   DAY:  an Earth-like day = 2 h of game time (the game's own sun period, Star System world: SunRotationIntervalMinutes 120);
//         every other day keeps its real ratio to Earth's 24.0 h.
//   YEAR: an Earth-like year = 36 game days (overlord accepted); every other year keeps its real ratio to Earth's 365.2 days.
//   SUN:  1,000 km across, the Earth-like planet's orbit 20,000 km from it: a 2.9 deg disc from there (real 0.53, game 4.58).
//         GAME CHOICE (overlord: "whatever makes sense"): the biggest body in the system, distances in the game's range.
using System;
using System.Collections.Generic;

namespace HopelessCosmos
{
    public sealed class Profile
    {
        public string Real;                  // the real body the numbers come from ("" = GAME CHOICE)
        public double DayHours, YearDays, TiltDeg; public bool Retrograde;
        public string Note = "";
    }

    public static class Bodies
    {
        // ---- scale ----
        public const double EarthDayGameSeconds = 2 * 3600.0;                       // overlord + the game's 120 min
        public const double EarthYearGameDays = 36;                                 // overlord, 2026-11-07
        public const double EarthDayHours = 24.0, EarthYearDays = 365.2;            // NASA fact sheet
        public static double DaySeconds(double realHours) { return EarthDayGameSeconds * realHours / EarthDayHours; }
        public static double YearSeconds(double realDays) { return EarthYearGameDays * EarthDayGameSeconds * realDays / EarthYearDays; }

        // ---- the sun ----
        public const double SunDiameter = 1000e3;                                   // m, GAME CHOICE (see top)
        public const double EarthLikeOrbit = 20000e3;                               // m, GAME CHOICE (see top)
        public const double RealSunRadius = 695700e3, RealSunMass = 1.9884e30, RealSunLuminosity = 3.828e26, RealSunTeff = 5772;   // NASA

        // ---- the real bodies (NASA metric table: day h, orbital period days, obliquity deg; a negative rotation period = retrograde) ----
        public static readonly Dictionary<string, Profile> Real = new Dictionary<string, Profile>(StringComparer.OrdinalIgnoreCase)
        {
            { "Mercury", new Profile { Real = "Mercury", DayHours = 4222.6, YearDays = 88.0,   TiltDeg = 0.034 } },
            { "Venus",   new Profile { Real = "Venus",   DayHours = 2802.0, YearDays = 224.7,  TiltDeg = 2.6, Retrograde = true, Note = "obliquity 177.4 = 2.6 spinning backwards" } },
            { "Earth",   new Profile { Real = "Earth",   DayHours = 24.0,   YearDays = 365.2,  TiltDeg = 23.4 } },
            { "Moon",    new Profile { Real = "Moon",    DayHours = 708.7,  YearDays = 365.2,  TiltDeg = 6.7, Note = "goes round the sun with its planet: the planet's year" } },
            { "Mars",    new Profile { Real = "Mars",    DayHours = 24.7,   YearDays = 687.0,  TiltDeg = 25.2 } },
            { "Jupiter", new Profile { Real = "Jupiter", DayHours = 9.9,    YearDays = 4331,   TiltDeg = 3.1 } },
            { "Saturn",  new Profile { Real = "Saturn",  DayHours = 10.7,   YearDays = 10747,  TiltDeg = 26.7 } },
            { "Uranus",  new Profile { Real = "Uranus",  DayHours = 17.2,   YearDays = 30589,  TiltDeg = 82.2, Retrograde = true, Note = "obliquity 97.8 = 82.2 spinning backwards" } },
            { "Neptune", new Profile { Real = "Neptune", DayHours = 16.1,   YearDays = 59800,  TiltDeg = 28.3 } },
        };

        /// <summary>The game's own planets (by generator name) to a real body's numbers. Bodies with no real twin take Earth's
        /// numbers and say so (GAME CHOICE) until the overlord picks.</summary>
        public static readonly Dictionary<string, string> GameToReal = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "EarthLike", "Earth" }, { "Mars", "Mars" }, { "Moon", "Moon" },
        };

        public static Profile For(string generator, out string why)
        {
            string real; Profile p;
            if (generator != null && GameToReal.TryGetValue(generator, out real) && Real.TryGetValue(real, out p)) { why = "NASA " + real; return p; }
            if (generator != null && Real.TryGetValue(generator, out p)) { why = "NASA " + generator; return p; }
            why = "GAME CHOICE: no real twin yet, Earth's numbers";
            return Real["Earth"];
        }
    }
}
