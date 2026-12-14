using System;
using System.Collections.Generic;
using System.Text;
using System.Globalization;
using System.Xml.Serialization;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  MesImport - reading other people's content packs.
    //
    //  WHAT THIS IS FOR.
    //
    //  Modular Encounters Systems is a spawning framework, and a large
    //  ecosystem of content packs is written for it. Those packs are, at
    //  bottom, ORDINARY VANILLA SPAWN GROUPS: a MySpawnGroupDefinition
    //  with a block of [Key:Value] tags in its Description field. The
    //  framework reads those tags. So can anybody.
    //
    //  That is the whole trick here. This file parses the same tag block
    //  and turns what it understands into one of this mod's own rules, so
    //  a pack's ships and stations appear in a world that does not have
    //  MES installed at all.
    //
    //  WHAT THIS IS NOT.
    //
    //  It is not a reimplementation of MES, and it must never be
    //  described as one. A pack is more than its spawn groups: it also
    //  ships Behavior profiles (the combat and patrol AI), Manipulation
    //  profiles (block swaps, damage modifiers), and Spawn Condition
    //  profiles - each its own format, each substantial. None of that is
    //  read here.
    //
    //  So what a player gets from an imported group is the CONTENT - the
    //  right hulls, owned by the right faction, in the right environment,
    //  at roughly the right pacing - flown by this mod's own cruise and
    //  drive keepers rather than by the pack's AI. That is a real thing
    //  to have and it is not the same thing as the pack working.
    //
    //  Every conversion therefore records what it honoured AND what it
    //  ignored, and /hope mes prints both. A silent partial import is how
    //  you end up promising something you did not build.
    //
    //  PURE. No Keen types. The caller hands it text and gets rules back,
    //  which means the whole mapping is testable without a game.
    // ==================================================================

    /// <summary>One spawn group as the game presents it, before interpretation.</summary>
    public class MesGroup
    {
        public string Subtype = "";
        public string Description = "";

        /// <summary>Prefab subtypes, in definition order.</summary>
        public List<string> Prefabs = new List<string>();

        /// <summary>The vanilla Frequency field. MES packs use it as a weight.</summary>
        public float Frequency = 1f;

        /// <summary>The vanilla IsPirate flag.</summary>
        public bool IsPirate;

        /// <summary>Highest per-prefab Speed in the group, m/s. 0 when none say.</summary>
        public double Speed;

        /// <summary>The behaviour profile this group's ships fly, if it names one.</summary>
        public string Behaviour = "";

        public MesGroup() { }
    }

    /// <summary>What came of trying to convert one group.</summary>
    public class MesConversion
    {
        public string Subtype = "";

        /// <summary>The rule, or null when the group could not be used.</summary>
        public EncounterRule Rule;

        /// <summary>Why it was not used. Empty when it was.</summary>
        public string Skipped = "";

        /// <summary>Tags that changed the outcome.</summary>
        public List<string> Honoured = new List<string>();

        /// <summary>
        /// Tags that were understood as tags and then had no effect,
        /// because this mod has nothing that corresponds to them.
        ///
        /// This list is the honest part of the feature. It is what makes
        /// the difference between "imported" and "imported, and here is
        /// the half of the pack that did not come with it".
        /// </summary>
        public List<string> Ignored = new List<string>();

        /// <summary>Human-readable note about a downgrade that DID happen.</summary>
        public List<string> Downgraded = new List<string>();

        public MesConversion() { }
    }

    /// <summary>How the importer behaves. Lives in the config.</summary>
    public class MesImportSettings
    {
        /// <summary>
        /// Read content packs at all.
        ///
        /// On by default. ImportWhen=WhenMesAbsent is what stands the import
        /// down when MES is in the world. Set this false to never read packs,
        /// even in a world without MES.
        /// </summary>
        public bool Enabled = true;

        /// <summary>
        /// Cap on how many groups may be adopted.
        ///
        /// This counts GROUPS, not packs, and the difference is larger than
        /// it looks: one pack routinely ships a dozen or more. RCSP Ground
        /// Assault alone is about fifteen, so a modlist of twenty current
        /// packs lands somewhere near three hundred.
        ///
        /// 400 therefore clears any realistic list. It is a cap rather than
        /// no cap because every imported rule is evaluated on every
        /// scheduler pass - a few hundred is free, a few thousand is not,
        /// and a runaway definition set should cost you a log line rather
        /// than the tick rate.
        /// </summary>
        public int MaxImported = 400;

        /// <summary>
        /// Multiplier on an imported group's weight relative to this mod's
        /// own rules. Below 1 because a pack usually ships many groups and
        /// would otherwise crowd out everything shipped here.
        /// </summary>
        public float WeightScale = 0.6f;

        /// <summary>Prefix on every imported rule name, so they are obvious in /hope status.</summary>
        public string NamePrefix = "MES_";

        /// <summary>
        /// Import groups the pack marked admin-spawn-only. Off by default:
        /// the pack author flagged those as not for ordinary play, and
        /// there is no reason to overrule them.
        /// </summary>
        public bool IncludeAdminOnly = false;

        /// <summary>
        /// Read a pack's behaviour and autopilot profiles for its flight
        /// envelope - the speeds and altitudes it was written for.
        ///
        /// On by default because using the author's numbers is almost
        /// always better than using this mod's guesses. Turn it off to
        /// make every import fly on this mod's defaults instead, which is
        /// the right move if a pack's envelope turns out to be tuned for
        /// an AI that is not running.
        /// </summary>
        public bool ReadBehaviours = true;

        /// <summary>Subtype fragments to skip. Case-insensitive substring match.</summary>
        [XmlArray("Exclude")]
        [XmlArrayItem("Match")]
        public List<string> Exclude = new List<string>();

        // ==============================================================
        //  LIVING WITH MES RATHER THAN INSTEAD OF IT
        //
        //  The import exists so a content pack works with NO MES
        //  installed. When MES IS installed, the same import is a problem:
        //  both frameworks read the same spawn groups and both spawn them,
        //  which a live world showed as roughly double the pack traffic.
        //
        //  Until now the mod DETECTED that and printed a warning telling
        //  the player to go and edit the config. That is a fix somebody
        //  has to perform, which means most people live with the bug.
        // ==============================================================

        /// <summary>
        /// When to import a pack's spawn groups as this mod's own rules.
        ///
        /// WhenMesAbsent is the default and the whole point: the import is
        /// a STAND-IN for MES, so it should stand down when the real thing
        /// is present. Always keeps the old behaviour for anybody who
        /// deliberately wants both spawning.
        /// </summary>
        public MesImportWhen ImportWhen = MesImportWhen.WhenMesAbsent;

        /// <summary>
        /// Never restock, reprice or relabel a station MES spawned.
        ///
        /// This one was a live bug rather than a preference. The economy
        /// adopts any store block within StoreScanRadius that this mod did
        /// not place, which is how it folds vanilla economy stations into
        /// one market - and an MES station qualifies. Another spawner's
        /// content is not ours to take over.
        /// </summary>
        public bool LeaveMesStationsAlone = true;

        /// <summary>
        /// Honour the spawn-group blacklist a server owner set up in MES.
        ///
        /// Somebody who banned a group in MES meant they did not want it in
        /// their world, not that they did not want MES to be the one
        /// spawning it.
        /// </summary>
        public bool RespectMesBlacklist = true;

        /// <summary>
        /// When MES is present, ask IT to spawn pack content rather than
        /// spawning this mod's downgraded copy.
        ///
        /// The import is spawn groups only - not behaviour, manipulation or
        /// spawn-condition profiles - so a pack spawned by this mod is a
        /// lesser version of itself. If MES is right there, it can do the
        /// job properly.
        /// </summary>
        public bool SpawnPacksThroughMes = true;

        /// <summary>
        /// Tell MES where this mod's stations are, as Known Player
        /// Locations, so its encounters know the frontier has places in it.
        /// </summary>
        public bool ShareStationsWithMes = true;

        /// <summary>Minutes a shared station stays known to MES before it
        /// has to be re-registered. Re-registered on a slow timer, so this
        /// only decides how long a demolished station lingers.</summary>
        public int ShareMinutes = 120;

        public MesImportSettings() { }

        public void Sanitize()
        {
            if (MaxImported < 0) MaxImported = 0;
            if (MaxImported > 2000) MaxImported = 2000;
            if (WeightScale < 0f) WeightScale = 0f;
            if (WeightScale > 10f) WeightScale = 10f;
            if (NamePrefix == null) NamePrefix = "";
            if (Exclude == null) Exclude = new List<string>();
            if (ShareMinutes < 5) ShareMinutes = 5;
            if (ShareMinutes > 10080) ShareMinutes = 10080;
        }
    }

    /// <summary>When the pack import runs.</summary>
    public enum MesImportWhen
    {
        /// <summary>Only when MES is not installed. The default: the import
        /// is a stand-in, and stands down when the real thing is here.</summary>
        WhenMesAbsent = 0,

        /// <summary>Always, whether or not MES is installed. The pre-v0.44
        /// behaviour, and roughly double the pack traffic.</summary>
        Always = 1,

        /// <summary>Never. This mod's own 75 rules only.</summary>
        Never = 2
    }

    /// <summary>
    /// The coexistence decisions, kept apart from the conversion because
    /// they answer a different question: not "what does this group mean"
    /// but "who should be the one to act on it".
    ///
    /// PURE, so every one of them is a truth table a harness can hold.
    /// GameBridge owns the MES API itself; nothing here knows it exists.
    /// </summary>
    public static class MesLink
    {
        /// <summary>Should the pack import run at all?</summary>
        public static bool ShouldImport(MesImportWhen when, bool enabled, bool mesPresent)
        {
            if (!enabled) return false;
            switch (when)
            {
                case MesImportWhen.Never: return false;
                case MesImportWhen.Always: return true;
                default: return !mesPresent;
            }
        }

        /// <summary>
        /// Should this mod adopt other mods' hulls into its own rules?
        ///
        /// Import standing down is not enough. Discovery uses Pattern=* on
        /// every eligible rule, so a world with MES (and its packs) still
        /// spawned those prefabs here. MES then starts RivalAI / inhibitors
        /// from the blocks on the hull, while this mod writes LinearVelocity.
        /// Two pilots, one grid. Auto-adopt is a stand-in for "the pack is
        /// not being spawned by anyone", and it stands down with the import.
        /// </summary>
        public static bool ShouldAdoptModPrefabs(bool autoAdopt, bool mesPresent)
        {
            return autoAdopt && !mesPresent;
        }

        public static string ExplainAdopt(bool autoAdopt, bool mesPresent)
        {
            if (!autoAdopt)
                return "Prefab auto-adopt is off (AutoAdoptModPrefabs false).";
            return mesPresent
                ? "MES is present, so prefab auto-adopt stood down. Pack hulls keep " +
                  "their RivalAI remotes and suppressor blocks; spawning them here " +
                  "puts two pilots on one grid."
                : "MES is not installed, so this mod may adopt other mods' hulls.";
        }

        /// <summary>
        /// May this mod keep flying a live encounter now that MES is here?
        ///
        /// Authored (non-Discovered) hulls on this mod's own rules: yes.
        /// Imported pack rules, or a PrefabName that is not on the authored
        /// list (an adoption from a previous load): no. MES will fly those.
        /// </summary>
        public static bool PrefabIsOursToFly(bool mesPresent, bool ruleImported,
                                             string prefabName, List<PrefabChoice> prefabs)
        {
            if (!mesPresent) return true;
            if (ruleImported) return false;
            if (string.IsNullOrEmpty(prefabName)) return true;
            if (prefabs == null || prefabs.Count == 0) return true;

            bool anyAuthored = false;
            for (int i = 0; i < prefabs.Count; i++)
            {
                var c = prefabs[i];
                if (c == null || c.Discovered) continue;
                anyAuthored = true;
                if (string.Equals(c.Name, prefabName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return !anyAuthored;
        }

        /// <summary>Why the import did or did not run, for the log and for
        /// /hope mes. A decision nobody can see is a decision that gets
        /// reported as a bug.</summary>
        public static string ExplainImport(MesImportWhen when, bool enabled, bool mesPresent)
        {
            if (!enabled)
                return "Pack import is off (Mes/Enabled false).";

            switch (when)
            {
                case MesImportWhen.Never:
                    return "Pack import is set to Never.";

                case MesImportWhen.Always:
                    return mesPresent
                        ? "Pack import is set to Always and MES is installed, so both " +
                          "frameworks will spawn these groups. Expect double the pack traffic."
                        : "Pack import is set to Always. MES is not installed, so this mod " +
                          "is the only thing spawning pack content.";

                default:
                    return mesPresent
                        ? "MES is installed, so the pack import stood down and left the " +
                          "packs to it. This mod still runs its own 75 rules, on hulls " +
                          "it authored - not on pack prefabs."
                        : "MES is not installed, so this mod imported the packs itself.";
            }
        }

        /// <summary>
        /// May the economy adopt this store block?
        ///
        /// Fails CLOSED on the MES question: if we were told a grid is
        /// MES's, it is MES's. The cost of wrongly leaving a station alone
        /// is one unstocked shop; the cost of wrongly taking one over is
        /// somebody else's content quietly repriced.
        /// </summary>
        public static bool MayAdoptStore(bool leaveMesAlone, bool gridIsMesSpawned)
        {
            if (!leaveMesAlone) return true;
            return !gridIsMesSpawned;
        }

        /// <summary>Is this spawn group banned on MES's side?</summary>
        public static bool BlacklistedByMes(string subtype, List<string> blacklist, bool respect)
        {
            if (!respect) return false;
            if (blacklist == null || blacklist.Count == 0) return false;
            if (string.IsNullOrEmpty(subtype)) return false;

            for (int i = 0; i < blacklist.Count; i++)
                if (string.Equals(blacklist[i], subtype, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>
        /// Should this particular spawn be handed to MES instead of done
        /// here?
        ///
        /// Only pack content, only when MES is actually connected, and only
        /// when asked for. This mod's OWN rules are never handed over - they
        /// are the thing it is for, and MES has never heard of them.
        /// </summary>
        public static bool SpawnThroughMes(bool spawnThroughMes, bool mesApiReady,
                                           bool ruleCameFromAPack)
        {
            return spawnThroughMes && mesApiReady && ruleCameFromAPack;
        }

        /// <summary>Did this rule come from a pack? Decided by the prefix
        /// the import stamps on, which is the only durable mark - a rule
        /// survives into a saved config where nothing else remembers.</summary>
        public static bool CameFromAPack(string ruleName, string namePrefix)
        {
            if (string.IsNullOrEmpty(ruleName)) return false;
            if (string.IsNullOrEmpty(namePrefix)) return false;
            return ruleName.StartsWith(namePrefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The spawn group behind an imported rule, recovered from
        /// the rule name. MES speaks in group subtypes, not our rule names.</summary>
        public static string GroupBehind(string ruleName, string namePrefix)
        {
            if (!CameFromAPack(ruleName, namePrefix)) return null;
            string rest = ruleName.Substring(namePrefix.Length);
            return rest.Length == 0 ? null : rest;
        }

        /// <summary>What this mod calls itself when it asks MES to spawn
        /// something, so MES's own logs say where the request came from.</summary>
        public const string SpawnProfileId = "HopelessEncounters";
    }

    /// <summary>
    /// The parser and the mapping. Pure static functions over strings.
    /// </summary>
    public static class MesImport
    {
        /// <summary>The marker every MES spawn group carries.</summary>
        public const string Marker = "[Modular Encounters SpawnGroup]";

        // Tags this mod can actually act on. Anything outside this set is
        // reported as ignored rather than quietly dropped.
        private static readonly string[] Understood = {
            "SpaceCargoShip", "LunarCargoShip", "AtmosphericCargoShip",
            "GravityCargoShip", "SpaceRandomEncounter", "PlanetaryInstallation",
            "BossEncounterSpace", "BossEncounterAtmo", "BossEncounterAny",
            "CreatureSpawn", "DroneEncounter", "StaticEncounter",
            "FactionOwner", "FactionOverride",
            "MinDroneDistance", "MaxDroneDistance",
            "MinCreatureCount", "MaxCreatureCount",
            "MinCreatureDistance", "MaxCreatureDistance",
            "AdminSpawnOnly", "UniqueEncounter", "BotProfiles",

            // v0.41.0. Measured against the ACI pack (160 groups): these
            // were the tags being dropped that actually changed what a
            // player would see. SandboxVariables alone appears on 139 of
            // the 160, and ignoring it is why an imported pack arrived
            // with its whole progression unlocked at once.
            "SandboxVariables", "FalseSandboxVariables",
            "MinGravity", "MaxGravity", "MinAirDensity", "MaxAirDensity",
            "RivalAiSpaceSpawn", "RivalAiAtmosphericSpawn", "RivalAiAnySpawn",
            "UsePlayerFactionReputation", "MinimumReputation", "MaximumReputation",
            "SpaceCargoShipChance", "RandomEncounterChance", "BossEncounterChance",
            "ReplenishSystems", "ForceStaticGrid",
            "RequireAllMods", "ExcludeAllMods"
        };

        /// <summary>Is this description a content-pack spawn group?</summary>
        public static bool IsMesGroup(string description)
        {
            if (string.IsNullOrEmpty(description)) return false;

            // Whitespace-tolerant: packs indent the block freely, and some
            // write the marker with the words spaced differently.
            return description.IndexOf("Modular Encounters SpawnGroup",
                                       StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Pull every [Key:Value] out of a description.
        ///
        /// Keys repeat legitimately - a group lists BotProfiles once per
        /// bot it wants - so this returns a list of pairs rather than a
        /// dictionary, and the readers below decide whether they want the
        /// first, the last, or all of them.
        /// </summary>
        public static List<KeyValuePair<string, string>> ParseTags(string description)
        {
            var tags = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrEmpty(description)) return tags;

            int i = 0;
            while (i < description.Length)
            {
                int open = description.IndexOf('[', i);
                if (open < 0) break;

                int close = description.IndexOf(']', open + 1);
                if (close < 0) break;

                string body = description.Substring(open + 1, close - open - 1).Trim();
                i = close + 1;
                if (body.Length == 0) continue;

                int colon = body.IndexOf(':');
                if (colon < 0)
                {
                    tags.Add(new KeyValuePair<string, string>(body, ""));
                    continue;
                }

                string key = body.Substring(0, colon).Trim();
                string val = body.Substring(colon + 1).Trim();
                if (key.Length > 0)
                    tags.Add(new KeyValuePair<string, string>(key, val));
            }
            return tags;
        }

        public static string First(List<KeyValuePair<string, string>> tags, string key)
        {
            for (int i = 0; i < tags.Count; i++)
                if (string.Equals(tags[i].Key, key, StringComparison.OrdinalIgnoreCase))
                    return tags[i].Value;
            return null;
        }

        public static bool Flag(List<KeyValuePair<string, string>> tags, string key)
        {
            string v = First(tags, key);
            if (v == null) return false;

            // A bare [Tag] with no value means true in this dialect.
            if (v.Length == 0) return true;
            return string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
        }

        public static double Number(List<KeyValuePair<string, string>> tags, string key,
                                    double fallback)
        {
            string v = First(tags, key);
            if (string.IsNullOrEmpty(v)) return fallback;

            double d;
            return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)
                ? d : fallback;
        }

        /// <summary>
        /// An upper bound out of a tag, where MES's -1 means unbounded.
        /// </summary>
        public static double Ceiling(List<KeyValuePair<string, string>> tags, string key)
        {
            double v = Number(tags, key, double.MaxValue);
            return v < 0.0 ? double.MaxValue : v;
        }

        /// <summary>
        /// A lower bound, where a negative is just as meaningless and
        /// reads as "no floor".
        /// </summary>
        public static double Floor(List<KeyValuePair<string, string>> tags, string key)
        {
            double v = Number(tags, key, 0.0);
            return v < 0.0 ? 0.0 : v;
        }

        /// <summary>Was this tag present at all, whatever its value?</summary>
        public static bool Has(List<KeyValuePair<string, string>> tags, string key)
        {
            if (tags == null) return false;
            for (int i = 0; i < tags.Count; i++)
                if (string.Equals(tags[i].Key, key, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>
        /// Every value a tag carries, split on commas.
        ///
        /// MES allows both repetition and comma lists for the same tag,
        /// and packs use both - sometimes in the same file - so this
        /// flattens the two into one list rather than choosing a side.
        /// </summary>
        public static List<string> Values(List<KeyValuePair<string, string>> tags, string key)
        {
            var found = new List<string>();
            if (tags == null) return found;

            for (int i = 0; i < tags.Count; i++)
            {
                if (!string.Equals(tags[i].Key, key, StringComparison.OrdinalIgnoreCase)) continue;

                string raw = tags[i].Value ?? "";
                string[] parts = raw.Split(',');
                for (int p = 0; p < parts.Length; p++)
                {
                    string v = parts[p].Trim();
                    if (v.Length > 0 && !found.Contains(v)) found.Add(v);
                }
            }
            return found;
        }

        /// <summary>
        /// A pack's variable name turned into one of this mod's flags.
        ///
        /// Prefixed, so a pack cannot collide with this mod's own story
        /// flags - "boss_hullbreaker_found" belongs to this mod and a pack
        /// setting something of the same name must not open that chapter.
        /// </summary>
        public static string FlagName(string sandboxVariable)
        {
            if (string.IsNullOrEmpty(sandboxVariable)) return "";

            var sb = new StringBuilder("pack_");
            string v = sandboxVariable.Trim().ToLowerInvariant();

            for (int i = 0; i < v.Length; i++)
            {
                char c = v[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) sb.Append(c);
                else if (c == '-' || c == '_' || c == ' ') sb.Append('_');
            }

            string result = sb.ToString();
            return result.Length > 5 ? result : "";      // "pack_" and nothing else
        }

        /// <summary>Workshop ids out of a list of strings. Junk is dropped.</summary>
        public static List<ulong> Ids(List<string> values)
        {
            var ids = new List<ulong>();
            if (values == null) return ids;

            for (int i = 0; i < values.Count; i++)
            {
                ulong id;
                if (ulong.TryParse(values[i].Trim(), out id) && id != 0 && !ids.Contains(id))
                    ids.Add(id);
            }
            return ids;
        }

        public static int Count(List<KeyValuePair<string, string>> tags, string key)
        {
            int n = 0;
            for (int i = 0; i < tags.Count; i++)
                if (string.Equals(tags[i].Key, key, StringComparison.OrdinalIgnoreCase)) n++;
            return n;
        }

        /// <summary>
        /// Turn one group into a rule, or explain why not.
        ///
        /// Never throws and never returns null: a group that cannot be used
        /// comes back with Skipped set and a reason in it, because "it did
        /// not appear" is a question somebody will ask.
        /// </summary>
        public static MesConversion Convert(MesGroup group, MesImportSettings cfg)
        {
            var result = new MesConversion();
            if (group == null) { result.Skipped = "null group"; return result; }

            result.Subtype = group.Subtype ?? "";
            if (cfg == null) cfg = new MesImportSettings();

            if (!IsMesGroup(group.Description))
            {
                result.Skipped = "not a content-pack group";
                return result;
            }

            if (group.Prefabs == null || group.Prefabs.Count == 0)
            {
                result.Skipped = "the group names no prefabs";
                return result;
            }

            var tags = ParseTags(group.Description);

            // The pack author's own judgement, respected.
            if (Flag(tags, "AdminSpawnOnly") && !cfg.IncludeAdminOnly)
            {
                result.Skipped = "marked AdminSpawnOnly by the pack";
                return result;
            }

            for (int i = 0; i < cfg.Exclude.Count; i++)
            {
                string ex = cfg.Exclude[i];
                if (string.IsNullOrEmpty(ex)) continue;
                if (result.Subtype.IndexOf(ex, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    result.Skipped = "excluded by config ('" + ex + "')";
                    return result;
                }
            }

            // ---- what KIND of thing is it -----------------------------
            //
            // The spawn-type tags are the load-bearing ones: they decide
            // environment, whether it sits or moves, and whether it is a
            // landmark. Everything else only tunes.

            var rule = new EncounterRule();
            rule.Name = (cfg.NamePrefix ?? "") + result.Subtype;
            rule.Imported = true;

            bool space = Flag(tags, "SpaceCargoShip")
                      || Flag(tags, "SpaceRandomEncounter")
                      || Flag(tags, "BossEncounterSpace")
                      || Flag(tags, "RivalAiSpaceSpawn");

            bool planet = Flag(tags, "AtmosphericCargoShip")
                       || Flag(tags, "GravityCargoShip")
                       || Flag(tags, "LunarCargoShip")
                       || Flag(tags, "PlanetaryInstallation")
                       || Flag(tags, "BossEncounterAtmo")
                       || Flag(tags, "RivalAiAtmosphericSpawn");

            // CreatureSpawn carries no environment tag of its own - a
            // pack declares WHERE its infantry appears through the group
            // that calls them, not on the infantry group. So it counts as
            // its own spawn type and lands anywhere.
            bool anywhere = Flag(tags, "BossEncounterAny")
                         || Flag(tags, "DroneEncounter")
                         || Flag(tags, "StaticEncounter")
                         || Flag(tags, "CreatureSpawn")
                         || Flag(tags, "RivalAiAnySpawn");

            if (space && planet) { rule.Environment = Environment.Any; Note(result, "SpaceCargoShip+Atmospheric -> Any"); }
            else if (space) { rule.Environment = Environment.Space; Note(result, "space spawn type"); }
            else if (planet) { rule.Environment = Environment.Planet; Note(result, "planetary spawn type"); }
            else if (anywhere) { rule.Environment = Environment.Any; Note(result, "any-environment spawn type"); }
            else
            {
                result.Skipped = "no spawn type this mod recognises";
                return result;
            }

            // GRAVITY AND AIR OVERRULE THE SPAWN TYPE, and they have to.
            //
            // A pack routinely tags a group AtmosphericCargoShip and then
            // gates it on MaxGravity 0.1 - meaning "in the thin edge of a
            // gravity well", which for this mod's purposes is space. Taking
            // the spawn type at face value put those encounters on the
            // ground. 125 of ACI's 160 groups carry these numbers.
            bool hasGravity = Has(tags, "MaxGravity") || Has(tags, "MinGravity");
            bool hasAir = Has(tags, "MaxAirDensity") || Has(tags, "MinAirDensity");

            if (hasGravity || hasAir)
            {
                // NEGATIVE MEANS NO LIMIT, not zero.
                //
                // MES writes -1 for "unbounded" and 68 of ACI's 160 groups
                // use it on MaxAirDensity. Reading -1 as a ceiling of minus
                // one would class a planetary outpost - gravity 0.8, air
                // 0.6, air ceiling unbounded - as a SPACE encounter and put
                // an air base in orbit. It survived here only because the
                // gravity axis happened to disagree, which is luck rather
                // than correctness.
                double maxGravity = Ceiling(tags, "MaxGravity");
                double maxAir = Ceiling(tags, "MaxAirDensity");
                double minGravity = Floor(tags, "MinGravity");
                double minAir = Floor(tags, "MinAirDensity");

                // Effectively no gravity and no air: space, whatever it
                // called itself.
                if (maxGravity <= 0.15 && maxAir <= 0.15 &&
                    rule.Environment != Environment.Space)
                {
                    rule.Environment = Environment.Space;
                    Note(result, "MaxGravity " + maxGravity.ToString("F2") +
                                 " / MaxAirDensity " + maxAir.ToString("F2") +
                                 " -> space, overruling the spawn type");
                }
                // Demands real gravity or real air: a planet.
                else if ((minGravity >= 0.2 || minAir >= 0.2) &&
                         rule.Environment != Environment.Planet)
                {
                    rule.Environment = Environment.Planet;
                    Note(result, "MinGravity " + minGravity.ToString("F2") +
                                 " / MinAirDensity " + minAir.ToString("F2") +
                                 " -> planetary, overruling the spawn type");
                }
            }

            bool creature = Flag(tags, "CreatureSpawn");
            bool installation = Flag(tags, "PlanetaryInstallation") || Flag(tags, "StaticEncounter");
            bool cargo = Flag(tags, "SpaceCargoShip") || Flag(tags, "AtmosphericCargoShip")
                      || Flag(tags, "GravityCargoShip") || Flag(tags, "LunarCargoShip");

            // ---- creature groups are people, not grids -----------------
            //
            // A CreatureSpawn group spawns bots at a point. This mod has
            // personnel, so the count carries over - but the pack asked for
            // combat bots from a framework we do not have, and ours only
            // walk. Downgraded, loudly.
            if (creature)
            {
                int lo = (int)Number(tags, "MinCreatureCount", 1);
                int hi = (int)Number(tags, "MaxCreatureCount", lo);
                rule.Personnel = hi > lo ? hi : lo;
                if (rule.Personnel < 1) rule.Personnel = 1;

                rule.Prefabs = new List<PrefabChoice>();
                for (int i = 0; i < group.Prefabs.Count; i++)
                    rule.Prefabs.Add(new PrefabChoice(group.Prefabs[i]));

                Note(result, "MinCreatureCount/MaxCreatureCount -> " + rule.Personnel + " personnel");

                if (Count(tags, "BotProfiles") > 0)
                    result.Downgraded.Add(
                        "asked for " + Count(tags, "BotProfiles") + " scripted combat bot(s); " +
                        "this mod has only the vanilla walking astronaut, which does not fight");
            }
            else
            {
                rule.Prefabs = new List<PrefabChoice>();
                for (int i = 0; i < group.Prefabs.Count; i++)
                    rule.Prefabs.Add(new PrefabChoice(group.Prefabs[i]));
            }

            // ---- how it behaves ---------------------------------------

            if (installation)
            {
                rule.SpawnStatic = true;
                rule.LifetimeSeconds = 0.0;          // a landmark
                rule.DespawnDistance = 9000.0;
                Note(result, "installation -> static and permanent");
            }
            else if (cargo)
            {
                // A cargo ship that moves. The group's own Speed is the
                // pack author's intent, so it is used when they gave one.
                double speed = group.Speed > 0.0 ? group.Speed : 25.0;

                if (rule.Environment == Environment.Planet)
                {
                    // Planetside, a moving thing has to fly or drive. Flying
                    // is the safer default: this mod cannot tell from a tag
                    // whether the hull has wheels, and a flyer that should
                    // have been a rover merely looks unusual, while a rover
                    // that should have been a flyer sits in a field.
                    rule.FlightAltitudeMin = 220.0;
                    rule.FlightAltitudeMax = 700.0;
                    Note(result, "planetary cargo ship -> airborne at 220-700m");
                }

                rule.DriftSpeedMin = speed * 0.7;
                rule.DriftSpeedMax = speed;
                rule.LifetimeSeconds = 3600.0;
                Note(result, "cargo ship -> moving at " + speed.ToString("F0") + " m/s");
            }
            else if (!creature)
            {
                // A random or boss encounter: sits there, worth finding.
                rule.SpawnStatic = true;
                rule.LifetimeSeconds = 0.0;
                Note(result, "encounter -> static landmark");
            }

            // ---- ownership --------------------------------------------

            string owner = First(tags, "FactionOwner") ?? First(tags, "FactionOverride");
            if (!string.IsNullOrEmpty(owner))
            {
                rule.Faction = owner.Trim().ToUpperInvariant();
                Note(result, "FactionOwner:" + rule.Faction);
            }
            else if (group.IsPirate)
            {
                rule.Faction = "SPRT";
                Note(result, "IsPirate -> SPRT");
            }

            // ---- pacing -----------------------------------------------

            rule.Weight = group.Frequency > 0f
                ? group.Frequency * cfg.WeightScale
                : cfg.WeightScale;

            if (Flag(tags, "DroneEncounter"))
            {
                double lo = Number(tags, "MinDroneDistance", 0.0);
                double hi = Number(tags, "MaxDroneDistance", 0.0);
                if (hi > lo && lo > 0.0)
                {
                    rule.MinPlayerDistance = lo;
                    rule.MaxPlayerDistance = hi;
                    Note(result, "MinDroneDistance/MaxDroneDistance -> spawn range");
                }

                // A drone encounter in the pack is reinforcement called by
                // a parent grid. This mod has responses, but wiring one to
                // a pack's trigger is a different feature - so it lands as
                // ordinary ambient content and says so.
                result.Downgraded.Add(
                    "is a drone/reinforcement group; imported as an ordinary ambient " +
                    "encounter, because the trigger that would call it lives in the " +
                    "pack's behaviour files");
            }

            if (Flag(tags, "UniqueEncounter"))
            {
                rule.MaxTotalSpawns = 1;
                Note(result, "UniqueEncounter -> one per world");
            }

            // ---- progression ------------------------------------------
            //
            // THE most valuable thing in this whole importer, by a distance.
            //
            // MES packs gate their content on named world state -
            // SandboxVariables to require, FalseSandboxVariables to forbid -
            // and that is precisely what this mod's flags are. Before
            // v0.41.0 they were dropped, so an imported pack arrived with
            // every chapter unlocked at once: the boss encounter was
            // available in the first five minutes and the escalation the
            // author wrote never happened in order.
            //
            // 139 of ACI's 160 groups carry one of these.
            var required = Values(tags, "SandboxVariables");
            for (int i = 0; i < required.Count; i++)
            {
                string flag = FlagName(required[i]);
                if (flag.Length > 0 && !rule.RequiresFlags.Contains(flag))
                    rule.RequiresFlags.Add(flag);
            }
            if (required.Count > 0)
                Note(result, "SandboxVariables -> requires flag(s) " +
                             string.Join(", ", rule.RequiresFlags.ToArray()));

            var forbidden = Values(tags, "FalseSandboxVariables");
            for (int i = 0; i < forbidden.Count; i++)
            {
                string flag = FlagName(forbidden[i]);
                if (flag.Length > 0 && !rule.BlockedByFlags.Contains(flag))
                    rule.BlockedByFlags.Add(flag);
            }
            if (forbidden.Count > 0)
                Note(result, "FalseSandboxVariables -> blocked by flag(s) " +
                             string.Join(", ", rule.BlockedByFlags.ToArray()));

            // ---- how often --------------------------------------------
            //
            // MES states these as a percentage chance; this mod uses a
            // weight. They are not the same thing, so this scales rather
            // than pretends: a 10% group ends up a tenth as likely as a
            // 100% one, which is the part that matters.
            double chance = Number(tags, "SpaceCargoShipChance", 0.0);
            if (chance <= 0.0) chance = Number(tags, "RandomEncounterChance", 0.0);
            if (chance <= 0.0) chance = Number(tags, "BossEncounterChance", 0.0);

            if (chance > 0.0 && chance < 100.0)
            {
                rule.Weight *= (float)(chance / 100.0);
                Note(result, "chance " + chance.ToString("F0") + "% -> weight " +
                             rule.Weight.ToString("F2"));
            }

            // ---- standing ---------------------------------------------
            //
            // A pack that only sends a faction after you once your standing
            // with it is low is describing something this mod already has.
            // The numbers are on the same -1500..1500 scale.
            if (Flag(tags, "UsePlayerFactionReputation") && rule.Faction.Length > 0)
            {
                bool gated = false;
                if (Has(tags, "MinimumReputation"))
                {
                    rule.MinStanding = (int)Number(tags, "MinimumReputation", -1500.0);
                    gated = true;
                }
                if (Has(tags, "MaximumReputation"))
                {
                    rule.MaxStanding = (int)Number(tags, "MaximumReputation", 1500.0);
                    gated = true;
                }

                if (gated)
                    Note(result, "reputation " + rule.MinStanding + " to " +
                                 rule.MaxStanding + " with " + rule.Faction);
            }

            // ---- arrives working, or arrives as scrap ------------------
            if (Flag(tags, "ReplenishSystems"))
            {
                rule.Provision = "Armed";
                Note(result, "ReplenishSystems -> arrives fuelled and loaded");
            }

            if (Flag(tags, "ForceStaticGrid") && !rule.SpawnStatic)
            {
                rule.SpawnStatic = true;
                Note(result, "ForceStaticGrid -> static");
            }

            // ---- content gates ----------------------------------------
            var needMods = Ids(Values(tags, "RequireAllMods"));
            for (int i = 0; i < needMods.Count; i++)
                if (!rule.RequiresMods.Contains(needMods[i])) rule.RequiresMods.Add(needMods[i]);
            if (needMods.Count > 0)
                Note(result, "RequireAllMods -> " + needMods.Count + " workshop gate(s)");

            var blockMods = Ids(Values(tags, "ExcludeAllMods"));
            for (int i = 0; i < blockMods.Count; i++)
                if (!rule.BlockedByMods.Contains(blockMods[i])) rule.BlockedByMods.Add(blockMods[i]);
            if (blockMods.Count > 0)
                Note(result, "ExcludeAllMods -> " + blockMods.Count + " workshop block(s)");

            // ---- everything we saw and could not use -------------------

            var seen = new List<string>();
            for (int i = 0; i < tags.Count; i++)
            {
                string k = tags[i].Key;
                if (k.IndexOf("Modular", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (seen.Contains(k)) continue;
                seen.Add(k);

                bool known = false;
                for (int u = 0; u < Understood.Length; u++)
                    if (string.Equals(k, Understood[u], StringComparison.OrdinalIgnoreCase))
                    { known = true; break; }

                if (!known) result.Ignored.Add(k);
            }

            result.Rule = rule;
            return result;
        }

        // ==============================================================
        //  Behaviour and autopilot profiles
        //
        //  A pack's spawn group names a BEHAVIOUR, and that behaviour
        //  names one or more AUTOPILOT profiles. The autopilot is where
        //  the numbers live - speeds, altitudes, whether it flies level -
        //  and those numbers are the pack author's actual intent rather
        //  than a default this mod invented.
        //
        //  So this reads them. It does NOT read the behaviour's AI: the
        //  trigger groups, the weapon system, the target selection and
        //  the strafing patterns that make a RivalAI ship fight the way
        //  it does are not reproduced and are not reproducible here.
        //  What is taken is the flight envelope.
        //
        //  The difference in practice: without this, an imported planetary
        //  freighter flew at whatever this mod guessed. With it, it flies
        //  at the speed and altitude the pack was written for.
        // ==============================================================

        /// <summary>The marker on a behaviour or autopilot profile.</summary>
        public static bool IsBehaviourProfile(string description)
        {
            if (string.IsNullOrEmpty(description)) return false;
            return description.IndexOf("RivalAI", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>The flight envelope a pack asked for. Zeroes mean "not stated".</summary>
        public class MesEnvelope
        {
            public double MinSpeed;
            public double MaxSpeed;
            public double MinAltitude;
            public double IdealAltitude;
            public bool FlyLevel;
            public bool HoverMode;

            /// <summary>True when anything at all was read.</summary>
            public bool Any
            {
                get { return MaxSpeed > 0.0 || IdealAltitude > 0.0 || MinAltitude > 0.0; }
            }
        }

        /// <summary>Read an autopilot profile's flight envelope.</summary>
        public static MesEnvelope ReadEnvelope(string autopilotDescription)
        {
            var env = new MesEnvelope();
            if (!IsBehaviourProfile(autopilotDescription)) return env;

            var t = ParseTags(autopilotDescription);
            env.MinSpeed = Number(t, "IdealMinSpeed", 0.0);
            env.MaxSpeed = Number(t, "IdealMaxSpeed", 0.0);
            env.MinAltitude = Number(t, "MinimumPlanetAltitude", 0.0);
            env.IdealAltitude = Number(t, "IdealPlanetAltitude", 0.0);
            env.FlyLevel = Flag(t, "FlyLevelWithGravity");
            env.HoverMode = Flag(t, "UseSurfaceHoverThrustMode");
            return env;
        }

        /// <summary>Which autopilot profiles a behaviour points at, in order.</summary>
        public static List<string> AutopilotsOf(string behaviourDescription)
        {
            var names = new List<string>();
            if (!IsBehaviourProfile(behaviourDescription)) return names;

            var t = ParseTags(behaviourDescription);
            string[] keys = { "AutopilotData", "SecondaryAutopilotData", "TertiaryAutopilotData" };

            for (int k = 0; k < keys.Length; k++)
            {
                for (int i = 0; i < t.Count; i++)
                {
                    if (!string.Equals(t[i].Key, keys[k], StringComparison.OrdinalIgnoreCase))
                        continue;
                    string v = (t[i].Value ?? "").Trim();
                    if (v.Length > 0 && !names.Contains(v)) names.Add(v);
                }
            }
            return names;
        }

        /// <summary>
        /// Apply a behaviour to a rule that has already been converted.
        ///
        /// The lookup is profile subtype -> description, so this stays
        /// pure: the caller does the finding, this does the reading.
        /// </summary>
        public static void ApplyBehaviour(EncounterRule rule, string behaviourName,
                                          Dictionary<string, string> profiles,
                                          MesConversion result)
        {
            if (rule == null || result == null) return;
            if (string.IsNullOrEmpty(behaviourName) || profiles == null) return;

            string behaviourDesc;
            if (!profiles.TryGetValue(behaviourName, out behaviourDesc) ||
                !IsBehaviourProfile(behaviourDesc))
            {
                result.Downgraded.Add(
                    "names behaviour '" + behaviourName + "', which is not in this world - " +
                    "flying on this mod's defaults instead");
                return;
            }

            var btags = ParseTags(behaviourDesc);
            string archetype = First(btags, "BehaviorName");

            // The AI itself. Named so the report can say what was lost,
            // because the name is the only part of it that survives.
            result.Downgraded.Add(
                "uses the '" + (string.IsNullOrEmpty(archetype) ? "unnamed" : archetype) +
                "' behaviour; its combat AI, triggers and weapon handling are not " +
                "reproduced - only its flight envelope");

            if (!string.IsNullOrEmpty(First(btags, "WeaponSystem")))
                result.Downgraded.Add(
                    "is armed by the pack's weapon system; its turrets will still fire " +
                    "on their own, but it will not manoeuvre to use them");

            // The part that IS usable: the first autopilot profile that
            // states an envelope.
            var autos = AutopilotsOf(behaviourDesc);
            for (int i = 0; i < autos.Count; i++)
            {
                string autoDesc;
                if (!profiles.TryGetValue(autos[i], out autoDesc)) continue;

                var env = ReadEnvelope(autoDesc);
                if (!env.Any) continue;

                ApplyEnvelope(rule, env, result, autos[i]);
                return;
            }

            if (autos.Count > 0)
                result.Downgraded.Add(
                    "its autopilot profile(s) could not be read; using this mod's defaults");
        }

        /// <summary>Put a pack's own speeds and altitudes onto a rule.</summary>
        public static void ApplyEnvelope(EncounterRule rule, MesEnvelope env,
                                         MesConversion result, string profileName)
        {
            if (rule == null || env == null || !env.Any) return;

            if (env.MaxSpeed > 0.0)
            {
                // Capped at the game's own limit; packs write 100 as a
                // shorthand for "as fast as it likes", which for an
                // encounter this mod is flying is far too fast to read as
                // anything but a blur.
                double top = env.MaxSpeed > 80.0 ? 80.0 : env.MaxSpeed;
                double bottom = env.MinSpeed > 0.0 && env.MinSpeed < top
                    ? env.MinSpeed : top * 0.6;

                rule.DriftSpeedMin = bottom;
                rule.DriftSpeedMax = top;
                Note(result, profileName + " -> " + bottom.ToString("F0") + "-" +
                             top.ToString("F0") + " m/s");
            }

            // Altitudes only mean something on a planet.
            if (rule.Environment != Environment.Space && env.IdealAltitude > 0.0)
            {
                double ideal = env.IdealAltitude;
                double floor = env.MinAltitude > 0.0 ? env.MinAltitude : ideal * 0.6;

                // A hover profile sitting a few metres off the deck is a
                // ground-hugging transport, not a flyer. Below the
                // altitude floor this mod can hold, it becomes a ground
                // vehicle if its hull can take it and a low flyer if not -
                // and the sanitizer settles which, since it knows the
                // rules this mod will actually accept.
                if (env.HoverMode && ideal < 50.0)
                {
                    rule.FlightAltitudeMin = 0.0;
                    rule.FlightAltitudeMax = 0.0;
                    rule.GroundVehicle = true;
                    Note(result, profileName + " hovers at " + ideal.ToString("F0") +
                                 "m -> driven on the ground instead");
                }
                else
                {
                    rule.FlightAltitudeMin = floor < 50.0 ? 50.0 : floor;
                    rule.FlightAltitudeMax = ideal < rule.FlightAltitudeMin
                        ? rule.FlightAltitudeMin + 50.0 : ideal;
                    Note(result, profileName + " -> " +
                                 rule.FlightAltitudeMin.ToString("F0") + "-" +
                                 rule.FlightAltitudeMax.ToString("F0") + "m");
                }
            }
        }

        private static void Note(MesConversion c, string what)
        {
            if (!c.Honoured.Contains(what)) c.Honoured.Add(what);
        }

        /// <summary>
        /// Convert a whole world's worth of groups, respecting the cap.
        ///
        /// Sorted by subtype before the cap is applied, so that which
        /// groups make the cut is stable across loads rather than
        /// depending on definition order.
        /// </summary>
        public static List<MesConversion> ConvertAll(List<MesGroup> groups,
                                                     MesImportSettings cfg)
        {
            return ConvertAll(groups, cfg, null);
        }

        /// <summary>
        /// As above, with the world's behaviour profiles available.
        ///
        /// Passing them is what turns an import from "the right hull at a
        /// speed this mod guessed" into "the right hull at the speed the
        /// pack was written for". Everything still works without them.
        /// </summary>
        public static List<MesConversion> ConvertAll(List<MesGroup> groups,
                                                     MesImportSettings cfg,
                                                     Dictionary<string, string> profiles)
        {
            var results = new List<MesConversion>();
            if (groups == null) return results;
            if (cfg == null) cfg = new MesImportSettings();

            var ordered = new List<MesGroup>(groups);
            ordered.Sort(delegate (MesGroup a, MesGroup b)
            {
                string x = a == null ? "" : (a.Subtype ?? "");
                string y = b == null ? "" : (b.Subtype ?? "");
                return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
            });

            int taken = 0;
            for (int i = 0; i < ordered.Count; i++)
            {
                var conv = Convert(ordered[i], cfg);

                // The pack's own flight envelope, where it stated one and
                // where the config has not asked us to ignore behaviours.
                if (conv.Rule != null && profiles != null && cfg.ReadBehaviours &&
                    !string.IsNullOrEmpty(ordered[i].Behaviour))
                    ApplyBehaviour(conv.Rule, ordered[i].Behaviour, profiles, conv);

                if (conv.Rule != null)
                {
                    if (taken >= cfg.MaxImported)
                    {
                        conv.Rule = null;
                        conv.Skipped = "over the MaxImported cap of " + cfg.MaxImported;
                    }
                    else taken++;
                }
                results.Add(conv);
            }
            return results;
        }
    }
}
