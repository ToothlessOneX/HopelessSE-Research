// WHICH OF THE WORLD'S OWN PLANETS ARE MOONS. The base game records no parent, so it is inferred -- the rule
// Hopeless System Map ships: B is a moon of A when A's radius >= 1.5 x B's and B is within 6 of A's radii of
// A's centre; the nearest qualifying parent wins; no moons of moons. Pure, so the harness checks it.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public static class HomeMoons
    {
        public const double MoonReach = 6.0;
        public const double MoonSizeRatio = 1.5;

        /// <summary>Pure; the harness runs it on the base-game layout.</summary>
        public static void Infer(List<SuppliedBody> bodies)
        {
            var order = new List<int>();
            for (int i = 0; i < bodies.Count; i++) order.Add(i);
            order.Sort((a, b) => bodies[b].RadiusM.CompareTo(bodies[a].RadiusM));
            foreach (int bi in order)
            {
                var B = bodies[bi];
                int best = -1; double bestRel = double.MaxValue;
                foreach (int ai in order)
                {
                    if (ai == bi) continue;
                    var A = bodies[ai];
                    if (A.IsMoon) continue;
                    if (A.RadiusM < MoonSizeRatio * B.RadiusM) continue;
                    double dx = A.X - B.X, dy = A.Y - B.Y, dz = A.Z - B.Z;
                    double rel = Math.Sqrt(dx * dx + dy * dy + dz * dz) / A.RadiusM;
                    if (rel <= MoonReach && rel < bestRel) { bestRel = rel; best = ai; }
                }
                if (best >= 0) { B.IsMoon = true; B.ParentSupplied = best; bodies[bi] = B; }
            }
        }
    }
}
