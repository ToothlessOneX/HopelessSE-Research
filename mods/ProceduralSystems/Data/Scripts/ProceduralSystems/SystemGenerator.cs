using System;
using System.Collections.Generic;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// Turns a seed into a SystemLayout.
    ///
    /// This class is deliberately PURE: no MyAPIGateway calls, no entity
    /// lookups, no logging to the game, no clock reads. Given a seed it
    /// returns the same layout on any machine at any time. That property is
    /// what lets you regenerate a system to verify a save, and it's what
    /// makes the generator testable outside the game.
    ///
    /// Tune the constants below -- they are the whole design surface.
    /// </summary>
    public static class SystemGenerator
    {
        // No constants -- all tuning comes from ValidatedConfig.

        // ---- Naming --------------------------------------------------------
        //
        // Built from syllables rather than a fixed stem list. The old approach
        // had 16 stems and reused them freely, so one system could contain
        // Pyrea, Pyreis and Pyreor, or Rynix and Rynis. Names that differ by a
        // letter make /procsys goto a guessing game, and moons make it worse
        // because they inherit the parent's name.

        // Pools kept small and plain. A wider pool plus the similarity rule
        // pushed the generator into names like Xounmiodbio and Spiamtiadri:
        // technically distinct, unusable in chat.
        private static readonly string[] Onsets =
        {
            "b", "br", "c", "d", "dr", "f", "g", "h", "k", "kr", "l", "m",
            "n", "p", "r", "s", "sh", "t", "th", "tr", "v", "z"
        };

        /// <summary>Used after a coda: a cluster there stacks 3-4 consonants.</summary>
        private static readonly string[] SimpleOnsets =
        { "b", "d", "l", "m", "n", "r", "s", "t", "v", "z" };

        // Plain vowels repeated so they are drawn more often than the digraphs.
        private static readonly string[] Vowels =
        { "a", "e", "i", "o", "u", "a", "e", "i", "o", "ae", "ei", "ia" };

        private static readonly string[] Codas =
        { "n", "r", "s", "l", "th", "x", "k", "m" };

        private static readonly string[] Tails =
        { "a", "is", "us", "or", "ar", "on", "ix", "yn", "ia" };

        private static string BuildName(DeterministicRandom rng)
        {
            int syllables = rng.NextFloat() < 0.75f ? 2 : 3;
            string outp = "";
            bool afterCoda = false;
            for (int i = 0; i < syllables; i++)
            {
                string[] pool = afterCoda ? SimpleOnsets : Onsets;
                outp += pool[rng.NextInt(pool.Length)] + Vowels[rng.NextInt(Vowels.Length)];
                afterCoda = false;
                if (i < syllables - 1 && rng.NextFloat() < 0.30f)
                {
                    outp += Codas[rng.NextInt(Codas.Length)];
                    afterCoda = true;
                }
            }
            if (rng.NextFloat() < 0.45f && outp.Length > 0 && IsVowel(outp[outp.Length - 1]))
                outp += Tails[rng.NextInt(Tails.Length)];

            // Reject rather than truncate: chopping a name mid-syllable is how
            // you get unpronounceable stubs.
            if (outp.Length < 4 || outp.Length > 9) return null;
            if (!Sayable(outp)) return null;
            return char.ToUpperInvariant(outp[0]) + outp.Substring(1);
        }

        private static bool IsVowel(char c)
        {
            return "aeiouy".IndexOf(char.ToLowerInvariant(c)) >= 0;
        }

        private static bool Sayable(string name)
        {
            int run = 0;
            for (int i = 0; i < name.Length; i++)
            {
                if (IsVowel(name[i])) run = 0;
                else { run++; if (run >= 3) return false; }
            }
            run = 0;
            for (int i = 0; i < name.Length; i++)
            {
                if (IsVowel(name[i])) { run++; if (run >= 3) return false; }
                else run = 0;
            }
            return true;
        }

        /// <summary>
        /// Too close to an existing name to tell apart in chat.
        ///
        /// Shared prefixes are the real problem: Pyrea and Pyreis read as the
        /// same word at a glance, and prefix matching in /procsys goto cannot
        /// separate them either.
        /// </summary>
        private static bool TooSimilar(string candidate, HashSet<string> used)
        {
            string c = candidate.ToLowerInvariant();
            foreach (string u in used)
            {
                string o = u.ToLowerInvariant();
                if (c == o) return true;
                int common = 0;
                int max = Math.Min(c.Length, o.Length);
                while (common < max && c[common] == o[common]) common++;
                if (common >= 3) return true;
                // also reject a one-letter difference at the same length
                if (c.Length == o.Length)
                {
                    int diff = 0;
                    for (int i = 0; i < c.Length; i++) if (c[i] != o[i]) diff++;
                    if (diff <= 1) return true;
                }
            }
            return false;
        }

        // ---- System archetypes ---------------------------------------------
        //
        // Without this every seed draws from one distribution, so systems
        // differ in detail while feeling alike. Rolling a CHARACTER first, then
        // letting it bend spacing, counts and weighting, is what makes two
        // seeds feel like different places rather than reshuffles.

        private struct Archetype
        {
            public readonly string Name;
            public readonly float Weight;
            public readonly float CountMul;    // planet count
            public readonly float GapMul;      // orbit spacing
            public readonly float InclMul;     // inclination spread
            public readonly float MoonMul;     // moon likelihood
            public readonly float BeltChance;  // chance of each candidate belt
            public readonly string Blurb;

            public Archetype(string name, float weight, float countMul, float gapMul,
                             float inclMul, float moonMul, float beltChance, string blurb)
            {
                Name = name; Weight = weight; CountMul = countMul; GapMul = gapMul;
                InclMul = inclMul; MoonMul = moonMul; BeltChance = beltChance; Blurb = blurb;
            }
        }

        private static readonly Archetype[] Archetypes =
        {
            new Archetype("Standard",   32f, 1.00f, 1.00f, 1.00f, 1.00f, 0.55f,
                          "an unremarkable system"),
            new Archetype("Compact",    18f, 1.15f, 0.55f, 0.70f, 0.85f, 0.35f,
                          "crowded, short hops between worlds"),
            new Archetype("Sparse",     16f, 0.75f, 1.70f, 1.10f, 0.90f, 0.70f,
                          "wide and empty, long crossings"),
            new Archetype("MoonHeavy",  14f, 0.85f, 1.10f, 1.00f, 2.10f, 0.50f,
                          "few primaries, each with a retinue"),
            new Archetype("Belted",     10f, 0.90f, 1.20f, 0.90f, 0.80f, 1.00f,
                          "debris-rich, several belts"),
            new Archetype("Inclined",    6f, 1.00f, 1.00f, 3.20f, 1.00f, 0.55f,
                          "no common plane, orbits at odd angles"),
            new Archetype("Twinned",     4f, 1.05f, 1.00f, 0.80f, 1.00f, 0.45f,
                          "co-orbital pairs sharing an orbit"),
        };

        /// <summary>
        /// Held OUT of the Archetypes table on purpose.
        ///
        /// PickArchetype rolls against the sum of the table's weights and walks
        /// down subtracting. Adding an eighth entry would change that sum, and
        /// therefore change which archetype every existing seed rolls -- so
        /// /procsys reseed on a seed someone wrote down would hand them a
        /// different system than the one they saved. Rolling the singularity
        /// separately, on its own stream, leaves every existing seed that is
        /// not a singularity byte-identical to what it was before this feature
        /// existed.
        ///
        /// The high inclination and gap multipliers are not decoration. Planets
        /// have to start beyond the clearance radius anyway, so the system is
        /// wide by construction; leaning into that reads as intentional rather
        /// than as the generator having been pushed around.
        /// </summary>
        private static readonly Archetype SingularityArchetype =
            new Archetype("Singularity", 0f, 0.85f, 1.25f, 1.60f, 1.15f, 0.85f,
                          "a black hole holds the centre; nothing orbits close");

        private static Archetype PickArchetype(DeterministicRandom rng)
        {
            float total = 0f;
            for (int i = 0; i < Archetypes.Length; i++) total += Archetypes[i].Weight;
            float roll = rng.NextFloat(0f, total);
            for (int i = 0; i < Archetypes.Length; i++)
            {
                roll -= Archetypes[i].Weight;
                if (roll <= 0f) return Archetypes[i];
            }
            return Archetypes[0];
        }

        /// <summary>
        /// Every system shape a generated system can come out as, the weighted
        /// table plus Singularity.
        ///
        /// ArchetypeBlurb has always been able to describe a shape by name with
        /// no way to ask what the names are, so anything wanting the full set
        /// -- the Workshop images, for one -- had to keep its own copy and go
        /// stale the next time the table changed. Singularity is included
        /// because it is a shape a system really can be, even though it is held
        /// out of the weighted table and reached another way.
        /// </summary>
        public static string[] ArchetypeNames()
        {
            var names = new string[Archetypes.Length + 1];
            for (int i = 0; i < Archetypes.Length; i++) names[i] = Archetypes[i].Name;
            names[Archetypes.Length] = SingularityArchetype.Name;
            return names;
        }

        public static string ArchetypeBlurb(string name)
        {
            if (string.Equals(SingularityArchetype.Name, name, StringComparison.OrdinalIgnoreCase))
                return SingularityArchetype.Blurb;
            for (int i = 0; i < Archetypes.Length; i++)
                if (string.Equals(Archetypes[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return Archetypes[i].Blurb;
            return "";
        }

        public const string SingularityArchetypeName = "Singularity";

        public static bool IsSingularity(string archetypeName)
        {
            return string.Equals(archetypeName, SingularityArchetypeName,
                                 StringComparison.OrdinalIgnoreCase);
        }

        // ---- Generation --------------------------------------------------

        /// <summary>
        /// Build the world's systems.
        ///
        /// AT SystemCount 1 THIS IS A PASS-THROUGH, and that is not a
        /// convenience, it is the contract. GenerateOne is entered with the
        /// world seed on the streams it has always used, nothing is appended
        /// to it and nothing is translated, so every seed that existed before
        /// this method did produces the identical system. regress/Dump proves
        /// it byte for byte.
        ///
        /// Above 1, each system is a COMPLETE run of the same generator on its
        /// own derived seed: its own archetype, planets, moons, belts and
        /// names. System 0 uses the world seed itself, so turning this up adds
        /// systems beside the one you had rather than replacing it.
        ///
        /// The sub-seeds come off stream 14, which is new. A new stream cannot
        /// perturb an existing one -- the same argument that let streams 7, 8,
        /// 9, 10, 11 and 13 be added to a shipped generator without moving a
        /// single planet in a single existing world.
        /// </summary>
        public static SystemLayout Generate(int seed, ValidatedConfig cfg)
        {
            int systems = cfg != null ? cfg.SystemCount : 1;
            if (systems <= 1) return GenerateOne(seed, cfg);

            SystemLayout merged = GenerateOne(seed, cfg);
            StampSystemIndex(merged, 0);
            merged.SystemCentres.Add(new SerializableVector3D(merged.CentreVector));
            merged.NormaliseStars();

            var subSeedRng = new DeterministicRandom(seed, 14);

            // Names have to stay unique across the whole world, not just
            // within a system: two planets called Keimri in one save is a
            // support ticket, and GPS markers are keyed by name.
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectNames(merged, usedNames);

            for (int i = 1; i < systems; i++)
            {
                SystemLayout next = GenerateOne((int)subSeedRng.NextUInt(), cfg);

                Vector3D centre = ChooseSystemCentre(merged, next, cfg, subSeedRng, i);
                TranslateLayout(next, centre - next.CentreVector);

                StampSystemIndex(next, i);
                MakeNamesUnique(next, usedNames, i);

                Absorb(merged, next);
                merged.SystemCentres.Add(new SerializableVector3D(centre));
            }

            merged.NormaliseStars();

            int starCount = 0;
            foreach (var s in merged.Stars) if (s != null) starCount++;

            Log.Info("Generated " + systems + " systems, " + merged.Planets.Count +
                     " bodies and " + starCount + " star(s) in total.");
            return merged;
        }

        // ------------------------------------------------------------------
        //  Merging systems
        // ------------------------------------------------------------------

        private static void StampSystemIndex(SystemLayout layout, int index)
        {
            if (layout == null) return;
            if (layout.Planets != null)
                foreach (var p in layout.Planets) if (p != null) p.SystemIndex = index;
            if (layout.Belts != null)
                foreach (var b in layout.Belts) if (b != null) b.SystemIndex = index;
            if (layout.Asteroids != null)
                foreach (var a in layout.Asteroids) if (a != null) a.SystemIndex = index;
        }

        private static void CollectNames(SystemLayout layout, HashSet<string> used)
        {
            if (layout == null) return;
            if (layout.Planets != null)
                foreach (var p in layout.Planets)
                    if (p != null && !string.IsNullOrEmpty(p.Name)) used.Add(p.Name);
            if (layout.Belts != null)
                foreach (var b in layout.Belts)
                    if (b != null && !string.IsNullOrEmpty(b.Name)) used.Add(b.Name);
            // Rocks were missing here, so nothing in the merge ever knew their
            // names existed and no collision involving one could be detected.
            if (layout.Asteroids != null)
                foreach (var a in layout.Asteroids)
                    if (a != null && !string.IsNullOrEmpty(a.Name)) used.Add(a.Name);
        }

        /// <summary>
        /// Rename anything in this system that clashes with a name already
        /// used, and record everything it keeps.
        ///
        /// THE LATER SYSTEM ALWAYS YIELDS. System 0 came from the world seed
        /// and is the system a player who turns this setting up already had;
        /// renaming its worlds to make room for a newcomer would move their
        /// GPS markers. So the collision is resolved in the direction that
        /// cannot disturb what was already there.
        ///
        /// Moons are named after their primary, so a renamed primary has to
        /// take its moons with it or the family stops reading as a family.
        /// </summary>
        private static void MakeNamesUnique(SystemLayout layout, HashSet<string> used, int systemIndex)
        {
            if (layout == null || layout.Planets == null) return;

            var renamed = new Dictionary<string, string>(StringComparer.Ordinal);

            for (int i = 0; i < layout.Planets.Count; i++)
            {
                PlanetSpec p = layout.Planets[i];
                if (p == null || string.IsNullOrEmpty(p.Name)) continue;

                // A moon inherits its primary's rename, keeping "Keimri II"
                // attached to whatever Keimri became.
                if (p.IsMoon)
                {
                    foreach (var pair in renamed)
                    {
                        if (p.Name.StartsWith(pair.Key + " ", StringComparison.Ordinal))
                        {
                            p.Name = pair.Value + p.Name.Substring(pair.Key.Length);
                            break;
                        }
                    }
                }

                if (!used.Contains(p.Name)) { used.Add(p.Name); continue; }

                string original = p.Name;
                string candidate = null;
                for (int suffix = 2; suffix < 100; suffix++)
                {
                    candidate = original + " " + RomanNumeral(systemIndex + 1) + "-" + suffix;
                    if (!used.Contains(candidate)) break;
                }
                if (candidate == null) candidate = original + "-" + i;

                renamed[original] = candidate;
                p.Name = candidate;
                used.Add(candidate);
            }

            if (layout.Belts != null)
            {
                for (int i = 0; i < layout.Belts.Count; i++)
                {
                    BeltSpec b = layout.Belts[i];
                    if (b == null || string.IsNullOrEmpty(b.Name)) continue;

                    foreach (var pair in renamed)
                    {
                        if (b.Name.StartsWith(pair.Key + " ", StringComparison.Ordinal))
                        {
                            b.Name = pair.Value + b.Name.Substring(pair.Key.Length);
                            break;
                        }
                    }

                    if (!used.Contains(b.Name)) { used.Add(b.Name); continue; }

                    string bn = b.Name + " " + RomanNumeral(systemIndex + 1);
                    int guard = 2;
                    while (used.Contains(bn) && guard < 100) bn = b.Name + " " + RomanNumeral(systemIndex + 1) + "-" + guard++;
                    b.Name = bn;
                    used.Add(bn);
                }
            }

            // ROCKS, on exactly the same terms as belts and for the same two
            // reasons. They are named after their host ("Keimri Rock II", and
            // now "Keimri Binary" too), so a host that was renamed to make room
            // has to take them with it or the family stops reading as a family
            // -- and a rock left behind is named after a planet that no longer
            // exists anywhere in the world. Then the ordinary collision rule,
            // because two systems can still arrive at the same rock name by
            // other routes.
            if (layout.Asteroids != null)
            {
                foreach (AsteroidSpec a in layout.Asteroids)
                {
                    if (a == null || string.IsNullOrEmpty(a.Name)) continue;

                    foreach (var pair in renamed)
                    {
                        if (a.Name.StartsWith(pair.Key + " ", StringComparison.Ordinal))
                        {
                            a.Name = pair.Value + a.Name.Substring(pair.Key.Length);
                            break;
                        }
                    }

                    if (!used.Contains(a.Name)) { used.Add(a.Name); continue; }

                    string an = a.Name + " " + RomanNumeral(systemIndex + 1);
                    int guard = 2;
                    while (used.Contains(an) && guard < 100)
                        an = a.Name + " " + RomanNumeral(systemIndex + 1) + "-" + guard++;
                    a.Name = an;
                    used.Add(an);
                }
            }
        }

        /// <summary>
        /// Move every body in a layout by an offset. Same operation
        /// PlaceSystem performs, factored out so both callers do it once and
        /// identically -- a system translated by two different pieces of code
        /// is a system whose belts end up somewhere its planets are not.
        /// </summary>
        private static void TranslateLayout(SystemLayout layout, Vector3D offset)
        {
            if (layout == null) return;

            layout.Centre = new SerializableVector3D(layout.CentreVector + offset);

            if (layout.Planets != null)
                foreach (var p in layout.Planets)
                {
                    if (p == null) continue;
                    p.Position = new SerializableVector3D(p.Position.ToVector3D() + offset);
                    if (p.HasCenter)
                        p.CenterActual = new SerializableVector3D(p.CenterActual.ToVector3D() + offset);
                }

            if (layout.Belts != null)
                foreach (var b in layout.Belts)
                {
                    if (b == null) continue;
                    b.Centre = new SerializableVector3D(b.Centre.ToVector3D() + offset);
                }

            // Rocks move with their system like everything else. Missing this
            // would leave every captured moon in systems two and up sitting at
            // the coordinates system one's copy of the layout put them, which
            // is to say inside or near the FIRST system's planets.
            if (layout.Asteroids != null)
                foreach (var a in layout.Asteroids)
                {
                    if (a == null) continue;
                    a.Position = new SerializableVector3D(a.Position.ToVector3D() + offset);
                }

            if (layout.Star != null)
            {
                layout.Star.Position = new SerializableVector3D(
                    layout.Star.Position.ToVector3D() + offset);
                if (layout.Star.HasCenter)
                    layout.Star.CenterActual = new SerializableVector3D(
                        layout.Star.CenterActual.ToVector3D() + offset);
            }
        }

        /// <summary>
        /// Where to put the next system.
        ///
        /// Walks outward on a deterministic direction until the new system's
        /// extent clears every system already placed, by their extents plus
        /// the configured floor. Measuring the real extents rather than
        /// trusting the floor is what stops two sprawling Sparse systems from
        /// interleaving their outer planets at exactly the separation the
        /// operator asked for.
        /// </summary>
        private static Vector3D ChooseSystemCentre(SystemLayout placed, SystemLayout next,
                                                   ValidatedConfig cfg, DeterministicRandom rng,
                                                   int index)
        {
            double theta = rng.NextFloat(0f, MathHelper.TwoPi);
            double incl = rng.NextFloat(-0.35f, 0.35f);
            var dir = Vector3D.Normalize(new Vector3D(
                Math.Cos(theta) * Math.Cos(incl),
                Math.Sin(incl),
                Math.Sin(theta) * Math.Cos(incl)));

            double nextExtent = ExtentOf(next);
            double floor = cfg != null ? cfg.SystemSpacing : 20000000.0;

            double d = floor;
            for (int attempt = 0; attempt < 64; attempt++)
            {
                Vector3D candidate = dir * d;
                bool clear = true;

                for (int s = 0; s < placed.SystemCentres.Count; s++)
                {
                    Vector3D other = placed.SystemCentres[s].ToVector3D();
                    double need = ExtentOfSystem(placed, s) + nextExtent + floor;
                    if (Vector3D.Distance(candidate, other) < need) { clear = false; break; }
                }

                if (clear) return candidate;
                d += floor;
            }

            // Sixty-four steps of the floor and still crowded means the
            // operator has asked for systems wider than the space between
            // them. Take the last candidate rather than loop forever; the
            // clearance check at spawn time is the backstop that stops two
            // bodies actually overlapping.
            Log.Info("System " + (index + 1) + " could not find clear space within " +
                     (d / 1000.0).ToString("0") + " km. Placed at the last position tried. " +
                     "Raise SystemSpacingKm if bodies end up closer together than you wanted.");
            return dir * d;
        }

        private static double ExtentOf(SystemLayout layout)
        {
            if (layout == null || layout.Planets == null) return 0.0;
            Vector3D centre = layout.CentreVector;
            double max = 0.0;
            foreach (var p in layout.Planets)
            {
                if (p == null) continue;
                double d = Vector3D.Distance(p.GetCenter(), centre) + p.Size;
                if (d > max) max = d;
            }
            if (layout.Belts != null)
                foreach (var b in layout.Belts)
                {
                    if (b == null || b.IsRing) continue;
                    double d = Vector3D.Distance(b.Centre.ToVector3D(), centre) + b.OuterRadius;
                    if (d > max) max = d;
                }
            return max;
        }

        private static double ExtentOfSystem(SystemLayout layout, int systemIndex)
        {
            if (layout == null || layout.Planets == null) return 0.0;
            Vector3D centre = layout.CentreOf(systemIndex);
            double max = 0.0;
            foreach (var p in layout.Planets)
            {
                if (p == null || p.SystemIndex != systemIndex) continue;
                double d = Vector3D.Distance(p.GetCenter(), centre) + p.Size;
                if (d > max) max = d;
            }
            foreach (var b in layout.Belts)
            {
                if (b == null || b.IsRing || b.SystemIndex != systemIndex) continue;
                double d = Vector3D.Distance(b.Centre.ToVector3D(), centre) + b.OuterRadius;
                if (d > max) max = d;
            }
            return max;
        }

        /// <summary>
        /// Append one system's bodies to another's.
        ///
        /// THE ONE THING THAT MUST NOT BE GOT WRONG IS ParentRef. It is a
        /// ONE-BASED index into layout.Planets with 0 meaning "orbits the
        /// centre", so concatenating two systems silently reparents every moon
        /// in the second one onto a planet in the first unless every non-zero
        /// reference is shifted by the number of bodies already in the list.
        /// Belt rings carry the same reference and the same hazard.
        ///
        /// EACH SYSTEM KEEPS ITS OWN STAR. The guest's star is appended to the
        /// host's list rather than dropped, which is what makes a three-system
        /// world three lit systems instead of one lit system and two dark
        /// ones. Real Stars keeps a list of suns keyed by storage name and
        /// sums their brightness, so several in a world is a shape it was
        /// built for -- read out of its SunManager, not assumed.
        /// </summary>
        private static void Absorb(SystemLayout host, SystemLayout guest)
        {
            if (host == null || guest == null) return;

            if (guest.Star != null)
            {
                guest.Star.SystemIndex = host.Stars.Count;
                host.Stars.Add(guest.Star);
            }

            int planetBase = host.Planets.Count;

            if (guest.Planets != null)
                foreach (var p in guest.Planets)
                {
                    if (p == null) continue;
                    if (p.ParentRef > 0) p.ParentRef += planetBase;
                    host.Planets.Add(p);
                }

            if (guest.Belts != null)
                foreach (var b in guest.Belts)
                {
                    if (b == null) continue;
                    if (b.ParentRef > 0) b.ParentRef += planetBase;
                    host.Belts.Add(b);
                }

            // Asteroids reindex on BOTH SIDES, which planets and belts do not.
            //
            // AsteroidSpec.ParentRef is a three-way encoding: positive is a
            // planet, negative is another asteroid, zero is the system centre.
            // A binary companion names the primary it orbits, and that primary
            // has just moved down the host's asteroid list -- so shifting only
            // the positive side would leave every companion in every system
            // after the first orbiting whichever rock happened to land at that
            // index in system one.
            int asteroidBase = host.Asteroids != null ? host.Asteroids.Count : 0;

            if (guest.Asteroids != null)
            {
                if (host.Asteroids == null) host.Asteroids = new List<AsteroidSpec>();
                foreach (var a in guest.Asteroids)
                {
                    if (a == null) continue;
                    if (a.ParentRef > 0) a.ParentRef += planetBase;
                    else if (a.ParentRef < 0) a.ParentRef -= asteroidBase;
                    host.Asteroids.Add(a);
                }
            }
        }

        /// <summary>
        /// One complete system. This is the generator as it has always been;
        /// the only change is its name.
        /// </summary>
        private static SystemLayout GenerateOne(int seed, ValidatedConfig cfg)
        {
            // Separate streams so that changing the naming logic later does
            // not shift planet positions, and vice versa. Without this, any
            // tweak to one subsystem reshuffles the entire system for every
            // existing seed.
            var layoutRng = new DeterministicRandom(seed, 1);
            var nameRng = new DeterministicRandom(seed, 2);
            var voxelRng = new DeterministicRandom(seed, 3);
            var moonRng = new DeterministicRandom(seed, 4);
            // Streams 7 and 8 are new in v4. Adding streams cannot perturb
            // 1-4, so every existing seed keeps its planet positions, names
            // and voxel seeds; only the new features differ.
            var archRng = new DeterministicRandom(seed, 7);
            var beltRng = new DeterministicRandom(seed, 8);
            // Streams 9-11 are new in v5, for the same reason 7 and 8 were new
            // in v4: a fresh stream cannot perturb an existing one, so every
            // seed that does not roll a singularity keeps the exact layout it
            // had before the star and the black hole existed.
            var starRng = new DeterministicRandom(seed, 9);
            var cycleRng = new DeterministicRandom(seed, 10);
            var singRng = new DeterministicRandom(seed, 11);
            // Stream 13 is the variety re-roll. Its own stream on purpose: if
            // the re-rolls came out of layoutRng they would shift every draw
            // after them, so switching variety on would move planets and
            // resize them as a side effect. On its own stream it can only ever
            // change which TYPE lands on a slot -- the system keeps its shape,
            // its sizes, its names and its moons. (Stream 12 is the modded
            // planet guarantee.)
            var varietyRng = new DeterministicRandom(seed, 13);

            // Stream 16 is the same idea for MOONS, and it needs its own
            // stream for a second reason on top of the first: the moon stream
            // interleaves type draws with sizes, orbits, angles and plane
            // tilts, so re-rolling a type out of it would move every moon in
            // the system. Off stream 16 the only thing that can change is
            // which moon type lands where.
            var moonVarietyRng = new DeterministicRandom(seed, 16);

            // Rolled BEFORE the archetype and off its own stream. See the
            // comment on SingularityArchetype for why it is not simply an
            // eighth row in the weight table.
            bool singular = cfg.SingularityEnabled
                            && cfg.SingularityAvailable
                            && !string.IsNullOrEmpty(cfg.SingularitySubtypeResolved)
                            && singRng.NextFloat() < cfg.SingularityChance;

            Archetype arch = singular ? SingularityArchetype : PickArchetype(archRng);

            var layout = new SystemLayout
            {
                FormatVersion = SystemLayout.CurrentFormatVersion,
                Seed = seed,
                Archetype = arch.Name,
                Planets = new List<PlanetSpec>(),
                Belts = new List<BeltSpec>()
            };

            // The black hole takes index 0 so that "the thing at the centre" is
            // the first row of every listing without anything having to sort.
            // Everything downstream that walks primaries therefore has to start
            // at firstPrimary, not at 0.
            int firstPrimary = 0;
            double innerOrbit = cfg.InnerOrbit;

            if (singular)
            {
                layout.Planets.Add(MakeSingularity(cfg));
                firstPrimary = 1;

                // No planet may sit inside the clearance radius, and there has
                // to be room for the star between the two. 1.35 is enough that
                // the star is visibly a separate object from the innermost
                // world rather than sharing its orbit.
                double floor = cfg.SingularityClearance * 1.35;
                if (innerOrbit < floor) innerOrbit = floor;
            }

            int count = layoutRng.NextInt(cfg.MinPlanets, cfg.MaxPlanets + 1);
            count = (int)Math.Round(count * arch.CountMul);
            count = (int)MathHelper.Clamp(count, 1, 32);

            // Walk outward. Orbits are strictly increasing, so planets can
            // never be generated overlapping -- a whole class of bug avoided
            // by construction rather than by a collision check afterwards.
            double radius = innerOrbit;
            double lastTheta = 0.0;
            var orbitRadii = new List<double>();
            var usedNames = new HashSet<string>();
            var usedGenerators = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < count; i++)
            {
                double gap = layoutRng.NextFloat((float)cfg.MinOrbitGap, (float)cfg.MaxOrbitGap)
                             * arch.GapMul;

                // Co-orbital pair: the next planet shares this orbit, a third
                // of the way around. Trojan-like, and only worth doing when the
                // archetype calls for it -- otherwise two worlds at the same
                // radius reads as a generation fault rather than a feature.
                bool coOrbital = i > 0
                                 && string.Equals(arch.Name, "Twinned", StringComparison.Ordinal)
                                 && layoutRng.NextFloat() < 0.35f;
                if (coOrbital) gap = 0.0;

                radius += gap;

                double theta = layoutRng.NextFloat(0f, MathHelper.TwoPi);
                if (coOrbital) theta = lastTheta + MathHelper.TwoPi / 3.0;
                lastTheta = theta;

                double inclination = layoutRng.NextFloat(-cfg.MaxInclination, cfg.MaxInclination)
                                     * arch.InclMul;

                var pos = new Vector3D(
                    radius * Math.Cos(theta) * Math.Cos(inclination),
                    radius * Math.Sin(inclination),
                    radius * Math.Sin(theta) * Math.Cos(inclination));

                string[] pool = i < cfg.FrostLineIndex ? cfg.InnerGenerators : cfg.OuterGenerators;
                string generator = pool[layoutRng.NextInt(pool.Length)];

                // OPT-IN variety. 13-16 planets drawn WITH REPLACEMENT from a
                // 13-entry pool repeat constantly -- three of the same world in
                // one system is ordinary, and it reads as thin.
                //
                // Re-rolling a repeat a few times thins that out while still
                // respecting the weights: a subtype listed twice is still twice
                // as likely to win each roll, and after the re-rolls are spent
                // the duplicate is accepted rather than forced away. A pool
                // smaller than the planet count therefore still works.
                //
                // OFF BY DEFAULT, and the guard is what makes that meaningful:
                // with the flag clear, NextInt is not called again, the RNG
                // stream is untouched, and every existing seed produces exactly
                // the system it always did.
                if (cfg.PreferPlanetVariety)
                {
                    for (int attempt = 0;
                         attempt < cfg.VarietyRerolls && usedGenerators.Contains(generator);
                         attempt++)
                    {
                        generator = pool[varietyRng.NextInt(pool.Length)];
                    }
                }
                usedGenerators.Add(generator);

                // Size correlates loosely with orbit index so inner worlds
                // trend smaller. Clamped so the curve can't escape the range.
                float sizeBias = (float)i / Math.Max(1, count - 1);
                float size = MathHelper.Clamp(
                    cfg.MinPlanetSize + (cfg.MaxPlanetSize - cfg.MinPlanetSize) *
                        (sizeBias * 0.6f + layoutRng.NextFloat() * 0.4f),
                    cfg.MinPlanetSize, cfg.MaxPlanetSize);

                var spec = new PlanetSpec
                {
                    Name = MakeUniqueName(nameRng, usedNames, i),
                    Generator = generator,
                    Position = new SerializableVector3D(pos),
                    Size = size,
                    PlanetSeed = (int)voxelRng.NextUInt(),
                    Spawned = false,
                    EntityId = 0
                };

                spec.SetColor(ColorForIndex(i, count));
                spec.SetParentIndex(-1); // orbits the origin
                layout.Planets.Add(spec);
                orbitRadii.Add(radius);
            }

            // Second pass. Moons are appended AFTER every primary, so the
            // primaries keep indices firstPrimary..firstPrimary+count-1
            // forever. Adding or changing moon logic therefore cannot renumber
            // existing parents, which would otherwise silently reparent bodies
            // in a live save.
            AddMoons(layout, firstPrimary, count, moonRng, voxelRng, moonVarietyRng, cfg, arch.MoonMul);

            // Third pass: make good on "you subscribed to it, so it is in
            // here". Runs before belts and day cycles only because it is
            // easier to reason about a body list that stops changing.
            EnforceGuarantees(layout, firstPrimary, seed, cfg);

            AddBelts(layout, orbitRadii, beltRng, cfg, arch.BeltChance);
            AssignDayCycles(layout, firstPrimary, cycleRng, cfg);

            // STREAM 15, and new. The same argument that let streams 7, 8, 13
            // and 14 be added without moving anybody's planets: a fresh stream
            // cannot perturb an existing one, and these bodies go in a list of
            // their own rather than into Planets. Every seed generated before
            // this existed still produces exactly the planets it always did --
            // it simply has no rocks, because none were rolled for it.
            AddAsteroids(layout, firstPrimary, count, orbitRadii,
                         new DeterministicRandom(seed, 15), cfg);

            layout.Star = MakeStar(starRng, cfg, singular, layout, orbitRadii);

            // Last, and only for a Singularity system: move the whole thing
            // off the world origin so the spawn point is survivable.
            if (singular) PlaceSystem(layout, singRng, cfg);

            return layout;
        }

        // ---- Guaranteeing discovered planets a place -----------------------

        /// <summary>
        /// Make sure every subtype in cfg.GuaranteedGenerators appears at
        /// least once, by overwriting the generator of bodies that already
        /// exist.
        ///
        /// SUBSTITUTION, NOT INSERTION, and that is the whole trick.
        ///
        /// Look at what the primary loop does with the value it draws from the
        /// pool: it assigns it to Generator and never reads it again. Position,
        /// size, name, voxel seed and colour are all computed from other draws,
        /// before and after, none of which depend on which planet type came
        /// out. Moons are the same. So rewriting Generator afterwards changes
        /// what a body IS without changing where it is, how big it is, or what
        /// anything else in the system looks like.
        ///
        /// Inserting a body instead would renumber every index after it, and
        /// PlanetSpec.ParentRef is an index. That would silently reparent moons
        /// in any world that regenerated -- the exact failure the "moons are
        /// appended after every primary" rule upstream exists to prevent.
        ///
        /// The RNG stream is stream 12, and it is only touched when there is
        /// something to guarantee. A world with no planet mods therefore
        /// generates byte-identically to one produced before this method
        /// existed, which the offline regression asserts over 200 seeds.
        /// </summary>
        private static void EnforceGuarantees(SystemLayout layout, int firstPrimary,
                                              int seed, ValidatedConfig cfg)
        {
            if (cfg == null || layout == null || layout.Planets == null) return;

            bool wantPlanets = cfg.GuaranteedGenerators != null &&
                               cfg.GuaranteedGenerators.Length > 0;
            bool wantMoons = cfg.GuaranteedMoonGenerators != null &&
                             cfg.GuaranteedMoonGenerators.Length > 0;
            if (!wantPlanets && !wantMoons) return;

            var rng = new DeterministicRandom(seed, 12);

            // What is already here. A guarantee that the dice happened to
            // satisfy costs nothing and consumes no slot.
            var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in layout.Planets)
                if (p != null && !string.IsNullOrEmpty(p.Generator)) present.Add(p.Generator);

            // Candidate slots, split the way the guarantees are. The black
            // hole is never a candidate: it is the thing the system is built
            // around and the clearance maths assumes it is what it says it is.
            var primarySlots = new List<int>();
            var moonSlots = new List<int>();
            for (int i = firstPrimary; i < layout.Planets.Count; i++)
            {
                var p = layout.Planets[i];
                if (p == null || p.IsExotic) continue;
                if (p.IsMoon) moonSlots.Add(i); else primarySlots.Add(i);
            }

            // Never rewrite more than half the primaries. Past that the system
            // stops being a generated system with guests in it and starts
            // being a list of everything the player has installed.
            //
            // The Math.Max is not cosmetic. A plain count/2 is ZERO for a
            // system with one moon, which silently breaks the promise in
            // exactly the case where it is most visible -- the offline test
            // caught it as one missing moon in three thousand seeds. Where
            // there is a slot at all, the first guarantee gets it: somebody
            // who installed a moon mod and got a single moon wants that moon.
            int primaryBudget = Math.Max(1, primarySlots.Count / 2);
            int moonBudget = Math.Max(1, moonSlots.Count / 2);

            Substitute(cfg.GuaranteedGenerators, layout, primarySlots, primaryBudget, present, rng);
            Substitute(cfg.GuaranteedMoonGenerators, layout, moonSlots, moonBudget, present, rng);
        }

        private static void Substitute(string[] wanted, SystemLayout layout, List<int> slots,
                                       int budget, HashSet<string> present,
                                       DeterministicRandom rng)
        {
            if (wanted == null || wanted.Length == 0 || slots.Count == 0 || budget <= 0) return;

            for (int w = 0; w < wanted.Length && budget > 0; w++)
            {
                string subtype = wanted[w];
                if (string.IsNullOrWhiteSpace(subtype)) continue;
                if (present.Contains(subtype)) continue;

                // Draw a slot, then remove it so the next guarantee cannot
                // land on top of this one and undo it.
                int pick = rng.NextInt(slots.Count);
                int index = slots[pick];
                slots.RemoveAt(pick);

                var spec = layout.Planets[index];
                if (spec == null) continue;

                Log.Debug("Guarantee: " + spec.Name + " becomes '" + subtype +
                          "' (was '" + spec.Generator + "')");
                spec.Generator = subtype;
                present.Add(subtype);
                budget--;

                if (slots.Count == 0) return;
            }
        }

        // ---- Keeping the world origin habitable ----------------------------

        /// <summary>
        /// Translate an entire system away from the world origin.
        ///
        /// Only a Singularity system needs this, and it needs it absolutely.
        /// The black hole belongs at the point the planets ring; that point
        /// cannot be the origin, because the origin is where Space Engineers
        /// puts the player when they enter the world. Ordinary systems solve
        /// the same problem more cheaply by giving the star an inner orbit and
        /// leaving the centre empty -- see MakeStar -- which keeps every
        /// planet exactly where it has always been.
        ///
        /// The offset distance is not a constant. It is grown until the origin
        /// is provably outside every hazard in the system, then checked again,
        /// because the constraints interact: pushing the system out moves some
        /// bodies away from the origin and others across it. Bounded, and the
        /// result is asserted in the offline tests over thousands of seeds.
        /// </summary>
        private static void PlaceSystem(SystemLayout layout, DeterministicRandom rng,
                                        ValidatedConfig cfg)
        {
            double theta = rng.NextFloat(0f, MathHelper.TwoPi);
            double incl = rng.NextFloat(-0.25f, 0.25f);
            var dir = new Vector3D(
                Math.Cos(theta) * Math.Cos(incl),
                Math.Sin(incl),
                Math.Sin(theta) * Math.Cos(incl));
            dir = Vector3D.Normalize(dir);

            // Start at the black hole's own clearance: the radius at which its
            // gravity has already fallen to the configured safe level.
            double d = cfg.SingularityClearance * OriginSafetyFactor;

            for (int attempt = 0; attempt < 12; attempt++)
            {
                double deficit = OriginDeficit(layout, dir * d, cfg);
                if (deficit <= 0.0) break;
                d += deficit + 1000.0;
            }

            Vector3D offset = dir * d;
            layout.Centre = new SerializableVector3D(offset);

            foreach (var p in layout.Planets)
            {
                if (p == null) continue;
                p.Position = new SerializableVector3D(p.Position.ToVector3D() + offset);
            }
            foreach (var b in layout.Belts)
            {
                if (b == null) continue;
                b.Centre = new SerializableVector3D(b.Centre.ToVector3D() + offset);
            }
            if (layout.Star != null)
                layout.Star.Position = new SerializableVector3D(
                    layout.Star.Position.ToVector3D() + offset);
        }

        /// <summary>
        /// How much further the system would have to move for the WORLD ORIGIN
        /// to be clear of everything that can kill somebody standing there.
        /// Zero or less means it already is.
        ///
        /// Three hazards, because there are three ways to die at a point:
        /// inside a planet's surface, inside the black hole's gravity well, or
        /// inside the star's incineration sphere.
        /// </summary>
        private static double OriginDeficit(SystemLayout layout, Vector3D offset,
                                            ValidatedConfig cfg)
        {
            double worst = 0.0;

            foreach (var p in layout.Planets)
            {
                if (p == null) continue;
                double dist = (p.Position.ToVector3D() + offset).Length();

                double need = p.IsExotic
                    ? cfg.SingularityClearance * OriginSafetyFactor       // gravity well
                    : p.Size * 0.5 + SurfaceStandoff;                     // don't spawn in the dirt

                if (need - dist > worst) worst = need - dist;
            }

            if (layout.Star != null)
            {
                double dist = (layout.Star.Position.ToVector3D() + offset).Length();
                double need = Math.Max(layout.Star.DamageRadius, layout.Star.Radius)
                              * OriginSafetyFactor;
                if (need - dist > worst) worst = need - dist;
            }

            return worst;
        }

        /// <summary>Clear space to leave between the origin and a planet's
        /// surface. Generous: spawning inside terrain is unrecoverable, and
        /// spawning next to a planet is merely convenient.</summary>
        private const double SurfaceStandoff = 200000.0;   // 200 km

        // ---- Exotic bodies -------------------------------------------------

        /// <summary>
        /// The black hole at the centre of a Singularity system.
        ///
        /// PlanetSeed is fixed at 0 rather than drawn. A black hole generator
        /// has no terrain worth varying, and taking a draw here would consume a
        /// value from the voxel stream and shift every subsequent planet's
        /// voxel seed -- turning "this seed rolled a singularity" into "this
        /// seed rolled a singularity AND all its worlds look different", which
        /// is a much bigger change than intended.
        /// </summary>
        private static PlanetSpec MakeSingularity(ValidatedConfig cfg)
        {
            var spec = new PlanetSpec
            {
                Name = cfg.SingularityName,
                Generator = cfg.SingularitySubtypeResolved,
                Position = new SerializableVector3D(Vector3D.Zero),
                Size = cfg.SingularitySize,
                PlanetSeed = 0,
                Spawned = false,
                EntityId = 0,
                BodyClass = PlanetSpec.ClassExotic,

                // Never spun. Real Stars turning a black hole under its own sun
                // would be a strange sight and the API has no reason to be
                // asked about a body it does not light.
                DayCycleEnabled = false,
                DayLengthSeconds = 0f,
                CycleApplied = true
            };

            spec.SetParentIndex(-1);
            spec.SetColor(new Color(168, 64, 220));
            return spec;
        }

        // ---- Stars ---------------------------------------------------------

        /// <summary>
        /// Spectral classes, weighted roughly the way real ones are: mostly
        /// small and red, occasionally large and blue-white. The radius is a
        /// FRACTION of the configured range rather than an absolute, so an
        /// operator who widens StarMin/MaxRadiusKm keeps the relative spread
        /// between classes.
        /// </summary>
        private struct StarClass
        {
            public readonly string Label;
            public readonly float Weight;
            public readonly float SizeLow, SizeHigh;   // fraction of the configured range
            public readonly int R, G, B;
            public readonly float BrightnessMul;

            public StarClass(string label, float weight, float sizeLow, float sizeHigh,
                             int r, int g, int b, float brightnessMul)
            {
                Label = label; Weight = weight; SizeLow = sizeLow; SizeHigh = sizeHigh;
                R = r; G = g; B = b; BrightnessMul = brightnessMul;
            }
        }

        private static readonly StarClass[] StarClasses =
        {
            new StarClass("M", 40f, 0.00f, 0.22f, 255, 150,  90, 0.60f),
            new StarClass("K", 24f, 0.18f, 0.45f, 255, 190, 130, 0.80f),
            new StarClass("G", 20f, 0.38f, 0.65f, 255, 240, 210, 1.00f),
            new StarClass("F", 11f, 0.60f, 0.82f, 240, 245, 255, 1.20f),
            new StarClass("A",  5f, 0.78f, 1.00f, 200, 220, 255, 1.45f),
        };

        /// <summary>
        /// Build the system's star.
        ///
        /// This is generated for EVERY system, whether or not Real Stars is
        /// installed. A StarSpec costs a few dozen bytes in the save and
        /// nothing at runtime, and generating it unconditionally means a world
        /// that adds Real Stars later already has a star waiting with the right
        /// colour for its seed -- rather than one invented on the day the mod
        /// was installed, which would differ from what the seed "should" have
        /// produced.
        ///
        /// Position: the origin, except in a Singularity system, where the
        /// centre is taken. There the star is placed on its own orbit inside
        /// the innermost planet -- close enough to the black hole to read as
        /// captured by it, far enough out to be reachable.
        /// </summary>
        private static StarSpec MakeStar(DeterministicRandom rng, ValidatedConfig cfg,
                                         bool singular, SystemLayout layout,
                                         List<double> orbitRadii)
        {
            StarClass cls = PickStarClass(rng);

            float span = cfg.StarMaxRadius - cfg.StarMinRadius;
            float radius = cfg.StarMinRadius +
                           span * rng.NextFloat(cls.SizeLow, cls.SizeHigh);

            // WHERE THE STAR GOES, AND WHY IT IS NEVER THE ORIGIN
            //
            // The obvious place for a star is the point every planet orbits:
            // the origin. That is wrong, and the way it is wrong does not show
            // up in any geometric check, because the thing it collides with is
            // not a body. THE WORLD ORIGIN IS WHERE SPACE ENGINEERS PUTS THE
            // PLAYER. A star there means spawning inside a star.
            //
            // An earlier build asserted "the origin is empty by construction".
            // It is -- of planets. The generator will not place one inside
            // InnerOrbitKm. Emptiness of the wrong thing was checked, and a
            // player died 78 metres from the origin on the first world that
            // generated a star.
            //
            // So the star takes an inner orbit of its own, far enough out that
            // the origin is clear of both its incineration sphere and its
            // gravity well, and close enough in to still read as the centre of
            // the system.
            double orbit;
            if (singular)
            {
                // The black hole holds the centre here, and the whole system is
                // translated away from the origin afterwards -- see PlaceSystem.
                orbit = cfg.SingularityClearance;
                if (orbitRadii.Count > 0 && orbit > orbitRadii[0] * 0.85)
                    orbit = orbitRadii[0] * 0.85;
            }
            else
            {
                // Half way to the innermost world: unambiguously "the middle"
                // to look at, and far enough from the origin to be survivable.
                orbit = orbitRadii.Count > 0 ? orbitRadii[0] * 0.5 : cfg.InnerOrbit * 0.5;
            }

            // Every draw happens whether or not any clamp fires. Skipping one
            // conditionally would make the star's angle depend on the planet
            // layout, and then a change to orbit spacing would silently move
            // the star for every seed.
            double theta = rng.NextFloat(0f, MathHelper.TwoPi);
            double incl = rng.NextFloat(-0.10f, 0.10f);
            Vector3D position = new Vector3D(
                orbit * Math.Cos(theta) * Math.Cos(incl),
                orbit * Math.Sin(incl),
                orbit * Math.Sin(theta) * Math.Cos(incl));

            // Shrink the star until the origin is outside everything dangerous
            // about it. Both the damage sphere and the gravity well scale with
            // the radius -- Real Stars sets the gravity component's MaxRadius
            // to exactly the star radius -- so one clamp settles both.
            //
            // In a Singularity system this is belt-and-braces: the system gets
            // moved wholesale afterwards. It still runs, because a rule that
            // only applies in the common case is a rule waiting to be missed.
            double lethal = Math.Max(orbit, 1.0) / OriginSafetyFactor;
            double maxByOrigin = cfg.StarDamageRadiusFactor > 1f
                ? lethal / cfg.StarDamageRadiusFactor
                : lethal;
            if (radius > maxByOrigin) radius = (float)maxByOrigin;

            // A star is up to 900km of radius by default, and the innermost
            // orbit is only guaranteed to be InnerOrbitKm + one gap away. With
            // the shipped numbers there is room; with InnerOrbitKm turned down
            // there is not, and the failure is a planet generated INSIDE the
            // star, which is not a thing anyone can recover from in-game.
            //
            // So the star yields rather than the planets. Shrinking it is
            // cosmetic; moving a world is not, and refusing to generate would
            // punish an operator for a plausible edit. The radius is clamped
            // after the draw so the RNG sequence is untouched either way.
            double headroom = StarHeadroom(layout, position);
            if (layout.Planets.Count > 0 && radius > headroom)
                radius = (float)headroom;

            if (radius < 1000f) radius = 1000f;   // a 1km star is silly but valid

            return new StarSpec
            {
                // Not seed-generated. Every system has exactly one, "the star"
                // is what players call it, and giving it a syllable-built name
                // would put a second unfamiliar proper noun in every listing
                // for no navigational gain.
                Name = "Primary",
                SpectralClass = cls.Label,
                Position = new SerializableVector3D(position),
                Radius = radius,
                ColorR = cls.R,
                ColorG = cls.G,
                ColorB = cls.B,
                EffectBrightness = cfg.StarEffectBrightness * cls.BrightnessMul,
                LightBrightness = cfg.StarLightBrightness * cls.BrightnessMul,
                DamageRadius = radius * cfg.StarDamageRadiusFactor,
                GravityStrength = cfg.StarGravityG,
                GravityFalloff = cfg.StarGravityFalloff,
                Spawned = false,
                EntityId = 0
            };
        }

        /// <summary>
        /// Largest star radius that still leaves clear space between the star's
        /// surface and every body in the system. Returns 0 when there is
        /// nothing to measure against.
        ///
        /// Measured against EVERY body, not against the innermost orbit. The
        /// innermost orbit is the obvious candidate and it is not sufficient: a
        /// moon can sit well inside its parent's orbital radius -- on a tight
        /// configuration, closer to the system centre than any primary -- and
        /// the failure mode is a moon generated inside the star. Comparing
        /// actual positions is both exact and cheaper to reason about than
        /// working out which body could be closest.
        ///
        /// A tenth of the distance is held back as margin. Touching surfaces
        /// would technically satisfy the constraint and would look, from a
        /// cockpit, exactly like the bug this prevents.
        /// </summary>
        private static double StarHeadroom(SystemLayout layout, Vector3D starPosition)
        {
            if (layout == null || layout.Planets == null || layout.Planets.Count == 0)
                return 0.0;

            double best = double.MaxValue;
            foreach (var p in layout.Planets)
            {
                if (p == null || p.IsExotic) continue;
                double gap = Vector3D.Distance(p.Position.ToVector3D(), starPosition)
                             - p.Size * 0.5;
                if (gap < best) best = gap;
            }

            if (best == double.MaxValue) return 0.0;

            // Deliberately allowed to come back zero or negative. That means a
            // body already sits on top of where the star wants to be, which
            // only happens on a configuration whose orbits are tighter than any
            // star can fit inside -- and the right response is to shrink the
            // star to nothing, not to give up on clamping and leave it at full
            // size. An earlier version returned 0 here as "no constraint",
            // which is exactly backwards: the most constrained case was the one
            // that skipped the constraint.
            return best * 0.9;
        }

        /// <summary>
        /// How much clear space to leave between the world origin and anything
        /// that can kill you. 1.25 = a quarter of the hazard radius again.
        /// </summary>
        public const double OriginSafetyFactor = 1.25;

        private static StarClass PickStarClass(DeterministicRandom rng)
        {
            float total = 0f;
            for (int i = 0; i < StarClasses.Length; i++) total += StarClasses[i].Weight;
            float roll = rng.NextFloat(0f, total);
            for (int i = 0; i < StarClasses.Length; i++)
            {
                roll -= StarClasses[i].Weight;
                if (roll <= 0f) return StarClasses[i];
            }
            return StarClasses[0];
        }

        // ---- Day cycles ----------------------------------------------------

        /// <summary>
        /// Give every world a rotation period, for Real Stars to apply.
        ///
        /// Two deliberate irregularities, because a system where every planet
        /// turns at a random rate between two bounds reads as noise rather than
        /// as a place:
        ///
        ///   * The innermost worlds can be tidally locked -- no cycle at all,
        ///     one face permanently lit. That is a real consequence of orbiting
        ///     close and it gives those planets a reason to be interesting
        ///     rather than merely hot.
        ///
        ///   * Most moons are locked to their parent, as almost every real moon
        ///     is. The ones that are not get a long day.
        ///
        /// Retrograde spin is a straight coin flip. Real systems are more
        /// lopsided than that, but a 50/50 split is legible from the cockpit
        /// and nobody is checking the statistics.
        /// </summary>
        private static void AssignDayCycles(SystemLayout layout, int firstPrimary,
                                            DeterministicRandom rng, ValidatedConfig cfg)
        {
            if (!cfg.DayCyclesEnabled) return;

            int orbitIndex = 0;

            for (int i = 0; i < layout.Planets.Count; i++)
            {
                PlanetSpec p = layout.Planets[i];
                if (p == null || p.IsExotic) continue;

                bool isMoon = p.IsMoon;
                bool locked;

                if (isMoon)
                {
                    locked = rng.NextFloat() < cfg.MoonTidalLockChance;
                }
                else
                {
                    int fromInner = orbitIndex;
                    orbitIndex++;
                    locked = fromInner < cfg.TidalLockInnerCount && rng.NextFloat() < 0.35f;
                }

                // Always ENABLED, whatever we decided above.
                //
                // Real Stars' API_SetPlanetInfo hardcodes DayCycleEnabled=true
                // and ignores the argument, then clamps the period to a
                // minimum of one second. So "locked, zero seconds" does not
                // produce a locked planet, it produces one spinning once per
                // second. The spec therefore records what will ACTUALLY
                // happen -- a very long day -- rather than an intent the API
                // cannot honour.
                if (locked)
                {
                    p.DayCycleEnabled = true;
                    p.DayLengthSeconds = cfg.LockedDaySeconds;
                    p.SpinCounterClockwise = rng.NextBool();
                    continue;
                }

                // Moons that do turn turn slowly. A moon with a fourteen-minute
                // day next to a parent with a ninety-minute one looks broken.
                float low = cfg.MinDaySeconds;
                float high = cfg.MaxDaySeconds;
                if (isMoon)
                {
                    low = cfg.MaxDaySeconds * 0.75f;
                    high = cfg.MaxDaySeconds * 2.0f;
                }

                p.DayCycleEnabled = true;
                p.DayLengthSeconds = rng.NextFloat(low, high);
                p.SpinCounterClockwise = rng.NextBool();
            }
        }

        // ---- Captured asteroids --------------------------------------------

        /// <summary>
        /// Irregular rocks: captured moons around planets, and binary pairs on
        /// their own orbits.
        ///
        /// EVERYTHING HERE IS ADDITIVE. It draws from stream 15, which is new,
        /// and appends to layout.Asteroids, which is new. No planet moves, no
        /// index shifts, and a seed generated before this existed produces the
        /// same system it always did.
        ///
        /// THE ORBIT BAND IS THE PART THAT MATTERS. Captured moons are placed
        /// OUTSIDE the band AddMoons uses, starting at MoonMaxOrbitFactor times
        /// AsteroidMoonOrbitPad. Sharing the band would let a rock and a moon
        /// be generated into the same place, and nothing downstream would
        /// notice: the spawner's clearance pass walks planets, and a voxel map
        /// is not a planet. Placing them where moons are not is a guarantee
        /// rather than a check.
        /// </summary>
        private static void AddAsteroids(SystemLayout layout, int firstPrimary, int primaryCount,
                                         List<double> orbitRadii,
                                         DeterministicRandom rng, ValidatedConfig cfg)
        {
            if (!cfg.AsteroidBodies) return;
            if (layout.Asteroids == null) layout.Asteroids = new List<AsteroidSpec>();

            int systemIndex = 0;
            for (int i = firstPrimary; i < layout.Planets.Count; i++)
                if (layout.Planets[i] != null) { systemIndex = layout.Planets[i].SystemIndex; break; }

            Vector3D centre = layout.CentreOf(systemIndex);

            // ---- captured swarms -------------------------------------------
            for (int parentIndex = firstPrimary;
                 parentIndex < firstPrimary + primaryCount && parentIndex < layout.Planets.Count;
                 parentIndex++)
            {
                PlanetSpec parent = layout.Planets[parentIndex];
                if (parent == null || parent.IsExotic) continue;

                // The same gate real moons use. A captured rock around a world
                // too small to hold a moon is not impossible, it just reads as
                // a mistake.
                if (parent.Size < cfg.MoonParentMinSize) continue;

                // TWO ROLLS, AND THE ORDER MATTERS. First the old question,
                // unchanged and at the old odds: does this planet hold a
                // captured population at all? Then, only for the planets that
                // do, how big is it.
                //
                // Rolling one slot chance three times instead would have been
                // simpler and was wrong: it takes the share of planets holding
                // rocks from 30% to 66%, which does not make swarms, it makes
                // rocks ordinary. What should be commoner is rocks per planet,
                // not planets with rocks.
                if (rng.NextFloat() >= cfg.AsteroidMoonChance) continue;

                int want = 1;
                for (int slot = 1; slot < cfg.AsteroidMoonMaxCount; slot++)
                    if (rng.NextFloat() < cfg.AsteroidSwarmChance) want++;

                double parentRadius = parent.Size * 0.5;
                double inner = parentRadius * cfg.MoonMaxOrbitFactor * cfg.AsteroidMoonOrbitPad;

                // KEEP THE SHELL OUT OF THE PARENT'S RING.
                //
                // Rocks are placed outside the MOON band by construction, and
                // that was treated as the whole clearance story. It is not: a
                // ring occupies the same radial space around the same parent,
                // and nothing related the two. At stock settings the shell
                // starts at 9.6 parent radii and a ring ends by 3.4, so the
                // question never arises -- but MoonMinOrbitFactor,
                // MoonMaxOrbitFactor and AsteroidMoonOrbitPad are all
                // configurable downward, and with the three of them at their
                // floors a measured 4% of rocks landed inside a ring.
                //
                // Nothing downstream can catch it. The spawner's clearance
                // pass walks planets; a ring is a cloud of voxel maps and a
                // captured rock is another voxel map, so a 19 km body would
                // simply be built through a ring of 400 m ones.
                //
                // LIFT THE WHOLE SHELL rather than test each rock and nudge
                // it. The swarm slices this shell into disjoint bands, and
                // that disjointness is what stops siblings overlapping;
                // moving individual rocks out of a ring would collapse bands
                // into each other and trade one overlap for another.
                double ringTop = RingOuterRadius(layout, parentIndex);
                if (ringTop > 0.0)
                {
                    double clear = ringTop + cfg.AsteroidMoonMaxRadius * 2.0;
                    if (inner < clear) inner = clear;
                }

                double outer = inner * cfg.AsteroidMoonShellWidth;

                for (int k = 0; k < want; k++)
                {
                    // EACH ROCK GETS ITS OWN SLICE of the shell. Drawing every
                    // orbit from the whole range would let two rocks in a swarm
                    // be generated into each other, and nothing downstream
                    // would notice -- the spawner's clearance pass walks
                    // planets, and a voxel map is not a planet. Disjoint bands
                    // make the separation a property of the placement rather
                    // than something to test for afterwards.
                    double lo = inner + (outer - inner) * ((double)k / want);
                    double hi = inner + (outer - inner) * ((double)(k + 1) / want);
                    double orbit = lo + (hi - lo) * rng.NextFloat();

                    var spec = new AsteroidSpec
                    {
                        Name = parent.Name + " Rock" +
                               (want > 1 ? " " + RomanNumeral(k + 1) : ""),
                        Radius = RockRadius(rng, cfg),
                        Seed = (int)rng.NextUInt(),
                        SystemIndex = parent.SystemIndex,
                        Position = new SerializableVector3D(
                            OrbitPoint(parent.GetCenter(), orbit, rng,
                                       cfg.AsteroidInclinationDeg)),
                    };
                    spec.SetParentPlanet(parentIndex);
                    layout.Asteroids.Add(spec);
                }
            }

            // ---- a binary pair on its own orbit -----------------------------
            //
            // Ida and Dactyl. The large half orbits the star like a planet
            // would; the small half orbits the large one, which is the whole
            // reason AsteroidSpec can name another asteroid as its parent.
            if (rng.NextFloat() < cfg.BinaryAsteroidChance && orbitRadii != null && orbitRadii.Count >= 2)
            {
                float primaryRadius = rng.NextFloat(
                    cfg.AsteroidMoonMinRadius * 2f, cfg.AsteroidMoonMaxRadius);

                int gap0 = rng.NextInt(orbitRadii.Count - 1);
                double across = 0.35 + 0.30 * rng.NextFloat();

                // Between two existing orbits, so it cannot land on a planet.
                // Picking a gap rather than a radius is what keeps that true
                // without a clearance test: the orbits are already sorted and
                // already spaced by the increasing-orbit rule.
                //
                // BUT A GAP IS NOT NECESSARILY EMPTY. AddBelts has already run,
                // and a belt takes 25 to 70 per cent of a gap at a random
                // start; this pair takes 35 to 65 per cent of a gap picked at
                // random. Nothing connected the two, so a measured 4.5% of
                // binaries were generated inside a belt -- a 19 km pair sitting
                // in a cloud of 400 m rocks, which is exactly the kind of thing
                // that gets reported as the generator being broken. Walk the
                // gaps from the drawn one until a clear radius turns up, and
                // give the pair up rather than place it badly.
                int chosen = -1;
                double orbit = 0.0;
                double pad = primaryRadius * 8.0;

                for (int k = 0; k < orbitRadii.Count - 1; k++)
                {
                    int g = (gap0 + k) % (orbitRadii.Count - 1);
                    double lo = orbitRadii[g], hi = orbitRadii[g + 1];
                    double cand = lo + (hi - lo) * across;
                    if (RadiusHitsBelt(layout, systemIndex, cand, pad)) continue;
                    chosen = g;
                    orbit = cand;
                    break;
                }

                if (chosen < 0) return;

                // NAMED AFTER THE ORBIT IT SITS INSIDE, because the old name
                // could not be unique. It was "Binary " plus a numeral derived
                // from systemIndex, but systemIndex is zero for every system
                // while GenerateOne is running -- StampSystemIndex does not run
                // until the merge -- so every binary in every world was called
                // "Binary I". At SystemCount 3 that put duplicate GPS markers
                // in 44.5% of worlds. A primary's name is already unique and
                // already follows its owner through a merge rename, so
                // borrowing it fixes the collision at the source.
                PlanetSpec neighbour = layout.Planets[firstPrimary + chosen];
                string stem = neighbour != null && !string.IsNullOrEmpty(neighbour.Name)
                              ? neighbour.Name : "Binary";

                var big = new AsteroidSpec
                {
                    Name = stem + " Binary",
                    Radius = primaryRadius,
                    Seed = (int)rng.NextUInt(),
                    SystemIndex = systemIndex,
                    Position = new SerializableVector3D(OrbitPoint(centre, orbit, rng)),
                };
                big.SetParentPlanet(-1);          // orbits the system centre
                layout.Asteroids.Add(big);

                int bigIndex = layout.Asteroids.Count - 1;

                // Far enough out that the two are separate bodies rather than
                // one lumpy one, close enough to read as a pair.
                double companionOrbit = primaryRadius * (3.5 + 2.5 * rng.NextFloat());

                var small = new AsteroidSpec
                {
                    Name = big.Name + " b",
                    Radius = Math.Max(cfg.AsteroidMoonMinRadius * 0.5f,
                                      primaryRadius * cfg.BinaryCompanionRatio),
                    Seed = (int)rng.NextUInt(),
                    SystemIndex = systemIndex,
                    IsCompanion = true,
                    Position = new SerializableVector3D(
                        OrbitPoint(big.GetCenter(), companionOrbit, rng)),
                };
                small.SetParentAsteroid(bigIndex);
                layout.Asteroids.Add(small);
            }
        }

        /// <summary>
        /// Does a circular orbit of this radius pass through a system belt?
        ///
        /// Radial test only, and deliberately so. A belt is an annulus with its
        /// own inclination and yaw, so a rock at a belt's radius does not have
        /// to be inside the belt -- but working out whether it is means
        /// intersecting two tilted annuli, and being wrong once puts a 19 km
        /// body inside a rock cloud. Refusing the whole radius costs a handful
        /// of placements that would have been fine and cannot produce one that
        /// is not. Rings are skipped: they belong to a planet, and this asks
        /// about orbits around the system centre.
        /// </summary>
        private static bool RadiusHitsBelt(SystemLayout layout, int systemIndex,
                                           double radius, double pad)
        {
            if (layout == null || layout.Belts == null) return false;

            foreach (BeltSpec b in layout.Belts)
            {
                if (b == null || b.IsRing) continue;
                if (b.SystemIndex != systemIndex) continue;
                if (radius >= b.InnerRadius - pad && radius <= b.OuterRadius + pad)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The outer edge of the widest ring around this planet, or 0 if it
        /// has none.
        ///
        /// Deliberately NOT a call to RadiusHitsBelt, which answers a
        /// different question: that one asks whether a radius about the SYSTEM
        /// centre meets a system belt, and skips rings on purpose. A ring is
        /// measured from its planet, matched by parent rather than by system,
        /// and what is wanted here is the edge to clear rather than a yes or
        /// no. Sharing one function between the two would need a flag that
        /// changed the centre, the matching rule and the return value, which
        /// is three functions wearing one name.
        /// </summary>
        private static double RingOuterRadius(SystemLayout layout, int parentIndex)
        {
            if (layout == null || layout.Belts == null) return 0.0;

            double top = 0.0;
            foreach (BeltSpec b in layout.Belts)
            {
                if (b == null || !b.IsRing) continue;
                if (b.ParentIndex != parentIndex) continue;
                if (b.OuterRadius > top) top = b.OuterRadius;
            }
            return top;
        }

        /// <summary>
        /// A rock radius, skewed small by AsteroidSizeExponent.
        ///
        /// One draw, so the stream advances by exactly one whatever the
        /// exponent is -- a size curve that consumed a variable number of
        /// draws would make every rock after it depend on the shape of the
        /// curve, and retuning the curve would move rocks that had nothing to
        /// do with it.
        /// </summary>
        private static float RockRadius(DeterministicRandom rng, ValidatedConfig cfg)
        {
            double u = rng.NextFloat();
            double t = Math.Pow(u, cfg.AsteroidSizeExponent);
            return (float)(cfg.AsteroidMoonMinRadius +
                           (cfg.AsteroidMoonMaxRadius - cfg.AsteroidMoonMinRadius) * t);
        }

        /// <summary>
        /// A point at a given distance from a centre, on a randomly tilted
        /// orbit. Shared by both asteroid cases so a captured moon and a binary
        /// companion are placed by the same rule.
        /// </summary>
        /// Kept as its own implementation rather than delegating to the tilted
        /// overload: that one draws three times where this draws twice, and a
        /// binary pair has no reason to move because captured rocks were
        /// retuned.
        private static Vector3D OrbitPoint(Vector3D centre, double radius, DeterministicRandom rng)
        {
            double theta = rng.NextFloat() * MathHelper.TwoPi;
            double incl = (rng.NextFloat() * 2f - 1f) * 0.35;   // +/- 20 degrees

            return centre + new Vector3D(
                radius * Math.Cos(theta) * Math.Cos(incl),
                radius * Math.Sin(incl),
                radius * Math.Sin(theta) * Math.Cos(incl));
        }

        /// <summary>
        /// The same, with the tilt capped somewhere other than 20 degrees, and
        /// BIASED AWAY FROM ZERO.
        ///
        /// A uniform draw over the full range still leaves most rocks near the
        /// plane, which is the look being avoided -- the point of a steep cap
        /// is that a captured body does not sit where a moon would. The floor
        /// at 35% of the cap costs nothing and guarantees the contrast.
        /// </summary>
        private static Vector3D OrbitPoint(Vector3D centre, double radius,
                                           DeterministicRandom rng, double maxTiltDeg)
        {
            double theta = rng.NextFloat() * MathHelper.TwoPi;

            double cap = maxTiltDeg * Math.PI / 180.0;
            double mag = cap * (0.35 + 0.65 * rng.NextFloat());
            double incl = rng.NextBool() ? mag : -mag;

            return centre + new Vector3D(
                radius * Math.Cos(theta) * Math.Cos(incl),
                radius * Math.Sin(incl),
                radius * Math.Sin(theta) * Math.Cos(incl));
        }

        private static void AddMoons(SystemLayout layout, int firstPrimary, int primaryCount,
                                     DeterministicRandom rng, DeterministicRandom voxelRng,
                                     DeterministicRandom varietyRng,
                                     ValidatedConfig cfg, float moonMul)
        {
            // Moon types already used, for the variety re-roll. Two scopes,
            // because they are not equally bad: a planet with two identical
            // moons is a fault anybody notices from the cockpit, while two
            // planets a few million kilometres apart sharing a moon type is
            // barely visible. Siblings are therefore avoided first and
            // absolutely; the system-wide pass only runs when it costs
            // nothing, and never trades a system duplicate for a sibling one.
            var usedInSystem = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var siblings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int parentIndex = firstPrimary;
                 parentIndex < firstPrimary + primaryCount && parentIndex < layout.Planets.Count;
                 parentIndex++)
            {
                PlanetSpec parent = layout.Planets[parentIndex];
                if (parent == null || parent.IsExotic) continue;
                if (parent.Size < cfg.MoonParentMinSize) continue;

                // Bigger parents are likelier to hold more moons. Roll per
                // slot rather than picking a count, so the distribution
                // tapers naturally instead of being uniform.
                int moonCount = 0;
                float retainChance = MathHelper.Clamp(
                    (parent.Size - cfg.MoonParentMinSize) / (cfg.MaxPlanetSize - cfg.MoonParentMinSize)
                        * moonMul,
                    0.05f, 0.95f);

                for (int slot = 0; slot < cfg.MaxMoonsPerPlanet; slot++)
                {
                    if (rng.NextFloat() < retainChance) moonCount++;
                }

                if (moonCount == 0) continue;

                siblings.Clear();

                double parentRadius = parent.Size * 0.5;
                Vector3D parentPos = parent.Position.ToVector3D();

                // Each parent's moons share an orbital plane, tilted slightly
                // off the ecliptic. Reads far more natural than independently
                // random inclinations.
                double planeTilt = rng.NextFloat(-0.30f, 0.30f);
                double planeYaw = rng.NextFloat(0f, MathHelper.TwoPi);
                // Roughly one parent in eight holds a captured body on a steeply
                // tilted plane, which breaks up the tidy shared-plane look.
                bool captured = rng.NextFloat() < 0.12f;
                if (captured) planeTilt = rng.NextFloat(0.9f, 1.4f) * (rng.NextBool() ? 1f : -1f);

                double previousOrbit = 0.0;
                double previousMoonRadius = 0.0;

                for (int m = 0; m < moonCount; m++)
                {
                    float sizeRatio = rng.NextFloat(cfg.MoonMinSizeRatio, cfg.MoonMaxSizeRatio);
                    float moonSize = MathHelper.Clamp(
                        parent.Size * sizeRatio,
                        cfg.MinMoonSize,
                        parent.Size * 0.5f);

                    double moonRadius = moonSize * 0.5;

                    // Preferred distance from the orbit factor...
                    double orbit = parentRadius *
                        rng.NextFloat(cfg.MoonMinOrbitFactor, cfg.MoonMaxOrbitFactor);

                    // ...then hard floors. Clearance from the parent surface:
                    double minFromParent = parentRadius + moonRadius + cfg.MinSurfaceGap;
                    if (orbit < minFromParent) orbit = minFromParent;

                    // ...and clearance from the previous moon's orbit:
                    if (m > 0)
                    {
                        double minFromSibling =
                            previousOrbit + previousMoonRadius + moonRadius + cfg.MinSurfaceGap;
                        if (orbit < minFromSibling) orbit = minFromSibling;
                    }

                    double theta = rng.NextFloat(0f, MathHelper.TwoPi);

                    // Position in the parent's local orbital plane, then offset
                    // to the parent's absolute position.
                    var local = new Vector3D(
                        orbit * Math.Cos(theta),
                        orbit * Math.Sin(theta) * Math.Sin(planeTilt),
                        orbit * Math.Sin(theta) * Math.Cos(planeTilt));

                    local = Vector3D.Transform(local, MatrixD.CreateRotationY(planeYaw));

                    string moonType = cfg.MoonGenerators[rng.NextInt(cfg.MoonGenerators.Length)];

                    if (cfg.PreferPlanetVariety && cfg.MoonGenerators.Length > 1)
                    {
                        // A sibling repeat is the one worth spending re-rolls on.
                        for (int attempt = 0;
                             attempt < cfg.VarietyRerolls && siblings.Contains(moonType);
                             attempt++)
                            moonType = cfg.MoonGenerators[varietyRng.NextInt(cfg.MoonGenerators.Length)];

                        // Then thin out system-wide repeats, but only from a
                        // type that is already sibling-clean, and never by
                        // accepting a sibling duplicate to avoid a distant one.
                        if (!siblings.Contains(moonType))
                        {
                            for (int attempt = 0;
                                 attempt < cfg.VarietyRerolls && usedInSystem.Contains(moonType);
                                 attempt++)
                            {
                                string candidate =
                                    cfg.MoonGenerators[varietyRng.NextInt(cfg.MoonGenerators.Length)];
                                if (siblings.Contains(candidate)) break;
                                moonType = candidate;
                            }
                        }
                    }

                    siblings.Add(moonType);
                    usedInSystem.Add(moonType);

                    var moon = new PlanetSpec
                    {
                        Name = parent.Name + " " + RomanNumeral(m + 1),
                        Generator = moonType,
                        Position = new SerializableVector3D(parentPos + local),
                        Size = moonSize,
                        PlanetSeed = (int)voxelRng.NextUInt(),
                        Spawned = false,
                        EntityId = 0
                    };

                    // Moons inherit a dimmed version of the parent's colour so
                    // the GPS list groups visually.
                    Color pc = parent.GetColor();
                    moon.SetColor(new Color(
                        (byte)(pc.R * 0.6f),
                        (byte)(pc.G * 0.6f),
                        (byte)(pc.B * 0.6f)));

                    moon.SetParentIndex(parentIndex);
                    layout.Planets.Add(moon);

                    previousOrbit = orbit;
                    previousMoonRadius = moonRadius;
                }
            }
        }

        /// <summary>
        /// Place belts in the genuine gaps between orbits, and rings around a
        /// large planet or two.
        ///
        /// A belt is only offered where the gap between consecutive orbits is
        /// wide enough that the annulus cannot reach either neighbour. Dropping
        /// a belt on top of a planet is the obvious failure here and it is
        /// cheaper to exclude by construction than to detect afterwards.
        /// </summary>
        private static void AddBelts(SystemLayout layout, List<double> orbitRadii,
                                     DeterministicRandom rng, ValidatedConfig cfg,
                                     float beltChance)
        {
            if (!cfg.BeltsEnabled || orbitRadii.Count < 2) return;

            // Roll HOW MANY belts first, then find homes for them. Rolling
            // per gap does not control the count: with a dozen eligible gaps
            // and a per-gap chance of 0.55, two successes are near certain and
            // every system ends up at the cap. Measured: 100% of systems had
            // the maximum before this change.
            int want = 0;
            for (int k = 0; k < cfg.MaxBelts; k++)
                if (rng.NextFloat() < beltChance) want++;

            int made = 0;
            for (int i = 0; i + 1 < orbitRadii.Count && made < want; i++)
            {
                double inner = orbitRadii[i];
                double outer = orbitRadii[i + 1];
                double gap = outer - inner;

                // Keep well clear of both neighbours.
                double margin = Math.Max(cfg.MinSurfaceGap * 4.0, cfg.MaxPlanetSize);
                if (gap < margin * 3.0) continue;

                double bInner = inner + margin;
                double bOuter = outer - margin;
                if (bOuter <= bInner) continue;

                // Belts occupy part of the gap, not all of it.
                double width = (bOuter - bInner) * rng.NextFloat(0.25f, 0.70f);
                double start = bInner + (bOuter - bInner - width) * rng.NextFloat();

                var belt = new BeltSpec
                {
                    Name = "Belt " + RomanNumeral(made + 1),
                    Centre = new SerializableVector3D(Vector3D.Zero),
                    InnerRadius = start,
                    OuterRadius = start + width,
                    Thickness = width * rng.NextFloat(0.06f, 0.20f),
                    Inclination = rng.NextFloat(-cfg.MaxInclination, cfg.MaxInclination),
                    PlaneYaw = rng.NextFloat(0f, MathHelper.TwoPi),
                    Seed = (int)rng.NextUInt(),
                    Count = rng.NextInt(cfg.MinBeltRocks, cfg.MaxBeltRocks + 1),
                    MinAsteroidRadius = cfg.MinAsteroidRadius,
                    MaxAsteroidRadius = cfg.MaxAsteroidRadius,
                    Spawned = false
                };
                belt.SetParentIndex(-1);
                layout.Belts.Add(belt);
                made++;
            }

            if (!cfg.RingsEnabled) return;

            int rings = 0;
            for (int i = 0; i < layout.Planets.Count && rings < cfg.MaxRings; i++)
            {
                PlanetSpec p = layout.Planets[i];
                if (p == null || p.IsMoon || p.IsExotic) continue;
                if (p.Size < cfg.RingParentMinSize) continue;
                if (rng.NextFloat() > cfg.RingChance) continue;

                double pr = p.Size * 0.5;
                var ring = new BeltSpec
                {
                    Name = p.Name + " Ring",
                    Centre = new SerializableVector3D(p.Position.ToVector3D()),
                    InnerRadius = pr * rng.NextFloat(1.6f, 2.1f),
                    OuterRadius = 0.0,
                    Thickness = pr * rng.NextFloat(0.02f, 0.06f),
                    Inclination = rng.NextFloat(-0.35f, 0.35f),
                    PlaneYaw = rng.NextFloat(0f, MathHelper.TwoPi),
                    Seed = (int)rng.NextUInt(),
                    Count = rng.NextInt(cfg.MinRingRocks, cfg.MaxRingRocks + 1),
                    MinAsteroidRadius = cfg.MinAsteroidRadius * 0.5f,
                    MaxAsteroidRadius = cfg.MaxAsteroidRadius * 0.6f,
                    Spawned = false
                };
                ring.OuterRadius = ring.InnerRadius + pr * rng.NextFloat(0.5f, 1.3f);
                ring.SetParentIndex(i);
                layout.Belts.Add(ring);
                rings++;
            }
        }

        /// <summary>
        /// Deterministic position for one rock in a belt or ring.
        /// </summary>
        /// <summary>
        /// Deterministic position for one rock in a belt or ring.
        ///
        /// Angle comes from a golden-ratio sequence rather than a random draw.
        /// Uniformly random angles CLUMP: they are not evenly spread, they are
        /// Poisson distributed, so a belt of 83 rocks showed gaps four times
        /// the mean spacing and obvious bunching. Measured over 83 rocks, the
        /// largest angular gap fell from 17 degrees to 8.3, and the spread of
        /// gaps from 0.81 to 0.33 (0 being perfectly even).
        ///
        /// A small random jitter is added so the result does not read as a
        /// mechanical lattice.
        ///
        /// Radius uses a square-root mapping. Interpolating linearly between
        /// the inner and outer radius packs more rocks per unit area near the
        /// inner edge, because the area of an annular ring grows with radius.
        /// </summary>
        public static Vector3D BeltRockPosition(BeltSpec belt, int index, out float radius)
        {
            var rng = new DeterministicRandom(belt.Seed, (ulong)(index * 2 + 1));

            const double Phi = 0.6180339887498949;   // frac(golden ratio)
            const double Phi2 = 0.7548776662466927;  // plastic number, for the radius

            int count = belt.Count > 0 ? belt.Count : 1;

            double jitterA = (rng.NextFloat() - 0.5f) * 0.7 / count;
            double a = ((index + 0.5) * Phi + jitterA) % 1.0;
            if (a < 0) a += 1.0;
            double theta = a * MathHelper.TwoPi;

            double u = ((index + 0.5) * Phi2 + (rng.NextFloat() - 0.5f) * 0.6 / count) % 1.0;
            if (u < 0) u += 1.0;
            double rin = belt.InnerRadius, rout = belt.OuterRadius;
            double r = Math.Sqrt(rin * rin + u * (rout * rout - rin * rin));

            double h = (rng.NextFloat() * 2f - 1f) * belt.Thickness;

            var local = new Vector3D(r * Math.Cos(theta), h, r * Math.Sin(theta));
            local = Vector3D.Transform(local, MatrixD.CreateRotationX(belt.Inclination));
            local = Vector3D.Transform(local, MatrixD.CreateRotationY(belt.PlaneYaw));

            radius = rng.NextFloat(belt.MinAsteroidRadius, belt.MaxAsteroidRadius);
            return belt.Centre.ToVector3D() + local;
        }

        private static string RomanNumeral(int n)
        {
            switch (n)
            {
                case 1: return "I";
                case 2: return "II";
                case 3: return "III";
                case 4: return "IV";
                default: return n.ToString();
            }
        }

        private static string MakeUniqueName(DeterministicRandom rng, HashSet<string> used,
                                             int index)
        {
            // Bounded retry, then a deterministic fallback. An unbounded loop
            // here would hang world load with no error message, which is the
            // worst failure shape available.
            for (int attempt = 0; attempt < 60; attempt++)
            {
                string candidate = BuildName(rng);
                if (candidate == null) continue;
                if (TooSimilar(candidate, used)) continue;
                used.Add(candidate);
                return candidate;
            }

            string fallback = "Body-" + (index + 1).ToString("00");
            used.Add(fallback);
            return fallback;
        }

        private static Color ColorForIndex(int i, int count)
        {
            // Hue ramp from warm (inner) to cold (outer). Purely cosmetic,
            // applied to the GPS marker.
            float t = count <= 1 ? 0f : (float)i / (count - 1);
            return new Color(
                (byte)(255 - (int)(120 * t)),
                (byte)(140 + (int)(60 * t)),
                (byte)(80 + (int)(170 * t)));
        }
    }
}
