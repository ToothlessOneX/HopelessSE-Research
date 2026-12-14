using System;
using System.Collections.Generic;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  COMMISSIONING - making a grid that just spawned actually work
    //
    //  WHY THIS EXISTS, and it is a bug report rather than a design note.
    //
    //  A subscriber reported that ships from a large faction pack (ACI)
    //  "spawn dead in space". They were right, and the cause was not in
    //  that pack: this mod spawned prefabs and then did NOTHING to them.
    //
    //  Modular Encounters Systems does a pile of work after a prefab
    //  appears, and one tag does most of it: ReplenishSystems. It puts
    //  uranium in reactors, ammunition in guns, gas in tanks, turns the
    //  blocks on and hands the grid to a faction. All 160 of ACI's spawn
    //  groups set it. This mod ignored it, so what arrived was a hull
    //  with no fuel, no ammunition and no owner - which is exactly what
    //  "dead in space" looks like.
    //
    //  It went unnoticed for a long time because this mod's OWN content
    //  hides it almost perfectly. Its wrecks are supposed to be dead. Its
    //  stations do not need to fly. Its aircraft are flown by the mod
    //  itself, with forces or with velocity, whether or not anything on
    //  board is powered. A combat faction pack has none of those excuses.
    //
    //  WHAT IS DELIBERATELY NOT PROVISIONED. Wrecks, derelicts, ruins and
    //  crash sites. A looted hulk that arrives full of uranium and
    //  ammunition is not salvage, it is a vending machine, and the whole
    //  point of finding one is that somebody else got there first.
    //
    //  ---------------------------------------------------------------
    //
    //  WHICH WAY IS FORWARD, the second half of this file, and the same
    //  kind of problem: a thing that spawned and then did not work.
    //
    //  Reported alongside the first: "a rescue rover driving backwards
    //  off a cliff". A suspension's PropulsionOverride is signed against
    //  the WHEEL, not against the grid, and a prefab's WorldMatrix
    //  Forward is whatever its author happened to build towards. So for
    //  some vehicles positive propulsion drives them at their nose and
    //  for others it drives them at their tail - and the steering, which
    //  aims the NOSE down the heading, then walks them backwards along
    //  the exact route they were given.
    //
    //  This cannot be read off the blocks reliably. So it is MEASURED:
    //  drive, watch which way the vehicle actually went, and if it went
    //  the wrong way, flip that grid's sign and remember it. Same
    //  discipline as the personnel walker and the aerodynamic flight
    //  model - when the game will not tell you, find out.
    //  ---------------------------------------------------------------
    //
    //  AND THE THIRD THING, which generalises the second: A ROLE NEEDS THE
    //  RIGHT EQUIPMENT TO BE BELIEVABLE.
    //
    //  The same subscriber log showed a WardenGroundPatrol fielding a
    //  "Rescue Rover 1". It is a legitimate vanilla rover and it is on the
    //  rule's own prefab list, so nothing was broken - but a rescue rover
    //  has no weapons and no business being the law.
    //
    //  So each role states what a hull must actually HAVE before it can
    //  fill it. A patrol needs a gun. A freighter needs somewhere to put
    //  cargo. A crewed vessel needs a seat. This is checked against the
    //  prefab's real block list on every load, which means it is
    //  RETROACTIVE and self-correcting: install a ship pack with armed
    //  rovers and the warden patrols quietly stop using the rescue rover,
    //  because something better now exists. Remove the pack and the
    //  fallback comes back rather than the rule going silent.
    //
    //  AND IF NOTHING FITS, THE RULE GOES QUIET. That is a correction to
    //  the first version of this, which dropped the requirement instead
    //  and let the rule field the unsuitable hull anyway. It was put
    //  plainly: "a warden without weapons chasing you has no purpose the
    //  same as a ship with no cargo has no space for cargo transport."
    //
    //  Exactly so. These needs are not preferences, they are what makes
    //  the encounter mean anything - a patrol that cannot shoot is not a
    //  patrol, it is a prop that follows you around. A rule with nothing
    //  suitable is marked unavailable and says why in the log, which is
    //  the same thing this mod already does for a rule whose prefabs are
    //  all gated out.
    // ==================================================================

    /// <summary>Something a hull must have for a role to be believable.</summary>
    public enum RoleNeed
    {
        /// <summary>A gun of some kind. Patrols, raiders, escorts.</summary>
        Weapons = 0,

        /// <summary>Somewhere to put cargo. Haulers, convoys, traders.</summary>
        Cargo,

        /// <summary>A seat or cockpit. Anything with a pilot.</summary>
        Seat,

        /// <summary>Thrust or wheels. Anything that is supposed to move.</summary>
        Mobility
    }

    /// <summary>What one hull actually has. Filled by the impure side.</summary>
    public struct HullKit
    {
        public bool HasWeapons;
        public bool HasCargo;
        public bool HasSeat;
        public bool CanMove;
    }

    public static class RoleKit
    {
        /// <summary>
        /// What a rule's name says it needs.
        ///
        /// Read off the NAME, like the provision level, and for the same
        /// reason: it is this mod's own vocabulary, it is stable, and it
        /// applies to imported rules too without anybody hand-tagging four
        /// hundred of them.
        /// </summary>
        public static List<RoleNeed> NeedsFor(string ruleName, bool station)
        {
            var needs = new List<RoleNeed>();
            string n = (ruleName ?? "").ToLowerInvariant();

            // Scenery needs nothing. A wreck with no seat is a wreck.
            string[] scenery = { "wreck", "derelict", "ruin", "crash", "abandoned",
                                 "frozen", "stranded", "salvage", "debris" };
            for (int i = 0; i < scenery.Length; i++)
                if (n.IndexOf(scenery[i], StringComparison.Ordinal) >= 0) return needs;

            string[] armed = { "warden", "patrol", "raider", "pirate", "fighter",
                               "interceptor", "hunter", "escort", "guard", "gunship",
                               "warship", "destroyer", "corvette", "frigate", "combat",
                               "strike", "siege", "militar", "garrison", "reprisal",
                               "wingman", "skirmish", "fleet" };
            for (int i = 0; i < armed.Length; i++)
                if (n.IndexOf(armed[i], StringComparison.Ordinal) >= 0)
                { needs.Add(RoleNeed.Weapons); break; }

            string[] hauling = { "haul", "cargo", "freight", "convoy", "transport",
                                 "supply", "trader", "merchant", "smuggler", "barge" };
            for (int i = 0; i < hauling.Length; i++)
                if (n.IndexOf(hauling[i], StringComparison.Ordinal) >= 0)
                { needs.Add(RoleNeed.Cargo); break; }

            // Anything that is not a building has to be able to move. This
            // is the check that would have caught a station prefab being
            // used as traffic.
            if (!station) needs.Add(RoleNeed.Mobility);

            return needs;
        }

        /// <summary>Does this hull meet a need?</summary>
        public static bool Meets(HullKit hull, RoleNeed need)
        {
            switch (need)
            {
                case RoleNeed.Weapons: return hull.HasWeapons;
                case RoleNeed.Cargo: return hull.HasCargo;
                case RoleNeed.Seat: return hull.HasSeat;
                case RoleNeed.Mobility: return hull.CanMove;
                default: return true;
            }
        }

        /// <summary>Does this hull meet every need on the list?</summary>
        public static bool Fits(HullKit hull, List<RoleNeed> needs)
        {
            if (needs == null) return true;
            for (int i = 0; i < needs.Count; i++)
                if (!Meets(hull, needs[i])) return false;
            return true;
        }

        /// <summary>
        /// Which hulls a role should keep. Returns the indices to KEEP.
        ///
        /// An EMPTY result is a real answer and means "nothing in this
        /// world can fill this role" - the caller mutes the rule rather
        /// than fielding something unsuitable. See the header: a patrol
        /// that cannot shoot is not a patrol.
        /// </summary>
        public static List<int> Keep(List<RoleNeed> needs, IList<HullKit> hulls)
        {
            var keep = new List<int>();
            if (hulls == null || hulls.Count == 0) return keep;

            for (int i = 0; i < hulls.Count; i++)
                if (Fits(hulls[i], needs)) keep.Add(i);

            return keep;
        }

        /// <summary>
        /// The need that no hull could satisfy, for the log line. Returns
        /// -1 when they all could, so the caller can name the actual
        /// problem instead of saying "something did not fit".
        /// </summary>
        public static int FirstUnmeetable(List<RoleNeed> needs, IList<HullKit> hulls)
        {
            if (needs == null || hulls == null) return -1;

            for (int i = 0; i < needs.Count; i++)
            {
                bool any = false;
                for (int h = 0; h < hulls.Count; h++)
                    if (Meets(hulls[h], needs[i])) { any = true; break; }

                if (!any) return i;
            }
            return -1;
        }
    }

    /// <summary>How much of a working vehicle a rule wants.</summary>
    public enum ProvisionLevel
    {
        /// <summary>
        /// Nothing at all. Wrecks, derelicts, ruins, crash sites - grids
        /// whose whole point is that they do not work.
        /// </summary>
        None = 0,

        /// <summary>
        /// Power and ownership, no weapons. A civilian hauler that should
        /// run its lights and be somebody's property, but does not need a
        /// magazine in anything.
        /// </summary>
        Power,

        /// <summary>
        /// Power, ownership and ammunition. Anything expected to defend
        /// itself. This is the default for an owned combat rule and the
        /// setting that MES's ReplenishSystems corresponds to.
        /// </summary>
        Armed
    }

    /// <summary>What one grid should be given.</summary>
    public class ProvisionPlan
    {
        /// <summary>Switch every functional block on.</summary>
        public bool EnableBlocks = true;

        /// <summary>Kilograms of uranium per reactor. 0 for none.</summary>
        public double UraniumPerReactor;

        /// <summary>Magazines per weapon. 0 for none.</summary>
        public int MagazinesPerWeapon;

        /// <summary>Put batteries on Auto rather than leaving them idle.</summary>
        public bool WakeBatteries = true;

        /// <summary>Hand the grid to the rule's faction.</summary>
        public bool AssignOwner = true;

        public ProvisionPlan() { }

        /// <summary>Nothing is done at all.</summary>
        public bool IsNothing
        {
            get
            {
                return !EnableBlocks && !WakeBatteries && !AssignOwner &&
                       UraniumPerReactor <= 0.0 && MagazinesPerWeapon <= 0;
            }
        }
    }

    public static class Provision
    {
        /// <summary>
        /// Uranium per reactor, in kilograms.
        ///
        /// Generous enough that a patrol does not go dark mid-encounter,
        /// mean enough that killing one is not a uranium windfall. A large
        /// reactor burns roughly 0.04 kg/s at full load, so 50 kg is about
        /// twenty minutes of hard running - longer than most encounters
        /// live.
        /// </summary>
        public const double UraniumKilograms = 50.0;

        /// <summary>
        /// Magazines per weapon.
        ///
        /// Four, not full. A turret with a full magazine rack is a turret
        /// that never stops, and the salvage from killing one should be
        /// worth having rather than worth a fortune.
        /// </summary>
        public const int Magazines = 4;

        /// <summary>
        /// What a level actually means. Null is never returned.
        /// </summary>
        public static ProvisionPlan PlanFor(ProvisionLevel level)
        {
            switch (level)
            {
                case ProvisionLevel.None:
                    return new ProvisionPlan
                    {
                        EnableBlocks = false,
                        WakeBatteries = false,
                        AssignOwner = false,
                        UraniumPerReactor = 0.0,
                        MagazinesPerWeapon = 0
                    };

                case ProvisionLevel.Power:
                    return new ProvisionPlan
                    {
                        EnableBlocks = true,
                        WakeBatteries = true,
                        AssignOwner = true,
                        UraniumPerReactor = UraniumKilograms,
                        MagazinesPerWeapon = 0
                    };

                default:
                    return new ProvisionPlan
                    {
                        EnableBlocks = true,
                        WakeBatteries = true,
                        AssignOwner = true,
                        UraniumPerReactor = UraniumKilograms,
                        MagazinesPerWeapon = Magazines
                    };
            }
        }

        /// <summary>
        /// The level a rule should get when its config does not say.
        ///
        /// The FIRST version of this derived it from ownership - a rule
        /// with a faction is somebody's working vehicle, one without is
        /// scrap. That is a tidy idea and it is wrong: checked against the
        /// shipped config, 57 of 76 rules name no faction, and they
        /// include RAIDER, INTERCEPTOR, WarFighterA and PlanetaryTransport.
        /// Ownership does not mean what it looked like it meant.
        ///
        /// So the words are what decide it. This mod names its scenery -
        /// wreck, ruin, crashed, stranded, frozen - and that vocabulary is
        /// stable because it is the mod's own.
        /// </summary>
        public static ProvisionLevel DefaultFor(string ruleName, bool looksArmed)
        {
            string name = (ruleName ?? "").ToLowerInvariant();

            // Scenery, whoever owns it. A looted hulk that arrives full of
            // uranium is not salvage, it is a vending machine.
            string[] scenery =
            {
                "wreck", "derelict", "ruin", "crash", "abandoned",
                "frozen", "stranded", "salvage", "debris"
            };

            for (int i = 0; i < scenery.Length; i++)
                if (name.IndexOf(scenery[i], StringComparison.Ordinal) >= 0)
                    return ProvisionLevel.None;

            return looksArmed ? ProvisionLevel.Armed : ProvisionLevel.Power;
        }

        // ---- which way is forward ------------------------------------

        /// <summary>Not yet known.</summary>
        public const int DirectionUnknown = 0;

        /// <summary>
        /// Ticks of driving the wrong way before the sign is flipped.
        ///
        /// Two, not one. A rover briefly moving backwards is normal - it
        /// is on a slope, it has been shoved, it is bouncing off a rock -
        /// and flipping on the first bad reading gives a vehicle that
        /// oscillates instead of one that drives.
        /// </summary>
        public const int FlipAfter = 2;

        /// <summary>
        /// Speed below which a reading tells us nothing. A stationary
        /// rover is not evidence of anything, and treating it as evidence
        /// is how a stuck vehicle flips its sign back and forth forever.
        /// </summary>
        public const double MeaningfulSpeed = 1.5;

        /// <summary>
        /// Work out which way this vehicle drives.
        ///
        /// direction is +1, -1, or 0 for not yet known. alongSpeed is the
        /// vehicle's speed measured ALONG the heading it was asked to
        /// take, so a negative number means it is going the wrong way.
        ///
        /// Returns the direction to use next tick; wrongTicks is carried
        /// by the caller between calls.
        /// </summary>
        public static int ResolveDirection(int direction, double alongSpeed,
                                           double targetSpeed, ref int wrongTicks)
        {
            if (direction == 0) direction = 1;          // assume, then check

            if (double.IsNaN(alongSpeed) || targetSpeed <= 0.0) return direction;

            // Not moving enough to prove anything either way.
            if (Math.Abs(alongSpeed) < MeaningfulSpeed)
            {
                return direction;
            }

            if (alongSpeed > 0.0)
            {
                // Going the right way. Whatever we are doing is correct,
                // and any accumulated suspicion was a slope or a shove.
                wrongTicks = 0;
                return direction;
            }

            // Going backwards, meaningfully.
            wrongTicks++;
            if (wrongTicks < FlipAfter) return direction;

            wrongTicks = 0;
            return -direction;
        }
    }
}
