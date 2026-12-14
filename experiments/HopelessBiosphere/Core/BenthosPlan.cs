// BenthosPlan (v0.24, 2026-11-02): which bottom animals sit on each 1 m square of sea floor, from the food web. Game-free and testable.
// Owner 2026-11-01: "your list of things on the seafloor is still small"; 2026-11-02: "keep me updated as you work towards our goal".
// - The floor is cut into 1 m squares on rows of equal area (row = latitude band of 1 m; columns per row = round(2 pi R cos(lat))): a square
//   keeps its key as the camera moves, so the same urchins are in the same place when you come back.
// - Expected animals of a kind on a square = its group's biomass in the cell (g/m2, Core/EcoWeb) / the mass of one animal (g, published,
//   Data/benthos.csv). The count is a Poisson draw from a hash of the square and the kind (same square, same count, every time).
// - One game object per occupied square and kind: a clump model of 1, 2, 4 or 8 animals (the nearest at or under the count).
// - Shown out to a radius by size (GAME CHOICE, as for the fish: a 5 cm urchin is a few pixels at 10 m): ShowRadius.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace HopelessBiosphere.Core
{
    public sealed class BenthosKind
    {
        public string Template, Group, Species, Model; public float MassG, SizeM; public string Where = "any"; public int Pool = -1; public float DensityM2;   // v0.27.0: published field density (n/m2) for fixed animals with no individual mass
        public override string ToString() => Species + " (" + Template + "/" + Group + ", " + MassG + " g)";
    }

    public static class BenthosPlan
    {
        public const double SquareM = 1.0;
        public static readonly int[] Clumps = { 1, 2, 4, 8 };

        /// <summary>Data/benthos.csv: template,group,species,model,mass_g,size_m,where[,density_m2] (where: rock, soft or any). '#' lines are comments.
        /// v0.27.0: with density_m2 > 0 (fixed animals: no published individual mass) the mean count is the published density, scaled by the
        /// group's biomass in the cell over its biomass in the template (the food web still moves it); mass_g is then 0.</summary>
        public static List<BenthosKind> Load(TextReader r, EcoWeb web, List<string> problems)
        {
            var list = new List<BenthosKind>(); string line;
            while ((line = r.ReadLine()) != null)
            {
                line = line.Trim(); if (line.Length == 0 || line[0] == '#') continue;
                var f = line.Split(','); if (f.Length < 7) { problems.Add("short line: " + line); continue; }
                var k = new BenthosKind { Template = f[0], Group = f[1], Species = f[2], Model = f[3], MassG = float.Parse(f[4], CultureInfo.InvariantCulture), SizeM = float.Parse(f[5], CultureInfo.InvariantCulture), Where = f[6] };
                EcoTemplate t; if (web == null || !web.Templates.TryGetValue(k.Template, out t)) { problems.Add("no template " + k.Template + " for " + k.Species); continue; }
                k.Pool = Array.FindIndex(t.PoolName, n => string.Equals(n, k.Group, StringComparison.OrdinalIgnoreCase));
                if (k.Pool < 0) { problems.Add("no group '" + k.Group + "' in " + k.Template + " for " + k.Species); continue; }
                if (f.Length > 7 && f[7].Trim().Length > 0) k.DensityM2 = float.Parse(f[7], CultureInfo.InvariantCulture);
                if (!(k.MassG > 0) && !(k.DensityM2 > 0)) { problems.Add("no mass and no density for " + k.Species); continue; }
                list.Add(k);
            }
            return list;
        }

        /// <summary>v0.27.2 (measured with Tests/BenthosSim: black coral at 1.2/m2 took 420 of the 600 objects on a Galapagos reef and the
        /// lobsters, sea stars and snails were cut): each kind gets an equal share of the object limit. A kind whose objects in its show
        /// radius would pass its share is shown out to a smaller radius that holds its share: the nearest animals of every kind are shown.
        /// Objects per m2 = chance a square has at least one animal = 1 - e^-mean (Poisson). GAME CHOICE: equal shares; minimum 4 m.</summary>
        public static double ShareRadius(double show, double meanPerSquare, int limit, int kinds)
        {
            if (kinds <= 0 || limit <= 0) return show; double perM2 = (1 - Math.Exp(-Math.Max(0, meanPerSquare))) / (SquareM * SquareM); if (perM2 <= 0) return show;
            double r = Math.Sqrt(limit / (double)kinds / (Math.PI * perM2)); return Math.Max(Math.Min(show, 4), Math.Min(show, r));
        }
        /// <summary>v0.27.2: the shares of the limit, filled like water: kinds that need less than an equal share keep their whole radius and
        /// leave the rest to the others; the dense kinds share what is left equally (measured in BenthosSim: with equal shares only, a
        /// Galapagos reef showed 166 of 600 objects). Returns each kind's radius (never under min(show, 4 m)).</summary>
        /// v0.27.3: accept[i] = the share of occupied squares that the ground lets the kind use (rock/soft/under water), measured as the code
        /// places (BenthosSim: on Galapagos rock the limit was filled only to 341 of 600 because the shares counted squares the kind cannot use).
        public static double[] ShareRadii(double[] show, double[] meanPerSquare, int limit, double[] accept = null)
        {
            int n = show.Length; var r = new double[n]; if (n == 0) return r; var rho = new double[n]; var full = new double[n];
            for (int i = 0; i < n; i++) { rho[i] = (1 - Math.Exp(-Math.Max(0, meanPerSquare[i]))) / (SquareM * SquareM) * (accept != null ? Math.Max(0.02, Math.Min(1, accept[i])) : 1); full[i] = Math.PI * show[i] * show[i] * rho[i]; }
            double lo = 0, hi = Math.Max(limit, full.DefaultIfEmpty(0).Max());
            if (full.Sum() <= limit) lo = hi; else for (int it = 0; it < 60; it++) { double q = (lo + hi) / 2, tot = 0; for (int i = 0; i < n; i++) tot += Math.Min(full[i], q); if (tot > limit) hi = q; else lo = q; }
            for (int i = 0; i < n; i++)
            {
                if (rho[i] <= 0 || full[i] <= lo) { r[i] = show[i]; continue; }
                r[i] = Math.Max(Math.Min(show[i], 4), Math.Min(show[i], Math.Sqrt(lo / (Math.PI * rho[i]))));
            }
            return r;
        }
        /// <summary>Show radius (m) for an animal of this size: 150 sizes, 4..25 m (GAME CHOICE).</summary>
        public static double ShowRadius(float sizeM) => Math.Max(4, Math.Min(25, 150 * sizeM));

        /// <summary>The square of a point on a sphere of radius R (lat, lon in radians): row by latitude, column by longitude in that row.</summary>
        public static void Square(double lat, double lon, double R, out long row, out long col, out long cols)
        {
            row = (long)Math.Floor(lat * R / SquareM);
            double latC = (row + 0.5) * SquareM / R;
            cols = Math.Max(1L, (long)Math.Round(2 * Math.PI * R * Math.Cos(latC) / SquareM));
            double l = lon % (2 * Math.PI); if (l < 0) l += 2 * Math.PI;
            col = (long)Math.Floor(l / (2 * Math.PI) * cols) % cols;
        }
        /// <summary>Centre (lat, lon) of a square.</summary>
        public static void Centre(long row, long col, double R, out double lat, out double lon, out long cols)
        {
            lat = (row + 0.5) * SquareM / R; cols = Math.Max(1L, (long)Math.Round(2 * Math.PI * R * Math.Cos(lat) / SquareM));
            long c = ((col % cols) + cols) % cols; lon = (c + 0.5) / cols * 2 * Math.PI;
        }

        public static ulong Hash(long a, long b, long c)
        {
            ulong h = 1469598103934665603UL;
            foreach (var v in new[] { a, b, c }) { ulong x = (ulong)v; for (int i = 0; i < 8; i++) { h ^= (x >> (i * 8)) & 0xff; h *= 1099511628211UL; } }
            h ^= h >> 33; h *= 0xff51afd7ed558ccdUL; h ^= h >> 33; return h;
        }
        /// <summary>A number in [0,1) from a hash and a stream index (independent draws for the same square).</summary>
        public static double U(ulong h, int k) { ulong x = h + (ulong)k * 0x9E3779B97F4A7C15UL; x ^= x >> 30; x *= 0xbf58476d1ce4e5b9UL; x ^= x >> 27; x *= 0x94d049bb133111ebUL; x ^= x >> 31; return (x >> 11) * (1.0 / (1UL << 53)); }

        /// <summary>Poisson draw with this mean from the square's hash (Knuth for small means, normal approximation above 30).</summary>
        public static int Poisson(double mean, ulong h)
        {
            if (!(mean > 0)) return 0;
            if (mean > 30) { double u1 = Math.Max(1e-12, U(h, 1)), u2 = U(h, 2); double z = Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2); return Math.Max(0, (int)Math.Round(mean + z * Math.Sqrt(mean))); }
            double L = Math.Exp(-mean), p = 1; int n = 0;
            for (int k = 3; k < 200; k++) { p *= U(h, k); if (p <= L) break; n++; }
            return n;
        }
        /// <summary>Animals of a kind on a square: biomass (g/m2) / mass of one (g) x square area, Poisson from the square's hash.</summary>
        public static int Count(long row, long col, int kindIndex, double biomassGm2, float massG)
            => Poisson(biomassGm2 / massG * SquareM * SquareM, Hash(row, col, kindIndex + 1000));
        /// <summary>Mean animals on one square: biomass / mass, or (density mode) density x biomass / template biomass.</summary>
        public static double Mean(BenthosKind k, double biomassGm2, double templateGm2)
            => k.DensityM2 > 0 ? (templateGm2 > 0 ? k.DensityM2 * biomassGm2 / templateGm2 : 0) * SquareM * SquareM : biomassGm2 / k.MassG * SquareM * SquareM;
        public static int CountMean(long row, long col, int kindIndex, double mean) => Poisson(mean, Hash(row, col, kindIndex + 1000));
        /// <summary>The clump model for a count: the largest of 1, 2, 4, 8 not above it (0: none).</summary>
        public static int Clump(int n) { int c = 0; foreach (var x in Clumps) if (x <= n) c = x; return c; }
        /// <summary>v0.24.0: the clump model for a count, rounded between the two models around it with a chance from the square's hash, so the
        /// mean number of animals shown equals the count (3 animals: half the squares show 2, half 4). Above 8: 8 (the largest model).</summary>
        public static int Clump(int n, double u)
        {
            if (n <= 0) return 0; if (n >= 8) return 8;
            int lo = Clump(n), hi = lo * 2; if (lo == n) return n;
            return u < (double)(n - lo) / (hi - lo) ? hi : lo;
        }
    }
}
