using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Content, expressed as data.
    //
    //  Zero game references in this file. Rules key off vanilla spawn
    //  group names, which means every spawn-group mod already on the
    //  workshop is content for this system without writing any code.
    //
    //  Changing behaviour should mean editing XML, not recompiling.
    // ==================================================================

    public enum Environment
    {
        Any = 0,
        Space = 1,      // outside natural gravity
        Planet = 2      // inside natural gravity
    }

    /// <summary>
    /// One prefab a rule may draw, with a relative weight.
    ///
    /// Deliberately shaped so the OLD config format still parses. The name is
    /// element text and the weight is an attribute, so both of these are valid
    /// and mean the same thing when the weight is 1:
    ///
    ///     &lt;Prefab&gt;RE13_WreckedHauler&lt;/Prefab&gt;
    ///     &lt;Prefab Weight="0.2"&gt;RE13_WreckedHauler&lt;/Prefab&gt;
    ///
    /// A v2 config written before weights existed loads unchanged.
    /// </summary>
    public class PrefabChoice
    {
        internal static readonly ulong[] NoIds = new ulong[0];
        internal static readonly string[] NoNames = new string[0];

        /// <summary>Relative weight within this rule's list. 0 removes it.</summary>
        [XmlAttribute("Weight")]
        public float Weight = 1f;

        // ---- content gates ------------------------------------------------
        //
        // These are what let ONE rule carry a vanilla version, a Vanilla+
        // version and a WeaponCore version of the same encounter, and spawn
        // whichever the subscriber actually has installed. The mod is not
        // dependent on any of them; it just declines to spawn a prefab whose
        // blocks are not loaded.

        /// <summary>
        /// Comma-separated workshop ids. ANY one present satisfies it, because
        /// a framework can ship under several ids - WeaponCore alone has a 3.0
        /// and a retired 2.4.
        /// </summary>
        [XmlAttribute("RequiresMods")]
        public string RequiresMods = "";

        /// <summary>Comma-separated workshop ids. ANY one present rules it out.</summary>
        [XmlAttribute("BlockedByMods")]
        public string BlockedByMods = "";

        /// <summary>
        /// Comma-separated block subtypes. ALL must be loaded. More reliable
        /// than a workshop id, because it survives a reupload or a local copy -
        /// the blocks are the thing the prefab actually needs.
        /// </summary>
        [XmlAttribute("RequiresBlocks")]
        public string RequiresBlocks = "";

        /// <summary>
        /// Use this entry only when NOTHING else in the list is available.
        /// The plain-vanilla variant of an encounter is the usual fallback:
        /// mark it and you do not have to enumerate every framework it is not.
        /// </summary>
        [XmlAttribute("Fallback")]
        public bool Fallback = false;

        [XmlText]
        public string Name = "";

        // ---- parsed at Sanitize, evaluated by the director -----------------

        [XmlIgnore] public ulong[] RequiredModIds = NoIds;
        [XmlIgnore] public ulong[] BlockingModIds = NoIds;
        [XmlIgnore] public string[] RequiredBlockNames = NoNames;

        /// <summary>Set by the director after the content scan.</summary>
        [XmlIgnore] public bool Available = true;

        /// <summary>
        /// True for an entry the mod adopted from the world's prefab set
        /// rather than one the author wrote. Not serialized: adoptions are
        /// re-derived on every load, so removing the content that provided
        /// a hull removes the hull, with no edit and no stale entry.
        /// </summary>
        [XmlIgnore] public bool Discovered = false;

        [XmlIgnore]
        public bool HasGates
        {
            get
            {
                return RequiredModIds.Length > 0
                    || BlockingModIds.Length > 0
                    || RequiredBlockNames.Length > 0;
            }
        }

        public PrefabChoice() { }
        public PrefabChoice(string name) { Name = name; }
        public PrefabChoice(string name, float weight) { Name = name; Weight = weight; }

        /// <summary>Turn the CSV attributes into arrays. Called from Sanitize.</summary>
        public void ParseGates()
        {
            RequiredModIds = ParseIds(RequiresMods);
            BlockingModIds = ParseIds(BlockedByMods);
            RequiredBlockNames = ParseNames(RequiresBlocks);
        }

        private static ulong[] ParseIds(string csv)
        {
            if (string.IsNullOrEmpty(csv)) return NoIds;

            var parts = csv.Split(',');
            var list = new List<ulong>();
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t.Length == 0) continue;

                ulong id;
                // A malformed id is dropped rather than throwing. The rule it
                // came from still works; it just loses one gate, and Sanitize
                // records a warning so the typo is visible.
                if (ulong.TryParse(t, out id) && id != 0) list.Add(id);
            }
            return list.Count == 0 ? NoIds : list.ToArray();
        }

        private static string[] ParseNames(string csv)
        {
            if (string.IsNullOrEmpty(csv)) return NoNames;

            var parts = csv.Split(',');
            var list = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t.Length > 0) list.Add(t);
            }
            return list.Count == 0 ? NoNames : list.ToArray();
        }

        /// <summary>True if any entry in the CSV failed to parse as an id.</summary>
        public static bool HasUnparsableId(string csv)
        {
            if (string.IsNullOrEmpty(csv)) return false;
            var parts = csv.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t.Length == 0) continue;
                ulong id;
                if (!ulong.TryParse(t, out id) || id == 0) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// A companion spawned alongside its parent - a bodyguard, a wingman,
    /// or the other side of a battle.
    ///
    /// It names another RULE rather than a prefab, so an escort inherits
    /// that rule's prefab list, faction, beacon and content gates. One
    /// "PirateFighter" rule can therefore be ambient traffic on its own AND
    /// the escort of three different bosses, and gating it out for a missing
    /// mod removes it from all four places at once.
    /// </summary>
    public class EscortSpec
    {
        /// <summary>Rule to draw the escort from.</summary>
        [XmlText]
        public string Rule = "";

        /// <summary>How many. MaxCount below MinCount is coerced up.</summary>
        [XmlAttribute("Min")]
        public int MinCount = 1;

        [XmlAttribute("Max")]
        public int MaxCount = 1;

        /// <summary>Metres from the parent. Wide enough that they do not overlap.</summary>
        [XmlAttribute("MinRange")]
        public double MinRange = 150.0;

        [XmlAttribute("MaxRange")]
        public double MaxRange = 600.0;

        public EscortSpec() { }

        public EscortSpec(string rule, int min, int max)
        {
            Rule = rule; MinCount = min; MaxCount = max;
        }

        public EscortSpec(string rule, int min, int max, double minRange, double maxRange)
        {
            Rule = rule; MinCount = min; MaxCount = max;
            MinRange = minRange; MaxRange = maxRange;
        }
    }

    /// <summary>
    /// A standing instruction to adopt prefabs this config has never heard
    /// of, matched by name pattern and filtered by what they actually are.
    ///
    /// Why this exists: a rule draws only from its own Prefabs list, so
    /// installing a ship pack used to change nothing at all. The mod could
    /// TELL you what new hulls had appeared - /hope stores and /hope ships
    /// have always been able to - but it could not use them. Discovery
    /// closes that: install the pack, reload, and the new hulls join the
    /// pool of whichever rules asked for their shape.
    ///
    /// The payoff is bigger than variety. A rule already carries a faction,
    /// an economy profile and a place in the budget system, so a prefab
    /// adopted here is not merely a new model - it is a Consolidated
    /// Haulage freighter that can be robbed, fenced, contracted against and
    /// hunted for, with no further authoring.
    ///
    /// Deliberately opt-in per rule and deliberately conservative. Adopting
    /// whatever a workshop mod happens to define is how you end up with a
    /// test grid or somebody's unfinished blueprint on a trade route.
    /// </summary>
    public class PrefabDiscovery
    {
        /// <summary>
        /// Name pattern. Plain text matches any prefab containing it;
        /// * wildcards anchor: "MES_*Freighter*", "RE*Station".
        /// </summary>
        [XmlAttribute("Pattern")]
        public string Pattern = "";

        /// <summary>Only adopt prefabs that contain a store block.</summary>
        [XmlAttribute("NeedsStore")]
        public bool RequireStore = false;

        /// <summary>Only adopt prefabs that could be given a course.</summary>
        [XmlAttribute("NeedsFlight")]
        public bool RequireNavigation = false;

        /// <summary>Only adopt static grids, or only mobile ones. Null = either.</summary>
        [XmlAttribute("Static")]
        public string StaticOnly = "";

        /// <summary>Block-count band. A three-block test grid is not an encounter.</summary>
        [XmlAttribute("MinBlocks")]
        public int MinBlocks = 25;

        [XmlAttribute("MaxBlocks")]
        public int MaxBlocks = 0;          // 0 = no ceiling

        /// <summary>
        /// Fewest DIFFERENT block subtypes a prefab may use and still count
        /// as a thing somebody built.
        ///
        /// MinBlocks cannot do this job. A block mod ships a demo grid per
        /// block - forty identical corner blocks in a wall, named after the
        /// block - and forty blocks clears any count. A live world adopted
        /// Symm-InvCorner, Symm-InvHalfSlope and Symm-IonThruster onto an
        /// encounter rule that way.
        ///
        /// Eight, because measured across every prefab the game ships with
        /// thirty or more blocks the least varied is Container_MK-13 at
        /// fourteen subtypes and the next is nineteen, while a demo rack is
        /// one or two. Eight leaves six subtypes of margin under the
        /// simplest real thing in the game. Zero switches the test off.
        /// </summary>
        [XmlAttribute("MinBlockVariety")]
        public int MinBlockVariety = 8;

        /// <summary>Metres. Keeps a 2km megastructure out of a patrol rule.</summary>
        [XmlAttribute("MaxRadius")]
        public double MaxRadius = 0.0;     // 0 = no ceiling

        /// <summary>Never adopt more than this many into one rule.</summary>
        [XmlAttribute("Max")]
        public int MaxAdopted = 8;

        /// <summary>Weight given to each adopted entry.</summary>
        [XmlAttribute("Weight")]
        public float Weight = 0.5f;

        /// <summary>
        /// Only adopt prefabs that came from a mod, not the base game.
        /// Defaults TRUE, and that default is what makes shipped discovery
        /// safe to leave switched on.
        ///
        /// The shipped rules already name their vanilla hulls, picked one at
        /// a time against what each rule is for. Letting discovery add the
        /// rest of vanilla on top would drown those choices - a patrol rule
        /// would start fielding mining barges because they happened to fit
        /// the block band. A mod's prefabs have had no such pass, and the
        /// player who installed the ship pack put it there to see its ships.
        /// </summary>
        [XmlAttribute("ModdedOnly")]
        public bool ModdedOnly = true;

        /// <summary>Only adopt hulls with a cargo container - something to rob.</summary>
        [XmlAttribute("NeedsCargo")]
        public bool RequireCargo = false;

        /// <summary>Only adopt armed hulls. A patrol with no guns is a bus.</summary>
        [XmlAttribute("NeedsWeapons")]
        public bool RequireWeapons = false;

        /// <summary>
        /// Only adopt hulls that can fly in atmosphere, judged against the
        /// world's MinAtmosphericThrustFraction. Set on planetary flight
        /// rules so an ion hull is never adopted in the first place, rather
        /// than adopted and then muted by the gate a moment later - which
        /// wastes the rule's adoption budget and reads as noise in the log.
        /// </summary>
        [XmlAttribute("NeedsAtmosphere")]
        public bool RequireAtmosphere = false;

        /// <summary>
        /// Names containing any of these (semicolon separated, wildcards
        /// allowed) are never adopted by this spec, whatever else matches.
        /// The world-level DiscoveryBlocklist applies on top of it.
        /// </summary>
        [XmlAttribute("Exclude")]
        public string Exclude = "";

        public PrefabDiscovery() { }

        /// <summary>
        /// Substring match, or a wildcard one when the pattern contains *.
        /// "MES_" matches anything containing it; "*Freighter*" the same;
        /// "RE*Station" anchors both ends. Real globbing would be nicer and
        /// is not worth a regex engine inside a session component.
        ///
        /// Lives here rather than in GameBridge because it touches nothing
        /// belonging to the game - it is string comparison, and putting it
        /// on the impure side of the wall meant the blocklist that keeps
        /// somebody's test grid off a trade route could not be tested.
        /// </summary>
        public static bool Matches(string name, string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return true;
            if (string.IsNullOrEmpty(name)) return false;

            if (pattern.IndexOf('*') < 0)
                return name.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0;

            var parts = pattern.Split('*');
            int at = 0;

            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (part.Length == 0) continue;

                int hit = name.IndexOf(part, at, StringComparison.OrdinalIgnoreCase);
                if (hit < 0) return false;

                // A pattern not starting with * must match at the start.
                if (i == 0 && pattern[0] != '*' && hit != 0) return false;

                at = hit + part.Length;
            }

            // A pattern not ending with * must reach the end.
            if (pattern[pattern.Length - 1] != '*')
            {
                string last = parts[parts.Length - 1];
                if (last.Length > 0 && !name.EndsWith(last, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// True if a name matches any entry in a semicolon-separated list of
        /// patterns. Same wildcard syntax as Matches, because a player who
        /// has learned one should not have to learn a second one six lines
        /// further down the same file.
        /// </summary>
        public static bool Blocked(string name, string list)
        {
            if (string.IsNullOrEmpty(list) || string.IsNullOrEmpty(name)) return false;

            var parts = list.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                var p = parts[i].Trim();
                if (p.Length == 0) continue;
                if (Matches(name, p)) return true;
            }
            return false;
        }

        public void Sanitize()
        {
            Pattern = (Pattern ?? "").Trim();
            StaticOnly = (StaticOnly ?? "").Trim();
            Exclude = (Exclude ?? "").Trim();
            if (MinBlocks < 1) MinBlocks = 1;
            if (MaxBlocks < 0) MaxBlocks = 0;
            if (MaxBlocks > 0 && MaxBlocks < MinBlocks) MaxBlocks = MinBlocks;
            if (MaxRadius < 0.0) MaxRadius = 0.0;
            if (MaxAdopted < 0) MaxAdopted = 0;
            if (MaxAdopted > 64) MaxAdopted = 64;
            if (Weight < 0f) Weight = 0f;
        }
    }

    /// <summary>Two faction tags that should be shooting at each other.</summary>
    public class FactionWar
    {
        [XmlAttribute("A")]
        public string TagA = "";

        [XmlAttribute("B")]
        public string TagB = "";

        public FactionWar() { }
        public FactionWar(string a, string b) { TagA = a; TagB = b; }
    }

    /// <summary>
    /// An NPC faction this mod creates and owns.
    ///
    /// The economy needed these the moment crime did. Every trade station
    /// and every hauler used to spawn unowned, which was invisible right up
    /// until the question "who did you steal from?" had no answer - you
    /// cannot lose standing with nobody, and you cannot do honest work for
    /// nobody either.
    ///
    /// The mod makes its own rather than borrowing vanilla's generated
    /// economy factions, for the same reason it makes its own currency: the
    /// two systems should not be able to reach into each other. Tags are
    /// four letters because Keen's own guidance is that three-letter NPC
    /// tags collide with player factions.
    /// </summary>
    public class ModFaction
    {
        [XmlAttribute("Tag")]
        public string Tag = "";

        [XmlAttribute("Name")]
        public string Name = "";

        public string Description = "";

        /// <summary>
        /// True for a faction that keeps the law: it owns legitimate
        /// stations, posts honest work, refuses stolen goods, and takes
        /// the reputation hit when it is robbed.
        /// </summary>
        public bool Lawful = true;

        /// <summary>
        /// True for the one that fences. It buys hot goods, pays under
        /// book, and thinks better of you for bringing them - while every
        /// lawful faction thinks worse.
        /// </summary>
        public bool Syndicate = false;

        /// <summary>
        /// What this faction thinks of a player it has never met.
        ///
        /// THE GAME'S ANSWER IS -1000, AND IT IS THE WRONG ONE HERE.
        ///
        /// MyPerGameSettings.DefaultFactionRelationship is Enemies and
        /// m_defaultFactionReputation is -1000, so
        /// GetRelationBetweenPlayerAndFaction hands back hostility for any
        /// player who has no stored relation with an NPC faction. That is
        /// vanilla behaviour and nothing this mod did.
        ///
        /// It is still this mod's problem. TradeRefusalReputation is -700,
        /// so on a brand new world every one of these four factions refuses
        /// to serve a player who has done nothing at all - while the manual
        /// opens by telling them to go and trade. The first live screenshot
        /// showed exactly that: four factions, -1000, CLOSED, on a clean
        /// record.
        ///
        /// Zero is neutral. A stranger is a stranger, not an enemy. Set it
        /// negative for a faction that should be earned rather than given.
        /// </summary>
        [XmlAttribute("StartingReputation")]
        public int StartingReputation = 0;
        public ModFaction() { }
        public ModFaction(string tag, string name, string desc, bool lawful, bool syndicate)
        {
            Tag = tag; Name = name; Description = desc; Lawful = lawful; Syndicate = syndicate;
        }
    }

    /// <summary>
    /// Which ceiling an encounter is counted against.
    ///
    /// One shared cap makes everything compete with everything, and the
    /// cheapest, most frequent thing always wins. A world full of drifting
    /// cargo has no room left for a fleet action, and a fleet action that
    /// does land leaves no room for the cargo run that keeps the economy
    /// moving. Separate budgets mean each kind of thing is limited by its
    /// OWN kind, which is the only limit that makes sense.
    /// </summary>
    public enum EncounterBudget
    {
        /// <summary>Work it out from the rule. Almost always what you want.</summary>
        Auto = 0,

        /// <summary>Passing traffic: wrecks, drifters, patrols, ambushes.</summary>
        Traffic = 1,

        /// <summary>Permanent: stations, ruins, anything that never expires.</summary>
        Landmark = 2,

        /// <summary>Formations: anything that arrives with escorts.</summary>
        Fleet = 3,

        /// <summary>The economy in motion: cargo runs between stations.</summary>
        Logistics = 4
    }

    public class EncounterRule
    {
        /// <summary>Identifier used in logs, cooldown tracking, and commands.</summary>
        public string Name = "unnamed";

        /// <summary>
        /// Prefab subtypes to draw from directly. Takes priority over SpawnGroup.
        /// These are verified names from Content\\Data\\Prefabs - see
        /// API_REFERENCE.txt and PREFABS.txt, which live with the author's
        /// notes rather than in the mod, because a subscriber downloads
        /// everything in the mod folder on every update and neither file is
        /// read by anything at run time.
        ///
        /// Picked by weight, so a rule can have a common case and a rare one.
        /// </summary>
        [XmlArray("Prefabs")]
        [XmlArrayItem("Prefab")]
        public List<PrefabChoice> Prefabs = new List<PrefabChoice>();

        /// <summary>
        /// Standing instructions to adopt prefabs this config does not name,
        /// so an installed content pack enriches this rule automatically.
        /// See PrefabDiscovery. Empty means "only what is listed above".
        /// </summary>
        [XmlArray("Discover")]
        [XmlArrayItem("From")]
        public List<PrefabDiscovery> Discover = new List<PrefabDiscovery>();

        /// <summary>
        /// Prefab names adopted by discovery this session. Not serialized:
        /// the world's prefab set is a fact about the world, re-derived on
        /// every load, and freezing it into the config would mean removing
        /// a mod left its hulls in the file forever.
        /// </summary>
        [XmlIgnore]
        public List<string> Adopted = new List<string>();

        /// <summary>
        /// Vanilla MySpawnGroupDefinition subtype to draw prefabs from. Only
        /// consulted when Prefabs is empty. Spawn groups bundle several prefabs
        /// with relative placement; direct prefab names are simpler and are what
        /// the shipped defaults use.
        /// </summary>
        public string SpawnGroup = "";

        public bool Enabled = true;

        // ---- ownership and presentation ----------------------------------
        //
        // Until v0.10.0 every encounter spawned neutral and unnamed, because
        // the director passed constants for both. These three fields are what
        // turn a prop into an encounter.

        /// <summary>
        /// Faction TAG that owns the grids. Empty means neutral, which is the
        /// old behaviour. Vanilla tags: SPRT (pirates, hostile to everyone),
        /// SPID, FCTM (Factorum), UNKN, FSTC.
        ///
        /// A tag that does not exist in this world logs a warning and spawns
        /// neutral rather than failing - some tags only exist if the matching
        /// content is enabled.
        /// </summary>
        public string Faction = "";

        /// <summary>
        /// Beacon text. Empty leaves whatever the prefab shipped with. This is
        /// the only narration channel an encounter has, so it is worth writing:
        /// the player reads it from several kilometres away and decides.
        /// </summary>
        public string BeaconName = "";

        /// <summary>
        /// Convert the grids to static after placement. A static grid cannot
        /// fall, drift, or be pushed - correct for ground installations, wrong
        /// for anything you want physics to settle. See the planetary placement
        /// notes in README: static means placement has to be exact.
        /// </summary>
        public bool SpawnStatic = false;

        /// <summary>
        /// How much air to leave under this rule's lowest block when it is
        /// placed on a planet, in metres.
        ///
        /// NEGATIVE MEANS BURIED, and that is the point of the setting. A
        /// derelict is not a parked ship: it came down, and it should look
        /// like it came down. A wreck resting a neat three metres above the
        /// dirt reads as a bug, because it is one.
        ///
        ///     -2      settled into the ground, for wrecks and ruins
        ///      0.5    resting on it, for stations and anything intact
        ///      3      hovering, which is almost never what you want
        ///
        /// NaN means "use the world default", PlanetSpawnAltitude. Most
        /// rules leave it there; the handful that are supposed to look
        /// crashed set it themselves.
        /// </summary>
        public double GroundClearance = double.NaN;

        /// <summary>The clearance this rule actually gets, world default included.</summary>
        public double ClearanceOr(double worldDefault)
        {
            return double.IsNaN(GroundClearance) ? worldDefault : GroundClearance;
        }

        /// <summary>
        /// Fill cargo containers with random loot on spawn. Leave off for
        /// wrecks unless you want looting one to be routine.
        /// </summary>
        public bool RandomizeCargo = false;

        /// <summary>
        /// Minimum drift speed in m/s. In space this is free drift. On a
        /// planet it is the CRUISE speed, and it only applies when
        /// FlightAltitudeMax is set - a ground spawn is still placed on the
        /// ground and still has its speed forced to zero, because drift on
        /// dirt is just grinding.
        /// </summary>
        public double DriftSpeedMin = 0.0;

        /// <summary>Maximum drift speed in m/s. 0 means the encounter is stationary.</summary>
        public double DriftSpeedMax = 0.0;

        // ---- planetary flight ------------------------------------------
        //
        // An airborne planetary encounter is placed in the AIR over the
        // terrain rather than on it, and is flown by the mod: its velocity
        // is re-applied every cruise tick, with a proportional altitude hold
        // so it climbs over ridges instead of into them.
        //
        // This is how "something passed overhead" happens at all. No vanilla
        // cargo prefab carries a remote control, so there is no autopilot to
        // borrow - see GameBridge.SetCourse for the full account.
        //
        // Both zero (the default) means the rule is ground-placed, which is
        // what every planetary rule was before traffic existed.

        /// <summary>
        /// Lowest cruise altitude, metres above the terrain, measured to the
        /// hull's LOWEST point. 0 disables flight for this rule.
        /// </summary>
        public double FlightAltitudeMin = 0.0;

        /// <summary>
        /// Highest cruise altitude, metres. The altitude for a given spawn is
        /// rolled between the two and then HELD, so a rule with a wide band
        /// gives a mix of low passes and high transits rather than one ship
        /// wandering up and down.
        /// </summary>
        public double FlightAltitudeMax = 0.0;

        /// <summary>True when this rule flies rather than lands.</summary>
        [XmlIgnore]
        public bool IsAirborne { get { return FlightAltitudeMax > 0.0; } }

        // ---- ground vehicles -------------------------------------------
        //
        // A wheeled encounter is placed on the ground like any other
        // planetary rule and then DRIVEN, using its own suspensions rather
        // than by having a velocity pushed onto it.
        //
        // That distinction matters. A flyer has nothing holding it up, so
        // the mod supplies the whole motion. A rover is already held up by
        // the ground, and overriding its velocity would fight its own
        // suspension - it would skate across slopes and flip on the first
        // rock. So the mod works the throttle and the steering and lets
        // physics do the rest, which means a rover climbs what it can
        // climb and gets stuck on what would stick a real one.
        //
        // Speed comes from DriftSpeedMin/Max, same as an airborne rule.
        // There is no third speed field, because there is no third kind of
        // motion - a thing either sits, flies, or drives.

        /// <summary>
        /// Drive this rule's grids on their wheels. Planet rules only, and
        /// mutually exclusive with FlightAltitude - sanitize enforces both.
        /// </summary>
        public bool GroundVehicle = false;

        /// <summary>True when this rule drives rather than flies or sits.</summary>
        [XmlIgnore]
        public bool IsGroundVehicle { get { return GroundVehicle && FlightAltitudeMax <= 0.0; } }

        // ---- personnel ---------------------------------------------------

        /// <summary>
        /// How many walking NPCs to put at this encounter. 0 for none.
        ///
        /// Vanilla has exactly two humanoid agents and they walk on a basic
        /// behaviour tree: they cannot be given a faction, cannot trade, and
        /// do not survive a reload. What they do is make a place look like
        /// it belongs to somebody - and they count as WITNESSES, which is
        /// the part that ties them to the crime system rather than leaving
        /// them as scenery.
        /// </summary>
        public int Personnel = 0;

        /// <summary>
        /// Which bot agents to draw from. Empty uses the shipped default
        /// pair. A subtype this world does not have is skipped.
        /// </summary>
        [XmlArray("PersonnelAgents")]
        [XmlArrayItem("Agent")]
        public List<string> PersonnelAgents = new List<string>();

        /// <summary>Relative selection weight among eligible rules. 0 disables.</summary>
        public float Weight = 1f;

        public Environment Environment = Environment.Any;

        /// <summary>Spawn no closer than this to the anchor player, in metres.</summary>
        public double MinPlayerDistance = 2000.0;

        /// <summary>Spawn no further than this from the anchor player, in metres.</summary>
        public double MaxPlayerDistance = 8000.0;

        /// <summary>Seconds before this specific rule may fire again.</summary>
        public double CooldownSeconds = 900.0;

        /// <summary>Cap on simultaneous live encounters from this rule.</summary>
        public int MaxConcurrent = 2;

        /// <summary>Seconds before an encounter is eligible for cleanup. 0 = never expires.</summary>
        public double LifetimeSeconds = 3600.0;

        /// <summary>
        /// Only despawn once every player is at least this far away. Stops
        /// encounters evaporating while someone is looking at them.
        /// </summary>
        public double DespawnDistance = 5000.0;

        // ---- story gating ------------------------------------------------
        //
        // Flags are named world state. They turn independent spawns into
        // chapters: one encounter sets a flag, which unlocks the rule that
        // spawns the next. All of this is evaluated in the pure scheduler,
        // so none of it can break on a game update.

        // ---- standing gate --------------------------------------------
        //
        // Space Engineers reputation runs -1500 to +1500. These default to
        // the full range, which is the same as no gate at all, and
        // HasStandingGate is what tells the scheduler whether to look.

        /// <summary>
        /// True when this rule came out of a content pack rather than out
        /// of this file.
        ///
        /// Not serialized: imported rules are rebuilt from the pack on
        /// every load, so a saved copy would go stale the moment somebody
        /// updated the pack. It exists so the director can be a little more
        /// willing on an import's behalf - creating a faction the pack
        /// expected, for instance - without doing the same for a rule the
        /// player wrote themselves.
        /// </summary>
        [XmlIgnore]
        public bool Imported;

        /// <summary>
        /// Set when no hull in this world can fill this rule's role -
        /// names the missing equipment, empty when all is well. Runtime
        /// only; it is a fact about the world, not about the config.
        /// </summary>
        [XmlIgnore]
        public string RoleUnfit = "";

        /// <summary>Standing at or above which this rule can fire.</summary>
        public int MinStanding = -1500;

        /// <summary>Standing at or below which this rule can fire.</summary>
        public int MaxStanding = 1500;

        /// <summary>
        /// True when the range has actually been narrowed. A rule spanning
        /// the whole scale is not gated, and asking the game for a
        /// reputation in order to compare it against everything would be
        /// work done to reach a foregone conclusion.
        /// </summary>
        [XmlIgnore]
        public bool HasStandingGate
        {
            get { return MinStanding > -1500 || MaxStanding < 1500; }
        }

        /// <summary>
        /// The provision level this rule actually gets. Parses Provision,
        /// falling back to the derived default when it is empty or wrong.
        /// </summary>
        public ProvisionLevel ResolveProvision()
        {
            if (!string.IsNullOrEmpty(Provision))
            {
                if (string.Equals(Provision, "None", StringComparison.OrdinalIgnoreCase))
                    return ProvisionLevel.None;
                if (string.Equals(Provision, "Power", StringComparison.OrdinalIgnoreCase))
                    return ProvisionLevel.Power;
                if (string.Equals(Provision, "Armed", StringComparison.OrdinalIgnoreCase))
                    return ProvisionLevel.Armed;
            }

            return HopelessEncounters.Bridge.Provision.DefaultFor(Name, LooksArmedRule());
        }

        /// <summary>
        /// Whether this rule reads as a combat rule. Uses the same signal
        /// prefab discovery already uses, so an armed rule and an armed
        /// PREFAB agree about what armed means.
        /// </summary>
        private bool LooksArmedRule()
        {
            string n = (Name ?? "").ToLowerInvariant();
            string[] armed =
            {
                "raider", "pirate", "warden", "patrol", "fighter", "interceptor",
                "hunter", "escort", "guard", "war", "boss", "sentry", "corsair",
                "hullbreaker", "garrison", "military", "hostile", "reprisal",
                "strike", "siege", "combat", "gunship", "destroyer", "frigate"
            };
            for (int i = 0; i < armed.Length; i++)
                if (n.IndexOf(armed[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        /// <summary>Every one of these flags must be set. Empty = no requirement.</summary>
        [XmlArray("RequiresFlags")]
        [XmlArrayItem("Flag")]
        public List<string> RequiresFlags = new List<string>();

        /// <summary>At least one of these must be set. Empty = no requirement.</summary>
        [XmlArray("RequiresAnyFlags")]
        [XmlArrayItem("Flag")]
        public List<string> RequiresAnyFlags = new List<string>();

        /// <summary>If ANY of these is set, the rule is off. Good for "chapter closed".</summary>
        [XmlArray("BlockedByFlags")]
        [XmlArrayItem("Flag")]
        public List<string> BlockedByFlags = new List<string>();

        /// <summary>
        /// Required flags must additionally have been set at least this long ago.
        /// Lets a beat land later: destroy the beacon, reprisal arrives in an hour.
        /// </summary>
        public double RequiredFlagAgeSeconds = 0.0;

        /// <summary>Set when this rule spawns something.</summary>
        [XmlArray("SetsFlagsOnSpawn")]
        [XmlArrayItem("Flag")]
        public List<string> SetsFlagsOnSpawn = new List<string>();

        /// <summary>Set when an encounter from this rule has all its grids destroyed.</summary>
        [XmlArray("SetsFlagsOnDestroyed")]
        [XmlArrayItem("Flag")]
        public List<string> SetsFlagsOnDestroyed = new List<string>();

        /// <summary>Cleared when this rule spawns. Use to close a chapter.</summary>
        [XmlArray("ClearsFlagsOnSpawn")]
        [XmlArrayItem("Flag")]
        public List<string> ClearsFlagsOnSpawn = new List<string>();

        /// <summary>
        /// Lifetime spawn cap for this world. 0 = unlimited. Set to 1 for a
        /// one-shot story beat that must never repeat.
        /// </summary>
        public int MaxTotalSpawns = 0;

        /// <summary>
        /// What this rule's grids arrive carrying: nothing, power, or power
        /// and ammunition.
        ///
        /// Empty means "work it out" - scenery by name gets nothing, armed
        /// hulls get ammunition, everything else gets power. Set it
        /// explicitly to overrule that. See Provision.cs.
        /// </summary>
        public string Provision = "";

        // ---- content gates --------------------------------------------------
        //
        // Whole-rule versions of the per-prefab gates. Use these when the rule
        // itself only makes sense with a mod present - a boarding-party
        // encounter that needs a specific weapon framework, say. Use the
        // per-prefab attributes instead when the SAME encounter has a vanilla
        // and a modded version, which is the more common case.

        /// <summary>Workshop ids. ANY one present satisfies it. Empty = no requirement.</summary>
        [XmlArray("RequiresMods")]
        [XmlArrayItem("Mod")]
        public List<ulong> RequiresMods = new List<ulong>();

        /// <summary>Workshop ids. ANY one present disables the rule.</summary>
        [XmlArray("BlockedByMods")]
        [XmlArrayItem("Mod")]
        public List<ulong> BlockedByMods = new List<ulong>();

        /// <summary>Block subtypes. ALL must be loaded.</summary>
        [XmlArray("RequiresBlocks")]
        [XmlArrayItem("Block")]
        public List<string> RequiresBlocks = new List<string>();

        /// <summary>
        /// Set by the director after the content scan: false when this rule's
        /// gates fail, or when every prefab it could draw is unavailable.
        /// The scheduler reads it and never asks the game anything.
        /// </summary>
        [XmlIgnore]
        public bool ContentAvailable = true;

        /// <summary>
        /// Set by the director when there is nowhere legitimate to put this
        /// rule - a planetary station with no settled planet to stand on.
        ///
        /// Transient like ContentAvailable, and for the same reason: the
        /// scheduler stays pure and reads a bool rather than asking the game
        /// where anybody lives.
        /// </summary>
        [XmlIgnore]
        public bool SiteAvailable = true;

        /// <summary>
        /// Transient multiplier on Weight, set by the director to lean the
        /// world toward what a player is actually doing. A world where
        /// nobody has landed leans toward space.
        /// </summary>
        [XmlIgnore]
        public float WeightBias = 1f;

        // ---- economy ---------------------------------------------------------

        /// <summary>
        /// Mark this rule as producing a PERSISTENT STATION. A station is
        /// spawned static, never expires, is remembered by position across
        /// reloads, and has its store blocks stocked and restocked.
        ///
        /// Implies SpawnStatic and LifetimeSeconds 0 - both are forced at
        /// sanitize time, because a station that drifts or despawns is not a
        /// station and the failure is confusing rather than obvious.
        /// </summary>
        /// <summary>
        /// Which behaviour profile this rule's grids use - "warden",
        /// "hauler", "raider" and so on; see Behaviour.Names().
        ///
        /// Empty means DERIVE it from the rule, which is what all 75 shipped
        /// rules do. A rule called PlanetaryPatrol behaves like a warden
        /// without anybody having typed that, and the field exists for the
        /// cases where the name lies - a rule called SupplyRun that is
        /// actually a warship, say.
        /// </summary>
        public string BehaviourRole = "";

        public bool IsStation = false;

        /// <summary>Name of the EconomyProfile whose lines this station trades.</summary>
        public string EconomyProfile = "";

        /// <summary>
        /// Mark this rule as a CARGO RUN: the ship is placed near one known
        /// station and flown to another on autopilot, rather than drifting.
        /// Needs at least two stations on record; falls back to ordinary
        /// drift, with a log line, when there are fewer.
        /// </summary>
        public bool IsCargoRun = false;

        /// <summary>Autopilot speed limit for a cargo run, m/s.</summary>
        public double CargoRunSpeed = 35.0;

        /// <summary>
        /// Longest route a cargo run will accept, in metres. A run across
        /// half a system looks good on paper and never arrives, because the
        /// grid unloads the moment every player is far away.
        /// </summary>
        public double CargoRunMaxRange = 20000.0;

        // ---- reinforcement --------------------------------------------------
        //
        // Every other rule spawns near a PLAYER. A response rule spawns near a
        // PLACE - specifically, where a player destroyed something. That is the
        // difference between ambient encounters and consequences.
        //
        // A rule with RespondsToRules set is REMOVED from ambient selection
        // entirely. It cannot spawn at random, only in answer to a death. If
        // you want a rule to do both, write two rules.

        /// <summary>
        /// Rule names whose destruction summons this one. Empty = ambient rule,
        /// selected at random like everything else.
        /// </summary>
        [XmlArray("RespondsToRules")]
        [XmlArrayItem("Rule")]
        public List<string> RespondsToRules = new List<string>();

        // ---- placing relative to what is already there -----------------
        //
        // Every other rule is placed relative to a PLAYER. That is right
        // for traffic and wrong for infrastructure: two trade posts sited
        // independently around a wandering player can end up forty
        // kilometres apart, and a cargo run between them is then not a
        // route, it is a rumour.
        //
        // A rule that names other rules here is placed relative to one of
        // THEM instead, at a distance you choose - so stations grow into a
        // network with runs between them that a hauler can actually fly.

        /// <summary>
        /// Rules this one should be sited near. The first live encounter
        /// found from this list becomes the anchor. Empty means the old
        /// behaviour: sited near a player.
        /// </summary>
        [XmlArray("NetworkWith")]
        [XmlArrayItem("Rule")]
        public List<string> NetworkWith = new List<string>();

        /// <summary>Closest this may be sited to its anchor.</summary>
        public double NetworkMinRange = 4000.0;

        /// <summary>
        /// Furthest. Keep it inside the CargoRunMaxRange of whatever runs
        /// the route, or the network will exist on paper and nowhere else.
        /// </summary>
        public double NetworkMaxRange = 14000.0;

        /// <summary>
        /// Companions spawned with this encounter. A boss and its guards, a
        /// convoy and its outriders, or both fleets of a battle - the second
        /// fleet is just an escort belonging to a hostile faction.
        ///
        /// Escorts bypass their own cooldown and concurrency caps: they are
        /// commanded, not chosen. They are still real encounters, so they
        /// despawn, count toward the live total, and can be killed.
        /// </summary>
        [XmlArray("Escorts")]
        [XmlArrayItem("Escort")]
        public List<EscortSpec> Escorts = new List<EscortSpec>();

        /// <summary>
        /// Escorts of THIS rule are never drawn as ambient encounters on
        /// their own. Set on wingmen and battle-line ships that only make
        /// sense in formation.
        /// </summary>
        public bool EscortOnly = false;

        /// <summary>
        /// Which ceiling this counts against. Auto reads the rule, which is
        /// right for everything that ships - set it by hand only when a
        /// rule is an exception to its own shape.
        /// </summary>
        public EncounterBudget Budget = EncounterBudget.Auto;

        /// <summary>Escorts a formation can arrive with, at most.</summary>
        [XmlIgnore]
        public int EscortStrength
        {
            get
            {
                if (Escorts == null) return 0;

                int n = 0;
                for (int i = 0; i < Escorts.Count; i++)
                    if (Escorts[i] != null) n += Escorts[i].MaxCount;
                return n;
            }
        }

        /// <summary>
        /// More escorts than this and a rule counts as a fleet. Two is a
        /// patrol with wingmen; three or more is a formation.
        /// </summary>
        public const int FleetThreshold = 2;

        /// <summary>
        /// Auto resolved. The order matters: a cargo run that never expires
        /// is still logistics, and a permanent thing with escorts is still
        /// a landmark - a guarded station is furniture, not a battle.
        /// </summary>
        [XmlIgnore]
        public EncounterBudget ResolvedBudget
        {
            get
            {
                if (Budget != EncounterBudget.Auto) return Budget;
                if (IsCargoRun) return EncounterBudget.Logistics;
                if (LifetimeSeconds <= 0.0) return EncounterBudget.Landmark;

                // SIZE, not merely the presence of escorts. A patrol with a
                // wingman is traffic; it happens constantly and should be
                // limited like everything else that happens constantly.
                // Reserving the fleet budget for anything with a friend
                // means two-ship patrols fill it and the twelve-ship action
                // it exists for is crowded out - which is the same failure
                // as one shared cap, just one level down.
                return EscortStrength > FleetThreshold
                    ? EncounterBudget.Fleet
                    : EncounterBudget.Traffic;
            }
        }

        /// <summary>
        /// Wait this long after the trigger dies. Small values read as
        /// "they were already close"; an hour reads as "word got back".
        /// </summary>
        public double ResponseDelaySeconds = 300.0;

        /// <summary>
        /// Give up this long after the delay elapses. Stops a reprisal from a
        /// week ago arriving because the world was never reloaded.
        /// </summary>
        public double ResponseWindowSeconds = 3600.0;

        /// <summary>Metres from the wreck site to place the response.</summary>
        public double ResponseDistance = 1500.0;

        /// <summary>
        /// Only respond if a player is within this of the site. 0 = respond
        /// regardless, which means it may arrive with nobody there to see it.
        /// </summary>
        public double ResponsePlayerRange = 0.0;

        /// <summary>True when this rule only ever spawns as a reinforcement.</summary>
        [XmlIgnore]
        public bool IsResponse
        {
            get { return RespondsToRules != null && RespondsToRules.Count > 0; }
        }

        public EncounterRule() { }
    }

    /// <summary>
    /// How far apart the trade network is allowed to stand, as a function of
    /// how far the player can actually travel.
    ///
    /// The problem this solves: station spacing is authored for a player in a
    /// chemical-thruster ship, because that is what a new world has. Four to
    /// fourteen kilometres is a real errand at 100 m/s. The moment a jump
    /// drive comes online that same spacing collapses - every station in the
    /// network is one jump away, indistinguishable in cost from every other,
    /// and the idea of a trade ROUTE stops meaning anything.
    ///
    /// So the bands scale. Not with a tech level we invent, but with the
    /// grid's own MaxJumpDistanceMeters, which the game already computes from
    /// drive count and grid mass. Build a bigger jump ship and the network
    /// built AFTER it spreads out to match.
    ///
    /// Two deliberate asymmetries, both about the NPC haulers, which have no
    /// jump drives and never will:
    ///
    ///   NearShare is low. The near edge of a placement band barely moves, so
    ///   short hops keep being generated no matter how far the player can
    ///   jump. Without this the whole network migrates outward and the cargo
    ///   runs - which fly at 30 m/s - can never finish a route again.
    ///
    ///   CargoShare is partial. A hauler's search range grows, because it has
    ///   to or it will find nothing out there, but at half the rate, so it
    ///   still prefers the short routes that keep being made.
    /// </summary>
    public class ReachSettings
    {
        /// <summary>False pins every band at its authored distance forever.</summary>
        public bool Enabled = true;

        /// <summary>Multiplier before any jump capability is seen. 1.0 = as authored.</summary>
        public double BaseScale = 1.0;

        /// <summary>
        /// Ceiling. Three gives 12-42km between hubs, which is a journey
        /// without a drive and a short hop with one. Past four this starts
        /// producing routes no NPC hauler can ever finish.
        /// </summary>
        public double MaxScale = 3.0;

        /// <summary>
        /// The jump capability, in metres, that earns the full MaxScale.
        /// 2000km is vanilla's own ceiling for a single drive on a light
        /// grid, so one good jump ship is the top of this curve.
        /// </summary>
        public double FullScaleJumpMeters = 2000000.0;

        /// <summary>
        /// Share of the growth taken by the NEAR edge of a placement band.
        /// Low on purpose - see the class remarks.
        /// </summary>
        public double NearShare = 0.15;

        /// <summary>Share of the growth taken by an NPC hauler's search range.</summary>
        public double CargoShare = 0.5;

        /// <summary>Seconds between rescans of player grids for jump capability.</summary>
        public double RescanSeconds = 180.0;

        /// <summary>
        /// Once the network has spread, it stays spread. A player who
        /// salvages their jump ship should not watch the next six stations
        /// appear back on top of each other - and a scan taken while the
        /// jump ship happens to be unloaded would otherwise do exactly that.
        /// </summary>
        public bool Ratchet = true;

        /// <summary>
        /// Scale earned by a given jump capability.
        ///
        /// Square root, so the FIRST drive is worth most of the growth and
        /// the tenth is worth almost none. A player who can jump at all has
        /// crossed the line this is about; how far past it matters less.
        /// </summary>
        public double ScaleFor(double bestJumpMeters)
        {
            if (!Enabled) return 1.0;
            if (bestJumpMeters <= 0.0 || FullScaleJumpMeters <= 0.0) return BaseScale;

            double frac = bestJumpMeters / FullScaleJumpMeters;
            if (frac < 0.0) frac = 0.0;
            if (frac > 1.0) frac = 1.0;

            double scale = BaseScale + (MaxScale - BaseScale) * Math.Sqrt(frac);
            if (scale < BaseScale) scale = BaseScale;
            if (scale > MaxScale) scale = MaxScale;
            return scale;
        }

        /// <summary>Damped scale for the near edge of a band.</summary>
        public double NearFactor(double scale)
        {
            double f = 1.0 + (scale - 1.0) * NearShare;
            return f < 1.0 ? 1.0 : f;
        }

        /// <summary>Damped scale for an NPC hauler's search range.</summary>
        public double CargoFactor(double scale)
        {
            double f = 1.0 + (scale - 1.0) * CargoShare;
            return f < 1.0 ? 1.0 : f;
        }

        public void Sanitize()
        {
            if (BaseScale < 1.0) BaseScale = 1.0;
            if (MaxScale < BaseScale) MaxScale = BaseScale;
            if (MaxScale > 12.0) MaxScale = 12.0;
            if (FullScaleJumpMeters < 1000.0) FullScaleJumpMeters = 1000.0;
            if (NearShare < 0.0) NearShare = 0.0;
            if (NearShare > 1.0) NearShare = 1.0;
            if (CargoShare < 0.0) CargoShare = 0.0;
            if (CargoShare > 1.0) CargoShare = 1.0;
            if (RescanSeconds < 30.0) RescanSeconds = 30.0;
        }

        public ReachSettings() { }
    }

    public class EncounterConfig
    {
        /// <summary>Bumped when the schema changes so old saved configs can be detected.</summary>
        public int ConfigVersion = 23;

        /// <summary>
        /// Seconds after load before this mod will spawn anything at all.
        ///
        /// A procedural world generator places its planets during or shortly
        /// after session start. This mod surveys the planets once and then
        /// sites stations against that survey, so a survey taken too early
        /// is not merely incomplete - it decides where everything goes for
        /// the life of the world.
        ///
        /// The survey re-checks itself now, so this is a floor rather than
        /// the whole answer. It exists because a floor is deterministic and
        /// a heuristic is not: set it to whatever your generator needs and
        /// the question stops being interesting.
        /// </summary>
        public double StartupDelaySeconds = 60.0;

        /// <summary>
        /// How many consecutive surveys must agree on the planet count
        /// before the world is treated as finished generating.
        ///
        /// Two is enough to catch a generator mid-run and cheap enough to
        /// cost nothing on a world that was finished before we started.
        /// </summary>
        public int SettleSurveys = 2;

        /// <summary>Seconds between scheduler evaluations. Cheap, but no reason to run hot.</summary>
        public double TickIntervalSeconds = 30.0;

        /// <summary>
        /// Seconds after ANY spawn before another may occur.
        ///
        /// This is the rate limit on the whole world, and at the old 300 it
        /// was the binding constraint rather than the budgets: six spawns in
        /// half an hour, shared between every rule that wanted one. On a
        /// planet the landmark rules won all six and nothing ever flew past.
        /// 120 gives fifteen, which the per-budget caps can then shape.
        /// </summary>
        public double GlobalCooldownSeconds = 120.0;

        /// <summary>
        /// Seconds between cruise updates for airborne planetary encounters.
        ///
        /// This is the interval at which a flying grid has its velocity
        /// re-applied against gravity, so it is also the interval at which
        /// it is allowed to fall. Two seconds costs about 20m of sag at
        /// worst, which the altitude hold takes straight back.
        /// </summary>
        public double CruiseIntervalSeconds = 2.0;

        /// <summary>
        /// Cap on the vertical correction the altitude hold may apply, m/s.
        /// Big enough to clear terrain at cruise speed, small enough that
        /// the correction is not visible as a twitch.
        /// </summary>
        public double CruiseClimbRate = 14.0;

        /// <summary>
        /// Switch off a hull's own AI Flight (Move) blocks and remote-control
        /// autopilots while this mod is flying it.
        ///
        /// Most warships carry Keen's AI, switched on. Left on, it chases
        /// whatever it picks as a target - NPC ships included - between this
        /// mod's velocity writes, and the two pilots fight: the hull climbs,
        /// jerks, burns its fuel and falls. Off, its turrets still fight and
        /// this mod keeps it at its altitude. Only hulls this mod flies are
        /// touched; set false to leave every hull's own AI alone.
        /// </summary>
        public bool SilenceOnboardAutopilots = true;

        /// <summary>
        /// Seconds between steering updates for ground vehicles.
        ///
        /// Slower than the cruise tick on purpose. A rover that loses its
        /// orders for a few seconds coasts; a flyer that loses its orders
        /// falls. Nothing holds a rover up but the ground, so this can
        /// afford to be cheap.
        /// </summary>
        public double GroundDriveIntervalSeconds = 3.0;

        /// <summary>
        /// A driven rover that has moved less than this between two
        /// consecutive updates is treated as stuck, turned, and given
        /// another go. Terrain wins sometimes, and a vehicle grinding
        /// against a boulder forever is worse than one taking a new line.
        /// </summary>
        public double GroundStuckMetres = 4.0;

        // ---- personnel: roles, tasks, and what they are worth ------------
        //
        // The walking half of this is the least certain thing in the mod.
        // Vanilla bots run Keen's own behaviour tree, which feeds the same
        // movement input this mod does, every frame, from inside the game
        // loop. Whether our input wins has not been established in a real
        // session. So it is switchable, it gives up rather than fighting
        // forever, and /hope staff says which happened.

        /// <summary>
        /// Walk personnel between their task posts. Off means they still
        /// have roles, names and jobs - they simply stand at the post they
        /// spawned at instead of walking to the next one.
        /// </summary>
        /// <summary>
        /// Master switch for walking NPCs. False and no site is staffed at
        /// all - crew already standing about are left alone, and nobody
        /// new is hired.
        ///
        /// It exists as a way out: when staffing misbehaves, "turn the
        /// people off" should be one line in the config rather than
        /// editing the Personnel count on ten rules.
        /// </summary>
        /// <summary>
        /// Let this mod's NPC ships shoot players they have no quarrel with.
        ///
        /// FALSE, and it is a fix rather than a taste. Several vanilla
        /// prefabs ship with TargetNeutrals TRUE on their turrets -
        /// C30_Military_Escort has three - because Keen spawns them as
        /// hostiles. Spawned here they belong to a faction you can trade
        /// with, and they were opening fire on players at neutral standing.
        ///
        /// Pirates ignore this: SPRT is hostile to everybody by the game's
        /// own data and a pirate that holds fire is not a pirate.
        /// </summary>
        public bool NpcTargetNeutrals = false;

        public bool PersonnelEnabled = true;

        public bool PersonnelWalk = true;

        /// <summary>How often the staff keeper runs, seconds.</summary>
        public double PersonnelTickSeconds = 4.0;

        /// <summary>Close enough to a post to count as standing at it.</summary>
        public double PersonnelArriveMetres = 2.5;

        /// <summary>
        /// Consecutive keeper ticks with no progress towards a post before
        /// this mod stops trying to walk that person. This is the number
        /// that turns "silently does nothing" into a reported fact.
        /// </summary>
        public int PersonnelStallTicks = 5;

        /// <summary>
        /// Weight witnesses by role. A soldier notices; a dealer does not.
        /// Off falls back to a plain head count, which is what v0.27.0 did.
        /// </summary>
        public bool PersonnelRoleWitnesses = true;

        /// <summary>
        /// A station needs somebody who can serve a counter before it will
        /// trade. THIS ONE HAS REAL CONSEQUENCES: kill a shopkeeper and the
        /// shop shuts until somebody replaces them. It is the sharpest hook
        /// in the mod and the first one to turn off if a server dislikes it.
        /// </summary>
        public bool PersonnelStaffedTrading = true;

        /// <summary>
        /// Grace period after a station loses its last trader before it
        /// actually closes, seconds. Without this, a restaff that lands one
        /// tick late shuts a shop a player is standing in front of.
        /// </summary>
        public double PersonnelTradeGraceSeconds = 120.0;

        /// <summary>Seat a pilot in a crewed ship's cockpit where one is free.</summary>
        public bool PersonnelSeatPilots = true;

        /// <summary>
        /// Tell a player, ONCE, that this world has a currency and an
        /// economy, and which command explains them.
        ///
        /// This exists because everything this mod does was invisible from
        /// inside the game. The currency, the trade network and the crime
        /// system were documented in three places and mentioned in none of
        /// the places a player actually looks - so a world could run for
        /// hours and read as nothing but occasional ships.
        ///
        /// Once per identity, remembered across reloads. Set false for a
        /// server that would rather brief its own players.
        /// </summary>
        public bool GreetNewPlayers = true;

        /// <summary>
        /// Seconds a player must have been in the world before the greeting
        /// fires. Long enough that it does not collide with the loading
        /// screen and the respawn menu.
        /// </summary>
        public double GreetDelaySeconds = 45.0;

        /// <summary>
        /// How much of a hull's thrust must still work in thick atmosphere
        /// before a PLANETARY FLIGHT rule is allowed to use it.
        ///
        /// Ion thrusters barely function inside an atmosphere. An ion-only
        /// ship put on a planetary flight rule does not fly down there - it
        /// sags and grinds along the terrain, or hangs in the air under the
        /// cruise keeper looking like a fault in this mod. It was reported
        /// as exactly that.
        ///
        /// 0.5 means at least half a hull's thrust has to survive the trip
        /// down. Atmospheric and hydrogen thrusters comfortably clear it,
        /// ion-only hulls do not, and a mixed hull passes if it is mostly
        /// the right kind.
        ///
        /// Set 0 to allow anything, which restores the old behaviour.
        ///
        /// Only ever applied to rules that FLY on a planet. A wreck, a
        /// station or a rover is not taking a flight test.
        /// </summary>
        /// <summary>
        /// Steepest ground a stationary encounter may be built on, as the
        /// sine of the slope across its own footprint. 0 turns the check off.
        ///
        /// 0.245 is Keen's number, taken from MyPlanetSurfacePlacement
        /// .CheckEdgeSlopes - about 14 degrees. The game does not correct a
        /// bad site, it REFUSES one and tries elsewhere, which is the reason
        /// vanilla outposts sit flush on the terrain instead of straddling
        /// gullies. This mod now does the same, and a rule that runs out of
        /// attempts simply does not spawn that tick.
        ///
        /// Raise it and buildings will appear on rougher ground with corners
        /// in the air. Set it to 0 and they will appear anywhere at all.
        /// </summary>
        /// <summary>
        /// Whether encounters think about what they are doing, or simply
        /// hold the heading they were given at spawn. v0.37.0.
        ///
        /// On by default, because "flies in a straight line until its
        /// lifetime expires" was never a design so much as an absence of
        /// one. Off restores exactly the old behaviour, which is worth
        /// keeping reachable: it is the fastest way to tell whether an odd
        /// thing a grid did came from here.
        /// </summary>
        public bool BehaviourEnabled = true;

        // ---- NPCs that shoot back, v0.38.0 --------------------------
        //
        // Space Engineers has no supported way to make a spawned NPC use
        // a gun: the handheld weapon code runs off the local controller
        // and a bot has none. This mod equips a real weapon through the
        // character's own controllable-entity interface and then drives
        // the shot itself. That is a real capability rather than a
        // cosmetic one, so it has a switch and it has a damage dial, and
        // both are here rather than buried in the code.

        /// <summary>
        /// Whether armed roles - guards, soldiers, mercenaries, pilots
        /// and dealers - will actually shoot.
        ///
        /// On by default, because a station guard who watches you rob the
        /// place is set dressing. Off makes every person in the mod
        /// unarmed exactly as they were before v0.38.0, which is the
        /// right setting for a building-focused world and the fastest way
        /// to tell whether something that shot you came from here.
        /// </summary>
        public bool NpcCombatEnabled = true;

        /// <summary>
        /// Whether personnel PLAN their work or cycle through a fixed list
        /// of tasks.
        ///
        /// On by default. Off restores the round-robin exactly as every
        /// version before v0.39.0 ran it, which is the fastest way to tell
        /// whether an odd thing somebody did at a station came from the
        /// planner.
        /// </summary>
        public bool PersonnelPlanning = true;

        /// <summary>
        /// How long a person remembers having done a job, in seconds.
        ///
        /// The planner's actions declare effects; this is how long those
        /// effects stay true before the world forgets them and the job is
        /// worth doing again. It is the only thing standing between a crew
        /// that works through a shift and a crew that repeats one action
        /// until the world closes - see Personnel.RememberLastAction.
        ///
        /// Four minutes. Long enough that a storekeeper who has just cashed
        /// up goes and restocks instead of counting the same till again,
        /// short enough that maintenance still comes round. Zero switches
        /// remembering off entirely and restores the old behaviour, which is
        /// worth keeping reachable because it is the first thing to try if a
        /// crew ever looks stuck the other way - busy at everything and
        /// finishing nothing.
        /// </summary>
        public double PersonnelMemorySeconds = 240.0;

        /// <summary>
        /// How much of a finished shift counts as restocking, where 1.0 is
        /// all of it and 0 switches the return leg off.
        ///
        /// This is the arrow that did not exist. A station's stock has driven
        /// the planner for a long time - empty the shelves and the keeper
        /// plans a supply run - but nothing the crew did ever came back the
        /// other way, so the shelf refilled on its timer whether or not
        /// anybody had touched it. A keeper who spends eighty seconds at the
        /// shelf now buys that shop eighty seconds of its own restock rate.
        ///
        /// The SHOP'S rate, not a number invented here: a slow line stays
        /// slow and a fast one stays fast, so crew change when goods arrive
        /// and never what the author said a place sells.
        ///
        /// The ambient rate is untouched, and has to be. Crew only exist
        /// where the game has streamed them in, so a station nobody is
        /// standing near has nobody to do the work - if stocking were the
        /// ONLY way goods arrived, every shop in the world would be empty
        /// except the one being watched.
        /// </summary>
        public double PersonnelRestockShare = 1.0;

        /// <summary>
        /// Metres from the nearest player beyond which a site is not
        /// restaffed.
        ///
        /// Until now the director walked every live encounter on every tick
        /// and tried to top up its crew, with no distance test anywhere in
        /// that path - including for a mining station fourteen thousand
        /// kilometres away that the game was never going to stream a bot
        /// into. Nothing broke, because the spawn simply failed, but it is a
        /// per-tick entity lookup for every crewed site in the world to
        /// learn something the distance already said.
        ///
        /// Generous on purpose. The cost of being too tight is a player
        /// arriving before the staff do, and the whole point of the setting
        /// is to skip sites nobody could possibly be looking at. 0 restores
        /// the old always-try behaviour.
        /// </summary>
        public double PersonnelStaffRange = 20000.0;

        /// <summary>
        /// Least seconds between two attempts to fill the SAME post.
        ///
        /// A replacement that does not stick used to be retried on every
        /// director tick for the rest of the save. Nothing that hires
        /// people should be able to do that faster than a person would.
        /// </summary>
        public double PersonnelHireCooldownSeconds = 120.0;

        /// <summary>
        /// How many bodies one site may ever hire, as a multiple of the
        /// crew its rule asks for. Four means a three-person trade post
        /// may hire twelve people across the whole save - enough to
        /// replace losses, nowhere near enough to fill a hangar. 0 turns
        /// the limit off.
        /// </summary>
        public int PersonnelHireBudgetPerCrew = 4;

        /// <summary>
        /// Metres around a site within which its crew are counted as being
        /// AT it. Somebody who wandered further than this is not at their
        /// post, and the post may be filled again.
        /// </summary>
        public double PersonnelSiteRadius = 500.0;

        /// <summary>
        /// How far a station's prices may drift from the author's, either
        /// way, as a fraction. 0.15 is plus or minus fifteen per cent.
        ///
        /// THIS IS WHY IT IS EVER WORTH FLYING ANYWHERE. Price used to be
        /// the line's own elasticity curve and how much of it was left, and
        /// nothing else, so two stations running the same profile with the
        /// same stock quoted the same number at opposite ends of the system.
        /// There was no arbitrage anywhere in the mod - nowhere to buy low,
        /// nowhere to sell high, no reason to carry a cargo past the nearest
        /// shop. A trade network where every node prices identically is a
        /// row of vending machines.
        ///
        /// It is per REGION and per ITEM, and the second half is the one
        /// that matters. A place that is uniformly expensive is a place you
        /// avoid, which removes a destination rather than adding one. A
        /// place cheap in ore and dear in components, near one that is the
        /// reverse, is a route.
        ///
        /// Fifteen per cent sounds small and is not: it stacks with the
        /// elasticity curve, so a well-stocked cheap region against a
        /// stripped dear one is a wide gap. Set 0 for flat prices
        /// everywhere, which is exactly how every build before this one
        /// behaved.
        /// </summary>
        public double RegionalPriceSpread = 0.15;

        /// <summary>
        /// Size of a deep-space market, in metres. Stations nearer a planet
        /// than RegionPlanetReach belong to that planet instead.
        ///
        /// 500 km puts an asteroid cluster and the traffic around it in one
        /// market without joining it to the next system along.
        /// </summary>
        public double RegionCellMetres = 500000.0;

        /// <summary>
        /// Multiple of a planet's radius within which a station counts as
        /// belonging to that planet's market rather than to deep space.
        ///
        /// Three, so a station in orbit trades with the world below it. A
        /// planet and its moons and its orbital traffic are one economy;
        /// that is what a region is for.
        /// </summary>
        public double RegionPlanetReach = 3.0;

        // ==============================================================
        //  DIFFICULTY, GRACE AND THE PANIC SWITCH
        //
        //  These three settings answer the loudest complaint in this
        //  entire category of mod, and it is not close.
        //
        //  Read the comment threads on any encounter mod and the same
        //  sentences recur: "I die within the first hour of every game
        //  literally". "In over half my games I die within the first 20
        //  minutes." "Is there a way to limit the difficulty at the
        //  beginning and have it ramp up later?"
        //
        //  And the one that matters most, from a player who rejected a
        //  mod without ever installing it: "the description reads as if
        //  you can end in a death spiral without means to suspend/end
        //  it."
        //
        //  That is the whole problem. It is not that encounters are
        //  hard. It is that a player who is losing has no lever to pull,
        //  and knows it before they start.
        // ==============================================================

        /// <summary>
        /// Minutes of play before armed encounters may spawn at all.
        ///
        /// Measured in ACCUMULATED play time, not wall clock and not
        /// session length - see SchedulerState.PlayedSeconds for why
        /// either of those readings is wrong.
        ///
        /// Thirty is long enough to get a refinery and an assembler up,
        /// which is the point at which losing a ship is a setback rather
        /// than the end of the save. Zero switches the grace period off
        /// for players who want the fight immediately.
        /// </summary>
        [XmlAttribute("GraceMinutes")]
        public int GraceMinutes = 30;

        /// <summary>
        /// The panic switch. False stops every armed spawn immediately,
        /// leaving trade, traffic and stations running.
        ///
        /// It is deliberately a separate setting from GraceMinutes rather
        /// than "set grace to a huge number", because a player reaching
        /// for this is not configuring, they are trying to make something
        /// stop. /hope pause sets it; /hope resume clears it.
        /// </summary>
        [XmlAttribute("HostilesEnabled")]
        public bool HostilesEnabled = true;

        /// <summary>
        /// A named difficulty. calm, normal or hopeless.
        ///
        /// Stored as the name rather than as the numbers it expands to,
        /// so that a player who reads their config file sees a word they
        /// chose instead of a scatter of multipliers they have to reverse
        /// engineer. Difficulty.Apply does the expansion.
        /// </summary>
        [XmlAttribute("Difficulty")]
        public string Difficulty = "normal";

        /// <summary>
        /// How much this mod is allowed to say on screen: off, important
        /// or all.
        ///
        /// It defaults to "important" and did not exist before v0.48.0.
        /// Subscribers reported constant popups and there was no way at
        /// all to turn them down - VerboseLogging only ever touched the
        /// log file. See Notices in BridgeTypes.cs for the fan-out that
        /// actually caused it.
        ///
        /// Server-wide. A single player who wants silence on a shared
        /// server uses /hope quiet, which is remembered per person.
        /// </summary>
        [XmlAttribute("Notices")]
        public string Notices = "important";

        // ==============================================================
        //  THE TWO SUBSYSTEMS THAT HAD NO OFF SWITCH
        //
        //  Found by auditing the config against what the mod actually
        //  does to a player, after subscribers reported notification
        //  spam with no way to stop it. The audit asked one question of
        //  every subsystem - "if somebody hates this, what do they do?" -
        //  and these two had no answer.
        //
        //  Everything else already had a gate: BehaviourEnabled,
        //  NpcCombatEnabled, PersonnelWalk, GreetNewPlayers, Fleet.Enabled,
        //  Panels.Enabled, Mes.Enabled, Crime.Enabled, AutoAdoptModPrefabs
        //  and the rest. These are the two that were missed.
        // ==============================================================

        /// <summary>
        /// The economy: the currency, station stock, prices and trading.
        ///
        /// A third of this mod, and until now there was no way to decline
        /// it. Somebody who wants NPC encounters and does not want a mod
        /// currency in their save had to live with it or unsubscribe.
        ///
        /// False leaves encounters, crime, factions and fleet intact.
        /// </summary>
        [XmlAttribute("EconomyEnabled")]
        public bool EconomyEnabled = true;

        /// <summary>
        /// Planetary and airborne traffic - the ships that fly overhead.
        ///
        /// It had no category switch, only per-rule weights, so turning it
        /// off meant editing a dozen rules by hand. Some players find
        /// constant aircraft immersion-breaking, and on a busy dedicated
        /// server it is the part of this mod that costs the most, because
        /// airborne encounters are held up by the mod re-applying their
        /// velocity every cruise tick.
        ///
        /// False stops them being scheduled. Anything already flying
        /// finishes its run and stands down rather than dropping out of
        /// the sky mid-flight.
        /// </summary>
        [XmlAttribute("AirborneTraffic")]
        public bool AirborneTraffic = true;

        /// <summary>
        /// Workshop ids of weapon frameworks this mod must stand aside for.
        /// Comma separated, ANY one present is enough.
        ///
        /// SHIPS EMPTY, DELIBERATELY. When something else is driving the
        /// guns, two mods writing the same turret every tick is worse than
        /// either alone - the turret stutters between two minds and hits
        /// nothing. So the stand-down itself is not optional.
        ///
        /// What is optional is HOW it is detected. A workshop id is the
        /// obvious check and the weakest: a framework ships under several
        /// ids, gets reuploaded, gets copied locally for a server, and the
        /// number moves while the behaviour does not. This file already
        /// says exactly that about content gates.
        ///
        /// So the id list is the server owner's lever, not a guess baked
        /// into the build. A number typed from memory that turned out to
        /// name the wrong mod would stand this feature down in worlds that
        /// wanted it, silently, and nobody would ever find out. Empty is
        /// the honest default; the per-block check below runs regardless.
        /// </summary>
        [XmlAttribute("WeaponFrameworkMods")]
        public string WeaponFrameworkMods = "";

        /// <summary>
        /// Who drives the weapons: "auto", "always" or "never".
        ///
        /// THE SUBSCRIBER DECIDES, which is the point of the setting.
        /// Standing aside for a weapon framework is the right DEFAULT -
        /// two mods writing the same turret every tick is worse than
        /// either alone - but it is not a rule anybody handed us, and a
        /// server owner who wants this mod driving their vanilla turrets
        /// in a WeaponCore world is not wrong. They know their world.
        ///
        ///   auto    stand aside when a weapon framework is detected.
        ///           The default, and the safe reading of "we notice
        ///           other mods rather than needing them".
        ///   always  drive weapons regardless. THIS IS THE OWNER'S
        ///           OVERRIDE, NOT A MODE THIS MOD ASKS FOR. Its whole
        ///           stated relationship with a weapon framework is to
        ///           support it and stay out of its way; two mods writing
        ///           the same turret is a fight neither wins. It exists
        ///           because a world owner may have a framework installed
        ///           purely for its BLOCKS - and because a switch only we
        ///           are allowed to throw is not customisation. If you
        ///           turn it on and turrets behave oddly, turn it back.
        ///   never   never touch a weapon. Pure vanilla behaviour, for
        ///           somebody who tried this and preferred what Keen
        ///           shipped.
        ///
        /// "never" exists because an off switch that only a config file
        /// can reach is not an off switch anybody finds.
        /// </summary>
        [XmlAttribute("WeaponControl")]
        public string WeaponControl = "auto";

        [XmlIgnore] public ulong[] WeaponFrameworkModIds = new ulong[0];

        /// <summary>
        /// Whether an unarmed worker at a station may see off a player their
        /// faction has stopped tolerating: gesture, turn, go inside, shut the
        /// door.
        ///
        /// On. It costs nothing when your standing is fine, because the
        /// whole check is gated on a number that is zero for everybody who
        /// has not done anything.
        /// </summary>
        public bool PersonnelSendOff = true;

        /// <summary>
        /// Fleet command: chartering an encounter, commanding a grid you
        /// built, and the mercenary board where players hire each other's
        /// ships. All of it, on one switch.
        /// </summary>
        public FleetSettings Fleet = new FleetSettings();

        /// <summary>
        /// The block readouts: a text panel named [hope market] and the
        /// rest, the [jobs] contract board and the [rig] mining panel. One
        /// switch stops the sweep, the redraws and the buttons together.
        /// </summary>
        public PanelSettings Panels = new PanelSettings();

        /// <summary>
        /// How likely any one worker is to bother. Rolled ONCE per visit per
        /// person, not per tick - a per-tick chance is a countdown, not a
        /// chance.
        ///
        /// A third is deliberate. Every dockhand doing it reads as a scripted
        /// cutscene; one in three reads as one of them having had enough.
        /// </summary>
        public double PersonnelSendOffChance = 0.35;

        /// <summary>
        /// How close you have to be. Far enough that landing and stepping
        /// out is enough, close enough that it is clearly aimed at you.
        /// </summary>
        public double PersonnelSendOffMetres = 40.0;

        /// <summary>
        /// How long the gesture is held before they turn away. Long enough
        /// to read at a distance, short enough that it is not a stand-off.
        /// </summary>
        public double PersonnelSendOffSeconds = 3.0;

        /// <summary>
        /// Standing at or below which they will do it, or 0 to reuse
        /// Crime.TradeRefusalReputation - which is the default, and the
        /// reason there is no second number to tune. A station that will not
        /// sell to you is a station whose people are short with you.
        /// </summary>
        public int PersonnelSendOffStanding = 0;

        /// <summary>
        /// Whether a freshly spawned grid is given fuel, ammunition, power
        /// and an owner.
        ///
        /// On. Off restores the behaviour of every version before v0.41.0,
        /// which is worth being blunt about: before that release this mod
        /// spawned prefabs and did nothing to them, so anything that did
        /// not carry its own fuel arrived as an inert hull. Faction packs
        /// written for Modular Encounters Systems expect this work to be
        /// done for them; MES calls it ReplenishSystems.
        /// </summary>
        public bool ProvisionSpawns = true;

        /// <summary>
        /// Whether a rule's hulls are checked against what its role needs.
        ///
        /// A warden patrol wants weapons; a freighter wants somewhere to
        /// put cargo. Hulls that cannot fill the role are dropped from that
        /// rule for this world, and the check runs on every load, so it
        /// follows the mods you have installed rather than a list somebody
        /// maintained by hand.
        ///
        /// A rule is never left with nothing: a need no hull in the world
        /// can meet is dropped instead.
        /// </summary>
        public bool RoleEquipmentCheck = true;

        // ---- Aerodynamic Physics support, v0.40.0 ------------------
        //
        // A SEPARATE flight model that switches itself on only when
        // Aerodynamic Physics (workshop 571920453) is in the save, and
        // off when it is not. There is nothing to configure for the
        // common case; these exist so a server that does not want it can
        // say so, and so somebody debugging odd flight can move one
        // number at a time.

        /// <summary>
        /// Whether to use the force-based flight model when Aerodynamic
        /// Physics is present.
        ///
        /// On means this mod's traffic feels drag, lift and wind like
        /// everything else in that world. Off means it flies the ordinary
        /// way - which still works, and still looks fine, but its
        /// aircraft sail through weather that pushes the player around.
        /// </summary>
        /// <summary>
        /// Offer the mod's readouts in the Rich HUD terminal when Rich HUD
        /// Master is installed.
        ///
        /// Client-side and entirely optional in both directions: without
        /// Rich HUD nothing here does anything, and with it, turning this
        /// off costs a menu and nothing else. Every page shows what a chat
        /// command already shows.
        /// </summary>
        public bool RichHudSupport = true;

        /// <summary>
        /// Seconds between page refreshes while the terminal is open. Each
        /// refresh runs one command, so this is a cost dial, not a polish
        /// dial. Nothing refreshes at all while the menu is shut.
        /// </summary>
        public double RichHudRefreshSeconds = 2.0;

        public bool AeroPhysicsSupport = true;

        /// <summary>
        /// Whether traffic drifts with the wind Aerodynamic Physics
        /// reports. Needs its API to have answered; still air otherwise.
        /// </summary>
        public bool AeroFollowWind = true;

        /// <summary>
        /// How much of the wind a course carries, 0 to 1. Full wind makes
        /// a freighter a balloon; none makes it a train. See Aero.cs.
        /// </summary>
        public double AeroWindCarry = 0.66;

        /// <summary>
        /// Stiffness of the flight controller, per second. Higher holds
        /// course harder and feels less like flying; lower drifts.
        /// </summary>
        public double AeroGain = 1.6;

        /// <summary>
        /// Ceiling on what the flight model may ask for, m/s^2, INCLUDING
        /// holding itself up. Below about 10 a ship sinks in Earth-like
        /// gravity no matter what else is true.
        /// </summary>
        public double AeroMaxAcceleration = 25.0;

        /// <summary>
        /// Multiplier on the damage an NPC round does. The base figure is
        /// the ammunition's OWN number out of the game's definitions, so
        /// 1.0 means a guard's rifle hits exactly as hard as yours.
        ///
        /// Default 0.6, deliberately below parity. An NPC does not have
        /// to peek, cannot be flanked by surprise and never runs out of
        /// patience; matching a player's damage on top of that is not
        /// difficulty, it is arithmetic. Raise it if you want a fight.
        /// </summary>
        public double NpcWeaponDamageMultiplier = 0.6;

        public double MaxPlacementSlope = 0.245;

        public double MinAtmosphericThrustFraction = 0.5;

        /// <summary>
        /// Master switch for automatic prefab adoption. v0.33.0.
        ///
        /// The machinery for adopting unknown hulls has existed since
        /// v0.24.0 and it worked. Nothing used it. Every shipped rule had an
        /// empty Discover list, so installing a ship pack changed nothing
        /// and the only way to see its hulls was to type each one into the
        /// config by hand - which is not what anybody expects when they put
        /// a ship mod in the load order.
        ///
        /// So the shipped rules now carry Discover specs and this is on.
        /// Turn it off and the mod goes back to spawning exactly and only
        /// what the config names.
        /// </summary>
        public bool AutoAdoptModPrefabs = true;

        /// <summary>
        /// Names never adopted, whatever a Discover spec says. Semicolon
        /// separated, wildcards allowed, matched case-insensitively.
        ///
        /// Adoption reads every prefab a mod defines, and mods define more
        /// than their ships: build-stage snapshots, author test grids,
        /// respawn pods, projector targets, the half-finished thing left in
        /// the folder. None of that should end up on a trade route, and no
        /// shape filter catches them because a test grid can be perfectly
        /// well-formed. They are caught by name because that is the only
        /// thing they reliably have in common.
        /// </summary>
        /// <remarks>
        /// The separators are not decoration. The first version of this list
        /// said "*test*", which blocks Protest_Cruiser, Latest_Mk2 and
        /// anything else with those four letters inside a longer word - and
        /// it would have done it silently, because a prefab that is never
        /// adopted produces no log line saying so. The harness caught it.
        /// Every short word here is anchored to a word boundary; only the
        /// long, unambiguous ones are matched anywhere in the name.
        /// </remarks>
        public string DiscoveryBlocklist =
            "test*;*_test*;*-test*;* test*;*testgrid*;*testing*;*testbed*;" +
            "debug*;*_debug*;*-debug*;* debug*;" +
            "wip*;*_wip*;*-wip*;* wip*;" +
            "*template*;*example*;*placeholder*;*prototype_*;" +
            "Copy of *;*_old;*_copy;*_backup*;*-backup*;* backup*;" +
            "*respawn*;*EscapePod*;*_projector*;*blueprint_*;" +
            "*tutorial*;*scenario*;*preview*;*unfinished*";

        /// <summary>
        /// Reading other people's content packs. See MesImport.cs for what
        /// this can and cannot do - the short version is that it imports a
        /// pack's SPAWN GROUPS and none of its AI.
        /// </summary>
        public MesImportSettings Mes = new MesImportSettings();

        /// <summary>
        /// Ceiling on PERMANENT encounters - stations, ruins, wrecks that
        /// never expire.
        ///
        /// They need their own budget. Sharing one with passing traffic
        /// means every landmark that settles in permanently takes a slot
        /// out of the world's circulation and never gives it back, and
        /// after a few hours nothing spawns at all because eight ruins are
        /// holding every slot there is.
        /// </summary>
        public int MaxPermanentEncounters = 24;

        /// <summary>
        /// How long a planet must be lived on before this mod will build a
        /// station there.
        ///
        /// A player flying past a planet is not a reason to found a trade
        /// post on it. A player who has put a grid down and left it there
        /// for a few minutes is. This is the delay between the two, and it
        /// also stops a station appearing the instant somebody drops a
        /// respawn pod and immediately leaves.
        /// </summary>
        public double PlanetOccupancyDelaySeconds = 300.0;

        /// <summary>
        /// Blocks a grid needs before it counts as settling in. A landing
        /// gear and a battery is not a colony.
        /// </summary>
        public int PlanetOccupancyMinBlocks = 25;

        /// <summary>
        /// How hard to lean toward space content while no planet is settled.
        ///
        /// A player who never lands is playing the asteroid game, and the
        /// mod should be building THAT world for them rather than holding
        /// half its content in reserve for a planet nobody has visited.
        /// 1.0 disables the lean.
        /// </summary>
        public float SpaceFocusBias = 2.5f;

        /// <summary>
        /// Ceiling on FORMATIONS - anything that arrives with escorts.
        ///
        /// Small, because each one is many grids. Its own budget so a fleet
        /// action cannot be crowded out by a sky full of drifting crates,
        /// and cannot crowd them out either.
        /// </summary>
        public int MaxFleetEncounters = 3;

        /// <summary>
        /// Ceiling on CARGO RUNS.
        ///
        /// The economy needs to keep moving whatever else is going on. Give
        /// haulers their own budget and a war cannot stop the trade, which
        /// is the whole reason trade is worth raiding.
        /// </summary>
        public int MaxLogisticsEncounters = 4;

        /// <summary>
        /// How close a player has to be to protect an encounter that is
        /// LONG overdue - more than twice its lifetime past.
        ///
        /// The ordinary guard is DespawnDistance, which stops anything
        /// being yanked out from under someone. On its own that lets a
        /// player parked at their base hold expired traffic in place
        /// forever, which jams the world for exactly the people who play
        /// in one spot.
        /// </summary>
        public double OverdueDespawnRadius = 1200.0;

        /// <summary>Hard ceiling on live encounters across all rules.</summary>
        public int MaxActiveEncounters = 8;

        // ---- placement safety --------------------------------------------

        /// <summary>Metres that must be clear BEYOND the prefab's own radius.</summary>
        public double PlacementClearanceMargin = 150.0;

        /// <summary>Encounters must be at least this far from each other, in metres.</summary>
        public double MinEncounterSeparation = 2000.0;

        /// <summary>Jittered candidate points to try before giving up for this tick.</summary>
        public int PlacementAttempts = 6;

        /// <summary>
        /// Metres above the terrain to release a planetary spawn. Small on
        /// purpose: a non-static grid drops the last few metres and settles,
        /// and a static one stays exactly where it is put. Raising this makes
        /// stations hover.
        /// </summary>
        /// <summary>
        /// How high a planetary grid's LOWEST POINT starts above the
        /// surface, in metres.
        ///
        /// This used to be the altitude of the grid's ORIGIN, which is a
        /// different thing and the source of a real fault: a prefab's origin
        /// is wherever its author laid the first block, often mid-hull, so
        /// ten metres of origin altitude buried everything hanging below it.
        /// A player found a station with the bottom of its ladder in the
        /// dirt.
        ///
        /// Measuring the hull and lifting by that is the fix, which leaves
        /// this meaning what a reader would assume it meant. Keep it small:
        /// a static station does not fall, so whatever is set here is where
        /// it stays.
        /// </summary>
        public double PlanetSpawnAltitude = 0.5;

        /// <summary>
        /// Surface gravity, in g, above which a body is not a place to put an
        /// encounter. A planetary spawn whose landing site exceeds this is
        /// rejected and another candidate is tried.
        ///
        /// This exists because "planet" is a category the engine assigns, not a
        /// judgement about whether anything can live there. Planet mods ship
        /// bodies that are MyPlanet entities and are not worlds -- a black hole
        /// at 100,000 g, a star -- and GetClosestPlanet returns them like any
        /// other. Without this, flying within a few kilometres of one is enough
        /// to make it the nearest planet, and an outpost gets built on an event
        /// horizon.
        ///
        /// 5 g is comfortably above anything habitable (vanilla tops out at
        /// 1.1 g, and modded heavy worlds rarely pass 3) and far below anything
        /// hostile enough to matter. Set 0 to disable the check.
        /// </summary>
        public double MaxPlacementGravityG = 5.0;

        /// <summary>Probability that an eligible tick actually spawns. Keeps timing irregular.</summary>
        public float SpawnChance = 0.35f;

        /// <summary>
        /// Deterministic seed. Same seed plus same sequence of ticks gives the
        /// same encounters - useful for reproducing a bug report.
        /// </summary>
        public int Seed = 1337;

        /// <summary>Master switch. False means the scheduler evaluates nothing.</summary>
        public bool Enabled = true;

        /// <summary>Log every decision, including rejections. Noisy; off by default.</summary>
        public bool VerboseLogging = false;

        [XmlArray("Rules")]
        [XmlArrayItem("Rule")]
        public List<EncounterRule> Rules = new List<EncounterRule>();

        /// <summary>
        /// Named sets of tradeable lines. A station rule points at one by
        /// name. Editing a profile and running /hope reload changes what
        /// every station using it sells, without respawning anything.
        /// </summary>
        /// <summary>
        /// Faction pairs to put at war when the world loads, so their AI
        /// turrets actually engage each other instead of two fleets sitting
        /// politely in formation. Tags that do not exist here are skipped
        /// with a note - a war needs both sides present.
        /// </summary>
        [XmlArray("FactionWars")]
        [XmlArrayItem("War")]
        public List<FactionWar> FactionWars = new List<FactionWar>();

        /// <summary>
        /// The mod's own currency. Entirely separate from Space Engineers
        /// credits: nothing converts between them, and no store block Offer
        /// is ever left buyable, so the two economies cannot leak into each
        /// other.
        /// </summary>
        public CurrencySettings Currency = new CurrencySettings();

        /// <summary>
        /// Scales station spacing and hauler range with the player's actual
        /// travel capability. See ReachSettings for why.
        /// </summary>
        public ReachSettings Reach = new ReachSettings();

        /// <summary>
        /// Law, contraband, standing and honest work. See CrimeSettings.
        /// </summary>
        public CrimeSettings Crime = new CrimeSettings();

        // ---- what the world says, v0.39.0 --------------------------
        //
        // A Tracery-style grammar, in the config rather than in code,
        // because that was the whole point of writing an expander instead
        // of a string table: a server owner renaming the frontier should
        // not need a compiler.
        //
        // Every draw is deterministic against an encounter's own id, so a
        // station keeps its name across a reload. A grammar wired to an
        // ambient random would give the frontier a fresh set of place
        // names every restart, which is worse than having none.

        /// <summary>
        /// Whether stations get generated names at all. Off falls back to
        /// the rule name, exactly as every version before v0.39.0.
        /// </summary>
        public bool SiteNames = true;

        /// <summary>
        /// The grammar. Symbols this mod expands by name:
        ///
        ///     stationName   a trading post or outpost
        ///     minerName     a mining site
        ///     wardenName    a warden post
        ///     syndicateName a syndicate hole
        ///     rumour        one line of frontier gossip
        ///
        /// Anything else is yours. Missing symbols are reported on load
        /// rather than printed as ((brokenSymbol)) to a player.
        /// </summary>
        [XmlArray("Grammar")]
        [XmlArrayItem("Rule")]
        public List<GrammarRule> Grammar = new List<GrammarRule>();

        /// <summary>
        /// The shipped grammar. Kept as a method rather than a field
        /// initialiser so a config that has DELETED a rule keeps it
        /// deleted - restoring it on every load would make the file
        /// uneditable, which is the opposite of the point.
        /// </summary>
        public static List<GrammarRule> DefaultGrammar()
        {
            return new List<GrammarRule>
            {
                new GrammarRule("stationName", "#stationAdj# #stationNoun#",
                                               "#stationNoun# #ordinal#",
                                               "#surname# #stationNoun#"),
                new GrammarRule("stationAdj", "Cold", "Far", "Iron", "Quiet", "Long",
                                              "Broken", "High", "Low", "Old", "Deep"),
                new GrammarRule("stationNoun", "Anchorage", "Reach", "Landing", "Halt",
                                               "Crossing", "Waypoint", "Depot", "Yard"),
                new GrammarRule("ordinal", "II", "III", "IV", "V", "VI", "IX", "XI"),
                new GrammarRule("surname", "Ruiz", "Okonkwo", "Petrov", "Sandoval",
                                           "Hale", "Nakamura", "Vance", "Osei"),

                new GrammarRule("minerName", "#mineAdj# #mineNoun#", "#surname# #mineNoun#"),
                new GrammarRule("mineAdj", "Deeprock", "Slag", "Ore", "Grey", "Bitter",
                                           "Hollow", "Rust"),
                new GrammarRule("mineNoun", "Cut", "Shaft", "Pit", "Seam", "Face",
                                            "Workings", "Claim"),

                new GrammarRule("wardenName", "#wardenAdj# #wardenNoun#"),
                new GrammarRule("wardenAdj", "Standing", "Iron", "Cold", "Long",
                                             "Fair", "Steady"),
                new GrammarRule("wardenNoun", "Watch", "Post", "Station", "Picket",
                                              "Line", "Gate"),

                new GrammarRule("syndicateName", "#synAdj# #synNoun#", "the #synNoun#"),
                new GrammarRule("synAdj", "Quiet", "Back", "Last", "Blind", "Crooked",
                                          "Thin"),
                new GrammarRule("synNoun", "Door", "Room", "Corner", "Hole", "Shelf",
                                           "Ledger", "Arrangement"),

                new GrammarRule("rumour",
                    "they say #faction# lost a hauler over #stationName#",
                    "there is #cargo# going cheap at #stationName#",
                    "nobody has seen the #role# at #stationName# for a week",
                    "#faction# is short of #cargo# and paying for it",
                    "somebody put a #role# in the ground out past #stationName#",
                    "the #role# at #stationName# asks no questions",
                    "#faction# stopped running the #stationName# line last month",
                    "there is work at #stationName#, if you are not particular"),
                new GrammarRule("faction", "Haulage", "the Guild", "the Wardens",
                                           "the Syndicate"),
                new GrammarRule("cargo", "an ice shipment", "an ore consignment",
                                         "a uranium crate", "a pallet of thrusters",
                                         "somebody else's cargo"),
                new GrammarRule("role", "quartermaster", "engineer", "dealer",
                                        "foreman", "pilot", "medic")
            };
        }

        /// <summary>
        /// NPC factions the mod creates on world load. Without these, the
        /// trade network has no owners, and a crime against it has no
        /// victim.
        /// </summary>
        [XmlArray("ModFactions")]
        [XmlArrayItem("Faction")]
        public List<ModFaction> ModFactions = new List<ModFaction>();

        /// <summary>Tags of the factions this mod created, resolved once at load.</summary>
        [XmlIgnore]
        public List<string> LawfulTags = new List<string>();

        [XmlIgnore]
        public string SyndicateTag = "";

        [XmlArray("EconomyProfiles")]
        [XmlArrayItem("Profile")]
        public List<EconomyProfile> EconomyProfiles = new List<EconomyProfile>();

        /// <summary>Seconds between economy ticks. Restock is rate-based, so this only affects granularity.</summary>
        public double EconomyTickSeconds = 60.0;

        /// <summary>
        /// Stock EVERY store block this mod can reach, including those on
        /// stations it did not spawn - vanilla economy stations, content-pack
        /// stations, anything with a store block.
        ///
        /// This deliberately competes with the game's own restocker on those
        /// blocks. Turn it off to leave everything except this mod's own
        /// stations alone.
        /// </summary>
        public bool StockAllStores = true;

        /// <summary>Profile applied to a store block that is not one of this mod's stations.</summary>
        public string DefaultStoreProfile = "TradeOutpost";

        /// <summary>
        /// Whether buying and selling reach into the ship the player is
        /// aboard, not only their suit.
        ///
        /// On by default, and it should stay on. A suit holds about 400
        /// litres; an hour of mining does not. With this off, a player
        /// cannot sell the ore they came to sell.
        /// </summary>
        public bool TradeUsesShipInventory = true;

        /// <summary>
        /// Metres from the player that goods may be traded out of.
        ///
        /// This is what makes a base a base. Stand in your hangar and the
        /// containers around you are tradeable without sitting in a seat,
        /// so the place you store things is the place you sell them from.
        ///
        /// Bounded on purpose, and the bound is the point. The entire
        /// economy rests on goods having to BE somewhere - letting a player
        /// sell out of a base on another planet would delete every cargo
        /// run in the mod at a stroke. You still have to be near a market,
        /// and the goods still have to be near you.
        /// </summary>
        public double TradeReachMetres = 150.0;

        /// <summary>Metres from a player within which foreign store blocks are looked for.</summary>
        public double StoreScanRadius = 30000.0;

        public EncounterConfig() { }

        /// <summary>
        /// Written on first run so there is always something to edit. Spawn
        /// group names here are vanilla; if a group is missing the rule is
        /// skipped with a warning rather than failing.
        /// </summary>
        public static EncounterConfig CreateDefault()
        {
            var c = new EncounterConfig();

            AddFactions(c);
            AddAmbient(c);
            AddDistressChain(c);
            AddPirateEscalation(c);
            AddDerelictExpedition(c);
            AddColonyCollapse(c);
            AddEconomy(c);
            AddFactionWar(c);
            AddTheLaw(c);
            AddBosses(c);
            AddPlanetside(c);
            AddPlanetaryTraffic(c);
            AddGroundVehicles(c);
            AddTexture(c);

            // Last, because it reads the rules that were just added and
            // derives a discovery spec from each one's own shape.
            c.AttachShippedDiscovery(true);

            return c;
        }

        // ==================================================================
        //  AMBIENT - the background traffic. No story, no flags. These are
        //  what the world does when nothing in particular is happening.
        // ==================================================================

        private static void AddAmbient(EncounterConfig c)
        {
            c.Rules.Add(new EncounterRule
            {
                Name = "SpaceCargo",
                Environment = Environment.Space,
                Weight = 3f,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C00_Builder_Hauler"),
                    new PrefabChoice("C10_Mining_Carriage"),
                    new PrefabChoice("C20_Trade_PrivateSail"),
                    new PrefabChoice("C22_Trade_Merchant"),
                    new PrefabChoice("C23_Trade_SolarBarge"),
                    new PrefabChoice("C21_Trade_ConsignmentDrone"),
                    // Rare: an escorted run is worth noticing.
                    new PrefabChoice("C30_Military_Escort", 0.25f)
                },
                BeaconName = "Commercial Transit",
                RandomizeCargo = true,
                DriftSpeedMin = 5.0,
                DriftSpeedMax = 20.0,
                MinPlayerDistance = 3000.0,
                MaxPlayerDistance = 12000.0,
                CooldownSeconds = 1200.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 5400.0,
                DespawnDistance = 8000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "SpacePirate",
                Environment = Environment.Space,
                Weight = 2f,
                Faction = "SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C40_Pirate_Vulture"),
                    new PrefabChoice("C41_Pirate_Carriage"),
                    new PrefabChoice("C42_Pirate_SalvageCarrier"),
                    new PrefabChoice("C43_Pirate_ScoutDrone"),
                    new PrefabChoice("RE09_PirateCutter"),
                    new PrefabChoice("RE07_PirateSmuggler")
                },
                RandomizeCargo = true,
                DriftSpeedMin = 10.0,
                DriftSpeedMax = 30.0,
                MinPlayerDistance = 4000.0,
                MaxPlayerDistance = 14000.0,
                CooldownSeconds = 1800.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 5400.0,
                DespawnDistance = 8000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "SpaceWreck",
                Environment = Environment.Space,
                Weight = 3f,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("RE11_SolarBargeWreck"),
                    new PrefabChoice("RE12_D2HaulerWreck"),
                    new PrefabChoice("RE13_WreckedHauler"),
                    new PrefabChoice("RE14_StratoFreighterWreck"),
                    new PrefabChoice("RE15_PrivateSailWreck"),
                    new PrefabChoice("RE16_CorvetteWreck"),
                    new PrefabChoice("RE02_Hullbreaker"),
                    // Rare: a whole broken station is an event, not scenery.
                    new PrefabChoice("RE17_FracturedStation", 0.3f)
                },
                DriftSpeedMin = 0.5,
                DriftSpeedMax = 4.0,
                MinPlayerDistance = 2000.0,
                MaxPlayerDistance = 10000.0,
                CooldownSeconds = 900.0,
                MaxConcurrent = 3,
                LifetimeSeconds = 0.0,
                DespawnDistance = 5000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "PlanetaryWreck",
                Environment = Environment.Planet,
                Weight = 3f,
                SpawnStatic = true,
                // Came down rather than parked.
                GroundClearance = -2.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P17_RustedRover"),
                    new PrefabChoice("P19_RustedShuttle"),
                    new PrefabChoice("P21_RustedExplorer"),
                    new PrefabChoice("P23_RustedColonyShip"),
                    new PrefabChoice("P26_HaulerWreck"),
                    new PrefabChoice("P27_TradeRunnerWreck"),
                    new PrefabChoice("P29_WreckedHopper")
                },
                MinPlayerDistance = 1500.0,
                MaxPlayerDistance = 6000.0,
                CooldownSeconds = 1800.0,
                MaxConcurrent = 3,
                LifetimeSeconds = 0.0,
                DespawnDistance = 5000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "PlanetaryOutpost",
                Personnel = 2,
                Environment = Environment.Planet,
                Weight = 2f,
                SpawnStatic = true,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P1_SupplyPost"),
                    new PrefabChoice("P2_StorageDepot"),
                    new PrefabChoice("P5_ProspectingStation"),
                    new PrefabChoice("P7_FieldResearchOutpost"),
                    new PrefabChoice("P14_SalvageYard"),
                    new PrefabChoice("P30_AbandonedFarmstead")
                },
                RandomizeCargo = true,
                MinPlayerDistance = 2500.0,
                MaxPlayerDistance = 8000.0,
                CooldownSeconds = 2400.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 0.0,
                DespawnDistance = 6000.0
            });
        }

        // ==================================================================
        //  ECONOMY - persistent stations and the traffic between them.
        //
        //  These are the only rules in the mod that produce something meant
        //  to still be there next week.
        // ==================================================================


        // ==============================================================
        //  THE WAR
        //
        //  Two NPC factions that shoot at each other, and a player who can
        //  tip it. Everything here leans on two mechanics: FactionWars,
        //  which makes the turrets care, and Escorts, which puts both sides
        //  in the same place at the same time.
        //
        //  Faction tags are LISTS. "FCTR,SPRT" prefers the Factorum and
        //  falls back to the pirates, so a world with neither still runs
        //  and a world with a mod's own factions can name them first.
        // ==============================================================

        private const string SideA = "SPRT";          // the pirates, everywhere
        private const string SideB = "FCTR,SPRT";     // the Factorum where present

        private static void AddFactionWar(EncounterConfig c)
        {
            c.FactionWars.Add(new FactionWar("SPRT", "FCTR"));

            // The war that the economy is actually fought in. The syndicate
            // and the people it steals from are not on speaking terms, and
            // the Wardens are paid by the latter - so their turrets engage,
            // convoys need escorting, and prices move. See
            // CrimeSettings.WarPriceMultiplier.
            c.FactionWars.Add(new FactionWar(TagSyndicate, TagWardens));
            c.FactionWars.Add(new FactionWar(TagSyndicate, TagHaulage));
            c.FactionWars.Add(new FactionWar(TagSyndicate, TagMiners));

            // ---- the line ships, escort-only ----------------------------
            // These never spawn on their own. They exist to fill out somebody
            // else's formation, which is why they carry no cooldown worth
            // speaking of and no story flags.

            c.Rules.Add(new EncounterRule
            {
                Name = "WarFighterA",
                Environment = Environment.Space,
                EscortOnly = true,
                Faction = SideA,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_Pirate_Bandit"),
                    new PrefabChoice("DS_Pirate_Scimitar"),
                    new PrefabChoice("DS_SnubShipGatling")
                },
                BeaconName = "RAIDER",
                MaxConcurrent = 12,
                LifetimeSeconds = 5400.0,
                DespawnDistance = 9000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "WarFighterB",
                Environment = Environment.Space,
                EscortOnly = true,
                Faction = SideB,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_Factorum_RailDrone"),
                    new PrefabChoice("DS_TwinrailDrone"),
                    new PrefabChoice("DS_Sentinel")
                },
                BeaconName = "INTERCEPTOR",
                MaxConcurrent = 12,
                LifetimeSeconds = 5400.0,
                DespawnDistance = 9000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "WarHeavyA",
                Environment = Environment.Space,
                EscortOnly = true,
                Faction = SideA,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_Pirate_Bruiser_A"),
                    new PrefabChoice("DS_Pirate_Bruiser_R"),
                    new PrefabChoice("C41_Pirate_Carriage", 0.6f)
                },
                BeaconName = "RAIDER - HEAVY",
                MaxConcurrent = 6,
                LifetimeSeconds = 5400.0,
                DespawnDistance = 9000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "WarHeavyB",
                Environment = Environment.Space,
                EscortOnly = true,
                Faction = SideB,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_MilitaryHeavyDrone"),
                    new PrefabChoice("DS_Harbinger"),
                    new PrefabChoice("C32_Military_MissileFrigate", 0.6f)
                },
                BeaconName = "LINE FRIGATE",
                MaxConcurrent = 6,
                LifetimeSeconds = 5400.0,
                DespawnDistance = 9000.0
            });

            // ---- what you actually run into -----------------------------

            // A patrol. One side, alone, going about its business. This is
            // the rule that tells a player there is a war on at all.
            c.Rules.Add(new EncounterRule
            {
                Name = "WarPatrol",
                Environment = Environment.Space,
                Weight = 2f,
                Faction = SideA,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_Pirate_Scavenger"),
                    new PrefabChoice("DS_PirateCorsair"),
                    new PrefabChoice("DS_Pirate_Bandit")
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("WarFighterA", 1, 2, 120.0, 400.0)
                },
                BeaconName = "PATROL - KEEP CLEAR",
                DriftSpeedMin = 8.0,
                DriftSpeedMax = 18.0,
                MinPlayerDistance = 3000.0,
                MaxPlayerDistance = 12000.0,
                CooldownSeconds = 1200.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 4200.0,
                DespawnDistance = 8000.0,
                SetsFlagsOnSpawn = new List<string> { "war_seen" }
            });

            // A skirmish. Both sides, close enough to be already fighting
            // when you arrive. The player picks a side by picking a target.
            c.Rules.Add(new EncounterRule
            {
                Name = "WarSkirmish",
                Environment = Environment.Space,
                Weight = 1.6f,
                Faction = SideA,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_Pirate_Bruiser_A"),
                    new PrefabChoice("DS_PirateCorsair")
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("WarFighterA", 1, 2, 200.0, 500.0),
                    new EscortSpec("WarFighterB", 2, 3, 400.0, 900.0)
                },
                BeaconName = "CONTACT - ENGAGED",
                MinPlayerDistance = 2500.0,
                MaxPlayerDistance = 10000.0,
                CooldownSeconds = 1800.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 3600.0,
                DespawnDistance = 7000.0,
                RequiresFlags = new List<string> { "war_seen" },
                SetsFlagsOnSpawn = new List<string> { "war_hot" }
            });

            // A staging post. Static, defended, and the reason patrols keep
            // turning up in this part of space.
            c.Rules.Add(new EncounterRule
            {
                Name = "WarStagingPost",
                Environment = Environment.Space,
                Weight = 1f,
                Faction = SideA,
                SpawnStatic = true,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("RE19_PirateDepot"),
                    new PrefabChoice("RE03_PirateOutpost"),
                    new PrefabChoice("RE24_PirateHideout")
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("WarFighterA", 2, 3, 250.0, 700.0),
                    new EscortSpec("WarHeavyA", 0, 1, 400.0, 900.0)
                },
                BeaconName = "STAGING POST - RESTRICTED",
                RandomizeCargo = true,
                MinPlayerDistance = 5000.0,
                MaxPlayerDistance = 16000.0,
                CooldownSeconds = 5400.0,
                MaxConcurrent = 1,
                MaxTotalSpawns = 3,
                LifetimeSeconds = 0.0,
                DespawnDistance = 14000.0,
                RequiresFlags = new List<string> { "war_seen" },
                SetsFlagsOnDestroyed = new List<string> { "war_post_broken" }
            });

            // Their supply line. Slow, laden, badly escorted - the softest
            // way for a player to matter.
            c.Rules.Add(new EncounterRule
            {
                Name = "WarSupplyColumn",
                Environment = Environment.Space,
                Weight = 1.4f,
                Faction = SideA,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C41_Pirate_Carriage"),
                    new PrefabChoice("C42_Pirate_SalvageCarrier")
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("WarFighterA", 1, 3, 150.0, 450.0)
                },
                BeaconName = "COLUMN - LADEN",
                RandomizeCargo = true,
                DriftSpeedMin = 6.0,
                DriftSpeedMax = 14.0,
                MinPlayerDistance = 2500.0,
                MaxPlayerDistance = 11000.0,
                CooldownSeconds = 1500.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 4200.0,
                DespawnDistance = 7500.0,
                RequiresFlags = new List<string> { "war_seen" },
                SetsFlagsOnDestroyed = new List<string> { "war_column_taken" }
            });

            // The fleet action. Once the war is hot, both sides commit -
            // eight to twelve ships in one place, and nobody is looking at
            // the player until they do something about it.
            c.Rules.Add(new EncounterRule
            {
                Name = "WarFleetAction",
                Environment = Environment.Space,
                Weight = 0.8f,
                Faction = SideB,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C32_Military_MissileFrigate"),
                    new PrefabChoice("DS_MilitaryHeavyDrone")
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("WarFighterB", 2, 3, 300.0, 800.0),
                    new EscortSpec("WarHeavyB", 1, 2, 500.0, 1100.0),
                    new EscortSpec("WarFighterA", 3, 4, 900.0, 1800.0),
                    new EscortSpec("WarHeavyA", 1, 2, 1100.0, 2000.0)
                },
                BeaconName = "FLEET ACTION - IN PROGRESS",
                MinPlayerDistance = 4000.0,
                MaxPlayerDistance = 13000.0,
                CooldownSeconds = 7200.0,
                MaxConcurrent = 1,
                MaxTotalSpawns = 4,
                LifetimeSeconds = 3600.0,
                DespawnDistance = 11000.0,
                RequiresFlags = new List<string> { "war_hot" },
                SetsFlagsOnSpawn = new List<string> { "war_fleet_seen" }
            });

            // Consequence. Break their staging post or take their column and
            // somebody comes looking, at the place it happened.
            c.Rules.Add(new EncounterRule
            {
                Name = "WarReprisal",
                Environment = Environment.Space,
                Faction = SideA,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_Pirate_Bruiser_R"),
                    new PrefabChoice("DS_Pirate_ShakedownDrone")
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("WarFighterA", 2, 3, 150.0, 500.0)
                },
                BeaconName = "REPRISAL",
                RespondsToRules = new List<string> { "WarStagingPost", "WarSupplyColumn" },
                ResponseDelaySeconds = 420.0,
                ResponseWindowSeconds = 5400.0,
                ResponseDistance = 2200.0,
                ResponsePlayerRange = 16000.0,
                MaxConcurrent = 1,
                CooldownSeconds = 2400.0,
                LifetimeSeconds = 3600.0,
                DespawnDistance = 8000.0
            });
        }


        // ==============================================================
        //  BOSSES
        //
        //  Once per world, named, escorted, and worth the trouble. Each one
        //  is a normal rule with MaxTotalSpawns 1, a guard detail, and a
        //  flag on its death - so the world can notice it happened.
        //
        //  Phases are built out of the response system rather than a new
        //  mechanic: killing the boss's guard summons the next wave, and
        //  killing the boss summons its last stand.
        // ==============================================================

        private static void AddBosses(EncounterConfig c)
        {
            // ---- shared guard details, escort-only ----------------------

            c.Rules.Add(new EncounterRule
            {
                Name = "BossGuard",
                Environment = Environment.Space,
                EscortOnly = true,
                Faction = "SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_Pirate_Bruiser_A"),
                    new PrefabChoice("DS_Pirate_Scimitar"),
                    new PrefabChoice("DS_SnubShipAutocannon")
                },
                BeaconName = "ESCORT",
                MaxConcurrent = 10,
                LifetimeSeconds = 0.0,
                DespawnDistance = 12000.0,
                SetsFlagsOnDestroyed = new List<string> { "boss_guard_down" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "BossSentry",
                Environment = Environment.Any,
                EscortOnly = true,
                Faction = "SPRT",
                SpawnStatic = true,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("RE18_AutonomousGunShip"),
                    new PrefabChoice("DS_AutomatedGunShip")
                },
                BeaconName = "AUTOMATED DEFENCE",
                MaxConcurrent = 10,
                LifetimeSeconds = 0.0,
                DespawnDistance = 12000.0
            });

            // ---- 1. the Hullbreaker ------------------------------------
            // The first one most players meet. Big, slow, and it does not
            // chase - which makes leaving an option, and staying a choice.

            c.Rules.Add(new EncounterRule
            {
                Name = "BossHullbreaker",
                Environment = Environment.Space,
                Weight = 0.7f,
                Faction = "SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("RE02_Hullbreaker")
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("BossGuard", 2, 3, 300.0, 700.0)
                },
                BeaconName = "HULLBREAKER",
                RandomizeCargo = true,
                MinPlayerDistance = 4000.0,
                MaxPlayerDistance = 14000.0,
                CooldownSeconds = 10800.0,
                MaxConcurrent = 1,
                MaxTotalSpawns = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 13000.0,
                SetsFlagsOnSpawn = new List<string> { "boss_hullbreaker_found" },
                SetsFlagsOnDestroyed = new List<string> { "boss_hullbreaker_dead" }
            });

            // Phase two. Kill the escort and the ship calls in more, at the
            // wreck, five minutes later.
            c.Rules.Add(new EncounterRule
            {
                Name = "BossHullbreakerWave",
                Environment = Environment.Space,
                Faction = "SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_Pirate_ShakedownDrone"),
                    new PrefabChoice("DS_Pirate_Bruiser_R")
                },
                BeaconName = "HULLBREAKER - SUPPORT",
                RespondsToRules = new List<string> { "BossGuard" },
                ResponseDelaySeconds = 300.0,
                ResponseWindowSeconds = 2700.0,
                ResponseDistance = 900.0,
                ResponsePlayerRange = 12000.0,
                RequiresFlags = new List<string> { "boss_hullbreaker_found" },
                BlockedByFlags = new List<string> { "boss_hullbreaker_dead" },
                MaxConcurrent = 2,
                CooldownSeconds = 600.0,
                LifetimeSeconds = 2700.0,
                DespawnDistance = 9000.0
            });

            // ---- 2. the Corsair ----------------------------------------
            // Fast, and it turns up where you have already been. Only after
            // the pirates have a reason to know your face.

            c.Rules.Add(new EncounterRule
            {
                Name = "BossCorsair",
                Environment = Environment.Space,
                Weight = 0.7f,
                Faction = "SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_PirateCorsair"),
                    new PrefabChoice("RE10_Privateer")
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("BossGuard", 1, 2, 200.0, 500.0)
                },
                BeaconName = "THE CORSAIR",
                DriftSpeedMin = 12.0,
                DriftSpeedMax = 26.0,
                MinPlayerDistance = 2500.0,
                MaxPlayerDistance = 9000.0,
                CooldownSeconds = 9000.0,
                MaxConcurrent = 1,
                MaxTotalSpawns = 1,
                LifetimeSeconds = 5400.0,
                DespawnDistance = 10000.0,
                RequiresAnyFlags = new List<string> { "pirate_hunter_killed", "war_seen" },
                SetsFlagsOnDestroyed = new List<string> { "boss_corsair_dead" }
            });

            // ---- 3. the Salvage King -----------------------------------
            // A static hulk with a guard ring, sitting on everything it has
            // ever taken. Bring something with a grinder.

            c.Rules.Add(new EncounterRule
            {
                Name = "BossSalvageKing",
                Environment = Environment.Space,
                Weight = 0.6f,
                Faction = "SPRT",
                SpawnStatic = true,
                // Came down rather than parked.
                GroundClearance = -1.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C42_Pirate_SalvageCarrier"),
                    new PrefabChoice("RE29_OldSalvager")
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("BossSentry", 2, 3, 200.0, 550.0),
                    new EscortSpec("BossGuard", 1, 2, 400.0, 900.0)
                },
                BeaconName = "SALVAGE YARD - PRIVATE",
                RandomizeCargo = true,
                MinPlayerDistance = 5000.0,
                MaxPlayerDistance = 15000.0,
                CooldownSeconds = 10800.0,
                MaxConcurrent = 1,
                MaxTotalSpawns = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 13000.0,
                SetsFlagsOnDestroyed = new List<string> { "boss_salvageking_dead" }
            });

            // ---- 4. the Warden -----------------------------------------
            // The one that only exists once the others are gone. Everything
            // the world has learned about the player, in one hull.

            c.Rules.Add(new EncounterRule
            {
                Name = "BossWarden",
                Environment = Environment.Space,
                Weight = 0.5f,
                Faction = "FCTR,SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_Harbinger"),
                    new PrefabChoice("DS_Adjudicator"),
                    new PrefabChoice("RE26_Mercenary2", 0.6f)
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("BossGuard", 2, 4, 350.0, 900.0),
                    new EscortSpec("BossSentry", 1, 2, 250.0, 600.0)
                },
                BeaconName = "WARDEN - YOU ARE LOGGED",
                MinPlayerDistance = 4500.0,
                MaxPlayerDistance = 12000.0,
                CooldownSeconds = 14400.0,
                MaxConcurrent = 1,
                MaxTotalSpawns = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 12000.0,
                RequiresAnyFlags = new List<string> {
                    "boss_hullbreaker_dead", "boss_corsair_dead", "boss_salvageking_dead"
                },
                SetsFlagsOnDestroyed = new List<string> { "boss_warden_dead" }
            });

            // The last stand. Kill the Warden and its remaining hulls stop
            // holding formation and come at you.
            c.Rules.Add(new EncounterRule
            {
                Name = "BossWardenLastStand",
                Environment = Environment.Space,
                Faction = "FCTR,SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_MilitaryHeavyDrone"),
                    new PrefabChoice("DS_Avenger")
                },
                BeaconName = "WARDEN - FINAL PROTOCOL",
                RespondsToRules = new List<string> { "BossWarden" },
                ResponseDelaySeconds = 60.0,
                ResponseWindowSeconds = 900.0,
                ResponseDistance = 700.0,
                ResponsePlayerRange = 9000.0,
                MaxConcurrent = 3,
                CooldownSeconds = 0.0,
                LifetimeSeconds = 2700.0,
                DespawnDistance = 9000.0
            });
        }


        // ==============================================================
        //  PLANETSIDE AND DERELICT
        //
        //  The mod leans spaceward, so this is the ballast. Ground content
        //  is mostly static: it sits there, it does not chase, and it is
        //  worth walking into. LifetimeSeconds 0 on the permanent ones -
        //  a ruin that despawns was never a ruin.
        // ==============================================================

        private static void AddPlanetside(EncounterConfig c)
        {
            c.Rules.Add(new EncounterRule
            {
                Name = "PlanetaryRuin",
                Environment = Environment.Planet,
                Weight = 1.8f,
                SpawnStatic = true,
                // Came down rather than parked.
                GroundClearance = -2.5,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P30_AbandonedFarmstead"),
                    new PrefabChoice("P28_LogisticsPost"),
                    new PrefabChoice("P7_FieldResearchOutpost"),
                    new PrefabChoice("P1_SupplyPost")
                },
                BeaconName = "",
                RandomizeCargo = true,
                MinPlayerDistance = 900.0,
                MaxPlayerDistance = 5000.0,
                CooldownSeconds = 1500.0,
                MaxConcurrent = 3,
                LifetimeSeconds = 0.0,
                DespawnDistance = 6000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "CrashedConvoy",
                Environment = Environment.Planet,
                Weight = 1.5f,
                SpawnStatic = true,
                // Came down rather than parked.
                GroundClearance = -2.5,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P26_HaulerWreck"),
                    new PrefabChoice("P27_TradeRunnerWreck"),
                    new PrefabChoice("P29_WreckedHopper"),
                    new PrefabChoice("P21_RustedExplorer", 0.7f)
                },
                BeaconName = "EMERGENCY LOCATOR - WEAK",
                RandomizeCargo = true,
                MinPlayerDistance = 1200.0,
                MaxPlayerDistance = 6000.0,
                CooldownSeconds = 1500.0,
                MaxConcurrent = 3,
                LifetimeSeconds = 0.0,
                DespawnDistance = 7000.0,
                SetsFlagsOnSpawn = new List<string> { "convoy_wreck_found" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "FrozenColony",
                Environment = Environment.Planet,
                Weight = 0.9f,
                SpawnStatic = true,
                // Came down rather than parked.
                GroundClearance = -2.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P22_FrozenColonyShip"),
                    new PrefabChoice("P23_RustedColonyShip"),
                    new PrefabChoice("P20_FrozenExplorer", 0.6f)
                },
                BeaconName = "COLONY SHIP - NO RESPONSE",
                RandomizeCargo = true,
                MinPlayerDistance = 2000.0,
                MaxPlayerDistance = 8000.0,
                CooldownSeconds = 5400.0,
                MaxConcurrent = 1,
                MaxTotalSpawns = 3,
                LifetimeSeconds = 0.0,
                DespawnDistance = 9000.0
            });

            // Somebody still owns this one, and the turrets know it.
            c.Rules.Add(new EncounterRule
            {
                Name = "HostileInstallation",
                Environment = Environment.Planet,
                Weight = 1.1f,
                Faction = "SPRT",
                SpawnStatic = true,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P13_PirateRelayPost"),
                    new PrefabChoice("P15_PirateStronghold", 0.6f),
                    new PrefabChoice("P14_SalvageYard")
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("BossSentry", 1, 2, 120.0, 350.0)
                },
                BeaconName = "RESTRICTED - LETHAL RESPONSE",
                RandomizeCargo = true,
                MinPlayerDistance = 2500.0,
                MaxPlayerDistance = 9000.0,
                CooldownSeconds = 3600.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 0.0,
                DespawnDistance = 8000.0,
                SetsFlagsOnDestroyed = new List<string> { "installation_cleared" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "MilitaryOutpost",
                Environment = Environment.Planet,
                Weight = 0.9f,
                Faction = "FCTR,SPRT",
                SpawnStatic = true,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P10_MilitaryBarracks"),
                    new PrefabChoice("P11_VanguardOutpost"),
                    new PrefabChoice("P12_MilitaryWatchtower")
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("BossSentry", 1, 2, 150.0, 400.0)
                },
                BeaconName = "GARRISON",
                RandomizeCargo = true,
                MinPlayerDistance = 3000.0,
                MaxPlayerDistance = 10000.0,
                CooldownSeconds = 5400.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 9000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "StrandedRover",
                Environment = Environment.Planet,
                Weight = 2f,
                SpawnStatic = true,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P16_FrozenRover"),
                    new PrefabChoice("P17_RustedRover"),
                    new PrefabChoice("P18_FrozenShuttle"),
                    new PrefabChoice("P19_RustedShuttle")
                },
                BeaconName = "",
                RandomizeCargo = true,
                MinPlayerDistance = 600.0,
                MaxPlayerDistance = 3500.0,
                CooldownSeconds = 900.0,
                MaxConcurrent = 4,
                LifetimeSeconds = 0.0,
                DespawnDistance = 5000.0
            });

            // Whatever the alien wrecks are, they are not ours.
            c.Rules.Add(new EncounterRule
            {
                Name = "AnomalousWreck",
                Environment = Environment.Planet,
                Weight = 0.5f,
                SpawnStatic = true,
                // Came down rather than parked.
                GroundClearance = -2.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P24_Alien1"),
                    new PrefabChoice("P25_Alien2", 0.5f)
                },
                BeaconName = "SIGNAL - UNRECOGNISED FORMAT",
                MinPlayerDistance = 2000.0,
                MaxPlayerDistance = 9000.0,
                CooldownSeconds = 9000.0,
                MaxConcurrent = 1,
                MaxTotalSpawns = 2,
                LifetimeSeconds = 0.0,
                DespawnDistance = 10000.0,
                SetsFlagsOnSpawn = new List<string> { "anomaly_seen" }
            });
        }

        // ==============================================================
        //  PLANETARY TRAFFIC
        //
        //  Everything above this line that lives on a planet SITS THERE.
        //  Installations, wrecks, rovers, ruins - all static, all waiting to
        //  be walked into. The only planetary rule that moved was
        //  PlanetaryHauler, and it will not move until the world has two
        //  registered stations for it to run between, which on a fresh save
        //  is hours away.
        //
        //  The measured effect: of forty-seven rules a player standing in
        //  gravity could draw, thirty were space-only, seventeen were
        //  planetside, and exactly ONE of the seventeen moved. A planet was
        //  scenery. This section is the fix - things that fly past, at
        //  altitude, with somewhere to be.
        //
        //  Three things make these work where a planetary rule normally
        //  cannot:
        //
        //    FlightAltitude*  places them in the air over the terrain
        //                     rather than on it, and holds them there.
        //    DriftSpeed*      is honoured planetside ONLY for airborne
        //                     rules, so these cruise instead of grinding.
        //    no RequiresFlags so they start on the first tick of a new
        //                     world rather than waiting on a trade network.
        //
        //  They are owned, deliberately. An unowned freighter is loot; an
        //  owned one is a decision, because taking from it is theft against
        //  a faction whose reputation the player has to live with.
        //
        //  ---- Why none of these are C-series hulls any more (v0.32.0) ----
        //
        //  They were, and it was wrong. A player reported ion ships flying
        //  in atmosphere, so the game's own thrust definitions were read for
        //  every prefab in Content/Data/Prefabs and weighted the way the
        //  engine weights them:
        //
        //      atmospheric fraction = sum(Force * EffectivenessAtMaxInfluence)
        //                             / sum(Force)
        //
        //  "MaxInfluence" is full atmosphere, so this is literally how much
        //  of a hull's thrust still pushes at sea level. The result split
        //  cleanly in two, with nothing in between 20% and 64%:
        //
        //    20%   every C## cargo ship, and most DS_ drones. Ion. These are
        //          the ships the player was watching sag into the hills.
        //    100%  the Eco_Ship_* sale hulls, C55_Derelict_CommercialHopper,
        //          DS_PerimeterDrone, DS_Miner_DrifterDrone. Hydrogen or
        //          atmospheric.
        //    64-83% a handful of mixed hulls (JClassCourier, TIon, LunarArk,
        //          AmbassadorExplorer) that carry both and do fly.
        //
        //  So MinAtmosphericThrustFraction defaults to 0.5, which is the
        //  middle of that gap, and every rule below was repointed at hulls
        //  that clear it. The gate in RefreshContentGates is the backstop for
        //  a config the player edits; these lists are the reason it should
        //  never have to fire on a shipped rule. TrafficTest asserts that.
        //
        //  Note the second gate that applies to IsCargoRun rules only: a
        //  cargo run needs a remote control or an AI flight block, and NOT
        //  ONE Eco_Ship_* sale hull has either - they ship with cockpits,
        //  because a player buys them and flies them. Only four prefabs in
        //  the game clear both gates at once (C55_Derelict_CommercialHopper,
        //  Eco_Ship_H1IndustrialCorvette, Eco_Ship_WardenStrikeCraft,
        //  DS_Miner_DrifterDrone), which is why PlanetaryHauler's list is
        //  short and looks arbitrary. It is not arbitrary. It is exhaustive.
        // ==============================================================

        private static void AddPlanetaryTraffic(EncounterConfig c)
        {
            // The one most players will see first, and the one that carries
            // the economy: cargo, low enough to read the hull, slow enough
            // to catch. Robbing it is the whole crime system's front door.
            c.Rules.Add(new EncounterRule
            {
                Name = "PlanetaryTransport",
                Faction = TagHaulage,
                Environment = Environment.Planet,
                Weight = 2.4f,
                FlightAltitudeMin = 260.0,
                FlightAltitudeMax = 750.0,
                DriftSpeedMin = 30.0,
                DriftSpeedMax = 55.0,
                Prefabs = new List<PrefabChoice> {
                    // Weighted up because it is the one that most looks like
                    // a freighter rather than a bought ship. All four keep
                    // 100% of their thrust at sea level.
                    new PrefabChoice("C55_Derelict_CommercialHopper", 1.6f),
                    new PrefabChoice("Eco_Ship_CivicHauler"),
                    new PrefabChoice("Eco_Ship_MiniMerchant"),
                    new PrefabChoice("Eco_Ship_LightSupplyCraft"),
                    new PrefabChoice("Eco_Ship_HaulFrameC", 0.7f)
                },
                BeaconName = "FREIGHT - IN TRANSIT",
                RandomizeCargo = true,
                MinPlayerDistance = 900.0,
                MaxPlayerDistance = 4000.0,
                CooldownSeconds = 480.0,
                MaxConcurrent = 3,
                LifetimeSeconds = 900.0,
                DespawnDistance = 5000.0
            });

            // Low, slow, unarmed, and always out. Miners' survey flights are
            // the background noise that makes the rest of it read as a
            // working planet rather than a set of set pieces.
            c.Rules.Add(new EncounterRule
            {
                Name = "SurveyFlight",
                Faction = TagMiners,
                Environment = Environment.Planet,
                Weight = 2.2f,
                FlightAltitudeMin = 140.0,
                FlightAltitudeMax = 380.0,
                DriftSpeedMin = 18.0,
                DriftSpeedMax = 36.0,
                Prefabs = new List<PrefabChoice> {
                    // DrifterDrone is the only miners' DRONE in the game that
                    // flies in atmosphere - the SurveyDrone, ForemanDrone,
                    // MiniMule and CoilDrone that used to be here are all ion
                    // at 20%. The rest of the list is crewed prospectors.
                    new PrefabChoice("DS_Miner_DrifterDrone"),
                    new PrefabChoice("Eco_Ship_H01Prospector"),
                    new PrefabChoice("Eco_Ship_BuddyMiner"),
                    new PrefabChoice("Eco_Ship_H01Sapper", 0.6f)
                },
                BeaconName = "SURVEY FLIGHT",
                RandomizeCargo = true,
                MinPlayerDistance = 700.0,
                MaxPlayerDistance = 3200.0,
                CooldownSeconds = 360.0,
                MaxConcurrent = 3,
                LifetimeSeconds = 720.0,
                DespawnDistance = 4200.0
            });

            // The law, on its beat. This is the AMBIENT warden - the escort
            // -only WardenPatrol is a hunter sent after a specific player,
            // and a world where the only police you ever see are the ones
            // coming for you is a world with no police in it.
            c.Rules.Add(new EncounterRule
            {
                Name = "PlanetaryPatrol",
                Faction = TagWardens,
                Environment = Environment.Planet,
                Weight = 1.7f,
                FlightAltitudeMin = 350.0,
                FlightAltitudeMax = 900.0,
                DriftSpeedMin = 28.0,
                DriftSpeedMax = 52.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_PerimeterDrone"),
                    new PrefabChoice("Eco_Ship_WardenStrikeCraft"),
                    new PrefabChoice("Eco_Ship_RookGunship", 0.8f),
                    new PrefabChoice("Eco_Ship_CR2Shrike")
                },
                BeaconName = "PATROL - ROUTINE",
                MinPlayerDistance = 1100.0,
                MaxPlayerDistance = 4500.0,
                CooldownSeconds = 720.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 900.0,
                DespawnDistance = 6000.0
            });

            // Nap of the earth, fast, and carrying something it should not
            // be. Low altitude on purpose: a smuggler flying at freight
            // height would have been stopped.
            c.Rules.Add(new EncounterRule
            {
                Name = "SmugglerRun",
                Faction = TagSyndicate,
                Environment = Environment.Planet,
                Weight = 1.2f,
                FlightAltitudeMin = 110.0,
                FlightAltitudeMax = 260.0,
                DriftSpeedMin = 45.0,
                DriftSpeedMax = 70.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("Eco_Ship_Jackdaw"),
                    new PrefabChoice("Eco_Ship_Pirate_MiniMerchant"),
                    // 64%: half hydrogen, half ion. It flies, and a courier
                    // is exactly the shape this rule wants.
                    new PrefabChoice("Eco_Ship_JClassCourier", 0.7f)
                },
                BeaconName = "",
                RandomizeCargo = true,
                MinPlayerDistance = 800.0,
                MaxPlayerDistance = 3400.0,
                CooldownSeconds = 1200.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 720.0,
                DespawnDistance = 4500.0
            });

            // Somebody else's problem, until it is not. Hostile, armed, and
            // it does not care that the player was only passing through.
            c.Rules.Add(new EncounterRule
            {
                Name = "RaiderFlight",
                Faction = "SPRT",
                Environment = Environment.Planet,
                Weight = 1.3f,
                FlightAltitudeMin = 230.0,
                FlightAltitudeMax = 620.0,
                DriftSpeedMin = 35.0,
                DriftSpeedMax = 62.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("Eco_Ship_Pirate_RookGunship"),
                    new PrefabChoice("Eco_Ship_Pirate_CR2Shrike"),
                    new PrefabChoice("Eco_Ship_Pirate_HaulFrameJ", 0.6f)
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("RaiderWingman", 0, 1, 150.0, 400.0)
                },
                BeaconName = "UNIDENTIFIED - ARMED",
                RandomizeCargo = true,
                MinPlayerDistance = 1200.0,
                MaxPlayerDistance = 4800.0,
                CooldownSeconds = 1500.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 900.0,
                DespawnDistance = 6000.0,
                SetsFlagsOnDestroyed = new List<string> { "raider_downed" }
            });

            // Escort-only, and airborne for the same reason its parent is:
            // a ground-placed wingman for a flying raider is a wingman
            // standing in a field watching its friend leave.
            c.Rules.Add(new EncounterRule
            {
                Name = "RaiderWingman",
                Faction = "SPRT",
                Environment = Environment.Planet,
                EscortOnly = true,
                FlightAltitudeMin = 230.0,
                FlightAltitudeMax = 620.0,
                DriftSpeedMin = 35.0,
                DriftSpeedMax = 62.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("Eco_Ship_Pirate_CR2Shrike"),
                    new PrefabChoice("Eco_Ship_Pirate_RookGunship", 0.5f)
                },
                BeaconName = "UNIDENTIFIED - ARMED",
                MaxConcurrent = 4,
                LifetimeSeconds = 900.0,
                DespawnDistance = 6000.0
            });

            // High enough to be a contact rather than an encounter. This is
            // the one that makes a sky feel big: a bulk freighter crossing
            // two kilometres up that the player could reach if they wanted
            // it badly enough, and mostly will not.
            c.Rules.Add(new EncounterRule
            {
                Name = "HighAltitudeConvoy",
                Faction = TagHaulage,
                Environment = Environment.Planet,
                Weight = 1.0f,
                FlightAltitudeMin = 1500.0,
                FlightAltitudeMax = 2800.0,
                DriftSpeedMin = 55.0,
                DriftSpeedMax = 78.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("Eco_Ship_B60BulkFreighter"),
                    new PrefabChoice("Eco_Ship_B980Hauler"),
                    new PrefabChoice("Eco_Ship_HeavyModuleFreighter", 0.7f),
                    // Was CivicHauler, which is a van. It moved down to
                    // PlanetaryTransport where its size reads correctly, and
                    // the bulk lane got a hull that looks like bulk.
                    new PrefabChoice("Eco_Ship_HF3NarrowframeFreighter")
                },
                BeaconName = "BULK TRANSIT - HIGH LANE",
                RandomizeCargo = true,
                MinPlayerDistance = 2000.0,
                MaxPlayerDistance = 6000.0,
                CooldownSeconds = 1500.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 1200.0,
                DespawnDistance = 9000.0
            });
        }

        // ==============================================================
        //  GROUND VEHICLES
        //
        //  Wheels, on the same frontier as the aircraft and owned by the
        //  same four factions.
        //
        //  These are placed exactly like any other planetary encounter -
        //  on the ground, measured, lifted clear - and then DRIVEN, using
        //  their own suspensions. That is the opposite of how the flyers
        //  work and it is deliberate: a flyer has nothing holding it up so
        //  the mod supplies the motion, while a rover is already held up
        //  by the ground and only needs a throttle and a steering angle.
        //  Physics does the rest, which means these climb what they can
        //  climb and get stuck on what would stick a real one.
        //
        //  Every vanilla rover was checked for powered suspensions before
        //  it went in a list here. None of them has a remote control -
        //  same as the cargo ships - so there is no autopilot to borrow.
        //
        //  They are owned, which is the entire point of the request that
        //  produced them: a rover you can rob is a rover somebody minds
        //  you robbing, and the crime, contraband and standing systems
        //  pick it up with no special cases at all.
        // ==============================================================

        private static void AddGroundVehicles(EncounterConfig c)
        {
            // Ground freight. The overland version of PlanetaryTransport,
            // and the one most likely to be robbed: slow, loaded, and it
            // cannot simply climb away from you.
            c.Rules.Add(new EncounterRule
            {
                Name = "GroundConvoy",
                Faction = TagHaulage,
                Environment = Environment.Planet,
                Weight = 2.0f,
                GroundVehicle = true,
                DriftSpeedMin = 9.0,
                DriftSpeedMax = 17.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("Eco_Rover_OR7Graveler", 1.3f),
                    new PrefabChoice("Eco_Rover_LunarScoutMk6"),
                    new PrefabChoice("Salvage_Planetary_RescueRover", 0.7f)
                },
                BeaconName = "OVERLAND FREIGHT",
                RandomizeCargo = true,
                MinPlayerDistance = 700.0,
                MaxPlayerDistance = 3200.0,
                CooldownSeconds = 600.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 1500.0,
                DespawnDistance = 4200.0
            });

            // The law, on the ground, where you can actually be stopped by
            // it. The air patrol passes overhead; this one can follow you
            // into a canyon.
            c.Rules.Add(new EncounterRule
            {
                Name = "WardenGroundPatrol",
                Faction = TagWardens,
                Environment = Environment.Planet,
                Weight = 1.5f,
                GroundVehicle = true,
                DriftSpeedMin = 12.0,
                DriftSpeedMax = 22.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("Rescue Rover 1", 1.2f),
                    new PrefabChoice("Eco_Rover_LunarScoutMk2"),
                    new PrefabChoice("Eco_Rover_LunarScoutMk6")
                },
                BeaconName = "PATROL VEHICLE",
                Personnel = 1,
                MinPlayerDistance = 900.0,
                MaxPlayerDistance = 3600.0,
                CooldownSeconds = 900.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 1500.0,
                DespawnDistance = 4500.0
            });

            // Ore, crawling. Slowest thing on the planet and the heaviest
            // load worth taking off one.
            c.Rules.Add(new EncounterRule
            {
                Name = "MiningCrawler",
                Faction = TagMiners,
                Environment = Environment.Planet,
                Weight = 1.8f,
                GroundVehicle = true,
                DriftSpeedMin = 6.0,
                DriftSpeedMax = 12.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("Eco_Rover_OR7Graveler", 1.5f),
                    new PrefabChoice("Hydro Scout Rover"),
                    new PrefabChoice("RespawnRover", 0.5f)
                },
                BeaconName = "ORE HAUL - LADEN",
                RandomizeCargo = true,
                Personnel = 1,
                MinPlayerDistance = 600.0,
                MaxPlayerDistance = 2800.0,
                CooldownSeconds = 720.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 1800.0,
                DespawnDistance = 3800.0
            });

            // Overland, because the air is watched. Fast, light, and
            // carrying something it should not be.
            c.Rules.Add(new EncounterRule
            {
                Name = "SyndicateRunner",
                Faction = TagSyndicate,
                Environment = Environment.Planet,
                Weight = 1.1f,
                GroundVehicle = true,
                DriftSpeedMin = 18.0,
                DriftSpeedMax = 28.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("Eco_Rover_LunarScoutMk2", 1.4f),
                    new PrefabChoice("RespawnRover"),
                    new PrefabChoice("Hydro Scout Rover", 0.6f)
                },
                BeaconName = "",
                RandomizeCargo = true,
                MinPlayerDistance = 700.0,
                MaxPlayerDistance = 3000.0,
                CooldownSeconds = 1200.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 1200.0,
                DespawnDistance = 3600.0
            });
        }

        // ==============================================================
        //  TEXTURE
        //
        //  Small, cheap, frequent. None of these is a set piece and none of
        //  them is meant to be remembered - they exist so the gaps between
        //  set pieces are not empty.
        // ==============================================================

        private static void AddTexture(EncounterConfig c)
        {
            c.Rules.Add(new EncounterRule
            {
                Name = "DriftingCargo",
                Environment = Environment.Space,
                Weight = 3f,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_OldContainer"),
                    new PrefabChoice("DS_OldSupplyModule"),
                    new PrefabChoice("RE22_Modules_A"),
                    new PrefabChoice("RE22_Modules_B"),
                    new PrefabChoice("RE22_Modules_C")
                },
                BeaconName = "",
                RandomizeCargo = true,
                DriftSpeedMin = 1.0,
                DriftSpeedMax = 6.0,
                MinPlayerDistance = 1200.0,
                MaxPlayerDistance = 6000.0,
                CooldownSeconds = 420.0,
                MaxConcurrent = 4,
                LifetimeSeconds = 3600.0,
                DespawnDistance = 5000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "Prospector",
                Environment = Environment.Space,
                Weight = 2.2f,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_Mining_MiningDrone"),
                    new PrefabChoice("DS_Miner_DrifterDrone"),
                    new PrefabChoice("C13_Mining_SurveyDrone"),
                    new PrefabChoice("RE30_CrazedMiner", 0.5f)
                },
                BeaconName = "SURVEY IN PROGRESS",
                RandomizeCargo = true,
                DriftSpeedMin = 4.0,
                DriftSpeedMax = 12.0,
                MinPlayerDistance = 1800.0,
                MaxPlayerDistance = 8000.0,
                CooldownSeconds = 900.0,
                MaxConcurrent = 3,
                LifetimeSeconds = 3600.0,
                DespawnDistance = 6000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "Salvager",
                Environment = Environment.Space,
                Weight = 1.8f,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("RE29_OldSalvager"),
                    new PrefabChoice("DS_Pirate_Scavenger"),
                    new PrefabChoice("C03_Builder_TugDrone")
                },
                BeaconName = "SALVAGE - CLAIM PENDING",
                RandomizeCargo = true,
                DriftSpeedMin = 3.0,
                DriftSpeedMax = 10.0,
                MinPlayerDistance = 1800.0,
                MaxPlayerDistance = 8000.0,
                CooldownSeconds = 1200.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 3600.0,
                DespawnDistance = 6000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "ScienceProbe",
                Environment = Environment.Space,
                Weight = 1.5f,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("RE06_ScienceShuttle"),
                    new PrefabChoice("RE27_OldRelayAntenna"),
                    new PrefabChoice("RE01_FactorumRelaySatellite"),
                    new PrefabChoice("DS_FactorumSpyDrone", 0.6f)
                },
                BeaconName = "TELEMETRY RELAY",
                DriftSpeedMin = 0.0,
                DriftSpeedMax = 4.0,
                MinPlayerDistance = 1500.0,
                MaxPlayerDistance = 7000.0,
                CooldownSeconds = 1200.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 4200.0,
                DespawnDistance = 6000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "PatrolWing",
                Environment = Environment.Space,
                Weight = 1.6f,
                Faction = "FCTR,SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("DS_PerimeterDrone"),
                    new PrefabChoice("DS_Sentinel"),
                    new PrefabChoice("DS_SolarOrbiter_Patrolling")
                },
                Escorts = new List<EscortSpec> {
                    new EscortSpec("WarFighterB", 1, 2, 120.0, 350.0)
                },
                BeaconName = "PATROL WING",
                DriftSpeedMin = 10.0,
                DriftSpeedMax = 22.0,
                MinPlayerDistance = 2200.0,
                MaxPlayerDistance = 9000.0,
                CooldownSeconds = 1500.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 3600.0,
                DespawnDistance = 7000.0
            });
        }

        // ---- who owns the economy ------------------------------------

        /// <summary>Consolidated Haulage. Shipping, space outposts, honest work.</summary>
        public const string TagHaulage = "HTCU";

        /// <summary>Deeprock Mining Guild. Ore, refineries, planetary posts.</summary>
        public const string TagMiners = "HMGD";

        /// <summary>The Frontier Syndicate. Buys what nobody else will.</summary>
        public const string TagSyndicate = "HSYN";

        /// <summary>Warden Contracts. Private enforcement, paid by the other two.</summary>
        public const string TagWardens = "HWDN";

        private static void AddFactions(EncounterConfig c)
        {
            c.ModFactions.Add(new ModFaction(TagHaulage, "Consolidated Haulage",
                "Moves other people's cargo for a percentage. Owns the outposts, " +
                "runs the convoys, and remembers who has robbed them.",
                true, false));

            c.ModFactions.Add(new ModFaction(TagMiners, "Deeprock Mining Guild",
                "Digs, refines and sells. Tolerant of most things and entirely " +
                "intolerant of people who take ore without paying for it.",
                true, false));

            c.ModFactions.Add(new ModFaction(TagWardens, "Warden Contracts",
                "Enforcement on retainer. Does not own much and does not need to - " +
                "it is paid by the people who do.",
                true, false));

            c.ModFactions.Add(new ModFaction(TagSyndicate, "Frontier Syndicate",
                "Buys anything, asks nothing, pays less than it is worth. The only " +
                "door left open once the others have closed.",
                false, true));
        }

        // ==================================================================
        //  THE LAW ARRIVES
        //
        //  Every one of these is EscortOnly, which in this config means
        //  "never selected as ambient traffic". They are not encounters the
        //  world produces; they are encounters a PLAYER produces, by having
        //  a record. The director spawns them by name against a person.
        //
        //  Escalating on purpose. A nuisance gets a patrol that will
        //  probably lose you. A menace gets something that will not.
        // ==================================================================

        // ==============================================================
        //  THE HUNTERS, AND WHY THEY NEVER CAME ON A PLANET
        //
        //  Every rule below is Environment.Any, because a warrant does not
        //  care where you are. But every hull they named was an ion ship:
        //  measured against the game's own thruster definitions,
        //  C30_Military_Escort, C33_Military_Enforcer,
        //  C32_Military_MissileFrigate and C40_Pirate_Vulture all keep 0.20
        //  of their thrust at a full atmosphere - a fifth, against a world's
        //  MinAtmosphericThrustFraction of 0.5.
        //
        //  ExecuteSpawn is right and always was: it resolves Any from where
        //  the spawn actually is, asks HullSuitsSpawn, tries
        //  PickSuitablePrefab for a better hull in the same rule, and REFUSES
        //  to drop a hull that cannot move rather than dropping one that
        //  sags out of the sky. With nothing but ion hulls in the list there
        //  was nothing better to pick, so on a planet the answer was always
        //  "not spawning it here" - and the player, who had earned a
        //  warrant, was told they were being looked for and then left alone.
        //
        //  So each rule now carries hulls for BOTH environments. The ones
        //  added are measured at 1.00 atmospheric off the shipped .sbc files,
        //  and PickSuitablePrefab picks whichever fits where the spawn lands.
        //  The flight altitudes are what stops the atmospheric ones sitting
        //  on the ground once they arrive.
        // ==============================================================

        private static void AddTheLaw(EncounterConfig c)
        {
            c.Rules.Add(new EncounterRule
            {
                Name = "WardenPatrol",
                Faction = TagWardens,
                Environment = Environment.Any,
                EscortOnly = true,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C30_Military_Escort"),
                    new PrefabChoice("DS_AutomatedGunShip"),

                    // Atmospheric, so a planet warrant has somebody to send.
                    // Both measured at 1.00 at a full bar.
                    new PrefabChoice("Eco_Ship_WardenStrikeCraft"),
                    new PrefabChoice("DS_PerimeterDrone")
                },
                FlightAltitudeMin = 260.0,
                FlightAltitudeMax = 900.0,
                DriftSpeedMin = 34.0,
                DriftSpeedMax = 58.0,
                BeaconName = "WARDEN PATROL",
                MinPlayerDistance = 1200.0,
                MaxPlayerDistance = 2600.0,
                LifetimeSeconds = 1800.0,
                DespawnDistance = 9000.0,
                MaxConcurrent = 6
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "WardenInterceptor",
                Faction = TagWardens,
                Environment = Environment.Any,
                EscortOnly = true,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C33_Military_Enforcer"),
                    new PrefabChoice("DS_Enforcer"),

                    // The interceptor is the one that has to arrive fast and
                    // low. Both of these hold full thrust in atmosphere.
                    new PrefabChoice("Eco_Ship_RookGunship"),
                    new PrefabChoice("Eco_Ship_WardenStrikeCraft")
                },
                FlightAltitudeMin = 180.0,
                FlightAltitudeMax = 700.0,
                DriftSpeedMin = 52.0,
                DriftSpeedMax = 78.0,
                BeaconName = "WARDEN INTERCEPTOR",
                MinPlayerDistance = 1400.0,
                MaxPlayerDistance = 2800.0,
                LifetimeSeconds = 2400.0,
                DespawnDistance = 11000.0,
                MaxConcurrent = 4
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "WardenStrikeGroup",
                Faction = TagWardens,

                // WAS Space. This is the TOP tier - the one sent after the
                // worst record in the world - and being space-only meant the
                // heaviest response the law has could never reach a criminal
                // who simply stayed on a planet. Hiding from the law by
                // landing is not a strategy the law should reward.
                Environment = Environment.Any,
                EscortOnly = true,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C32_Military_MissileFrigate"),
                    new PrefabChoice("Eco_Ship_H1IndustrialCorvette"),
                    new PrefabChoice("Eco_Ship_WardenStrikeCraft")
                },
                FlightAltitudeMin = 320.0,
                FlightAltitudeMax = 1200.0,
                DriftSpeedMin = 30.0,
                DriftSpeedMax = 48.0,
                BeaconName = "WARDEN STRIKE GROUP",
                MinPlayerDistance = 1800.0,
                MaxPlayerDistance = 3400.0,
                LifetimeSeconds = 3000.0,
                DespawnDistance = 14000.0,
                MaxConcurrent = 2,
                Escorts = new List<EscortSpec> {
                    new EscortSpec("WardenInterceptor", 1, 2)
                }
            });

            // Being hated by criminals is its own problem, and it should
            // not be a quiet one. The syndicate does not file charges.
            c.Rules.Add(new EncounterRule
            {
                Name = "SyndicateEnforcer",
                Faction = TagSyndicate,
                Environment = Environment.Any,
                EscortOnly = true,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C40_Pirate_Vulture"),
                    new PrefabChoice("DS_Pirate_Bandit"),

                    // The syndicate collects on a planet too.
                    new PrefabChoice("Eco_Ship_Pirate_RookGunship"),
                    new PrefabChoice("Eco_Ship_Pirate_CR2Shrike")
                },
                FlightAltitudeMin = 200.0,
                FlightAltitudeMax = 800.0,
                DriftSpeedMin = 40.0,
                DriftSpeedMax = 66.0,
                BeaconName = "COLLECTIONS",
                MinPlayerDistance = 1000.0,
                MaxPlayerDistance = 2400.0,
                LifetimeSeconds = 2100.0,
                DespawnDistance = 9000.0,
                MaxConcurrent = 4
            });
        }

        private static void AddEconomy(EncounterConfig c)
        {
            c.EconomyProfiles = Economy.CreateDefaultProfiles();

            c.Rules.Add(new EncounterRule
            {
                Name = "TradeOutpost",
                Personnel = 3,
                Faction = TagHaulage,
                Environment = Environment.Space,
                Weight = 2f,
                IsStation = true,
                EconomyProfile = "TradeOutpost",
                // These MUST contain a store block or the station is scenery.
                // The vanilla Economy_ prefabs are the ones that do; the
                // RandomEncounters station prefabs, despite the names, do
                // not. /hope stores Economy_ lists them in your own world.
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("Economy_SpaceStation_10"),
                    new PrefabChoice("Economy_SpaceStation_11"),
                    new PrefabChoice("Economy_SpaceStation_12"),
                    new PrefabChoice("Economy_SpaceStation_13"),
                    new PrefabChoice("Economy_SpaceStation_14"),
                    new PrefabChoice("Economy_SpaceStation_15")
                },
                BeaconName = "TRADE OUTPOST - OPEN",
                RandomizeCargo = true,

                // Sited off the existing network, not off the player, so the
                // runs between posts are a distance a hauler can actually
                // cover. Kept well inside TradeConvoy's 20km reach.
                NetworkWith = new List<string> { "TradeOutpost", "MiningStation", "PlanetaryTradePost" },
                NetworkMinRange = 5000.0,
                NetworkMaxRange = 13000.0,

                MinPlayerDistance = 5000.0,
                MaxPlayerDistance = 14000.0,
                CooldownSeconds = 3600.0,
                MaxConcurrent = 3,
                DespawnDistance = 12000.0,
                MaxTotalSpawns = 5,
                SetsFlagsOnSpawn = new List<string> { "trade_post_known" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "MiningStation",
                Personnel = 2,
                Faction = TagMiners,
                Environment = Environment.Planet,
                Weight = 2f,
                IsStation = true,
                EconomyProfile = "MiningStation",
                // Same rule as above. The P-series planetary prefabs look
                // exactly like ore buyers and contain no store block at all.
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("Economy_Outpost_10"),
                    new PrefabChoice("Economy_Outpost_11"),
                    new PrefabChoice("Economy_Outpost_12"),
                    new PrefabChoice("Economy_Outpost_13"),
                    new PrefabChoice("Economy_Outpost_14")
                },
                BeaconName = "ORE PURCHASE - WEIGHBRIDGE ACTIVE",
                RandomizeCargo = true,

                NetworkWith = new List<string> { "MiningStation", "PlanetaryTradePost", "TradeOutpost" },
                NetworkMinRange = 4000.0,
                NetworkMaxRange = 11000.0,

                MinPlayerDistance = 3000.0,
                MaxPlayerDistance = 10000.0,
                CooldownSeconds = 3600.0,
                MaxConcurrent = 3,
                DespawnDistance = 8000.0,
                MaxTotalSpawns = 5
            });

            // A trade post ON a planet. Space had one and the ground did not,
            // which left every planetary economy a one-station affair with
            // nowhere to run cargo TO.
            c.Rules.Add(new EncounterRule
            {
                Name = "PlanetaryTradePost",
                Personnel = 3,
                Faction = TagHaulage,
                Environment = Environment.Planet,
                Weight = 2f,
                IsStation = true,
                EconomyProfile = "TradeOutpost",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("Economy_Outpost_10"),
                    new PrefabChoice("Economy_Outpost_11"),
                    new PrefabChoice("Economy_Outpost_12"),
                    new PrefabChoice("Economy_Outpost_13"),
                    new PrefabChoice("Economy_Outpost_14")
                },
                BeaconName = "TRADE POST - OPEN",
                RandomizeCargo = true,

                // Tighter than space. Ground runs are slower and terrain is
                // in the way, so a shorter hop is a better route.
                NetworkWith = new List<string> { "PlanetaryTradePost", "MiningStation", "TradeOutpost" },
                NetworkMinRange = 3000.0,
                NetworkMaxRange = 9000.0,

                MinPlayerDistance = 2500.0,
                MaxPlayerDistance = 9000.0,
                CooldownSeconds = 3600.0,
                MaxConcurrent = 3,
                DespawnDistance = 8000.0,
                MaxTotalSpawns = 5,
                SetsFlagsOnSpawn = new List<string> { "trade_post_known" }
            });

            // The middle of the production chain. Buys ingots, sells what
            // is made from them - which is what makes refining worth doing
            // rather than just a step on the way to building something.
            //
            // Uses the big GE_ facility hulls, which have no store block
            // and were therefore unusable until the store gate came out.
            c.Rules.Add(new EncounterRule
            {
                Name = "IndustrialPost",
                Personnel = 2,
                Faction = TagMiners,
                Environment = Environment.Space,
                Weight = 1.4f,
                IsStation = true,
                EconomyProfile = "Industrial",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("GE_LogisticsFacility"),
                    new PrefabChoice("GE_StorageFacility"),
                    new PrefabChoice("RE21_AssemblyBarge")
                },
                BeaconName = "PROCESSING WORKS",
                RandomizeCargo = true,

                NetworkWith = new List<string> { "TradeOutpost", "MiningStation", "IndustrialPost" },
                NetworkMinRange = 4000.0,
                NetworkMaxRange = 12000.0,

                MinPlayerDistance = 3000.0,
                MaxPlayerDistance = 14000.0,
                CooldownSeconds = 4200.0,
                MaxConcurrent = 2,
                DespawnDistance = 11000.0,
                MaxTotalSpawns = 3,
                SetsFlagsOnSpawn = new List<string> { "trade_post_known" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "PlanetaryWorks",
                Personnel = 2,
                Faction = TagMiners,
                Environment = Environment.Planet,
                Weight = 1.2f,
                IsStation = true,
                EconomyProfile = "Industrial",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P4_ProcessingPlant"),
                    new PrefabChoice("P6_OreProcessingFacility"),
                    new PrefabChoice("P2_StorageDepot")
                },
                BeaconName = "PROCESSING WORKS",
                RandomizeCargo = true,

                NetworkWith = new List<string> { "PlanetaryTradePost", "MiningStation", "PlanetaryWorks" },
                NetworkMinRange = 3000.0,
                NetworkMaxRange = 9000.0,

                MinPlayerDistance = 2500.0,
                MaxPlayerDistance = 10000.0,
                CooldownSeconds = 4200.0,
                MaxConcurrent = 2,
                DespawnDistance = 9000.0,
                MaxTotalSpawns = 3,
                SetsFlagsOnSpawn = new List<string> { "trade_post_known" }
            });

            // ---- the other door -------------------------------------
            //
            // The syndicate posts. These use the six _Pirate station
            // prefabs that ship with the game and that nothing else in this
            // config touches - they are the same hulls as the legitimate
            // outposts, wearing different colours, which is exactly right.
            //
            // Deliberately NOT networked to the lawful posts. A fence does
            // not set up next door to the people it is stealing from. It
            // sits further out, and finding one is part of the point, so
            // MaxTotalSpawns is low and the cooldown is long.
            c.Rules.Add(new EncounterRule
            {
                Name = "BlackMarket",
                Personnel = 2,
                Faction = TagSyndicate,
                Environment = Environment.Space,
                Weight = 1.2f,
                IsStation = true,
                EconomyProfile = "BlackMarket",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("Economy_SpaceStation_11_Pirate"),
                    new PrefabChoice("Economy_SpaceStation_14_Pirate"),
                    new PrefabChoice("Economy_SpaceStation_15_Pirate")
                },
                BeaconName = "UNREGISTERED DEPOT",
                RandomizeCargo = true,

                // Networked to itself only, and loosely. Two fences that
                // know about each other are still not on the same street.
                NetworkWith = new List<string> { "BlackMarket" },
                NetworkMinRange = 9000.0,
                NetworkMaxRange = 26000.0,

                MinPlayerDistance = 6000.0,
                MaxPlayerDistance = 22000.0,
                CooldownSeconds = 7200.0,
                MaxConcurrent = 2,
                DespawnDistance = 12000.0,
                MaxTotalSpawns = 3,
                SetsFlagsOnSpawn = new List<string> { "syndicate_known" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "PlanetaryBlackMarket",
                Personnel = 2,
                Faction = TagSyndicate,
                Environment = Environment.Planet,
                Weight = 1f,
                IsStation = true,
                EconomyProfile = "BlackMarket",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("Economy_Outpost_11_Pirate"),
                    new PrefabChoice("Economy_Outpost_12_Pirate"),
                    new PrefabChoice("Economy_Outpost_13_Pirate")
                },
                BeaconName = "UNREGISTERED DEPOT",
                RandomizeCargo = true,

                NetworkWith = new List<string> { "PlanetaryBlackMarket", "BlackMarket" },
                NetworkMinRange = 7000.0,
                NetworkMaxRange = 18000.0,

                MinPlayerDistance = 5000.0,
                MaxPlayerDistance = 16000.0,
                CooldownSeconds = 7200.0,
                MaxConcurrent = 1,
                DespawnDistance = 10000.0,
                MaxTotalSpawns = 2,
                SetsFlagsOnSpawn = new List<string> { "syndicate_known" }
            });

            // Traffic between the two. Needs two stations on record before it
            // can route, so it does nothing until the world has some.
            c.Rules.Add(new EncounterRule
            {
                Name = "TradeConvoy",
                Faction = TagHaulage,
                Environment = Environment.Space,
                Weight = 2f,
                IsCargoRun = true,
                CargoRunSpeed = 35.0,
                CargoRunMaxRange = 20000.0,
                // Every one of these carries cargo and an AI flight block.
                // NO vanilla prefab has a remote control, so none of them
                // gets a true autopilot - they are aimed at the station
                // instead, which is how the game flies its own cargo ships.
                // /hope ships tells you which of YOUR prefabs can do better.
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C21_Trade_ConsignmentDrone"),
                    new PrefabChoice("C22_Trade_Merchant"),
                    new PrefabChoice("C20_Trade_PrivateSail"),
                    new PrefabChoice("C23_Trade_SolarBarge", 0.6f)
                },
                BeaconName = "CONSIGNMENT - IN TRANSIT",
                RandomizeCargo = true,
                MinPlayerDistance = 2000.0,
                MaxPlayerDistance = 9000.0,
                CooldownSeconds = 900.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 5400.0,
                DespawnDistance = 6000.0,
                RequiresFlags = new List<string> { "trade_post_known" }
            });

            // The ground equivalent. Slower, shorter range, and it exists so
            // a planetary network has something running between its posts.
            c.Rules.Add(new EncounterRule
            {
                Name = "PlanetaryHauler",
                Faction = TagHaulage,
                Environment = Environment.Planet,
                Weight = 2f,
                IsCargoRun = true,
                CargoRunSpeed = 28.0,
                CargoRunMaxRange = 12000.0,

                // Airborne since v0.26.0, and it should have been from the
                // start. A ground-placed cargo run had its drift zeroed at
                // spawn and was then handed a velocity by SetCourse, which
                // gravity took back immediately: the "route" was a hull
                // sitting in a field. Flying it means the route is real, and
                // the altitude hold gets it over the terrain in between.
                FlightAltitudeMin = 200.0,
                FlightAltitudeMax = 450.0,

                // The speed it flies when it has nowhere to go. A cargo run
                // with no station within range falls back to drifting, which
                // for an airborne rule means cruising - and a hauler that
                // fell out of the sky because the world had no stations yet
                // would be a worse bug than the one this replaced.
                DriftSpeedMin = 24.0,
                DriftSpeedMax = 32.0,
                // Three hulls, and that is the whole set. A cargo run has to
                // clear BOTH gates - it needs a remote control or an AI
                // flight block to be given a course, and it needs to still
                // have thrust at sea level to hold the altitude on the way.
                // Exactly four prefabs in the game clear both; the fourth is
                // Eco_Ship_WardenStrikeCraft, which is a warden gunship and
                // has no business hauling freight for the haulage guild.
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C55_Derelict_CommercialHopper", 1.2f),
                    new PrefabChoice("Eco_Ship_H1IndustrialCorvette"),
                    new PrefabChoice("DS_Miner_DrifterDrone", 0.5f)
                },
                BeaconName = "GROUND HAUL",
                RandomizeCargo = true,
                MinPlayerDistance = 1500.0,
                MaxPlayerDistance = 7000.0,
                CooldownSeconds = 900.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 3600.0,
                DespawnDistance = 5500.0,
                RequiresFlags = new List<string> { "trade_post_known" }
            });

            // Bulk ore, moving the other way. Heavier, slower, and worth
            // robbing - which is the point of putting it on the map.
            c.Rules.Add(new EncounterRule
            {
                Name = "OreHauler",
                Faction = TagMiners,
                Environment = Environment.Space,
                Weight = 1.5f,
                IsCargoRun = true,
                CargoRunSpeed = 22.0,
                CargoRunMaxRange = 20000.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C10_Mining_Carriage"),
                    new PrefabChoice("C11_Mining_Puller"),
                    new PrefabChoice("C12_Mining_Armed_Tender", 0.6f),
                    new PrefabChoice("DS_Miner_DrifterDrone", 0.4f)
                },
                BeaconName = "BULK ORE - LADEN",
                RandomizeCargo = true,
                MinPlayerDistance = 2500.0,
                MaxPlayerDistance = 11000.0,
                CooldownSeconds = 1500.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 5400.0,
                DespawnDistance = 7000.0,
                RequiresFlags = new List<string> { "trade_post_known" }
            });

            // Small stuff, and the one that turns up most often. Short
            // cooldown on purpose: a trade lane with one ship a week is not
            // a trade lane.
            c.Rules.Add(new EncounterRule
            {
                Name = "SupplyRun",
                Faction = TagHaulage,
                Environment = Environment.Space,
                Weight = 2.5f,
                IsCargoRun = true,
                CargoRunSpeed = 45.0,
                CargoRunMaxRange = 25000.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C00_Builder_Hauler"),
                    new PrefabChoice("DS_MiniMuleDrone"),
                    new PrefabChoice("C03_Builder_TugDrone"),
                    new PrefabChoice("DS_OldSupplyModule", 0.5f),
                    new PrefabChoice("C01_Builder_MUP", 0.4f)
                },
                BeaconName = "SUPPLY RUN",
                RandomizeCargo = true,
                MinPlayerDistance = 1800.0,
                MaxPlayerDistance = 8000.0,
                CooldownSeconds = 600.0,
                MaxConcurrent = 3,
                LifetimeSeconds = 3600.0,
                DespawnDistance = 5500.0,
                RequiresFlags = new List<string> { "trade_post_known" }
            });
        }

        // ==================================================================
        //  SCENARIO 1 - DISTRESS SIGNALS
        //
        //  A beacon calls for help. Going to look is the player's decision,
        //  and it is not always the right one.
        //
        //  Beat 1  DistressBeacon   a stranded vessel, loaded, harmless
        //  Beat 2  DistressAmbush   pirates, close in, while the signal runs
        //  Beat 3  DistressWreck    what is left after they are done, later
        //
        //  There is no "player arrived" trigger in this system, so the bait
        //  is modelled honestly: while a signal is live, pirates spawn much
        //  closer to the player than they otherwise would.
        // ==================================================================

        private static void AddDistressChain(EncounterConfig c)
        {
            c.Rules.Add(new EncounterRule
            {
                Name = "DistressBeacon",
                Environment = Environment.Space,
                Weight = 1.5f,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("RE25_DistressedVessel"),
                    new PrefabChoice("RE08_LostTradeRunner"),
                    new PrefabChoice("RE20_MoonmothShuttle")
                },
                BeaconName = "MAYDAY - LIFE SUPPORT CRITICAL",
                RandomizeCargo = true,
                DriftSpeedMin = 0.5,
                DriftSpeedMax = 3.0,
                MinPlayerDistance = 4000.0,
                MaxPlayerDistance = 15000.0,
                CooldownSeconds = 3600.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 3600.0,
                DespawnDistance = 6000.0,
                SetsFlagsOnSpawn = new List<string> { "distress_active" },
                BlockedByFlags = new List<string> { "distress_active" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "DistressAmbush",
                Environment = Environment.Space,
                Weight = 4f,
                Faction = "SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("RE09_PirateCutter"),
                    new PrefabChoice("C40_Pirate_Vulture"),
                    new PrefabChoice("RE18_AutonomousGunShip", 0.5f)
                },
                BeaconName = "-- NO TRANSPONDER --",
                RandomizeCargo = true,
                DriftSpeedMin = 0.0,
                DriftSpeedMax = 0.0,
                // Close. This is the point of the scenario.
                MinPlayerDistance = 900.0,
                MaxPlayerDistance = 2600.0,
                CooldownSeconds = 900.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 2700.0,
                DespawnDistance = 4000.0,
                RequiresFlags = new List<string> { "distress_active" },
                RequiredFlagAgeSeconds = 120.0,
                SetsFlagsOnDestroyed = new List<string> { "distress_defended" },
                ClearsFlagsOnSpawn = new List<string> { "distress_active" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "DistressWreck",
                Environment = Environment.Space,
                Weight = 1f,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("RE15_PrivateSailWreck"),
                    new PrefabChoice("RE12_D2HaulerWreck")
                },
                BeaconName = "signal lost",
                DriftSpeedMin = 0.5,
                DriftSpeedMax = 2.0,
                MinPlayerDistance = 3000.0,
                MaxPlayerDistance = 9000.0,
                CooldownSeconds = 5400.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 5000.0,
                RequiresFlags = new List<string> { "distress_defended" },
                RequiredFlagAgeSeconds = 1800.0,
                MaxTotalSpawns = 3
            });
        }

        // ==================================================================
        //  SCENARIO 2 - PIRATE ESCALATION
        //
        //  Pure reinforcement chain. Nothing here spawns at random except
        //  the scout; everything else is an answer to something the player
        //  destroyed, and arrives where they destroyed it.
        //
        //  Scout dies    -> 5 min  -> Hunter at the same spot
        //  Hunter dies   -> 45 min -> Warship, once per world
        //
        //  Kill the scout and leave, and the hunter shows up in empty space
        //  with nobody there. Set ResponsePlayerRange if you would rather it
        //  only happen with an audience.
        // ==================================================================

        private static void AddPirateEscalation(EncounterConfig c)
        {
            c.Rules.Add(new EncounterRule
            {
                Name = "PirateScout",
                Environment = Environment.Space,
                Weight = 2f,
                Faction = "SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("C43_Pirate_ScoutDrone"),
                    new PrefabChoice("C52_Derelict_ObserverDrone")
                },
                BeaconName = "Unidentified Contact",
                DriftSpeedMin = 15.0,
                DriftSpeedMax = 35.0,
                MinPlayerDistance = 2500.0,
                MaxPlayerDistance = 9000.0,
                CooldownSeconds = 2400.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 3600.0,
                DespawnDistance = 6000.0
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "PirateHunter",
                Environment = Environment.Space,
                Weight = 1f,
                Faction = "SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("RE09_PirateCutter"),
                    new PrefabChoice("C42_Pirate_SalvageCarrier"),
                    new PrefabChoice("RE10_Privateer", 0.5f)
                },
                BeaconName = "SPRT // SEARCH PATTERN",
                RandomizeCargo = true,
                DriftSpeedMin = 0.0,
                DriftSpeedMax = 5.0,
                CooldownSeconds = 600.0,
                MaxConcurrent = 2,
                LifetimeSeconds = 5400.0,
                DespawnDistance = 6000.0,
                RespondsToRules = new List<string> { "PirateScout" },
                ResponseDelaySeconds = 300.0,
                ResponseWindowSeconds = 5400.0,
                ResponseDistance = 1800.0,
                SetsFlagsOnDestroyed = new List<string> { "pirate_hunter_killed" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "PirateWarship",
                Environment = Environment.Space,
                Weight = 1f,
                Faction = "SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("RE18_AutonomousGunShip"),
                    new PrefabChoice("C41_Pirate_Carriage")
                },
                BeaconName = "SPRT // RETRIBUTION",
                RandomizeCargo = true,
                DriftSpeedMin = 0.0,
                DriftSpeedMax = 0.0,
                CooldownSeconds = 7200.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 8000.0,
                RespondsToRules = new List<string> { "PirateHunter" },
                // Long enough that it lands after the player has moved on.
                ResponseDelaySeconds = 2700.0,
                ResponseWindowSeconds = 10800.0,
                ResponseDistance = 2500.0,
                ResponsePlayerRange = 20000.0,
                MaxTotalSpawns = 1,
                SetsFlagsOnDestroyed = new List<string> { "pirate_war_won" }
            });
        }

        // ==================================================================
        //  SCENARIO 3 - DERELICT EXPEDITION
        //
        //  Three wrecks from one lost convoy, found in order. No combat, no
        //  cargo roll - the beacons are the content.
        //
        //  Gated on flag AGE rather than destruction, because there is no
        //  "player read this" signal. Finding chapter one starts a clock;
        //  chapter two becomes findable half an hour later.
        //
        //  Every beat is MaxTotalSpawns=1 and permanent. Once found, it stays
        //  found - these are landmarks, not traffic.
        // ==================================================================

        private static void AddDerelictExpedition(EncounterConfig c)
        {
            c.Rules.Add(new EncounterRule
            {
                Name = "ExpeditionLeadShip",
                Environment = Environment.Space,
                Weight = 1.5f,
                Prefabs = new List<PrefabChoice> { new PrefabChoice("RE14_StratoFreighterWreck") },
                BeaconName = "CONVOY MERIDIAN - LEAD - LOG ENDS HERE",
                DriftSpeedMin = 0.5,
                DriftSpeedMax = 2.0,
                MinPlayerDistance = 3000.0,
                MaxPlayerDistance = 12000.0,
                CooldownSeconds = 0.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 5000.0,
                MaxTotalSpawns = 1,
                SetsFlagsOnSpawn = new List<string> { "meridian_1" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "ExpeditionStragglers",
                Environment = Environment.Space,
                Weight = 1.5f,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("RE22_Modules_A"),
                    new PrefabChoice("RE22_Modules_B"),
                    new PrefabChoice("RE22_Modules_C")
                },
                BeaconName = "CONVOY MERIDIAN - HULL 4 - SEPARATED",
                DriftSpeedMin = 0.5,
                DriftSpeedMax = 3.0,
                MinPlayerDistance = 2500.0,
                MaxPlayerDistance = 11000.0,
                CooldownSeconds = 0.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 5000.0,
                MaxTotalSpawns = 1,
                RequiresFlags = new List<string> { "meridian_1" },
                RequiredFlagAgeSeconds = 1800.0,
                SetsFlagsOnSpawn = new List<string> { "meridian_2" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "ExpeditionEnd",
                Environment = Environment.Space,
                Weight = 2f,
                Prefabs = new List<PrefabChoice> { new PrefabChoice("RE17_FracturedStation") },
                BeaconName = "MERIDIAN STATION - NO SURVIVORS ABOARD",
                DriftSpeedMin = 0.0,
                DriftSpeedMax = 0.0,
                SpawnStatic = true,
                MinPlayerDistance = 4000.0,
                MaxPlayerDistance = 14000.0,
                CooldownSeconds = 0.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 6000.0,
                MaxTotalSpawns = 1,
                RequiresFlags = new List<string> { "meridian_2" },
                RequiredFlagAgeSeconds = 3600.0,
                SetsFlagsOnSpawn = new List<string> { "meridian_3" }
            });

            // Something was still running the lights.
            c.Rules.Add(new EncounterRule
            {
                Name = "ExpeditionCaretaker",
                Environment = Environment.Space,
                Weight = 1f,
                Faction = "FCTM",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("RE01_FactorumRelaySatellite"),
                    new PrefabChoice("GE_FactorumGunPlatform_A", 0.5f)
                },
                BeaconName = "FCTM // SALVAGE CLAIM REGISTERED",
                CooldownSeconds = 3600.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 6000.0,
                MaxTotalSpawns = 1,
                RespondsToRules = new List<string> { "ExpeditionEnd" },
                ResponseDelaySeconds = 60.0,
                ResponseWindowSeconds = 7200.0,
                ResponseDistance = 1200.0
            });
        }

        // ==================================================================
        //  SCENARIO 4 - COLONY COLLAPSE
        //
        //  Planetside, static, permanent. The same colony in three states,
        //  found in worsening order, ending with something that shoots back
        //  and calls for help when you break it.
        // ==================================================================

        private static void AddColonyCollapse(EncounterConfig c)
        {
            c.Rules.Add(new EncounterRule
            {
                Name = "ColonyFarmstead",
                Environment = Environment.Planet,
                Weight = 2f,
                SpawnStatic = true,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P30_AbandonedFarmstead"),
                    new PrefabChoice("P1_SupplyPost")
                },
                BeaconName = "HOLDING 7 - EVACUATED",
                RandomizeCargo = true,
                MinPlayerDistance = 2000.0,
                MaxPlayerDistance = 7000.0,
                CooldownSeconds = 2400.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 5000.0,
                MaxTotalSpawns = 2,
                SetsFlagsOnSpawn = new List<string> { "colony_seen" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "ColonySalvageYard",
                Environment = Environment.Planet,
                Weight = 2f,
                SpawnStatic = true,
                // Came down rather than parked.
                GroundClearance = -1.0,
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P14_SalvageYard"),
                    new PrefabChoice("P28_LogisticsPost")
                },
                BeaconName = "HOLDING 7 - MATERIEL RECLAMATION",
                RandomizeCargo = true,
                MinPlayerDistance = 2000.0,
                MaxPlayerDistance = 7000.0,
                CooldownSeconds = 3600.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 5000.0,
                MaxTotalSpawns = 2,
                RequiresFlags = new List<string> { "colony_seen" },
                RequiredFlagAgeSeconds = 1800.0,
                SetsFlagsOnSpawn = new List<string> { "colony_stripped" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "ColonyHoldout",
                Environment = Environment.Planet,
                Weight = 2f,
                SpawnStatic = true,
                Faction = "SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P13_PirateRelayPost"),
                    new PrefabChoice("P15_PirateStronghold", 0.4f)
                },
                BeaconName = "AUTOMATED DEFENCE - ACTIVE",
                RandomizeCargo = true,
                MinPlayerDistance = 2500.0,
                MaxPlayerDistance = 7000.0,
                CooldownSeconds = 5400.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 6000.0,
                MaxTotalSpawns = 1,
                RequiresFlags = new List<string> { "colony_stripped" },
                RequiredFlagAgeSeconds = 3600.0,
                SetsFlagsOnDestroyed = new List<string> { "colony_cleared" }
            });

            c.Rules.Add(new EncounterRule
            {
                Name = "ColonyReprisal",
                Environment = Environment.Planet,
                Weight = 1f,
                Faction = "SPRT",
                Prefabs = new List<PrefabChoice> {
                    new PrefabChoice("P12_MilitaryWatchtower"),
                    new PrefabChoice("P13_PirateRelayPost")
                },
                BeaconName = "SPRT // GROUND ELEMENT INBOUND",
                SpawnStatic = true,
                RandomizeCargo = true,
                CooldownSeconds = 3600.0,
                MaxConcurrent = 1,
                LifetimeSeconds = 0.0,
                DespawnDistance = 6000.0,
                RespondsToRules = new List<string> { "ColonyHoldout" },
                ResponseDelaySeconds = 900.0,
                ResponseWindowSeconds = 7200.0,
                ResponseDistance = 1200.0,
                ResponsePlayerRange = 15000.0,
                MaxTotalSpawns = 1
            });
        }

        public EncounterRule FindRule(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < Rules.Count; i++)
            {
                if (string.Equals(Rules[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return Rules[i];
            }
            return null;
        }

        /// <summary>
        /// Repairs shipped defaults that were wrong, and only those.
        ///
        /// v0.12.0 pointed both station rules at prefabs that have no store
        /// block in them, so the stations spawned as scenery. Anyone who ran
        /// that build has the broken list saved in their world and would have
        /// to delete the file to get the fix.
        ///
        /// The repair fires only when the rule's prefab list is EXACTLY the
        /// shipped-broken one. An author who edited it, added to it, or
        /// reordered it has expressed an intention, and this leaves it alone
        /// and lets the store gate report the problem instead.
        /// </summary>
        /// <summary>
        /// True when Sanitize() changed something the author would want
        /// written back to disk. Transient - the file never carries it.
        /// </summary>
        [XmlIgnore]
        public bool Repaired;

        /// <summary>
        /// Add rules that shipped after this config was written.
        ///
        /// Only for a file that still looks like the shipped set. A config
        /// carrying three quarters of the shipped rules is one that has been
        /// tuned, not one that has been replaced, and its author will want
        /// the new content. A hand-written file with four rules of its own
        /// is a deliberate short list, and having two dozen rules appear in
        /// it would be an outrage rather than an upgrade.
        ///
        /// A rule whose Name is already present is never touched either way.
        /// </summary>
        private bool AddMissingShippedRules()
        {
            var shipped = CreateDefault();

            // The question is "does THIS file look like the shipped set",
            // not "does this file already contain the shipped set". Those
            // are different, and getting them the wrong way round means the
            // guard tightens every time new content ships: a perfectly
            // ordinary 22-rule config scored 44% against a 54-rule release
            // and was refused the update it existed to receive.
            //
            // So: what fraction of the rules HERE are recognisably ours? A
            // tuned shipped config scores near 100 however much we add
            // later. A hand-written file of somebody's own rules scores 0.
            var shippedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < shipped.Rules.Count; i++)
                shippedNames.Add(shipped.Rules[i].Name);

            int recognised = 0;
            for (int i = 0; i < Rules.Count; i++)
                if (Rules[i] != null && shippedNames.Contains(Rules[i].Name)) recognised++;

            // Two tests, and both matter. The ratio says the file is ours
            // rather than somebody else's; the floor says it is a WHOLE
            // shipped set rather than a deliberate short list. A one-rule
            // file named SpaceWreck passes the ratio at 100% and should
            // still never wake up with fifty-three rules it did not ask for.
            // The smallest set this mod ever shipped was nineteen.
            const int MinRecognised = 12;
            if (recognised < MinRecognised) return false;
            if (recognised * 4 < Rules.Count * 3) return false;

            for (int i = 0; i < shipped.Rules.Count; i++)
            {
                var r = shipped.Rules[i];
                if (r == null || FindRule(r.Name) != null) continue;

                Rules.Add(r);
                Repaired = true;
                Warnings.Add("Added new rule '" + r.Name + "', which shipped after this config " +
                             "was written. Delete it from the file if you do not want it.");
            }
            return true;
        }

        /// <summary>
        /// v0.33.0. Give every rule that should have one a Discover spec,
        /// derived from what the rule already says about itself.
        ///
        /// Written as a derivation rather than as seventy-five hand-authored
        /// specs, for three reasons. A rule already declares its shape -
        /// station, airborne, cargo run, rover, armed, escort - and a spec
        /// is just that shape restated, so writing them out by hand would be
        /// the same information twice and the second copy would go stale. A
        /// rule added next year gets discovery without anybody remembering.
        /// And the whole policy is legible in one screen instead of scattered
        /// across a three-thousand-line literal.
        ///
        /// Rules deliberately left alone:
        ///
        ///   wrecks, ruins and derelicts   their look is the point. A wreck
        ///                                 rule wants a specific broken hull,
        ///                                 not whatever else fits the band.
        ///   anomalies and story bosses    named ships, authored on purpose.
        ///   rules with no prefabs at all  nothing to be a variant of.
        ///
        /// Returns how many rules were given a spec.
        /// </summary>
        /// <summary>
        /// Whether any rule in this file asks for people at all. Used to
        /// decide whether a change to how people behave is worth telling
        /// the owner of the file about.
        /// </summary>
        public bool StaffsAnybody()
        {
            if (Rules == null) return false;
            for (int i = 0; i < Rules.Count; i++)
                if (Rules[i] != null && Rules[i].Personnel > 0) return true;
            return false;
        }

        public int AttachShippedDiscovery(bool overwriteExisting)
        {
            int touched = 0;

            for (int i = 0; i < Rules.Count; i++)
            {
                var r = Rules[i];
                if (r == null || r.Prefabs == null || r.Prefabs.Count == 0) continue;
                if (r.Discover == null) r.Discover = new List<PrefabDiscovery>();

                // A spec the player wrote is a decision. Migrations do not
                // overrule decisions - same rule as everywhere else.
                if (r.Discover.Count > 0 && !overwriteExisting) continue;
                if (!WantsDiscovery(r)) continue;

                var spec = DeriveDiscovery(r);
                if (spec == null) continue;

                r.Discover.Clear();
                r.Discover.Add(spec);
                touched++;
            }
            return touched;
        }

        /// <summary>
        /// Rules whose whole point is the specific hull named on them.
        /// Matched by name because that is what carries the intent - a
        /// derelict and a freighter can have identical block counts.
        /// </summary>
        private static bool WantsDiscovery(EncounterRule r)
        {
            string n = r.Name ?? "";
            string[] authored = {
                "Wreck", "Ruin", "Derelict", "Crashed", "Anomal", "Alien",
                "Boss", "Salvage", "Frozen", "Colony", "Distress", "Beacon",
                "Debris", "Graveyard", "Relic", "Signal", "Stranded"
            };
            for (int i = 0; i < authored.Length; i++)
                if (n.IndexOf(authored[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;

            // A rule that buries its hull on purpose wants that hull. The
            // burial IS the authoring, and nothing else about the rule says
            // so, which is why this test is here and not in the name list.
            if (!double.IsNaN(r.GroundClearance) && r.GroundClearance < 0.0) return false;

            // Two things are deliberately NOT excluded here, though both
            // were on the first pass and both were wrong:
            //
            //   IsResponse   the hunter sent after a player is the single
            //                best place in the mod for a modded warship to
            //                turn up. Somebody who installs a warship pack
            //                wants to be chased by one. The named story
            //                bosses are already caught above, by name.
            //   SpawnStatic  a static non-station rule is an outpost, an
            //                installation, a staging post - precisely what a
            //                modded BASE pack should fill, and base packs
            //                are as common as ship packs. They get the
            //                installation shape below instead of nothing.
            return true;
        }

        private static PrefabDiscovery DeriveDiscovery(EncounterRule r)
        {
            var d = new PrefabDiscovery
            {
                // Every prefab in the world. The shape filters below are what
                // actually decide - a name pattern would only work for the
                // handful of packs whose naming convention we happened to
                // guess, and the whole point is to stop guessing.
                Pattern = "*",
                ModdedOnly = true,
                Weight = 0.5f
            };

            if (r.IsStation)
            {
                // A station is a building. Big, static, and it does not
                // matter whether it has a store block because stock is
                // virtual - so that is not required, only implied by the
                // block floor being high enough to exclude a shed.
                d.StaticOnly = "true";
                d.MinBlocks = 80;
                d.MaxRadius = 400.0;
                d.MaxAdopted = 5;
                d.Weight = 0.4f;
                return d;
            }

            if (r.SpawnStatic)
            {
                // An installation that is not a trading post: an outpost, a
                // watchtower, a staging post, a hostile compound. Smaller
                // floor than a station because plenty of good base-pack
                // content is one modest building, and armed if the rule is
                // one of the ones that shoots back.
                d.StaticOnly = "true";
                d.MinBlocks = 40;
                d.MaxRadius = 300.0;
                d.MaxAdopted = 5;
                d.Weight = 0.4f;
                if (LooksArmed(r)) d.RequireWeapons = true;
                return d;
            }

            if (r.IsGroundVehicle)
            {
                d.StaticOnly = "false";
                d.MinBlocks = 25;
                d.MaxBlocks = 900;
                d.MaxRadius = 60.0;
                d.MaxAdopted = 5;
                return d;
            }

            // Everything from here down flies or drifts, so it must be mobile.
            d.StaticOnly = "false";
            d.MinBlocks = 30;
            d.MaxRadius = 150.0;
            d.MaxAdopted = 6;

            // A cargo run is given a course, so it needs something that can
            // take one, and it is worth robbing, so it needs a hold.
            if (r.IsCargoRun)
            {
                d.RequireNavigation = true;
                d.RequireCargo = true;
                d.MinBlocks = 50;
                d.MaxAdopted = 4;
            }

            // Planetary flight. The hull has to work down here.
            if (r.IsAirborne && r.Environment != Environment.Space)
            {
                d.RequireAtmosphere = true;
                d.MaxRadius = 120.0;
            }

            // Armed rules get armed hulls. A patrol that adopted a mining
            // barge would still be a patrol, in name, escorting nothing,
            // threatening nobody.
            if (LooksArmed(r))
            {
                d.RequireWeapons = true;
                d.RequireCargo = false;
            }
            else if (!r.IsCargoRun && r.RandomizeCargo)
            {
                // Not armed and it carries loot: it is freight, and freight
                // without a hold is a hull nobody has any reason to stop.
                d.RequireCargo = true;
            }

            return d;
        }

        /// <summary>
        /// Whether a rule is one where the ships shoot. Read off the faction
        /// and the beacon rather than a flag, because no flag exists and
        /// adding one would mean editing every rule to set it.
        /// </summary>
        // ==============================================================
        //  Difficulty - the levers a losing player can actually reach.
        //
        //  PURE and static so it can be tested without a world, because
        //  the failure this guards against is silent: a gate that lets an
        //  armed spawn through during the grace period does not throw, it
        //  just kills somebody twenty minutes into a new save and they
        //  never come back to say so.
        // ==============================================================

        /// <summary>
        /// May an armed encounter spawn right now?
        ///
        /// Three independent reasons it might not, checked in the order a
        /// player would expect, and each one names itself so /hope diag
        /// can say which applied rather than reporting a bare refusal.
        /// </summary>
        public static bool HostilesAllowed(EncounterConfig cfg, EncounterRule rule,
                                           double playedSeconds, out string why)
        {
            why = null;
            if (cfg == null || rule == null) return true;

            // Not an armed rule at all - traders and traffic are never
            // gated. A grace period that stopped the economy would read as
            // the mod being broken, which is the problem it exists to
            // avoid, not create.
            if (!LooksArmed(rule)) return true;

            if (!cfg.HostilesEnabled)
            {
                why = "hostiles are paused (/hope resume to turn them back on)";
                return false;
            }

            double grace = cfg.GraceMinutes * 60.0;
            if (grace > 0.0 && playedSeconds < grace)
            {
                int left = (int)((grace - playedSeconds) / 60.0) + 1;
                why = "grace period - armed encounters start in about " + left + " min";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Expand a difficulty name into the settings it means.
        ///
        /// Returns false for a name it does not know rather than silently
        /// choosing one - a typo in a config file should tell the player,
        /// not quietly hand them a difficulty they did not pick.
        ///
        /// The presets deliberately move GRACE and FREQUENCY rather than
        /// making individual ships tougher. Players do not object to a
        /// hard fight; they object to being swarmed before they have
        /// anything to fight with, and to having no way to slow it down.
        /// </summary>
        public static bool ApplyDifficulty(EncounterConfig cfg, string name)
        {
            if (cfg == null || string.IsNullOrEmpty(name)) return false;
            string n = name.Trim().ToLowerInvariant();

            if (n == "calm")
            {
                cfg.Difficulty = "calm";
                cfg.GraceMinutes = 90;
                if (cfg.Crime != null) cfg.Crime.MaxHunters = 1;
                return true;
            }
            if (n == "normal")
            {
                cfg.Difficulty = "normal";
                cfg.GraceMinutes = 30;
                if (cfg.Crime != null) cfg.Crime.MaxHunters = 3;
                return true;
            }
            if (n == "hopeless")
            {
                cfg.Difficulty = "hopeless";
                cfg.GraceMinutes = 0;
                if (cfg.Crime != null) cfg.Crime.MaxHunters = 6;
                return true;
            }
            return false;
        }

        /// <summary>The difficulty names this build understands, for the
        /// command's usage line and for the manual. Derived rather than
        /// typed in three places.</summary>
        public static string[] DifficultyNames()
        {
            return new[] { "calm", "normal", "hopeless" };
        }

        public static bool LooksArmed(EncounterRule r)
        {
            string f = r.Faction ?? "";
            if (Same(f, "SPRT") || Same(f, TagWardens) || Same(f, TagSyndicate)) return true;

            string n = (r.Name ?? "") + " " + (r.BeaconName ?? "");
            string[] armed = { "Patrol", "Raider", "Pirate", "Warden", "Escort", "Military",
                               "Enforcer", "Interceptor", "Warship", "Strike", "Wingman",
                               "Gunship", "Hunter", "ARMED", "War" };
            for (int i = 0; i < armed.Length; i++)
                if (n.IndexOf(armed[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;

            return false;
        }

        /// <summary>
        /// v0.32.0. Replace the prefab list of a shipped airborne planetary
        /// rule that still carries the ion hulls it shipped with before the
        /// atmosphere measurement was made.
        ///
        /// Only replaces a list that is byte-for-byte the old default, by
        /// name and by count. A player who edited the list made a decision
        /// and keeps it - if what they chose cannot fly, the runtime gate
        /// says so in the log by name and by percentage, which is the right
        /// place for that conversation.
        /// </summary>
        private void RepointIonAirborneRules()
        {
            // The v0.31.0 defaults, verbatim. Written out rather than
            // derived, because "what did this rule USED to say" is not a
            // question a future CreateDefault() can answer.
            var old = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                { "PlanetaryTransport", new[] { "C55_Derelict_CommercialHopper",
                    "C21_Trade_ConsignmentDrone", "C00_Builder_Hauler", "C22_Trade_Merchant" } },
                { "SurveyFlight", new[] { "C13_Mining_SurveyDrone", "DS_Mining_ForemanDrone",
                    "DS_MiniMuleDrone", "DS_Builder_CoilDrone" } },
                { "PlanetaryPatrol", new[] { "C30_Military_Escort", "C33_Military_Enforcer",
                    "DS_PerimeterDrone" } },
                { "SmugglerRun", new[] { "C43_Pirate_ScoutDrone", "C20_Trade_PrivateSail",
                    "DS_MiniMuleDrone" } },
                { "RaiderFlight", new[] { "C40_Pirate_Vulture", "C43_Pirate_ScoutDrone",
                    "C41_Pirate_Carriage" } },
                { "RaiderWingman", new[] { "C43_Pirate_ScoutDrone",
                    "C34_Military_Munitions_Drone" } },
                { "HighAltitudeConvoy", new[] { "Eco_Ship_B60BulkFreighter",
                    "Eco_Ship_B980Hauler", "Eco_Ship_HeavyModuleFreighter",
                    "Eco_Ship_CivicHauler" } },
                { "PlanetaryHauler", new[] { "C00_Builder_Hauler", "C10_Mining_Carriage",
                    "C03_Builder_TugDrone", "DS_MiniMuleDrone" } }
            };

            var shipped = CreateDefault();
            int moved = 0, kept = 0;

            foreach (var pair in old)
            {
                var rule = FindRule(pair.Key);
                if (rule == null || rule.Prefabs == null) continue;

                var fresh = shipped.FindRule(pair.Key);
                if (fresh == null || fresh.Prefabs == null) continue;

                // Already correct, and there is nothing to say about it.
                //
                // An old file reaches here with the CURRENT lists more often
                // than you would think: a v6 config that has been through
                // AddMissingShippedRules carries whatever CreateDefault
                // holds today. Telling that player they had "edited" a list
                // they have never opened would be a lie printed in a
                // warning, so this case is silent, not counted.
                if (PrefabNamesMatch(rule.Prefabs, PrefabNames(fresh.Prefabs))) continue;

                if (!PrefabNamesMatch(rule.Prefabs, pair.Value)) { kept++; continue; }

                rule.Prefabs = fresh.Prefabs;
                moved++;
                Repaired = true;
            }

            if (moved > 0)
                Warnings.Add("Repointed " + moved + " planetary flight rule(s) at hulls that " +
                             "can actually fly in atmosphere. The ones they carried were ion, " +
                             "which keeps a fifth of its thrust at sea level - they sagged. " +
                             "Run /hope ships to see what each rule uses now.");

            if (kept > 0)
                Warnings.Add(kept + " planetary flight rule(s) have prefab lists you edited, so " +
                             "they were left alone. If any of those hulls are ion the log will " +
                             "name them at load, with the percentage of thrust they keep down " +
                             "here. Lower MinAtmosphericThrustFraction to fly them anyway.");
        }

        /// <summary>
        /// True if a prefab list is exactly this set of names - same count,
        /// same names, order and weights ignored. The order-insensitive test
        /// is deliberate: a player who reordered a list without changing it
        /// did not change it.
        /// </summary>
        private static string[] PrefabNames(List<PrefabChoice> list)
        {
            if (list == null) return new string[0];
            var names = new string[list.Count];
            for (int i = 0; i < list.Count; i++)
                names[i] = list[i] == null ? "" : list[i].Name;
            return names;
        }

        private static bool PrefabNamesMatch(List<PrefabChoice> have, string[] want)
        {
            if (have == null || want == null) return false;
            if (have.Count != want.Length) return false;

            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < have.Count; i++)
            {
                if (have[i] == null || string.IsNullOrEmpty(have[i].Name)) return false;
                set.Add(have[i].Name);
            }
            if (set.Count != want.Length) return false;

            for (int i = 0; i < want.Length; i++)
                if (!set.Contains(want[i])) return false;

            return true;
        }

        /// <summary>
        /// Point the shipped trade rules at their owning factions, where the
        /// author has not chosen somebody else. Returns true if anything
        /// changed.
        ///
        /// Only touches rules that are still blank. A Faction the author
        /// set by hand is a decision, and migrations do not overrule
        /// decisions.
        /// </summary>
        private bool AdoptShippedOwners()
        {
            var shipped = CreateDefault();
            bool changed = false;

            for (int i = 0; i < shipped.Rules.Count; i++)
            {
                var s = shipped.Rules[i];
                if (s == null || string.IsNullOrEmpty(s.Faction)) continue;

                var mine = FindRule(s.Name);
                if (mine == null || !string.IsNullOrEmpty(mine.Faction)) continue;

                mine.Faction = s.Faction;
                changed = true;
                Repaired = true;
            }
            return changed;
        }

        private void RepairBrokenStationDefaults()
        {
            // v0.24.2: PlanetSpawnAltitude changed MEANING, not just value.
            //
            // It used to be the altitude of a grid's ORIGIN. It is now the
            // altitude of its LOWEST POINT, because the origin is wherever
            // the prefab's author laid the first block and putting that ten
            // metres up buried everything hanging beneath it.
            //
            // A config written before that change carries 10.0 under the old
            // meaning. Read with the new one it does not bury anything - it
            // does the opposite, and leaves stations hovering ten metres in
            // the air. Changing what a number MEANS without migrating the
            // number is a quiet way to break a world that looked fine.
            //
            // Only the untouched old default is moved. An author who chose
            // their own altitude made a decision, and migrations do not
            // overrule decisions.
            // v0.27.0: wheels, and people.
            //
            // Rules only - no setting is moved. The ground vehicles and the
            // station staff are new content, and an author who has tuned
            // their own config should get the content without having any of
            // their numbers touched.
            if (ConfigVersion < 16)
            {
                int before16 = Rules.Count;
                if (AddMissingShippedRules() && Rules.Count > before16)
                {
                    Warnings.Add("Added ground vehicles. Convoys, warden patrols, ore " +
                                 "crawlers and syndicate runners now drive on the same " +
                                 "planets the aircraft fly over, owned by the same " +
                                 "factions, and robbing one counts the same way.");
                }
            }

            // v0.26.0: planets got traffic, and the rate limit that was
            // stopping it got loosened.
            //
            // The cooldown move is separate from the rules on purpose. New
            // rules are only offered to a config that looks like ours;
            // the cooldown is moved for anyone still on the untouched
            // default, because at 300 the new rules would be competing for
            // six spawns an hour with seventeen landmark rules and would
            // effectively never win one. An author who set their own number
            // made a decision and keeps it.
            if (ConfigVersion < 15)
            {
                if (Math.Abs(GlobalCooldownSeconds - 300.0) < 0.001)
                {
                    GlobalCooldownSeconds = 120.0;
                    Repaired = true;
                    Warnings.Add("GlobalCooldownSeconds moved from 300 to 120. At 300 the " +
                                 "world could only spawn six things an hour in total, which " +
                                 "the permanent landmarks won every time - it is why nothing " +
                                 "ever flew past. Set it back yourself if you liked it quiet.");
                }

                // AddMissingShippedRules returns "this file is recognisably
                // ours", NOT "rules were added" - it names every rule it adds
                // in a warning of its own and returns true either way. So the
                // summary below is gated on the COUNT changing. Announcing
                // planetary traffic to a config that already had it is a
                // small lie, and a migration that lies about what it did is
                // worse than one that says nothing.
                int before = Rules.Count;
                if (AddMissingShippedRules() && Rules.Count > before)
                {
                    Warnings.Add("Added planetary traffic. Planets had one rule that moved " +
                                 "and it needed two trade stations before it would; there is " +
                                 "now freight, survey flights, patrols, smugglers, raiders " +
                                 "and a high lane, none of which wait on anything.");
                }
            }

            if (ConfigVersion < 14)
            {
                if (Math.Abs(PlanetSpawnAltitude - 10.0) < 0.001)
                {
                    PlanetSpawnAltitude = 3.0;
                    Repaired = true;
                    Warnings.Add("PlanetSpawnAltitude now means the altitude of a grid's " +
                                 "LOWEST POINT rather than its origin, so the old default of " +
                                 "10m would have left stations hovering. Moved it to 3m. " +
                                 "Set it yourself if you want them higher.");
                }
            }

            // v0.31.0: PlanetSpawnAltitude was a HOVER height, and everything
            // used it.
            //
            // 3 m was chosen when the measurement was wrong and generous
            // margin covered for it. With the measurement fixed, 3 m is just
            // three metres of daylight under every station and every wreck -
            // which is what a player reported, in those words. The default is
            // now a resting height, and rules that should look crashed carry
            // their own negative clearance.
            if (ConfigVersion < 18 && Math.Abs(PlanetSpawnAltitude - 3.0) < 0.001)
            {
                PlanetSpawnAltitude = 0.5;
                Repaired = true;
                Warnings.Add("PlanetSpawnAltitude moved from 3m to 0.5m. It is a RESTING " +
                             "height now, not a hover height - the old value left everything " +
                             "floating three metres off the ground. Wrecks and ruins set " +
                             "their own GroundClearance, which is negative so they look " +
                             "like they came down rather than parked.");
            }

            // v0.32.0: the planetary flight rules were flying ion ships.
            //
            // Reported by a player, in exactly those words - ion ships
            // spawning in atmosphere, where they cannot fly. It was true of
            // seven of the eight airborne rules. The fix is two-part: the
            // shipped lists were repointed at hulls that measure 100% thrust
            // at sea level, and MinAtmosphericThrustFraction gates whatever
            // is left. This half hands the new lists to configs already on
            // disk, because the gate alone would have silenced SurveyFlight,
            // RaiderFlight and RaiderWingman outright - every hull on those
            // three was ion - and a silent rule is a worse bug than a
            // sagging one.
            if (ConfigVersion < 19) RepointIonAirborneRules();

            // v0.33.0: discovery was opt-in and nobody opted in.
            //
            // The machinery to adopt hulls a config had never heard of has
            // been there since v0.24.0, and every shipped rule left its
            // Discover list empty - so installing a ship pack changed
            // nothing, which is the opposite of what installing a ship pack
            // is for. The specs are derived from each rule's own shape now.
            // Only rules with an EMPTY list are given one: a spec somebody
            // wrote by hand is a decision.
            // v0.38.0 armed the roles that were always described as armed.
            // Say so on upgrade rather than letting somebody discover it by
            // being shot: a world that has been running for months is about
            // to behave differently.
            //
            // Gated on whether this config actually STAFFS anything. A file
            // with no personnel in it has no guards to arm, and warning it
            // about a change that cannot affect it is noise - the kind that
            // trains people to skip the warnings that matter.
            // v22 added the Rich HUD terminal and says NOTHING about it on
            // upgrade, deliberately. The rule this file already follows is
            // that a warning about a change which cannot affect you is
            // noise - the kind that trains people to skip the warnings that
            // matter. Rich HUD is client-side, optional, and absent from
            // almost every world; a player who has it will find the pages
            // in the menu they already open. There is nothing to act on.

            if (ConfigVersion < 21 && StaffsAnybody())
            {
                Warnings.Add("Guards, soldiers, mercenaries, pilots and dealers now " +
                             "carry weapons and will use them when they decide they are " +
                             "in a fight. Damage is " +
                             NpcWeaponDamageMultiplier.ToString("F2",
                                 System.Globalization.CultureInfo.InvariantCulture) +
                             " of what the ammunition normally does. Set " +
                             "NpcCombatEnabled false to leave everyone unarmed.");
            }

            if (ConfigVersion < 20)
            {
                int given = AttachShippedDiscovery(false);
                if (given > 0)
                {
                    Repaired = true;
                    Warnings.Add("Switched on automatic prefab adoption for " + given +
                                 " rule(s). Ship mods in the load order now spawn without " +
                                 "being typed into this file - matched on hull shape, not on " +
                                 "name, and only mod content because the vanilla lists are " +
                                 "already chosen. Set AutoAdoptModPrefabs false to stop it.");
                }
            }

            // v0.22.0: the economy grew owners.
            //
            // Every trade rule used to spawn unowned. That was invisible
            // until crime arrived and the question "who did you rob?" had
            // no answer. An existing config needs the factions, needs the
            // trade rules pointed at them, and needs the syndicate posts -
            // gated on the same "is this file recognisably ours" test as
            // AddMissingShippedRules, for the same reason.
            if (ConfigVersion < 13 && AddMissingShippedRules())
            {
                if (ModFactions == null) ModFactions = new List<ModFaction>();
                if (ModFactions.Count == 0)
                {
                    var shipped = CreateDefault();
                    ModFactions.AddRange(shipped.ModFactions);
                    Repaired = true;
                    Warnings.Add("Added the mod's NPC factions (" + ModFactions.Count +
                                 "). The trade network now has owners, which is what gives " +
                                 "a crime somebody to be committed against.");
                }

                if (AdoptShippedOwners())
                    Warnings.Add("Pointed the trade rules at their owning factions. Set " +
                                 "<Faction> yourself on any rule where you want somebody else.");

                if (Economy.FindProfile(EconomyProfiles, "BlackMarket") == null)
                {
                    var fresh = Economy.CreateDefaultProfiles();
                    var market = Economy.FindProfile(fresh, "BlackMarket");
                    if (market != null)
                    {
                        EconomyProfiles.Add(market);
                        Repaired = true;
                        Warnings.Add("Added the 'BlackMarket' economy profile for the " +
                                     "syndicate depots.");
                    }
                }
            }

            if (ConfigVersion >= 11) return;

            // v0.14.0: three cargo-run rules where there was one.
            // v0.15.0: thirty more, plus the faction war they are fought in.
            // Wars only where the war RULES landed. A config that does not
            // look like the shipped set gets neither, which keeps a
            // hand-written four-rule file from acquiring a faction conflict
            // it never asked for.
            if (ConfigVersion < 11 && AddMissingShippedRules())
                AddMissingShippedWars();

            if (ConfigVersion >= 8) return;

            // v0.13.0: shelves are sized to what a station can physically
            // hold, which made the old profile amounts nonsense.
            if (ConfigVersion < 8 && Economy.RetuneLegacyProfiles(EconomyProfiles, Warnings))
                Repaired = true;

            if (ConfigVersion >= 7) return;

            RepairStationRule("TradeOutpost",
                new[] { "RE04_SafehouseStation", "RE05_StagingStation", "RE21_AssemblyBarge" },
                new[] { "Economy_SpaceStation_10", "Economy_SpaceStation_11", "Economy_SpaceStation_12",
                        "Economy_SpaceStation_13", "Economy_SpaceStation_14", "Economy_SpaceStation_15" });

            RepairStationRule("MiningStation",
                new[] { "P5_ProspectingStation", "P6_OreProcessingFacility", "P4_ProcessingPlant" },
                new[] { "Economy_Outpost_10", "Economy_Outpost_11", "Economy_Outpost_12",
                        "Economy_Outpost_13", "Economy_Outpost_14" });
        }

        /// <summary>
        /// A war the shipped rules assume but this config has never heard
        /// of. Without it the two fleets spawn nose to nose and do nothing.
        /// </summary>
        private void AddMissingShippedWars()
        {
            var shipped = CreateDefault();
            for (int i = 0; i < shipped.FactionWars.Count; i++)
            {
                var w = shipped.FactionWars[i];
                if (w == null) continue;

                bool have = false;
                for (int j = 0; j < FactionWars.Count; j++)
                {
                    var mine = FactionWars[j];
                    if (mine == null) continue;

                    if ((Same(mine.TagA, w.TagA) && Same(mine.TagB, w.TagB)) ||
                        (Same(mine.TagA, w.TagB) && Same(mine.TagB, w.TagA)))
                    { have = true; break; }
                }
                if (have) continue;

                FactionWars.Add(w);
                Repaired = true;
                Warnings.Add("Added faction war " + w.TagA + " vs " + w.TagB +
                             ", which the shipped war rules assume. Delete it if you " +
                             "would rather those factions ignored each other.");
            }
        }

        private static bool Same(string a, string b)
        {
            return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private void RepairStationRule(string ruleName, string[] expected, string[] replacement)
        {
            var rule = FindRule(ruleName);
            if (rule == null || !rule.IsStation || rule.Prefabs == null) return;
            if (rule.Prefabs.Count != expected.Length) return;

            for (int i = 0; i < expected.Length; i++)
            {
                var c = rule.Prefabs[i];
                if (c == null || c.Name == null) return;
                if (!string.Equals(c.Name.Trim(), expected[i], StringComparison.OrdinalIgnoreCase)) return;

                // Any gate on the entry means it was authored, not shipped.
                if (!string.IsNullOrEmpty(c.RequiresMods) || !string.IsNullOrEmpty(c.BlockedByMods) ||
                    !string.IsNullOrEmpty(c.RequiresBlocks) || c.Fallback) return;
            }

            rule.Prefabs.Clear();
            for (int i = 0; i < replacement.Length; i++)
                rule.Prefabs.Add(new PrefabChoice(replacement[i]));

            Repaired = true;

            Warnings.Add("Station rule '" + ruleName + "' was using prefabs with no store block " +
                         "(a v0.12.0 default). Repointed it at the vanilla Economy_ stations, " +
                         "which have one. Edit <Prefabs> if you wanted something else.");
        }

        /// <summary>
        /// Comma-separated workshop ids to an array. A malformed entry is
        /// dropped rather than throwing: one bad number in a hand-edited
        /// file must not stop the world loading.
        /// </summary>
        private static ulong[] ParseModIds(string csv)
        {
            if (string.IsNullOrEmpty(csv)) return new ulong[0];
            var parts = csv.Split(',');
            var list = new List<ulong>();
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t.Length == 0) continue;
                ulong id;
                if (ulong.TryParse(t, out id) && id != 0) list.Add(id);
            }
            return list.ToArray();
        }

        /// <summary>Clamps nonsense values rather than trusting a hand-edited file.</summary>
        public void Sanitize()
        {
            Warnings.Clear();
            Repaired = false;

            // The stand-down list, parsed here so a typo is a dropped id
            // and a warning rather than a throw at world load.
            WeaponFrameworkModIds = ParseModIds(WeaponFrameworkMods);

            RepairBrokenStationDefaults();
            ConfigVersion = 23;

            // Below a second the terminal runs a command more often than a
            // person can read one; above a minute it stops feeling live.
            if (RichHudRefreshSeconds < 1.0) RichHudRefreshSeconds = 1.0;
            if (RichHudRefreshSeconds > 60.0) RichHudRefreshSeconds = 60.0;

            if (StartupDelaySeconds < 0.0) StartupDelaySeconds = 0.0;
            if (StartupDelaySeconds > 3600.0) StartupDelaySeconds = 3600.0;
            if (SettleSurveys < 1) SettleSurveys = 1;
            if (SettleSurveys > 20) SettleSurveys = 20;

            if (TickIntervalSeconds < 5.0) TickIntervalSeconds = 5.0;
            if (GlobalCooldownSeconds < 0.0) GlobalCooldownSeconds = 0.0;

            // Below half a second the cruise keeper costs more than the
            // traffic is worth; above ten, a flyer falls far enough between
            // updates to be visibly sagging.
            if (CruiseIntervalSeconds < 0.5) CruiseIntervalSeconds = 0.5;
            if (CruiseIntervalSeconds > 10.0) CruiseIntervalSeconds = 10.0;

            // The ordinary model writes velocity and then leaves the grid
            // to gravity until the next write, so the visible bob is
            // g*dt*dt/8 - four metres at the default two seconds, but over
            // a hundred at ten. The value is still allowed, because a
            // quiet server may want the cheaper tick and a hundred metres
            // at cruise altitude is survivable. It is not allowed to be a
            // surprise. Measured, named, and left to the reader to decide.
            double bob = 9.81 * CruiseIntervalSeconds * CruiseIntervalSeconds / 8.0;
            if (bob > 20.0)
                Warnings.Add("CruiseIntervalSeconds " +
                    CruiseIntervalSeconds.ToString("F1",
                        System.Globalization.CultureInfo.InvariantCulture) +
                    " lets airborne encounters sag and recover by about " +
                    bob.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) +
                    "m between updates, which is visible. Under 4s keeps it under 20m.");
            if (CruiseClimbRate < 1.0) CruiseClimbRate = 1.0;
            if (CruiseClimbRate > 60.0) CruiseClimbRate = 60.0;
            if (GroundDriveIntervalSeconds < 0.5) GroundDriveIntervalSeconds = 0.5;
            if (GroundDriveIntervalSeconds > 30.0) GroundDriveIntervalSeconds = 30.0;
            if (GroundStuckMetres < 0.0) GroundStuckMetres = 0.0;
            if (GroundStuckMetres > 500.0) GroundStuckMetres = 500.0;

            if (PersonnelTickSeconds < 1.0) PersonnelTickSeconds = 1.0;
            if (PersonnelTickSeconds > 60.0) PersonnelTickSeconds = 60.0;
            if (PersonnelArriveMetres < 0.5) PersonnelArriveMetres = 0.5;
            if (PersonnelArriveMetres > 30.0) PersonnelArriveMetres = 30.0;
            if (Panels == null) Panels = new PanelSettings();
            Panels.Sanitize();

            if (Fleet == null) Fleet = new FleetSettings();
            if (Fleet.FeePerMinute < 0L) Fleet.FeePerMinute = 0L;
            if (Fleet.MinMinutes < 1) Fleet.MinMinutes = 1;
            if (Fleet.MaxMinutes < Fleet.MinMinutes) Fleet.MaxMinutes = Fleet.MinMinutes;
            if (Fleet.MaxMinutes > 720) Fleet.MaxMinutes = 720;
            if (Fleet.MaxPerPlayer < 0) Fleet.MaxPerPlayer = 0;
            if (Fleet.MaxPerPlayer > 32) Fleet.MaxPerPlayer = 32;
            if (Fleet.MaxOwned < 0) Fleet.MaxOwned = 0;
            if (Fleet.MaxOwned > 64) Fleet.MaxOwned = 64;
            if (Fleet.ArriveMetres < 20.0) Fleet.ArriveMetres = 20.0;
            if (Fleet.SlowMetres <= Fleet.ArriveMetres)
                Fleet.SlowMetres = Fleet.ArriveMetres * 4.0;
            if (Fleet.EscortMetres < 50.0) Fleet.EscortMetres = 50.0;
            if (Fleet.PatrolMetres < 100.0) Fleet.PatrolMetres = 100.0;
            if (PersonnelSendOffChance < 0.0) PersonnelSendOffChance = 0.0;
            if (PersonnelSendOffChance > 1.0) PersonnelSendOffChance = 1.0;
            if (PersonnelSendOffMetres < 5.0) PersonnelSendOffMetres = 5.0;
            if (PersonnelSendOffMetres > 300.0) PersonnelSendOffMetres = 300.0;
            if (PersonnelSendOffSeconds < 0.5) PersonnelSendOffSeconds = 0.5;
            if (PersonnelSendOffSeconds > 30.0) PersonnelSendOffSeconds = 30.0;
            if (PersonnelSendOffStanding > 0) PersonnelSendOffStanding = 0;
            if (PersonnelStallTicks < 1) PersonnelStallTicks = 1;
            if (PersonnelStallTicks > 100) PersonnelStallTicks = 100;
            if (MinAtmosphericThrustFraction < 0.0) MinAtmosphericThrustFraction = 0.0;
            if (MinAtmosphericThrustFraction > 1.0) MinAtmosphericThrustFraction = 1.0;
            if (GreetDelaySeconds < 5.0) GreetDelaySeconds = 5.0;
            if (GreetDelaySeconds > 3600.0) GreetDelaySeconds = 3600.0;
            if (PersonnelTradeGraceSeconds < 0.0) PersonnelTradeGraceSeconds = 0.0;
            if (PersonnelTradeGraceSeconds > 3600.0) PersonnelTradeGraceSeconds = 3600.0;
            if (Mes == null) Mes = new MesImportSettings();
            Mes.Sanitize();

            // ---- the aerodynamic flight model ------------------------
            //
            // The speed check is the one that matters. Aerodynamic
            // Physics starts heating a hull at a speed derived from the
            // world's own speed cap, and a rule cruising above it would
            // slowly cook every aircraft this mod spawns. At the shipped
            // speeds nothing comes close - the fastest rule is 78 m/s
            // against a floor of 127 - but a server owner who has edited
            // a rule upward deserves to be told before their sky catches
            // fire rather than after.
            {
                double burnsAt = Aero.AblationSpeed(150.0, false, 1000.0);
                double fastest = 0.0;
                string worst = "";

                if (Rules != null)
                {
                    for (int i = 0; i < Rules.Count; i++)
                    {
                        var r = Rules[i];
                        if (r == null || !r.IsAirborne) continue;
                        if (r.DriftSpeedMax <= fastest) continue;
                        fastest = r.DriftSpeedMax;
                        worst = r.Name ?? "";
                    }
                }

                if (fastest > burnsAt)
                {
                    Warnings.Add("Rule '" + worst + "' cruises at up to " +
                                 fastest.ToString("F0",
                                     System.Globalization.CultureInfo.InvariantCulture) +
                                 " m/s. If this world runs Aerodynamic Physics, reentry " +
                                 "heating starts around " +
                                 burnsAt.ToString("F0",
                                     System.Globalization.CultureInfo.InvariantCulture) +
                                 " m/s and that traffic will slowly burn. Lower it, or " +
                                 "turn reentry off in that mod's settings.");
                }
            }

            if (AeroWindCarry < 0.0) AeroWindCarry = 0.0;
            if (AeroWindCarry > 1.0) AeroWindCarry = 1.0;
            if (AeroGain < 0.1) AeroGain = 0.1;
            if (AeroGain > 20.0) AeroGain = 20.0;

            // Below Earth-like gravity the controller cannot hold a ship
            // up at all, whatever else it is asked to do, and the result
            // is an aircraft that sinks for reasons nothing reports.
            if (AeroMaxAcceleration < 12.0) AeroMaxAcceleration = 12.0;
            if (AeroMaxAcceleration > 200.0) AeroMaxAcceleration = 200.0;

            // ---- the grammar ----------------------------------------
            //
            // A grammar is DATA a server owner edits, which means it is
            // data a server owner can break, which means the breakage has
            // to be reported here rather than discovered by a player
            // reading "((stationNam))" off a station sign.
            if (Grammar == null) Grammar = new List<GrammarRule>();
            if (Grammar.Count == 0 && SiteNames) Grammar = DefaultGrammar();

            if (Grammar.Count > 0)
            {
                var check = new Grammar(Grammar);
                var missing = check.MissingSymbols();
                if (missing.Count > 0)
                {
                    Warnings.Add("The Grammar section refers to " + missing.Count +
                                 " symbol(s) that are not defined: " +
                                 string.Join(", ", missing.ToArray()) +
                                 ". Anything using them falls back to the rule name " +
                                 "rather than printing a broken symbol. Check for typos.");
                }

                // The symbols the mod itself asks for by name. A grammar
                // that has dropped one is not broken - it just stops
                // naming that kind of site - but it should say so.
                foreach (var needed in new[] { "stationName", "minerName",
                                               "wardenName", "syndicateName", "rumour" })
                {
                    if (check.Has(needed)) continue;
                    Warnings.Add("The Grammar section defines no '" + needed +
                                 "' rule, so nothing will use it. That is fine if " +
                                 "you meant it; add the symbol back to undo it.");
                }
            }

            if (RegionalPriceSpread < 0.0) RegionalPriceSpread = 0.0;
            if (RegionalPriceSpread > 0.75) RegionalPriceSpread = 0.75;
            if (RegionCellMetres < 1000.0) RegionCellMetres = 1000.0;
            if (RegionPlanetReach < 1.0) RegionPlanetReach = 1.0;
            if (PersonnelRestockShare < 0.0) PersonnelRestockShare = 0.0;
            if (PersonnelRestockShare > 4.0) PersonnelRestockShare = 4.0;
            if (PersonnelStaffRange < 0.0) PersonnelStaffRange = 0.0;
            if (PersonnelHireCooldownSeconds < 0.0) PersonnelHireCooldownSeconds = 0.0;
            if (PersonnelHireCooldownSeconds > 3600.0) PersonnelHireCooldownSeconds = 3600.0;
            if (PersonnelHireBudgetPerCrew < 0) PersonnelHireBudgetPerCrew = 0;
            if (PersonnelSiteRadius < 10.0) PersonnelSiteRadius = 10.0;
            if (PersonnelSiteRadius > 20000.0) PersonnelSiteRadius = 20000.0;
            if (PersonnelMemorySeconds < 0.0) PersonnelMemorySeconds = 0.0;
            if (PersonnelMemorySeconds > 3600.0) PersonnelMemorySeconds = 3600.0;
            if (MaxActiveEncounters < 0) MaxActiveEncounters = 0;
            if (MaxPermanentEncounters < 0) MaxPermanentEncounters = 0;
            if (MaxFleetEncounters < 0) MaxFleetEncounters = 0;
            if (PlanetOccupancyDelaySeconds < 0.0) PlanetOccupancyDelaySeconds = 0.0;
            if (PlanetOccupancyMinBlocks < 0) PlanetOccupancyMinBlocks = 0;
            if (SpaceFocusBias < 1f) SpaceFocusBias = 1f;
            if (MaxLogisticsEncounters < 0) MaxLogisticsEncounters = 0;
            if (OverdueDespawnRadius < 0.0) OverdueDespawnRadius = 0.0;
            if (PlacementClearanceMargin < 0.0) PlacementClearanceMargin = 0.0;
            if (MinEncounterSeparation < 0.0) MinEncounterSeparation = 0.0;
            if (PlacementAttempts < 1) PlacementAttempts = 1;
            if (PlacementAttempts > 32) PlacementAttempts = 32;
            // The floor used to be 1.0, which quietly made burial impossible -
            // and burial is exactly what a crashed hull needs. Negative is a
            // legitimate value now, so the clamp only guards the absurd.
            if (PlanetSpawnAltitude < -20.0) PlanetSpawnAltitude = -20.0;
            if (PlanetSpawnAltitude > 500.0) PlanetSpawnAltitude = 500.0;

            for (int i = 0; i < Rules.Count; i++)
            {
                var gr = Rules[i];
                if (gr == null || double.IsNaN(gr.GroundClearance)) continue;

                if (gr.GroundClearance < -50.0) gr.GroundClearance = -50.0;
                if (gr.GroundClearance > 500.0) gr.GroundClearance = 500.0;
            }
            // Negative is meaningless; 0 is the documented "off" switch, so it
            // is floored rather than clamped up to some minimum.
            if (MaxPlacementGravityG < 0.0) MaxPlacementGravityG = 0.0;
            if (SpawnChance < 0f) SpawnChance = 0f;
            if (SpawnChance > 1f) SpawnChance = 1f;
            if (Rules == null) Rules = new List<EncounterRule>();

            for (int i = 0; i < Rules.Count; i++)
            {
                var r = Rules[i];
                if (r == null) continue;
                if (string.IsNullOrEmpty(r.Name)) r.Name = "rule" + i;
                if (r.Weight < 0f) r.Weight = 0f;
                if (r.MinPlayerDistance < 0.0) r.MinPlayerDistance = 0.0;
                if (r.MaxPlayerDistance < r.MinPlayerDistance + 100.0)
                    r.MaxPlayerDistance = r.MinPlayerDistance + 100.0;
                if (r.CooldownSeconds < 0.0) r.CooldownSeconds = 0.0;
                if (r.MaxConcurrent < 0) r.MaxConcurrent = 0;
                if (r.LifetimeSeconds < 0.0) r.LifetimeSeconds = 0.0;
                if (r.DespawnDistance < 0.0) r.DespawnDistance = 0.0;
                if (r.DriftSpeedMin < 0.0) r.DriftSpeedMin = 0.0;
                if (r.DriftSpeedMax < r.DriftSpeedMin) r.DriftSpeedMax = r.DriftSpeedMin;
                if (r.DriftSpeedMax > 100.0) r.DriftSpeedMax = 100.0;

                // ---- planetary flight -------------------------------------
                //
                // An airborne rule is flown by the mod rather than dropped,
                // and three of its other settings stop meaning what they say
                // when it is. Rather than let those contradictions reach the
                // spawner, they are resolved here and said out loud.

                if (r.FlightAltitudeMin < 0.0) r.FlightAltitudeMin = 0.0;
                if (r.FlightAltitudeMax < 0.0) r.FlightAltitudeMax = 0.0;

                // ---- ground vehicles ------------------------------------

                if (r.GroundVehicle)
                {
                    if (r.FlightAltitudeMax > 0.0)
                    {
                        r.GroundVehicle = false;
                        Warnings.Add("Rule '" + r.Name + "' is both airborne AND a ground " +
                                     "vehicle, which cannot both be true. Kept the flight " +
                                     "altitude and turned the wheels off.");
                    }
                    else if (r.IsStation)
                    {
                        r.GroundVehicle = false;
                        Warnings.Add("Rule '" + r.Name + "' is a station AND a ground " +
                                     "vehicle. A station is placed permanently and " +
                                     "remembered by position, so it cannot drive off. " +
                                     "Turned the wheels off.");
                    }
                    else if (r.SpawnStatic)
                    {
                        r.SpawnStatic = false;
                        Warnings.Add("Rule '" + r.Name + "' is a ground vehicle, so " +
                                     "SpawnStatic was turned off. A static grid has no " +
                                     "physics to drive with.");
                    }

                    if (r.GroundVehicle && r.DriftSpeedMax <= 0.0)
                    {
                        r.DriftSpeedMin = 8.0;
                        r.DriftSpeedMax = 16.0;
                        Warnings.Add("Rule '" + r.Name + "' is a ground vehicle with no " +
                                     "speed, which would leave it idling. Gave it " +
                                     "8-16 m/s.");
                    }

                    // 40 m/s is already fast for something on wheels over
                    // terrain; past that they leave the ground on bumps.
                    if (r.GroundVehicle && r.DriftSpeedMax > 40.0)
                    {
                        r.DriftSpeedMax = 40.0;
                        if (r.DriftSpeedMin > 40.0) r.DriftSpeedMin = 40.0;
                        Warnings.Add("Rule '" + r.Name + "' asked for more than 40 m/s on " +
                                     "wheels. Capped it - past that a rover spends more " +
                                     "time airborne than driving.");
                    }
                }

                // ---- personnel -------------------------------------------

                if (r.Personnel < 0) r.Personnel = 0;
                if (r.Personnel > 12)
                {
                    r.Personnel = 12;
                    Warnings.Add("Rule '" + r.Name + "' asked for more than 12 people. " +
                                 "Capped it - every one of them is a walking entity the " +
                                 "server has to simulate.");
                }
                if (r.PersonnelAgents == null) r.PersonnelAgents = new List<string>();
                for (int a2 = r.PersonnelAgents.Count - 1; a2 >= 0; a2--)
                {
                    if (string.IsNullOrEmpty((r.PersonnelAgents[a2] ?? "").Trim()))
                        r.PersonnelAgents.RemoveAt(a2);
                    else
                        r.PersonnelAgents[a2] = r.PersonnelAgents[a2].Trim();
                }

                if (r.FlightAltitudeMax > 0.0)
                {
                    // A ceiling of 20km is above every vanilla planet's
                    // atmosphere. Past that there is no gravity to hold
                    // against and the cruise keeper hands the grid back.
                    if (r.FlightAltitudeMax > 20000.0) r.FlightAltitudeMax = 20000.0;

                    // Below fifty metres a grid is not flying over the
                    // terrain, it is skimming it, and the first hill wins.
                    if (r.FlightAltitudeMin < 50.0) r.FlightAltitudeMin = 50.0;
                    if (r.FlightAltitudeMin > r.FlightAltitudeMax)
                        r.FlightAltitudeMin = r.FlightAltitudeMax;

                    if (r.SpawnStatic)
                    {
                        r.SpawnStatic = false;
                        Warnings.Add("Rule '" + r.Name + "' is airborne, so SpawnStatic was " +
                                     "turned off. A static grid cannot be flown, and one " +
                                     "left in the sky is a floating building.");
                    }

                    if (r.IsStation)
                    {
                        r.FlightAltitudeMin = 0.0;
                        r.FlightAltitudeMax = 0.0;
                        Warnings.Add("Rule '" + r.Name + "' is a station AND airborne, which " +
                                     "cannot both be true - a station is placed permanently " +
                                     "and remembered by position. Cleared the flight " +
                                     "altitude and left it on the ground.");
                    }
                    else
                    {
                        // A flyer with no expiry never stops being flown, and
                        // the world accumulates aircraft until the budget is
                        // full of them for the life of the save.
                        if (r.LifetimeSeconds <= 0.0)
                        {
                            r.LifetimeSeconds = 900.0;
                            Warnings.Add("Rule '" + r.Name + "' is airborne and never expired. " +
                                         "Gave it a 900s lifetime - traffic that never leaves " +
                                         "is not traffic, it is a permanent aircraft.");
                        }

                        // Airborne with no speed is a hovering ornament.
                        //
                        // A cargo run gets its own speed rather than a
                        // generic one: it has already declared how fast it
                        // travels, and this is only the fallback for when it
                        // finds no station to head for.
                        if (r.DriftSpeedMax <= 0.0)
                        {
                            double fallback = r.IsCargoRun && r.CargoRunSpeed > 0.0
                                ? r.CargoRunSpeed : 30.0;

                            r.DriftSpeedMin = fallback * 0.8;
                            r.DriftSpeedMax = fallback;
                            Warnings.Add("Rule '" + r.Name + "' is airborne with no drift " +
                                         "speed, which would leave it hovering. Gave it " +
                                         r.DriftSpeedMin.ToString("F0") + "-" +
                                         r.DriftSpeedMax.ToString("F0") + " m/s.");
                        }
                    }
                }

                // ---- v0.10.0 fields ----

                if (r.Prefabs == null) r.Prefabs = new List<PrefabChoice>();
                for (int p = r.Prefabs.Count - 1; p >= 0; p--)
                {
                    var choice = r.Prefabs[p];

                    // A nameless entry is a typo in the XML, not a request for
                    // a random prefab. Drop it rather than spawning something
                    // arbitrary and calling it authored content.
                    if (choice == null || string.IsNullOrEmpty(choice.Name.Trim()))
                    {
                        r.Prefabs.RemoveAt(p);
                        continue;
                    }

                    choice.Name = choice.Name.Trim();
                    if (choice.Weight < 0f) choice.Weight = 0f;
                }

                for (int p = 0; p < r.Prefabs.Count; p++)
                {
                    var choice = r.Prefabs[p];
                    if (choice == null) continue;

                    if (choice.RequiresMods == null) choice.RequiresMods = "";
                    if (choice.BlockedByMods == null) choice.BlockedByMods = "";
                    if (choice.RequiresBlocks == null) choice.RequiresBlocks = "";

                    if (PrefabChoice.HasUnparsableId(choice.RequiresMods) ||
                        PrefabChoice.HasUnparsableId(choice.BlockedByMods))
                    {
                        Warnings.Add("Rule '" + r.Name + "', prefab '" + choice.Name +
                                     "': a workshop id could not be read as a number. " +
                                     "Ids are the digits at the end of the workshop URL.");
                    }

                    choice.ParseGates();
                    choice.Available = true;
                }

                if (r.RequiresMods == null) r.RequiresMods = new List<ulong>();
                if (r.BlockedByMods == null) r.BlockedByMods = new List<ulong>();
                if (r.RequiresBlocks == null) r.RequiresBlocks = new List<string>();
                r.ContentAvailable = true;
                r.SiteAvailable = true;
                r.WeightBias = 1f;

                // Faction tags are case-insensitive to the game but the log is
                // easier to read when they all look the same.
                if (r.Faction == null) r.Faction = "";
                r.Faction = r.Faction.Trim().ToUpperInvariant();

                if (r.BeaconName == null) r.BeaconName = "";

                if (r.Discover == null) r.Discover = new List<PrefabDiscovery>();
                for (int d = r.Discover.Count - 1; d >= 0; d--)
                {
                    var spec = r.Discover[d];
                    if (spec == null) { r.Discover.RemoveAt(d); continue; }
                    spec.Sanitize();

                    // A discovery with no pattern would adopt the entire
                    // prefab set of the world, which is never what anybody
                    // meant and is expensive to find out by accident.
                    if (spec.Pattern.Length == 0)
                    {
                        Warnings.Add("Rule '" + r.Name + "' has a <From> with no Pattern. " +
                                     "Dropped it - an empty pattern matches every prefab in " +
                                     "the world.");
                        r.Discover.RemoveAt(d);
                    }
                }
                if (r.Adopted == null) r.Adopted = new List<string>();

                if (r.NetworkWith == null) r.NetworkWith = new List<string>();
                if (r.NetworkMinRange < 100.0) r.NetworkMinRange = 100.0;
                if (r.NetworkMaxRange < r.NetworkMinRange) r.NetworkMaxRange = r.NetworkMinRange;

                if (r.Escorts == null) r.Escorts = new List<EscortSpec>();
                for (int e = r.Escorts.Count - 1; e >= 0; e--)
                {
                    var esc = r.Escorts[e];
                    if (esc == null || string.IsNullOrEmpty(esc.Rule))
                    {
                        r.Escorts.RemoveAt(e);
                        continue;
                    }

                    esc.Rule = esc.Rule.Trim();
                    if (esc.MinCount < 0) esc.MinCount = 0;
                    if (esc.MaxCount < esc.MinCount) esc.MaxCount = esc.MinCount;

                    // A hard cap, because an escort list is the one place a
                    // typo can spawn two hundred ships in a single tick.
                    if (esc.MaxCount > 12) esc.MaxCount = 12;

                    if (esc.MinRange < 30.0) esc.MinRange = 30.0;
                    if (esc.MaxRange < esc.MinRange) esc.MaxRange = esc.MinRange;
                    if (esc.MaxRange > 20000.0) esc.MaxRange = 20000.0;
                }

                if (r.RespondsToRules == null) r.RespondsToRules = new List<string>();
                if (r.ResponseDelaySeconds < 0.0) r.ResponseDelaySeconds = 0.0;

                // A zero window means the response is eligible for exactly one
                // instant and would almost always be missed. Treat it as a
                // mistake and give it a usable default.
                if (r.ResponseWindowSeconds <= 0.0) r.ResponseWindowSeconds = 600.0;

                if (r.ResponseDistance < 0.0) r.ResponseDistance = 0.0;
                if (r.ResponsePlayerRange < 0.0) r.ResponsePlayerRange = 0.0;

                if (r.EconomyProfile == null) r.EconomyProfile = "";
                if (r.CargoRunSpeed < 1.0) r.CargoRunSpeed = 1.0;
                if (r.CargoRunSpeed > 300.0) r.CargoRunSpeed = 300.0;
                if (r.CargoRunMaxRange < 500.0) r.CargoRunMaxRange = 500.0;

                // A station that drifts away or expires is not a station.
                // Coerce rather than warn: the author's intent is unambiguous
                // and a silently mobile shop is a worse outcome than a quiet
                // correction.
                if (r.IsStation)
                {
                    r.SpawnStatic = true;
                    r.LifetimeSeconds = 0.0;
                    r.DriftSpeedMin = 0.0;
                    r.DriftSpeedMax = 0.0;
                }
            }

            if (Currency == null) Currency = new CurrencySettings();
            Ledger.Sanitize(null, Currency, Warnings);

            if (Reach == null) Reach = new ReachSettings();
            Reach.Sanitize();

            if (Crime == null) Crime = new CrimeSettings();
            Crime.Sanitize();

            if (ModFactions == null) ModFactions = new List<ModFaction>();
            for (int i = ModFactions.Count - 1; i >= 0; i--)
            {
                var f = ModFactions[i];
                if (f == null) { ModFactions.RemoveAt(i); continue; }

                f.Tag = (f.Tag ?? "").Trim().ToUpperInvariant();
                f.Name = (f.Name ?? "").Trim();

                if (f.Tag.Length == 0 || f.Name.Length == 0)
                {
                    Warnings.Add("Dropped a ModFaction with no tag or no name.");
                    ModFactions.RemoveAt(i);
                    continue;
                }

                // Keen's own guidance: an NPC tag of three letters or fewer
                // collides with the player faction namespace.
                if (f.Tag.Length < 4)
                    Warnings.Add("ModFaction '" + f.Tag + "' has a tag shorter than four " +
                                 "characters, which can collide with a player faction.");
            }

            // Cache the two questions the crime system asks constantly.
            LawfulTags.Clear();
            SyndicateTag = "";
            for (int i = 0; i < ModFactions.Count; i++)
            {
                var f = ModFactions[i];
                if (f.Lawful) LawfulTags.Add(f.Tag);
                if (f.Syndicate && SyndicateTag.Length == 0) SyndicateTag = f.Tag;
            }

            // Only worth saying when the file HAS factions but none of them
            // fences. A config with no ModFactions at all is simply not
            // using the crime system, and nagging it about a missing fence
            // is nagging it about a feature it declined.
            if (Crime.Enabled && ModFactions.Count > 0 && SyndicateTag.Length == 0)
                Warnings.Add("Crime is enabled and factions exist, but none is marked " +
                             "Syndicate, so there is nowhere to fence stolen goods. They " +
                             "will be refused everywhere until one exists.");

            if (FactionWars == null) FactionWars = new List<FactionWar>();
            for (int i = FactionWars.Count - 1; i >= 0; i--)
            {
                var w = FactionWars[i];
                if (w == null) { FactionWars.RemoveAt(i); continue; }

                w.TagA = (w.TagA ?? "").Trim().ToUpperInvariant();
                w.TagB = (w.TagB ?? "").Trim().ToUpperInvariant();

                if (w.TagA.Length == 0 || w.TagB.Length == 0 || w.TagA == w.TagB)
                {
                    Warnings.Add("Dropped a FactionWar entry that names " +
                                 (w.TagA == w.TagB ? "the same faction twice." : "a blank faction."));
                    FactionWars.RemoveAt(i);
                }
            }

            if (EconomyProfiles == null) EconomyProfiles = new List<EconomyProfile>();
            if (EconomyTickSeconds < 5.0) EconomyTickSeconds = 5.0;
            if (StoreScanRadius < 1000.0) StoreScanRadius = 1000.0;
            if (TradeReachMetres < 5.0) TradeReachMetres = 5.0;
            if (TradeReachMetres > 2000.0) TradeReachMetres = 2000.0;
            if (DefaultStoreProfile == null) DefaultStoreProfile = "";
            Economy.Sanitize(EconomyProfiles, Warnings);

            ValidateResponseTargets();
            ValidateEscorts();
            ValidateEconomyRefs();
        }

        /// <summary>
        /// A response rule pointing at a rule name that does not exist can never
        /// fire, and the failure is completely silent - no error, just an
        /// encounter that never happens. Say so at load time instead.
        /// </summary>
        private void ValidateResponseTargets()
        {
            for (int i = 0; i < Rules.Count; i++)
            {
                var r = Rules[i];
                if (r == null || !r.IsResponse) continue;

                for (int t = 0; t < r.RespondsToRules.Count; t++)
                {
                    string target = r.RespondsToRules[t];
                    if (FindRule(target) == null)
                        Warnings.Add("Rule '" + r.Name + "' responds to '" + target +
                                     "', which is not a rule in this config. It will never fire.");
                    else if (string.Equals(target, r.Name, StringComparison.OrdinalIgnoreCase))
                        Warnings.Add("Rule '" + r.Name + "' responds to itself. It will never fire.");
                }
            }
        }

        /// <summary>
        /// Escort targets that do not exist, and rules that escort
        /// themselves. Both are silent failures otherwise: the boss simply
        /// arrives alone, or the sector fills up.
        ///
        /// This is NOT part of the economy validation, whatever it sat next
        /// to at first - it must run for every config, economy or not.
        /// </summary>
        private void ValidateEscorts()
        {
            for (int i = 0; i < Rules.Count; i++)
            {
                var r = Rules[i];
                if (r == null || r.Escorts == null) continue;

                for (int e = 0; e < r.Escorts.Count; e++)
                {
                    var esc = r.Escorts[e];
                    if (esc == null) continue;

                    if (string.Equals(esc.Rule, r.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        Warnings.Add("Rule '" + r.Name + "' escorts itself. That is a spawn loop; " +
                                     "give the escort its own rule.");
                    }
                    else if (FindRule(esc.Rule) == null)
                    {
                        Warnings.Add("Rule '" + r.Name + "' has an escort naming '" + esc.Rule +
                                     "', which is not a rule in this file. It will spawn alone.");
                    }
                }
            }
        }

        /// <summary>
        /// A station pointing at a profile that does not exist would spawn
        /// with an empty shop and no explanation. Say so at load.
        /// </summary>
        private void ValidateEconomyRefs()
        {
            // No profiles means the economy layer is simply not in use, and a
            // world that never asked for one should not be told its default
            // profile is missing. Legacy configs land here and stay quiet.
            bool economyInUse = EconomyProfiles.Count > 0;
            for (int i = 0; i < Rules.Count && !economyInUse; i++)
                if (Rules[i] != null && (Rules[i].IsStation || !string.IsNullOrEmpty(Rules[i].EconomyProfile)))
                    economyInUse = true;

            if (!economyInUse) return;

            for (int i = 0; i < Rules.Count; i++)
            {
                var r = Rules[i];
                if (r == null) continue;

                if (r.IsStation && string.IsNullOrEmpty(r.EconomyProfile))
                {
                    Warnings.Add("Station rule '" + r.Name + "' has no EconomyProfile. " +
                                 "It will spawn but sell nothing.");
                    continue;
                }

                if (!string.IsNullOrEmpty(r.EconomyProfile) &&
                    Economy.FindProfile(EconomyProfiles, r.EconomyProfile) == null)
                {
                    Warnings.Add("Rule '" + r.Name + "' wants economy profile '" +
                                 r.EconomyProfile + "', which is not defined.");
                }
            }

            if (StockAllStores && !string.IsNullOrEmpty(DefaultStoreProfile) &&
                Economy.FindProfile(EconomyProfiles, DefaultStoreProfile) == null)
            {
                Warnings.Add("StockAllStores is on but DefaultStoreProfile '" +
                             DefaultStoreProfile + "' is not defined. Foreign stores will be left alone.");
            }
        }

        /// <summary>
        /// Problems found while sanitizing. Not serialized - the director logs
        /// these after a load so a broken chain is visible without VerboseLogging.
        /// </summary>
        [XmlIgnore]
        public List<string> Warnings = new List<string>();
    }
}
