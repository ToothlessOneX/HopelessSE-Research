// A HOME SYSTEM FOR A WORLD THAT HAS NO PLANETS.
//
// Owner, 2026-10-22, after spawning into an Empty World with nothing to land on: "If I was doing more than
// testing I would most likely die". He chose: when the world has no planets, the mod makes a home system,
// with a liveable planet within reach of where the player starts, spawned straight away.
//
// HOW. The same catalogue that makes every other system makes this one (one system, the galaxy's own frame),
// from its own seed scope ("made-home"), so it is a system like the others and the map draws it the same way.
//   * THE STARTER WORLD: the first planet (not a moon) whose planet type is breathable, preferring EarthLike,
//     then Pertam / Triton, then Alien (O2 0.1, barely). A roll with none is rerolled (scope index 1, 2, ...),
//     up to Rolls times; the best roll seen wins. Nothing is relabelled: the starter's type is the one its
//     own climate picked, so the map's climate and the ground agree.
//   * WHERE: the whole system is moved, rigidly, so that the starter world's highest possible ground is
//     StartGapM from the ANCHOR: the first player's position when the system was made (an Empty World starts
//     a player tens of kilometres from the origin in a random direction, measured 2026-10-22 from two saves,
//     so the origin is not good enough). The direction from the anchor to the starter is the one of 26 that
//     keeps every OTHER body furthest away, so no moon can come down on the player.
//   * The game stores the anchor and the made system (frozen like any reached system), so it never moves.
// Pure: the game supplies `exists` (is a planet type loaded) and `hillOf` (a type's highest ground, as a
// fraction of its radius).
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public sealed class MadeHomeResult
    {
        public List<Body> Bodies;     // System = 0, parents local to this list
        public Star Star;             // Index 0
        public int Starter = -1;      // index into Bodies
        public int Roll;              // which scope index was used
        public double SurfaceGapM;    // starter's highest ground to the anchor, as placed
        public double NearestOtherM;  // nearest OTHER body's highest ground to the anchor
    }

    public static class MadeHome
    {
        public const double StartGapM = 25000.0;
        public const int Rolls = 32;
        /// <summary>Breathable types, best first (measured from the game's PlanetGeneratorDefinitions; see GeneratorPick).</summary>
        public static readonly string[][] Liveable = { new[] { "EarthLike" }, new[] { "Pertam", "Triton" }, new[] { "Alien" } };

        /// <summary>Rank of a type in Liveable (0 best), or -1 when not breathable.</summary>
        public static int Rank(string graft)
        {
            for (int r = 0; r < Liveable.Length; r++) foreach (var g in Liveable[r]) if (g == graft) return r;
            return -1;
        }

        public static MadeHomeResult Build(PlanSettings s, double anchorX, double anchorY, double anchorZ,
                                           Func<string, bool> exists, Func<string, double> hillOf)
        {
            if (hillOf == null) hillOf = g => 0.12;
            MadeHomeResult best = null; int bestRank = int.MaxValue;
            for (int roll = 0; roll < Rolls && bestRank > 0; roll++)
            {
                Star st;
                var bodies = RollBodies(s, roll, exists, out st);
                int rank;
                int starter = StarterOf(bodies, out rank);
                if (starter < 0 || rank >= bestRank) continue;
                bestRank = rank;
                best = new MadeHomeResult { Bodies = bodies, Star = st, Starter = starter, Roll = roll };
            }
            if (best == null) return null;
            Place(best, anchorX, anchorY, anchorZ, hillOf);
            return best;
        }

        /// <summary>One roll of the made home, at the catalogue's own origin: System 0, planet types picked.</summary>
        public static List<Body> RollBodies(PlanSettings s, int roll, Func<string, bool> exists, out Star star)
        {
            double pitch = ExteriorPlacement.PitchFor(ExteriorPlacement.MinExtentM);
            ulong seed = SeedFactory.Derive(s.Seed, "made-home", roll);
            List<Star> stars;
            var bodies = Catalogue.Build(s.Frame(pitch), seed, 1, s.BodiesPerSystem, pitch, s.InnerOrbitKm * 1000.0, 1.6,
                                         out stars, SystemShapes.Roll(seed, 1));
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                b.System = 0;
                b.Graft = GeneratorPick.For(b, s.Pools, exists);
                bodies[i] = b;
            }
            star = stars[0]; star.Index = 0;
            return bodies;
        }

        /// <summary>The best-ranked breathable PLANET (never a moon) of a roll, first in list order on a tie; -1 when none.</summary>
        public static int StarterOf(IList<Body> bodies, out int rank)
        {
            int starter = -1; rank = int.MaxValue;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (b.IsMoon) continue;
                int r = Rank(b.Graft);
                if (r >= 0 && r < rank) { rank = r; starter = i; }
            }
            return starter;
        }

        /// <summary>Move the system so the starter's highest ground is StartGapM from the anchor, other bodies kept clear.</summary>
        static void Place(MadeHomeResult m, double ax, double ay, double az, Func<string, double> hillOf)
        {
            var sb = m.Bodies[m.Starter];
            double reach = sb.Radius * (1.0 + hillOf(sb.Graft)) + StartGapM;
            double bestScore = double.MinValue, bx = 0, by = 0, bz = 0;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (dx == 0 && dy == 0 && dz == 0) continue;
                        double l = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                        double ux = dx / l, uy = dy / l, uz = dz / l;
                        // the starter's centre lands at anchor + u * reach: offset = that - its current centre
                        double ox = ax + ux * reach - sb.X, oy = ay + uy * reach - sb.Y, oz = az + uz * reach - sb.Z;
                        double score = NearestOther(m, ox, oy, oz, ax, ay, az, hillOf);
                        if (score > bestScore) { bestScore = score; bx = ox; by = oy; bz = oz; }
                    }
            for (int i = 0; i < m.Bodies.Count; i++)
            {
                var b = m.Bodies[i]; b.X += bx; b.Y += by; b.Z += bz; m.Bodies[i] = b;
            }
            var st = m.Star; st.X += bx; st.Y += by; st.Z += bz; m.Star = st;
            var s2 = m.Bodies[m.Starter];
            double ddx = s2.X - ax, ddy = s2.Y - ay, ddz = s2.Z - az;
            m.SurfaceGapM = Math.Sqrt(ddx * ddx + ddy * ddy + ddz * ddz) - s2.Radius * (1.0 + hillOf(s2.Graft));
            m.NearestOtherM = bestScore;
        }

        static double NearestOther(MadeHomeResult m, double ox, double oy, double oz, double ax, double ay, double az, Func<string, double> hillOf)
        {
            double near = double.MaxValue;
            for (int i = 0; i < m.Bodies.Count; i++)
            {
                if (i == m.Starter) continue;
                var b = m.Bodies[i];
                double dx = b.X + ox - ax, dy = b.Y + oy - ay, dz = b.Z + oz - az;
                near = Math.Min(near, Math.Sqrt(dx * dx + dy * dy + dz * dz) - b.Radius * (1.0 + hillOf(b.Graft)));
            }
            return near;
        }
    }
}
