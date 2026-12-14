using System;
using System.Collections.Generic;
using System.Text;
using VRageMath;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    // PERSONNEL - who is standing there, and what they are doing
    // ==================================================================
    //
    // Before this file, a staffed encounter meant N identical astronauts
    // scattered round a hull, doing nothing, counted only as witnesses.
    // That is enough to make a station look occupied from a distance and
    // nothing at all up close.
    //
    // This gives each one a ROLE, a NAME, and a JOB OF WORK: a cycle of
    // tasks with somewhere to stand for each. A storekeeper minds a
    // counter, checks stock, cashes up. A miner works the face, hauls
    // ore, checks the drill. A dealer loiters, meets somebody, and moves
    // on.
    //
    // THE HONEST PART, up front. Vanilla Space Engineers ships exactly
    // two humanoid agents and one behaviour tree, and that tree is not
    // ours. Everything in THIS file is decided by this mod: who they
    // are, where they should be, what they should be doing and what it
    // means when you rob them in front of them. Whether the game will
    // let us WALK them to the next post is a separate question, answered
    // by GameBridge and by the stall detector in the director - not
    // here. This file is pure and would produce the same roster on a
    // machine with no game installed.
    //
    // WHY ROLES HAVE TEETH
    //
    // A role that only changes a label is a costume. These change rules:
    //
    //     a storekeeper is who you are trading WITH. Kill one and the
    //     counter is unattended until somebody replaces them.
    //
    //     a witness is not a witness. Security and soldiers are paid to
    //     notice; a dealer has every reason not to have seen anything.
    //     Robbing a place in front of the wrong person costs more, and
    //     in front of the right person costs nothing.
    //
    // Each hook can be switched off on its own in the config, because
    // teeth that surprise a server owner are worse than no teeth.

    /// <summary>What somebody at an encounter is there to do.</summary>
    public enum PersonnelRole
    {
        Civilian = 0,
        Storekeeper,
        Quartermaster,
        Dockhand,
        Engineer,
        Medic,
        Foreman,
        Miner,
        Prospector,
        Pilot,
        Security,
        Soldier,
        Mercenary,
        Dealer,
        Scavenger
    }

    /// <summary>One thing a role does, and where it does it.</summary>
    public struct RoleTask
    {
        /// <summary>What /hope staff prints. Lower case, no full stop.</summary>
        public string Label;

        /// <summary>How long they stay on it, seconds.</summary>
        public double Seconds;

        /// <summary>Metres from the encounter centre this happens at.</summary>
        public double Radius;

        /// <summary>
        /// Where around the hull, as a fraction of a turn from the
        /// encounter's forward. Two tasks with different bearings give a
        /// person somewhere to walk to.
        /// </summary>
        public double Bearing;

        public RoleTask(string label, double seconds, double radius, double bearing)
        {
            Label = label; Seconds = seconds; Radius = radius; Bearing = bearing;
        }
    }

    /// <summary>Everything a role is, independent of who is filling it.</summary>
    public class RoleProfile
    {
        public PersonnelRole Role;

        /// <summary>Displayed after the name: "Vela Ruiz, Storekeeper".</summary>
        public string Title = "";

        /// <summary>Carries a weapon. Cosmetic today; see the manual.</summary>
        public bool Armed;

        /// <summary>
        /// How much this person counts as a witness, against a plain
        /// civilian at 1.0.
        ///
        /// Zero is not a rounding error and not a bug: somebody whose own
        /// living depends on nobody asking questions does not report you.
        /// Robbing a syndicate post in front of its dealer is free. That
        /// is the single most interesting thing roles do.
        /// </summary>
        public double WitnessWeight = 1.0;

        /// <summary>Serves a counter: trade needs one of these alive.</summary>
        public bool Trades;

        /// <summary>Will buy hot goods. The crime system's fence.</summary>
        public bool Fences;

        /// <summary>
        /// Bot agents this role prefers, best first.
        ///
        /// The Hopeless* agents are shipped by this mod (Data/HopelessBots.sbc)
        /// and run this mod's own behaviour trees, which is what lets them walk
        /// the site on the game's navmesh instead of running vanilla's tree.
        /// The vanilla astronaut is kept as the LAST entry in every list, so a
        /// world where our definitions somehow failed to load still gets staff,
        /// just duller ones.
        /// </summary>
        public string[] Agents = new string[0];

        public RoleTask[] Tasks = new RoleTask[0];
    }

    /// <summary>One actual person, planned before anything is spawned.</summary>
    /// <summary>
    /// Whether to put another person on the books, and why not when not.
    /// </summary>
    public enum StaffCall
    {
        /// <summary>Hire: the post is short and nothing forbids it.</summary>
        Hire = 0,
        /// <summary>The site already has everybody its rule asks for.</summary>
        Staffed = 1,
        /// <summary>One was asked for too recently to ask again.</summary>
        CoolingDown = 2,
        /// <summary>This site has spent its whole hiring budget.</summary>
        BudgetSpent = 3
    }

    public class PersonRecord
    {
        public string Name = "";
        public PersonnelRole Role;

        /// <summary>Agent subtype to spawn them as.</summary>
        public string Agent = "";

        /// <summary>Index into the role's task list.</summary>
        public int TaskIndex;

        /// <summary>Elapsed seconds at which the current task ends.</summary>
        public double TaskEndsAtSeconds;

        /// <summary>Runtime entity id, 0 before spawn. Never serialized.</summary>
        public long AgentId;

        /// <summary>
        /// Elapsed seconds at which this person was last ASKED for, which
        /// is not the same as when one arrived. Runtime only. The hiring
        /// cooldown is measured from here, so a spawn that does not stick
        /// cannot be retried on every pass. 0 means "never asked".
        /// </summary>
        [System.Xml.Serialization.XmlIgnore] public double LastHireSeconds;

        /// <summary>
        /// How many keeper ticks in a row this person has failed to get
        /// closer to their post. The stall detector; see the director.
        /// </summary>
        public int StalledTicks;

        /// <summary>
        /// Distance to the post at the previous keeper tick, so progress
        /// can be measured rather than assumed. 0 means "not measured yet".
        /// </summary>
        public double LastDistanceToPost;

        /// <summary>True once the mod has given up walking this person.</summary>
        public bool WalkAbandoned;

        // ---- behaviour, runtime only ---------------------------------
        //
        // None of this is serialized. A person reloading a save comes back
        // at their post, weapon stowed and calm, which is the right
        // answer: the fight they were in ended when the world closed.

        /// <summary>What they are doing, from the shared decision machine.</summary>
        public BehaviourState State = BehaviourState.Work;

        /// <summary>Elapsed seconds at which that state was entered.</summary>
        public double StateSince;

        /// <summary>Their gun, if their role carries one. Null if not.</summary>
        public GunState Gun;

        /// <summary>Entity id of whoever last shot them, or 0.</summary>
        public long Attacker;

        /// <summary>Elapsed seconds at which that happened.</summary>
        public double AttackedAt;

        /// <summary>Health fraction at the previous tick, so damage shows.</summary>
        public double LastHealth = 1.0;

        /// <summary>Plain words for /hope staff: what, and why.</summary>
        public string Doing = "";

        // ---- planned work, runtime only ------------------------------

        /// <summary>The planner's chosen action label, or empty for none.</summary>
        public string PlannedLabel = "";

        /// <summary>Animation trigger that came with it, or null.</summary>
        public string PlannedAnimation;

        /// <summary>
        /// The clip this person is CURRENTLY playing, so a looping state is
        /// not re-triggered every tick. Re-entering a loop restarts it, and
        /// a walk cycle that never gets past its first frame reads as a
        /// twitch. Not serialized - on reload the first tick sets it again.
        /// </summary>
        [System.Xml.Serialization.XmlIgnore] public string PlayingAnimation;

        /// <summary>
        /// The weapon-layer clip currently held, latched separately from
        /// PlannedAnimation because the two layers play AT THE SAME TIME.
        /// One latch for both would have each forgetting the other and
        /// re-firing its trigger every tick.
        /// </summary>
        [System.Xml.Serialization.XmlIgnore] public string PlayingWeapon;

        /// <summary>
        /// True while the gunnery brain owns the weapon layer.
        ///
        /// Both the planner and the gunnery brain put clips on that layer -
        /// low ready on post, an aim during a fight - and they are the same
        /// state machine. This says which of them is currently driving it,
        /// and the answer is always "the fight, while there is one". Not
        /// serialized: a save reloaded out of combat is out of combat.
        /// </summary>
        [System.Xml.Serialization.XmlIgnore] public bool WeaponInCombat;

        /// <summary>
        /// The send-off episode, if one is running. Not serialized: a save
        /// reloaded is a save where nobody is mid-gesture, and the roll for
        /// whoever is standing there is made again on the next tick.
        /// </summary>
        [System.Xml.Serialization.XmlIgnore] public SendOffState SendOff;

        /// <summary>The door this person picked to leave through, or 0 when
        /// the site has none. Chosen ONCE, while they are still gesturing,
        /// so the sphere query happens once per episode rather than once per
        /// tick per person per station.</summary>
        [System.Xml.Serialization.XmlIgnore] public long SendOffDoor;

        /// <summary>Where that door is.</summary>
        [System.Xml.Serialization.XmlIgnore] public Vector3D SendOffDoorAt;

        /// <summary>
        /// The planner action this person last took, by name, and the
        /// moment it finished.
        ///
        /// WITHOUT THESE TWO FIELDS THE PLANNER HAS AMNESIA. The director
        /// observes five things about a site - stock, whether the person is
        /// at their post, a threat, a player nearby, somebody hurt - and
        /// those are the only keys the world state has ever carried. The
        /// other six that the actions set - carrying, served, checked,
        /// tended, secure, safe - were false on every single replan, so
        /// nothing anybody did was ever recorded and the planner re-derived
        /// the cheapest route to the same permanently unsatisfied goal for
        /// as long as the world stayed open.
        ///
        /// What that looked like in play: a storekeeper at an empty counter
        /// cashed up forever, because 'balance' at 1.0/(1+6) outscores
        /// 'serve' at 3.0/(1+34); and a miner checked the drill forever off
        /// post, and ran the shift forever on it, and never once cut ore.
        ///
        /// Serialized, because a save reloaded an hour later should not have
        /// everybody repeat the job they had just finished.
        /// </summary>
        public string LastAction = "";

        /// <summary>Elapsed seconds at which LastAction finished. Negative
        /// infinity means "nothing remembered", which is the state a person
        /// spawns in.</summary>
        public double LastActionDoneAt = double.NegativeInfinity;

        /// <summary>
        /// True once this person's finished shift has been paid into the
        /// economy, so it cannot be paid twice.
        ///
        /// The shift-end test is "the clock has run out", and a clock that
        /// has run out stays run out. Every path that ends a shift pushes it
        /// forward today, so this is belt and braces - but the failure it
        /// prevents is a station whose stock climbs on its own every staff
        /// tick, which is a bug nobody would find by looking at the crew.
        /// Reset by Adopt, set by the director when it pays.
        /// </summary>
        public bool WorkSettled;

        /// <summary>Metres from the site centre that action happens at.</summary>
        public double PlannedRadius;

        /// <summary>Bearing round the site, as a fraction of a turn.</summary>
        public double PlannedBearing;

        public string Describe(RoleProfile profile)
        {
            // A planned label wins over the cycle's, because when planning
            // is on the cycle's index is stale - it is only kept so the
            // fallback still has somewhere to start from.
            string task = PlannedLabel.Length > 0
                ? PlannedLabel
                : (profile != null && profile.Tasks.Length > 0
                    ? profile.Tasks[TaskIndex % profile.Tasks.Length].Label
                    : "standing about");

            return Name + ", " + (profile == null ? Role.ToString() : profile.Title) +
                   " - " + task;
        }
    }

    public static class Personnel
    {
        // ---- the roles ---------------------------------------------------

        // The four agent families this mod ships, plus the vanilla fallback.
        //
        //   Keeper  stays at a post and greets whoever comes to it
        //   Worker  walks the site and works at consoles
        //   Guard   patrols, and closes on anybody it finds
        //   Pilot   walks to a cockpit and sits in it
        //
        // Each is defined twice, male and female, purely so a crew does not
        // look like a clone army.
        private static readonly string[] KeeperAgents =
            { "HopelessKeeper", "HopelessKeeperF", "Astronaut", "Female_Astronaut" };
        private static readonly string[] WorkerAgents =
            { "HopelessWorker", "HopelessWorkerF", "Astronaut", "Female_Astronaut" };
        private static readonly string[] GuardAgents =
            { "HopelessGuard", "HopelessGuardF", "Astronaut", "Female_Astronaut" };
        private static readonly string[] PilotAgents =
            { "HopelessPilot", "HopelessPilotF", "Astronaut", "Female_Astronaut" };

        // DECLARED AFTER the agent arrays, and it must stay that way. C# runs
        // static field initializers in declaration order, so building the
        // profiles first would hand every single role a null agent list -
        // which is exactly what happened the first time, and what the
        // harness caught.
        private static readonly Dictionary<PersonnelRole, RoleProfile> _profiles =
            Build();

        /// <summary>The profile for a role. Never null.</summary>
        public static RoleProfile Of(PersonnelRole role)
        {
            RoleProfile p;
            return _profiles.TryGetValue(role, out p) ? p : _profiles[PersonnelRole.Civilian];
        }

        /// <summary>Every role, in declaration order.</summary>
        public static PersonnelRole[] AllRoles
        {
            get { return (PersonnelRole[])Enum.GetValues(typeof(PersonnelRole)); }
        }

        private static Dictionary<PersonnelRole, RoleProfile> Build()
        {
            var d = new Dictionary<PersonnelRole, RoleProfile>();

            Add(d, PersonnelRole.Civilian, "Civilian", false, 1.0, false, false, WorkerAgents,
                T("walking somewhere", 70, 14, 0.10),
                T("standing about", 55, 9, 0.55),
                T("looking at the sky", 40, 12, 0.80));

            Add(d, PersonnelRole.Storekeeper, "Storekeeper", false, 1.5, true, false, KeeperAgents,
                T("minding the counter", 150, 5, 0.00),
                T("checking stock", 60, 11, 0.30),
                T("cashing up", 45, 6, 0.05));

            Add(d, PersonnelRole.Quartermaster, "Quartermaster", false, 1.5, true, false, KeeperAgents,
                T("counting the stores", 110, 8, 0.20),
                T("arguing over a manifest", 60, 12, 0.45),
                T("signing for a delivery", 50, 15, 0.70));

            Add(d, PersonnelRole.Dockhand, "Dockhand", false, 1.0, false, false, WorkerAgents,
                T("shifting crates", 80, 16, 0.65),
                T("waiting on the pad", 60, 20, 0.85),
                T("having a break", 70, 10, 0.35));

            Add(d, PersonnelRole.Engineer, "Engineer", false, 1.0, false, false, WorkerAgents,
                T("under a panel", 120, 7, 0.15),
                T("chasing a fault", 70, 18, 0.50),
                T("fetching a part", 50, 12, 0.90));

            Add(d, PersonnelRole.Medic, "Medic", false, 1.2, false, false, KeeperAgents,
                T("in the med bay", 130, 6, 0.25),
                T("doing the rounds", 70, 15, 0.60));

            Add(d, PersonnelRole.Foreman, "Foreman", false, 1.5, true, false, WorkerAgents,
                T("running the shift", 100, 10, 0.10),
                T("inspecting the face", 70, 22, 0.40),
                T("shouting at somebody", 45, 16, 0.70));

            Add(d, PersonnelRole.Miner, "Miner", false, 0.8, false, false, WorkerAgents,
                T("at the face", 140, 24, 0.45),
                T("hauling ore", 80, 16, 0.15),
                T("checking the drill", 55, 20, 0.75));

            Add(d, PersonnelRole.Prospector, "Prospector", false, 0.8, false, false, WorkerAgents,
                T("reading a scanner", 90, 28, 0.55),
                T("marking a seam", 70, 34, 0.20),
                T("walking the ridge", 100, 40, 0.85));

            Add(d, PersonnelRole.Pilot, "Pilot", false, 1.2, false, false, PilotAgents,
                T("at the helm", 200, 3, 0.00),
                T("walking round the hull", 70, 14, 0.50),
                T("waiting to fly", 90, 8, 0.25));

            Add(d, PersonnelRole.Security, "Security", true, 2.0, false, false, GuardAgents,
                T("on the checkpoint", 110, 12, 0.00),
                T("on patrol", 90, 22, 0.35),
                T("watching the dock", 80, 18, 0.70));

            Add(d, PersonnelRole.Soldier, "Soldier", true, 2.0, false, false, GuardAgents,
                T("holding a position", 120, 15, 0.20),
                T("sweeping the perimeter", 95, 30, 0.55),
                T("back at the muster", 70, 10, 0.90));

            // Mercenaries watch, and they will absolutely tell somebody -
            // for money. High weight, no counter, no fence.
            Add(d, PersonnelRole.Mercenary, "Mercenary", true, 1.8, false, false, GuardAgents,
                T("leaning on something", 90, 11, 0.30),
                T("watching the approach", 100, 20, 0.65),
                T("cleaning a weapon", 70, 8, 0.05));

            // The interesting one, and the reason roles were worth doing.
            //
            // A dealer's whole living depends on nobody asking questions,
            // so they report NOTHING - robbing a syndicate post in front
            // of its dealer costs no standing at all. They will also take
            // goods off your hands that nobody else will touch.
            //
            // And they DO serve a counter, because at a syndicate post
            // they are the counter. That pairs into something worth
            // playing: the person you must keep alive to trade there is
            // also the person who will never report you for anything.
            Add(d, PersonnelRole.Dealer, "Dealer", false, 0.0, true, true, KeeperAgents,
                T("loitering", 100, 13, 0.40),
                T("meeting somebody", 60, 19, 0.75),
                T("moving on", 45, 26, 0.95));

            Add(d, PersonnelRole.Scavenger, "Scavenger", false, 0.2, false, true, WorkerAgents,
                T("stripping a wreck", 130, 20, 0.50),
                T("sorting salvage", 80, 12, 0.15),
                T("dragging something heavy", 70, 25, 0.80));

            return d;
        }

        private static RoleTask T(string label, double seconds, double radius, double bearing)
        {
            return new RoleTask(label, seconds, radius, bearing);
        }

        private static void Add(Dictionary<PersonnelRole, RoleProfile> d, PersonnelRole role,
                                string title, bool armed, double witness,
                                bool trades, bool fences, string[] agents,
                                params RoleTask[] tasks)
        {
            d[role] = new RoleProfile
            {
                Role = role,
                Title = title,
                Armed = armed,
                WitnessWeight = witness,
                Trades = trades,
                Fences = fences,
                Agents = agents,
                Tasks = tasks
            };
        }

        // ---- who works where ---------------------------------------------

        /// <summary>
        /// The roles an encounter should be staffed with, most important
        /// first, chosen from the faction that owns it and what it is.
        ///
        /// Inference rather than a new config field, deliberately: it means
        /// a rule imported from somebody else's content pack gets a sensible
        /// crew without its author having written one.
        /// </summary>
        public static PersonnelRole[] RosterFor(string factionTag, bool isStation, bool isPirate)
        {
            string f = (factionTag ?? "").ToUpperInvariant();

            if (isPirate || f == "SPRT")
                return new[] { PersonnelRole.Mercenary, PersonnelRole.Scavenger,
                               PersonnelRole.Dealer, PersonnelRole.Mercenary,
                               PersonnelRole.Engineer };

            switch (f)
            {
                case "HTCU":    // Consolidated Haulage
                    return isStation
                        ? new[] { PersonnelRole.Storekeeper, PersonnelRole.Dockhand,
                                  PersonnelRole.Quartermaster, PersonnelRole.Civilian,
                                  PersonnelRole.Security, PersonnelRole.Engineer }
                        : new[] { PersonnelRole.Pilot, PersonnelRole.Dockhand,
                                  PersonnelRole.Civilian };

                case "HMGD":    // Deeprock Mining Guild
                    return isStation
                        ? new[] { PersonnelRole.Foreman, PersonnelRole.Miner,
                                  PersonnelRole.Quartermaster, PersonnelRole.Engineer,
                                  PersonnelRole.Miner, PersonnelRole.Medic }
                        : new[] { PersonnelRole.Prospector, PersonnelRole.Miner,
                                  PersonnelRole.Pilot };

                case "HWDN":    // Warden Contracts
                    return isStation
                        ? new[] { PersonnelRole.Security, PersonnelRole.Quartermaster,
                                  PersonnelRole.Soldier, PersonnelRole.Medic,
                                  PersonnelRole.Engineer, PersonnelRole.Soldier }
                        : new[] { PersonnelRole.Pilot, PersonnelRole.Soldier,
                                  PersonnelRole.Security };

                case "HSYN":    // Frontier Syndicate
                    return isStation
                        ? new[] { PersonnelRole.Dealer, PersonnelRole.Mercenary,
                                  PersonnelRole.Scavenger, PersonnelRole.Storekeeper,
                                  PersonnelRole.Civilian, PersonnelRole.Mercenary }
                        : new[] { PersonnelRole.Pilot, PersonnelRole.Mercenary,
                                  PersonnelRole.Dealer };

                default:
                    return isStation
                        ? new[] { PersonnelRole.Storekeeper, PersonnelRole.Civilian,
                                  PersonnelRole.Security, PersonnelRole.Dockhand,
                                  PersonnelRole.Engineer, PersonnelRole.Civilian }
                        : new[] { PersonnelRole.Pilot, PersonnelRole.Civilian,
                                  PersonnelRole.Security };
            }
        }

        // ---- planning a crew ---------------------------------------------

        /// <summary>
        /// Plan who staffs an encounter. Deterministic for a given seed, so
        /// the same station restaffs with the same people after a reload
        /// rather than turning over its entire workforce every restart.
        /// </summary>
        /// <summary>
        /// Should this site hire another body?
        ///
        /// THE SAFETY NET, and it exists because the thing it guards
        /// against actually happened. A crew member who does not read back
        /// as alive is replaced, and one bad reading meant a replacement
        /// every director tick for the rest of the save - hundreds of
        /// engineers standing around a trade post within an hour. That
        /// reading is fixed (see CharacterInfo.IsLiveStaff); this makes
        /// the NEXT wrong reading cost a handful of spawns instead of a
        /// world:
        ///
        ///   - never more bodies present than the rule asked for
        ///   - never two hires for the same post inside the cooldown
        ///   - never more hires at one site than its budget, ever
        ///
        /// A budget of zero or less means no budget, which is what a
        /// player who has turned the limit off is asking for. Counting the
        /// live bodies is the caller's job; this only decides.
        /// </summary>
        public static StaffCall Decide(int livePresent, int wanted,
                                       double secondsSinceLastHire, double cooldownSeconds,
                                       int hiresSoFar, int budget)
        {
            if (wanted <= 0) return StaffCall.Staffed;
            if (livePresent >= wanted) return StaffCall.Staffed;
            if (budget > 0 && hiresSoFar >= budget) return StaffCall.BudgetSpent;
            if (cooldownSeconds > 0.0 && secondsSinceLastHire < cooldownSeconds)
                return StaffCall.CoolingDown;
            return StaffCall.Hire;
        }

        public static List<PersonRecord> Plan(string factionTag, bool isStation, bool isPirate,
                                              int count, string[] agents,
                                              DeterministicRandom rng, double nowSeconds)
        {
            var crew = new List<PersonRecord>();
            if (count <= 0) return crew;

            var roster = RosterFor(factionTag, isStation, isPirate);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < count; i++)
            {
                // Walk the roster in order and then wrap, so the first
                // person hired is always the one that matters most - the
                // storekeeper, the foreman, the pilot.
                var role = roster[i % roster.Length];
                var profile = Of(role);

                string name = UniqueName(rng, used);

                var person = new PersonRecord
                {
                    Name = name,
                    Role = role,
                    // The role's OWN agent family, not a global list. A
                    // guard must run the guard tree; a pilot must run the
                    // one that knows how to sit down. The caller's list is
                    // only consulted when a rule names agents explicitly.
                    Agent = PickAgent(profile, agents, rng),
                    TaskIndex = profile.Tasks.Length == 0
                              ? 0 : rng.NextIndex(profile.Tasks.Length)
                };

                person.TaskEndsAtSeconds = nowSeconds + TaskSeconds(profile, person.TaskIndex, rng);
                crew.Add(person);
            }

            return crew;
        }

        /// <summary>
        /// Which agent to spawn this person as.
        ///
        /// A rule may name its own agents, and if it does they win - that is
        /// how somebody builds a station staffed by something this mod has
        /// never heard of. Otherwise the role picks from its own family, and
        /// the last entry in every family is the vanilla astronaut, so a
        /// world that failed to load our definitions still gets people.
        /// </summary>
        private static string PickAgent(RoleProfile profile, string[] ruleAgents,
                                        DeterministicRandom rng)
        {
            if (ruleAgents != null && ruleAgents.Length > 0)
                return ruleAgents[rng.NextIndex(ruleAgents.Length)];

            if (profile != null && profile.Agents.Length > 0)
                return profile.Agents[rng.NextIndex(profile.Agents.Length)];

            return "Astronaut";
        }

        /// <summary>
        /// The whole preference list for a role, best first, so the caller
        /// can fall down it when an agent turns out not to exist in this
        /// world. Never empty.
        /// </summary>
        public static string[] AgentsFor(PersonnelRole role)
        {
            var p = Of(role);
            return p.Agents.Length > 0 ? p.Agents : new[] { "Astronaut" };
        }

        /// <summary>
        /// Move a person on to their next task. Returns the new task's
        /// label, so a caller can log a shift change without re-reading the
        /// profile.
        /// </summary>
        public static string Advance(PersonRecord person, double nowSeconds, DeterministicRandom rng)
        {
            if (person == null) return "";

            var profile = Of(person.Role);
            if (profile.Tasks.Length == 0)
            {
                person.TaskEndsAtSeconds = nowSeconds + 60.0;
                return "standing about";
            }

            person.TaskIndex = (person.TaskIndex + 1) % profile.Tasks.Length;
            person.TaskEndsAtSeconds = nowSeconds + TaskSeconds(profile, person.TaskIndex, rng);

            // A new post is a new chance to get there. Somebody who could
            // not reach the last one is not condemned to never walk again.
            person.StalledTicks = 0;
            person.WalkAbandoned = false;

            return profile.Tasks[person.TaskIndex].Label;
        }

        /// <summary>
        /// Task length, jittered by a quarter either way so a crew does not
        /// change shift in perfect unison like a cuckoo clock.
        /// </summary>
        private static double TaskSeconds(RoleProfile profile, int index, DeterministicRandom rng)
        {
            if (profile.Tasks.Length == 0) return 60.0;
            double baseSeconds = profile.Tasks[index % profile.Tasks.Length].Seconds;
            return baseSeconds * (rng == null ? 1.0 : rng.Range(0.75, 1.25));
        }

        /// <summary>
        /// Where a person should be standing right now, relative to the
        /// encounter, given which way is up.
        ///
        /// The bearing is turned into a real direction against the local
        /// up-vector, so a station on a planet spreads its crew across the
        /// ground rather than through it.
        /// </summary>
        // ==============================================================
        //  PLANNED WORK
        //
        //  What was here before: TaskIndex = (TaskIndex + 1) % Tasks.Length.
        //  A round-robin. Convincing for about ten minutes, because it is
        //  the same ten minutes every time and nothing a player does
        //  changes it. A storekeeper whose shelves are empty goes on
        //  cashing up; a medic stands in the med bay while somebody bleeds
        //  outside.
        //
        //  Goap.cs replaces it with a search. Give an agent GOALS with
        //  weights and ACTIONS with preconditions and effects, and it
        //  works out a route between them. Nobody writes "if the shelf is
        //  low then fetch stock" anywhere - fetching is simply the only
        //  action whose effects reach the goal.
        //
        //  GEOMETRY TRAVELS ON THE ACTION. post_radius and post_bearing
        //  are ordinary state keys set by each action, so where a task
        //  happens is part of the action rather than a lookup table beside
        //  it. Goap.cs makes a point about not keeping a second table that
        //  can disagree with the first; this is that principle applied to
        //  the one piece of data it did not anticipate.
        //
        //  FIVE SETS, NOT FIFTEEN. Roles are grouped the way their bot
        //  agents already are - keeper, worker, guard, pilot, miner -
        //  because a quartermaster and a storekeeper want the same things
        //  in a different order, and fifteen near-identical action lists
        //  is fifteen places for them to drift apart.
        // ==============================================================

        /// <summary>State keys the planner reads and the director writes.</summary>
        public const string KeyStock = "stock";              // 0-100, station stock
        public const string KeyPlayerHere = "player_here";
        public const string KeyHurt = "hurt";                // somebody needs a medic
        public const string KeyThreat = "threat";            // armed stranger or heat
        public const string KeyAtPost = "at_post";
        public const string KeyCarrying = "carrying";
        public const string KeyServed = "served";
        public const string KeyChecked = "checked";
        public const string KeySecure = "secure";
        public const string KeyTended = "tended";
        public const string KeySafe = "safe";
        public const string KeyRadius = "post_radius";
        public const string KeyBearing = "post_bearing";     // degrees, 0-359

        /// <summary>
        /// The keys the DIRECTOR observes about a site, as opposed to the
        /// ones the planner's own actions set.
        ///
        /// The distinction matters exactly once, in RememberLastAction, and
        /// it matters absolutely: an observation must always beat a memory.
        /// A keeper who stocked the shelf two minutes ago and has since sold
        /// it empty is looking at an empty shelf, and no amount of
        /// remembering StockShelf may tell them otherwise.
        /// </summary>
        public static readonly string[] ObservedKeys =
        {
            KeyStock, KeyPlayerHere, KeyHurt, KeyThreat, KeyAtPost
        };

        /// <summary>Keys that carry geometry rather than truth about the
        /// world. They belong to the action, not to the site, and folding
        /// them back in would be meaningless.</summary>
        private static bool IsGeometryKey(string key)
        {
            return key == KeyRadius || key == KeyBearing;
        }

        private static bool IsObservedKey(string key)
        {
            for (int i = 0; i < ObservedKeys.Length; i++)
                if (ObservedKeys[i] == key) return true;
            return false;
        }

        /// <summary>
        /// Which action set a role uses. Grouped by what the job actually
        /// is rather than by title.
        /// </summary>
        /// <summary>
        /// Every trigger the keeper can possibly send, for the load-time
        /// probe. If the keeper can produce something this list omits, the
        /// check that reads it is a lie.
        /// </summary>
        public static List<string> AllAnimations()
        {
            return Animation.All();
        }

        /// <summary>
        /// True for a role that carries a weapon, which decides whether an
        /// UPPER clip is safe for them - it is not, because it would take
        /// the palms and fingers from vanilla's weapon pin and the gun would
        /// leave their hands.
        /// </summary>
        public static bool IsArmedRole(PersonnelRole role)
        {
            // Asked of the BEHAVIOUR profile, not the planner family. They
            // are different vocabularies - the planner has five families and
            // the gunnery brain has five armed profiles, and they overlap
            // only on "guard" and "pilot". Fight() resolves it exactly this
            // way, and the two must agree or somebody is handed a clip that
            // drops the weapon they are about to use.
            var behaviour = Behaviour.ForPersonnel(role);
            return behaviour != null && NpcGun.IsArmed(behaviour.Name);
        }

        public static string FamilyOf(PersonnelRole role)
        {
            switch (role)
            {
                case PersonnelRole.Storekeeper:
                case PersonnelRole.Quartermaster:
                case PersonnelRole.Dealer:
                    return "keeper";

                case PersonnelRole.Security:
                case PersonnelRole.Soldier:
                case PersonnelRole.Mercenary:
                    return "guard";

                case PersonnelRole.Pilot:
                    return "pilot";

                case PersonnelRole.Miner:
                case PersonnelRole.Prospector:
                case PersonnelRole.Foreman:
                case PersonnelRole.Scavenger:
                    return "miner";

                case PersonnelRole.Medic:
                    return "medic";

                default:
                    return "worker";
            }
        }

        private static GoapAction At(GoapAction a, int radius, int bearingDegrees)
        {
            return a.Sets(KeyRadius, radius).Sets(KeyBearing, bearingDegrees);
        }

        /// <summary>
        /// The action set for a family. Costs are seconds of work, which is
        /// what the goal weights are traded against.
        /// </summary>
        public static List<GoapAction> ActionsFor(string family)
        {
            var a = new List<GoapAction>();

            switch (family)
            {
                case "keeper":
                    a.Add(At(new GoapAction("WalkToCounter", 4f, "walking to the counter", "go_idle")
                            .SetsFlag(KeyAtPost), 5, 0));
                    a.Add(At(new GoapAction("WalkToStores", 6f, "going to the stores", "go_idle")
                            .SetsFlag(KeyAtPost, false), 14, 200));
                    a.Add(At(new GoapAction("LoadStock", 12f, "loading stock", "go_pickup")
                            .NeedsFlag(KeyAtPost, false)
                            .SetsFlag(KeyCarrying), 14, 200));
                    a.Add(At(new GoapAction("StockShelf", 10f, "stocking the shelf", "go_countersales")
                            .NeedsFlag(KeyAtPost).NeedsFlag(KeyCarrying)
                            .SetsFlag(KeyCarrying, false).Sets(KeyStock, 100), 6, 20));
                    a.Add(At(new GoapAction("MindCounter", 2f, "minding the counter", "go_countersales")
                            .NeedsFlag(KeyAtPost).Needs(KeyStock, Compare.Ge, 20)
                            .SetsFlag(KeyServed), 5, 0));
                    a.Add(At(new GoapAction("CashUp", 6f, "cashing up", "go_desknotes")
                            .NeedsFlag(KeyAtPost).NeedsFlag(KeyThreat, false)
                            .SetsFlag(KeyChecked), 6, 15));
                    // Nobody counts the takings in front of an armed
                    // stranger. They stand at the counter and watch them.
                    a.Add(At(new GoapAction("WatchThem", 4f, "watching a customer", "go_countersales")
                            .NeedsFlag(KeyThreat).SetsFlag(KeyAtPost).SetsFlag(KeySafe), 5, 0));
                    break;

                case "guard":
                    a.Add(At(new GoapAction("TakePost", 4f, "taking up a position", "go_idle")
                            .SetsFlag(KeyAtPost), 12, 0));
                    a.Add(At(new GoapAction("Patrol", 9f, "on patrol", "go_idle")
                            .SetsFlag(KeyAtPost, false).SetsFlag(KeyChecked), 24, 130));
                    a.Add(At(new GoapAction("WatchApproach", 8f, "watching the approach", "go_idle")
                            .NeedsFlag(KeyAtPost).SetsFlag(KeySecure), 18, 250));
                    a.Add(At(new GoapAction("StandOverThem", 6f, "keeping an eye on a visitor", "go_idle")
                            .NeedsFlag(KeyPlayerHere).SetsFlag(KeySecure).SetsFlag(KeyTended), 8, 30));
                    a.Add(At(new GoapAction("CheckWeapon", 7f, "cleaning a weapon", "go_idle")
                            .NeedsFlag(KeyAtPost).NeedsFlag(KeyThreat, false)
                            .SetsFlag(KeyTended), 8, 320));
                    break;

                case "medic":
                    a.Add(At(new GoapAction("ToMedBay", 4f, "heading to the med bay", "go_idle")
                            .SetsFlag(KeyAtPost), 6, 90));
                    a.Add(At(new GoapAction("Treat", 10f, "treating somebody", "go_pickup")
                            .NeedsFlag(KeyHurt).SetsFlag(KeyHurt, false).SetsFlag(KeyTended), 10, 45));
                    a.Add(At(new GoapAction("Rounds", 8f, "doing the rounds", "go_idle")
                            .SetsFlag(KeyAtPost, false).SetsFlag(KeyChecked), 16, 200));
                    a.Add(At(new GoapAction("StockMedBay", 9f, "restocking the med bay", "go_pickup")
                            .NeedsFlag(KeyAtPost).SetsFlag(KeyTended), 6, 90));
                    break;

                case "pilot":
                    a.Add(At(new GoapAction("ToHelm", 3f, "at the helm", "go_idle")
                            .NeedsFlag(KeyThreat, false).SetsFlag(KeyAtPost).SetsFlag(KeyTended), 3, 0));
                    a.Add(At(new GoapAction("WalkRound", 8f, "walking round the hull", "go_idle")
                            .SetsFlag(KeyAtPost, false).SetsFlag(KeyChecked), 14, 180));
                    a.Add(At(new GoapAction("Preflight", 7f, "running through the checks", "go_desknotes")
                            .NeedsFlag(KeyAtPost).SetsFlag(KeySecure), 8, 90));
                    break;

                case "miner":
                    a.Add(At(new GoapAction("ToFace", 6f, "going to the face", "go_idle")
                            .SetsFlag(KeyAtPost, false), 24, 160));
                    a.Add(At(new GoapAction("Cut", 14f, "at the face", "go_pickup")
                            .NeedsFlag(KeyAtPost, false).SetsFlag(KeyCarrying), 24, 160));
                    a.Add(At(new GoapAction("HaulOre", 8f, "hauling ore", "go_pickup")
                            .NeedsFlag(KeyCarrying)
                            .SetsFlag(KeyCarrying, false).Sets(KeyStock, 100).SetsFlag(KeyAtPost), 16, 40));
                    a.Add(At(new GoapAction("CheckDrill", 7f, "checking the drill", "go_desknotes")
                            .SetsFlag(KeyChecked), 20, 280));
                    a.Add(At(new GoapAction("RunTheShift", 5f, "running the shift", "go_idle")
                            .NeedsFlag(KeyAtPost).SetsFlag(KeyServed), 10, 10));
                    break;

                default:                                     // worker
                    // Every ordinary job needs the threat flag DOWN.
                    //
                    // The first version of this set gated only the tea
                    // break on it, which meant an unarmed dockhand went on
                    // stacking crates in the open while an armed stranger
                    // walked the pad - and PlanTest caught it by asking the
                    // one question that matters about a state key: does
                    // setting it change the plan? It did not. A key nothing
                    // consumes is a lie in the config.
                    a.Add(At(new GoapAction("ToWork", 4f, "getting to work", "go_idle")
                            .NeedsFlag(KeyThreat, false).SetsFlag(KeyAtPost), 12, 60));
                    a.Add(At(new GoapAction("ShiftCrates", 10f, "shifting crates", "go_pickup")
                            .NeedsFlag(KeyAtPost).NeedsFlag(KeyThreat, false)
                            .SetsFlag(KeyChecked), 16, 230));
                    a.Add(At(new GoapAction("UnderAPanel", 12f, "under a panel", "go_desknotes")
                            .NeedsFlag(KeyAtPost).NeedsFlag(KeyThreat, false)
                            .SetsFlag(KeyTended), 7, 300));
                    a.Add(At(new GoapAction("WaitOnPad", 6f, "waiting on the pad", "go_idle")
                            .NeedsFlag(KeyThreat, false)
                            .SetsFlag(KeyAtPost, false).SetsFlag(KeyServed), 20, 100));
                    a.Add(At(new GoapAction("Break", 7f, "having a break", "go_idle")
                            .NeedsFlag(KeyThreat, false).SetsFlag(KeyServed), 10, 340));

                    // And one thing they CAN do while it is up. An unarmed
                    // civilian getting out of the way is the correct
                    // response to an armed stranger, and it is the only
                    // action here whose precondition is the threat itself.
                    a.Add(At(new GoapAction("KeepClear", 5f, "keeping out of the way", "go_idle")
                            .NeedsFlag(KeyThreat)
                            .SetsFlag(KeyAtPost, false).SetsFlag(KeySafe), 6, 170));
                    break;
            }

            return a;
        }

        /// <summary>
        /// What a family is trying to bring about, best first.
        ///
        /// Goals are tried in list order and ties keep the earlier one, so
        /// this list IS the priority order - which is the one thing about a
        /// planner people expect to be able to read off the page.
        /// </summary>
        public static List<Goal> GoalsFor(string family)
        {
            var g = new List<Goal>();

            switch (family)
            {
                case "keeper":
                    // Serving comes first and it is the goal that makes the
                    // planner earn its place: with a full shelf it is a
                    // two-step walk, and with an empty one the SAME goal
                    // produces a supply run without anybody writing one.
                    g.Add(new Goal("safe", 4.0f).WantsFlag(KeySafe));
                    g.Add(new Goal("serve", 3.0f).WantsFlag(KeyServed));
                    g.Add(new Goal("balance", 1.0f).WantsFlag(KeyChecked));
                    break;

                case "guard":
                    g.Add(new Goal("secure", 3.0f).WantsFlag(KeySecure));
                    g.Add(new Goal("sweep", 1.5f).WantsFlag(KeyChecked));
                    g.Add(new Goal("upkeep", 0.7f).WantsFlag(KeyTended));
                    break;

                case "medic":
                    // Treating somebody outscores everything, which is the
                    // whole reason a medic is a separate family.
                    g.Add(new Goal("treat", 4.0f).WantsFlag(KeyTended));
                    g.Add(new Goal("rounds", 1.0f).WantsFlag(KeyChecked));
                    break;

                case "pilot":
                    g.Add(new Goal("ready", 2.0f).WantsFlag(KeyTended));
                    g.Add(new Goal("checks", 1.2f).WantsFlag(KeySecure));
                    g.Add(new Goal("walkround", 0.8f).WantsFlag(KeyChecked));
                    break;

                case "miner":
                    g.Add(new Goal("produce", 3.0f).WantsFlag(KeyServed));
                    g.Add(new Goal("maintain", 1.0f).WantsFlag(KeyChecked));
                    break;

                default:
                    // Safety first, and it only ever outranks the job
                    // because nothing else can be planned while a threat
                    // is up - the ordinary work actions all require it
                    // down, so this is a genuine ordering rather than a
                    // weight somebody tuned until it looked right.
                    g.Add(new Goal("safe", 5.0f).WantsFlag(KeySafe));
                    g.Add(new Goal("work", 2.0f).WantsFlag(KeyChecked));
                    g.Add(new Goal("upkeep", 1.2f).WantsFlag(KeyTended));
                    g.Add(new Goal("rest", 0.6f).WantsFlag(KeyServed));
                    break;
            }

            return g;
        }

        /// <summary>
        /// How long a shift on this action lasts, in seconds, before jitter.
        ///
        /// Cost is authored in seconds of work, and eight is the multiplier
        /// that turns a planner cost into a length of time somebody stands
        /// there doing it. The floor stops a two-cost action from being over
        /// before the animation has played a full cycle.
        ///
        /// Named because two things need it now. Adopt sets the clock from
        /// it, and the economy pays out against it - a keeper's hour at the
        /// shelf has to be worth the same hour to the shop, and it cannot be
        /// if the two are computed in different places.
        /// </summary>
        public static double WorkSeconds(GoapAction action)
        {
            if (action == null) return 0.0;
            double seconds = action.Cost * SecondsPerCost;
            return seconds < MinWorkSeconds ? MinWorkSeconds : seconds;
        }

        private const double SecondsPerCost = 8.0;
        private const double MinWorkSeconds = 20.0;

        /// <summary>
        /// Does finishing this action actually move goods?
        ///
        /// DERIVED FROM THE ACTION, not from a list beside it. An action
        /// moves goods if its own effects raise the stock key - which is
        /// exactly what StockShelf and HaulOre already declare, and exactly
        /// what any future action of that kind will declare, because that is
        /// how it tells the planner what it is for.
        ///
        /// A list would work today and be wrong the first time somebody adds
        /// an action and forgets the second place.
        /// </summary>
        public static bool MovesGoods(string family, string actionName)
        {
            if (string.IsNullOrEmpty(actionName)) return false;

            var actions = ActionsFor(family);
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null || a.Name != actionName) continue;

                for (int e = 0; e < a.Effects.Count; e++)
                    if (a.Effects[e].Key == KeyStock && a.Effects[e].Value > 0)
                        return true;
                return false;
            }
            return false;
        }

        /// <summary>
        /// What a finished shift is worth to the shop, in seconds of
        /// restocking.
        ///
        /// THIS IS THE HALF OF THE ECONOMY THAT WAS MISSING. The station's
        /// stock was already an input to the planner - empty the shelves and
        /// the keeper plans a supply run, which is the good half and has
        /// worked for a long time. What never existed was the return leg:
        /// StockShelf set the planner's own stock key and wrote nothing
        /// anywhere, so the shelf refilled on its timer whether or not a
        /// single person had touched it. Two people reading the design
        /// arrived at the same missing arrow within a day of each other,
        /// which is usually the point at which to stop defending it.
        ///
        /// The payment is the shift itself. A keeper who spent eighty
        /// seconds at the shelf is worth eighty seconds of that shop's own
        /// restock rate, so a slow line stays slow and a fast one stays
        /// fast - the crew change WHEN goods arrive, never what the author
        /// said the shop sells or how quickly.
        ///
        /// Zero when the action moves nothing, when the share is off, or
        /// when the name belongs to another family. The caller does not
        /// have to check any of those first.
        /// </summary>
        public static double RestockSecondsOf(string family, string actionName, double share)
        {
            if (share <= 0.0) return 0.0;
            if (!MovesGoods(family, actionName)) return 0.0;

            var actions = ActionsFor(family);
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a != null && a.Name == actionName)
                    return WorkSeconds(a) * share;
            }
            return 0.0;
        }

        /// <summary>
        /// Fold what this person last finished doing back into the world.
        ///
        /// THIS IS THE HALF OF GOAP THAT WAS MISSING. A planner's actions
        /// declare effects, and those effects are supposed to become facts;
        /// ours declared them and threw them away. Every goal flag was false
        /// on every replan, so the cheapest action that claimed to satisfy
        /// the cheapest goal won forever.
        ///
        /// The effects are read back out of ActionsFor, not copied into a
        /// table beside it. There is exactly one statement anywhere of what
        /// CashUp does, and it is the line that defines CashUp.
        ///
        /// THREE THINGS ARE DELIBERATELY NOT REMEMBERED:
        ///
        ///   Geometry. Radius and bearing belong to the action, not to the
        ///   site.
        ///
        ///   Anything the director observed. An observation always beats a
        ///   memory - see ObservedKeys.
        ///
        ///   An action still in progress. Memory starts when the work
        ///   finishes; a job half done is not a job done.
        ///
        /// And it EXPIRES. That is the whole reason a storekeeper ever cashes
        /// up twice: maintenance is periodic, not permanent, and a flag that
        /// never decayed would simply move the livelock to a different
        /// action - the one whose goal had not yet been satisfied once.
        ///
        /// Returns true when something was actually remembered, so a caller
        /// or a test can tell "nothing to remember" from "remembered
        /// nothing".
        /// </summary>
        public static bool RememberLastAction(WorldState w, string family,
                                              string lastAction, double doneAt,
                                              double now, double memorySeconds)
        {
            if (w == null) return false;
            if (string.IsNullOrEmpty(lastAction)) return false;
            if (memorySeconds <= 0.0) return false;

            // Not finished yet, or finished so long ago that nobody would
            // still count it as done.
            if (double.IsNegativeInfinity(doneAt)) return false;
            if (now < doneAt) return false;
            if (now - doneAt > memorySeconds) return false;

            var actions = ActionsFor(family);
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null || a.Name != lastAction) continue;

                bool wrote = false;
                for (int e = 0; e < a.Effects.Count; e++)
                {
                    var eff = a.Effects[e];
                    if (IsGeometryKey(eff.Key)) continue;
                    if (IsObservedKey(eff.Key)) continue;
                    w.Set(eff.Key, eff.Value);
                    wrote = true;
                }
                return wrote;
            }

            // An action name this family does not have. That is a rename
            // somewhere, or a person whose role changed under them, and
            // either way the honest answer is to remember nothing.
            return false;
        }

        /// <summary>
        /// Decide what this person does next, given what is true around
        /// them. Returns the action, or null when nothing can be planned -
        /// in which case the caller falls back to the old task cycle,
        /// which is why this can fail safely.
        /// </summary>
        public static GoapAction PlanNext(PersonRecord person, WorldState world)
        {
            if (person == null || world == null) return null;

            string family = FamilyOf(person.Role);
            var plan = GoapPlanner.Best(world, GoalsFor(family), ActionsFor(family));

            return plan != null && plan.Found ? plan.Current : null;
        }

        /// <summary>
        /// Put a planned action into effect on a person: the label /hope
        /// staff prints, where they stand, and how long they stay on it.
        /// </summary>
        public static string Adopt(PersonRecord person, GoapAction action,
                                   double nowSeconds, DeterministicRandom rng)
        {
            if (person == null || action == null) return "";

            person.PlannedLabel = action.Label ?? action.Name;

            // What this becomes a memory OF, once it finishes. The finish
            // time is TaskEndsAtSeconds, set at the bottom of this method.
            person.LastAction = action.Name;
            person.WorkSettled = false;

            // WHAT THE BODY DOES, as opposed to what the plan says.
            //
            // Every shipped action declares "go_idle" - the vanilla stand
            // - which is why twenty different jobs all looked like the
            // same person doing nothing. The clip now comes from what the
            // action IS, so a storekeeper works a counter and a guard
            // stands at low ready. An action that names its own clip
            // still wins, so this can be overridden per action without
            // touching the map.
            person.PlannedAnimation =
                (action.Animation != null && action.Animation != Animation.Idle)
                    ? action.Animation
                    : Animation.ForAction(action.Name, FamilyOf(person.Role),
                                          IsArmedRole(person.Role));
            person.PlannedRadius = 10.0;
            person.PlannedBearing = 0.0;

            // Geometry comes off the action's own effects rather than a
            // table beside it, so an action can never end up standing
            // somewhere its author did not write down.
            for (int i = 0; i < action.Effects.Count; i++)
            {
                var e = action.Effects[i];
                if (e.Key == KeyRadius) person.PlannedRadius = e.Value;
                else if (e.Key == KeyBearing) person.PlannedBearing = (e.Value % 360) / 360.0;
            }

            double seconds = WorkSeconds(action);
            person.TaskEndsAtSeconds = nowSeconds +
                seconds * (rng == null ? 1.0 : rng.Range(0.75, 1.25));
            person.LastActionDoneAt = person.TaskEndsAtSeconds;

            // A new post is a new chance to get there. Somebody who could
            // not reach the last one is not condemned to never walk again.
            person.StalledTicks = 0;
            person.WalkAbandoned = false;

            return person.PlannedLabel;
        }

        public static Vector3D PostOffset(PersonRecord person, Vector3D forward, Vector3D up)
        {
            if (person == null) return Vector3D.Zero;

            double radius, bearing;
            if (person.PlannedLabel.Length > 0)
            {
                radius = person.PlannedRadius;
                bearing = person.PlannedBearing;
            }
            else
            {
                var profile = Of(person.Role);
                if (profile.Tasks.Length == 0) return Vector3D.Zero;

                var task = profile.Tasks[person.TaskIndex % profile.Tasks.Length];
                radius = task.Radius;
                bearing = task.Bearing;
            }

            Vector3D u = up.LengthSquared() > 0.0001 ? Vector3D.Normalize(up) : Vector3D.Up;
            Vector3D f = Vector3D.Reject(forward, u);
            if (f.LengthSquared() < 0.0001) f = Vector3D.CalculatePerpendicularVector(u);
            f = Vector3D.Normalize(f);

            Vector3D right = Vector3D.Normalize(Vector3D.Cross(u, f));

            double angle = bearing * Math.PI * 2.0;
            Vector3D dir = f * Math.Cos(angle) + right * Math.Sin(angle);

            return dir * radius;
        }

        // ---- what the roles are worth ------------------------------------

        /// <summary>
        /// The witness weight of a crowd, as a multiple of the same number
        /// of plain civilians.
        ///
        /// A patrol of soldiers is worth twice its head count. A knot of
        /// dealers is worth nothing at all, and that is the point: WHERE
        /// you rob somebody matters as much as whether you were seen.
        /// </summary>
        public static double WitnessWeight(List<PersonRecord> crew)
        {
            if (crew == null || crew.Count == 0) return 0.0;

            double total = 0.0;
            for (int i = 0; i < crew.Count; i++)
            {
                if (crew[i] == null) continue;
                total += Of(crew[i].Role).WitnessWeight;
            }
            return total;
        }

        /// <summary>Is anybody here able to serve a counter?</summary>
        public static bool HasTrader(List<PersonRecord> crew)
        {
            if (crew == null) return false;
            for (int i = 0; i < crew.Count; i++)
                if (crew[i] != null && Of(crew[i].Role).Trades) return true;
            return false;
        }

        /// <summary>Is anybody here willing to take hot goods?</summary>
        public static bool HasFence(List<PersonRecord> crew)
        {
            if (crew == null) return false;
            for (int i = 0; i < crew.Count; i++)
                if (crew[i] != null && Of(crew[i].Role).Fences) return true;
            return false;
        }

        // ---- names -------------------------------------------------------
        //
        // ASCII only, because this text reaches the Steam workshop page and
        // the game's chat, and both have burned this mod before.

        private static readonly string[] First =
        {
            "Vela", "Ruzo", "Imre", "Sana", "Corin", "Dag", "Elsa", "Faruk",
            "Greta", "Halid", "Ines", "Jarl", "Kado", "Lira", "Mose", "Nadia",
            "Osk", "Petra", "Quill", "Rana", "Soren", "Tova", "Ubo", "Vim",
            "Wen", "Xola", "Yuri", "Zeta", "Bram", "Cato", "Dela", "Enno",
            "Fenn", "Gita", "Hoss", "Ilva", "Juno", "Kirs", "Lom", "Mira"
        };

        private static readonly string[] Last =
        {
            "Ruiz", "Vantt", "Okoro", "Sable", "Drexel", "Mbeki", "Novak", "Halloran",
            "Ferro", "Quist", "Bakhta", "Lindqvist", "Osei", "Marchetti", "Kolar",
            "Ibarra", "Tamm", "Vasquez", "Renner", "Solis", "Adeyemi", "Pike",
            "Grimaldi", "Nakamura", "Oduya", "Serrano", "Vance", "Whitlock",
            "Zorin", "Barlow", "Castellan", "Dorn", "Eskola", "Frayne", "Gallo",
            "Hovde", "Ismail", "Jerrick", "Kwan", "Lazar"
        };

        /// <summary>
        /// A name nobody else at this encounter already has. Falls back to
        /// numbering rather than looping forever, because a station with
        /// more staff than the pool has combinations is a config somebody
        /// is entitled to write.
        /// </summary>
        private static string UniqueName(DeterministicRandom rng, HashSet<string> used)
        {
            for (int attempt = 0; attempt < 24; attempt++)
            {
                string n = First[rng.NextIndex(First.Length)] + " " +
                           Last[rng.NextIndex(Last.Length)];
                if (used.Add(n)) return n;
            }

            for (int n = 2; ; n++)
            {
                string candidate = First[rng.NextIndex(First.Length)] + " " +
                                   Last[rng.NextIndex(Last.Length)] + " " + n;
                if (used.Add(candidate)) return candidate;
            }
        }

        // ---- reporting ---------------------------------------------------

        /// <summary>One block of who is where, for /hope staff.</summary>
        public static List<string> Describe(List<PersonRecord> crew)
        {
            var lines = new List<string>();
            if (crew == null || crew.Count == 0)
            {
                lines.Add("  nobody");
                return lines;
            }

            for (int i = 0; i < crew.Count; i++)
            {
                var p = crew[i];
                if (p == null) continue;

                var profile = Of(p.Role);
                string flags = "";
                if (p.AgentId == 0L) flags = "   [not spawned]";
                else if (p.WalkAbandoned) flags = "   [not walking]";

                lines.Add("    " + p.Describe(profile) + flags);
            }
            return lines;
        }
    }
}
