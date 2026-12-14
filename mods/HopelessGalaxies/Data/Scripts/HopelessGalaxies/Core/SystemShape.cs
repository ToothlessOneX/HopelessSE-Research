// EVERY SYSTEM GETS A CHARACTER AND AN ARCHITECTURE BEFORE ANY PLANET IS PLACED.
//
// CHARACTER (archetype): ProceduralSystems v2's seven, copied row for row from SystemGenerator.cs --
// name, weight, planet-count, orbit-gap, inclination, moon and belt multipliers. v2's reason, unchanged:
// "Without this every seed draws from one distribution, so systems differ in detail while feeling alike."
// Rolled first, on its own stream, the way v2 rolls it (weighted walk down the table).
//
// ARCHITECTURE: a second axis v2 does not have -- how planet sizes run outward. The four observed classes
// (Mishra et al. 2023, "peas in a pod"): Similar 76 %, Mixed 12 %, Anti-ordered 8 %, Ordered 4 % (Ordered is
// the Solar System's class). 7 characters x 4 architectures = 28 shapes where there were 7.
//
// THE APPEARANCE GUARANTEE (v2's GuaranteeModdedPlanets pattern): at 4 % a class has a 7.3 % chance of not
// appearing in 64 systems at all, and the first galaxy measured had two classes missing. A deterministic
// post-pass fills any missing category from the most over-represented one, taking the HIGHEST system index
// first so the early systems keep their roll.
//
// SINGULARITY (v2's black-hole archetype) is NOT rolled here: standalone, there is no black-hole planet to
// spawn. The galactic centre is a coordinate (GalaxyShape), and that works with or without any mod.
//
// TWINNED's co-orbital pairs are not built (v2 gates them on the name plus a 0.35 roll); a Twinned system
// gets the table's multipliers only. Recorded so nobody thinks it is done.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public enum Architecture { Similar = 0, Mixed = 1, AntiOrdered = 2, Ordered = 3 }

    public struct Archetype
    {
        public string Name; public double Weight, CountMul, GapMul, InclMul, MoonMul, BeltChance;
        public Archetype(string n, double w, double c, double g, double i, double m, double b)
        { Name = n; Weight = w; CountMul = c; GapMul = g; InclMul = i; MoonMul = m; BeltChance = b; }
    }

    public struct SystemShape
    {
        public int Archetype;            // index into SystemShapes.Table
        public Architecture Architecture;
        public double CountMul { get { return SystemShapes.Table[Archetype].CountMul; } }
        public double GapMul   { get { return SystemShapes.Table[Archetype].GapMul; } }
        public double InclMul  { get { return SystemShapes.Table[Archetype].InclMul; } }
        public double MoonMul  { get { return SystemShapes.Table[Archetype].MoonMul; } }
        public double BeltChance { get { return SystemShapes.Table[Archetype].BeltChance; } }
        public string Name { get { return SystemShapes.Table[Archetype].Name + "/" + Architecture; } }
    }

    public static class SystemShapes
    {
        // v2, SystemGenerator.cs, `Archetypes` -- the same seven rows, the same order.
        public static readonly Archetype[] Table =
        {
            new Archetype("Standard",  32, 1.00, 1.00, 1.00, 1.00, 0.55),
            new Archetype("Compact",   18, 1.15, 0.55, 0.70, 0.85, 0.35),
            new Archetype("Sparse",    16, 0.75, 1.70, 1.10, 0.90, 0.70),
            new Archetype("MoonHeavy", 14, 0.85, 1.10, 1.00, 2.10, 0.50),
            new Archetype("Belted",    10, 0.90, 1.20, 0.90, 0.80, 1.00),
            new Archetype("Inclined",   6, 1.00, 1.00, 3.20, 1.00, 0.55),
            new Archetype("Twinned",    4, 1.05, 1.00, 0.80, 1.00, 0.45),
        };

        public static readonly double[] ArchitectureWeight = { 76, 12, 8, 4 };   // Similar, Mixed, Anti, Ordered

        /// <summary>v2's PickArchetype: a roll against the sum of the weights, walked down.</summary>
        public static int PickArchetype(double u01)
        {
            double total = 0; foreach (var a in Table) total += a.Weight;
            double roll = u01 * total;
            for (int i = 0; i < Table.Length; i++) { roll -= Table[i].Weight; if (roll <= 0) return i; }
            return 0;
        }

        public static Architecture PickArchitecture(double u01)
        {
            double total = 0; foreach (var w in ArchitectureWeight) total += w;
            double roll = u01 * total;
            for (int i = 0; i < ArchitectureWeight.Length; i++) { roll -= ArchitectureWeight[i]; if (roll <= 0) return (Architecture)i; }
            return Architecture.Similar;
        }

        /// <summary>Every system's shape: rolled on their own streams, then the appearance guarantee.</summary>
        public static SystemShape[] Roll(ulong galaxySeed, int systems)
        {
            var s = new SystemShape[systems];
            for (int i = 0; i < systems; i++)
            {
                var a = new DeterministicRandom(SeedFactory.Derive(galaxySeed, "archetype", i));
                var b = new DeterministicRandom(SeedFactory.Derive(galaxySeed, "architecture", i));
                s[i].Archetype = PickArchetype(a.NextDouble());
                s[i].Architecture = PickArchitecture(b.NextDouble());
            }
            Guarantee(s, Table.Length, x => x.Archetype, (x, v) => { x.Archetype = v; return x; });
            Guarantee(s, ArchitectureWeight.Length, x => (int)x.Architecture, (x, v) => { x.Architecture = (Architecture)v; return x; });
            return s;
        }

        /// <summary>Fill each missing category from the most over-represented one, highest system index first.</summary>
        static void Guarantee(SystemShape[] s, int categories, Func<SystemShape, int> get, Func<SystemShape, int, SystemShape> set)
        {
            if (s.Length < categories) return;           // too few systems to hold every category
            var count = new int[categories];
            foreach (var x in s) count[get(x)]++;
            for (int missing = 0; missing < categories; missing++)
            {
                if (count[missing] > 0) continue;
                int most = 0;
                for (int c = 1; c < categories; c++) if (count[c] > count[most]) most = c;
                for (int i = s.Length - 1; i >= 0; i--)
                    if (get(s[i]) == most) { s[i] = set(s[i], missing); count[most]--; count[missing]++; break; }
            }
        }

        /// <summary>
        /// Reorder or narrow a system's planet radii by its architecture. Planets only, before moons are sized.
        /// Ordered: small inside, large outside. Anti-ordered: the reverse. Similar: pulled to within a fifth of
        /// their spread around the median ("peas in a pod"). Mixed: left as drawn.
        /// </summary>
        public static void ApplyArchitecture(Architecture a, double[] radii, int n, double minRadius, double maxRadius)
        {
            if (n < 2) return;
            switch (a)
            {
                case Architecture.Ordered: Array.Sort(radii, 0, n); break;
                case Architecture.AntiOrdered: Array.Sort(radii, 0, n); Array.Reverse(radii, 0, n); break;
                case Architecture.Similar:
                {
                    var c = new double[n]; Array.Copy(radii, c, n); Array.Sort(c);
                    double med = c[n / 2];
                    for (int i = 0; i < n; i++)
                    {
                        double r = med + (radii[i] - med) * 0.2;
                        radii[i] = Math.Max(minRadius, Math.Min(maxRadius, r));
                    }
                    break;
                }
                default: break;
            }
        }
    }
}
