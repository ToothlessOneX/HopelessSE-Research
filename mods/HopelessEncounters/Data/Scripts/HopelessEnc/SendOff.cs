using System;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  SendOff - the dockworker who has had enough of you.
    //
    //  PURE. Three beats and the arithmetic that decides which one is
    //  running; the director does the walking, the trigger and the door.
    //
    //  WHY THIS IS NOT A PLANNED ACTION.
    //
    //  Everything else a staff member does comes out of the GOAP planner:
    //  a goal, a set of actions, and a search. That is right for work,
    //  because work is a thing somebody is trying to ACHIEVE and the
    //  planner is what turns "serve a customer" into a four-step supply
    //  run nobody wrote down.
    //
    //  This is not work. Nobody sets out to tell a stranger what they
    //  think of them; it happens TO them, once, because of who walked up.
    //  Modelling it as an action would mean giving the worker a goal
    //  called "insult somebody", weighting it against restocking a shelf,
    //  and then explaining why a full shelf makes them ruder. So it is an
    //  episode instead: it interrupts the plan, runs its three beats, and
    //  hands the person back.
    //
    //  WHAT DECIDES IT.
    //
    //  Standing, which the mod already tracks per player per faction and
    //  already uses to refuse trade. If a station will not sell to you,
    //  the people on it have a reason to be short with you, and reusing
    //  that threshold means the two can never disagree - a player who is
    //  told "we will not trade with you" is exactly the player who gets
    //  this, and there is no second number to tune.
    //
    //  THE ROLL IS PER VISIT, NOT PER TICK.
    //
    //  A chance evaluated every tick is not a chance, it is a countdown:
    //  at 35% and four ticks a second it is a certainty inside a second,
    //  and it would fire again the moment the clip ended. So the roll
    //  happens once, when a player this person has not yet reacted to
    //  comes into range, and the answer is remembered until they leave.
    //  That is also what makes it feel like a person rather than a
    //  slot machine: this dockhand either has something to say to you or
    //  he does not.
    // ==================================================================

    /// <summary>Which beat is running.</summary>
    public enum SendOffStep
    {
        /// <summary>Nothing. Either no unwelcome visitor, or this person
        /// rolled against it and is not doing it.</summary>
        None = 0,

        /// <summary>Standing still, playing the gesture.</summary>
        Gesturing = 1,

        /// <summary>Heading for the door at a run.</summary>
        Leaving = 2,

        /// <summary>Inside, door shut. Stays here until the visitor goes,
        /// so it happens once per visit rather than on a loop.</summary>
        Done = 3
    }

    /// <summary>What the director remembers between ticks. Lives on the
    /// person and is deliberately not serialized - a save reloaded is a
    /// save where nobody is mid-gesture.</summary>
    public struct SendOffState
    {
        /// <summary>The identity this person has already reacted to, or 0.</summary>
        public long Visitor;

        /// <summary>True once the roll for that visitor has been made, so it
        /// is never made twice.</summary>
        public bool Rolled;

        /// <summary>What the roll said.</summary>
        public bool Willing;

        public SendOffStep Step;

        /// <summary>When the current step began.</summary>
        public double Since;
    }

    /// <summary>What the director can see. Everything here is measured by
    /// the caller, so this file never touches the game.</summary>
    public struct SendOffSense
    {
        /// <summary>Identity of the nearest player, or 0 for nobody.</summary>
        public long Visitor;

        /// <summary>Metres to them.</summary>
        public double Distance;

        /// <summary>Their standing with the faction that owns this site.
        /// Negative is bad.</summary>
        public int Standing;

        /// <summary>True when this person is carrying a weapon.</summary>
        public bool Armed;

        /// <summary>True when something more important is happening - a
        /// fight, a flight, being shot at.</summary>
        public bool Busy;

        /// <summary>Metres to the door they would leave through, or a
        /// negative number when no door was found.</summary>
        public double DistanceToDoor;

        public double Now;
    }

    /// <summary>What to do this tick.</summary>
    public struct SendOffOrder
    {
        public SendOffStep Step;

        /// <summary>The clip that should be playing, or null for none.
        /// The director passes this straight to its animation keeper, which
        /// already knows how to release a held layer.</summary>
        public string Animation;

        /// <summary>True while the person should be running for the door.</summary>
        public bool Leaving;

        /// <summary>True on the single tick they arrive - the door closes
        /// once, not every tick they stand next to it.</summary>
        public bool ShutDoor;

        /// <summary>True while this episode owns the person and the ordinary
        /// behaviour switch should be skipped.</summary>
        public bool Owns;

        /// <summary>What /hope staff prints for them.</summary>
        public string Doing;
    }

    /// <summary>Tunables, mirrored from the config so this file needs no
    /// reference to it.</summary>
    public struct SendOffSettings
    {
        public bool Enabled;

        /// <summary>Standing at or below which a faction's people are done
        /// being polite. Defaults to the same number that stops them
        /// trading with you.</summary>
        public int AngryAtOrBelow;

        /// <summary>How close the player has to be to be worth the effort.</summary>
        public double NoticeMetres;

        /// <summary>Chance any one person takes the opportunity.</summary>
        public double Chance;

        /// <summary>How long the gesture is held before they turn away.</summary>
        public double GestureSeconds;

        /// <summary>Close enough to the door to shut it.</summary>
        public double DoorMetres;

        /// <summary>How long they are allowed to spend walking to the door
        /// before the episode gives up. Without this, a worker whose door is
        /// unreachable jogs at it for the rest of the save.</summary>
        public double LeaveTimeoutSeconds;

        public static SendOffSettings Default()
        {
            var s = new SendOffSettings();
            s.Enabled = true;
            s.AngryAtOrBelow = -700;
            s.NoticeMetres = 40.0;
            s.Chance = 0.35;
            s.GestureSeconds = 3.0;
            s.DoorMetres = 3.0;
            s.LeaveTimeoutSeconds = 25.0;
            return s;
        }
    }

    public static class SendOff
    {
        /// <summary>
        /// Advance the episode. Returns the order AND the new state, because
        /// a pure function cannot latch anything itself.
        ///
        /// roll is only read on the tick a NEW visitor is first seen; on
        /// every other tick it is ignored, which is what makes the chance a
        /// chance rather than a countdown.
        /// </summary>
        public static SendOffOrder Next(SendOffSettings cfg, SendOffState state,
                                        SendOffSense sense, double roll,
                                        out SendOffState next)
        {
            next = state;
            var order = new SendOffOrder();
            order.Step = SendOffStep.None;
            order.Animation = null;
            order.Doing = "";

            // A visitor who has gone, or was never there, ends it. Note this
            // clears the LATCH too: leave and come back and he may well have
            // something to say the second time.
            bool present = cfg.Enabled &&
                           sense.Visitor != 0L &&
                           sense.Distance >= 0.0 &&
                           sense.Distance <= cfg.NoticeMetres;

            if (!present)
            {
                next = new SendOffState();
                return order;
            }

            // A fight, or a rifle, and this is not happening. The rifle is
            // the layer rule: the gesture takes the palms and fingers off
            // vanilla's weapon pin, so an armed person playing it drops the
            // gun. It is also the better read - a guard watches you.
            if (sense.Busy || sense.Armed)
            {
                // Deliberately not a reset. Coming out of a fight should not
                // hand somebody a fresh roll at the same player.
                next.Step = SendOffStep.None;
                return order;
            }

            // A new face: decide once, now, whether this person cares.
            if (!state.Rolled || state.Visitor != sense.Visitor)
            {
                next.Visitor = sense.Visitor;
                next.Rolled = true;
                next.Step = SendOffStep.None;
                next.Since = sense.Now;
                next.Willing = sense.Standing <= cfg.AngryAtOrBelow &&
                               roll >= 0.0 && roll < cfg.Chance;
            }

            if (!next.Willing) return order;

            switch (next.Step)
            {
                case SendOffStep.None:
                    next.Step = SendOffStep.Gesturing;
                    next.Since = sense.Now;
                    break;

                case SendOffStep.Gesturing:
                    if (sense.Now - next.Since >= cfg.GestureSeconds)
                    {
                        next.Step = SendOffStep.Leaving;
                        next.Since = sense.Now;
                    }
                    break;

                case SendOffStep.Leaving:
                    // Arrived, or gave up. Either way the episode ends here;
                    // the door only shuts if there was a door and they got
                    // to it.
                    bool arrived = sense.DistanceToDoor >= 0.0 &&
                                   sense.DistanceToDoor <= cfg.DoorMetres;
                    bool givenUp = sense.Now - next.Since >= cfg.LeaveTimeoutSeconds ||
                                   sense.DistanceToDoor < 0.0;
                    if (arrived || givenUp)
                    {
                        next.Step = SendOffStep.Done;
                        next.Since = sense.Now;
                        order.ShutDoor = arrived;
                    }
                    break;
            }

            order.Step = next.Step;
            order.Owns = next.Step == SendOffStep.Gesturing ||
                         next.Step == SendOffStep.Leaving;

            if (next.Step == SendOffStep.Gesturing)
            {
                order.Animation = Animation.ForSendOff(sense.Armed);
                order.Doing = "telling a visitor what they think of them";
            }
            else if (next.Step == SendOffStep.Leaving)
            {
                // Animation deliberately null: that RELEASES the upper layer
                // through the ordinary keeper, and the body layer is free to
                // take the walk. Sending a stop here by hand would be a
                // second implementation of something Animation.Plan already
                // does correctly.
                order.Leaving = true;
                order.Doing = "going back inside";
            }

            return order;
        }

        /// <summary>
        /// Whether a person is one of the ones this can happen to at all.
        ///
        /// Used by the director to skip the whole check cheaply, and by the
        /// harness to state the rule in one place: unarmed staff only.
        /// </summary>
        public static bool CanSendOff(bool armed)
        {
            return !armed && Animation.ForSendOff(armed) != null;
        }
    }
}
