// THE SKY, AS A GLYPH.
//
// Six to twelve rectangles each. There is no weather icon in Space Engineers
// to borrow and no sprite definition for a circle (see Screen.cs), so every
// one of these is composed: a sun is a disc and eight rays, a cloud is three
// discs on a slab, rain is three slanted hairlines, a bolt is three turned
// rectangles. A "disc" is a rosette of three squares at 0, 30 and 60 degrees,
// which is a twelve-sided polygon and reads as round at any size an LCD shows.
//
// WHICH GLYPH is not a matter of taste: the thresholds are the ones the model
// already uses to describe itself (Forecast.ClearSky, PartlyCloudy, Cloudy,
// LightRainMmPerHour, ModerateRainMmPerHour) and the storm test is the one
// HourOutlook.Storm uses. So the picture and the words can never disagree,
// because they are reading the same numbers through the same thresholds.
using System;

namespace HopelessVolumetrics
{
    public enum Sky
    {
        ClearDay, ClearNight, PartDay, PartNight, Cloudy, Overcast,
        Rain, Shower, Snow, Storm, Fog, Sleet
    }

    /// <summary>The colours of weather, which are an instrument convention and
    /// not the block's colour scheme: a rain bar has to be the blue one and a
    /// lightning count has to be the yellow one, or a glance at the screen
    /// tells you nothing. The CHROME - rules, labels, frames - takes the
    /// block's own ink (Hue.Foreground), so the app still looks like it belongs
    /// to the player's ship.</summary>
    public static class Pal
    {
        public const int Sun = 0xFFC84B;
        public const int Moon = 0xCFD8E6;
        public const int CloudLit = 0xD2DBE4;
        public const int CloudShade = 0x8A95A2;
        public const int CloudDark = 0x5D6773;
        public const int Rain = 0x5FA8E0;
        public const int Snow = 0xEAF2FA;
        public const int Bolt = 0xFFE066;
        public const int Warm = 0xE8714A;
        public const int Cool = 0x4FA3D1;
        public const int Freeze = 0x7FC8E8;
        public const int Night = 0x1B2430;
    }


    /// <summary>The eight colours a glyph is drawn in. A struct rather than
    /// constants so Colour=Mono can hand the same code a screen's own ink and
    /// get a legible monochrome glyph instead of a brown sun.</summary>
    public struct IconPal
    {
        public int Sun, Moon, CloudLit, CloudShade, CloudDark, Rain, Snow, Bolt;

        public static IconPal Colour()
        {
            var p = new IconPal();
            p.Sun = Pal.Sun; p.Moon = Pal.Moon;
            p.CloudLit = Pal.CloudLit; p.CloudShade = Pal.CloudShade;
            p.CloudDark = Pal.CloudDark;
            p.Rain = Pal.Rain; p.Snow = Pal.Snow; p.Bolt = Pal.Bolt;
            return p;
        }

        /// <summary>One ink, five values. The steps are wide on purpose: an LCD
        /// glows, and two greys eight per cent apart are one grey on a screen
        /// across a hangar.</summary>
        public static IconPal Mono(int ink)
        {
            var p = new IconPal();
            p.Sun = ink;
            p.Moon = Hue.Dim(ink, 0.85);
            p.CloudLit = Hue.Dim(ink, 0.92);
            p.CloudShade = Hue.Dim(ink, 0.62);
            p.CloudDark = Hue.Dim(ink, 0.40);
            p.Rain = Hue.Dim(ink, 0.75);
            p.Snow = ink;
            p.Bolt = ink;
            return p;
        }
    }

    public static class SkyIcon
    {
        /// <summary>Which glyph a sounding deserves. Rain and snow are told
        /// apart by the SURFACE temperature, not the cloud's: what reaches the
        /// ground is what the screen is reporting.</summary>
        public static Sky Pick(double cover, double rainMmPerHour,
                               double flashesPerMinute, bool daylight,
                               double surfaceTempC)
        {
            if (flashesPerMinute > 0.5) return Sky.Storm;
            if (rainMmPerHour >= Forecast.LightRainMmPerHour)
            {
                if (surfaceTempC <= 0.5) return Sky.Snow;
                return rainMmPerHour >= Forecast.ModerateRainMmPerHour
                    ? Sky.Rain : Sky.Shower;
            }
            if (cover >= Forecast.Cloudy) return Sky.Overcast;
            if (cover >= Forecast.PartlyCloudy) return Sky.Cloudy;
            if (cover > Forecast.ClearSky)
                return daylight ? Sky.PartDay : Sky.PartNight;
            return daylight ? Sky.ClearDay : Sky.ClearNight;
        }

        /// <summary>The glyph for a forecast hour that has been through the
        /// whole model: the weather's own kind and the phase that was decided
        /// by walking a particle down the real profile, rather than guessed
        /// from the cover and the surface temperature.
        ///
        /// Pick() below is still the right answer for a DAY, which is an
        /// average and has no profile to walk.</summary>
        public static Sky For(WeatherKind kind, Phase phase, bool daylight)
        {
            switch (kind)
            {
                case WeatherKind.Fog: return Sky.Fog;
                case WeatherKind.Thunderstorm:
                case WeatherKind.SevereThunderstorm:
                case WeatherKind.Hail: return Sky.Storm;
                case WeatherKind.Blizzard:
                case WeatherKind.HeavySnow: return Sky.Snow;
                case WeatherKind.DustStorm: return Sky.Fog;
                case WeatherKind.Overcast: return Sky.Overcast;
                case WeatherKind.Cloudy: return Sky.Cloudy;
                case WeatherKind.Clear:
                    return daylight ? Sky.ClearDay : Sky.ClearNight;
                case WeatherKind.HighWind:
                    return daylight ? Sky.PartDay : Sky.PartNight;
            }
            switch (phase)
            {
                case Phase.Snow: return Sky.Snow;
                case Phase.Sleet: return Sky.Sleet;
                case Phase.FreezingRain:
                case Phase.FreezingDrizzle: return Sky.Sleet;
                case Phase.Drizzle: return Sky.Shower;
                case Phase.Rain:
                    return kind == WeatherKind.HeavyRain ? Sky.Rain
                                                         : Sky.Shower;
            }
            return daylight ? Sky.PartDay : Sky.PartNight;
        }

        public static string Name(Sky s)
        {
            switch (s)
            {
                case Sky.ClearDay: return "clear";
                case Sky.ClearNight: return "clear";
                case Sky.PartDay: return "fair";
                case Sky.PartNight: return "fair";
                case Sky.Cloudy: return "cloudy";
                case Sky.Overcast: return "overcast";
                case Sky.Rain: return "rain";
                case Sky.Shower: return "showers";
                case Sky.Snow: return "snow";
                case Sky.Storm: return "storms";
                case Sky.Fog: return "fog";
                case Sky.Sleet: return "sleet";
            }
            return "";
        }

        /// <summary>A twelve-sided disc, as three turned squares. Three and not
        /// two: two squares give an eight-pointed star whose waist is 71 per
        /// cent of its points, and that reads as a star. At 30 degree steps the
        /// waist is 96.6 per cent of the radius, which reads as a circle.
        /// </summary>
        public static void Disc(Canvas c, float cx, float cy, float r, int rgb,
                                int alpha)
        {
            if (r <= 0f) return;
            float s = r * 2f * 0.9659258f;   // cos(15 deg): inscribed, not circumscribed
            if (c.HasCircle) { c.Shaped(Shape.Circle, cx, cy, r * 2f, r * 2f, 0f, rgb, alpha); return; }
            for (int i = 0; i < 3; i++)
                c.Spun(cx, cy, s, s, (float)(i * Math.PI / 6.0), rgb, alpha);
        }

        /// <summary>Draw the glyph to fill the box. The box is used square and
        /// centred: a weather glyph stretched to a wide box looks like a
        /// mistake.</summary>
        public static void Draw(Canvas c, Box b, Sky sky, int ground)
        {
            Draw(c, b, sky, ground, IconPal.Colour());
        }

        public static void Draw(Canvas c, Box b, Sky sky, int ground,
                                IconPal p)
        {
            float d = Math.Min(b.W, b.H);
            if (d < 6f) return;
            float cx = b.Cx, cy = b.Cy;
            switch (sky)
            {
                case Sky.ClearDay: Sun(c, cx, cy, d * 0.5f, p); break;
                case Sky.ClearNight: Moon(c, cx, cy, d * 0.5f, ground, p); break;
                case Sky.PartDay:
                    Sun(c, cx + d * 0.17f, cy - d * 0.17f, d * 0.33f, p);
                    Cloud(c, cx - d * 0.08f, cy + d * 0.12f, d * 0.78f,
                          p.CloudLit, p.CloudShade);
                    break;
                case Sky.PartNight:
                    Moon(c, cx + d * 0.17f, cy - d * 0.17f, d * 0.3f, ground, p);
                    Cloud(c, cx - d * 0.08f, cy + d * 0.12f, d * 0.78f,
                          p.CloudShade, p.CloudDark);
                    break;
                case Sky.Cloudy:
                    Cloud(c, cx + d * 0.1f, cy - d * 0.14f, d * 0.6f,
                          p.CloudShade, p.CloudDark);
                    Cloud(c, cx - d * 0.08f, cy + d * 0.1f, d * 0.82f,
                          p.CloudLit, p.CloudShade);
                    break;
                case Sky.Overcast:
                    Slab(c, cx, cy - d * 0.1f, d * 0.92f, p.CloudShade);
                    Slab(c, cx, cy + d * 0.16f, d * 0.8f, p.CloudDark);
                    break;
                case Sky.Shower:
                    Cloud(c, cx, cy - d * 0.14f, d * 0.84f,
                          p.CloudLit, p.CloudShade);
                    Fall(c, cx, cy + d * 0.26f, d, 3, p.Rain, d * 0.055f);
                    break;
                case Sky.Rain:
                    Cloud(c, cx, cy - d * 0.16f, d * 0.88f,
                          p.CloudShade, p.CloudDark);
                    Fall(c, cx, cy + d * 0.26f, d, 5, p.Rain, d * 0.06f);
                    break;
                case Sky.Snow:
                    Cloud(c, cx, cy - d * 0.16f, d * 0.88f,
                          p.CloudLit, p.CloudShade);
                    Flakes(c, cx, cy + d * 0.27f, d, p.Snow);
                    break;
                case Sky.Fog:
                    // Four bars and nothing else. A fog glyph that tries to
                    // be a cloud reads as a cloud.
                    for (int i = 0; i < 4; i++)
                    {
                        float y = cy + (i - 1.5f) * d * 0.17f;
                        float wdt = d * (i % 2 == 0 ? 0.80f : 0.62f);
                        c.Rect(cx - wdt * 0.5f, y - d * 0.05f, wdt, d * 0.10f,
                               i < 2 ? p.CloudLit : p.CloudShade, 255);
                    }
                    break;
                case Sky.Sleet:
                    Cloud(c, cx, cy - d * 0.16f, d * 0.88f,
                          p.CloudLit, p.CloudShade);
                    Fall(c, cx - d * 0.16f, cy + d * 0.26f, d * 0.7f, 2,
                         p.Rain, d * 0.055f);
                    Flakes(c, cx + d * 0.22f, cy + d * 0.27f, d * 0.55f,
                           p.Snow);
                    break;
                case Sky.Storm:
                    Cloud(c, cx, cy - d * 0.18f, d * 0.9f,
                          p.CloudDark, p.CloudShade);
                    Bolt(c, cx - d * 0.04f, cy + d * 0.22f, d * 0.42f, p.Bolt);
                    Fall(c, cx + d * 0.26f, cy + d * 0.26f, d * 0.5f, 2,
                         p.Rain, d * 0.05f);
                    break;
            }
        }

        static void Sun(Canvas c, float cx, float cy, float r, IconPal p)
        {
            float ray = r * 0.95f, t = Math.Max(1.5f, r * 0.17f);
            int col = p.Sun;
            for (int i = 0; i < 4; i++)
                c.Spun(cx, cy, ray * 2f, t, (float)(i * Math.PI / 4.0), col, 190);
            Disc(c, cx, cy, r * 0.56f, col, 255);
        }

        static void Moon(Canvas c, float cx, float cy, float r, int ground,
                         IconPal p)
        {
            // A crescent is a disc with a disc taken out of it. Nothing can be
            // subtracted from a sprite list, so the bite is a second disc in
            // the GROUND colour, drawn after. That only works because sprites
            // paint over each other in order, which is how Keen's own scripts
            // put content on top of AddBackground.
            Disc(c, cx, cy, r * 0.62f, p.Moon, 255);
            Disc(c, cx + r * 0.34f, cy - r * 0.2f, r * 0.52f, ground, 255);
        }

        /// <summary>Three lobes on a flat base.</summary>
        static void Cloud(Canvas c, float cx, float cy, float w, int lit,
                          int shade)
        {
            float r = w * 0.22f;
            c.Rect(cx - w * 0.46f, cy, w * 0.92f, r * 1.05f, shade, 255);
            Disc(c, cx - w * 0.26f, cy - r * 0.1f, r * 0.82f, shade, 255);
            Disc(c, cx + w * 0.24f, cy - r * 0.05f, r * 0.74f, shade, 255);
            Disc(c, cx - w * 0.02f, cy - r * 0.52f, r * 1.02f, lit, 255);
        }

        /// <summary>An overcast deck: no lobes, because overcast has none.
        /// </summary>
        static void Slab(Canvas c, float cx, float cy, float w, int col)
        {
            // The rounded ends are INSIDE w, not added to it. Drawn the other
            // way, an overcast glyph was eight per cent wider than the box it
            // was given and printed into the text beside it.
            float h = Math.Max(2f, w * 0.17f);
            float bar = Math.Max(1f, w - h);
            c.Rect(cx - bar * 0.5f, cy - h * 0.5f, bar, h, col, 255);
            Disc(c, cx - bar * 0.5f, cy, h * 0.5f, col, 255);
            Disc(c, cx + bar * 0.5f, cy, h * 0.5f, col, 255);
        }

        static void Fall(Canvas c, float cx, float cy, float w, int n, int col,
                         float thick)
        {
            float len = w * 0.22f;
            float lean = 0.26f;
            for (int i = 0; i < n; i++)
            {
                float x = cx + (i - (n - 1) * 0.5f) * w * 0.17f;
                c.Line(x + len * lean, cy - len * 0.5f,
                       x - len * lean, cy + len * 0.5f,
                       Math.Max(1.5f, thick), col, 255);
            }
        }

        static void Flakes(Canvas c, float cx, float cy, float w, int col)
        {
            float r = w * 0.055f, t = Math.Max(1.5f, w * 0.022f);
            for (int i = 0; i < 3; i++)
            {
                float x = cx + (i - 1) * w * 0.19f;
                float y = cy + (i == 1 ? w * 0.04f : 0f);
                for (int k = 0; k < 3; k++)
                    c.Spun(x, y, r * 2f, t, (float)(k * Math.PI / 3.0), col, 255);
            }
        }

        static void Bolt(Canvas c, float cx, float cy, float h, int col)
        {
            float t = Math.Max(2f, h * 0.17f);
            c.Line(cx + h * 0.18f, cy - h * 0.5f, cx - h * 0.1f, cy, t,
                   col, 255);
            c.Line(cx - h * 0.1f, cy, cx + h * 0.1f, cy, t, col, 255);
            c.Line(cx + h * 0.1f, cy, cx - h * 0.16f, cy + h * 0.5f, t,
                   col, 255);
        }
    }
}
