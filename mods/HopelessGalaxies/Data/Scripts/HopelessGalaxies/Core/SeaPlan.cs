// HOW MUCH SEA A GENERATED PLANET GETS, AND AT WHAT RADIUS.
//
// Owner, 2026-10-22: "I would like to add water mod compatibility ... because the normal users will not be using
// my plugins ... set the height automaticaly based on distance from the center." He chose the Water Mod API
// route ("A"): when this mod spawns a planet, it asks Jakaria's Water Mod to create water on it and sets that
// planet's own sea level, as a radius from the planet's centre. Only this mod's own planets: "procedural systems
// already has the needed file with every planet", and a world's own planets are never touched.
//
// WHICH PLANETS. Water only where the planet type has air to hold it -- read from the game's planet definitions
// (see GeneratorPick): EarthLike (O2 0.9), Pertam and Triton (0.8), Alien (0.1). Mars, Titan, Europa and Moon get
// none, and no moon gets any. The amount follows the climate word the map already shows for the body:
//   ocean 0.62 of the surface, temperate 0.45, young 0.30, desert 0.06 (a few lakes in the deepest basins),
// moved by up to +-0.07 by the body's own seed so no two worlds are alike. Anything else: none.
//
// WHAT LEVEL. Not a number per planet type: the planet's REAL ground is sampled in SampleCount directions spread
// evenly by area (a Fibonacci sphere), and the sea radius is the one that puts that fraction of the samples under
// water. Equal-area samples are what make "45% of samples" mean "45% of the surface" (latitude/longitude grids
// crowd the poles). The method is ProcSys v2's WaterLevel.TrySuggestRadius, rewritten here.
// Pure: the game supplies the surface radii it measured.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public static class SeaPlan
    {
        public const int SampleCount = 512;
        public const double Jitter = 0.07, MinCoverage = 0.03, MaxCoverage = 0.80;
        public static readonly string[] Wet = { "EarthLike", "Pertam", "Triton", "Alien" };

        /// <summary>The fraction of the surface to put under water (0 = no water at all).</summary>
        public static double Coverage(Body b, string kind)
        {
            if (b.IsMoon || string.IsNullOrEmpty(b.Graft) || Array.IndexOf(Wet, b.Graft) < 0) return 0.0;
            double c;
            switch (kind)
            {
                case "ocean": c = 0.62; break;
                case "temperate": c = 0.45; break;
                case "young": c = 0.30; break;
                case "desert": c = 0.06; break;
                default: return 0.0;
            }
            // the body's own stream, so the same planet always gets the same sea
            double u = new DeterministicRandom(SeedFactory.Derive(b.Seed, "sea")).NextDouble();
            c += (u * 2 - 1) * Jitter;
            return c < MinCoverage ? MinCoverage : c > MaxCoverage ? MaxCoverage : c;
        }

        /// <summary>Unit direction k of n, spread evenly by area over the sphere.</summary>
        public static void Direction(int k, int n, out double x, out double y, out double z)
        {
            double golden = Math.PI * (3.0 - Math.Sqrt(5.0));
            y = 1.0 - 2.0 * (k + 0.5) / n;
            double r = Math.Sqrt(Math.Max(0.0, 1.0 - y * y));
            double th = golden * k;
            x = Math.Cos(th) * r; z = Math.Sin(th) * r;
        }

        /// <summary>
        /// The sea radius (same units as `radii`) that puts `coverage` of the samples under water: a fraction
        /// `coverage` of the samples lie below it. Interpolated between neighbouring samples. NaN when there is
        /// nothing to measure.
        /// </summary>
        public static double RadiusFor(IList<double> radii, double coverage)
        {
            var s = new List<double>();
            if (radii != null) foreach (var r in radii) if (!double.IsNaN(r) && !double.IsInfinity(r) && r > 0) s.Add(r);
            if (s.Count == 0) return double.NaN;
            s.Sort();
            if (coverage <= 0) return s[0];
            if (coverage >= 1) return s[s.Count - 1];
            double at = coverage * s.Count - 0.5;
            if (at <= 0) return s[0];
            if (at >= s.Count - 1) return s[s.Count - 1];
            int i = (int)Math.Floor(at); double f = at - i;
            return s[i] + (s[i + 1] - s[i]) * f;
        }

        /// <summary>The fraction of samples below `sea`, for the log and the checks.</summary>
        public static double Covered(IList<double> radii, double sea)
        {
            int n = 0, under = 0;
            foreach (var r in radii) { if (double.IsNaN(r) || r <= 0) continue; n++; if (r < sea) under++; }
            return n == 0 ? 0 : (double)under / n;
        }
    }
}
