// GodsEyeStyle - the vision modes. PURE.
//
// Every pixel the scene draws goes through Shade(): a NORMAL colour plus a
// "heat" (0 cold .. 1 hot), turned into the active mode's colour. The modes
// follow God's Eye View's shaders (src/styles in that repo):
//   FLIR   ironbow ramp black > purple > magenta > red > orange > yellow > white,
//          or white-hot mono; temperature banding
//   NVG    P43 phosphor green (0.16, 1.0, 0.22), gain, grain, dark edges
//   CRT    posterized, warm tint, scanlines
//   NOIR   high-contrast grey with a sepia tilt
//   SAT    a survey satellite's look: crisp, a little cool, slightly flat colour
// Colours are quantized so neighbouring raster cells often come out
// identical: the scene merges those into one wide sprite.

using System;

namespace HopelessGodsEye
{
    public static class EyeStyle
    {
        static readonly Rgba[] Iron =
        {
            new Rgba(0, 0, 0), new Rgba(33, 0, 77), new Rgba(125, 0, 115), new Rgba(219, 26, 46),
            new Rgba(255, 140, 0), new Rgba(255, 232, 82), new Rgba(255, 255, 255)
        };

        public static Rgba Ironbow(double t)
        {
            if (t <= 0) return Iron[0];
            if (t >= 1) return Iron[6];
            double s = t * 6;
            int k = (int)s;
            return Rgba.Lerp(Iron[k], Iron[k + 1], s - k);
        }

        /// <summary>Turn a NORMAL colour and a heat into the mode's colour.
        /// 'row' is the raster row, for scanlines; 'grain' is 0..1 noise.</summary>
        public static Rgba Shade(Style mode, bool ironbow, Rgba normal, double heat, int row, double grain)
        {
            switch (mode)
            {
                case Style.Flir:
                {
                    // Banding: a thermal camera's coarse levels.
                    double t = Math.Round(Clamp01(heat) * 24) / 24.0;
                    t = Clamp01(t + (grain - 0.5) * 0.03);
                    if (ironbow) return Ironbow(t);
                    int g = (int)(t * 255);
                    return new Rgba(g, g, g);
                }
                case Style.Nvg:
                {
                    double l = normal.Luma();
                    l = Clamp01(0.06 + l * 1.9 + (grain - 0.5) * 0.05);       // intensifier gain + grain
                    l = Math.Round(l * 32) / 32.0;
                    return new Rgba((int)(0.16 * 255 * l), (int)(255 * l), (int)(0.22 * 255 * l));
                }
                case Style.Crt:
                {
                    double k = (row & 1) == 0 ? 1.0 : 0.72;                     // scanlines
                    int r = Post(normal.R * 1.04 * k), g = Post(normal.G * 1.0 * k), b = Post(normal.B * 0.90 * k);
                    return new Rgba(r, g, b);
                }
                case Style.Noir:
                {
                    double l = normal.Luma();
                    l = Clamp01((l - 0.5) * 1.5 + 0.5);
                    l = Math.Round(l * 16) / 16.0;
                    return new Rgba((int)(255 * l * 1.04), (int)(255 * l * 0.98), (int)(255 * l * 0.86));
                }
                case Style.Sat:
                {
                    double l = normal.Luma();
                    // Contrast round mid grey, colour pulled 25% toward grey, a cool cast.
                    Func<double, double, double> ch = (c, k) => Clamp01(((c / 255.0) * 0.75 + l * 0.25 - 0.5) * 1.3 + 0.5) * k;
                    return Quant(new Rgba((int)(255 * ch(normal.R, 0.94)), (int)(255 * ch(normal.G, 0.99)), (int)(255 * ch(normal.B, 1.06))));
                }
            }
            return Quant(normal);
        }

        static int Post(double v)
        {
            int x = (int)v;
            if (x < 0) x = 0; if (x > 255) x = 255;
            return (x / 32) * 32 + 16;                                          // 8 levels per channel
        }

        /// <summary>NORMAL colours, quantized lightly (16 levels a channel) so runs merge.</summary>
        public static Rgba Quant(Rgba c)
        {
            return new Rgba((c.R / 12) * 12 + 6, (c.G / 12) * 12 + 6, (c.B / 12) * 12 + 6, c.A);
        }

        public static double Clamp01(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }

        // ---- ground --------------------------------------------------

        /// <summary>Daylight satellite colour of a ground material.</summary>
        public static Rgba Ground(Mat m)
        {
            switch (m)
            {
                case Mat.Grass: return new Rgba(92, 112, 62);
                case Mat.Soil: return new Rgba(118, 96, 70);
                case Mat.Sand: return new Rgba(196, 168, 120);
                case Mat.Snow: return new Rgba(232, 236, 240);
                case Mat.Ice: return new Rgba(176, 206, 222);
                case Mat.Rock: return new Rgba(128, 122, 114);
                case Mat.Alien: return new Rgba(96, 84, 128);
                case Mat.Rust: return new Rgba(160, 92, 60);
                case Mat.Moon: return new Rgba(150, 150, 146);
            }
            return new Rgba(150, 132, 104);
        }

        /// <summary>How warm the ground reads to FLIR: dark rock and soil hold
        /// heat, snow and ice do not; sunlit slopes are warmer.</summary>
        public static double GroundHeat(Mat m, double sunlit)
        {
            double b;
            switch (m)
            {
                case Mat.Rock: b = 0.36; break;
                case Mat.Soil: b = 0.34; break;
                case Mat.Grass: b = 0.28; break;
                case Mat.Sand: b = 0.40; break;
                case Mat.Snow: b = 0.10; break;
                case Mat.Ice: b = 0.08; break;
                default: b = 0.30; break;
            }
            return b + sunlit * 0.18;
        }

        /// <summary>Hull colour and heat of a block class, in daylight.</summary>
        public static void Block(CellKind k, bool moving, out Rgba normal, out double heat)
        {
            switch (k)
            {
                case CellKind.Thrust: normal = new Rgba(70, 72, 78); heat = moving ? 0.98 : 0.62; return;
                case CellKind.Power: normal = new Rgba(120, 128, 144); heat = 0.80; return;
                case CellKind.Glass: normal = new Rgba(52, 92, 116); heat = 0.42; return;
                case CellKind.Weapon: normal = new Rgba(92, 94, 98); heat = 0.55; return;
                case CellKind.Machine: normal = new Rgba(150, 146, 120); heat = 0.66; return;
                case CellKind.Light: normal = new Rgba(250, 244, 210); heat = 0.70; return;
            }
            normal = new Rgba(186, 190, 196); heat = 0.50;
        }

        /// <summary>A cheap, stable hash noise in 0..1 for a world cell. It gives
        /// the ground a photographic grain that does not crawl as the camera turns.</summary>
        public static double Hash(long x, long y, uint salt)
        {
            unchecked
            {
                uint h = salt ^ 2166136261u;
                h = (h ^ (uint)x) * 16777619u;
                h = (h ^ (uint)(x >> 32)) * 16777619u;
                h = (h ^ (uint)y) * 16777619u;
                h = (h ^ (uint)(y >> 32)) * 16777619u;
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return (h & 0xFFFFFF) / (double)0xFFFFFF;
            }
        }
    }

    /// <summary>
    /// A vision mode as the game's own post-process sees it (plugin feed). The
    /// game turns colour to luminance, then maps dark..light between two colours
    /// (its sepia stage), with grain, chromatic fringe and vignette - so every
    /// mode is a real effect on the real rendered picture. Multipliers apply to
    /// the world's current values (defaults measured from the game: 1.0);
    /// the rest replace them while the feed is drawn, then are put back.
    /// </summary>
    public struct Grade
    {
        public bool Active;
        public float Saturation, ContrastMul, BrightnessMul;
        public float SepiaStrength;
        public V3 Dark, Light;
        public float GrainStrength; public int GrainSize;
        public float Chromatic, VignetteStart, VignetteLength;
        /// <summary>Bloom: multipliers on the world's bloom strength and threshold (1 = as is).</summary>
        public float BloomMul, BloomThresholdMul;
        /// <summary>Grain amount (how much of the picture is noise); negative leaves the world's.</summary>
        public float GrainAmount;
        /// <summary>Per-channel brightness: the tint in modes that keep colour (1,1,1 = none).</summary>
        public V3 Channel;

        public static Grade For(Style mode, bool ironbow)
        {
            var g = new Grade { Saturation = 1, ContrastMul = 1, BrightnessMul = 1, GrainSize = 1, Chromatic = 0.1f, VignetteStart = 2, VignetteLength = 2,
                                BloomMul = 1, BloomThresholdMul = 1, GrainAmount = -1, Channel = new V3(1, 1, 1) };
            switch (mode)
            {
                case Style.Crt:
                    g.Active = true; g.Saturation = 0.8f; g.ContrastMul = 1.15f;
                    g.SepiaStrength = 0.25f; g.Dark = new V3(0.05, 0.02, 0); g.Light = new V3(1, 0.85, 0.6);
                    g.GrainStrength = 0.25f; g.GrainSize = 2; g.Chromatic = 1.2f; g.VignetteStart = 0.9f; g.VignetteLength = 1.2f;
                    break;
                case Style.Nvg:
                    g.Active = true; g.Saturation = 0; g.ContrastMul = 1.2f; g.BrightnessMul = 2.2f;
                    g.SepiaStrength = 1; g.Dark = new V3(0, 0.03, 0.01); g.Light = new V3(0.55, 1, 0.45);
                    g.GrainStrength = 0.6f; g.VignetteStart = 0.6f; g.VignetteLength = 0.9f;
                    // An image intensifier: bright points bloom into halos, and the
                    // picture fizzes with noise.
                    g.BloomMul = 3f; g.BloomThresholdMul = 0.5f; g.GrainAmount = 0.6f; g.GrainSize = 2;
                    break;
                case Style.Flir:
                    g.Active = true; g.Saturation = 0; g.ContrastMul = 1.6f; g.BrightnessMul = 1.3f; g.SepiaStrength = 1;
                    if (ironbow) { g.Dark = new V3(0.12, 0, 0.25); g.Light = new V3(1, 0.85, 0.25); }
                    else { g.Dark = new V3(0, 0, 0); g.Light = new V3(1, 1, 1); }
                    g.GrainStrength = 0.2f;
                    break;
                case Style.Noir:
                    g.Active = true; g.Saturation = 0; g.ContrastMul = 1.5f;
                    g.SepiaStrength = 0.35f; g.Dark = new V3(0.02, 0.02, 0.02); g.Light = new V3(1, 0.95, 0.85);
                    g.GrainStrength = 0.35f;
                    break;
                case Style.Sat:
                    g.Active = true; g.Saturation = 0.78f; g.ContrastMul = 1.3f; g.BrightnessMul = 1.05f;
                    g.Channel = new V3(0.94, 0.99, 1.06);
                    g.GrainStrength = 0.12f; g.Chromatic = 0; g.BloomMul = 0.5f;
                    break;
            }
            return g;
        }

        /// <summary>Add a tint. In the modes that keep colour it scales the
        /// channels; in the one-colour modes (NVG, NOIR, CRT, white-hot FLIR) it
        /// becomes the light end of the ramp. Ironbow keeps its own colours.</summary>
        public Grade WithTint(V3 tint, Style mode, bool ironbow)
        {
            var g = this;
            if (mode == Style.Flir && ironbow) return g;
            g.Active = true;
            if (g.SepiaStrength >= 0.99f) g.Light = new V3(tint.X, tint.Y, tint.Z);
            else
            {
                // Mixed with white so a strong tint does not throw the exposure off.
                g.Channel = new V3(g.Channel.X * (0.35 + 0.65 * tint.X), g.Channel.Y * (0.35 + 0.65 * tint.Y), g.Channel.Z * (0.35 + 0.65 * tint.Z));
                if (g.SepiaStrength > 0) g.Light = new V3(g.Light.X * tint.X, g.Light.Y * tint.Y, g.Light.Z * tint.Z);
            }
            return g;
        }

        /// <summary>The grade for a screen: mode, palette, then its tint.</summary>
        public static Grade For(Style mode, bool ironbow, EyeSettings s)
        {
            var g = For(mode, ironbow);
            if (s != null && s.HasTint) g = g.WithTint(s.Tint, mode, ironbow);
            return g;
        }
    }
}
