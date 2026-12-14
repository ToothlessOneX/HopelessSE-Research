using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Definitions;
using VRage.Game;
using VRage.Utils;

namespace ProceduralSystems
{
    /// <summary>
    /// Per-planet ore randomisation.
    ///
    /// A planet's ore is not painted into the terrain. The material cubemap
    /// carries a byte per texel in its BLUE channel, and the generator
    /// definition holds a table saying what each byte value means:
    ///
    ///     &lt;Ore Value="44" Type="Silver_01" Start="30" Depth="8" .../&gt;
    ///
    /// So WHERE the ore bodies are lives in the shipped maps, and WHAT IS IN
    /// THEM is only that lookup. Permute the lookup and every vein keeps its
    /// exact shape, size and position, and only its contents change. Which is
    /// what a subscriber asking for a reason to survey actually wants: you
    /// still learn that Rift puts its deposits along the ridges, you stop
    /// knowing what is in them.
    ///
    /// ===================================================================
    ///  WHY A FIXED VARIANT TABLE AND NOT ONE DEFINITION PER PLANET
    /// ===================================================================
    ///
    /// The obvious design is to clone a definition per spawned planet with a
    /// permutation derived from the world seed. It does not survive contact
    /// with how the game loads a world, for two reasons found by reading the
    /// IL rather than by trying it:
    ///
    /// 1. THE SUBTYPE NAME IS IN THE SAVE AND IS RESOLVED BEFORE WE CAN HELP.
    ///    MyObjectBuilder_Planet.PlanetGenerator holds the name, and so does
    ///    the .vx2 storage header. Both are re-resolved on every load. Our own
    ///    persisted layout -- the only place a per-planet permutation could
    ///    live -- is read in BeforeStart, which runs AFTER entities load. The
    ///    record would arrive too late to register the definition it describes.
    ///
    /// 2. A CLIENT HAS NEITHER THE LAYOUT NOR THE SEED WHEN IT NEEDS THEM.
    ///    MyAPIGateway.Utilities variables are server-side; clients get the
    ///    layout later, over the wire. But a joining client builds planets from
    ///    world.Planets immediately after LoadDataComponents, and that loop
    ///    does NOT swallow a missing definition -- it fails the whole session
    ///    load. The client must already have every definition by then, and it
    ///    cannot know which permutations this world chose.
    ///
    /// So the permutation is NOT derived from the world. It is a pure function
    /// of (parent subtype, variant index), the table is the same in every world
    /// on every machine forever, and all of it is registered in LoadData before
    /// any planet resolves anything.
    ///
    /// The randomness moves to WHICH VARIANT each planet draws. That is decided
    /// by the server from the world seed and persisted in PlanetSpec.Generator,
    /// which already existed and is already saved and already sent to clients.
    ///
    /// ===================================================================
    ///  WHAT THIS COMMITS A WORLD TO, AND WHY IT IS LESS THAN IT LOOKS
    /// ===================================================================
    ///
    /// A world containing a planet on ProcSys_Rift__v3 cannot load without this
    /// mod. That sounds like a new and serious commitment. It is not a new one:
    /// a world containing a planet on ProcSys_Rift already cannot load without
    /// this mod, because that subtype only exists here. The variants add no
    /// class of risk that shipping custom planets did not already add.
    ///
    /// What they DO add is a commitment to the naming scheme, which is why the
    /// names are hardcoded here and derived from nothing. NameOf must never
    /// change its output for an input it has already produced. There is a test
    /// pinning it.
    ///
    /// Registration happens whatever the setting says, including Off. A world
    /// that ran with randomisation on and then turned it off still loads,
    /// because the definitions its planets name are still there.
    /// </summary>
    public static class OreVariants
    {
        /// <summary>
        /// Bumping this changes what every variant contains and therefore moves
        /// ore under somebody's base. It is a seed pin in all but name.
        /// Do not change it to fix a bug; add a mode instead.
        /// </summary>
        public const string TableVersion = "1";

        /// <summary>
        /// How many variants exist per archetype, including v0.
        ///
        /// Fixed rather than configured, because the set of names has to be
        /// identical on a client that has never read this world's config. Eight
        /// is enough that two planets of the same archetype in one system
        /// rarely match, and small enough that the whole table is 21 x 8
        /// definitions, which cost one small object each -- they all inherit
        /// FolderName from their parent, so the cubemaps are shared and loaded
        /// once.
        /// </summary>
        public const int VariantCount = 8;

        /// <summary>The separator. Part of the naming commitment.</summary>
        public const string Suffix = "__v";

        // ---- modes ---------------------------------------------------------

        public const string ModeOff      = "Off";
        public const string ModeShuffle  = "Shuffle";
        public const string ModeReassign = "Reassign";

        // ---- state ---------------------------------------------------------

        private static readonly Dictionary<string, string[]> _rosters =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        private static readonly List<string> _registered = new List<string>();

        private static bool _ran;
        private static int _failures;

        public static int RegisteredCount { get { return _registered.Count; } }

        /// <summary>Every variant subtype registered, for OreInfo and the tests.</summary>
        public static IList<string> RegisteredNames { get { return _registered; } }
        public static int Failures { get { return _failures; } }
        public static bool HasRun { get { return _ran; } }

        // ===================================================================
        //  Naming
        // ===================================================================

        /// <summary>
        /// The variant subtype name. THIS IS A SAVE FORMAT. Its output for any
        /// input it has already produced must never change.
        /// </summary>
        public static string NameOf(string parentSubtype, int variant)
        {
            if (string.IsNullOrEmpty(parentSubtype)) return parentSubtype;
            if (variant <= 0) return parentSubtype;          // v0 IS the parent
            return parentSubtype + Suffix + variant.ToString(
                System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The archetype a variant name belongs to, or the name itself if it is
        /// not a variant. Safe on anything, including a foreign subtype.
        /// </summary>
        public static string ParentOf(string subtype)
        {
            if (string.IsNullOrEmpty(subtype)) return subtype;
            int i = subtype.LastIndexOf(Suffix, StringComparison.Ordinal);
            if (i <= 0) return subtype;
            for (int c = i + Suffix.Length; c < subtype.Length; c++)
                if (subtype[c] < '0' || subtype[c] > '9') return subtype;
            if (i + Suffix.Length >= subtype.Length) return subtype;
            return subtype.Substring(0, i);
        }

        public static bool IsVariant(string subtype)
        {
            return !string.IsNullOrEmpty(subtype) && !ParentOf(subtype).Equals(subtype, StringComparison.Ordinal);
        }

        // ===================================================================
        //  The permutation
        // ===================================================================

        /// <summary>
        /// FNV-1a over the string, then mixed. Integer only: a float here would
        /// be a save format that drifts between machines.
        /// </summary>
        private static uint Hash(string s, int salt)
        {
            unchecked
            {
                uint h = 2166136261u;
                for (int i = 0; i < s.Length; i++) { h ^= s[i]; h *= 16777619u; }
                h ^= (uint)salt; h *= 16777619u;
                for (int i = 0; i < TableVersion.Length; i++) { h ^= TableVersion[i]; h *= 16777619u; }
                h ^= h >> 15; h *= 2246822519u;
                h ^= h >> 13; h *= 3266489917u;
                h ^= h >> 16;
                return h;
            }
        }

        /// <summary>xorshift32, so the walk below is reproducible everywhere.</summary>
        private static uint Next(ref uint state)
        {
            unchecked
            {
                if (state == 0u) state = 0x9E3779B9u;
                state ^= state << 13; state ^= state >> 17; state ^= state << 5;
                return state;
            }
        }

        /// <summary>
        /// The distinct ore Type strings a definition declares, in the order
        /// they first appear. Order matters -- it is an input to the shuffle --
        /// and it comes from the .sbc, which is pinned by the seed tests.
        /// </summary>
        private static string[] RosterOf(MyPlanetGeneratorDefinition def)
        {
            var seen = new List<string>();
            if (def == null || def.OreMappings == null) return new string[0];
            for (int i = 0; i < def.OreMappings.Length; i++)
            {
                var om = def.OreMappings[i];
                if (om == null || string.IsNullOrEmpty(om.Type)) continue;
                bool dup = false;
                for (int j = 0; j < seen.Count; j++)
                    if (string.Equals(seen[j], om.Type, StringComparison.Ordinal)) { dup = true; break; }
                if (!dup) seen.Add(om.Type);
            }
            return seen.ToArray();
        }

        /// <summary>
        /// Fisher-Yates, seeded from (parent, variant). A permutation is a
        /// BIJECTION, which is why Shuffle mode can never take an ore away: the
        /// planet keeps its entire roster and only the depths and positions of
        /// each ore move. That is a structural guarantee, not a checked one, and
        /// it is why Shuffle is the safe mode.
        /// </summary>
        private static string[] Permute(string[] roster, string parent, int variant)
        {
            var outp = new string[roster.Length];
            Array.Copy(roster, outp, roster.Length);
            if (roster.Length < 2) return outp;

            uint state = Hash(parent, variant);
            for (int i = outp.Length - 1; i > 0; i--)
            {
                int j = (int)(Next(ref state) % (uint)(i + 1));
                string t = outp[i]; outp[i] = outp[j]; outp[j] = t;
            }
            return outp;
        }

        /// <summary>
        /// Reassign mode. Draws each slot from the roster WITH replacement, so
        /// the planet's ore list genuinely changes -- some ores vanish from this
        /// world, some appear twice. This is what makes surveying matter and it
        /// is also what can strand a system, which is why AssignVariants exists
        /// and why the starting planet is protected.
        ///
        /// Slot 0 is always left alone. Every planet keeps at least one ore it
        /// would have had, so no world is ever entirely foreign to its archetype.
        /// </summary>
        private static string[] Reassign(string[] roster, string parent, int variant)
        {
            var outp = new string[roster.Length];
            Array.Copy(roster, outp, roster.Length);
            if (roster.Length < 2) return outp;

            uint state = Hash(parent + "|reassign", variant);
            for (int i = 1; i < outp.Length; i++)
                outp[i] = roster[(int)(Next(ref state) % (uint)roster.Length)];
            return outp;
        }

        // ===================================================================
        //  Registration
        // ===================================================================

        /// <summary>
        /// Build and register every variant of every ProcSys archetype.
        ///
        /// CALL THIS FROM LoadData AND NOWHERE ELSE. Later is too late: a saved
        /// planet resolves its generator by name during entity load, and on a
        /// joining client during the world download, and neither waits.
        ///
        /// Never throws. A failure here must degrade to "this world has no
        /// variants", not to "this world does not load".
        /// </summary>
        public static void Register()
        {
            if (_ran) return;
            _ran = true;

            try
            {
                var all = MyDefinitionManager.Static.GetPlanetsGeneratorsDefinitions();
                if (all == null) { Log.Info("OreVariants: no planet generators to work from."); return; }

                var parents = new List<MyPlanetGeneratorDefinition>();
                foreach (var def in all)
                {
                    if (def == null || def.Id.SubtypeName == null) continue;
                    // Ours only. A foreign mod's planets are not ours to fork,
                    // and a variant of a variant would be nonsense.
                    if (!def.Id.SubtypeName.StartsWith("ProcSys_", StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsVariant(def.Id.SubtypeName)) continue;
                    if (def.OreMappings == null || def.OreMappings.Length == 0) continue;
                    parents.Add(def);
                }

                foreach (var parent in parents)
                {
                    string pname = parent.Id.SubtypeName;
                    string[] roster = RosterOf(parent);
                    if (roster.Length == 0) continue;
                    _rosters[pname] = roster;

                    for (int v = 1; v < VariantCount; v++)
                    {
                        try { RegisterOne(parent, roster, v); }
                        catch (Exception ex)
                        {
                            _failures++;
                            Log.Error("OreVariants: could not register " + NameOf(pname, v), ex);
                        }
                    }
                }

                Log.Info("OreVariants: registered " + _registered.Count + " variant definition(s) across " +
                         parents.Count + " archetype(s), table v" + TableVersion +
                         (_failures > 0 ? ", " + _failures + " FAILED" : ""));
            }
            catch (Exception ex)
            {
                _failures++;
                Log.Error("OreVariants: registration failed wholesale; this world will have no variants.", ex);
            }
        }

        private static void RegisterOne(MyPlanetGeneratorDefinition parent, string[] roster, int variant)
        {
            string name = NameOf(parent.Id.SubtypeName, variant);
            if (MyDefinitionManager.Static.GetDefinition<MyPlanetGeneratorDefinition>(
                    MyStringHash.GetOrCompute(name)) != null) return;

            // BOTH permutations are built, because the variant table has to be
            // the same everywhere and a client does not know this world's mode.
            // The mode chooses which HALF of the table a planet draws from:
            // odd variants shuffle, even variants reassign. See PickVariant.
            string[] mapped = (variant % 2 == 1)
                ? Permute(roster, parent.Id.SubtypeName, variant)
                : Reassign(roster, parent.Id.SubtypeName, variant);

            // A FRESH ARRAY OF FRESH OBJECTS.
            //
            // MyPlanetGeneratorDefinition.InheritFrom and .Init both assign the
            // MyPlanetOreMapping[] BY REFERENCE with no clone. Reusing the
            // parent's array, or its entries, rewrites the parent archetype's
            // ore and every planet already built from it. Verified in the IL.
            var src = parent.OreMappings;
            var ores = new MyPlanetOreMapping[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                var a = src[i];
                var b = new MyPlanetOreMapping();
                b.Value = a.Value;
                b.Start = a.Start;
                b.Depth = a.Depth;
                b.ColorShift = a.ColorShift;
                b.TargetColor = a.TargetColor;
                b.ColorInfluence = a.ColorInfluence;

                // The deposit keeps its Value, Start and Depth. Only what is in
                // it changes. That is the whole trick: the veins do not move.
                b.Type = Remap(roster, mapped, a.Type);
                ores[i] = b;
            }

            var ob = new MyObjectBuilder_PlanetGeneratorDefinition();
            ob.Id = new VRage.ObjectBuilders.SerializableDefinitionId(
                typeof(MyObjectBuilder_PlanetGeneratorDefinition), name);
            ob.InheritFrom = parent.Id.SubtypeName;
            ob.OreMappings = ores;

            var def = new MyPlanetGeneratorDefinition();
            def.Init(ob, parent.Context);

            // Postprocessor.AfterPostprocess does not run for a definition added
            // at runtime, and InheritFrom does not copy either of these. Without
            // them the planet comes up with no environment at all -- no trees,
            // no scatter, no sounds. Verified in the IL.
            def.EnvironmentDefinition = parent.EnvironmentDefinition;
            def.EnvironmentId = parent.EnvironmentId;
            def.EnvironmentSectorType = parent.EnvironmentSectorType;

            MyDefinitionManager.Static.Definitions.AddOrReplaceDefinition(def);
            _registered.Add(name);
        }

        private static string Remap(string[] from, string[] to, string type)
        {
            if (string.IsNullOrEmpty(type)) return type;
            for (int i = 0; i < from.Length; i++)
                if (string.Equals(from[i], type, StringComparison.Ordinal))
                    return to[i];
            return type;
        }

        // ===================================================================
        //  Choosing which variant a planet gets
        // ===================================================================

        /// <summary>
        /// The variant index for one planet. Server-side, at layout generation.
        /// The RESULT is persisted in PlanetSpec.Generator; this function is
        /// never consulted again, so changing it cannot disturb an existing
        /// world.
        ///
        /// Shuffle draws from the odd variants, Reassign from the even ones.
        /// Both leave v0 -- the untouched archetype -- reachable, so a system
        /// can still contain a perfectly ordinary world.
        /// </summary>
        public static int PickVariant(string mode, string parentSubtype, int planetSeed)
        {
            if (string.IsNullOrEmpty(mode) || mode == ModeOff) return 0;
            if (string.IsNullOrEmpty(parentSubtype)) return 0;

            // Build the candidate list explicitly rather than doing arithmetic
            // on the index. The arithmetic version returned VariantCount itself
            // for the top Reassign draw -- one past the end of the table, so
            // the pick named a definition that does not exist and the planet
            // silently stayed on its parent. Caught by OreRandom; worth keeping
            // obvious rather than clever.
            //
            // v0 is always in the list, so a system can still contain a
            // perfectly ordinary world.
            bool wantEven = (mode == ModeReassign);
            var pool = new List<int>();
            pool.Add(0);
            for (int v = 1; v < VariantCount; v++)
                if ((v % 2 == 0) == wantEven) pool.Add(v);
            if (pool.Count <= 1) return 0;

            uint state = Hash(parentSubtype + "|pick", planetSeed);
            return pool[(int)(Next(ref state) % (uint)pool.Count)];
        }

        /// <summary>
        /// The ore families a subtype actually yields, so OreInfo can tell the
        /// truth rather than quote the shipped table. Family, not material:
        /// "Iron_02" and "Iron_01" are both Iron to a player.
        /// </summary>
        public static HashSet<string> FamiliesOf(string subtype)
        {
            var families = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var def = MyDefinitionManager.Static.GetDefinition<MyPlanetGeneratorDefinition>(
                    MyStringHash.GetOrCompute(subtype));
                if (def == null || def.OreMappings == null) return families;
                for (int i = 0; i < def.OreMappings.Length; i++)
                {
                    var om = def.OreMappings[i];
                    if (om == null || string.IsNullOrEmpty(om.Type)) continue;
                    families.Add(Family(om.Type));
                }
            }
            catch (Exception ex) { Log.Error("OreVariants.FamiliesOf(" + subtype + ")", ex); }
            return families;
        }

        /// <summary>"Iron_02" -&gt; "Iron". The suffix is a texture variant, not an ore.</summary>
        public static string Family(string materialName)
        {
            if (string.IsNullOrEmpty(materialName)) return materialName;
            int i = materialName.IndexOf('_');
            return i > 0 ? materialName.Substring(0, i) : materialName;
        }

        /// <summary>
        /// Shallowest Start depth per ore family for a subtype, read live.
        /// This is the number OreInfo quotes to a player, and under
        /// randomisation it is the number that moved.
        /// </summary>
        public static Dictionary<string, int> DepthsOf(string subtype)
        {
            var depths = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var def = MyDefinitionManager.Static.GetDefinition<MyPlanetGeneratorDefinition>(
                    MyStringHash.GetOrCompute(subtype));
                if (def == null || def.OreMappings == null) return depths;
                for (int i = 0; i < def.OreMappings.Length; i++)
                {
                    var om = def.OreMappings[i];
                    if (om == null || string.IsNullOrEmpty(om.Type)) continue;
                    string fam = Family(om.Type);
                    int start = (int)Math.Round((double)om.Start);
                    int have;
                    if (!depths.TryGetValue(fam, out have) || start < have) depths[fam] = start;
                }
            }
            catch (Exception ex) { Log.Error("OreVariants.DepthsOf(" + subtype + ")", ex); }
            return depths;
        }

        // ===================================================================
        //  System-scope guarantee
        // ===================================================================

        /// <summary>
        /// Assign a variant to every planet in a layout, then make sure the
        /// system as a whole did not lose an ore.
        ///
        /// Shuffle cannot lose one -- a permutation is a bijection, so every
        /// planet keeps its whole roster. Reassign can, and a starting system
        /// with no cobalt anywhere is a soft-lock rather than a challenge.
        ///
        /// The repair is deliberately blunt: walk the planets in order and put
        /// the first one that could supply a missing ore back to v0, its
        /// untouched archetype. Blunt is right here -- it is rare, it is
        /// obviously correct, and a clever repair that is subtly wrong strands
        /// somebody's server.
        ///
        /// Returns how many planets were reverted.
        /// </summary>
        public static int AssignVariants(
            string mode, IList<PlanetSpec> planets, int startIndex, out int assigned)
        {
            assigned = 0;
            int reverted = 0;
            if (planets == null || planets.Count == 0) return 0;
            if (string.IsNullOrEmpty(mode) || mode == ModeOff) return 0;

            try
            {
                // 1. Assign.
                for (int i = 0; i < planets.Count; i++)
                {
                    var p = planets[i];
                    if (p == null || string.IsNullOrEmpty(p.Generator)) continue;

                    string parent = ParentOf(p.Generator);
                    if (!_rosters.ContainsKey(parent)) continue;   // not ours, leave it alone

                    // The starting planet is never randomised under Reassign.
                    // A start without iron is not a hard start, it is a dead one.
                    string useMode = (i == startIndex && mode == ModeReassign) ? ModeShuffle : mode;

                    int v = PickVariant(useMode, parent, p.PlanetSeed);
                    string name = NameOf(parent, v);
                    if (!Exists(name)) continue;                   // registration failed; stay on the parent

                    p.Generator = name;
                    if (v != 0) assigned++;
                }

                if (mode != ModeReassign) return 0;

                // 2. Cover. Only Reassign can uncover an ore.
                var missing = MissingFamilies(planets);
                if (missing.Count == 0) return 0;

                for (int i = 0; i < planets.Count && missing.Count > 0; i++)
                {
                    var p = planets[i];
                    if (p == null || !IsVariant(p.Generator)) continue;

                    string parent = ParentOf(p.Generator);
                    var parentFamilies = FamiliesOf(parent);

                    bool helps = false;
                    foreach (string fam in missing)
                        if (parentFamilies.Contains(fam)) { helps = true; break; }
                    if (!helps) continue;

                    Log.Info("OreVariants: '" + p.Name + "' reverted to " + parent +
                             " so the system keeps every ore.");
                    p.Generator = parent;
                    reverted++;
                    if (assigned > 0) assigned--;
                    missing = MissingFamilies(planets);
                }

                if (missing.Count > 0)
                {
                    var sb = new StringBuilder();
                    foreach (string f in missing) { if (sb.Length > 0) sb.Append(", "); sb.Append(f); }
                    Log.Info("OreVariants: this system still has no " + sb +
                             ". No planet in it carries that ore at all, randomisation or not.");
                }
            }
            catch (Exception ex)
            {
                Log.Error("OreVariants.AssignVariants failed; the layout keeps its base archetypes.", ex);
            }
            return reverted;
        }

        /// <summary>
        /// Ore families the archetypes COULD have supplied that the chosen
        /// variants do not. Compared against the parents, not against a wish
        /// list: if no archetype in this system has platinum, that is the
        /// system the seed produced and not something randomisation broke.
        /// </summary>
        private static HashSet<string> MissingFamilies(IList<PlanetSpec> planets)
        {
            var could = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var does = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < planets.Count; i++)
            {
                var p = planets[i];
                if (p == null || string.IsNullOrEmpty(p.Generator)) continue;
                foreach (string f in FamiliesOf(ParentOf(p.Generator))) could.Add(f);
                foreach (string f in FamiliesOf(p.Generator)) does.Add(f);
            }

            could.ExceptWith(does);
            return could;
        }

        private static bool Exists(string subtype)
        {
            if (string.IsNullOrEmpty(subtype)) return false;
            try
            {
                return MyDefinitionManager.Static.GetDefinition<MyPlanetGeneratorDefinition>(
                    MyStringHash.GetOrCompute(subtype)) != null;
            }
            catch { return false; }
        }

        // ===================================================================
        //  Reporting
        // ===================================================================

        /// <summary>
        /// What a subtype actually yields, for /procsys and for an admin
        /// answering "there is no cobalt anywhere". A feature that changes what
        /// is in the ground and cannot tell you what it did is not debuggable.
        /// </summary>
        public static string Describe(string subtype)
        {
            var sb = new StringBuilder();
            string parent = ParentOf(subtype);
            sb.Append(subtype);
            if (IsVariant(subtype)) sb.Append(" (variant of ").Append(parent).Append(")");
            sb.AppendLine();

            var depths = DepthsOf(subtype);
            if (depths.Count == 0) { sb.AppendLine("  no ore mappings"); return sb.ToString(); }

            var names = new List<string>(depths.Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string f in names)
                sb.Append("  ").Append(f).Append(" from ").Append(depths[f]).AppendLine("m");

            if (IsVariant(subtype))
            {
                var lost = FamiliesOf(parent);
                lost.ExceptWith(FamiliesOf(subtype));
                if (lost.Count > 0)
                {
                    var l = new List<string>(lost); l.Sort(StringComparer.OrdinalIgnoreCase);
                    sb.Append("  NOT here, though ").Append(parent).Append(" has it: ");
                    sb.AppendLine(string.Join(", ", l.ToArray()));
                }
            }
            return sb.ToString();
        }

        /// <summary>For the status line and for the tests.</summary>
        public static string Status(string mode)
        {
            return "Ore randomisation: " + (string.IsNullOrEmpty(mode) ? ModeOff : mode) +
                   ", table v" + TableVersion + ", " + _registered.Count + " variant(s) registered" +
                   (_failures > 0 ? ", " + _failures + " failure(s)" : "");
        }

        /// <summary>Tests only. The game never unloads a session in place.</summary>
        public static void ResetForTest()
        {
            _rosters.Clear(); _registered.Clear(); _ran = false; _failures = 0;
        }
    }
}
