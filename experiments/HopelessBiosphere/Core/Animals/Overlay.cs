using System;
using System.Collections.Generic;

namespace HopelessBiosphere.Animals
{
    /// <summary>One thing to draw. No game types: a line, or a dot.</summary>
    public struct Mark
    {
        public double AX, AY, AZ;      // start, or the dot's centre
        public double BX, BY, BZ;      // end, for a line
        public double Size;            // metres: a dot's radius, a line's thickness
        public float R, G, B, A;
        public bool Dot;
        public string Why;             // what this mark is, for the probe and the log
    }

    /// <summary>
    /// What the simulation looks like, drawn in the world.
    ///
    /// THE REASON THIS EXISTS. This whole project has run blind. Territories,
    /// prey density, dens, the water map and the presence bands are all
    /// numbers nobody has ever seen, and several of the faults this session
    /// caught - a dead pack never releasing its ground, deer crowding out
    /// wolves, pups costing the pack its bodies - would have been obvious in
    /// seconds on screen. The checks prove the model is self-consistent;
    /// this is the other half, which is whether it matches the world.
    ///
    /// IT NEEDS NO SHADER PATCH. Everything here is ordinary transparent
    /// geometry, which the engine has drawn since forever. The shader lever
    /// is for things billboards genuinely cannot do; reaching for it because
    /// it is interesting is how a day's work becomes a fortnight's.
    ///
    /// Pure, so the hard part - what to draw, and not drawing ten thousand
    /// of them - is checkable without the game. GameBridge only turns these
    /// into draw calls.
    /// </summary>
    public static class Overlay
    {
        /// <summary>
        /// The most marks that will ever be emitted in one frame.
        ///
        /// A planet carries six thousand deer and a debug view that draws
        /// one billboard each is not a debug view, it is a way of finding
        /// out what your frame time was. The cap is enforced in Build, and
        /// what gets dropped is decided by what matters least - see Build.
        /// </summary>
        public const int MaxMarks = 1500;

        /// <summary>Segments in a ring. Enough to read as a circle at range.</summary>
        public const int RingSegments = 48;

        /// <summary>
        /// Build the whole overlay for one planet.
        ///
        /// up is the local up at the player, which the simulation cannot
        /// know and the game can: rings are laid flat against it so they
        /// sit on the ground rather than slicing through the planet.
        /// </summary>
        public static void Build(PlanetPopulation planet, IList<double[]> players,
                                 double[] up, List<Mark> into)
        {
            if (into == null) return;
            into.Clear();
            if (planet == null) return;

            double[] u = Normalise(up);
            double[] e1, e2;
            Basis(u, out e1, out e2);

            // ---- the presence bands, first, because they are the cheapest
            // thing to get wrong and the hardest to see. 150 m and 1000 m
            // are Keen's own wildlife distances.
            if (players != null)
            {
                for (int i = 0; i < players.Count && i < 8; i++)
                {
                    var p = players[i];
                    if (p == null || p.Length < 3) continue;
                    Ring(into, p, e1, e2, Presence.SpawnMetres, 0.25f, 0.85f, 0.35f, 0.5f,
                         0.6, "spawn band");
                    Ring(into, p, e1, e2, Presence.DespawnMetres, 0.85f, 0.35f, 0.25f, 0.35f,
                         1.5, "despawn band");
                }
            }

            // ---- territories, one ring each, so a leaked claim is visible
            for (int i = 0; i < planet.Territories.Count; i++)
            {
                var t = planet.Territories[i];
                var c = new[] { t.X, t.Y, t.Z };
                float h = Hue(t.PackId);
                Ring(into, c, e1, e2, t.Radius, h, 1.0f - h, 0.9f, 0.45f, 3.0, "territory");
            }

            // ---- water
            if (planet.Water != null)
            {
                for (int i = 0; i < planet.Water.Holes.Count && i < 64; i++)
                {
                    var w = planet.Water.Holes[i];
                    var c = new[] { w.X, w.Y, w.Z };
                    float a = w.Permanent ? 0.6f : 0.3f;
                    Ring(into, c, e1, e2, Math.Max(4.0, w.RadiusMetres),
                         0.25f, 0.55f, 0.95f, a, 1.0, w.Permanent ? "water" : "water (seasonal)");
                }
            }

            // ---- the animals, and ESPECIALLY the ones with no body
            //
            // An animal the simulation believes in but the engine has never
            // heard of is the thing this overlay exists to show. Embodied
            // ones are drawn hollow and small; the rest are drawn solid, so
            // the eye goes to the part of the population that is invisible.
            for (int p = 0; p < planet.Packs.Count; p++)
            {
                var group = planet.Packs[p];
                for (int i = 0; i < group.Members.Count; i++)
                {
                    var a = group.Members[i];
                    if (a == null || !a.Alive) continue;
                    if (into.Count >= MaxMarks) return;

                    bool prey = a.Gene.Species.Diet == Diet.Herbivore;
                    bool body = a.BotId != 0;
                    bool hidden = Growth.Hidden(a);

                    float r = prey ? 0.75f : 0.95f;
                    float g = prey ? 0.65f : 0.35f;
                    float b = prey ? 0.35f : 0.25f;
                    if (hidden) { r *= 0.7f; g *= 0.7f; b = 0.6f; }

                    into.Add(new Mark
                    {
                        AX = a.X, AY = a.Y, AZ = a.Z,
                        Size = hidden ? 0.5 : (body ? 0.6 : 1.1),
                        R = r, G = g, B = b, A = body ? 0.35f : 0.9f,
                        Dot = true,
                        Why = (prey ? "deer" : "wolf") + (hidden ? " (hidden)" : "")
                            + (body ? "" : " NO BODY")
                    });
                }
            }

            for (int i = 0; i < planet.Dispersers.Count; i++)
            {
                var a = planet.Dispersers[i];
                if (a == null || !a.Alive) continue;
                if (into.Count >= MaxMarks) return;
                into.Add(new Mark
                {
                    AX = a.X, AY = a.Y, AZ = a.Z, Size = 1.1,
                    R = 1.0f, G = 0.85f, B = 0.2f, A = 0.9f, Dot = true,
                    Why = "disperser"
                });
            }
        }

        /// <summary>A ring laid flat on the ground, as line segments.</summary>
        static void Ring(List<Mark> into, double[] centre, double[] e1, double[] e2,
                         double radius, float r, float g, float b, float a,
                         double thickness, string why)
        {
            if (radius <= 0.0) return;
            double prevX = 0, prevY = 0, prevZ = 0;
            for (int i = 0; i <= RingSegments; i++)
            {
                double t = 2.0 * Math.PI * i / RingSegments;
                double c = Math.Cos(t) * radius, s = Math.Sin(t) * radius;
                double x = centre[0] + e1[0] * c + e2[0] * s;
                double y = centre[1] + e1[1] * c + e2[1] * s;
                double z = centre[2] + e1[2] * c + e2[2] * s;
                if (i > 0)
                {
                    if (into.Count >= MaxMarks) return;
                    into.Add(new Mark
                    {
                        AX = prevX, AY = prevY, AZ = prevZ,
                        BX = x, BY = y, BZ = z,
                        Size = thickness, R = r, G = g, B = b, A = a,
                        Dot = false, Why = why
                    });
                }
                prevX = x; prevY = y; prevZ = z;
            }
        }

        static double[] Normalise(double[] v)
        {
            if (v == null || v.Length < 3) return new[] { 0.0, 1.0, 0.0 };
            double n = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
            if (n < 1e-9) return new[] { 0.0, 1.0, 0.0 };
            return new[] { v[0] / n, v[1] / n, v[2] / n };
        }

        /// <summary>Two axes at right angles to up, so a ring lies flat.</summary>
        static void Basis(double[] u, out double[] e1, out double[] e2)
        {
            // Pick whichever world axis is least aligned with up, or the
            // cross product collapses and the ring becomes a line.
            double[] seed = Math.Abs(u[1]) < 0.9 ? new[] { 0.0, 1.0, 0.0 }
                                                 : new[] { 1.0, 0.0, 0.0 };
            e1 = Normalise(Cross(seed, u));
            e2 = Normalise(Cross(u, e1));
        }

        static double[] Cross(double[] a, double[] b)
        {
            return new[]
            {
                a[1] * b[2] - a[2] * b[1],
                a[2] * b[0] - a[0] * b[2],
                a[0] * b[1] - a[1] * b[0]
            };
        }

        /// <summary>A stable colour per pack, so a territory keeps its own.</summary>
        static float Hue(int packId)
        {
            int h = packId * 2654435761u.GetHashCode();
            h = (h ^ (h >> 13)) & 0x7FFFFFFF;
            return (h % 1000) / 1000.0f;
        }
    }
}
