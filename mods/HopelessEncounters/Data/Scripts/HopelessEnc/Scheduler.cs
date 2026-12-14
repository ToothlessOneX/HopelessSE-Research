using System;
using System.Collections.Generic;
using System.Xml.Serialization;
using VRageMath;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Scheduler - the pure layer.
    //
    //  No Keen types, no MyAPIGateway, no side effects. It takes a
    //  snapshot of the world and returns a list of things it would like
    //  done. The caller does them.
    //
    //  This is what makes the system update-proof: nothing in this file
    //  can break when Space Engineers changes, and its behaviour can be
    //  reasoned about without launching the game.
    // ==================================================================

    /// <summary>
    /// Deterministic RNG. Not System.Random - that has changed behaviour
    /// between .NET versions and we want the same seed to mean the same
    /// world forever, so a bug report can be reproduced exactly.
    /// </summary>
    public class DeterministicRandom
    {
        private uint _state;

        public DeterministicRandom(int seed)
        {
            _state = seed == 0 ? 0x9E3779B9u : (uint)seed;
        }

        public uint NextUInt()
        {
            // xorshift32
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return _state;
        }

        /// <summary>Uniform in [0,1).</summary>
        public double NextDouble()
        {
            return (NextUInt() & 0xFFFFFF) / 16777216.0;
        }

        /// <summary>Uniform in [min,max).</summary>
        public double Range(double min, double max)
        {
            return min + NextDouble() * (max - min);
        }

        /// <summary>Uniform in [0,count).</summary>
        public int NextIndex(int count)
        {
            if (count <= 0) return 0;
            return (int)(NextUInt() % (uint)count);
        }

        public int State { get { return unchecked((int)_state); } }
        public void Restore(int state) { _state = state == 0 ? 0x9E3779B9u : (uint)state; }
    }

    /// <summary>One live encounter. Persisted across sessions.</summary>
    public class ActiveEncounter
    {
        public long Id;
        public string RuleName = "";

        /// <summary>
        /// The encounter this one escorts, or 0 when it stands alone.
        /// Clearing a boss clears its guards with it.
        /// </summary>
        public long ParentId;

        /// <summary>
        /// Which prefab this encounter actually drew. Empty on encounters
        /// restored from a save written before v0.12.1 - the field is only
        /// used for diagnostics, so an empty one degrades to "unknown".
        /// </summary>
        public string PrefabName = "";

        /// <summary>
        /// The player this encounter was sent after, or 0 for anything that
        /// was not. Only hunters carry it, and it is what lets a pursuer be
        /// stood down when it loses the trail - which is the mechanism that
        /// stops dying from working as an escape. See ReapHunters.
        /// </summary>
        public long QuarryIdentityId;

        /// <summary>
        /// Copied from the rule at spawn so a hunter can be timed out
        /// without a rule lookup, and still expires correctly if the rule
        /// is edited or removed while it is out.
        /// </summary>
        public double LifetimeSeconds;

        public double SpawnedAtSeconds;
        public Vector3D Position;

        /// <summary>
        /// Set when opening this encounter as a shop has already been tried
        /// and failed, so the recovery pass does not retry - and re-log the
        /// same complaint - every economy tick. Deliberately NOT serialized:
        /// a reload gives it one more chance, which is what you want after
        /// editing the config.
        /// </summary>
        [XmlIgnore]
        public bool StationOpenFailed;

        // ---- airborne cruise ---------------------------------------------
        //
        // An airborne planetary encounter is not dropped and forgotten: the
        // mod keeps flying it, every cruise tick, for as long as it lives.
        // That means the course has to survive a reload, or every aircraft
        // in the world falls out of the sky the first time somebody restarts
        // the save. All three are serialized for exactly that reason.

        /// <summary>Cruise altitude in metres, of the hull's lowest point. 0 = not airborne.</summary>
        public double CruiseAltitude;

        /// <summary>Cruise speed in m/s.</summary>
        public double CruiseSpeed;

        /// <summary>Direction of travel. Levelled against gravity at each update.</summary>
        public Vector3D CruiseHeading;

        // ---- behaviour, v0.37.0 ----------------------------------------
        //
        // A rule used to hand a grid a heading once and never reconsider.
        // These carry the state that lets it think: what it is doing, when
        // it started, and how intact it was last time anybody looked.

        /// <summary>Current behaviour state name. See Behaviour.Tag.</summary>
        public string BehaviourState = "";

        /// <summary>World clock when that state began.</summary>
        public double BehaviourSince;

        /// <summary>Blocks the lead grid had at spawn, for a hull fraction.</summary>
        public int BlocksAtSpawn;

        /// <summary>Blocks last tick, so a DROP reads as being under fire.</summary>
        public int BlocksLastSeen;

        /// <summary>Speed the rule rolled, before behaviour scales it.</summary>
        public double BaseSpeed;

        /// <summary>
        /// What this place is called, generated from the grammar at spawn.
        /// Empty on encounters that predate v0.39.0 and on worlds with
        /// SiteNames off, and every caller falls back to the rule name.
        ///
        /// SERIALIZED, unlike most generated things, and the reason is
        /// worth stating: a name is how a player refers to a place. It has
        /// to be the same name tomorrow. Regenerating it from the seed on
        /// load would work too, right up until somebody edits the grammar
        /// and every station in their world silently renames itself.
        /// </summary>
        public string SiteName = "";

        // ---- aerodynamic flight, v0.40.0 ---------------------------
        //
        // Runtime only. A save reloaded on a world WITHOUT Aerodynamic
        // Physics must not carry a stand-down decision made on a world
        // that had it, and vice versa - the flight model is a property of
        // the world, not of the encounter.

        /// <summary>
        /// Which sign of propulsion drives this vehicle at its nose.
        /// 0 = not measured yet, +1 = the usual way, -1 = flipped.
        ///
        /// SERIALIZED, unlike the aerodynamic runtime state, and for a
        /// specific reason: it is a fact about the HULL rather than about
        /// the session. A rover that was found to drive backwards will
        /// still drive backwards after a reload, and making it prove that
        /// again means watching it reverse off the same cliff twice.
        /// </summary>
        public int DriveDirection;

        /// <summary>Consecutive ticks it drove the wrong way. Runtime only.</summary>
        [XmlIgnore]
        public int DriveWrongTicks;

        /// <summary>Speed the force model is managing, m/s. -1 unknown.</summary>
        [XmlIgnore]
        public double AeroSpeed = -1.0;

        /// <summary>
        /// Consecutive cruise ticks the force model failed to hold this
        /// hull. At Aero.GiveUpAfter it is stood down to the ordinary
        /// model and stops being asked.
        /// </summary>
        [XmlIgnore]
        public int AeroFailures;

        /// <summary>True when this encounter is one the mod is actively flying.</summary>
        [XmlIgnore]
        public bool IsAirborne { get { return CruiseAltitude > 0.0; } }

        /// <summary>
        /// The vertical rate the aerodynamic model should be flying, and
        /// which way is up where this encounter is.
        ///
        /// Both are decided on the SLOW tick and read on the fast one. The
        /// altitude term needs a ground raycast and the up vector needs the
        /// gravity field; doing either per grid per frame would make the
        /// force model cost what it saves. Not serialized - a reload
        /// recomputes them on the first cruise tick.
        /// </summary>
        [XmlIgnore] public double AeroVerticalRate;
        [XmlIgnore] public Vector3D AeroUp;

        /// <summary>
        /// The hull's own pilots - AI Flight (Move) blocks and remote
        /// controls - found once and held off while this mod flies it, so
        /// there is one pilot on the grid. Not serialized: the first cruise
        /// tick after a reload finds them again. See
        /// Flight.IsAutopilotBlockType.
        /// </summary>
        [XmlIgnore] public List<long> AutopilotBlockIds;
        [XmlIgnore] public bool AutopilotsSilenced;

        /// <summary>
        /// How many crew this site has ever hired. Saved, because the
        /// budget it is measured against is meant to hold across a save
        /// rather than reset every time the world is loaded.
        /// </summary>
        public int CrewHired;

        /// <summary>Whether the "hiring has stopped here" line has been
        /// said for this site. Runtime only; saying it once per session is
        /// right.</summary>
        [XmlIgnore] public bool CrewBudgetTold;

        // ---- ground drive -------------------------------------------
        //
        // Serialized like the cruise course, and for the same reason: a
        // reload must not leave a convoy parked in a field forever.

        /// <summary>Ground speed in m/s. 0 = this encounter does not drive.</summary>
        public double GroundSpeed;

        /// <summary>Direction of travel. Levelled against gravity at each update.</summary>
        public Vector3D GroundHeading;

        /// <summary>True when this encounter is one the mod is actively driving.</summary>
        [XmlIgnore]
        public bool IsDriving { get { return GroundSpeed > 0.0; } }

        /// <summary>
        /// Where it was at the previous drive update, for the stuck check.
        /// Not serialized: after a reload the first update simply has no
        /// previous position, which reads as "not stuck yet" and is right.
        /// </summary>
        [XmlIgnore]
        public Vector3D LastDrivePosition;

        [XmlIgnore]
        public bool HasDrivePosition;

        // ---- personnel ------------------------------------------------
        //
        // Bot entity ids, NOT serialized. Bots do not survive a reload -
        // they are runtime entities with RemoveAfterDeath set - so a saved
        // id would point at nothing and the witness count would quietly
        // read zero forever. An empty list on load is honest, and the
        // director restaffs from it.

        [XmlIgnore]
        public List<long> PersonnelIds = new List<long>();

        // Who those people ARE - name, role, and the task they are on.
        //
        // Also not serialized, for the same reason, and it does not need to
        // be: the crew is planned from a seed derived from this encounter's
        // Id, so a station rebuilds the SAME staff after a reload instead of
        // turning over its entire workforce on every restart. The people
        // persist even though the bots representing them do not.

        [XmlIgnore]
        public List<PersonRecord> Crew = new List<PersonRecord>();

        /// <summary>Elapsed seconds when the staff keeper last ran here.</summary>
        [XmlIgnore]
        public double LastStaffTickSeconds;

        /// <summary>
        /// Elapsed seconds when somebody who can serve a counter was last
        /// alive here. Drives the grace period before a station stops
        /// trading; see StationIsStaffed.
        /// </summary>
        [XmlIgnore]
        public double LastStaffedAtSeconds;

        [XmlArray("Grids")]
        [XmlArrayItem("Id")]
        public List<long> GridEntityIds = new List<long>();

        public ActiveEncounter() { }
    }

    /// <summary>Everything the scheduler persists. Serialized into the save.</summary>
    /// <summary>One player's per-subject switches. A bit per Talk value,
    /// set meaning silenced - see Talkback for why that way round.</summary>
    public class TalkPref
    {
        [XmlAttribute("Identity")]
        public long IdentityId;

        [XmlAttribute("Off")]
        public int OffMask;
    }

    public class SchedulerState
    {
        public int StateVersion = 1;
        public long NextEncounterId = 1;
        public double LastGlobalSpawnSeconds = double.NegativeInfinity;
        public int RandomState;

        /// <summary>
        /// Fixed salt for regional prices, drawn once and then never again.
        ///
        /// It cannot come from RandomState, which advances every roll, and it
        /// cannot come from the session seed material, which includes elapsed
        /// play time and is therefore different every time it is asked. A
        /// price map that reshuffled on reload would be worse than no price
        /// map: a player who noted where ore was cheap would find it moved,
        /// and no bug report about it would ever reproduce.
        ///
        /// Zero means "not drawn yet", which is what every save written
        /// before this existed says.
        /// </summary>
        public int PriceSeed;

        /// <summary>
        /// Total seconds this world has had the mod running, accumulated
        /// across sessions.
        ///
        /// It cannot be a timestamp of first load, because the elapsed
        /// clock resets every session - a world played for ten minutes a
        /// day would never leave a grace period measured that way, and a
        /// world loaded once for an hour would leave it immediately on the
        /// next load. Accumulating is the only reading that matches what a
        /// player means by "the first half hour".
        /// </summary>
        public double PlayedSeconds;

        /// <summary>
        /// Players who asked this mod to stop talking to them, by identity.
        ///
        /// Per player rather than per world because the complaint that
        /// produced it came from individuals on shared servers, where one
        /// person wanting quiet must not silence everybody else.
        /// </summary>
        public List<long> MutedIdentities = new List<long>();

        /// <summary>
        /// Which SUBJECTS each player has switched off.
        ///
        /// Separate from MutedIdentities rather than replacing it: every
        /// world already on disk has a mute list, and rewriting that into
        /// a mask on upgrade is a migration that can only lose people's
        /// settings. The mute stays what it always was - everything off -
        /// and this is the finer control beside it.
        /// </summary>
        public List<TalkPref> TalkPrefs = new List<TalkPref>();

        /// <summary>
        /// The currency: wallets, rigs and the chain. Lives in the world
        /// state rather than the config because it is what HAPPENED, not
        /// what was configured.
        /// </summary>
        public LedgerState Ledger = new LedgerState();

        /// <summary>
        /// Rap sheets, contraband and the job board. Like the ledger, this
        /// is what HAPPENED rather than what was configured, so it lives
        /// with the world rather than with the settings file.
        /// </summary>
        public CrimeState Crime = new CrimeState();

        /// <summary>
        /// Ships under command, and ships listed for hire.
        ///
        /// World state rather than config, like the ledger and the rap
        /// sheets: it is what HAPPENED. A charter somebody bought must
        /// survive the restart they bought it before.
        /// </summary>
        [XmlArray("FleetContracts")]
        [XmlArrayItem("Contract")]
        public List<FleetContract> Contracts = new List<FleetContract>();

        [XmlArray("FleetOffers")]
        [XmlArrayItem("Offer")]
        public List<FleetOffer> Offers = new List<FleetOffer>();

        [XmlArray("Squadrons")]
        [XmlArrayItem("Squadron")]
        public List<Squadron> Squadrons = new List<Squadron>();

        /// <summary>
        /// Current multiplier on network placement bands and hauler search
        /// range, derived from the best jump capability seen on a
        /// player-owned grid. 1.0 is "authored distances, no jump drive".
        ///
        /// Persisted because it ratchets: it records how far this world's
        /// players have EVER been able to travel, and a network that has
        /// already spread out should not contract because a scan happened
        /// while the jump ship was unloaded.
        /// </summary>
        public double ReachScale = 1.0;

        /// <summary>Best MaxJumpDistanceMeters seen, for the status readout.</summary>
        public double ReachJumpMeters = 0.0;

        /// <summary>
        /// Identities that have already been told this world has a currency.
        ///
        /// Persisted deliberately. A greeting that repeats every reload is
        /// spam, and spam is worse than silence - the whole reason this
        /// exists is that a player could run the mod for hours without ever
        /// learning HopeCoin was there, and the fix must not overcorrect
        /// into nagging.
        /// </summary>
        [XmlArray("Greeted")]
        [XmlArrayItem("Identity")]
        public List<long> GreetedIdentities = new List<long>();

        /// <summary>
        /// The DISPLAY NAMES already welcomed.
        ///
        /// Beside the identity list rather than replacing it, because a
        /// restaffed NPC comes back with a new identity and the SAME
        /// generated name - which is how one subscriber collected ninety
        /// greetings for three crew members. See Welcome in BridgeTypes.
        /// </summary>
        public List<string> GreetedNames = new List<string>();

        /// <summary>Session seconds of the last jump-capability scan.</summary>
        public double LastReachScanSeconds = double.NegativeInfinity;

        /// <summary>Reach multiplier, guarded against a corrupt or absent saved value.</summary>
        [XmlIgnore]
        public double SafeReachScale
        {
            get
            {
                double s = ReachScale;
                if (double.IsNaN(s) || double.IsInfinity(s) || s < 1.0) return 1.0;
                return s > 12.0 ? 12.0 : s;
            }
        }

        [XmlArray("Cooldowns")]
        [XmlArrayItem("Cooldown")]
        public List<RuleCooldown> Cooldowns = new List<RuleCooldown>();

        [XmlArray("Active")]
        [XmlArrayItem("Encounter")]
        public List<ActiveEncounter> Active = new List<ActiveEncounter>();

        /// <summary>Named world state. The substrate for authored story chains.</summary>
        [XmlArray("Flags")]
        [XmlArrayItem("Flag")]
        public List<WorldFlag> Flags = new List<WorldFlag>();

        [XmlArray("RuleStats")]
        [XmlArrayItem("Stat")]
        public List<RuleStat> Stats = new List<RuleStat>();

        /// <summary>
        /// Stations this mod is keeping stocked. Persisted, so a shelf the
        /// players emptied is still empty after a reload instead of quietly
        /// refilling every time the world loads.
        /// </summary>
        [XmlArray("Stations")]
        [XmlArrayItem("Station")]
        public List<StationRecord> Stations = new List<StationRecord>();

        public StationRecord FindStation(long encounterId)
        {
            for (int i = 0; i < Stations.Count; i++)
                if (Stations[i] != null && Stations[i].EncounterId == encounterId) return Stations[i];
            return null;
        }

        /// <summary>Unanswered destructions, oldest first.</summary>
        [XmlArray("DestructionSites")]
        [XmlArrayItem("Site")]
        public List<DestructionSite> DestructionSites = new List<DestructionSite>();

        /// <summary>
        /// Hard cap so a long-running world cannot accumulate sites forever.
        /// Oldest is dropped first, which is also the one least likely to still
        /// be inside any responder's window.
        /// </summary>
        public const int MaxDestructionSites = 32;

        public void RecordDestruction(string ruleName, Vector3D position, bool inGravity, double now)
        {
            if (string.IsNullOrEmpty(ruleName)) return;

            DestructionSites.Add(new DestructionSite
            {
                RuleName = ruleName,
                Position = position,
                InGravity = inGravity,
                AtSeconds = now
            });

            while (DestructionSites.Count > MaxDestructionSites)
                DestructionSites.RemoveAt(0);
        }

        public bool HasFlag(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < Flags.Count; i++)
                if (string.Equals(Flags[i].Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Seconds since the flag was set, or -1 if it is not set.</summary>
        public double FlagAge(string name, double now)
        {
            for (int i = 0; i < Flags.Count; i++)
                if (string.Equals(Flags[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return now - Flags[i].SetAtSeconds;
            return -1.0;
        }

        /// <summary>Idempotent - setting an already-set flag does not reset its age.</summary>
        public bool SetFlag(string name, double now)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (HasFlag(name)) return false;
            Flags.Add(new WorldFlag { Name = name, SetAtSeconds = now });
            return true;
        }

        public bool ClearFlag(string name)
        {
            for (int i = Flags.Count - 1; i >= 0; i--)
            {
                if (string.Equals(Flags[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    Flags.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public int GetTotalSpawns(string ruleName)
        {
            for (int i = 0; i < Stats.Count; i++)
                if (Stats[i].RuleName == ruleName) return Stats[i].TotalSpawns;
            return 0;
        }

        public void IncrementTotalSpawns(string ruleName)
        {
            for (int i = 0; i < Stats.Count; i++)
            {
                if (Stats[i].RuleName == ruleName) { Stats[i].TotalSpawns++; return; }
            }
            Stats.Add(new RuleStat { RuleName = ruleName, TotalSpawns = 1 });
        }

        public double GetLastFired(string ruleName)
        {
            for (int i = 0; i < Cooldowns.Count; i++)
                if (Cooldowns[i].RuleName == ruleName) return Cooldowns[i].LastFiredSeconds;
            return double.NegativeInfinity;
        }

        public void SetLastFired(string ruleName, double seconds)
        {
            for (int i = 0; i < Cooldowns.Count; i++)
            {
                if (Cooldowns[i].RuleName == ruleName)
                {
                    Cooldowns[i].LastFiredSeconds = seconds;
                    return;
                }
            }
            Cooldowns.Add(new RuleCooldown { RuleName = ruleName, LastFiredSeconds = seconds });
        }

        public int CountActiveForRule(string ruleName)
        {
            int n = 0;
            for (int i = 0; i < Active.Count; i++)
                if (Active[i].RuleName == ruleName) n++;
            return n;
        }
    }

    /// <summary>
    /// Somewhere a player destroyed an encounter. This is the anchor for
    /// reinforcements: every other spawn is positioned relative to a PLAYER,
    /// a response is positioned relative to a PLACE.
    ///
    /// Recorded only for genuine destruction. An admin clear or a lifetime
    /// expiry is housekeeping and summons nothing, for the same reason it does
    /// not set SetsFlagsOnDestroyed.
    /// </summary>
    public class DestructionSite
    {
        public string RuleName = "";
        public Vector3D Position;
        public double AtSeconds;

        /// <summary>
        /// Whether the destroyed encounter was inside natural gravity. Supplied
        /// by the caller because the scheduler cannot ask the game anything -
        /// it is what lets a response rule be environment-checked against the
        /// site rather than against a player who may be somewhere else entirely.
        /// </summary>
        public bool InGravity;
    }

    public class WorldFlag
    {
        public string Name = "";
        public double SetAtSeconds;
    }

    public class RuleStat
    {
        public string RuleName = "";
        public int TotalSpawns;
    }

    public class RuleCooldown
    {
        public string RuleName = "";
        public double LastFiredSeconds;
    }

    /// <summary>World snapshot handed to the scheduler. Built by the caller.</summary>
    public struct TickInput
    {
        public double NowSeconds;
        public List<PlayerInfo> Players;
        /// <summary>Encounter ids whose grids no longer exist in the world.</summary>
        public List<long> VanishedEncounterIds;

        /// <summary>
        /// Every player's standing with every faction this tick, keyed
        /// identity then faction tag.
        ///
        /// Supplied by the director because reputation is a game fact, and
        /// read here because whether a rule fires is a scheduling decision.
        /// That split is the same one ContentAvailable uses and it is what
        /// keeps this file pure: it compares numbers, it never asks the
        /// game a question.
        ///
        /// Null is fine and means "no standing gate applies" - which is the
        /// correct answer for a world where nothing has an opinion yet.
        /// </summary>
        public Dictionary<long, Dictionary<string, int>> Standing;

        /// <summary>What one player thinks of one faction. 0 when unknown.</summary>
        public int StandingWith(long identityId, string factionTag)
        {
            if (Standing == null || string.IsNullOrEmpty(factionTag)) return 0;

            Dictionary<string, int> mine;
            if (!Standing.TryGetValue(identityId, out mine) || mine == null) return 0;

            int value;
            return mine.TryGetValue(factionTag, out value) ? value : 0;
        }
    }

    /// <summary>A request to spawn. Position is a CANDIDATE, not a final answer.</summary>
    public struct SpawnOrder
    {
        public string RuleName;
        public string SpawnGroup;
        public Vector3D CandidatePosition;
        public Environment Environment;
        public long AnchorIdentityId;
        public double SearchRadius;

        /// <summary>True when this spawn is a reinforcement, not ambient traffic.</summary>
        public bool IsResponse;

        /// <summary>Rule whose destruction summoned this. Empty for ambient spawns.</summary>
        public string RespondingTo;

        /// <summary>
        /// Encounter this spawn belongs to. Non-zero on escorts, which are
        /// placed relative to their parent and clear with it.
        /// </summary>
        public long ParentEncounterId;

        /// <summary>
        /// True when the caller has already decided this happens. Escorts
        /// skip cooldown, concurrency and total-spawn caps - a boss that
        /// arrives with two of its four guards because the guard rule was
        /// on cooldown is worse than no formation at all.
        /// </summary>
        public bool IsEscort;
    }

    public struct DespawnOrder
    {
        public long EncounterId;
        public string Reason;
    }

    /// <summary>What the scheduler wants done this tick. Caller executes it.</summary>
    public class TickResult
    {
        public List<SpawnOrder> Spawns = new List<SpawnOrder>();
        public List<DespawnOrder> Despawns = new List<DespawnOrder>();
        public List<string> Notes = new List<string>();
    }

    public static class Scheduler
    {
        /// <summary>
        /// Evaluate one tick. Pure: does not mutate anything the caller did not
        /// hand in, other than the state object it is explicitly given.
        /// </summary>
        public static TickResult Tick(EncounterConfig config, SchedulerState state, TickInput input, DeterministicRandom rng)
        {
            var result = new TickResult();

            if (config == null || state == null || rng == null)
            {
                result.Notes.Add("null config/state/rng");
                return result;
            }

            // ---- cleanup first, so despawns free up slots for this tick ----
            CollectDespawns(config, state, input, result);

            if (!config.Enabled)
            {
                if (config.VerboseLogging) result.Notes.Add("disabled");
                return result;
            }

            if (input.Players == null || input.Players.Count == 0)
            {
                if (config.VerboseLogging) result.Notes.Add("no players online");
                return result;
            }

            // ---- global gates ----
            //
            // Traffic and landmarks are counted SEPARATELY, and escorts are
            // not counted at all.
            //
            // One shared cap looks tidy and is quietly fatal: a permanent
            // encounter never expires, so every ruin that settles in takes
            // a slot out of circulation for good. A day of that and the cap
            // is entirely landmarks, nothing ambient can ever spawn again,
            // and the world dies without a single error in the log.
            //
            // Escorts are part of somebody else's encounter. Counting a
            // twelve-ship fleet action as twelve would blow any sane cap on
            // its own.
            var budgets = CountBudgets(config, state, result);

            if (AllFull(config, budgets))
            {
                if (config.VerboseLogging)
                    result.Notes.Add("every budget is full: " + DescribeBudgets(config, budgets));
                return result;
            }

            // ---- reinforcements, before anything ambient ----
            //
            // A response is an authored consequence rather than background
            // traffic, so it ignores SpawnChance and the global cooldown. It
            // still respects the hard ceiling above and every per-rule limit,
            // because those are about not flooding the world.
            PruneDestructionSites(config, state, input.NowSeconds);
            if (TryEmitResponse(config, state, input, rng, result, budgets))
                return result;

            double sinceGlobal = input.NowSeconds - state.LastGlobalSpawnSeconds;
            if (sinceGlobal < config.GlobalCooldownSeconds)
            {
                if (config.VerboseLogging)
                    result.Notes.Add("global cooldown " + (config.GlobalCooldownSeconds - sinceGlobal).ToString("F0") + "s left");
                return result;
            }

            // Rolled before selection so a failed roll costs nothing.
            if (rng.NextDouble() > config.SpawnChance)
            {
                if (config.VerboseLogging) result.Notes.Add("roll failed");
                return result;
            }

            // ---- pick an anchor player ----
            var anchor = input.Players[rng.NextIndex(input.Players.Count)];
            bool anchorInGravity = anchor.InNaturalGravity;

            // ---- gather eligible rules ----
            var eligible = new List<EncounterRule>();
            double totalWeight = 0.0;

            for (int i = 0; i < config.Rules.Count; i++)
            {
                var rule = config.Rules[i];
                string why;
                if (!IsEligible(rule, state, input.NowSeconds, true, anchorInGravity,
                                input.StandingWith(anchor.IdentityId, rule == null ? "" : rule.Faction),
                                input.Standing != null, out why))
                {
                    if (config.VerboseLogging && rule != null)
                        result.Notes.Add("skip " + rule.Name + ": " + why);
                    continue;
                }

                // A rule can only run if ITS OWN budget has room.
                if (BudgetFull(config, budgets, rule.ResolvedBudget))
                {
                    if (config.VerboseLogging)
                        result.Notes.Add("skip " + rule.Name + ": the " +
                                         rule.ResolvedBudget + " budget is full");
                    continue;
                }
                eligible.Add(rule);
                totalWeight += rule.Weight * rule.WeightBias;
            }

            if (eligible.Count == 0 || totalWeight <= 0.0)
            {
                if (config.VerboseLogging) result.Notes.Add("no eligible rules");
                return result;
            }

            // ---- weighted selection ----
            var chosen = SelectWeighted(eligible, totalWeight, rng);
            if (chosen == null) return result;

            // ---- candidate position ----
            //
            // Normally: a random direction from the anchor player, a random
            // distance inside the rule's band.
            //
            // But a rule with NetworkWith is INFRASTRUCTURE, and it is sited
            // relative to the network instead - close enough to whatever is
            // already standing that a hauler can make the trip. Without
            // this, two trade posts placed around a wandering player land
            // wherever the player happened to be, and the route between
            // them is however far apart that left them.
            var dir = RandomUnitVector(rng);
            double dist = rng.Range(chosen.MinPlayerDistance, chosen.MaxPlayerDistance);
            var candidate = anchor.Position + dir * dist;

            Vector3D hub;
            if (FindNetworkAnchor(config, state, chosen, out hub))
            {
                var spoke = RandomUnitVector(rng);

                // The band widens with the player's travel capability. The
                // near edge barely moves - short routes have to keep being
                // made or the jump-driveless NPC haulers run out of work.
                double near, far;
                NetworkBand(config, state, chosen, out near, out far);

                double reach = rng.Range(near, far);
                var networked = hub + spoke * reach;

                // Still never on top of somebody. If siting it off the
                // network would drop it in a player's lap, fall back to the
                // ordinary placement rather than shoving them aside.
                if (NearestPlayerDistance(networked, input.Players) >= chosen.MinPlayerDistance)
                {
                    candidate = networked;
                    if (config.VerboseLogging)
                        result.Notes.Add(chosen.Name + " sited " + reach.ToString("F0") +
                                         "m off the existing network");
                }
            }

            result.Spawns.Add(new SpawnOrder
            {
                RuleName = chosen.Name,
                SpawnGroup = chosen.SpawnGroup,
                CandidatePosition = candidate,
                Environment = chosen.Environment,
                AnchorIdentityId = anchor.IdentityId,
                SearchRadius = 200.0
            });

            return result;
        }

        // --------------------------------------------------------------

        /// <summary>
        /// Shared gate for both spawn paths.
        ///
        /// ambient=true  selection at random near a player. Response-only rules
        ///               are excluded here, which is what stops a reprisal
        ///               warship turning up as ordinary traffic.
        /// ambient=false a reinforcement. inGravity describes the SITE, not a
        ///               player, and Weight is not consulted - a response was
        ///               chosen by the trigger, not by a weighted roll.
        /// </summary>
        private static bool IsEligible(EncounterRule rule, SchedulerState state, double now,
                                       bool ambient, bool inGravity, out string why)
        {
            return IsEligible(rule, state, now, ambient, inGravity, 0, false, out why);
        }

        /// <summary>
        /// The same test, with the anchor player's standing towards this
        /// rule's faction. hasStanding is separate from the value because
        /// zero is a real reputation, not an absence of one.
        /// </summary>
        private static bool IsEligible(EncounterRule rule, SchedulerState state, double now,
                                       bool ambient, bool inGravity,
                                       int standing, bool hasStanding, out string why)
        {
            why = null;
            if (rule == null) { why = "null rule"; return false; }
            if (!rule.Enabled) { why = "disabled"; return false; }

            // Content presence is a game fact, so the director works it out and
            // stamps the answer here. The scheduler stays pure and testable: it
            // reads a bool, it does not ask the game whether a mod is loaded.
            if (!rule.ContentAvailable) { why = "required content not present"; return false; }

            // Nowhere to put it. A planetary station with no settled planet
            // has no legitimate site, however eligible it looks otherwise.
            if (!rule.SiteAvailable) { why = "no settled site for it yet"; return false; }

            if (ambient)
            {
                if (rule.IsResponse) { why = "response-only rule"; return false; }
                if (rule.EscortOnly) { why = "escort-only rule"; return false; }
                if (rule.Weight <= 0f) { why = "zero weight"; return false; }
            }

            bool hasPrefabs = rule.Prefabs != null && rule.Prefabs.Count > 0;
            if (!hasPrefabs && string.IsNullOrEmpty(rule.SpawnGroup))
            { why = "no prefabs and no spawn group"; return false; }

            if (rule.Environment == Environment.Space && inGravity)
            { why = ambient ? "anchor in gravity, rule is space-only"
                            : "site in gravity, rule is space-only"; return false; }

            if (rule.Environment == Environment.Planet && !inGravity)
            { why = ambient ? "anchor in space, rule is planet-only"
                            : "site in space, rule is planet-only"; return false; }

            double since = now - state.GetLastFired(rule.Name);
            if (since < rule.CooldownSeconds)
            { why = "cooldown " + (rule.CooldownSeconds - since).ToString("F0") + "s"; return false; }

            if (state.CountActiveForRule(rule.Name) >= rule.MaxConcurrent)
            { why = "at concurrency cap"; return false; }

            if (rule.MaxTotalSpawns > 0 && state.GetTotalSpawns(rule.Name) >= rule.MaxTotalSpawns)
            { why = "lifetime cap reached"; return false; }

            // ---- standing gating ----
            //
            // A faction that only comes after you once you have annoyed it,
            // or one that leaves you alone until you are trusted enough to
            // be worth robbing. Content packs describe this constantly and
            // this mod already had the reputation to answer it with.
            if (hasStanding && rule.HasStandingGate)
            {
                if (standing < rule.MinStanding)
                { why = "standing " + standing + " below " + rule.MinStanding; return false; }

                if (standing > rule.MaxStanding)
                { why = "standing " + standing + " above " + rule.MaxStanding; return false; }
            }

            // ---- story gating ----
            if (rule.BlockedByFlags != null)
            {
                for (int i = 0; i < rule.BlockedByFlags.Count; i++)
                {
                    if (state.HasFlag(rule.BlockedByFlags[i]))
                    { why = "blocked by flag '" + rule.BlockedByFlags[i] + "'"; return false; }
                }
            }

            if (rule.RequiresFlags != null)
            {
                for (int i = 0; i < rule.RequiresFlags.Count; i++)
                {
                    double age = state.FlagAge(rule.RequiresFlags[i], now);
                    if (age < 0.0)
                    { why = "missing flag '" + rule.RequiresFlags[i] + "'"; return false; }
                    if (age < rule.RequiredFlagAgeSeconds)
                    {
                        why = "flag '" + rule.RequiresFlags[i] + "' too fresh (" +
                              (rule.RequiredFlagAgeSeconds - age).ToString("F0") + "s)";
                        return false;
                    }
                }
            }

            if (rule.RequiresAnyFlags != null && rule.RequiresAnyFlags.Count > 0)
            {
                bool any = false;
                for (int i = 0; i < rule.RequiresAnyFlags.Count; i++)
                {
                    if (state.FlagAge(rule.RequiresAnyFlags[i], now) >= rule.RequiredFlagAgeSeconds)
                    { any = true; break; }
                }
                if (!any) { why = "none of RequiresAnyFlags set"; return false; }
            }

            return true;
        }

        // --------------------------------------------------------------
        //  Reinforcement
        // --------------------------------------------------------------

        private static bool RespondsTo(EncounterRule rule, string triggerRuleName)
        {
            if (rule.RespondsToRules == null) return false;
            for (int i = 0; i < rule.RespondsToRules.Count; i++)
            {
                if (string.Equals(rule.RespondsToRules[i], triggerRuleName,
                                  StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// One death summons at most one answer, and the site is consumed when
        /// it does. Oldest site wins, so a consequence that has been waiting
        /// cannot be starved by a fresher one.
        /// </summary>
        private static bool TryEmitResponse(EncounterConfig config, SchedulerState state,
                                            TickInput input, DeterministicRandom rng, TickResult result,
                                            int[] budgets)
        {
            if (state.DestructionSites == null || state.DestructionSites.Count == 0) return false;

            for (int s = 0; s < state.DestructionSites.Count; s++)
            {
                var site = state.DestructionSites[s];
                if (site == null) continue;

                double age = input.NowSeconds - site.AtSeconds;

                for (int i = 0; i < config.Rules.Count; i++)
                {
                    var rule = config.Rules[i];
                    if (rule == null || !rule.IsResponse) continue;
                    if (!RespondsTo(rule, site.RuleName)) continue;

                    if (age < rule.ResponseDelaySeconds)
                    {
                        if (config.VerboseLogging)
                            result.Notes.Add(rule.Name + " waiting " +
                                (rule.ResponseDelaySeconds - age).ToString("F0") + "s");
                        continue;
                    }

                    if (age > rule.ResponseDelaySeconds + rule.ResponseWindowSeconds)
                        continue;   // pruning will collect it

                    string why;
                    // A consequence still has to fit in the world. It skips
                    // SpawnChance and the global cooldown because it is
                    // authored rather than ambient, but a full budget is a
                    // full budget - and it is the budget matching what this
                    // rule leaves behind, not some shared total.
                    if (BudgetFull(config, budgets, rule.ResolvedBudget))
                    {
                        if (config.VerboseLogging)
                            result.Notes.Add("response " + rule.Name + " held: the " +
                                             rule.ResolvedBudget + " budget is full");
                        continue;
                    }

                    if (!IsEligible(rule, state, input.NowSeconds, false, site.InGravity, out why))
                    {
                        if (config.VerboseLogging)
                            result.Notes.Add("response " + rule.Name + " blocked: " + why);
                        continue;
                    }

                    // Optional: only bother if someone is close enough to see it.
                    if (rule.ResponsePlayerRange > 0.0 &&
                        NearestPlayerDistance(site.Position, input.Players) > rule.ResponsePlayerRange)
                    {
                        if (config.VerboseLogging)
                            result.Notes.Add("response " + rule.Name + ": nobody near the site");
                        continue;
                    }

                    var candidate = site.Position + RandomUnitVector(rng) * rule.ResponseDistance;

                    result.Spawns.Add(new SpawnOrder
                    {
                        RuleName = rule.Name,
                        SpawnGroup = rule.SpawnGroup,
                        CandidatePosition = candidate,
                        Environment = rule.Environment,
                        AnchorIdentityId = 0L,
                        SearchRadius = Math.Max(200.0, rule.ResponseDistance * 0.5),
                        IsResponse = true,
                        RespondingTo = site.RuleName
                    });

                    state.DestructionSites.RemoveAt(s);
                    result.Notes.Add(rule.Name + " answers the destruction of " + site.RuleName);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Drop sites nothing can ever answer. Without this a save accumulates
        /// a permanent record of every encounter the player has ever killed.
        /// </summary>
        private static void PruneDestructionSites(EncounterConfig config, SchedulerState state, double now)
        {
            if (state.DestructionSites == null) return;

            for (int s = state.DestructionSites.Count - 1; s >= 0; s--)
            {
                var site = state.DestructionSites[s];
                if (site == null) { state.DestructionSites.RemoveAt(s); continue; }

                double longestHorizon = -1.0;
                for (int i = 0; i < config.Rules.Count; i++)
                {
                    var rule = config.Rules[i];
                    if (rule == null || !rule.IsResponse) continue;
                    if (!RespondsTo(rule, site.RuleName)) continue;

                    double horizon = rule.ResponseDelaySeconds + rule.ResponseWindowSeconds;
                    if (horizon > longestHorizon) longestHorizon = horizon;
                }

                // No responder exists (or the config was edited to remove it),
                // or every responder's window has closed.
                if (longestHorizon < 0.0 || now - site.AtSeconds > longestHorizon)
                    state.DestructionSites.RemoveAt(s);
            }
        }

        private static EncounterRule SelectWeighted(List<EncounterRule> eligible, double totalWeight, DeterministicRandom rng)
        {
            double roll = rng.NextDouble() * totalWeight;
            double acc = 0.0;
            for (int i = 0; i < eligible.Count; i++)
            {
                acc += eligible[i].Weight * eligible[i].WeightBias;
                if (roll <= acc) return eligible[i];
            }
            return eligible[eligible.Count - 1];   // float drift guard
        }

        private static void CollectDespawns(EncounterConfig config, SchedulerState state, TickInput input, TickResult result)
        {
            for (int i = 0; i < state.Active.Count; i++)
            {
                var enc = state.Active[i];
                if (enc == null) continue;

                // Grids already gone - player blew it up, or a previous cleanup
                // half-completed. Drop the bookkeeping entry.
                if (input.VanishedEncounterIds != null && input.VanishedEncounterIds.Contains(enc.Id))
                {
                    result.Despawns.Add(new DespawnOrder { EncounterId = enc.Id, Reason = "grids gone" });
                    continue;
                }

                var rule = config.FindRule(enc.RuleName);
                if (rule == null) continue;                 // orphaned by a config edit; leave it alone
                if (rule.LifetimeSeconds <= 0.0) continue;   // permanent

                double age = input.NowSeconds - enc.SpawnedAtSeconds;
                if (age < rule.LifetimeSeconds) continue;

                // Expired, but never yank something out from under a player.
                //
                // The guard shrinks once the thing is LONG overdue. Held at
                // full width it lets anybody parked at their own base pin
                // expired traffic in place indefinitely - and someone who
                // plays in one spot is exactly who suffers most from a world
                // that has stopped spawning.
                double guard = age > rule.LifetimeSeconds * 2.0
                    ? Math.Min(rule.DespawnDistance, config.OverdueDespawnRadius)
                    : rule.DespawnDistance;

                double nearest = NearestPlayerDistance(enc.Position, input.Players);
                if (nearest < guard)
                {
                    if (config.VerboseLogging)
                        result.Notes.Add("encounter " + enc.Id + " expired but player at " + nearest.ToString("F0") + "m");
                    continue;
                }

                result.Despawns.Add(new DespawnOrder { EncounterId = enc.Id, Reason = "expired" });
            }
        }

        /// <summary>
        /// How many live encounters sit in each budget, indexed by
        /// EncounterBudget. Escorts are excluded throughout: a formation is
        /// ONE encounter however many hulls arrived with it.
        /// </summary>
        private static int[] CountBudgets(EncounterConfig config, SchedulerState state,
                                          TickResult result)
        {
            var counts = new int[5];

            for (int i = 0; i < state.Active.Count; i++)
            {
                var live = state.Active[i];
                if (live == null || live.ParentId != 0L) continue;

                bool beingRemoved = false;
                for (int d = 0; d < result.Despawns.Count; d++)
                    if (result.Despawns[d].EncounterId == live.Id) { beingRemoved = true; break; }
                if (beingRemoved) continue;

                var lr = config.FindRule(live.RuleName);

                // A rule deleted from the config leaves its encounters
                // standing. Count them as traffic rather than dropping them
                // from the books entirely.
                var budget = lr == null ? EncounterBudget.Traffic : lr.ResolvedBudget;
                counts[(int)budget]++;
            }
            return counts;
        }

        private static int CapFor(EncounterConfig config, EncounterBudget budget)
        {
            switch (budget)
            {
                case EncounterBudget.Landmark: return config.MaxPermanentEncounters;
                case EncounterBudget.Fleet: return config.MaxFleetEncounters;
                case EncounterBudget.Logistics: return config.MaxLogisticsEncounters;
                default: return config.MaxActiveEncounters;
            }
        }

        private static bool BudgetFull(EncounterConfig config, int[] counts, EncounterBudget budget)
        {
            return counts[(int)budget] >= CapFor(config, budget);
        }

        private static bool AllFull(EncounterConfig config, int[] counts)
        {
            return BudgetFull(config, counts, EncounterBudget.Traffic)
                && BudgetFull(config, counts, EncounterBudget.Landmark)
                && BudgetFull(config, counts, EncounterBudget.Fleet)
                && BudgetFull(config, counts, EncounterBudget.Logistics);
        }

        private static string DescribeBudgets(EncounterConfig config, int[] counts)
        {
            return "traffic " + counts[(int)EncounterBudget.Traffic] + "/" + config.MaxActiveEncounters +
                   ", landmark " + counts[(int)EncounterBudget.Landmark] + "/" + config.MaxPermanentEncounters +
                   ", fleet " + counts[(int)EncounterBudget.Fleet] + "/" + config.MaxFleetEncounters +
                   ", logistics " + counts[(int)EncounterBudget.Logistics] + "/" + config.MaxLogisticsEncounters;
        }

        /// <summary>Budget occupancy, for /hope status.</summary>
        public static string DescribeOccupancy(EncounterConfig config, SchedulerState state)
        {
            return DescribeBudgets(config, CountBudgets(config, state, new TickResult()));
        }

        /// <summary>
        /// The distance band a networked rule may be sited in, after the
        /// world's reach multiplier is applied.
        ///
        /// Public because the director quotes it in the status readout and
        /// the harness asserts on it. Pure: give it a state with a given
        /// ReachScale and it answers the same way every time.
        /// </summary>
        public static void NetworkBand(EncounterConfig config, SchedulerState state,
                                       EncounterRule rule, out double near, out double far)
        {
            near = rule.NetworkMinRange;
            far = rule.NetworkMaxRange;

            var reach = config != null ? config.Reach : null;
            if (reach == null || !reach.Enabled || state == null) return;

            double scale = state.SafeReachScale;
            near *= reach.NearFactor(scale);
            far *= scale;

            if (far < near) far = near;
        }

        /// <summary>
        /// How far an NPC hauler may look for a destination, after reach.
        /// Grows at CargoShare of the full rate: a hauler with no jump drive
        /// has to be able to reach the further stations eventually, but it
        /// should still prefer the short routes.
        /// </summary>
        public static double CargoSearchRange(EncounterConfig config, SchedulerState state,
                                              EncounterRule rule)
        {
            double range = rule.CargoRunMaxRange;

            var reach = config != null ? config.Reach : null;
            if (reach == null || !reach.Enabled || state == null) return range;

            return range * reach.CargoFactor(state.SafeReachScale);
        }

        /// <summary>
        /// Somewhere already standing that this rule wants to be near.
        ///
        /// Oldest first, deliberately: a network should grow outward from
        /// what was established, not wander off behind whatever was built
        /// last. Returns false when nothing on the list is up yet, which is
        /// how the FIRST station in a world gets placed normally.
        /// </summary>
        private static bool FindNetworkAnchor(EncounterConfig config, SchedulerState state,
                                              EncounterRule rule, out Vector3D position)
        {
            position = Vector3D.Zero;
            if (rule.NetworkWith == null || rule.NetworkWith.Count == 0) return false;

            for (int i = 0; i < state.Active.Count; i++)
            {
                var live = state.Active[i];
                if (live == null || live.ParentId != 0L) continue;

                for (int n = 0; n < rule.NetworkWith.Count; n++)
                {
                    if (!string.Equals(live.RuleName, rule.NetworkWith[n],
                                       StringComparison.OrdinalIgnoreCase)) continue;

                    position = live.Position;
                    return true;
                }
            }
            return false;
        }

        private static double NearestPlayerDistance(Vector3D pos, List<PlayerInfo> players)
        {
            if (players == null || players.Count == 0) return double.MaxValue;
            double best = double.MaxValue;
            for (int i = 0; i < players.Count; i++)
            {
                double d = Vector3D.Distance(pos, players[i].Position);
                if (d < best) best = d;
            }
            return best;
        }

        /// <summary>Uniform point on the unit sphere. Rejection sampling, no trig.</summary>
        private static Vector3D RandomUnitVector(DeterministicRandom rng)
        {
            for (int attempt = 0; attempt < 16; attempt++)
            {
                double x = rng.Range(-1.0, 1.0);
                double y = rng.Range(-1.0, 1.0);
                double z = rng.Range(-1.0, 1.0);
                double lenSq = x * x + y * y + z * z;
                if (lenSq > 0.0001 && lenSq <= 1.0)
                {
                    double len = Math.Sqrt(lenSq);
                    return new Vector3D(x / len, y / len, z / len);
                }
            }
            return new Vector3D(1, 0, 0);
        }
    }
}
