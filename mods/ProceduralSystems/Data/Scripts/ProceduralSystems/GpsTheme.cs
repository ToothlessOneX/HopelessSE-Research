using System;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// Available GPS color themes.
    /// Add new values here and implement them in GpsThemeEngine.ColorFor().
    /// </summary>
    public enum GpsTheme
    {
        /// <summary>
        /// Warm-to-cold hue ramp from inner to outer orbit.
        /// Inner planets are orange-red, outer are blue-white.
        /// Moons are a dimmed version of their parent's color.
        /// This is the original behavior.
        /// </summary>
        Temperature,

        /// <summary>
        /// All markers use a single configurable color.
        /// Moons are dimmed by MonochromeMoonDimFactor.
        /// </summary>
        Monochrome,

        /// <summary>
        /// Planets are colored by generator type (biome).
        /// EarthLike = green, Mars/desert = orange, ice = cyan, alien = purple, etc.
        /// Unknown generators fall back to grey.
        /// Moons are dimmed.
        /// </summary>
        Biome,
    }

    /// <summary>
    /// Marker categories a player can switch on or off.
    ///
    /// Flags rather than four booleans so the whole preference is one value to
    /// store, send and print.
    /// </summary>
    [Flags]
    public enum MarkerKinds
    {
        None    = 0,
        Planets = 1,
        Moons   = 2,
        Belts   = 4,
        Star    = 8,
        All     = Planets | Moons | Belts | Star,
    }


    /// <summary>
    /// Calculates GPS marker colors for a given theme.
    /// Pure static functions -- no game API, no state, easy to unit-test.
    /// </summary>
    /// <summary>Biome palette entry -- C#6-safe replacement for a value tuple.</summary>
    public struct BiomePaletteEntry
    {
        public readonly string Prefix;
        public readonly Color  Color;
        public BiomePaletteEntry(string prefix, Color color) { Prefix = prefix; Color = color; }
    }

    public static class GpsThemeEngine
    {
        // ---- Monochrome defaults ------------------------------------------

        public static readonly Color DefaultMonochromeColor = new Color(220, 220, 220);
        public const float MonochromeMoonDimFactor = 0.55f;

        // ---- Temperature defaults ----------------------------------------

        // Matches the original generator ramp.
        private static readonly Color TempInner = new Color(255, 140, 80);
        private static readonly Color TempOuter = new Color(135, 200, 245);
        private const float TempMoonDimFactor = 0.60f;

        // ---- Biome palette -----------------------------------------------

        // Keyed on lowercase generator subtype prefix so partial matches work
        // (e.g. "earthlike_apex" still matches "earthlike").
        // Order matters: matching is StartsWith, first hit wins. The
        // ProcSys_ entries must precede nothing in particular, but they must
        // BE HERE -- without them every procedural archetype falls through to
        // BiomeFallback and the whole Biome theme renders grey for exactly
        // the planets that are most worth distinguishing.
        //
        // Colours are chosen to sit near their inherited stock planet so the
        // theme still reads as "what kind of world is this".
        private static readonly BiomePaletteEntry[] BiomePalette =
        {
            new BiomePaletteEntry("procsys_terminator",  new Color(235, 150, 90)),  // ember, one face burnt and one frozen
            new BiomePaletteEntry("procsys_spire",       new Color(190, 175, 225)), // pale violet, silica towers
            new BiomePaletteEntry("procsys_continental", new Color(95,  210, 110)), // green, inherits EarthLike
            new BiomePaletteEntry("procsys_archipelago", new Color(70,  190, 175)), // teal, ocean-heavy
            new BiomePaletteEntry("procsys_tectonic",    new Color(75,  200, 145)), // emerald-teal tectonic world
            new BiomePaletteEntry("procsys_highland",    new Color(150, 100, 205)), // violet, inherits Alien
            new BiomePaletteEntry("procsys_canyon",      new Color(205, 110, 60)),  // rust, inherits Mars
            new BiomePaletteEntry("procsys_cratered",    new Color(170, 170, 165)), // grey, inherits Moon
            new BiomePaletteEntry("procsys_shattered",   new Color(200, 140, 75)),  // ochre, inherits Pertam
            new BiomePaletteEntry("procsys_cinder",      new Color(225, 190, 80)),  // sulphur yellow, Io
            new BiomePaletteEntry("procsys_seam",        new Color(140, 135, 130)), // two-tone, so the mean of both
            new BiomePaletteEntry("procsys_fissure",     new Color(205, 235, 245)), // near-white, fresh ice
            new BiomePaletteEntry("procsys_floe",        new Color(160, 200, 215)), // pale nitrogen blue

            new BiomePaletteEntry("earthlike", new Color(80,  200, 90)),   // green
            new BiomePaletteEntry("mars",      new Color(210, 100, 50)),   // rust
            new BiomePaletteEntry("pertam",    new Color(200, 130, 60)),   // sandy orange
            new BiomePaletteEntry("alien",     new Color(160,  70, 200)),  // purple
            new BiomePaletteEntry("triton",    new Color(100, 180, 220)),  // pale blue
            new BiomePaletteEntry("europa",    new Color(180, 220, 240)),  // icy white-blue
            new BiomePaletteEntry("titan",     new Color(200, 170, 100)),  // hazy gold
            new BiomePaletteEntry("moon",      new Color(180, 180, 175)),  // grey-white
        };

        private static readonly Color BiomeFallback   = new Color(160, 160, 160);
        private const float BiomeMoonDimFactor = 0.55f;

        // ==================================================================
        //  Public API
        // ==================================================================

        /// <summary>
        /// Color for a primary planet.
        /// </summary>
        /// <param name="theme">Active theme.</param>
        /// <param name="orbitIndex">Zero-based position from the star (0 = innermost).</param>
        /// <param name="totalPrimaries">Total number of primary bodies.</param>
        /// <param name="generatorSubtype">The planet's generator SubtypeId.</param>
        /// <param name="monochromeColor">Used when theme is Monochrome.</param>
        public static Color ColorForPlanet(
            GpsTheme theme,
            int      orbitIndex,
            int      totalPrimaries,
            string   generatorSubtype,
            Color    monochromeColor)
        {
            switch (theme)
            {
                case GpsTheme.Temperature:
                    return TemperatureColor(orbitIndex, totalPrimaries);

                case GpsTheme.Monochrome:
                    return monochromeColor;

                case GpsTheme.Biome:
                    return BiomeColor(generatorSubtype);

                default:
                    return BiomeFallback;
            }
        }

        /// <summary>
        /// Color for a moon, derived from its parent's color.
        /// Always dimmer than the parent so the GPS list groups visually.
        /// </summary>
        public static Color ColorForMoon(GpsTheme theme, Color parentColor)
        {
            float dim = DimFactor(theme);
            return new Color(
                (byte)(parentColor.R * dim),
                (byte)(parentColor.G * dim),
                (byte)(parentColor.B * dim));
        }

        /// <summary>
        /// Parse a theme name from a user-facing string.
        /// Returns false if not recognised, so the caller can reply helpfully.
        /// </summary>
        public static bool TryParse(string input, out GpsTheme theme)
        {
            theme = GpsTheme.Temperature;
            if (string.IsNullOrWhiteSpace(input)) return false;

            switch (input.Trim().ToLowerInvariant())
            {
                case "temperature": case "temp":   theme = GpsTheme.Temperature; return true;
                case "monochrome":  case "mono":   theme = GpsTheme.Monochrome;  return true;
                case "biome":                      theme = GpsTheme.Biome;        return true;
                default: return false;
            }
        }

        public static string[] ThemeNames()
        {
            return new[] { "temperature (temp)", "monochrome (mono)", "biome" };
        }

        // ==================================================================
        //  Internals
        // ==================================================================

        private static Color TemperatureColor(int index, int total)
        {
            float t = total <= 1 ? 0f : (float)index / (total - 1);
            return new Color(
                (byte)Lerp(TempInner.R, TempOuter.R, t),
                (byte)Lerp(TempInner.G, TempOuter.G, t),
                (byte)Lerp(TempInner.B, TempOuter.B, t));
        }

        private static Color BiomeColor(string subtype)
        {
            if (string.IsNullOrWhiteSpace(subtype)) return BiomeFallback;
            string low = subtype.ToLowerInvariant();
            foreach (var entry in BiomePalette)
                if (low.StartsWith(entry.Prefix, StringComparison.Ordinal))
                    return entry.Color;
            return BiomeFallback;
        }

        private static float DimFactor(GpsTheme theme)
        {
            switch (theme)
            {
                case GpsTheme.Temperature: return TempMoonDimFactor;
                case GpsTheme.Monochrome:  return MonochromeMoonDimFactor;
                case GpsTheme.Biome:       return BiomeMoonDimFactor;
                default: return 0.55f;
            }
        }

        private static float Lerp(byte a, byte b, float t)
        {
            return a + (b - a) * t;
        }
    }
}
