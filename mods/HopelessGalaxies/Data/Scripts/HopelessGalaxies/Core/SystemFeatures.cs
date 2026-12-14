// BELTS, RINGS AND CAPTURED ROCKS -- ProceduralSystems v2's rules (SystemGenerator.AddBelts / AddAsteroids),
// with the defaults from v2's ModConfig. As DATA here; spawning them is the game side's job.
//
// v2's hard-won rules, kept:
//   * Roll HOW MANY belts first, then find homes for them ("Measured: 100% of systems had the maximum before
//     this change"). The archetype's BeltChance is the per-slot chance, so Belted systems carry the most.
//   * A belt only goes in a gap between two planet orbits wide enough to leave a margin of
//     max(4 x surface gap, the largest planet) on both sides -- no planet orbit crosses a belt.
//   * Rings: only round planets at least RingParentMinSizeKm across, at RingChance, starting at 1.6-2.1 of the
//     planet's radius. Owner: "the rings in v2 never worked but belts did so it is not a straight port" --
//     rings are marked to be DRAWN (Real Gas Giants), never populated with rocks (1,434 rocks for one ring
//     system is the arithmetic that rules that out).
//   * Captured rocks: AsteroidMoonChance and AsteroidSwarmChance are SEPARATE questions (is there one; then
//     each further slot); sizes on a power law, not uniform; placed OUTSIDE the real-moon band
//     (MoonMaxOrbitFactor x AsteroidMoonOrbitPad parent radii) rather than detecting collisions afterwards.
//   * One binary rock per system at BinaryAsteroidChance, in a planet gap, with a companion.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public enum FeatureKind { Belt = 0, Ring = 1, Rock = 2, BinaryRock = 3, Companion = 4 }

    public struct Feature
    {
        public FeatureKind Kind;
        public int System, ParentBody;          // ParentBody: index into the generated list AT BUILD TIME, -1 for the star
        public ulong ParentSeed;                // the parent body's seed: the stable way to find it again (0 = the star)
        public string Name;
        public ulong Seed;
        public double X, Y, Z;                  // belt/ring: centre; rock: position
        public double InnerR, OuterR, Thickness, Inclination, Yaw;   // belt / ring
        public int Count;                       // rocks in a belt (rings: 0, they are drawn)
        public double MinRockR, MaxRockR;
        public double Radius;                   // a single rock
        public bool Spawned;
    }

    public sealed class FeatureSettings
    {
        public int MaxBelts = 2, MinBeltRocks = 40, MaxBeltRocks = 90;
        public double MinAsteroidRadiusM = 90, MaxAsteroidRadiusM = 420;
        public int MaxRings = 2; public double RingChance = 0.25, RingParentMinSizeKm = 95;
        public double AsteroidMoonChance = 0.30, AsteroidSwarmChance = 0.55; public int AsteroidMoonMaxCount = 3;
        public double MoonMaxOrbitFactor = 6.0, AsteroidMoonOrbitPad = 1.6, AsteroidMoonShellWidth = 2.4;
        public double AsteroidMoonMinRadiusM = 1200, AsteroidMoonMaxRadiusM = 9500, AsteroidSizeExponent = 2.2;
        public double AsteroidInclinationDeg = 62, BinaryAsteroidChance = 0.45, BinaryCompanionRatio = 0.22;
        public double MaxInclination = 0.12;
    }

    public static class SystemFeatures
    {
        static readonly string[] Roman = { "I", "II", "III", "IV", "V", "VI", "VII", "VIII" };

        public static List<Feature> Build(ulong galaxySeed, IList<Star> stars, IList<Body> bodies, SystemShape[] shapes,
                                          int firstSystem, FeatureSettings fs, double surfaceGapM, double maxPlanetDiameterM)
        {
            var list = new List<Feature>();
            for (int s = firstSystem; s < stars.Count; s++)
            {
                int si = s - firstSystem;
                double beltChance = shapes != null && si < shapes.Length ? shapes[si].BeltChance : 0.55;
                var rng = new DeterministicRandom(SeedFactory.Derive(galaxySeed, "features", si));
                var st = stars[s];
                // the planets of this system, by orbit
                var planets = new List<int>();
                for (int i = 0; i < bodies.Count; i++) if (bodies[i].System == s && !bodies[i].IsMoon) planets.Add(i);
                planets.Sort((a, b) => Dist(bodies[a], st).CompareTo(Dist(bodies[b], st)));
                var orbit = new List<double>(); foreach (var p in planets) orbit.Add(Dist(bodies[p], st));

                // ---- belts ----
                int want = 0;
                for (int k = 0; k < fs.MaxBelts; k++) if (rng.NextDouble() < beltChance) want++;
                int made = 0;
                double margin = Math.Max(surfaceGapM * 4.0, maxPlanetDiameterM);
                for (int i = 0; i + 1 < orbit.Count && made < want; i++)
                {
                    // the gap is between the OUTER edge of planet i's moons and the INNER edge of planet i+1's
                    double inner = orbit[i] + ReachAround(bodies, planets[i], s);
                    double outer = orbit[i + 1] - ReachAround(bodies, planets[i + 1], s);
                    double gap = outer - inner;
                    if (gap < margin * 3.0) continue;
                    double bIn = inner + margin, bOut = outer - margin;
                    if (bOut <= bIn) continue;
                    double width = (bOut - bIn) * rng.NextDouble(0.25, 0.70);
                    double start = bIn + (bOut - bIn - width) * rng.NextDouble();
                    var f = new Feature
                    {
                        Kind = FeatureKind.Belt, System = s, ParentBody = -1, Name = "S" + si + " Belt " + Roman[made],
                        X = st.X, Y = st.Y, Z = st.Z, InnerR = start, OuterR = start + width,
                        Thickness = width * rng.NextDouble(0.06, 0.20),
                        Inclination = rng.NextDouble(-fs.MaxInclination, fs.MaxInclination),
                        Yaw = rng.NextDouble(0, Math.PI * 2), Seed = rng.NextUInt64(),
                        Count = rng.NextInt(fs.MinBeltRocks, fs.MaxBeltRocks + 1),
                        MinRockR = fs.MinAsteroidRadiusM, MaxRockR = fs.MaxAsteroidRadiusM,
                    };
                    list.Add(f); made++;
                }

                // ---- rings (drawn, never populated) ----
                int rings = 0;
                foreach (int p in planets)
                {
                    if (rings >= fs.MaxRings) break;
                    var pb = bodies[p];
                    if (pb.Radius * 2.0 < fs.RingParentMinSizeKm * 1000.0) continue;
                    if (rng.NextDouble() > fs.RingChance) continue;
                    var f = new Feature
                    {
                        Kind = FeatureKind.Ring, System = s, ParentBody = p, ParentSeed = pb.Seed, Name = pb.Name + " Ring",
                        X = pb.X, Y = pb.Y, Z = pb.Z, InnerR = pb.Radius * rng.NextDouble(1.6, 2.1),
                        Thickness = pb.Radius * rng.NextDouble(0.02, 0.06), Inclination = rng.NextDouble(-0.35, 0.35),
                        Yaw = rng.NextDouble(0, Math.PI * 2), Seed = rng.NextUInt64(), Count = 0,
                    };
                    f.OuterR = f.InnerR + pb.Radius * rng.NextDouble(0.5, 1.3);
                    list.Add(f); rings++;
                }

                // ---- captured rocks round the big planets ----
                foreach (int p in planets)
                {
                    var pb = bodies[p];
                    // v2 gates on MoonParentMinSize; the exterior frame bounds that gate to the planet floor
                    // (CatalogueFrame.FromV2Config), so every generated planet qualifies.
                    if (rng.NextDouble() >= fs.AsteroidMoonChance) continue;
                    int n = 1;
                    for (int slot = 1; slot < fs.AsteroidMoonMaxCount; slot++) if (rng.NextDouble() < fs.AsteroidSwarmChance) n++;
                    double inner = pb.Radius * fs.MoonMaxOrbitFactor * fs.AsteroidMoonOrbitPad;
                    double ringTop = RingTop(list, p);
                    if (ringTop > 0) inner = Math.Max(inner, ringTop + fs.AsteroidMoonMaxRadiusM * 2.0);
                    double outerR = inner * fs.AsteroidMoonShellWidth;
                    for (int k = 0; k < n; k++)
                    {
                        double lo = inner + (outerR - inner) * k / n, hi = inner + (outerR - inner) * (k + 1) / n;
                        double orb = lo + (hi - lo) * rng.NextDouble();
                        double r = RockRadius(rng, fs);
                        double x, y, z; OrbitPoint(pb.X, pb.Y, pb.Z, orb, rng, fs.AsteroidInclinationDeg, out x, out y, out z);
                        list.Add(new Feature { Kind = FeatureKind.Rock, System = s, ParentBody = p, ParentSeed = pb.Seed, Name = pb.Name + " Rock" + (n > 1 ? " " + Roman[k] : ""),
                                               X = x, Y = y, Z = z, Radius = r, Seed = rng.NextUInt64() });
                    }
                }

                // ---- one binary rock in a planet gap ----
                if (rng.NextDouble() < fs.BinaryAsteroidChance && orbit.Count >= 2)
                {
                    double primaryR = rng.NextDouble(fs.AsteroidMoonMinRadiusM * 2.0, fs.AsteroidMoonMaxRadiusM);
                    int g0 = rng.NextInt(0, orbit.Count - 1);
                    double across = 0.35 + 0.30 * rng.NextDouble();
                    double pad = primaryR * 8.0;
                    for (int k = 0; k < orbit.Count - 1; k++)
                    {
                        int g = (g0 + k) % (orbit.Count - 1);
                        double lo = orbit[g] + ReachAround(bodies, planets[g], s), hi = orbit[g + 1] - ReachAround(bodies, planets[g + 1], s);
                        if (hi - lo < pad * 4) continue;
                        double cand = lo + (hi - lo) * across;
                        if (HitsBelt(list, s, cand, pad)) continue;
                        double x, y, z; OrbitPoint(st.X, st.Y, st.Z, cand, rng, 20.0, out x, out y, out z);
                        string stem = bodies[planets[g]].Name ?? "Binary";
                        list.Add(new Feature { Kind = FeatureKind.BinaryRock, System = s, ParentBody = -1, Name = stem + " Binary", X = x, Y = y, Z = z, Radius = primaryR, Seed = rng.NextUInt64() });
                        double compOrbit = primaryR * (3.5 + 2.5 * rng.NextDouble());
                        double cx, cy, cz; OrbitPoint(x, y, z, compOrbit, rng, 20.0, out cx, out cy, out cz);
                        list.Add(new Feature { Kind = FeatureKind.Companion, System = s, ParentBody = -1, Name = stem + " Binary b", X = cx, Y = cy, Z = cz,
                                               Radius = Math.Max(fs.AsteroidMoonMinRadiusM * 0.5, primaryR * fs.BinaryCompanionRatio), Seed = rng.NextUInt64() });
                        break;
                    }
                }
            }
            return list;
        }

        /// <summary>
        /// Rock k of a belt: where it is and how big, a pure function of the belt (so a reload finds the same rock).
        /// Uniform in area across the annulus, within the belt's thickness, in the belt's tilted plane; radius on
        /// v2's power law between the belt's smallest and largest rock.
        /// </summary>
        public static void BeltRock(Feature f, int k, double sizeExponent, out double x, out double y, out double z, out double radius)
        {
            var r = new DeterministicRandom(SeedFactory.Derive(f.Seed, "rock", k));
            double a = r.NextDouble() * Math.PI * 2;
            double rin2 = f.InnerR * f.InnerR, rout2 = f.OuterR * f.OuterR;
            double d = Math.Sqrt(rin2 + (rout2 - rin2) * r.NextDouble());
            double h = (r.NextDouble() - 0.5) * f.Thickness;
            // in the belt's own plane: (d cos a, h, d sin a), tilted about X by Inclination, turned about Y by Yaw
            double px = d * Math.Cos(a), py = h, pz = d * Math.Sin(a);
            double ci = Math.Cos(f.Inclination), si = Math.Sin(f.Inclination);
            double ty = py * ci - pz * si, tz = py * si + pz * ci;
            double cy = Math.Cos(f.Yaw), sy = Math.Sin(f.Yaw);
            x = f.X + px * cy + tz * sy; y = f.Y + ty; z = f.Z - px * sy + tz * cy;
            radius = f.MinRockR + (f.MaxRockR - f.MinRockR) * Math.Pow(r.NextDouble(), sizeExponent);
        }

        static double Dist(Body b, Star s) { double dx = b.X - s.X, dy = b.Y - s.Y, dz = b.Z - s.Z; return Math.Sqrt(dx * dx + dy * dy + dz * dz); }

        /// <summary>How far a planet's own moons reach from its centre (its radius when it has none).</summary>
        static double ReachAround(IList<Body> bodies, int p, int s)
        {
            var pb = bodies[p]; double r = pb.Radius;
            for (int i = 0; i < bodies.Count; i++)
            {
                var m = bodies[i];
                if (m.System != s || !m.IsMoon || m.Parent != p) continue;
                double dx = m.X - pb.X, dy = m.Y - pb.Y, dz = m.Z - pb.Z;
                r = Math.Max(r, Math.Sqrt(dx * dx + dy * dy + dz * dz) + m.Radius);
            }
            return r;
        }

        static double RingTop(List<Feature> list, int parent)
        {
            double top = 0; foreach (var f in list) if (f.Kind == FeatureKind.Ring && f.ParentBody == parent) top = Math.Max(top, f.OuterR);
            return top;
        }

        static bool HitsBelt(List<Feature> list, int s, double r, double pad)
        {
            foreach (var f in list) if (f.Kind == FeatureKind.Belt && f.System == s && r + pad > f.InnerR && r - pad < f.OuterR) return true;
            return false;
        }

        static double RockRadius(DeterministicRandom rng, FeatureSettings fs)
        {
            double t = Math.Pow(rng.NextDouble(), fs.AsteroidSizeExponent);
            return fs.AsteroidMoonMinRadiusM + (fs.AsteroidMoonMaxRadiusM - fs.AsteroidMoonMinRadiusM) * t;
        }

        static void OrbitPoint(double cx, double cy, double cz, double radius, DeterministicRandom rng, double maxTiltDeg, out double x, out double y, out double z)
        {
            double th = rng.NextDouble() * Math.PI * 2;
            double cap = maxTiltDeg * Math.PI / 180.0;
            double mag = cap * (0.35 + 0.65 * rng.NextDouble());
            double incl = rng.NextDouble() < 0.5 ? mag : -mag;
            x = cx + radius * Math.Cos(th) * Math.Cos(incl);
            y = cy + radius * Math.Sin(incl);
            z = cz + radius * Math.Sin(th) * Math.Cos(incl);
        }
    }
}
