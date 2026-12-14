// THE GATE'S ALPHABET: 36 SYMBOLS OF OUR OWN.
//
// Each glyph is a small star chart: 3-5 stars on a 7-point hex lattice (point 0 the centre, 1-6 round it at
// 30 + 60k degrees, y down), joined by lines that run only centre-to-ring or between neighbouring ring points,
// so no line crosses the middle. Generated once by gate/glyphs.py (seed 0x6A7E) and frozen here as data:
// changing a row changes how an address LOOKS, never which system it reaches -- addresses are glyph NUMBERS.
//
// Every pair differs under all six rotations and the mirror, so a glyph seen on a tilted screen can never be
// read as another. The offline check re-proves that from this table, not from the script.
//
// Owner, 2026-10-22: the gate is Stargate-INSPIRED. These are not that show's symbols and must never become them.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public static class GateGlyphs
    {
        public const int Count = 36;

        /// <summary>"dots|edges": dot indices on the lattice, then a-b lines.</summary>
        public static readonly string[] Table =
        {
            "0,1,3,4|0-1,0-3,0-4,3-4", "0,4,5,6|0-4,0-5,0-6,4-5", "1,2,3,5,6|1-2,1-6,2-3,5-6", "0,3,4,5|0-3,0-4,3-4,4-5", "0,3,4|0-3,0-4,3-4", "1,2,5,6|1-2,1-6,5-6",
            "0,1,2,3,4|0-1,0-3,0-4,2-3,3-4", "3,4,5|3-4,4-5", "0,1,3,6|0-3,0-6,1-6", "0,1,4|0-1,0-4", "0,2,3|0-2,2-3", "0,1,3,6|0-1,0-3,0-6",
            "0,3,5|0-3,0-5", "0,1,3,4,5|0-1,0-3,0-5,3-4,4-5", "0,3,4,5,6|0-3,0-6,4-5,5-6", "0,1,2,6|0-2,0-6,1-6", "0,3,4,5,6|0-4,0-5,0-6,3-4,4-5", "0,1,3,5|0-1,0-3,0-5",
            "0,1,2,4,5|0-2,0-4,0-5,1-2,4-5", "0,2,3,4|0-2,0-3,0-4", "0,1,3,4,5|0-1,0-4,0-5,3-4,4-5", "0,1,3,4,5|0-1,0-3,0-5,3-4", "0,3,4,5,6|0-4,0-5,0-6,3-4", "0,1,3,4,6|0-1,0-4,0-6,3-4",
            "0,2,4,5,6|0-2,0-4,0-5,0-6,4-5", "0,4,5|0-4,0-5", "0,2,3,4|0-2,0-4,2-3,3-4", "0,3,4,5,6|0-3,0-4,4-5,5-6", "0,1,2,5,6|0-2,0-6,1-2,5-6", "0,1,3,4|0-1,0-3,3-4",
            "0,2,3,4|0-2,2-3,3-4", "0,3,4,5,6|0-3,0-5,3-4,4-5,5-6", "0,1,2,3,4|0-1,0-2,0-4,2-3,3-4", "0,1,3,4,6|0-1,0-3,0-4,0-6", "0,1,4,5,6|0-6,1-6,4-5,5-6", "0,1,2,6|0-1,1-2,1-6"
        };

        /// <summary>Lattice point k in a unit circle (y down). Point 0 is the centre.</summary>
        public static void Point(int k, out double x, out double y)
        {
            if (k <= 0) { x = 0; y = 0; return; }
            double a = Math.PI / 3.0 * (k - 1) + Math.PI / 6.0;
            x = Math.Cos(a); y = Math.Sin(a);
        }

        public static int[] Dots(int glyph)
        {
            var part = Table[glyph].Split('|')[0].Split(',');
            var d = new int[part.Length];
            for (int i = 0; i < part.Length; i++) d[i] = int.Parse(part[i]);
            return d;
        }

        /// <summary>Lines as pairs: [a0, b0, a1, b1, ...].</summary>
        public static int[] Edges(int glyph)
        {
            var part = Table[glyph].Split('|')[1].Split(',');
            var e = new int[part.Length * 2];
            for (int i = 0; i < part.Length; i++)
            {
                var ab = part[i].Split('-');
                e[i * 2] = int.Parse(ab[0]); e[i * 2 + 1] = int.Parse(ab[1]);
            }
            return e;
        }
    }
}
