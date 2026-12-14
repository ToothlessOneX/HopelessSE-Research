using System;
using System.Collections.Generic;
using System.Globalization;
using VRageMath;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Behaviour - what a thing DOES, and why.
    //
    //  PURE. No game references, like Scheduler, Ledger and Personnel.
    //  Everything here can be run ten thousand times in a harness, which is
    //  the only reason it is safe to let it decide what an armed NPC does
    //  about a player.
    //
    //  WHAT THIS REPLACES. A rule used to hand a grid a heading and a speed
    //  once, at spawn, and nothing ever reconsidered. A freighter flew in a
    //  straight line until its lifetime ran out. A warden patrol flew in a
    //  straight line past the crime it was named after. A shopkeeper stood
    //  where it was put. That is not intelligence, it is a starting
    //  velocity, and it reads as one within about fifteen seconds.
    //
    //  ONE MACHINE FOR THREE KINDS OF THING, deliberately.
    //
    //  A freighter running from a gunship, a rover running from the same
    //  gunship, and a shopkeeper backing away from an armed stranger are
    //  the SAME DECISION. They differ in what carries it out - a velocity,
    //  a set of suspension overrides, a walk order - and not in the
    //  reasoning that produced it. Writing that reasoning three times would
    //  give three subtly different answers to one question, and two of them
    //  would be the ones nobody looked at again.
    //
    //  So: this file decides, and the keepers act. Ships, rovers and
    //  astronauts share the states, the profiles and the transitions, and
    //  the only thing that differs is which actuator reads the result.
    //
    //  WHAT IT IS NOT. There is no pathfinding here and no combat tactics.
    //  It picks a STATE and a heading; holding an altitude, avoiding a
    //  ridge and driving a suspension are the keepers' problems and they
    //  already solve them. Keeping the decision this small is what makes it
    //  testable, and a decision nobody can test should not be given a gun.
    // ==================================================================

    /// <summary>What a thing is currently doing. Persisted onto the grid.</summary>
    public enum BehaviourState
    {
        /// <summary>Nothing yet. Every grid starts here for one tick.</summary>
        Idle = 0,

        /// <summary>Going somewhere on purpose - a route, a cargo run.</summary>
        Travel = 1,

        /// <summary>Sweeping an area and coming back. Wardens, escorts.</summary>
        Patrol = 2,

        /// <summary>Doing the job: mining, surveying, minding a counter.</summary>
        Work = 3,

        /// <summary>Something was noticed. Going to look, not yet hostile.</summary>
        Investigate = 4,

        /// <summary>Closing on a target.</summary>
        Engage = 5,

        /// <summary>Leaving, fast, in the least interesting direction.</summary>
        Flee = 6,

        /// <summary>Going home - to a station, a post, a parking spot.</summary>
        Return = 7,

        /// <summary>Staying still and being uninteresting. Civilians, dealers.</summary>
        Hide = 8
    }

    /// <summary>
    /// How one role behaves. A small set of numbers rather than
    /// a script, because a script is a thing you have to read to predict and
    /// numbers can be tuned by somebody who has never opened this file.
    /// </summary>
    public class RoleBehaviour
    {
        public string Name = "";

        /// <summary>It has weapons and will use them.</summary>
        public bool Armed;

        /// <summary>Metres at which a player is NOTICED at all.</summary>
        public double AlertRange = 800.0;

        /// <summary>Metres at which an armed profile will close in.</summary>
        public double EngageRange = 400.0;

        /// <summary>
        /// Chance-shaped, 0 to 1: how likely this role is to go and look at
        /// something rather than carry on. A survey drone is curious; a
        /// bulk freighter on a schedule is not.
        /// </summary>
        public double Curiosity = 0.2;

        /// <summary>
        /// 0 to 1. Above 0.5 an armed profile closes on a player it dislikes
        /// rather than warning and holding.
        /// </summary>
        public double Aggression = 0.0;

        /// <summary>
        /// Hull fraction below which it breaks off and runs. 0 never runs -
        /// which is right for a missile and wrong for almost anything else.
        /// </summary>
        public double FleeBelowHull = 0.5;

        /// <summary>Runs from a player at all, armed or not.</summary>
        public bool Timid;

        /// <summary>
        /// Hunts players carrying heat. Wardens do; a mining barge does not,
        /// and a barge that did would be a warden with a drill.
        /// </summary>
        public bool HuntsCriminals;

        /// <summary>
        /// Avoids players carrying heat rather than being drawn to them.
        /// A smuggler does not want to be near whatever the wardens are
        /// coming for.
        /// </summary>
        public bool AvoidsCriminals;

        /// <summary>
        /// Standing at or below which this role treats a player as an enemy.
        /// SE reputation runs -1500 to +1500.
        ///
        /// NEGATIVE STANDING ONLY. However high this is set, a player at
        /// zero or better is not a target - see IsHostileTo. A role that is
        /// meant to shoot people it has no quarrel with says so with
        /// AttacksNeutrals instead.
        /// </summary>
        public int HostileBelowStanding = -500;

        /// <summary>
        /// This role attacks anybody, whatever their standing. Pirates, and
        /// nothing else: SPRT is hostile to every faction in the game's own
        /// data, so a pirate that waits for you to earn a bad reputation is
        /// not a pirate.
        /// </summary>
        public bool AttacksNeutrals;

        /// <summary>Metres it will wander from its post while working.</summary>
        public double WorkRadius = 40.0;

        /// <summary>Metres a patrol sweeps from its anchor.</summary>
        public double PatrolRadius = 1200.0;

        /// <summary>Fraction of the rule's speed used when not hurrying.</summary>
        public double CruiseFraction = 0.7;

        /// <summary>Seconds before a state is reconsidered on its own.</summary>
        public double AttentionSpan = 45.0;

        /// <summary>
        /// What this role does when nothing is happening.
        ///
        /// DECLARED, not inferred. The first version worked it out from
        /// whether the profile was armed and how big its work radius was,
        /// and a hauler - unarmed, with a default work radius nobody had
        /// thought about - rested as a WORKER and pottered in circles
        /// instead of hauling. Guessing an answer that could simply be
        /// stated is how you get a bug that reads as correct in every
        /// individual line.
        /// </summary>
        public BehaviourState Rest = BehaviourState.Travel;

        public RoleBehaviour() { }
    }

    /// <summary>
    /// What the world looks like from where this thing is standing. Filled
    /// in by the caller from GameBridge; nothing here goes and looks.
    /// </summary>
    public class BehaviourSense
    {
        /// <summary>Metres to the closest player, or a big number for none.</summary>
        public double PlayerRange = double.MaxValue;

        /// <summary>Direction to that player, unit length. Zero if none.</summary>
        public Vector3D ToPlayer;

        /// <summary>Crime heat the nearest player is carrying.</summary>
        public int PlayerHeat;

        /// <summary>That player's standing with THIS thing's faction.</summary>
        public int PlayerStanding;

        /// <summary>Whether that player is visibly armed - a warning sign.</summary>
        public bool PlayerArmed;

        /// <summary>Who they are, so the caller can look up their heat.</summary>
        public long PlayerIdentity;

        /// <summary>Remaining hull, 0 to 1. 1 when it cannot be measured.</summary>
        public double HullFraction = 1.0;

        /// <summary>Took damage within the last few seconds.</summary>
        public bool RecentlyDamaged;

        /// <summary>It has somewhere to go home to.</summary>
        public bool HasHome;

        /// <summary>Metres to that home.</summary>
        public double HomeRange = double.MaxValue;

        /// <summary>Direction home, unit length.</summary>
        public Vector3D ToHome;

        /// <summary>Seconds this thing has been in its current state.</summary>
        public double StateAge;

        /// <summary>A 0..1 roll, supplied so this file stays deterministic.</summary>
        public double Roll;

        public BehaviourSense() { }
    }

    /// <summary>What to do about it.</summary>
    public class BehaviourDecision
    {
        public BehaviourState State = BehaviourState.Idle;

        /// <summary>Fraction of the rule's speed. 0 means stop.</summary>
        public double SpeedFraction = 1.0;

        /// <summary>Unit heading, or zero to keep the current one.</summary>
        public Vector3D Heading;

        /// <summary>True when Heading should replace what the grid is doing.</summary>
        public bool Steer;

        /// <summary>
        /// Why, in plain words. Goes into the grid's own orders and into
        /// /hope whois, so a player asking "what is that thing doing" gets
        /// an answer rather than a state number.
        /// </summary>
        public string Reason = "";

        public BehaviourDecision() { }
    }

    public static class Behaviour
    {
        // ---- profiles ------------------------------------------------
        //
        // Declared AFTER nothing, but note the ordering trap that bit
        // Personnel.cs: a static field initialised from a method that reads
        // other static fields must come after them. This dictionary is
        // built from literals only, so it is safe wherever it sits - and it
        // is stated here so the next person does not have to rediscover it.

        private static readonly Dictionary<string, RoleBehaviour> _profiles =
            Build();

        /// <summary>
        /// The profile for a role, or a sane default. Never null: an unknown
        /// role behaving like a cautious civilian is a far better failure
        /// than an unknown role throwing inside a spawn callback.
        /// </summary>
        public static RoleBehaviour For(string role)
        {
            if (!string.IsNullOrEmpty(role))
            {
                RoleBehaviour found;
                if (_profiles.TryGetValue(role, out found)) return found;
            }
            return _profiles["civilian"];
        }

        /// <summary>
        /// The behaviour profile for a personnel role.
        ///
        /// Fifteen personnel roles map onto nine behaviour profiles, and
        /// that collapse is the point: a quartermaster, a dockhand and an
        /// engineer are three different JOBS and one behaviour - stay near
        /// your post, get on with it, back off if somebody dangerous turns
        /// up. What makes them read as different people is the tasks they
        /// perform, which Personnel.cs already owns.
        /// </summary>
        public static RoleBehaviour ForPersonnel(PersonnelRole role)
        {
            switch (role)
            {
                case PersonnelRole.Storekeeper:
                case PersonnelRole.Quartermaster:
                    return For("storekeeper");

                case PersonnelRole.Security:
                    return For("guard");

                case PersonnelRole.Soldier:
                    return For("soldier");

                case PersonnelRole.Mercenary:
                    return For("mercenary");

                case PersonnelRole.Dealer:
                    return For("dealer");

                case PersonnelRole.Pilot:
                    return For("pilot");

                case PersonnelRole.Miner:
                case PersonnelRole.Prospector:
                case PersonnelRole.Scavenger:
                    return For("miner");

                case PersonnelRole.Dockhand:
                case PersonnelRole.Engineer:
                case PersonnelRole.Medic:
                case PersonnelRole.Foreman:
                    return For("worker");

                default:
                    return For("civilian");
            }
        }

        /// <summary>Every profile name, for /hope behaviour and the docs.</summary>
        public static List<string> Names()
        {
            var names = new List<string>(_profiles.Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        private static Dictionary<string, RoleBehaviour> Build()
        {
            var d = new Dictionary<string, RoleBehaviour>(StringComparer.OrdinalIgnoreCase);

            // ---- haulage and trade: valuable, unarmed, and it knows it ----

            d["hauler"] = new RoleBehaviour
            {
                Name = "hauler",
                Rest = BehaviourState.Travel,
                Timid = true,
                AlertRange = 1200.0,
                Curiosity = 0.05,
                FleeBelowHull = 0.85,
                AvoidsCriminals = true,
                CruiseFraction = 0.8,
                AttentionSpan = 60.0
            };

            d["trader"] = new RoleBehaviour
            {
                Name = "trader",
                Rest = BehaviourState.Travel,
                Timid = true,
                AlertRange = 900.0,
                Curiosity = 0.15,        // a trader will look at a stranger once
                FleeBelowHull = 0.8,
                AvoidsCriminals = true,
                CruiseFraction = 0.7
            };

            // ---- mining and survey: busy, distractible, not brave --------

            d["miner"] = new RoleBehaviour
            {
                Name = "miner",
                Rest = BehaviourState.Work,
                Timid = true,
                AlertRange = 600.0,
                Curiosity = 0.25,
                FleeBelowHull = 0.75,
                WorkRadius = 300.0,
                CruiseFraction = 0.5
            };

            d["surveyor"] = new RoleBehaviour
            {
                Name = "surveyor",
                Rest = BehaviourState.Work,
                Timid = true,
                AlertRange = 700.0,
                Curiosity = 0.6,         // looking at things IS the job
                FleeBelowHull = 0.9,
                WorkRadius = 900.0,
                CruiseFraction = 0.45,
                AttentionSpan = 30.0
            };

            // ---- the law: comes towards trouble, which is the point ------

            d["warden"] = new RoleBehaviour
            {
                Name = "warden",
                Rest = BehaviourState.Patrol,
                Armed = true,
                AlertRange = 1600.0,
                EngageRange = 700.0,
                Curiosity = 0.75,
                Aggression = 0.4,        // warns before it closes
                FleeBelowHull = 0.3,
                HuntsCriminals = true,
                HostileBelowStanding = -400,
                PatrolRadius = 1800.0,
                CruiseFraction = 0.6
            };

            d["enforcer"] = new RoleBehaviour
            {
                Name = "enforcer",
                Rest = BehaviourState.Patrol,
                Armed = true,
                AlertRange = 1800.0,
                EngageRange = 900.0,
                Curiosity = 0.5,
                Aggression = 0.8,        // sent after somebody specific
                FleeBelowHull = 0.2,
                HuntsCriminals = true,
                HostileBelowStanding = -200,
                PatrolRadius = 2500.0,
                CruiseFraction = 0.9
            };

            d["escort"] = new RoleBehaviour
            {
                Name = "escort",
                Rest = BehaviourState.Patrol,
                Armed = true,
                AlertRange = 1400.0,
                EngageRange = 600.0,
                Curiosity = 0.3,         // it has something to stay near
                Aggression = 0.5,
                FleeBelowHull = 0.25,
                PatrolRadius = 500.0,    // stays close to what it guards
                CruiseFraction = 0.8
            };

            // ---- the other side -----------------------------------------

            d["raider"] = new RoleBehaviour
            {
                Name = "raider",
                Rest = BehaviourState.Patrol,
                Armed = true,
                AlertRange = 1500.0,
                EngageRange = 900.0,
                Curiosity = 0.7,
                Aggression = 0.9,
                FleeBelowHull = 0.35,    // pirates are not martyrs
                AttacksNeutrals = true,  // it is a pirate; standing is not the point
                PatrolRadius = 2000.0,
                CruiseFraction = 0.75
            };

            d["smuggler"] = new RoleBehaviour
            {
                Name = "smuggler",
                Rest = BehaviourState.Travel,
                Timid = true,
                AlertRange = 2000.0,     // watching hard, because it must
                Curiosity = 0.0,         // never goes to look at anything
                FleeBelowHull = 0.95,
                AvoidsCriminals = true,  // heat draws wardens, and it is nearby
                HostileBelowStanding = -1200,
                CruiseFraction = 0.95    // it is already going as fast as it dares
            };

            // ---- ground -------------------------------------------------

            d["convoy"] = new RoleBehaviour
            {
                Name = "convoy",
                Rest = BehaviourState.Travel,
                Timid = true,
                AlertRange = 700.0,
                Curiosity = 0.1,
                FleeBelowHull = 0.7,
                CruiseFraction = 0.6
            };

            d["crawler"] = new RoleBehaviour
            {
                Name = "crawler",
                Rest = BehaviourState.Work,
                Timid = true,
                AlertRange = 400.0,
                Curiosity = 0.15,
                FleeBelowHull = 0.6,
                WorkRadius = 200.0,
                CruiseFraction = 0.4     // loaded and slow
            };

            d["runner"] = new RoleBehaviour
            {
                Name = "runner",
                Rest = BehaviourState.Travel,
                Timid = true,
                AlertRange = 1100.0,
                Curiosity = 0.0,
                FleeBelowHull = 0.9,
                AvoidsCriminals = true,
                CruiseFraction = 0.9
            };

            // ---- people -------------------------------------------------
            //
            // Same machine, different actuator. A shopkeeper who backs away
            // from an armed stranger is running the identical transition a
            // freighter runs, at walking pace and over ten metres.

            d["storekeeper"] = new RoleBehaviour
            {
                Name = "storekeeper",
                Rest = BehaviourState.Work,
                Timid = true,
                AlertRange = 25.0,
                Curiosity = 0.1,
                FleeBelowHull = 0.9,
                WorkRadius = 6.0,        // stays behind the counter
                CruiseFraction = 0.4,
                AttentionSpan = 20.0
            };

            d["guard"] = new RoleBehaviour
            {
                Name = "guard",
                Rest = BehaviourState.Patrol,
                Armed = true,
                AlertRange = 60.0,
                EngageRange = 25.0,
                Curiosity = 0.6,
                Aggression = 0.5,
                FleeBelowHull = 0.25,
                HuntsCriminals = true,
                HostileBelowStanding = -300,
                PatrolRadius = 45.0,
                CruiseFraction = 0.5
            };

            d["soldier"] = new RoleBehaviour
            {
                Name = "soldier",
                Rest = BehaviourState.Patrol,
                Armed = true,
                AlertRange = 80.0,
                EngageRange = 40.0,
                Curiosity = 0.4,
                Aggression = 0.8,
                FleeBelowHull = 0.2,
                HostileBelowStanding = -100,
                PatrolRadius = 60.0,
                CruiseFraction = 0.7
            };

            d["mercenary"] = new RoleBehaviour
            {
                Name = "mercenary",
                Rest = BehaviourState.Patrol,
                Armed = true,
                AlertRange = 70.0,
                EngageRange = 35.0,
                Curiosity = 0.5,
                Aggression = 0.7,
                FleeBelowHull = 0.4,     // paid, not loyal

                // WAS 0, AND THAT WAS THE BUG. A syndicate station is
                // staffed with mercenaries, and at 0 - the standing this
                // mod starts every player on - "at or below" made every
                // one of them open fire on a customer who had done nothing.
                HostileBelowStanding = -100,
                PatrolRadius = 50.0,
                CruiseFraction = 0.6
            };

            d["worker"] = new RoleBehaviour
            {
                Name = "worker",
                Rest = BehaviourState.Work,
                Timid = true,
                AlertRange = 30.0,
                Curiosity = 0.3,
                FleeBelowHull = 0.95,
                WorkRadius = 25.0,
                CruiseFraction = 0.35,
                AttentionSpan = 25.0
            };

            d["civilian"] = new RoleBehaviour
            {
                Name = "civilian",
                Rest = BehaviourState.Work,
                Timid = true,
                AlertRange = 35.0,
                Curiosity = 0.35,
                FleeBelowHull = 1.0,     // runs at the first scratch
                AvoidsCriminals = true,
                WorkRadius = 30.0,
                CruiseFraction = 0.3,
                AttentionSpan = 20.0
            };

            d["dealer"] = new RoleBehaviour
            {
                Name = "dealer",
                Rest = BehaviourState.Work,
                Timid = true,
                AlertRange = 45.0,       // watching for the wrong company
                Curiosity = 0.0,
                FleeBelowHull = 1.0,
                AvoidsCriminals = false, // heat is the clientele
                WorkRadius = 10.0,
                CruiseFraction = 0.4
            };

            d["pilot"] = new RoleBehaviour
            {
                Name = "pilot",
                Rest = BehaviourState.Work,
                Timid = true,
                AlertRange = 40.0,
                Curiosity = 0.1,
                FleeBelowHull = 0.9,
                WorkRadius = 4.0,        // sits in the seat
                CruiseFraction = 0.3
            };

            return d;
        }

        // ---- the machine ---------------------------------------------

        /// <summary>
        /// Decide what to do, given who you are, what you were doing, and
        /// what you can see.
        ///
        /// Ordered by URGENCY, not by state, and that ordering is the whole
        /// design. Every tick asks the same questions in the same order:
        /// am I dying, is something dangerous near me, is something worth
        /// looking at, have I finished what I was doing. A state machine
        /// written as a switch on the current state answers those questions
        /// in a different order depending on what it happens to be doing,
        /// which is how you get a freighter that will not run because it is
        /// busy.
        /// </summary>
        public static BehaviourDecision Decide(RoleBehaviour p, BehaviourState current,
                                               BehaviourSense s)
        {
            // Guard FIRST. The first draft read p.CruiseFraction on the line
            // above this one and then checked p for null on the line below,
            // which throws - inside a spawn callback, where an exception
            // costs the whole encounter. Caught by the harness on its first
            // run, which is the entire argument for having one.
            if (p == null) return new BehaviourDecision();
            if (s == null)
                return new BehaviourDecision { State = current, SpeedFraction = p.CruiseFraction };

            var d = new BehaviourDecision { State = current, SpeedFraction = p.CruiseFraction };

            // Nonsense in, something usable out. These arrive from measured
            // world state - a range to a player who just despawned, a hull
            // fraction from a grid mid-deletion - and NaN propagates through
            // every comparison below as false, which silently means "calm".
            if (double.IsNaN(s.HullFraction) || double.IsInfinity(s.HullFraction))
                s.HullFraction = 1.0;
            if (double.IsNaN(s.PlayerRange)) s.PlayerRange = double.MaxValue;
            if (double.IsNaN(s.HomeRange) || s.HomeRange < 0.0) s.HomeRange = double.MaxValue;
            if (double.IsNaN(s.StateAge) || s.StateAge < 0.0) s.StateAge = 0.0;
            if (double.IsNaN(s.Roll)) s.Roll = 1.0;
            if (!s.ToPlayer.IsValid()) s.ToPlayer = Vector3D.Zero;
            if (!s.ToHome.IsValid()) { s.ToHome = Vector3D.Zero; s.HasHome = false; }

            bool seesPlayer = s.PlayerRange <= p.AlertRange && s.ToPlayer.LengthSquared() > 0.0001;
            bool hostile = seesPlayer && IsHostileTo(p, s);

            // ---- 1. am I dying? -------------------------------------
            //
            // First, always, and it overrides everything including orders.
            // A hull below its threshold runs, and an armed one runs too:
            // the difference between a warden and a raider is what they do
            // at full health, not whether either wants to die.
            if (s.HullFraction < p.FleeBelowHull && p.FleeBelowHull > 0.0)
            {
                d.State = BehaviourState.Flee;
                d.SpeedFraction = 1.0;
                d.Steer = true;
                d.Heading = AwayFrom(s, p);
                d.Reason = "hull at " + Pct(s.HullFraction) + ", breaking off";
                return d;
            }

            // ---- 2. am I being shot at? ------------------------------
            if (s.RecentlyDamaged)
            {
                if (p.Armed && s.HullFraction >= p.FleeBelowHull && seesPlayer)
                {
                    d.State = BehaviourState.Engage;
                    d.SpeedFraction = 1.0;
                    d.Steer = true;
                    d.Heading = Vector3D.Normalize(s.ToPlayer);
                    d.Reason = "under fire, closing";
                    return d;
                }

                d.State = BehaviourState.Flee;
                d.SpeedFraction = 1.0;
                d.Steer = true;
                d.Heading = AwayFrom(s, p);
                d.Reason = "under fire, running";
                return d;
            }

            // ---- 3. is there somebody I care about? ------------------
            if (seesPlayer)
            {
                // Armed and it dislikes them: close, or hold and watch.
                if (p.Armed && hostile)
                {
                    bool willClose = p.Aggression >= 0.5 || s.PlayerRange <= p.EngageRange;
                    if (willClose)
                    {
                        d.State = BehaviourState.Engage;
                        d.SpeedFraction = 1.0;
                        d.Steer = true;
                        d.Heading = Vector3D.Normalize(s.ToPlayer);
                        d.Reason = Why(p, s) + ", closing";
                        return d;
                    }

                    d.State = BehaviourState.Investigate;
                    d.SpeedFraction = p.CruiseFraction * 0.6;
                    d.Steer = true;
                    d.Heading = Vector3D.Normalize(s.ToPlayer);
                    d.Reason = Why(p, s) + ", moving to look";
                    return d;
                }

                // Timid and they are close, hostile, or trailing heat.
                if (p.Timid && (hostile || s.PlayerRange < p.AlertRange * 0.35 ||
                                (p.AvoidsCriminals && s.PlayerHeat > 0)))
                {
                    // A civilian with nowhere to go hides rather than
                    // sprinting into open ground, which is both more
                    // sensible and much less silly to watch.
                    if (p.WorkRadius <= 12.0 && !hostile)
                    {
                        d.State = BehaviourState.Hide;
                        d.SpeedFraction = 0.0;
                        d.Reason = "keeping still until they pass";
                        return d;
                    }

                    d.State = BehaviourState.Flee;
                    d.SpeedFraction = 1.0;
                    d.Steer = true;
                    d.Heading = AwayFrom(s, p);
                    d.Reason = hostile ? "keeping clear of an enemy"
                                       : (s.PlayerHeat > 0 ? "wants no part of that"
                                                           : "giving them room");
                    return d;
                }

                // Curious, and only when it has not just decided otherwise.
                if (s.Roll < p.Curiosity && current != BehaviourState.Investigate &&
                    s.StateAge > 5.0)
                {
                    d.State = BehaviourState.Investigate;
                    d.SpeedFraction = p.CruiseFraction;
                    d.Steer = true;
                    d.Heading = Vector3D.Normalize(s.ToPlayer);
                    d.Reason = "having a look";
                    return d;
                }
            }

            // ---- 4. nothing happening. Go back to the job. -----------
            //
            // A state that has run its course is REPLACED rather than left
            // to time out on its own. Without this an investigating patrol
            // investigates for ever, having long since lost whatever it was
            // looking at.
            bool bored = s.StateAge > p.AttentionSpan;

            if (current == BehaviourState.Engage || current == BehaviourState.Investigate ||
                current == BehaviourState.Flee || current == BehaviourState.Hide)
            {
                if (!bored)
                {
                    d.State = current;
                    d.Reason = "still " + Verb(current);
                    d.SpeedFraction = current == BehaviourState.Hide ? 0.0 : p.CruiseFraction;
                    return d;
                }

                // Far from home after a chase: go back.
                if (s.HasHome && s.HomeRange > p.PatrolRadius)
                {
                    d.State = BehaviourState.Return;
                    d.SpeedFraction = p.CruiseFraction;
                    d.Steer = true;
                    d.Heading = Vector3D.Normalize(s.ToHome);
                    d.Reason = "lost it, heading back";
                    return d;
                }

                d.State = Resting(p);
                d.Reason = "back to " + Verb(d.State);
                d.SpeedFraction = d.State == BehaviourState.Work
                    ? p.CruiseFraction * 0.5 : p.CruiseFraction;
                return d;
            }

            if (current == BehaviourState.Return)
            {
                if (s.HasHome && s.HomeRange > 150.0)
                {
                    d.State = BehaviourState.Return;
                    d.Steer = true;
                    d.Heading = Vector3D.Normalize(s.ToHome);
                    d.SpeedFraction = p.CruiseFraction;
                    d.Reason = "heading back";
                    return d;
                }

                d.State = Resting(p);
                d.Reason = "arrived, " + Verb(d.State);
                d.SpeedFraction = d.State == BehaviourState.Work
                    ? p.CruiseFraction * 0.5 : p.CruiseFraction;
                return d;
            }

            // Settled into the resting state for this role, and wandering
            // within it when the attention span runs out - a patrol that
            // flies one straight line for ever is the thing this replaced.
            var rest = Resting(p);
            d.State = rest;
            d.SpeedFraction = rest == BehaviourState.Work
                ? p.CruiseFraction * 0.5 : p.CruiseFraction;

            if (bored)
            {
                d.Steer = true;
                d.Heading = Vector3D.Zero;    // the caller rolls a new one
                d.Reason = "new leg";
            }
            else d.Reason = Verb(rest);

            return d;
        }

        /// <summary>What this role does when nothing is happening.</summary>
        public static BehaviourState Resting(RoleBehaviour p)
        {
            return p == null ? BehaviourState.Idle : p.Rest;
        }

        /// <summary>
        /// Whether this profile treats the nearest player as an enemy.
        ///
        /// Three separate reasons, and they are kept separate on purpose so
        /// the log can say WHICH: standing, a warrant, or simply being a
        /// pirate. Merging them into one boolean was the first draft and it
        /// made "why did that shoot me" unanswerable.
        /// </summary>
        public static bool IsHostileTo(RoleBehaviour p, BehaviourSense s)
        {
            if (p == null || s == null) return false;

            // A pirate needs no reason.
            if (p.AttacksNeutrals) return true;

            // A warrant is something the player DID, not who they are, and
            // it is the crime system's whole point: cross the heat
            // threshold and the law comes for you at any standing.
            if (p.HuntsCriminals && s.PlayerHeat > 0) return true;

            // NEUTRAL IS NOT A TARGET. Reported: "NPCs are attacking
            // players at 0 rep." They were. This mod starts every player
            // at 0 with its own factions, and a role whose threshold was
            // 0 or higher read "at or below" as hostile on sight. Nothing
            // that trades with you fires on a standing of zero or better,
            // whatever its threshold says.
            if (s.PlayerStanding >= 0) return false;

            return s.PlayerStanding <= p.HostileBelowStanding;
        }

        /// <summary>
        /// Does this faction tag shoot at anybody, whatever their standing?
        ///
        /// SPRT - Keen's own space pirates - is hostile to every faction in
        /// the game's data, and rules that borrow it inherit that. Written
        /// as a list scan because a rule may name several tags
        /// ("FCTR,SPRT") and one pirate in the list is enough.
        /// </summary>
        public static bool FactionAttacksNeutrals(string factionTag)
        {
            if (string.IsNullOrEmpty(factionTag)) return false;

            string[] parts = factionTag.Split(',');
            for (int i = 0; i < parts.Length; i++)
                if (string.Equals(parts[i].Trim(), "SPRT", StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static string Why(RoleBehaviour p, BehaviourSense s)
        {
            if (p.AttacksNeutrals) return "pirate";
            if (p.HuntsCriminals && s.PlayerHeat > 0) return "warrant outstanding";
            if (s.PlayerStanding < 0 && s.PlayerStanding <= p.HostileBelowStanding)
                return "standing " + s.PlayerStanding;
            return "unidentified contact";
        }

        /// <summary>
        /// Away from the threat, and HOME when there is one - a freighter
        /// that runs towards its own station is running somewhere useful,
        /// and one that runs into empty space is just a slower death.
        /// </summary>
        private static Vector3D AwayFrom(BehaviourSense s, RoleBehaviour p)
        {
            Vector3D away = s.ToPlayer.LengthSquared() > 0.0001
                ? -Vector3D.Normalize(s.ToPlayer)
                : Vector3D.Zero;

            if (s.HasHome && s.ToHome.LengthSquared() > 0.0001)
            {
                Vector3D home = Vector3D.Normalize(s.ToHome);

                // Only if home is not through the thing being fled.
                if (away.LengthSquared() < 0.0001 || Vector3D.Dot(home, away) > -0.2)
                    return Vector3D.Normalize(home + away * 0.5);
            }
            return away;
        }

        private static string Verb(BehaviourState s)
        {
            switch (s)
            {
                case BehaviourState.Travel: return "under way";
                case BehaviourState.Patrol: return "on patrol";
                case BehaviourState.Work: return "working";
                case BehaviourState.Investigate: return "investigating";
                case BehaviourState.Engage: return "engaging";
                case BehaviourState.Flee: return "running";
                case BehaviourState.Return: return "returning";
                case BehaviourState.Hide: return "lying low";
                default: return "idle";
            }
        }

        /// <summary>The state name as written into the grid's orders.</summary>
        public static string Tag(BehaviourState s)
        {
            return s.ToString();
        }

        /// <summary>Read a state back off a grid. Unknown text is Idle.</summary>
        public static BehaviourState Parse(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return BehaviourState.Idle;

            for (int i = 0; i <= (int)BehaviourState.Hide; i++)
            {
                var s = (BehaviourState)i;
                if (string.Equals(s.ToString(), tag, StringComparison.OrdinalIgnoreCase)) return s;
            }
            return BehaviourState.Idle;
        }

        private static string Pct(double f)
        {
            return (f * 100.0).ToString("F0", CultureInfo.InvariantCulture) + "%";
        }
    }
}
