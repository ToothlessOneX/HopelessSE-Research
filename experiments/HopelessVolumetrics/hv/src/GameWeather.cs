// OUR WEATHER, IN SPACE ENGINEERS' OWN VOCABULARY.
//
// The game ships a set of weather effects - particles, sounds, fog, lightning
// timings, modifiers for wind turbines and solar panels - as definitions in
// Content/Data/WeatherEffects.sbc. They are good. What is NOT good is how one
// gets chosen: MySectorWeatherComponent.CreateRandomWeather picks from the
// planet's list at random intervals, so a desert can have a thunderstorm and a
// pole can have a heat wave, and nothing that happens has anything to do with
// anything else that is happening.
//
// So the effects stay and the dice go. This file is the translation: a
// WeatherKind and an intensity in, the name of a vanilla weather effect out.
// It lives in src/ rather than in the plugin because it is a table of strings
// and a few rules, and a table of strings can be checked without a game.
//
// EVERY NAME HERE WAS READ OUT OF THE SHIPPED .sbc, not remembered. The
// vanilla set, in full: ColdFront, ExtremeCold, HeatWave, ExtremeHeat,
// LowWinds, HighWinds, FogLight, FogHeavy, RainLight, RainHeavy,
// ThunderstormLight, ThunderstormHeavy, Hailstorm, SnowLight, SnowHeavy, Dust,
// SandStormLight, SandStormHeavy, MarsStormLight, MarsStormHeavy, MarsSnow,
// ElectricStorm, and the Alien* set for the alien planet.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    /// <summary>Which family of weather effects a planet has. Read off the
    /// planet rather than guessed: an alien world's rain is AlienRainLight and
    /// asking it for RainLight gets nothing.</summary>
    public enum WeatherFamily { Earthlike, Alien, Mars, Barren }

    public static class GameWeather
    {
        /// <summary>No weather at all - a clear or merely cloudy sky, which in
        /// Space Engineers is the absence of a weather effect rather than one
        /// of them.</summary>
        public const string None = "";

        /// <summary>The name for a kind and an intensity, with the planet's
        /// family taken into account.
        ///
        /// A FALLBACK CHAIN, not one name, because no planet has all of them.
        /// The caller walks the list and takes the first the game accepts, so
        /// a Martian blizzard becomes MarsSnow and a barren moon's dust storm
        /// becomes plain Dust rather than nothing at all.</summary>
        public static List<string> Names(WeatherKind kind, double intensity,
                                         WeatherFamily family)
        {
            var list = new List<string>();
            bool heavy = intensity >= 0.5;
            switch (family)
            {
                case WeatherFamily.Alien:
                    AlienChain(list, kind, heavy);
                    break;
                case WeatherFamily.Mars:
                    MarsChain(list, kind, heavy);
                    break;
                default:
                    EarthChain(list, kind, heavy);
                    break;
            }
            return list;
        }

        static void EarthChain(List<string> l, WeatherKind k, bool heavy)
        {
            switch (k)
            {
                case WeatherKind.Fog:
                    Add(l, heavy ? "FogHeavy" : "FogLight", "FogLight");
                    break;
                case WeatherKind.Drizzle:
                    Add(l, "RainLight", "FogLight");
                    break;
                case WeatherKind.Rain:
                    Add(l, heavy ? "RainHeavy" : "RainLight", "RainLight");
                    break;
                case WeatherKind.HeavyRain:
                    Add(l, "RainHeavy", "RainLight");
                    break;
                case WeatherKind.Thunderstorm:
                    Add(l, heavy ? "ThunderstormHeavy" : "ThunderstormLight",
                        "ThunderstormLight", "RainHeavy");
                    break;
                case WeatherKind.SevereThunderstorm:
                    Add(l, "ThunderstormHeavy", "ThunderstormLight",
                        "RainHeavy");
                    break;
                case WeatherKind.Hail:
                    // The one case where the vanilla set is better than the
                    // model's word: Hailstorm exists and nothing else sounds
                    // like hail.
                    Add(l, "Hailstorm", "ThunderstormHeavy", "RainHeavy");
                    break;
                case WeatherKind.Snow:
                    Add(l, heavy ? "SnowHeavy" : "SnowLight", "SnowLight");
                    break;
                case WeatherKind.HeavySnow:
                    Add(l, "SnowHeavy", "SnowLight");
                    break;
                case WeatherKind.Blizzard:
                    // There is no blizzard effect, and heavy snow plus the
                    // high-wind effect is as close as the game gets.
                    Add(l, "SnowHeavy", "SnowLight", "HighWinds");
                    break;
                case WeatherKind.Sleet:
                    // Wet snow. Light snow looks much more like it than rain
                    // does.
                    Add(l, "SnowLight", "RainLight");
                    break;
                case WeatherKind.FreezingRain:
                    // The game has no freezing rain. It is rain, and the
                    // danger of it is not something a particle effect can
                    // show, so the model reports it and the sky shows rain.
                    Add(l, "RainLight", "RainHeavy");
                    break;
                case WeatherKind.DustStorm:
                    Add(l, heavy ? "SandStormHeavy" : "SandStormLight",
                        "SandStormLight", "Dust");
                    break;
                case WeatherKind.HighWind:
                    Add(l, "HighWinds", "LowWinds");
                    break;
            }
        }

        static void MarsChain(List<string> l, WeatherKind k, bool heavy)
        {
            switch (k)
            {
                case WeatherKind.Snow:
                case WeatherKind.HeavySnow:
                case WeatherKind.Blizzard:
                case WeatherKind.Sleet:
                    Add(l, "MarsSnow", "SnowLight");
                    break;
                case WeatherKind.DustStorm:
                case WeatherKind.HighWind:
                    Add(l, heavy ? "MarsStormHeavy" : "MarsStormLight",
                        "MarsStormLight", "Dust");
                    break;
                case WeatherKind.Fog:
                    Add(l, "MarsStormLight", "Dust");
                    break;
                default:
                    // A thin carbon dioxide atmosphere does not rain. Whatever
                    // the model says is falling, what a player sees on Mars is
                    // dust.
                    if (k != WeatherKind.Clear && k != WeatherKind.Cloudy
                        && k != WeatherKind.Overcast)
                        Add(l, "MarsStormLight", "Dust");
                    break;
            }
        }

        static void AlienChain(List<string> l, WeatherKind k, bool heavy)
        {
            switch (k)
            {
                case WeatherKind.Fog:
                    Add(l, heavy ? "AlienFogHeavy" : "AlienFogLight",
                        "AlienFogLight", "FogLight");
                    break;
                case WeatherKind.Drizzle:
                case WeatherKind.Rain:
                case WeatherKind.FreezingRain:
                case WeatherKind.Sleet:
                    Add(l, heavy ? "AlienRainHeavy" : "AlienRainLight",
                        "AlienRainLight", "RainLight");
                    break;
                case WeatherKind.HeavyRain:
                    Add(l, "AlienRainHeavy", "AlienRainLight", "RainHeavy");
                    break;
                case WeatherKind.Thunderstorm:
                case WeatherKind.SevereThunderstorm:
                case WeatherKind.Hail:
                    Add(l, heavy ? "AlienThunderstormHeavy"
                                 : "AlienThunderstormLight",
                        "AlienThunderstormLight", "ElectricStorm",
                        "ThunderstormLight");
                    break;
                case WeatherKind.Snow:
                case WeatherKind.HeavySnow:
                case WeatherKind.Blizzard:
                    Add(l, heavy ? "SnowHeavy" : "SnowLight", "SnowLight");
                    break;
                case WeatherKind.DustStorm:
                case WeatherKind.HighWind:
                    Add(l, heavy ? "AlienSandStormHeavy"
                                 : "AlienSandStormLight",
                        "AlienSandStormLight", "SandStormLight");
                    break;
            }
        }

        static void Add(List<string> l, params string[] names)
        {
            foreach (var n in names) if (!l.Contains(n)) l.Add(n);
        }

        /// <summary>Which family a planet belongs to, from its subtype name.
        /// Crude on purpose: the alternative is reading the planet's whole
        /// weather generator list, and a name that contains "mars" is a
        /// stronger signal than anything that could be got wrong there.
        /// </summary>
        public static WeatherFamily FamilyOf(string planetSubtype,
                                             bool hasAtmosphere)
        {
            if (!hasAtmosphere) return WeatherFamily.Barren;
            string n = (planetSubtype ?? "").ToLowerInvariant();
            if (n.Contains("mars")) return WeatherFamily.Mars;
            if (n.Contains("alien")) return WeatherFamily.Alien;
            return WeatherFamily.Earthlike;
        }

        /// <summary>How long, in seconds, a system like this one should sit
        /// over a place before the model is asked again.
        ///
        /// DERIVED FROM THE PLANET, not chosen: a weather system is about a
        /// quarter of the way round the planet across and it travels at the
        /// steering wind, so it takes that long to go past. On a 60 km world
        /// that is a few game hours; on an Earthlike it is days. Clamped at
        /// both ends so that nothing flickers and nothing gets stuck.
        /// </summary>
        public static double SystemSeconds(double planetRadiusM,
                                           double steeringWindMs,
                                           int waveNumber)
        {
            double circumference = 2.0 * Math.PI * Math.Max(planetRadiusM, 1.0);
            double width = circumference / Math.Max(waveNumber, 1);
            double speed = Math.Max(Math.Abs(steeringWindMs), 1.0);
            double t = width / speed;
            return Math.Min(Math.Max(t, 60.0), 21600.0);
        }

        /// <summary>The radius the effect should cover, metres. A weather cell
        /// is the size of the system that made it, and the game draws its
        /// particles within this of the player, so there is no point making it
        /// enormous: it is capped at something a player can actually be inside
        /// of.</summary>
        public static double SystemRadiusM(double planetRadiusM, int waveNumber)
        {
            double circumference = 2.0 * Math.PI * Math.Max(planetRadiusM, 1.0);
            double width = 0.25 * circumference / Math.Max(waveNumber, 1);
            return Math.Min(Math.Max(width, 2000.0), 60000.0);
        }
    }
}
