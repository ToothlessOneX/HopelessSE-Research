using System;
using System.Collections.Generic;
using System.Text;

namespace ProceduralSystems
{
    /// <summary>
    /// Which body in this system is the best place to start, and why.
    ///
    /// WHAT "BEST" MEANS HERE. The first hour of survival, with a drop pod's
    /// worth of kit. Air you can breathe is worth more than anything else,
    /// because it removes the helmet, the oxygen farm and the pressure math
    /// from day one. Ice is next: hydrogen and oxygen. Then the three ores every
    /// first base is made of -- iron, nickel, silicon -- and the two that gate
    /// the first real upgrades. Gravity near 1 g is a mild plus; anything far
    /// from it is a mild minus. Lava is a large minus: it is a hazard the
    /// player has not asked for yet. Radiation (RadiationGain on the
    /// definition, 1.207) is nearly as large a minus: it is Keen's Europa
    /// pattern, a stat that climbs whenever you are outside. A tidally locked
    /// world is a small minus, because half of it never sees the sun and the
    /// other half never stops.
    ///
    /// THE WEIGHTS ARE A DESIGN CHOICE, not a measurement, and they are all in
    /// one place so that changing what "best" means is one edit. Nothing here
    /// quotes them as facts.
    ///
    /// DETERMINISTIC ON PURPOSE. The answer depends on the layout and the
    /// static planet tables only: not on where any player is, not on the time,
    /// not on which client asks. Every player on a seed sees the same
    /// recommendation, on every reload, and the spawn steer can rely on it.
    /// Ties fall to layout order, which is orbit order, which is fixed by seed.
    ///
    /// ONLY SPAWNED, NON-EXOTIC BODIES are eligible. A body that failed to
    /// spawn cannot be started on; a black hole should not be recommended even
    /// when it is the only thing with "breathable" missing from its survey line.
    /// </summary>
    public static class StartPicker
    {
        // ---- weights: the one place "best" is defined --------------------
        public const int Breathable   = 40;
        public const int Ice          = 20;
        public const int Iron         = 8;
        public const int Nickel       = 8;
        public const int Silicon      = 8;
        public const int Cobalt       = 5;
        public const int Magnesium    = 3;
        public const int GravityIdeal = 10;   // 0.85 .. 1.15 g
        public const int GravityOkay  = 4;    // 0.5  .. 1.4  g
        public const int LavaPenalty  = -30;
        public const int RadiationPenalty = -25;  // a suit stat that only goes up while you are outside
        public const int LockedPenalty = -5;
        public const int MoonPenalty  = -3;   // a moon is a fine start, a planet is a slightly better one

        public const double GravityIdealLo = 0.85, GravityIdealHi = 1.15;
        public const double GravityOkayLo  = 0.5,  GravityOkayHi  = 1.4;

        /// <summary>One ranked body with its score and the reasons in words.</summary>
        public sealed class Pick
        {
            public PlanetSpec Body;
            public int Score;
            public string Reasons;       // "breathable, ice, iron/nickel/silicon, 1.0 g"
            public string Cautions;      // "lava" / "tidally locked" / "" -- the minuses, named
        }

        /// <summary>
        /// Surface gravity in g for a generator, or null if unknown. Injectable
        /// so the ranking can be checked offline; the default asks the game's
        /// definition manager through ModCompat.
        /// </summary>
        public static Func<string, float?> GravityLookup = DefaultGravity;

        /// <summary>
        /// Radiation per second for a generator, or null if unknown. Injectable
        /// for the same reason as gravity; the default reads the definition.
        /// </summary>
        public static Func<string, float?> RadiationLookup = DefaultRadiation;

        private static float? DefaultRadiation(string generator)
        {
            float r;
            if (ModCompat.TryGetRadiation(generator, out r)) return r;
            return null;
        }

        private static float? DefaultGravity(string generator)
        {
            float g, falloff;
            if (ModCompat.TryGetGravity(generator, out g, out falloff) && g > 0f) return g;
            return null;
        }

        /// <summary>
        /// Rank every eligible body, best first. Empty list if nothing is
        /// eligible (no layout, nothing spawned, all exotic).
        /// </summary>
        public static List<Pick> Rank(SystemLayout layout)
        {
            var picks = new List<Pick>();
            if (layout == null || layout.Planets == null) return picks;

            for (int i = 0; i < layout.Planets.Count; i++)
            {
                var p = layout.Planets[i];
                if (p == null || !p.Spawned || string.IsNullOrEmpty(p.Generator)) continue;
                if (p.IsExotic || PlanetGeometry.IsExoticGenerator(p.Generator)) continue;
                picks.Add(Score(p));
            }

            // Stable sort by score descending. List.Sort is not stable, and a
            // tie has to fall to layout order, so the index is the tiebreak.
            var indexed = new List<KeyValuePair<int, Pick>>();
            for (int i = 0; i < picks.Count; i++) indexed.Add(new KeyValuePair<int, Pick>(i, picks[i]));
            indexed.Sort((a, b) =>
            {
                int c = b.Value.Score.CompareTo(a.Value.Score);
                return c != 0 ? c : a.Key.CompareTo(b.Key);
            });
            picks.Clear();
            foreach (var kv in indexed) picks.Add(kv.Value);
            return picks;
        }

        /// <summary>The best body, or null.</summary>
        public static Pick Best(SystemLayout layout)
        {
            var r = Rank(layout);
            return r.Count > 0 ? r[0] : null;
        }

        /// <summary>Score one body and write down why.</summary>
        public static Pick Score(PlanetSpec p)
        {
            int score = 0;
            var plus = new List<string>();
            var minus = new List<string>();
            string gen = p.Generator;

            if (PlanetGeometry.HasTrait(gen, "breathable")) { score += Breathable; plus.Add("breathable"); }
            if (PlanetGeometry.HasTrait(gen, "ice"))        { score += Ice; plus.Add("ice"); }

            var ores = new List<string>();
            if (OreInfo.Has(gen, "Iron"))      { score += Iron; ores.Add("iron"); }
            if (OreInfo.Has(gen, "Nickel"))    { score += Nickel; ores.Add("nickel"); }
            if (OreInfo.Has(gen, "Silicon"))   { score += Silicon; ores.Add("silicon"); }
            if (OreInfo.Has(gen, "Cobalt"))    { score += Cobalt; ores.Add("cobalt"); }
            if (OreInfo.Has(gen, "Magnesium")) { score += Magnesium; ores.Add("magnesium"); }
            if (ores.Count > 0) plus.Add(string.Join("/", ores.ToArray()));

            float? g = null;
            try { g = GravityLookup != null ? GravityLookup(gen) : null; } catch { g = null; }
            if (g.HasValue)
            {
                double gv = g.Value;
                if (gv >= GravityIdealLo && gv <= GravityIdealHi) { score += GravityIdeal; }
                else if (gv >= GravityOkayLo && gv <= GravityOkayHi) { score += GravityOkay; }
                plus.Add(gv.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture) + " g");
            }
            else plus.Add("gravity unknown");

            if (PlanetGeometry.HasLava(gen)) { score += LavaPenalty; minus.Add("lava"); }
            float? rad = null;
            try { rad = RadiationLookup != null ? RadiationLookup(gen) : null; } catch { rad = null; }
            if (rad.HasValue && rad.Value > 0f) { score += RadiationPenalty; minus.Add("radiation"); }
            if (!p.DayCycleEnabled)          { score += LockedPenalty; minus.Add("tidally locked"); }
            if (p.IsMoon)                    { score += MoonPenalty; minus.Add("a moon"); }

            return new Pick
            {
                Body = p,
                Score = score,
                Reasons = string.Join(", ", plus.ToArray()),
                Cautions = string.Join(", ", minus.ToArray())
            };
        }

        /// <summary>One line for the welcome message, or null if nothing qualifies.</summary>
        public static string WelcomeLine(SystemLayout layout)
        {
            var best = Best(layout);
            if (best == null) return null;
            var sb = new StringBuilder();
            sb.Append("Recommended start: ").Append(best.Body.Name)
              .Append(" (").Append(best.Reasons).Append(")");
            if (!string.IsNullOrEmpty(best.Cautions))
                sb.Append(" -- mind: ").Append(best.Cautions);
            sb.Append(". /procsys start for the runners-up.");
            return sb.ToString();
        }
    }
}
