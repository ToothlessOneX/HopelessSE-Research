// THE SYSTEM, AS THE SAVE HAS IT.
//
// Hopeless System Map draws whatever planets the world actually contains -- the base game's star
// system, a modded one, a planet a player spawned an hour ago -- and nothing else. No generated
// galaxy, no seed, no other mod. The session hands this class one Sample per live planet entity
// (SystemMapSession.cs reads them through MyAPIGateway.Entities); this class names no game type,
// so test/ModelCheck.cs can hold it to its numbers offline.
//
// WHAT IT DECIDES: which bodies are MOONS, and of what.
//
// Space Engineers planets do not orbit. A "moon" is a small world parked near a big one, and the
// game records no relationship between them. So the relationship is read off the geometry, by a
// rule that is CHOSEN and stated here rather than hidden:
//
//   B is a moon of A when A is clearly the bigger world (radius >= MoonSizeRatio x B's) and B sits
//   within MoonReach x A's radius of A's centre. If several A qualify, the one B is nearest to,
//   measured in A's radii, wins. A moon is never itself a parent (no moons of moons).
//
// Why those numbers: in the base game's star system each moon sits 2.5-3.0 parent radii from its
// planet (Moon/EarthLike, Europa/Mars, Titan/Alien: 149-178 km from 60 km worlds), while planets
// are millions of metres apart -- more than thirty planet radii. MoonReach = 6 sits far from both,
// so a moved moon or a bigger modded system does not tip the answer. MoonSizeRatio = 1.5 keeps two
// similar worlds parked side by side from being called planet and moon.
using System;
using System.Collections.Generic;

namespace HopelessSystemMap.Core
{
    /// <summary>One planet entity, as read from the game. Plain numbers only.</summary>
    public struct Sample
    {
        public long Id;                    // entity id: identity across rescans
        public string Name;                // what the save calls it (StorageName), may be null
        public string Subtype;             // the planet generator's subtype (EarthLike, Mars ...)
        public double X, Y, Z;             // centre, world metres
        public double Radius;              // average radius, m
        public double MinRadius, MaxRadius;// lowest and highest ground, m from the centre
        public double AtmosphereRadius;    // m from the centre; 0 when there is no atmosphere
        public double SurfaceGravity;      // g at the surface
        public bool HasAtmosphere;
        public double AirDensity;          // at the surface, 0..1 (the generator's Atmosphere.Density)
        public double Oxygen;              // at the surface, 0..1 (the generator's Atmosphere.OxygenDensity)
        public string SurfaceMaterial;     // the generator's default surface material subtype, may be null
    }

    public sealed class Body
    {
        public Sample S;
        public int Index;
        public string Label;               // short, for the map
        public bool IsMoon;
        public int Parent = -1;            // index of the planet a moon belongs to
        public readonly List<int> Moons = new List<int>();
        public int Rgb;                    // the colour the map draws it in
        public string Kind;                // one word or two: "oxygen world", "airless moon" ...
        public double X { get { return S.X; } }
        public double Y { get { return S.Y; } }
        public double Z { get { return S.Z; } }
        public double Radius { get { return S.Radius; } }
    }

    public sealed class SystemModel
    {
        public const double MoonReach = 6.0;          // CHOSEN, see the header
        public const double MoonSizeRatio = 1.5;      // CHOSEN, see the header

        public readonly List<Body> Bodies = new List<Body>();
        /// <summary>Planets (not moons), nearest the world origin first: the order the system strip shows them in.</summary>
        public readonly List<int> Planets = new List<int>();
        public double CX, CY, CZ;                     // centre of the bodies' bounding sphere, m
        public double Reach;                          // its radius, m (0 with no bodies)
        public int Version;                           // bumps whenever the set of bodies changes
        string m_signature = "";

        /// <summary>
        /// Rebuild from a fresh read of the world. Returns true when anything changed. A rescan that finds
        /// the same planets in the same places (within a metre) keeps the same model, so the screens do
        /// not re-frame every few seconds.
        /// </summary>
        public bool Update(List<Sample> samples)
        {
            // A plain loop, not RemoveAll(lambda): Predicate<T> has no shipped precedent on the script whitelist.
            var list = new List<Sample>();
            if (samples != null)
                foreach (var s in samples)
                    if (s.Radius > 0 && !double.IsNaN(s.X) && !double.IsNaN(s.Y) && !double.IsNaN(s.Z)) list.Add(s);
            list.Sort((a, b) => a.Id.CompareTo(b.Id));
            string sig = Signature(list);
            if (sig == m_signature) return false;
            m_signature = sig;
            Build(list);
            Version++;
            return true;
        }

        static string Signature(List<Sample> list)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var s in list)
                sb.Append(s.Id).Append(':').Append(Math.Round(s.X)).Append(',').Append(Math.Round(s.Y)).Append(',')
                  .Append(Math.Round(s.Z)).Append(',').Append(Math.Round(s.Radius)).Append(';');
            return sb.ToString();
        }

        void Build(List<Sample> list)
        {
            Bodies.Clear(); Planets.Clear();
            for (int i = 0; i < list.Count; i++) Bodies.Add(new Body { S = list[i], Index = i });

            // Moons: biggest worlds first, so a body is weighed against every possible parent.
            var bySize = new List<int>();
            for (int i = 0; i < Bodies.Count; i++) bySize.Add(i);
            bySize.Sort((a, b) => Bodies[b].Radius != Bodies[a].Radius ? Bodies[b].Radius.CompareTo(Bodies[a].Radius) : a.CompareTo(b));
            foreach (int b in bySize)
            {
                var B = Bodies[b];
                int best = -1; double bestRel = double.MaxValue;
                foreach (int a in bySize)
                {
                    if (a == b) continue;
                    var A = Bodies[a];
                    if (A.IsMoon) continue;                                     // no moons of moons
                    if (A.Radius < MoonSizeRatio * B.Radius) continue;         // not clearly the bigger world
                    double rel = Dist(A, B) / A.Radius;
                    if (rel <= MoonReach && rel < bestRel) { bestRel = rel; best = a; }
                }
                if (best >= 0) { B.IsMoon = true; B.Parent = best; }
            }
            for (int i = 0; i < Bodies.Count; i++)
            {
                var B = Bodies[i];
                if (B.IsMoon) Bodies[B.Parent].Moons.Add(i);
                else Planets.Add(i);
            }
            Planets.Sort((a, b) =>
            {
                double da = Bodies[a].X * Bodies[a].X + Bodies[a].Y * Bodies[a].Y + Bodies[a].Z * Bodies[a].Z;
                double db = Bodies[b].X * Bodies[b].X + Bodies[b].Y * Bodies[b].Y + Bodies[b].Z * Bodies[b].Z;
                return da != db ? da.CompareTo(db) : a.CompareTo(b);
            });
            foreach (var B in Bodies)
            {
                B.Moons.Sort((a, b) => Dist(B, Bodies[a]).CompareTo(Dist(B, Bodies[b])));
                B.Label = LabelFor(B.S);
                Classify(B);
            }
            Bound();
        }

        public static double Dist(Body a, Body b)
        {
            double dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>
        /// A planet's map label. A save names its planets like "EarthLike-1234567d120000" (the generator,
        /// then a seed and size); the part before the first dash is the readable one. A name with no
        /// such tail is kept whole, and a missing name falls back to the generator's subtype.
        /// </summary>
        public static string LabelFor(Sample s)
        {
            string n = !string.IsNullOrEmpty(s.Name) ? s.Name : !string.IsNullOrEmpty(s.Subtype) ? s.Subtype : "planet";
            int dash = n.IndexOf('-');
            if (dash > 0)
            {
                string tail = n.Substring(dash + 1);
                bool generated = tail.Length > 0;
                foreach (char c in tail) if (!(char.IsDigit(c) || c == 'd' || c == '-')) { generated = false; break; }
                if (generated) n = n.Substring(0, dash);
            }
            return n;
        }

        /// <summary>
        /// The colour and word the map gives a body, from what the planet itself says: breathable air,
        /// other air, or none, and an icy default surface. CHOSEN as icon colours -- they are a legend,
        /// not a claim about the planet's actual colour.
        /// </summary>
        static void Classify(Body B)
        {
            var s = B.S;
            string mat = (s.SurfaceMaterial ?? "").ToLowerInvariant();
            bool icy = mat.Contains("ice") || mat.Contains("snow");
            string what = B.IsMoon ? "moon" : "world";
            if (s.HasAtmosphere && s.Oxygen > 0.05) { B.Rgb = icy ? 0x9CC8E8 : 0x4FA36A; B.Kind = (icy ? "icy " : "") + "oxygen " + what; }
            else if (s.HasAtmosphere) { B.Rgb = icy ? 0xB8C4D8 : 0xC8935A; B.Kind = (icy ? "icy " : "") + "airy " + what; }
            else { B.Rgb = icy ? 0xD8E2EC : 0x9A9A9A; B.Kind = (icy ? "icy " : "") + "airless " + what; }
        }

        /// <summary>A sphere holding every body (Ritter's approximate bounding sphere, then grown to fit).</summary>
        void Bound()
        {
            if (Bodies.Count == 0) { CX = CY = CZ = 0; Reach = 0; return; }
            if (Bodies.Count == 1) { CX = Bodies[0].X; CY = Bodies[0].Y; CZ = Bodies[0].Z; Reach = Bodies[0].Radius; return; }
            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
            foreach (var b in Bodies)
            {
                minX = Math.Min(minX, b.X - b.Radius); maxX = Math.Max(maxX, b.X + b.Radius);
                minY = Math.Min(minY, b.Y - b.Radius); maxY = Math.Max(maxY, b.Y + b.Radius);
                minZ = Math.Min(minZ, b.Z - b.Radius); maxZ = Math.Max(maxZ, b.Z + b.Radius);
            }
            CX = (minX + maxX) * 0.5; CY = (minY + maxY) * 0.5; CZ = (minZ + maxZ) * 0.5;
            Reach = 0;
            foreach (var b in Bodies)
            {
                double dx = b.X - CX, dy = b.Y - CY, dz = b.Z - CZ;
                Reach = Math.Max(Reach, Math.Sqrt(dx * dx + dy * dy + dz * dz) + b.Radius);
            }
        }

        /// <summary>The body whose name or label matches, case-insensitively, or -1.</summary>
        public int Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            for (int i = 0; i < Bodies.Count; i++)
                if (string.Equals(Bodies[i].Label, name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Bodies[i].S.Name, name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
    }
}
