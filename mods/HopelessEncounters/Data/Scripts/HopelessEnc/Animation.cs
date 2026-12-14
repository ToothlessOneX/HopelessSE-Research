using System;
using System.Collections.Generic;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Animation - which clip a person should be playing, and on which
    //  layer.
    //
    //  PURE. Every fact below was measured by the serig toolchain that
    //  authored the clips and is recorded in reference/serig-report.json,
    //  not inferred from the clip names.
    //
    //  THREE LAYERS, AND THE RULE THAT MATTERS.
    //
    //    body    the whole skeleton. Sitting, piloting, walking, writing -
    //            anything that changes where the character IS.
    //    upper   51 of 81 bones: spine, ribcage, neck, head, both arms,
    //            AND the palms, fingers and weapon pins.
    //    weapon  17 bones: spine, collarbones, upper arms, forearms. It
    //            deliberately stops at the wrists.
    //
    //  AN ARMED CHARACTER MUST NEVER PLAY AN UPPER CLIP. Vanilla pins a
    //  held gun with its own WeaponPin layer and closes the grip with
    //  SMLeftFingers / SMRightFingers, both declared BEFORE anything a mod
    //  appends - so a later Replace layer claiming the same palms and
    //  fingers wins, and the rifle stops being held. That is why the weapon
    //  mask stops at the wrists and why ForAction refuses to hand an armed
    //  person an upper clip.
    //
    //  LEAVING A CLIP IS NOT THE REVERSE OF STARTING ONE. A body clip finds
    //  its own way back to idle. A LAYERED clip holds its pose until told to
    //  stop, so upper and weapon each have their own stop trigger. They have
    //  to be separate: a trigger name is global to the controller - the
    //  engine walks every state machine - so one shared "stop" would mean a
    //  shopkeeper closing a till lowers every guard's rifle on the station.
    //
    //  WHAT A TRIGGER IS. A named transition with no conditions, which the
    //  engine takes only when asked for by name:
    //
    //      MyAnimationStateMachineTransition.Evaluate - "If no conditions
    //      are given and it has a name, it must be triggered manually."
    //
    //  And MyCharacter.PlayCharacterAnimation is NOT the route: it opens
    //  with "if (UseNewAnimationSystem) return;" and the astronaut is on the
    //  new system, so it is a silent no-op. The only way in is
    //  IMyCharacter.TriggerCharacterAnimationEvent.
    // ==================================================================

    /// <summary>Which bones a clip claims. Decides whether it can be played
    /// alongside another one, and how it is stopped.</summary>
    public enum AnimLayer
    {
        /// <summary>Not one of ours - the vanilla idle.</summary>
        None = 0,

        /// <summary>Whole skeleton. Ends on its own.</summary>
        Body = 1,

        /// <summary>Arms, hands and fingers. Holds until stop_working.
        /// Never safe on somebody carrying a weapon.</summary>
        Upper = 2,

        /// <summary>Spine and arms only, stopping at the wrists. Holds
        /// until stop_aiming. Safe with a gun - that is its whole point.</summary>
        Weapon = 3
    }

    /// <summary>What the keeper should do about a person's animation this
    /// tick. Four outcomes, because leaving a clip is not the reverse of
    /// starting one.</summary>
    public enum AnimAction
    {
        /// <summary>Nothing to send. Already in the right state.</summary>
        None = 0,

        /// <summary>Send this trigger.</summary>
        Play = 1,

        /// <summary>Send the layer's STOP trigger - a layered clip is
        /// holding a pose it should not be holding any more.</summary>
        Stop = 2,

        /// <summary>Forget the latch without sending anything. The clip was
        /// a body clip and has already found its own way back.</summary>
        Clear = 3
    }

    /// <summary>The keeper's decision: what to do, and with which trigger.</summary>
    public struct AnimDecision
    {
        public AnimAction Action;

        /// <summary>The trigger to send for Play and Stop. Empty otherwise.</summary>
        public string Trigger;

        /// <summary>What the latch should become. Empty means "nothing
        /// playing".</summary>
        public string Latch;

        public AnimDecision(AnimAction action, string trigger, string latch)
        {
            Action = action;
            Trigger = trigger ?? "";
            Latch = latch ?? "";
        }
    }

    /// <summary>Both layers' decisions for one tick. They are independent
    /// state machines and are sent independently; this only keeps them from
    /// being decided independently.</summary>
    public struct AnimPlan
    {
        /// <summary>The body or upper layer - whichever the planner is on.</summary>
        public AnimDecision Body;

        /// <summary>The weapon layer.</summary>
        public AnimDecision Weapon;
    }

    public static class Animation
    {
        /// <summary>The vanilla stand. In the stock controller, so it works
        /// on an unmodified astronaut too.</summary>
        public const string Idle = "go_idle";

        // ---- body: whole skeleton, ends on its own -------------------
        public const string SitChair = "go_sitchair";
        public const string WalkCustom = "go_walkcustom";
        public const string PilotShip = "go_pilotship";
        public const string DeskNotes = "go_desknotes";
        public const string HaulDrag = "go_hauldrag";
        public const string TreatPatient = "go_treatpatient";
        public const string LeanRail = "go_leanrail";

        // ---- upper: takes the hands. Never on an armed character ------
        public const string TypeConsole = "go_typeconsole";
        public const string CounterSales = "go_countersales";
        public const string IdleBrisk = "go_idlebrisk";
        public const string IdleSlouch = "go_idleslouch";
        public const string ShiftCrates = "go_shiftcrates";
        public const string MineFace = "go_mineface";
        public const string StripWreck = "go_stripwreck";

        /// <summary>The gesture. Upper layer, so it takes the hands - which
        /// is exactly why an armed person is never given it.</summary>
        public const string GetLost = "go_getlost";

        public const string StopWorking = "stop_working";

        // ---- weapon: stops at the wrists, safe with a gun ------------
        public const string LowReady = "go_lowready";
        public const string AimRifle = "go_aimrifle";
        public const string FireRifle = "go_firerifle";
        public const string CleanWeapon = "go_cleanweapon";
        public const string StopAiming = "stop_aiming";

        /// <summary>Every trigger the mod can send. The load-time probe
        /// asserts the keeper cannot produce anything outside this list, and
        /// DocCheck asserts every one exists in both controllers.</summary>
        public static List<string> All()
        {
            return new List<string>
            {
                Idle,
                SitChair, WalkCustom, PilotShip, DeskNotes,
                HaulDrag, TreatPatient, LeanRail,
                TypeConsole, CounterSales, IdleBrisk, IdleSlouch,
                ShiftCrates, MineFace, StripWreck, GetLost, StopWorking,
                LowReady, AimRifle, FireRifle, CleanWeapon, StopAiming
            };
        }

        /// <summary>The custom ones - everything the stock controller does
        /// not already carry.</summary>
        public static List<string> Custom()
        {
            var all = All();
            all.Remove(Idle);
            return all;
        }

        /// <summary>Which bones a trigger claims.</summary>
        public static AnimLayer LayerOf(string trigger)
        {
            switch (trigger)
            {
                case SitChair:
                case WalkCustom:
                case PilotShip:
                case DeskNotes:
                case HaulDrag:
                case TreatPatient:
                case LeanRail:
                    return AnimLayer.Body;

                case TypeConsole:
                case CounterSales:
                case IdleBrisk:
                case IdleSlouch:
                case ShiftCrates:
                case MineFace:
                case StripWreck:
                case GetLost:
                case StopWorking:
                    return AnimLayer.Upper;

                case LowReady:
                case AimRifle:
                case FireRifle:
                case CleanWeapon:
                case StopAiming:
                    return AnimLayer.Weapon;
            }
            return AnimLayer.None;
        }

        /// <summary>The trigger that releases a layer, or empty for a layer
        /// that releases itself.</summary>
        public static string StopFor(AnimLayer layer)
        {
            if (layer == AnimLayer.Upper) return StopWorking;
            if (layer == AnimLayer.Weapon) return StopAiming;
            return "";
        }

        /// <summary>True when a clip holds its pose until it is told to
        /// stop. Body clips do not; layered clips do.</summary>
        public static bool Holds(string trigger)
        {
            var layer = LayerOf(trigger);
            return layer == AnimLayer.Upper || layer == AnimLayer.Weapon;
        }

        /// <summary>
        /// The clip for a piece of planned work.
        ///
        /// Matched on what the person is DOING rather than their job title:
        /// a keeper and a quartermaster both take notes at a desk and both
        /// should look like it.
        ///
        /// ARMED CHANGES THE ANSWER. An upper clip would take the palms and
        /// fingers from vanilla's weapon pin and the gun would drop out of
        /// their hands, so an armed person is given NOTHING here and the
        /// weapon layer owns their arms instead. Body clips are still fine:
        /// a guard can sit down without letting go of the rifle.
        /// </summary>
        public static string ForAction(string actionName, string family, bool armed)
        {
            string clip = Natural(actionName, family);
            if (armed && LayerOf(clip) == AnimLayer.Upper) return null;
            return clip;
        }

        private static string Natural(string actionName, string family)
        {
            if (string.IsNullOrEmpty(actionName)) return Manner(family);

            switch (actionName)
            {
                // Behind a counter, serving somebody.
                case "MindCounter":
                case "RunTheShift":
                case "WalkToCounter":
                    return CounterSales;

                // At a console, working it.
                case "ToWork":
                case "Preflight":
                case "CheckDrill":
                    return TypeConsole;

                // Paperwork. The only desk job left in the plan, and the
                // reason DeskNotes still has a caller at all.
                case "CashUp":
                    return DeskNotes;

                // Lifting cases and putting them somewhere: the same motion
                // whether the shelf is a shop's, a med bay's or a pallet's.
                case "LoadStock":
                case "StockShelf":
                case "StockMedBay":
                case "ShiftCrates":
                    return ShiftCrates;

                // Dragging a load along the ground. A BODY clip, so a guard
                // could do it without letting go of a rifle, and so the legs
                // brace rather than walking normally.
                case "HaulOre":
                    return HaulDrag;

                // A hand drill into an ore face.
                case "Cut":
                    return MineFace;

                // A grinder in long sweeps across a panel. "Under a panel"
                // is a maintenance job with a tool in it, not typing.
                case "UnderAPanel":
                    return StripWreck;

                // Down on one knee over somebody. Body, because the whole
                // posture changes, not just the arms.
                case "Treat":
                    return TreatPatient;

                // In a seat, flying it.
                case "ToHelm":
                    return PilotShip;

                // Sitting down, not working.
                case "Break":
                    return SitChair;

                // Waiting rather than working: back against a rail, one heel
                // up on it. What standing about actually looks like.
                case "WaitOnPad":
                    return LeanRail;

                // On the move, on foot.
                case "Patrol":
                case "Rounds":
                case "WalkRound":
                case "ToFace":
                case "ToMedBay":
                case "WalkToStores":
                case "KeepClear":
                    return WalkCustom;

                // Looking a rifle over. A weapon clip, so the gun stays in
                // their hands while they do it - and the gunnery brain takes
                // the layer straight back off them if a fight starts.
                case "CheckWeapon":
                    return CleanWeapon;

                // Armed, holding a position. Already a weapon clip, so it
                // is safe for an armed person and reads as "on duty" for an
                // unarmed one.
                case "TakePost":
                case "WatchApproach":
                case "StandOverThem":
                case "WatchThem":
                    return LowReady;
            }

            return Manner(family);
        }

        /// <summary>
        /// The standing manner for anything with no specific clip. Both are
        /// UPPER clips, so an armed person gets neither - ForAction filters
        /// them and the weapon layer carries their arms instead.
        /// </summary>
        public static string Manner(string family)
        {
            if (string.Equals(family, "guard", StringComparison.Ordinal)) return IdleSlouch;
            return IdleBrisk;
        }

        /// <summary>
        /// The clip for telling somebody they are not welcome here.
        ///
        /// Its own entry point rather than an action in the map, because
        /// nothing PLANS to do this - the send-off is an episode the
        /// director runs when a player the station's faction cannot stand
        /// walks up, and it interrupts whatever was planned.
        ///
        /// Armed gets NOTHING, for the ordinary reason: this is an upper
        /// clip and it would take the palms and fingers off vanilla's
        /// weapon pin. It is also the better read. A guard with a rifle
        /// does not make gestures at people; they watch them.
        /// </summary>
        public static string ForSendOff(bool armed)
        {
            return armed ? null : GetLost;
        }

        /// <summary>
        /// The clip for what the weapon is doing this tick, in the order the
        /// gunnery brain decides: firing beats aiming, aiming beats
        /// carrying. Reloading has no clip of its own and stays at low
        /// ready, which is honest - the rifle is down while it happens.
        /// </summary>
        public static string ForGun(bool firing, bool aiming, bool armed)
        {
            if (!armed) return null;
            if (firing) return FireRifle;
            if (aiming) return AimRifle;
            return LowReady;
        }

        /// <summary>
        /// What the keeper should send, given what this person is playing
        /// now and what they should be playing.
        ///
        /// The latch exists because the keeper runs every few seconds and
        /// would otherwise re-fire a held state forever - and re-entering a
        /// looping state restarts it, so a walk cycle would never get past
        /// its first frame.
        ///
        /// wanted may be null, meaning "nothing": from an armed person whose
        /// clip was filtered, or somebody with no plan. That is when the
        /// difference between the outcomes matters. A held clip has to be
        /// STOPPED or the shopkeeper keeps working an empty counter for the
        /// rest of the save; a body clip only needs the latch CLEARED,
        /// because it has already found its own way back to idle.
        /// </summary>
        public static AnimDecision Next(string playing, string wanted)
        {
            if (string.IsNullOrEmpty(playing)) playing = null;
            if (string.IsNullOrEmpty(wanted)) wanted = null;

            if (playing == wanted) return new AnimDecision(AnimAction.None, "", playing ?? "");

            if (wanted == null)
            {
                // Leaving a clip with nothing to replace it.
                if (Holds(playing))
                    return new AnimDecision(AnimAction.Stop, StopFor(LayerOf(playing)), "");
                return new AnimDecision(AnimAction.Clear, "", "");
            }

            // Changing to something on a DIFFERENT held layer means the old
            // one has to be released first - the new trigger will not do it,
            // because it belongs to another state machine entirely. The
            // keeper sends the stop now and the play on its next pass.
            if (playing != null && Holds(playing) &&
                LayerOf(playing) != LayerOf(wanted))
                return new AnimDecision(AnimAction.Stop, StopFor(LayerOf(playing)), "");

            return new AnimDecision(AnimAction.Play, wanted, wanted);
        }

        /// <summary>
        /// What to send on BOTH layers this tick.
        ///
        /// TWO PRODUCERS, ONE WEAPON LAYER. The planner puts a guard at low
        /// ready and has them look a rifle over; the gunnery brain aims and
        /// fires. Those are the same state machine, and until this existed
        /// they were two latches writing to it with no idea the other was
        /// there - so the planner's next task could quietly drop the muzzle
        /// of somebody who was mid-burst, and the planner's latch would then
        /// disagree with what the character was actually doing.
        ///
        /// The rule is combat wins, for as long as combat lasts. A fight is
        /// the one thing on a station that outranks a job. When it ends the
        /// director hands the layer back by calling this again with the
        /// planned clip, and the transition from AimRifle to LowReady is a
        /// single blend inside one machine rather than a stop and a restart.
        ///
        /// Everything else is unchanged: a body or upper clip goes to its
        /// own latch, and asking for one RELEASES the weapon layer, because
        /// a person who has gone back to stacking crates should not still be
        /// holding a rifle pose.
        /// </summary>
        public static AnimPlan Plan(string playingBody, string playingWeapon,
                                    string wanted, bool weaponHeldByCombat)
        {
            var plan = new AnimPlan();

            if (LayerOf(wanted) == AnimLayer.Weapon)
            {
                // The planner is asking for the weapon layer. Whatever was
                // on the body layer is not what this person is doing now.
                plan.Body = Next(playingBody, null);
                plan.Weapon = weaponHeldByCombat
                    ? new AnimDecision(AnimAction.None, "", playingWeapon ?? "")
                    : Next(playingWeapon, wanted);
                return plan;
            }

            plan.Body = Next(playingBody, wanted);
            plan.Weapon = weaponHeldByCombat
                ? new AnimDecision(AnimAction.None, "", playingWeapon ?? "")
                : Next(playingWeapon, null);
            return plan;
        }

        /// <summary>
        /// The character subtype a staff bot is spawned as, so its skeleton
        /// runs our controller and can reach these states. A bot left on the
        /// vanilla NPC_Astronaut is not broken by any of this - it ignores
        /// every trigger silently, which is exactly how the whole feature
        /// shipped unused.
        /// </summary>
        public const string StaffCharacter = "HopelessStaff";
        public const string StaffCharacterFemale = "HopelessStaffF";
    }
}
