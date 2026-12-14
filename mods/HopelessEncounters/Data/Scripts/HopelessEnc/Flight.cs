using System;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Flight - the arithmetic of the ORDINARY flight model.
    //
    //  PURE, and that is the whole reason this file exists.
    //
    //  The aerodynamic model has been testable since the day it was
    //  written, because its sums live in Aero.cs where a harness can run
    //  them. The ordinary model's sums lived inside GameBridge.HoldCruise,
    //  wrapped around a raycast and a physics write, where nothing could
    //  reach them. So one model had thirty checks against it and the other
    //  had none - and the untested one is the one almost every world uses.
    //
    //  This is that half, lifted out unchanged. HoldCruise now calls it, so
    //  the code the harness exercises is the code that ships.
    //
    //  WHAT THE ORDINARY MODEL ACTUALLY DOES.
    //
    //  Every CruiseIntervalSeconds - two seconds by default - it WRITES the
    //  grid's linear velocity: flat course times speed, plus a vertical
    //  rate that corrects altitude. Between those writes nothing holds the
    //  grid up at all. It is in free fall for the whole interval.
    //
    //  That is not a detail, it is the defining property of the model, and
    //  it is why HoldRate exists. Commanding "climb at v" and then letting
    //  gravity act for two seconds does not produce an average climb of v;
    //  it produces v minus g*dt/2, which at two seconds is nearly ten
    //  metres per second of unaccounted sink. Left uncorrected the grid
    //  settles a long way below where it was told to be and bobs by tens
    //  of metres doing it. See FlightTest, which measures both.
    // ==================================================================
    public static class Flight
    {
        /// <summary>
        /// Below this clearance a cruise stops being a cruise and becomes a
        /// pull-up: a ridge can rise faster than a gentle correction climbs,
        /// and a freighter mowing a hilltop is the failure the altitude hold
        /// exists to prevent.
        /// </summary>
        public const double PullUpClearance = 60.0;

        /// <summary>How much harder it may climb inside PullUpClearance.</summary>
        public const double PullUpFactor = 4.0;

        /// <summary>
        /// Gain on the altitude error. Enough to clear terrain at cruise
        /// speed, gentle enough that the correction is not a visible twitch.
        /// </summary>
        public const double AltitudeGain = 0.25;

        /// <summary>
        /// The vertical rate to command, from the altitude error alone.
        ///
        /// This is the model's own correction and says nothing about
        /// gravity - see HoldRate for that.
        /// </summary>
        public static double VerticalRate(double holdAltitude, double clearance,
                                          double climbRate)
        {
            if (double.IsNaN(holdAltitude) || double.IsNaN(clearance)) return 0.0;
            if (double.IsNaN(climbRate) || climbRate <= 0.0) return 0.0;

            double vertical = (holdAltitude - clearance) * AltitudeGain;

            double ceiling = clearance < PullUpClearance
                ? climbRate * PullUpFactor
                : climbRate;

            if (vertical > ceiling) vertical = ceiling;
            if (vertical < -climbRate) vertical = -climbRate;
            return vertical;
        }

        /// <summary>
        /// The vertical velocity to actually WRITE, given that the grid will
        /// then be left to gravity until the next write.
        ///
        /// A velocity write is not a thrust setting. It is one instant of
        /// control followed by intervalSeconds of nothing, so what matters
        /// is the AVERAGE vertical velocity over the interval, and under
        /// constant gravity that average is (written - g*dt/2). Writing the
        /// rate VerticalRate asked for therefore delivers something else
        /// entirely: at the shipped two-second interval it under-delivers by
        /// 9.81 m/s, which is most of a climb rate.
        ///
        /// So the write is biased by exactly half the velocity gravity will
        /// steal, and the average comes out as commanded. This is the
        /// difference between a freighter that holds its altitude and one
        /// that settles forty metres low and bobs the whole way.
        ///
        /// The bias is capped by the pull-up ceiling like any other climb,
        /// because an interval long enough to need a bias larger than that
        /// is a configuration problem, not something to solve with speed.
        /// </summary>
        public static double HoldRate(double holdAltitude, double clearance,
                                      double climbRate, double gravityMagnitude,
                                      double intervalSeconds)
        {
            double commanded = VerticalRate(holdAltitude, clearance, climbRate);

            if (double.IsNaN(gravityMagnitude) || gravityMagnitude <= 0.0) return commanded;
            if (double.IsNaN(intervalSeconds) || intervalSeconds <= 0.0) return commanded;

            double bias = gravityMagnitude * intervalSeconds * 0.5;
            double written = commanded + bias;

            // The same ceiling the correction itself obeys. Without this a
            // long interval would command an arbitrarily fast climb.
            double ceiling = clearance < PullUpClearance
                ? climbRate * PullUpFactor
                : climbRate;

            // The ceiling applies to the CORRECTION; the bias is the cost
            // of the interval and is allowed on top of it, or a grid at its
            // exact target altitude could never be held at all.
            if (commanded > ceiling) written = ceiling + bias;
            if (commanded < -climbRate) written = -climbRate + bias;

            return written;
        }

        /// <summary>
        /// Where a grid ends up, vertically, over one interval: it starts
        /// with the written velocity and gravity acts for the whole of it.
        ///
        /// Used by the harness to integrate the model, and stated here
        /// rather than in the test so the model's own assumption about what
        /// happens between writes is written down where the model is.
        /// </summary>
        public static double DriftOverInterval(double writtenRate, double gravityMagnitude,
                                               double intervalSeconds)
        {
            if (double.IsNaN(writtenRate)) return 0.0;
            if (double.IsNaN(gravityMagnitude) || gravityMagnitude < 0.0) gravityMagnitude = 0.0;
            if (double.IsNaN(intervalSeconds) || intervalSeconds <= 0.0) return 0.0;

            return writtenRate * intervalSeconds
                   - 0.5 * gravityMagnitude * intervalSeconds * intervalSeconds;
        }

        // ==============================================================
        //  WHERE A SPAWN IS, AND WHETHER ITS HULL CAN LIVE THERE.
        //
        //  Reported as: "ion ships are still spawning in atmosphere, they
        //  just fall from the sky."
        //
        //  THE FIRST HOLE. A rule declares Space, Planet or Any, and Any
        //  is the default. Placement asked:
        //
        //      if (Environment == Planet)      ...project onto the surface
        //      else if (Environment == Space)  ...reject inside gravity
        //
        //  Any matched NEITHER, so nothing about it was ever checked. Every
        //  decision downstream reads the same way - the ground drop, the
        //  airborne flag, the ground-vehicle flag, zeroing drift planetside
        //  and the settle-to-ground pass are all "== Planet". An Any rule
        //  sited where a player was standing on a planet therefore took
        //  every SPACE path: no surface projection, no ground contact, and
        //  its drift velocity left intact. It was dropped in mid-air.
        //
        //  Four shipped rules are Any and not airborne - WardenPatrol,
        //  WardenInterceptor, SyndicateEnforcer and BossSentry - which are
        //  exactly the four the crime system sends after a player. So the
        //  bug fired precisely when somebody committed a crime on a planet,
        //  which is the loop the mod is built around.
        //
        //  THE SECOND HOLE. MinAtmosphericThrustFraction exists and works,
        //  but it was only ever applied to rules with FlightAltitudeMax > 0.
        //  All four of those rules have FlightAltitudeMax = 0, so the gate
        //  never looked at them. Their hulls - C30_Military_Escort,
        //  C33_Military_Enforcer, C40_Pirate_Vulture - are 100 percent ion:
        //  atmospheric fraction 0.20 against a 0.5 bar, measured from the
        //  game's own thruster definitions.
        //
        //  Either hole alone drops a ship. Both landed on the same rules.
        //
        //  WHY THE DECISION IS HERE. It needs the spawn POSITION, so it
        //  cannot be made at config-validation time where the old gate
        //  lives; and it must be testable, so it cannot live inside the
        //  placement call. GameBridge supplies the two facts - is this
        //  point in natural gravity, and what fraction of this hull's
        //  thrust survives atmosphere - and the judgement is made here.
        // ==============================================================

        /// <summary>
        /// Turn a declared environment into the one that actually applies at
        /// the position being spawned into. Space and Planet are already
        /// decisions; Any is not, and pretending it was is the bug.
        /// </summary>
        public static Environment ResolveEnvironment(Environment declared, bool inNaturalGravity)
        {
            if (declared == Environment.Space) return Environment.Space;
            if (declared == Environment.Planet) return Environment.Planet;
            return inNaturalGravity ? Environment.Planet : Environment.Space;
        }

        /// <summary>
        /// Does this spawn have to hold itself up on its own thrust?
        ///
        /// Only if it is going into gravity AND it is meant to be in the
        /// air. A hull that settles onto the ground does not need thrust to
        /// stay there, and a rover least of all - so neither is judged on
        /// its thrusters, which is why a wheeled or static prefab passing
        /// this gate is correct rather than a leak.
        /// </summary>
        public static bool MustFlyInAtmosphere(Environment resolved, bool ruleIsAirborne,
                                               bool ruleIsGroundVehicle, bool ruleIsStation)
        {
            if (resolved != Environment.Planet) return false;
            if (ruleIsStation || ruleIsGroundVehicle) return false;
            return ruleIsAirborne;
        }

        /// <summary>
        /// Is a block of this type a second pilot?
        ///
        /// TWO PILOTS ON ONE GRID. This mod flies an airborne encounter by
        /// writing its velocity every cruise tick. Most of the hulls it
        /// flies - every Automatons drone, the military cargo ships, the
        /// Warden strike craft - also carry Keen's own AI: an AI Flight
        /// (Move) block that the AI Offensive, Defensive and Basic Task
        /// blocks all fly THROUGH, and on a few, a remote control with an
        /// autopilot. Both ship switched on. The game's AI picks its own
        /// targets, NPC ships included, and thrusts after them between this
        /// mod's writes; this mod pulls the hull back to its altitude at
        /// most CruiseClimbRate a tick. A small hydrogen ship out-thrusts
        /// that easily, so a warden that saw a pirate climbed after it,
        /// jerking, tumbling and burning fuel, and came down in pieces.
        ///
        /// The movers are what fight. The AI combat blocks only choose
        /// targets and steer through the Move block, so switching off the
        /// Move block and the remote-control autopilot leaves one pilot.
        /// Turrets keep shooting on their own.
        ///
        /// Takes the type id as the game prints it
        /// ("MyObjectBuilder_FlightMovementBlock") or without the prefix.
        /// </summary>
        public static bool IsAutopilotBlockType(string typeId)
        {
            if (string.IsNullOrEmpty(typeId)) return false;

            string t = typeId.Trim();
            const string prefix = "MyObjectBuilder_";
            if (t.StartsWith(prefix, StringComparison.Ordinal)) t = t.Substring(prefix.Length);

            return string.Equals(t, "FlightMovementBlock", StringComparison.Ordinal) ||
                   string.Equals(t, "RemoteControl", StringComparison.Ordinal);
        }

        /// <summary>
        /// Will this hull hold altitude down there?
        ///
        /// Fails OPEN on an unreadable fraction, deliberately and for the
        /// same reason GameBridge does: a definition this mod could not
        /// parse is not evidence that a hull is bad, and muting hulls over
        /// read errors empties rules silently. A bar of zero disables the
        /// check, which is what setting MinAtmosphericThrustFraction to 0
        /// is supposed to mean.
        /// </summary>
        public static bool CanHoldAtmosphere(double atmosphericFraction, double minimumFraction)
        {
            if (minimumFraction <= 0.0) return true;
            if (double.IsNaN(atmosphericFraction)) return true;
            if (atmosphericFraction < 0.0) return true;
            return atmosphericFraction >= minimumFraction;
        }

        /// <summary>
        /// A spawn that will not fly where it is going, and cannot be put on
        /// the ground either, must not be spawned at all.
        ///
        /// This is the last gate. Grounding is preferred over refusing -
        /// a warship parked on a ridge is a worse encounter than one in the
        /// air but it is still an encounter, whereas one falling out of the
        /// sky is a bug report. Refusing is only for the case where even
        /// the ground is not an option.
        /// </summary>
        public static bool ShouldGroundInsteadOfFly(Environment resolved, bool ruleIsAirborne,
                                                    bool hullCanHoldAtmosphere)
        {
            if (resolved != Environment.Planet) return false;
            if (!ruleIsAirborne) return false;
            return !hullCanHoldAtmosphere;
        }

        /// <summary>
        /// Does this spawn have to manoeuvre on its own thrust in VACUUM?
        ///
        /// The mirror of MustFlyInAtmosphere, and it exists because fixing
        /// the first bug creates the second. Atmospheric thrusters make
        /// exactly zero thrust in space - EffectivenessAtMinInfluence is 0
        /// for every one of them in the game's own definitions - so the
        /// moment a rule carries an atmospheric hull for its planet-side
        /// spawns, that hull can be picked for a space spawn where it
        /// cannot move at all.
        ///
        /// A station does not manoeuvre, and a wreck is not supposed to.
        /// Drift is applied by the mod rather than by thrusters, so drifting
        /// is not the test either - the test is whether anything expects
        /// this hull to CHOOSE where it goes.
        /// </summary>
        public static bool MustThrustInVacuum(Environment resolved, bool ruleIsStation,
                                              bool ruleSteersItself)
        {
            if (resolved != Environment.Space) return false;
            if (ruleIsStation) return false;
            return ruleSteersItself;
        }

        /// <summary>
        /// Will this hull manoeuvre out there? Same shape and the same
        /// fail-open as CanHoldAtmosphere, for the same reasons.
        /// </summary>
        public static bool CanThrustInVacuum(double vacuumFraction, double minimumFraction)
        {
            return CanHoldAtmosphere(vacuumFraction, minimumFraction);
        }

        /// <summary>
        /// The one question the spawn actually asks: is this hull suited to
        /// where it is going?
        ///
        /// Both gates in one place so they cannot drift apart, and so the
        /// answer for a station, a wreck or a rover is a plain yes rather
        /// than an accident of which branch it missed - which is the shape
        /// of mistake that caused the original bug.
        /// </summary>
        public static bool HullSuitsEnvironment(Environment resolved,
                                                bool ruleIsAirborne, bool ruleIsGroundVehicle,
                                                bool ruleIsStation, bool ruleSteersItself,
                                                double atmosphericFraction, double vacuumFraction,
                                                double minimumFraction)
        {
            if (MustFlyInAtmosphere(resolved, ruleIsAirborne, ruleIsGroundVehicle, ruleIsStation))
                return CanHoldAtmosphere(atmosphericFraction, minimumFraction);

            if (MustThrustInVacuum(resolved, ruleIsStation, ruleSteersItself))
                return CanThrustInVacuum(vacuumFraction, minimumFraction);

            return true;
        }
    }
}
