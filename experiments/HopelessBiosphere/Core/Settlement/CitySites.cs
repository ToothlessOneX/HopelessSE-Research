// CitySites (v0.68.0, 2026-11-04): WHERE THE CITIES ARE, like Minecraft's structure placement: the planet is cut into square cells
// (Core/WildCells, the cube-sphere lattice); each cell may hold one city, and everything about it -- whether, where, how big, its own
// CityGen seed, its heading -- comes from the cell and the world, so the same world always has the same cities. Owner, 2026-11-04:
// "work this into auto placement for earthlike in areas where it would make sense like when we place cities in Minecraft. Make them
// vary in size and unique seeds for each". Pure C#: Tests/CitySitesCheck.cs.
// MEASURED VALUES:
//   * how many: the United States has about 19,500 incorporated places (US Census Bureau, "America: A Nation of Small Towns", 2020,
//     estimates of 1 July 2019) on 9,147,593 km2 of land (Census 2010 state area table) -> one place per 469 km2 -> CellM = 21.66 km.
//   * how big: city sizes follow Zipf's law, P(size > S) = (S0 / S)^zeta with zeta = 1.005 for the 135 US metropolitan areas (Gabaix
//     1999; Gabaix & Ioannides 2004, Handbook of Regional and Urban Economics 4, eq. 2). Drawn as a Pareto truncated to the generator's
//     10-100 buildings: most cities are small, a few are large (median 20 buildings).
//   * where: over 50 % of the world's people live within 3 km of a surface freshwater body and 90 % within 10 km (Kummu et al. 2011,
//     PLoS ONE 6:e20578). Each city draws its band (under 3 km 0.50, 3-10 km 0.40, beyond 0.10) and takes the flattest dry site of that
//     band among its candidates; if the band has none, the nearest band that has.
// GAME CHOICES: candidates 24 a cell, at least SeparationM between neighbouring cells' sites (Minecraft's villages: spacing 34 chunks,
// separation 8 -- the same idea); a site's ground range over its footprint at most MaxRangeM (the hilly test ground of
// Tests/CityGenCheck.cs reaches about 27 m and passes); no city on permanent ice (LandCover gives no biome there).
using System;
using System.Collections.Generic;
using HopelessBiosphere.Core;

namespace HopelessBiosphere.Settlement
{
    public static class CitySites
    {
        public const double PlacesPerKm2 = 19500.0 / 9147593.0;
        public static readonly double CellM = Math.Sqrt(1e6 / PlacesPerKm2);   // 21,659 m
        public const double Zeta = 1.005; public const int MinBuildings = 10, MaxBuildings = 100;
        public static readonly double[] BandP = { 0.50, 0.40, 0.10 }; public static readonly double[] BandEdgeKm = { 3, 10 };
        public const int Candidates = 24; public const double SeparationM = 4000, MaxRangeM = 25;
        const int Salt = 20261104;

        public sealed class Site
        {
            public int Face, U, V; public int Seed, Size, Band; public double Heading; public string Key;
            public double[] CandU = new double[Candidates], CandV = new double[Candidates];   // plane metres on the cell's cube face
        }
        /// <summary>A candidate as the game measured it.</summary>
        public struct Eval { public bool Ok; public double WaterKm, RangeM; public string Why; }

        /// <summary>The city of a cell (before the game looks at the ground): its seed, size, heading, freshwater band and candidates.
        /// world: a number of the world (the game side uses the planet's entity id), so each world has its own cities.</summary>
        public static Site For(int face, int u, int v, long world)
        {
            var c = new WildCells.Cell { Face = face, U = u, V = v };
            var rng = new Random(WildCells.Seed(c, (int)(world ^ (world >> 32)), Salt));
            var s = new Site { Face = face, U = u, V = v, Key = face + ":" + u + ":" + v };
            s.Seed = rng.Next(1, 1000000000); s.Size = Size(rng.NextDouble()); s.Heading = rng.NextDouble() * 2 * Math.PI;
            double r = rng.NextDouble(); s.Band = r < BandP[0] ? 0 : r < BandP[0] + BandP[1] ? 1 : 2;
            double m = SeparationM / 2;
            for (int i = 0; i < Candidates; i++) { s.CandU[i] = (u + 0.0) * CellM + m + rng.NextDouble() * (CellM - 2 * m); s.CandV[i] = (v + 0.0) * CellM + m + rng.NextDouble() * (CellM - 2 * m); }
            return s;
        }

        /// <summary>Buildings from a uniform number: the Pareto (zeta) truncated to MinBuildings..MaxBuildings, by its inverse CDF.</summary>
        public static int Size(double uni)
        {
            double a = Math.Pow((double)MinBuildings / MaxBuildings, Zeta);
            double s = MinBuildings / Math.Pow(1 - uni * (1 - a), 1 / Zeta);
            return Math.Max(MinBuildings, Math.Min(MaxBuildings, (int)Math.Round(s)));
        }

        public static int BandOf(double waterKm) { return waterKm < BandEdgeKm[0] ? 0 : waterKm < BandEdgeKm[1] ? 1 : 2; }

        /// <summary>The candidate taken: the flattest good one in the site's band, else in the nearest band that has one; -1 when none.</summary>
        public static int Pick(Site s, IList<Eval> ev)
        {
            var order = new List<int> { s.Band }; for (int d = 1; d <= 2; d++) { if (s.Band - d >= 0) order.Add(s.Band - d); if (s.Band + d <= 2) order.Add(s.Band + d); }
            foreach (int band in order)
            {
                int best = -1; double br = double.MaxValue;
                for (int i = 0; i < ev.Count; i++) if (ev[i].Ok && ev[i].RangeM <= MaxRangeM && BandOf(ev[i].WaterKm) == band && ev[i].RangeM < br) { br = ev[i].RangeM; best = i; }
                if (best >= 0) return best;
            }
            return -1;
        }
    }
}
