using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using VRageMath;

namespace HopelessEncounters.Bridge
{
    // ------------------------------------------------------------------
    // Plain data types handed between GameBridge and core logic.
    //
    // Deliberate exception to the "no Keen types" rule: VRageMath.Vector3D
    // and MatrixD. They are pure math structs, have been byte-identical
    // since 2014, and writing our own would be pointless churn. Everything
    // else here is ours.
    // ------------------------------------------------------------------

    public enum RunContext
    {
        Unknown = 0,
        Singleplayer,       // IsServer && !IsDedicated && no remote clients expected
        ListenServerHost,   // IsServer && !IsDedicated
        DedicatedServer,    // IsServer && IsDedicated
        Client              // !IsServer
    }

    public enum LogLevel { Debug, Info, Warn, Error }

    /// <summary>Everything core needs to know about a player. No IMyPlayer leaks out.</summary>
    public struct PlayerInfo
    {
        public long IdentityId;
        public ulong SteamId;
        public string DisplayName;
        public Vector3D Position;
        public long FactionId;      // 0 if none
        public int PromoteLevel;    // 0 none .. 4 admin/owner
        public bool IsBot;
        public bool InNaturalGravity;   // drives Space/Planet rule eligibility

        public bool IsAdmin { get { return PromoteLevel >= 3; } }
    }

    /// <summary>Minimal planet description. Core never holds an IMyPlanet.</summary>
    public struct PlanetInfo
    {
        public long EntityId;
        public string Name;
        public Vector3D Center;
        public double AverageRadius;
        public double MaxRadius;
        public bool HasAtmosphere;

        public bool IsValid { get { return EntityId != 0; } }
    }

    /// <summary>Minimal grid description for tracking and cleanup.</summary>
    public struct GridInfo
    {
        public long EntityId;
        public string Name;
        public Vector3D Position;
        public int BlockCount;
        public bool IsStatic;
        public long OwnerIdentityId;
    }

    /// <summary>
    /// One spawn group as the game holds it, description included.
    ///
    /// The description is the payload: content packs written for other
    /// frameworks put their whole configuration in there as a tag block,
    /// which means any mod can read it. See MesImport.
    /// </summary>
    public struct SpawnGroupInfo
    {
        public string Subtype;
        public string Description;
        public float Frequency;
        public bool IsPirate;

        /// <summary>Highest per-prefab Speed in the group, m/s. 0 when unset.</summary>
        public double Speed;

        /// <summary>
        /// The vanilla Behaviour field off the group's first prefab entry.
        ///
        /// Content packs put a profile name here - it is how a group says
        /// which AI its ship should fly. The profile itself is a separate
        /// definition; see BehaviourProfile.
        /// </summary>
        public string Behaviour;
    }

    /// <summary>
    /// A behaviour or autopilot profile as a content pack ships it.
    ///
    /// Packs carry these as ordinary definitions of whatever type is
    /// convenient - an inventory component, usually - with the real payload
    /// in the Description. So this is deliberately type-agnostic: a subtype
    /// and a blob of text, found by scanning for the marker rather than by
    /// asking for a class the pack did not have to use.
    /// </summary>
    public struct BehaviourProfile
    {
        public string Subtype;
        public string Description;
    }

    /// <summary>What core hands the bridge when it wants something spawned.</summary>
    public struct SpawnRequest
    {
        public string SpawnGroupName;   // vanilla MySpawnGroupDefinition subtype
        public string PrefabName;       // used when SpawnGroupName is null
        public Vector3D Position;
        public Vector3D Forward;
        public Vector3D Up;
        public Vector3D LinearVelocity;
        public long OwnerIdentityId;    // 0 = unowned
        public string BeaconName;       // null = leave prefab default
        public bool SpawnStatic;

        /// <summary>Fill cargo containers via SpawningOptions.SpawnRandomCargo.</summary>
        public bool RandomizeCargo;
    }

    /// <summary>Result of a spawn attempt. Never throws into core.</summary>
    public struct SpawnResult
    {
        public bool Success;
        public string FailureReason;
        public long[] GridEntityIds;
        public Vector3D ActualPosition;

        public static SpawnResult Failed(string reason)
        {
            return new SpawnResult
            {
                Success = false,
                FailureReason = reason,
                GridEntityIds = new long[0]
            };
        }
    }

    /// <summary>Which of the mod's block apps a text panel is.</summary>
    public enum PanelKind
    {
        /// <summary>[hope market] and the rest - runs a read-only command.</summary>
        Readout = 0,

        /// <summary>[jobs] - the contract board, with Take buttons.</summary>
        JobBoard = 1,

        /// <summary>[rig] - the mining readout, with a Register button.</summary>
        RigPanel = 2,

        /// <summary>
        /// [hope settings] - the settings face, with the switches beside it.
        ///
        /// This one draws itself instead of running a command, because
        /// there is no read-only command that prints the whole settings
        /// block, and inventing one would put the same text in two places
        /// that could then disagree.
        /// </summary>
        Settings = 3,

        /// <summary>
        /// [hope log] - everything this mod has said to the block's
        /// owner, whether or not it was shown.
        ///
        /// Draws itself for the same reason the settings panel does, and
        /// exists because a player who silences the mod should not have
        /// to choose between quiet and knowing what happened. Build the
        /// screen and you can turn everything else off.
        /// </summary>
        NoticeBoard = 4,

        /// <summary>
        /// [hope sign] - a shopfront, drawn from what the grid is actually
        /// selling.
        ///
        /// Draws itself rather than running a command, like the settings
        /// and notice faces, and for a third reason of its own: there is no
        /// read-only command that prints somebody's shop from a stranger's
        /// point of view, and the panel is not asking on the owner's behalf
        /// - it is telling everybody else.
        /// </summary>
        Sign = 5
    }

    /// <summary>
    /// One of this mod's panels, as core is allowed to see it. No block
    /// reference: the director gets an id, a name and an owner, and asks
    /// GameBridge to draw.
    ///
    /// The OWNER is here because a readout runs a command as somebody, and
    /// that somebody is whoever owns the block. It is the one field that
    /// makes this different from every other panel the mod writes to.
    /// </summary>
    public struct PanelBlock
    {
        public long EntityId;
        public string Name;
        public PanelKind Kind;
        public long OwnerIdentityId;
        public long GridEntityId;
    }

    /// <summary>One line of self-test output.</summary>
    public struct ProbeResult
    {
        public string Name;
        public bool Passed;
        public string Detail;

        public ProbeResult(string name, bool passed, string detail)
        {
            Name = name; Passed = passed; Detail = detail;
        }

        public override string ToString()
        {
            return string.Format("[{0}] {1}{2}",
                Passed ? "OK  " : "FAIL",
                Name,
                string.IsNullOrEmpty(Detail) ? "" : " - " + Detail);
        }
    }

    /// <summary>
    /// A walking person, as core is allowed to see one. No IMyCharacter
    /// leaks out, same as everything else here.
    /// </summary>
    public struct CharacterInfo
    {
        public long EntityId;
        public Vector3D Position;
        public string Name;
        public bool IsDead;
        public bool IsBot;
        public bool IsPlayer;

        /// <summary>
        /// This mod spawned this character - the receipt, not an
        /// inference. See GameBridge.IsModSpawnedCharacter.
        /// </summary>
        public bool IsOurs;

        /// <summary>
        /// A live crew member: present, breathing, and ours - or at least
        /// not a player.
        ///
        /// WHY THE RECEIPT OVERRIDES IsPlayer, and it is the whole of a
        /// reported bug. MyCharacter.IsPlayer is
        /// !MyPlayerCollection.IdentityIsNpc(identity), and an identity is
        /// only in that set if it was created with addToNpcs true.
        /// MySpaceRespawnComponent.CreateNewIdentity passes FALSE - read
        /// from the game's own IL - and that is the path every bot from
        /// MyVisualScriptLogicProvider.SpawnBot takes. So a crew member
        /// this mod spawned reads back as IsPlayer TRUE and IsBot FALSE.
        ///
        /// Without the receipt this property called every one of them dead
        /// or gone, the director hired a replacement every 30 seconds, and
        /// a world filled up with engineers. A subscriber counted them.
        /// </summary>
        public bool IsLiveStaff
        {
            get { return EntityId != 0 && !IsDead && (IsOurs || !IsPlayer); }
        }
    }

    /// <summary>
    /// What kind of block is holding a grid's orders, in the order this mod
    /// prefers to find them. Higher is better.
    /// </summary>
    public enum AnchorKind
    {
        /// <summary>Nothing on the grid can hold text.</summary>
        None = 0,

        /// <summary>
        /// Any terminal block - a battery, a cargo container, a gyro. Every
        /// terminal block has CustomData, so this is the floor. It is chosen
        /// only when the grid has no seat and no remote control at all,
        /// which in practice means a station or a drone.
        /// </summary>
        Terminal = 1,

        /// <summary>
        /// A cockpit, flight seat or control station. The natural choice for
        /// anything that moves: a grid built to be driven has one, and it is
        /// where a human would look for a ship's identity.
        /// </summary>
        ShipController = 2,

        /// <summary>
        /// A remote control. Best of all, because it is also the only block
        /// that can be handed a real course later - see SetCourse.
        /// </summary>
        RemoteControl = 3
    }

    /// <summary>
    /// The block on a grid this mod writes its orders onto.
    ///
    /// Space Engineers has no way to change a block's type at runtime, so
    /// nothing here CONVERTS a seat into an AI block. What it does is pick
    /// the best block already present and use its CustomData as the place
    /// the grid remembers what it is - which is the part that was actually
    /// missing. Motion never needed a controller block and still does not.
    /// </summary>
    public struct ControlAnchor
    {
        public bool Found;
        public long GridEntityId;
        public long BlockEntityId;
        public AnchorKind Kind;

        /// <summary>The block's terminal name, for logs and chat.</summary>
        public string BlockName;

        /// <summary>Its CustomData as found, foreign content and all.</summary>
        public string CustomData;

        /// <summary>Why no anchor, when Found is false.</summary>
        public string FailureReason;

        public static ControlAnchor Missing(long gridId, string reason)
        {
            return new ControlAnchor
            {
                Found = false,
                GridEntityId = gridId,
                Kind = AnchorKind.None,
                BlockName = "",
                CustomData = "",
                FailureReason = reason
            };
        }
    }

    /// <summary>How a cargo run was pointed at its destination, if at all.</summary>
    public enum CourseResult
    {
        /// <summary>Nothing on the grid could be given a course.</summary>
        None = 0,

        /// <summary>A remote control is steering it: it will avoid obstacles and stop.</summary>
        Autopilot = 1,

        /// <summary>
        /// No autopilot, so its velocity was aimed at the destination. It
        /// travels in a straight line and does not stop on arrival - which
        /// is how the game flies its own cargo ships.
        /// </summary>
        Aimed = 2
    }

    // ==================================================================
    //  SpawnDiary - why nothing is happening.
    //
    //  PURE, and the single highest-value thing in this file for anyone
    //  who is not the author.
    //
    //  WHY IT EXISTS. Across every encounter mod on the Workshop, the
    //  defining failure is not a crash. It is a player who installs the
    //  mod, plays for an hour, sees nothing, and unsubscribes. Read the
    //  comment threads and the same sentence appears on every one of
    //  them: "I installed it and nothing happened." One player spent a
    //  week on it; the cause was a sync-distance setting. Another spent
    //  two weeks and kept adding MORE encounter mods, hoping one would
    //  work.
    //
    //  None of those players could have known, because a mod that is
    //  waiting and a mod that is broken look exactly the same from
    //  inside the game. This makes them different. Every spawn attempt
    //  is counted, every refusal is counted WITH ITS REASON, and
    //  /hope diag prints the lot.
    //
    //  The counters are deliberately cheap - a handful of ints and a
    //  small dictionary. A diagnostic that costs measurable performance
    //  is a diagnostic that gets switched off, and then it is not a
    //  diagnostic.
    // ==================================================================
    public class SpawnDiary
    {
        /// <summary>How many distinct refusal reasons to keep. Enough to
        /// show a pattern; capped so a reason built from a grid name
        /// cannot grow the dictionary without bound.</summary>
        public const int MaxReasons = 24;

        /// <summary>How many worked examples to keep for the log.</summary>
        public const int MaxExamples = 8;

        private readonly Dictionary<string, int> _refusals = new Dictionary<string, int>();
        private readonly List<string> _examples = new List<string>();
        private int _attempts;
        private int _spawned;
        private double _lastAttempt = -1.0;
        private double _lastSpawn = -1.0;

        public int Attempts { get { return _attempts; } }
        public int Spawned { get { return _spawned; } }
        public int Refused { get { return _attempts - _spawned; } }
        public double LastAttemptAt { get { return _lastAttempt; } }
        public double LastSpawnAt { get { return _lastSpawn; } }

        public void Attempted(double now)
        {
            _attempts++;
            _lastAttempt = now;
        }

        public void Succeeded(double now, string rule)
        {
            _spawned++;
            _lastSpawn = now;
            Remember("spawned " + (rule ?? "?"));
        }

        /// <summary>Record a refusal and why. The reason is the whole
        /// point - "0 spawned" tells a player nothing they did not
        /// already know from looking out of the window.</summary>
        public void Refuse(string reason, string rule)
        {
            string key = string.IsNullOrEmpty(reason) ? "unstated" : reason;
            int had;
            if (_refusals.TryGetValue(key, out had)) _refusals[key] = had + 1;
            else if (_refusals.Count < MaxReasons) _refusals[key] = 1;
            else
            {
                // The dictionary is full. Do not silently drop the reason -
                // that would make a NEW failure invisible behind old ones,
                // which is the exact failure mode this class exists to end.
                int other;
                if (_refusals.TryGetValue("other", out other)) _refusals["other"] = other + 1;
                else _refusals["other"] = 1;
            }
            Remember("refused " + (rule ?? "?") + ": " + key);
        }

        private void Remember(string line)
        {
            _examples.Add(line);
            while (_examples.Count > MaxExamples) _examples.RemoveAt(0);
        }

        public IEnumerable<string> Examples { get { return _examples; } }

        /// <summary>Refusal reasons, commonest first. A list rather than
        /// the raw dictionary so callers cannot mutate the counts.</summary>
        public List<KeyValuePair<string, int>> Reasons()
        {
            var list = new List<KeyValuePair<string, int>>(_refusals);
            list.Sort(delegate (KeyValuePair<string, int> a, KeyValuePair<string, int> b)
            {
                int byCount = b.Value.CompareTo(a.Value);
                return byCount != 0 ? byCount : string.CompareOrdinal(a.Key, b.Key);
            });
            return list;
        }

        /// <summary>One line a player can act on, in plain words.
        ///
        /// Says "nothing has been tried yet" rather than "0 spawns",
        /// because those mean completely different things and only one of
        /// them is a problem.</summary>
        public string Verdict(double now, double quietSeconds)
        {
            if (_attempts == 0)
                return "no spawn has been attempted yet - the mod is loaded and waiting";

            if (_spawned == 0)
            {
                var top = Reasons();
                if (top.Count > 0)
                    return _attempts + " attempts, none spawned - commonest reason: " + top[0].Key;
                return _attempts + " attempts, none spawned, and no reason was recorded";
            }

            if (_lastSpawn >= 0.0 && (now - _lastSpawn) > quietSeconds)
                return "nothing has spawned for " +
                       ((int)((now - _lastSpawn) / 60.0)) + " minutes - see the reasons below";

            return _spawned + " spawned from " + _attempts + " attempts";
        }

        public void Forget()
        {
            _refusals.Clear();
            _examples.Clear();
            _attempts = 0;
            _spawned = 0;
            _lastAttempt = -1.0;
            _lastSpawn = -1.0;
        }
    }

    /// <summary>How much this mod is allowed to say on screen.</summary>
    public enum NoticeLevel
    {
        /// <summary>Nothing at all. The mod still works; it just stops
        /// talking.</summary>
        Off = 0,
        /// <summary>Only things a player would want interrupting them:
        /// being hunted, a contract settled, an invitation, a warning.
        /// The default.</summary>
        Important = 1,
        /// <summary>Everything, including every reputation tick. What the
        /// mod used to do unconditionally.</summary>
        All = 2
    }

    /// <summary>Whether a given message earns an interruption.</summary>
    public enum Notice
    {
        /// <summary>Small, frequent, and safely missed - a reputation
        /// nudge, a price note. Shown only at NoticeLevel.All.</summary>
        Chatter = 0,
        /// <summary>Something the player would be annoyed to have missed.
        /// Shown unless notices are Off entirely.</summary>
        Important = 1
    }

    // ==================================================================
    //  Notices - the volume knob, and the reason one was needed.
    //
    //  PURE.
    //
    //  Subscribers reported constant popups. The cause was not one noisy
    //  message, it was two multipliers nobody had multiplied out:
    //
    //    ApplyLawfulReputation loops over every lawful faction tag and
    //    calls ApplyReputation for each, and ApplyReputation notified
    //    unconditionally. There are three lawful tags, so ONE act of
    //    fencing produced THREE popups saying almost the same thing.
    //
    //    Theft is recorded per ITEM TYPE. Emptying a container holding
    //    six kinds of component produced six theft notices - and if the
    //    victim was lawful, each of those could fan out again.
    //
    //  So the worst case was six times three. That is not a setting
    //  somebody forgot to expose; it is a fan-out that should never have
    //  reached the screen in the first place.
    //
    //  Both are fixed at the source. This type is the second half: a
    //  volume control, because there was NO WAY WHATSOEVER to turn the
    //  mod's notifications down. VerboseLogging only ever touched the log
    //  file. A player being talked at with no mute button has one lever
    //  left, and it is the unsubscribe button.
    // ==================================================================
    public static class Notices
    {
        /// <summary>Should this message be shown?</summary>
        public static bool Allows(NoticeLevel level, bool playerMuted, Notice importance)
        {
            if (playerMuted) return false;
            if (level == NoticeLevel.Off) return false;
            if (level == NoticeLevel.All) return true;
            return importance == Notice.Important;
        }

        /// <summary>
        /// Read a level from a config string or a chat argument.
        ///
        /// Returns false on anything it does not recognise rather than
        /// picking one, so a typo tells the player instead of quietly
        /// silencing their game - which would look exactly like the mod
        /// having broken.
        /// </summary>
        public static bool TryParse(string text, out NoticeLevel level)
        {
            level = NoticeLevel.Important;
            if (string.IsNullOrEmpty(text)) return false;

            switch (text.Trim().ToLowerInvariant())
            {
                case "off":
                case "none":
                case "silent":
                    level = NoticeLevel.Off;
                    return true;
                case "important":
                case "some":
                case "normal":
                    level = NoticeLevel.Important;
                    return true;
                case "all":
                case "everything":
                case "verbose":
                    level = NoticeLevel.All;
                    return true;
            }
            return false;
        }

        public static string Name(NoticeLevel level)
        {
            if (level == NoticeLevel.Off) return "off";
            if (level == NoticeLevel.All) return "all";
            return "important";
        }

        /// <summary>The names a player may type. Derived so the command's
        /// usage line, the manual and the parser cannot drift apart.</summary>
        /// <summary>
        /// What "/hope quiet [arg]" should DO, given only the argument.
        /// True = go quiet, false = turn notifications back on, null = the
        /// argument was not understood.
        ///
        /// IT CANNOT SEE THE CURRENT STATE, AND THAT IS THE DESIGN. This
        /// used to be a toggle computed from whether the player was already
        /// muted, so asking for quiet twice turned the noise back on - and
        /// somebody being spammed asks twice, because they are not sure the
        /// first one worked. A function with no access to the current state
        /// is a function that cannot toggle.
        /// </summary>
        public static bool? QuietIntent(string[] args)
        {
            if (args == null || args.Length == 0) return true;

            string a = (args[0] ?? "").Trim();
            if (a.Equals("off", StringComparison.OrdinalIgnoreCase)) return false;
            if (a.Equals("on", StringComparison.OrdinalIgnoreCase)) return true;
            return null;
        }

        public static string[] Names()
        {
            return new[] { "off", "important", "all" };
        }
    }

    // ==================================================================
    //  Siting - keeping out of everybody else's way.
    //
    //  Three systems put stations in the same sky. Vanilla economy places
    //  faction stations and keeps them Station_Distance_MinimalFromOtherStation
    //  apart - 10 km in the shipped SessionComponents_Economy.sbc.
    //  ProceduralSystems has been updated to work with those spawns. And
    //  this mod seeds stations of its own with no idea where either of the
    //  other two put theirs.
    //
    //  The fix is a REFUSAL, not a takeover. We do not move anybody, we do
    //  not claim a region, we do not ask the other mods for anything. We
    //  read where the game says stations already are and decline to build
    //  on top of them. That works whether or not ProceduralSystems is
    //  installed, because the thing being consulted is the game.
    //
    //  Pure so the rule can be held still in a harness: the director does
    //  the asking, this decides.
    // ==================================================================
    public static class Siting
    {
        /// <summary>
        /// The distance to keep, when the game will not say.
        ///
        /// Only used if the economy definition cannot be read at all -
        /// economy switched off, or a world old enough to predate it. The
        /// real number comes from the definition, because a hardcoded copy
        /// of somebody else's constant is a copy that goes stale.
        /// </summary>
        public const double FallbackMinimumMetres = 10000.0;

        /// <summary>
        /// How much deeper than its own footings a hull may end up before
        /// the settle lifts it. One metre: below that the terrain samples
        /// themselves are not worth arguing with.
        /// </summary>
        public const double SlopeBurialTolerance = 1.0;

        /// <summary>
        /// A hull with authored footings goes ORIGIN-ON-THE-SURFACE, which
        /// is what the game itself does. On flat ground that leaves the
        /// lowest block exactly `wantClearance - foundationDepth` above the
        /// terrain, and that is correct - the footings are meant to be
        /// buried.
        ///
        /// On a SLOPE it is not, and this is measured, not supposed:
        /// in game on 2026-10-19, P18_FrozenShuttle (37.5m long, 3.8m below
        /// its origin) was settled onto a site the slope gate had passed at
        /// about 14 degrees, and its deepest corner finished 8.6m down -
        /// 5.3m deeper than its footings account for. The slope gate was not
        /// at fault and tightening it would empty a planet: burial depth is
        /// slope TIMES hull length, so any legal slope buries a long enough
        /// hull.
        ///
        /// So measure the result and correct the shortfall. Returns the
        /// EXTRA lift in metres, 0 when none is needed.
        ///
        /// The target is the flat-ground depth, NOT zero. Lifting until the
        /// lowest corner clears the ground is the old bug that put a
        /// regional headquarters ten metres in the air with its footings on
        /// show; this leaves footings buried exactly as deep as their author
        /// built them.
        /// </summary>
        public static double SlopeLift(double wantClearance, double foundationDepth,
                                       double lowestClearanceAfterMove)
        {
            // No footings, nothing to reason about - that hull is settled on
            // its lowest point already and the caller took the other branch.
            if (foundationDepth <= 0.0) return 0.0;

            double flatGroundDepth = wantClearance - foundationDepth;
            double shortfall = flatGroundDepth - lowestClearanceAfterMove;

            return shortfall > SlopeBurialTolerance ? shortfall : 0.0;
        }


        /// <summary>
        /// Is this candidate site far enough from everything already
        /// standing? Returns the offending distance in metres when not, so
        /// the log can say WHY rather than just no.
        /// </summary>
        public static bool IsClear(Vector3D candidate, List<Vector3D> existing,
                                   double minimumMetres, out double nearest)
        {
            nearest = double.MaxValue;
            if (existing == null || existing.Count == 0) return true;
            if (minimumMetres <= 0.0) return true;

            double minSq = minimumMetres * minimumMetres;
            bool clear = true;

            for (int i = 0; i < existing.Count; i++)
            {
                double d2 = Vector3D.DistanceSquared(candidate, existing[i]);
                if (d2 < nearest * nearest || nearest == double.MaxValue)
                {
                    double d = Math.Sqrt(d2);
                    if (d < nearest) nearest = d;
                }
                if (d2 < minSq) clear = false;
            }

            if (nearest == double.MaxValue) nearest = 0.0;
            return clear;
        }

        /// <summary>
        /// The distance to actually use: the game's number when we have
        /// it, ours when we do not. Never zero and never negative, because
        /// either would silently switch the whole check off.
        /// </summary>
        public static double MinimumFor(double fromEconomyDefinition)
        {
            if (fromEconomyDefinition > 0.0) return fromEconomyDefinition;
            return FallbackMinimumMetres;
        }
    }

    // ==================================================================
    //  Humans - who this mod is allowed to talk to.
    //
    //  A log line found this, after four wrong theories:
    //
    //      WaterMod: Loaded Character Config 'AnimalBot/Space_Wolf'
    //      ...
    //      Greeted 'Wolf' - pointed them at /hope manual
    //      Greeted 'Wolf' - pointed them at /hope manual
    //      Greeted 'Wolf' - pointed them at /hope manual
    //
    //  THE MOD WAS GREETING WOLVES. Twice each, plus four reputation
    //  writes, every time one spawned.
    //
    //  The bot test was SteamUserId == 0, and animal bots do not have
    //  zero: bot frameworks hand an NPC identity the HOST'S Steam id so
    //  it can own a grid. So the wolf passed as a person, got a fresh
    //  identity on each spawn, and never matched the greeted list.
    //
    //  That alone would be embarrassing. What made it a bug nobody could
    //  escape is where the message went. Tell() gates on whether THAT
    //  IDENTITY is muted - the wolf's - so the player's mute was never
    //  consulted. Then NotifyPlayer resolved the wolf's Steam id, which
    //  is the human's, and delivered the line to them as CHAT.
    //
    //  Unmutable chat spam, in single player, tracking wolf spawns. That
    //  is the whole complaint, and /hope quiet could never have touched
    //  it, because the messages were never addressed to the person
    //  reading them.
    //
    //  THE RULE: an identity is a person only if its Steam id ROUND
    //  TRIPS - resolve identity to Steam id, resolve that Steam id back
    //  to an identity, and require the same one. A wolf carrying the
    //  host's id resolves back to the host, not to itself, and is
    //  refused. This is a property of identity itself, so it fixes the
    //  class rather than the wolf.
    // ==================================================================
    public static class Humans
    {
        /// <summary>
        /// Is this identity a real person?
        ///
        /// identityForThatSteamId is who the GAME says owns that Steam
        /// id. For a human it is themselves. For an NPC wearing a
        /// human's id it is the human - which is exactly the case that
        /// used to deliver a wolf's mail to a player.
        /// </summary>
        public static bool IsReal(long identityId, ulong steamId,
                                  long identityForThatSteamId, bool engineSaysBot,
                                  bool hasNetworkClient, bool spawnedByThisMod)
        {
            if (identityId == 0L) return false;

            // WE MADE IT. No inference beats a receipt.
            //
            // MyVisualScriptLogicProvider.SpawnBot returns what its inner
            // MyPlayerCollection.RequestNewPlayer returns, and the game's
            // own IL ends that method with:
            //
            //     MyPlayer::get_Character()
            //     MyEntity::get_EntityId()
            //     stsfld m_lastCreatedCharacter
            //
            // - the CHARACTER ENTITY ID. So every id this mod already
            // stores in PersonnelIds is an exact handle on a character it
            // created itself. Checked against the assemblies rather than
            // assumed, because assuming is how this bug survived a day.
            if (spawnedByThisMod) return false;

            // ASK THE ENGINE FIRST. IMyPlayer.IsBot is Keen's own answer
            // and it is authoritative. This mod spent its whole life
            // hand-rolling "SteamUserId == 0" instead of reading it, which
            // is why a wolf carrying the host's id read as a person - the
            // engine knew perfectly well it was a bot and was never asked.
            if (engineSaysBot) return false;

            // NOBODY CONNECTED FROM ANYWHERE. IMyPlayer.Client is null for
            // a character the game made rather than a person who joined,
            // and VRage.Game.ModAPI is whitelisted for mods - checked
            // against the game's own IL, not assumed:
            //
            //   AllowNamespaceOfTypes(MyWhitelistTarget.ModApi,
            //                         ... VRage.Game.ModAPI.IMyCubeBlock ...)
            //
            // The danger of this test is the opposite of the bug it fixes:
            // if a host's own client ever read as null the mod would go
            // SILENT for the one person who owns the world. The
            // players.identity self-test probe checks the local player has
            // a client for exactly that reason.
            if (!hasNetworkClient) return false;

            // The classic zero-id bot. Cheap, and still true.
            if (steamId == 0UL) return false;

            // The round trip, kept as a second line rather than the only
            // one: an identity whose Steam id belongs to somebody else is
            // not that somebody, whatever any flag says.
            return identityForThatSteamId == identityId;
        }
    }

    // ==================================================================
    //  Welcome - who has already been said hello to.
    //
    //  A subscriber's log, 90 greetings in twenty minutes:
    //
    //      Greeted 'Fenn Serrano'   x30
    //      Greeted 'Elsa Castellan' x30
    //      Greeted 'Gita Solis'     x30
    //
    //  Those are not players. THOSE ARE OUR OWN CREW. Personnel.cs
    //  generates "Fenn" and "Serrano" and the mod spawns them, and then
    //  the greeting loop welcomed them to the mod - 180 chat lines and
    //  360 reputation writes, addressed to three NPCs this mod created.
    //
    //  The guard was GreetedIdentities.Contains(identity), and it was
    //  doing its job perfectly: every restaff makes a NEW identity for
    //  the same crew member, so the list never matched and the greeting
    //  fired again. An identity list cannot catch a recycled person.
    //
    //  So the name counts too. A greeting is a once-per-person event and
    //  a person is a name as much as an id. Two people on one server
    //  with the same display name would cost one of them a welcome
    //  message; ninety welcomes cost everybody the chat window.
    // ==================================================================
    public static class Welcome
    {
        /// <summary>
        /// Has this person been welcomed already, by id OR by name?
        ///
        /// Names are compared case-insensitively and trimmed, because a
        /// generated crew name comes back byte-identical while an
        /// identity does not.
        /// </summary>
        public static bool AlreadySaid(List<long> ids, List<string> names,
                                       long identityId, string name)
        {
            if (ids != null && ids.Contains(identityId)) return true;
            if (names == null || string.IsNullOrEmpty(name)) return false;

            string want = name.Trim();
            for (int i = 0; i < names.Count; i++)
            {
                if (names[i] == null) continue;
                if (string.Equals(names[i].Trim(), want,
                                  StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>Record both, so neither route greets them again.</summary>
        public static void Remember(List<long> ids, List<string> names,
                                    long identityId, string name)
        {
            if (ids != null && !ids.Contains(identityId)) ids.Add(identityId);
            if (names == null || string.IsNullOrEmpty(name)) return;

            string want = name.Trim();
            for (int i = 0; i < names.Count; i++)
                if (names[i] != null &&
                    string.Equals(names[i].Trim(), want,
                                  StringComparison.OrdinalIgnoreCase)) return;
            names.Add(want);
        }
    }

    // ==================================================================
    //  NoticeLog - what the mod said, on a screen you chose to build.
    //
    //  Four theories in, the honest problem was not any one of them: we
    //  had NO WAY TO SEE WHAT THE MOD SAID TO SOMEBODY. Every report was
    //  "it is spamming me", every answer was a guess at a call site, and
    //  three of those guesses were wrong.
    //
    //  So the mod keeps its own record. Every notice is written here
    //  BEFORE the mute is consulted - which is the whole design, and the
    //  reason it fixes the complaint rather than hiding it:
    //
    //    - Silence everything, and you still lose nothing. It is on the
    //      screen when you want it.
    //    - Do not build the screen, and there is no screen. The record
    //      costs one small list per player and touches nobody who did
    //      not ask.
    //    - And when somebody says "it is still talking to me", they can
    //      read out what it said, with the subject beside it. That turns
    //      a complaint into a bug report.
    //
    //  Deliberately NOT saved to world state. This is the last few
    //  minutes of talking, not history; persisting it would grow the
    //  save file for something nobody reads twice.
    // ==================================================================
    public class NoticeEntry
    {
        public double At;
        public Talk Subject;
        public string Text;
        /// <summary>Was it actually shown, or did the gate stop it?
        /// Shown on the panel, because "the mod never told me" and "the
        /// mod told me and I missed it" are different bugs.</summary>
        public bool Delivered;
    }

    /// <summary>What to do with one notice: keep it, show it, or both.
    /// A tiny type, but it is the one that carries the feature.</summary>
    public struct TellPlan
    {
        public bool Record;
        public bool Show;
    }

    public static class NoticeLog
    {
        /// <summary>
        /// THE ORDERING RULE, on the pure side so a harness can hold it.
        ///
        /// A silenced notice is STILL RECORDED. That is not an
        /// implementation detail, it is the entire promise of the [hope
        /// log] screen: silence everything and lose nothing. Record only
        /// what was shown and the screen merely agrees with the mute,
        /// which makes it worthless to the one person it is for.
        ///
        /// This lives here rather than as two lines in the director
        /// because those two lines were swapped as an experiment and NO
        /// TEST NOTICED. A rule nothing can catch you breaking is a rule
        /// you will break.
        /// </summary>
        public static TellPlan Plan(bool allowed)
        {
            return new TellPlan { Record = true, Show = allowed };
        }

        /// <summary>How many lines one player's record keeps. A screen
        /// holds fewer than this; the extra is so a player who looks
        /// after a busy minute still sees the start of it.</summary>
        public const int Capacity = 40;

        /// <summary>Add one, dropping the oldest past Capacity.</summary>
        public static void Add(List<NoticeEntry> log, double at, Talk subject,
                               string text, bool delivered)
        {
            if (log == null || string.IsNullOrEmpty(text)) return;

            log.Add(new NoticeEntry
            {
                At = at,
                Subject = subject,
                Text = text,
                Delivered = delivered
            });

            while (log.Count > Capacity) log.RemoveAt(0);
        }

        /// <summary>
        /// The face of a [hope log] panel: newest first, because the
        /// thing you want is the thing that just happened.
        /// </summary>
        public static string Render(List<NoticeEntry> log, double now, int lines)
        {
            var sb = new StringBuilder();
            sb.Append("WHAT THIS MOD SAID\n");

            if (log == null || log.Count == 0)
            {
                sb.Append("\nNothing yet.\n\n");
                sb.Append("Everything this mod would tell you is\n");
                sb.Append("recorded here, whether or not it was\n");
                sb.Append("shown. Safe to silence the mod entirely.");
                return sb.ToString();
            }

            int shown = 0;
            for (int i = log.Count - 1; i >= 0 && shown < lines; i--, shown++)
            {
                var e = log[i];
                if (e == null) continue;

                sb.Append('\n');
                sb.Append(Ago(now - e.At)).Append("  ");
                sb.Append(Talkback.NameOf(e.Subject));
                if (!e.Delivered) sb.Append(" (silenced)");
                sb.Append('\n');
                sb.Append(e.Text).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>How long ago, short enough to sit in a column.</summary>
        public static string Ago(double seconds)
        {
            if (seconds < 0.0) seconds = 0.0;
            if (seconds < 60.0) return ((int)seconds) + "s";
            if (seconds < 3600.0) return ((int)(seconds / 60.0)) + "m";
            return ((int)(seconds / 3600.0)) + "h";
        }

        /// <summary>
        /// The same record as a chat answer, for /hope quiet status.
        /// Short: a chat window is not a screen.
        /// </summary>
        public static string Recent(List<NoticeEntry> log, double now, int count)
        {
            if (log == null || log.Count == 0) return "Nothing said to you yet.";

            var sb = new StringBuilder();
            int shown = 0;
            for (int i = log.Count - 1; i >= 0 && shown < count; i--, shown++)
            {
                if (log[i] == null) continue;
                if (shown > 0) sb.Append(" | ");
                sb.Append(Ago(now - log[i].At)).Append(' ');
                sb.Append(Talkback.NameOf(log[i].Subject)).Append(": ");
                sb.Append(log[i].Text);
                if (!log[i].Delivered) sb.Append(" (silenced)");
            }
            return sb.ToString();
        }
    }

    // ==================================================================
    //  ChatPrefix - the near miss that made the mute unreachable.
    //
    //  A subscriber asked "how do i force the mod to shut up? ./hope
    //  quiet only works for roughly 30 sec then it starts spamming the
    //  chat again". The answer was in the question, and it took two
    //  wrong theories to see it: he typed ./hope quiet. With a dot.
    //
    //  The hook was messageText.StartsWith("/hope"). A leading dot is
    //  not a slash, so:
    //
    //    1. His mute never ran. Not once. Not for thirty seconds.
    //    2. sendToOthers stayed true, so the command he typed to make
    //       the mod stop talking WAS BROADCAST TO PUBLIC CHAT. He was
    //       adding to the noise he was trying to stop.
    //    3. Nothing told him. No error, no reply, no hint. The one
    //       command a person reaches for when they are already annoyed
    //       failed in total silence.
    //
    //  "Roughly 30 seconds" was never an effect of his command. It was
    //  the gap to the next notification. The command did nothing at all,
    //  and the thing he actually needed - being told it did nothing -
    //  was the part the mod could not do.
    //
    //  So the prefix tolerates a near miss. This costs nothing: the
    //  patterns accepted below are ones no ordinary sentence produces,
    //  and a bare "hope" is deliberately NOT one of them, because
    //  "hope you are ok" is a thing people say to each other and eating
    //  it would be a worse bug than the one being fixed.
    // ==================================================================
    public static class ChatPrefix
    {
        /// <summary>
        /// Does this look like somebody trying to reach the mod, and if
        /// so what did they mean to type?
        ///
        /// Returns the message rewritten to begin with the real prefix,
        /// so everything downstream can go on assuming it is exact.
        /// </summary>
        public static bool Matches(string message, string prefix, out string normalised)
        {
            normalised = null;
            if (string.IsNullOrEmpty(message) || string.IsNullOrEmpty(prefix))
                return false;

            // Leading whitespace is a near miss too - a space before a
            // slash is one fumbled keystroke, and it failed just as hard.
            string t = message.TrimStart();
            if (t.Length == 0) return false;

            // The exact thing. Overwhelmingly the common case, so it is
            // answered first and cheapest.
            if (t.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                normalised = t;
                return true;
            }

            // A junk character in front of the slash: ./hope, !/hope,
            // \/hope, //hope. Somebody reaching for a chat prefix from
            // another game, or a slash they hit twice.
            char c = t[0];
            if (c == '.' || c == '!' || c == '\\' || c == '/' || c == ',')
            {
                string rest = t.Substring(1).TrimStart();
                if (rest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    normalised = rest;
                    return true;
                }

                // .hope quiet - the slash missing entirely. Only after a
                // punctuation mark, and only when the word ENDS there:
                // ".hopeless" is not an attempt to reach this mod.
                string bare = prefix.StartsWith("/") ? prefix.Substring(1) : prefix;
                if (bare.Length > 0 &&
                    rest.StartsWith(bare, StringComparison.OrdinalIgnoreCase) &&
                    EndsWord(rest, bare.Length))
                {
                    normalised = prefix + rest.Substring(bare.Length);
                    return true;
                }
            }

            return false;
        }

        /// <summary>Is the word over at this index - end of string, or a
        /// space? Anything else means it was a longer word that merely
        /// started the same way.</summary>
        private static bool EndsWord(string text, int index)
        {
            if (index >= text.Length) return true;
            char c = text[index];
            return c == ' ' || c == '\t';
        }

        /// <summary>
        /// Was this an exact hit, or did we have to correct it?
        ///
        /// Worth knowing, because a player whose command only worked
        /// because the mod guessed should be TOLD the real spelling
        /// once, rather than left to keep guessing on a server where
        /// some other mod may not be as forgiving.
        /// </summary>
        public static bool WasCorrected(string message, string prefix)
        {
            if (string.IsNullOrEmpty(message)) return false;
            return !message.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ==================================================================
    //  Talk - what the mod is allowed to bring up, by subject.
    //
    //  The volume knob above has one flaw, and a subscriber found it: it
    //  is a knob, not a mixer. The only choices were EVERYTHING, THE
    //  IMPORTANT THINGS, or NOTHING AT ALL, and "the important things"
    //  is this mod's opinion, not the player's. Somebody running a fleet
    //  hears about every ship every time one arrives, expires, is
    //  boarded or is recalled; all of that is genuinely important and
    //  none of it is what they wanted to be told while flying.
    //
    //  Their only lever was to switch the mod mute. A player whose only
    //  way to stop one subject is to stop all of them will stop all of
    //  them, and then the one message that mattered does not arrive
    //  either.
    //
    //  So: a switch per subject. Six of them, and SIX IS THE NUMBER OF
    //  SUBJECTS THE MOD ACTUALLY TALKS ABOUT - not a round number picked
    //  first and padded out. An "economy" switch was drafted here and
    //  cut, because nothing in the build sends an economy notification,
    //  and a switch for silence that is already silent is a promise the
    //  build does not keep. This page has been pulled once for that.
    // ==================================================================
    public enum Talk
    {
        /// <summary>The one-time hello, and the currency pointer with it.
        /// Fires once per identity, ever.</summary>
        Welcome = 0,
        /// <summary>Ships under your command: arrived, expired, boarded,
        /// recalled, destroyed, hold fire lifted. The loudest subject by
        /// a distance, and the one nobody could switch off alone.</summary>
        Fleet = 1,
        /// <summary>Delivery progress and the payout at the end.</summary>
        Contracts = 2,
        /// <summary>Standing moving up or down with a faction.</summary>
        Reputation = 3,
        /// <summary>Somebody has been sent after you.</summary>
        Law = 4,
        /// <summary>An invitation to join.</summary>
        Factions = 5
    }

    /// <summary>
    /// The per-subject switches: parsing, the stored mask, and the
    /// readout. Pure on purpose - the gate that uses it lives in the
    /// director, but the RULES live here where a harness can hold them
    /// still.
    /// </summary>
    public static class Talkback
    {
        /// <summary>Every subject, in the order a player meets them.</summary>
        public static Talk[] All()
        {
            return new[] { Talk.Welcome, Talk.Fleet, Talk.Contracts,
                           Talk.Reputation, Talk.Law, Talk.Factions };
        }

        /// <summary>The word a player types for each subject.</summary>
        public static string NameOf(Talk kind)
        {
            switch (kind)
            {
                case Talk.Welcome:    return "welcome";
                case Talk.Fleet:      return "fleet";
                case Talk.Contracts:  return "contracts";
                case Talk.Reputation: return "reputation";
                case Talk.Law:        return "law";
                case Talk.Factions:   return "factions";
            }
            return "";
        }

        /// <summary>One line saying what this subject covers, for the
        /// readout and for the panel. Read out of here rather than
        /// written down twice.</summary>
        public static string DescriptionOf(Talk kind)
        {
            switch (kind)
            {
                case Talk.Welcome:
                    return "the hello when you first join";
                case Talk.Fleet:
                    return "ships you command arriving, ending or being boarded";
                case Talk.Contracts:
                    return "delivery progress and what a contract paid";
                case Talk.Reputation:
                    return "standing moving with a faction";
                case Talk.Law:
                    return "being hunted, and who wants you";
                case Talk.Factions:
                    return "invitations to join";
            }
            return "";
        }

        /// <summary>
        /// Read a subject from what somebody typed.
        ///
        /// Refuses anything it does not know rather than picking the
        /// nearest, for the same reason TryParse above refuses: guessing
        /// wrong here silences a subject the player still wanted, and
        /// they would have no way to tell that is what happened.
        /// </summary>
        public static bool TryParse(string text, out Talk kind)
        {
            kind = Talk.Welcome;
            if (string.IsNullOrEmpty(text)) return false;

            string t = text.Trim().ToLowerInvariant();
            var all = All();
            for (int i = 0; i < all.Length; i++)
            {
                if (t == NameOf(all[i])) { kind = all[i]; return true; }
            }

            // The few words people will reach for that are not the name.
            switch (t)
            {
                case "ships": case "fleets": kind = Talk.Fleet; return true;
                case "contract": case "jobs": kind = Talk.Contracts; return true;
                case "rep": case "standing": kind = Talk.Reputation; return true;
                case "crime": case "bounty": case "hunters": kind = Talk.Law; return true;
                case "faction": case "invites": case "invitations":
                    kind = Talk.Factions; return true;
                case "hello": case "greeting": kind = Talk.Welcome; return true;
            }
            return false;
        }

        /// <summary>The subject names, for help text and the manual.</summary>
        public static string[] Names()
        {
            var all = All();
            var names = new string[all.Length];
            for (int i = 0; i < all.Length; i++) names[i] = NameOf(all[i]);
            return names;
        }

        // ---- the stored mask ------------------------------------------
        //
        // A BIT PER SUBJECT, set meaning SILENCED. Set-means-silenced is
        // deliberate: a mask of zero is a player who has asked for
        // nothing, which is exactly what every existing save and every
        // new player already has. Storing it the other way round would
        // have made an absent record mean TOTAL SILENCE, and every world
        // that upgraded would have gone quiet at once.

        /// <summary>Is this subject switched off in this mask?</summary>
        public static bool IsOff(int mask, Talk kind)
        {
            return (mask & (1 << (int)kind)) != 0;
        }

        /// <summary>The mask with one subject switched off or back on.</summary>
        public static int With(int mask, Talk kind, bool off)
        {
            int bit = 1 << (int)kind;
            return off ? (mask | bit) : (mask & ~bit);
        }

        /// <summary>Every subject off. What /hope quiet amounts to, and
        /// what the panel's restore button has to undo.</summary>
        public static int AllOff()
        {
            int mask = 0;
            var all = All();
            for (int i = 0; i < all.Length; i++) mask = With(mask, all[i], true);
            return mask;
        }

        /// <summary>Is every subject off?</summary>
        public static bool IsEverythingOff(int mask)
        {
            return (mask & AllOff()) == AllOff();
        }

        /// <summary>Is anything at all off?</summary>
        public static bool IsAnythingOff(int mask)
        {
            return (mask & AllOff()) != 0;
        }

        /// <summary>
        /// What a player is currently hearing, in the order of All().
        ///
        /// This exists because "it is still talking to me" is not a
        /// report anybody can act on. One command turns that into a list
        /// of subjects with on or off beside each, which is a report.
        /// </summary>
        public static string Describe(int mask, bool globallyMuted)
        {
            var sb = new StringBuilder();
            if (globallyMuted)
            {
                sb.Append("Everything is off - /hope quiet off brings it back.");
                return sb.ToString();
            }

            var all = All();
            int offCount = 0;
            for (int i = 0; i < all.Length; i++) if (IsOff(mask, all[i])) offCount++;

            if (offCount == 0) sb.Append("You are hearing everything. ");
            else sb.Append(offCount).Append(" of ").Append(all.Length).Append(" subjects are off. ");

            for (int i = 0; i < all.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(NameOf(all[i])).Append(": ");
                sb.Append(IsOff(mask, all[i]) ? "off" : "on");
            }
            return sb.ToString();
        }
    }

    // ==================================================================
    //  ReputationBatch - one line instead of three.
    //
    //  Collects reputation movements that happen together and renders
    //  them as a single sentence. The fan-out that caused the complaint
    //  was three near-identical popups for one action; this is what makes
    //  the fix a summary rather than a suppression, so the player still
    //  learns everything that happened to them.
    // ==================================================================
    public class ReputationBatch
    {
        private readonly List<string> _tags = new List<string>();
        private readonly List<int> _deltas = new List<int>();
        private string _because;

        public int Count { get { return _tags.Count; } }

        public void Add(string tag, int delta, string because)
        {
            if (string.IsNullOrEmpty(tag) || delta == 0) return;

            // Same faction twice in one batch is a sum, not two lines.
            for (int i = 0; i < _tags.Count; i++)
            {
                if (!string.Equals(_tags[i], tag, StringComparison.OrdinalIgnoreCase)) continue;
                _deltas[i] += delta;
                return;
            }
            _tags.Add(tag);
            _deltas.Add(delta);
            if (string.IsNullOrEmpty(_because)) _because = because;
        }

        /// <summary>The single line, or null when there is nothing worth
        /// saying. Null rather than an empty string so a caller cannot
        /// accidentally show a blank popup.</summary>
        public string Render()
        {
            if (_tags.Count == 0) return null;

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < _tags.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(_tags[i]).Append(' ')
                  .Append(_deltas[i].ToString("+#;-#;0", CultureInfo.InvariantCulture));
            }
            if (!string.IsNullOrEmpty(_because)) sb.Append(" (").Append(_because).Append(')');
            return sb.ToString();
        }

        public void Clear()
        {
            _tags.Clear();
            _deltas.Clear();
            _because = null;
        }
    }


    // ==================================================================
    //  MwmTags - what a model file says about itself
    // ==================================================================
    //
    //  WHY THIS IS HERE. Nineteen animation clips shipped that the game
    //  could not open, and every check that existed passed. DocCheck read
    //  the trigger names out of Animation.cs and out of both controllers.
    //  The load probe swept what the keeper can send against what it
    //  declares. Animations.sbc named every clip and every clip was on
    //  disk at a sensible size. All of that was true and none of it opened
    //  a file, so a wrong belief about the .mwm format - that a bone table
    //  and keyframes were enough - survived for the life of the feature.
    //
    //  MyModel.LoadAnimationData indexes the imported tag dictionary six
    //  times with a bare Dictionary[key] and no guard on any of them. The
    //  first one a file lacks throws, the engine logs "Cannot load MWM
    //  track", and the animation track is left with no clip bound. From
    //  inside the mod that is indistinguishable from a clip that played.
    //
    //  So this reads the bytes. It is PURE - it takes a byte array and
    //  answers a question about it - which is what lets the harness run it
    //  over the real shipped files and the game run it at load over the
    //  same files, with one implementation and no second opinion.
    //
    //  THE FORMAT, from VRageRender.Import.MyModelImporter.LoadTagData:
    //
    //      string    first tag name
    //      string[]  its value      (int32 count, then that many strings)
    //      -- only when that value contains "Version:" and the number is
    //         at least 0x104412 does an index follow --
    //      int32     tag count
    //      count x { string name, int32 offset }
    //
    //  A file older than that carries no index and is reported as NOT
    //  READ rather than as passing. Saying "fine" about a file this did
    //  not look at is the whole mistake being corrected.
    // ==================================================================
    public static class MwmTags
    {
        /// <summary>The six MyModel.LoadAnimationData indexes unguarded.</summary>
        public static readonly string[] Required =
        {
            "Animations", "Bones", "BoundingBox",
            "BoundingSphere", "Dummies", "BoneMapping",
        };

        /// <summary>Below this the file has no tag index. Not decoded here.</summary>
        public const int IndexMinVersion = 0x104412;

        private class Walk
        {
            private readonly byte[] _d;
            private int _p;

            public Walk(byte[] d) { _d = d; }

            public byte Byte()
            {
                if (_p >= _d.Length) throw new Exception("ran off the end");
                return _d[_p++];
            }

            public int Int32()
            {
                if (_p + 4 > _d.Length) throw new Exception("ran off the end");
                int v = _d[_p] | (_d[_p + 1] << 8) | (_d[_p + 2] << 16) | (_d[_p + 3] << 24);
                _p += 4;
                return v;
            }

            /// <summary>BinaryWriter's 7-bit encoded length prefix.</summary>
            public int Length()
            {
                int n = 0, shift = 0;
                while (true)
                {
                    byte b = Byte();
                    n |= (b & 0x7F) << shift;
                    if ((b & 0x80) == 0) return n;
                    shift += 7;
                    if (shift > 35) throw new Exception("bad string length prefix");
                }
            }

            public string Str()
            {
                int n = Length();
                if (n < 0 || _p + n > _d.Length)
                    throw new Exception("string length " + n + " runs past the end");
                var chars = new char[n];
                for (int i = 0; i < n; i++) chars[i] = (char)_d[_p + i];
                _p += n;
                return new string(chars);
            }
        }

        /// <summary>
        /// Tag names this file's index declares. Returns false, with no
        /// tags, for a file older than the indexed format.
        /// </summary>
        public static bool Read(byte[] data, List<string> tags, out int version)
        {
            version = 0;
            if (tags == null) throw new ArgumentNullException("tags");
            tags.Clear();
            if (data == null || data.Length == 0) throw new Exception("empty file");

            var w = new Walk(data);
            w.Str();

            int headerCount = w.Int32();
            if (headerCount < 0 || headerCount > 4096)
                throw new Exception("implausible header of " + headerCount + " strings");
            for (int i = 0; i < headerCount; i++)
            {
                string line = w.Str();
                int at = line.IndexOf("Version:", StringComparison.Ordinal);
                if (at >= 0 && version == 0)
                    int.TryParse(line.Substring(at + 8).Trim(), out version);
            }

            if (version < IndexMinVersion) return false;

            int n = w.Int32();
            if (n < 0 || n > 4096)
                throw new Exception("implausible tag count of " + n);
            for (int i = 0; i < n; i++)
            {
                tags.Add(w.Str());
                w.Int32();
            }
            return true;
        }

        /// <summary>
        /// Which required tags this file lacks, in the order the loader asks
        /// for them - so the first entry is where it would actually throw.
        /// Empty means the animation loader can read it.
        /// </summary>
        public static List<string> Missing(byte[] data, out bool decoded)
        {
            var tags = new List<string>();
            int version;
            decoded = Read(data, tags, out version);

            var missing = new List<string>();
            if (!decoded) return missing;

            for (int i = 0; i < Required.Length; i++)
                if (!tags.Contains(Required[i])) missing.Add(Required[i]);
            return missing;
        }

        /// <summary>
        /// Every &lt;AnimationModel&gt; path an Animations.sbc names.
        ///
        /// Read out of the definition file rather than listed here, so a
        /// clip added later is checked without anybody remembering to add
        /// it - which is the failure this whole class exists to prevent.
        /// </summary>
        public static List<string> ModelPaths(string animationsSbc)
        {
            var paths = new List<string>();
            if (string.IsNullOrEmpty(animationsSbc)) return paths;

            const string open = "<AnimationModel>";
            const string close = "</AnimationModel>";
            int at = 0;
            while (true)
            {
                int a = animationsSbc.IndexOf(open, at, StringComparison.OrdinalIgnoreCase);
                if (a < 0) break;
                int b = animationsSbc.IndexOf(close, a, StringComparison.OrdinalIgnoreCase);
                if (b < 0) break;
                string p = animationsSbc.Substring(a + open.Length, b - a - open.Length).Trim();
                if (p.Length > 0 && !paths.Contains(p)) paths.Add(p);
                at = b + close.Length;
            }
            return paths;
        }
    }
}
