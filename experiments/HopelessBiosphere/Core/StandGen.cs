// StandGen (prototype 2026-11-03, owner: "can you create a generator instead that can work in tandem with our placement system";
// "we will also need to take terrain shape into account. I dont want floating objects"; "keen does not get to own anything").
// The rule that turns the game's item spots into stands. Pure code: no game types, no allocation, no locks (safe on the game's
// environment worker threads). Used by the plugin (spot filter) and by Tests/StandGenSim.cs (same code, measured off the game).
// - Spots: the game's own random spots (MyProceduralLogicalSector), at SpotsPerM2 instead of Keen's 0.0034 (study:
//   research/stand_generator_study.md). Every spot is already on the ground: the game's QuerySurfaceParameters gives its position,
//   normal and material.
// - Stands: a cluster field over planet-local metres. A 3D lattice of cells StandM wide; each cell holds one stand centre (hashed jitter)
//   unless it is an opening (share Empty). Field = Floor + (1 - Floor) * exp(-d^2 / 2 RadiusM^2) to the nearest centre. Because the
//   lattice is in planet space, stands run across sector edges with no seam.
// - Keep: a tree spot is kept with p = PerHa / 10000 / SpotsPerM2 * field / MeanField (MeanField measured at start, not assumed), so the
//   mean density is the measured stems/ha. Shrubs use (1 - field): more shrubs in the openings.
// - Slope: a spot steeper than MaxSlopeDeg for that kind is dropped (cos of the angle between the ground normal and up).
// - The spot's own random number comes from its position (hash), so every machine keeps the same spots.
using System;

namespace HopelessBiosphere.Core
{
    static class StandGen
    {
        /// <summary>Item spots per m2 the plugin asks of the game (Keen: 0.0034). GAME CHOICE, set from the cost measured in StandGenSim.</summary>
        internal static double SpotsPerM2 = 0.06;

        internal sealed class Rule
        {
            public string Name; public int Seed; public int SpotSalt;   // Seed: the stand lattice (shared by kinds that share stands); SpotSalt: the spot's own number
            public double PerHa;        // measured mean density of this kind (stems or plants a hectare)
            public double StandM;       // lattice cell: mean spacing of stand centres (m)
            public double RadiusM;      // stand radius (Gaussian sigma, m)
            public double Floor;        // field between stands (0 = bare openings, 1 = no clustering)
            public double Empty;        // share of cells with no stand (openings)
            public double MaxSlopeDeg;  // steeper ground gets none of this kind
            public bool Openings;       // true: this kind prefers the openings (field inverted), as shrubs and saplings do
            internal double MeanField = -1, CosMax;
        }

        internal static void Prepare(Rule r)
        {
            r.CosMax = Math.Cos(r.MaxSlopeDeg * Math.PI / 180);
            // the field's mean, measured on 40,000 hashed points over 40 km (no assumption about the lattice)
            double s = 0; const int N = 40000;
            for (int k = 0; k < N; k++) s += Field(r, U(k, 1, 2, 3) * 40000, U(k, 4, 5, 6) * 40000, U(k, 7, 8, 9) * 40000);
            r.MeanField = s / N;
        }

        /// <summary>The stand field at a planet-local point (metres), 0..1; inverted for kinds that prefer openings.</summary>
        internal static double Field(Rule r, double x, double y, double z)
        {
            double S = r.StandM, inv2 = 1.0 / (2 * r.RadiusM * r.RadiusM), best = 0;
            long cx = Fl(x / S), cy = Fl(y / S), cz = Fl(z / S);
            for (long i = cx - 1; i <= cx + 1; i++) for (long j = cy - 1; j <= cy + 1; j++) for (long k = cz - 1; k <= cz + 1; k++)
            {
                if (U(i, j, k, r.Seed) < r.Empty) continue;                               // an opening: no stand in this cell
                double px = (i + U(i, j, k, r.Seed + 1)) * S, py = (j + U(i, j, k, r.Seed + 2)) * S, pz = (k + U(i, j, k, r.Seed + 3)) * S;
                double dx = x - px, dy = y - py, dz = z - pz, f = Math.Exp(-(dx * dx + dy * dy + dz * dz) * inv2);
                if (f > best) best = f;
            }
            double v = r.Floor + (1 - r.Floor) * best;
            return r.Openings ? 1 - v + r.Floor : v;
        }

        /// <summary>Why a spot was not kept (for the probe): 0 kept, 1 too steep, 2 thinned.</summary>
        internal static int Keep(Rule r, double x, double y, double z, double cosSlope, out double p)
        {
            p = 0;
            if (cosSlope < r.CosMax) return 1;
            p = r.PerHa / 10000.0 / SpotsPerM2 * Field(r, x, y, z) / r.MeanField;
            return Spot(x, y, z, r.SpotSalt) < p ? 0 : 2;
        }

        /// <summary>The spot's own random number 0..1 from its position (10 cm grid), the same on every machine.</summary>
        internal static double Spot(double x, double y, double z, int seed) { return U(Fl(x * 10), Fl(y * 10), Fl(z * 10), seed + 101); }

        /// <summary>The n-th spot of a sector, as (u, v) in -1..1 (the game's ComputeRandomItemPosition range): a jittered grid of
        /// side^2 cells (one spot in each, kept 15 % off the cell edges, so no two spots are closer than 0.3 cell), visited in a
        /// scrambled order so that any first part of the list (the game's coarse LODs) is spread over the whole sector.</summary>
        internal static void Candidate(int n, int side, int sectorSeed, out double u, out double v)
        {
            int cells = side * side; long c = ((long)n * Step(cells) + (sectorSeed & 0x7fffffff)) % cells;   // a full cycle: every cell once
            int ci = (int)(c % side), cj = (int)(c / side);
            u = (ci + 0.15 + 0.7 * U(ci, cj, n, sectorSeed)) / side * 2 - 1;
            v = (cj + 0.15 + 0.7 * U(cj, ci, n, sectorSeed + 7)) / side * 2 - 1;
        }
        /// <summary>A step coprime with the cell count near its golden-ratio fraction (spreads a prefix over the sector).</summary>
        static long Step(int cells)
        {
            long s = (long)(cells * 0.6180339887); if (s < 1) s = 1;
            while (G(s, cells) != 1) s++;
            return s;
        }
        static long G(long a, long b) { while (b != 0) { long t = a % b; a = b; b = t; } return a; }

        static long Fl(double v) { long i = (long)v; return v < i ? i - 1 : i; }
        static double U(long x, long y, long z, int seed)
        {
            ulong h = (ulong)x * 0x9E3779B97F4A7C15ul ^ (ulong)y * 0xC2B2AE3D27D4EB4Ful ^ (ulong)z * 0x165667B19E3779F9ul ^ (ulong)seed * 0x27D4EB2F165667C5ul;
            h ^= h >> 33; h *= 0xFF51AFD7ED558CCDul; h ^= h >> 33; h *= 0xC4CEB9FE1A85EC53ul; h ^= h >> 33;   // murmur3 fmix64
            return (h >> 11) * (1.0 / 9007199254740992.0);
        }
    }
}
