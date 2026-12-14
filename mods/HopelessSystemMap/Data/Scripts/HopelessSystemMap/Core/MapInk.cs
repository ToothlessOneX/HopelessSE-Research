// THE MAP'S COLOURS, TAKEN FROM V2.
//
// A screen script draws in the block's own script colours. Keen's default
// script background is a saturated blue, and an LCD lights it up: the v3 map
// drew its whole field in it and came out as a pale cyan sheet with pastel
// planets (owner's video, 2026-09-21). v2's system map met the same thing --
// "On cyan the whole map washed out to an unreadable field" -- and fixed it in
// SystemMapScript.cs with Ground and Ink:
//
//   Ground keeps the player's hue and forces the value dark;
//   Ink lifts a too-dark foreground until it reads against it.
//
// This file is those two functions, on packed 0xRRGGBB, so the offline gate can
// run them. tools/Map.cs carries v2's Ground and Ink VERBATIM and proves these
// give the same colour for every input it tries.
using System;

namespace HopelessSystemMap.Core
{
    public static class MapInk
    {
        /// <summary>v2 SystemMapScript.Ground: the block's background hue, at instrument brightness.</summary>
        public static int Ground(int r, int g, int b)
        {
            int max = Math.Max(r, Math.Max(g, b));
            if (max < 4) return Pack(6, 9, 13);
            double k = 26.0 / max;
            return Pack(Clamp255(r * k), Clamp255(g * k), Clamp255(b * k));
        }

        /// <summary>v2 SystemMapScript.Ink: the block's foreground, lifted until it reads on that ground.</summary>
        public static int Ink(int r, int g, int b)
        {
            int max = Math.Max(r, Math.Max(g, b));
            if (max >= 150) return Pack(r, g, b);
            if (max < 4) return Pack(200, 214, 228);
            double k = 200.0 / max;
            return Pack(Clamp255(r * k), Clamp255(g * k), Clamp255(b * k));
        }

        static int Clamp255(double v) { return v < 0 ? 0 : (v > 255 ? 255 : (int)v); }
        static int Pack(int r, int g, int b) { return (r << 16) | (g << 8) | b; }
    }
}
