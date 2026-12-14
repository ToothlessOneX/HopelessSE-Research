using System;
using VRageMath;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  AERODYNAMIC PHYSICS SUPPORT
    //
    //  Aerodynamic Physics (workshop 571920453, "SEDrag") gives Space
    //  Engineers real drag, lift, wind and reentry heat. People run it.
    //  It is also, for this mod, a direct collision - because of how this
    //  mod flies things.
    //
    //  WHAT THIS MOD DOES NORMALLY. HoldCruise writes
    //  Physics.LinearVelocity every cruise tick. That is a cheat and the
    //  manual has always said so: the grids it flies mostly have no
    //  working thrusters, so the mod moves them itself.
    //
    //  WHY THAT BREAKS UNDER AERODYNAMIC PHYSICS. Writing velocity
    //  OVERWRITES everything the physics engine accumulated since the
    //  last write - which is exactly where drag, lift and wind live. So
    //  the mod's traffic would fly on rails through an atmosphere that is
    //  pushing every player's own ship around. Nothing crashes. It just
    //  quietly makes the other mod not apply to half the sky, which is
    //  the least satisfying kind of incompatibility because nobody can
    //  point at it.
    //
    //  THE FIX, AND WHY IT NEEDS A SECOND LOOP. Fly with FORCES instead.
    //  A force does not overwrite anything - drag, lift and wind all
    //  still apply, and the mod's ships have to push through them like
    //  everybody else. But AddForce lasts exactly ONE physics frame,
    //  while the cruise keeper runs every two seconds. A force applied
    //  once every 120 frames is not flight, it is a twitch followed by a
    //  two second fall.
    //
    //  So there are two loops, and the split is the design rather than an
    //  accident:
    //
    //      CruiseTick   every ~2s   decides WHERE - heading, altitude,
    //                               speed, whether to turn back
    //      AeroFlight   every frame flies THERE - one proportional
    //                               correction per physics step
    //
    //  Navigation and autopilot. The slow loop already existed and is
    //  unchanged; this file is the fast one's arithmetic.
    //
    //  THIS FILE CALLS NOTHING. Pure maths, so the controller can be run
    //  ten thousand steps in a harness and checked for the two things
    //  that actually go wrong with proportional control - not converging,
    //  and oscillating - on a machine with no game installed.
    // ==================================================================

    /// <summary>
    /// The numbers Aerodynamic Physics is running with, as far as they
    /// matter here. Read off its own world variables rather than guessed.
    /// </summary>
    public class AeroSettings
    {
        /// <summary>It is installed and its settings were readable.</summary>
        public bool Present;

        /// <summary>Small-grid speed cap it is enforcing, m/s.</summary>
        public double SmallShipMaxSpeed = 150.0;

        /// <summary>Large-grid speed cap, m/s.</summary>
        public double LargeShipMaxSpeed = 150.0;

        /// <summary>Its own simulation ceiling, m/s.</summary>
        public double SimulationMaxSpeed = 1000.0;

        /// <summary>Reentry heating switched off entirely.</summary>
        public bool ReentryDisabled;

        /// <summary>Static grids exempted from drag - our stations.</summary>
        public bool IgnoreStatic;

        /// <summary>Wind simulation running.</summary>
        public bool Wind = true;

        public AeroSettings() { }
    }

    public static class Aero
    {
        /// <summary>The workshop id. Also its mod-message channel.</summary>
        public const long ModId = 571920453L;

        /// <summary>The int it wants in order to hand over its API.</summary>
        public const int RequestSettings = 1;

        /// <summary>
        /// The world variables it writes. Reading one of these is how this
        /// mod knows Aerodynamic Physics is here WITHOUT a handshake -
        /// which matters, because a handshake can be missed if the two
        /// mods initialise in the wrong order and a reuploaded copy has a
        /// different workshop id.
        /// </summary>
        public const string SettingsVariable = "DragSettings";
        public const string EnvironmentVariable = "DragEnviroment";   // sic

        /// <summary>
        /// The speed at which its reentry heating starts, m/s.
        ///
        /// This mirrors CalculateAblationSpeed in the other mod's own
        /// Core.cs, read rather than reasoned about. It is reproduced here
        /// - rather than asked for over the API - because the API does not
        /// expose it and because this mod needs the answer at CONFIG
        /// SANITIZE time, before any handshake has happened.
        ///
        /// If Aerodynamic Physics ever changes the formula this goes
        /// stale, and the failure is mild and in the safe direction: this
        /// mod warns about a speed that is actually fine.
        /// </summary>
        public static double AblationSpeed(double maxSpeed, bool reentryDisabled,
                                           double simulationMaxSpeed)
        {
            if (reentryDisabled) return maxSpeed + 100.0;
            if (maxSpeed > simulationMaxSpeed) maxSpeed = simulationMaxSpeed;
            if (maxSpeed <= 150.0) return 127.0;
            if (maxSpeed >= 5000.0) return 3591.0;
            return maxSpeed / 1.2 + 20.0;
        }

        /// <summary>
        /// The slowest speed at which anything in this world starts to
        /// cook. Traffic held below this never burns, whatever else
        /// happens to it.
        /// </summary>
        public static double SafeCruiseCeiling(AeroSettings s)
        {
            if (s == null || !s.Present) return double.MaxValue;

            double small = AblationSpeed(s.SmallShipMaxSpeed, s.ReentryDisabled,
                                         s.SimulationMaxSpeed);
            double large = AblationSpeed(s.LargeShipMaxSpeed, s.ReentryDisabled,
                                         s.SimulationMaxSpeed);

            return Math.Min(small, large);
        }

        // ---- the autopilot -------------------------------------------
        //
        // A plain proportional controller. Not PID, and the missing terms
        // are a decision rather than an omission:
        //
        //   NO INTEGRAL. The steady-state error a P controller leaves is
        //   the drag it is fighting, and leaving it there is the entire
        //   point - a laden freighter SHOULD cruise slower than its
        //   nominal speed in thick air. An integral term would wind up
        //   until it cancelled exactly the physics this is here to let
        //   through.
        //
        //   NO DERIVATIVE. It needs a clean time base, and this runs on a
        //   game loop that stutters. A D term reading a stutter as a
        //   velocity change is how you get a freighter that flinches.

        /// <summary>Correction strength, per second. Higher is stiffer.</summary>
        public const double DefaultGain = 1.6;

        /// <summary>
        /// Ceiling on the correction, m/s^2, INCLUDING holding itself up.
        ///
        /// Earth-like gravity is about 9.8, so a ceiling below that is a
        /// ship that sinks no matter what the controller wants. 25 leaves
        /// room to hold altitude and still accelerate.
        /// </summary>
        public const double DefaultMaxAcceleration = 25.0;

        /// <summary>
        /// What acceleration to ask for this frame.
        ///
        /// Gravity is SUBTRACTED, not ignored: these grids mostly have no
        /// working thrusters, so something has to hold them up, and this
        /// mod holding them up is the same cheat it has always run - only
        /// now it is a force that drag can push back against rather than
        /// a velocity that erases drag.
        /// </summary>
        public static Vector3D Correction(Vector3D want, Vector3D have,
                                          Vector3D gravity, double gain,
                                          double maxAcceleration)
        {
            if (!want.IsValid()) want = Vector3D.Zero;
            if (!have.IsValid()) have = Vector3D.Zero;
            if (!gravity.IsValid()) gravity = Vector3D.Zero;

            if (double.IsNaN(gain) || gain <= 0.0) gain = DefaultGain;
            if (double.IsNaN(maxAcceleration) || maxAcceleration <= 0.0)
                maxAcceleration = DefaultMaxAcceleration;

            Vector3D accel = (want - have) * gain - gravity;
            if (!accel.IsValid()) return Vector3D.Zero;

            double magnitude = accel.Length();
            if (magnitude > maxAcceleration) accel *= maxAcceleration / magnitude;

            return accel;
        }

        /// <summary>
        /// One step of the same controller, for the harness. Returns the
        /// velocity after dt seconds given a drag coefficient.
        ///
        /// Drag here is the simple quadratic the real mod also uses in
        /// spirit - this is not a model OF Aerodynamic Physics, it is
        /// enough of one to prove the controller converges against
        /// something that fights back.
        /// </summary>
        public static Vector3D Step(Vector3D want, Vector3D have, Vector3D gravity,
                                    double gain, double maxAcceleration,
                                    double dragPerSecond, double dt)
        {
            Vector3D accel = Correction(want, have, gravity, gain, maxAcceleration);

            // Everything the world does back: gravity pulls, drag resists.
            Vector3D net = accel + gravity - have * dragPerSecond;

            return have + net * dt;
        }

        // ---- did it work -------------------------------------------
        //
        // This mod cannot test itself in a running world, and a flight
        // model that silently fails is a sky full of freighters sinking
        // into hillsides. So it MEASURES, exactly as the personnel walker
        // does: hold the target, count the failures, and after enough of
        // them stop claiming it works and go back to what did.

        /// <summary>
        /// Fraction of target speed below which a grid counts as not
        /// being flown. Generous, because drag is SUPPOSED to slow things
        /// down - this is looking for "falling out of the sky", not for
        /// "a bit slower than nominal".
        /// </summary>
        public const double HoldingFraction = 0.45;

        /// <summary>
        /// Consecutive failed checks before the force model is abandoned
        /// for one encounter. At one check per cruise tick this is about
        /// twenty seconds of not flying.
        /// </summary>
        public const int GiveUpAfter = 10;

        /// <summary>
        /// Whether a grid is being flown acceptably. Speed is the honest
        /// measure rather than position, because a grid holding station
        /// against a headwind is doing its job and going nowhere.
        /// </summary>
        public static bool Holding(double targetSpeed, double actualSpeed,
                                   double altitude, double wantAltitude)
        {
            if (double.IsNaN(actualSpeed) || double.IsNaN(targetSpeed)) return false;
            if (targetSpeed <= 0.0) return true;

            if (actualSpeed < targetSpeed * HoldingFraction) return false;

            // Altitude is the other half. A ship can be at full speed and
            // still on its way into the ground.
            if (wantAltitude > 0.0 && !double.IsNaN(altitude) && altitude >= 0.0)
            {
                if (altitude < wantAltitude * 0.25) return false;
            }

            return true;
        }

        /// <summary>
        /// Fold one measurement into a running failure count. Returns the
        /// new count; the caller gives up at GiveUpAfter.
        ///
        /// A single good check clears the count rather than decrementing
        /// it. Flight either works or it does not, and a ship that
        /// recovers has demonstrated the model is fine - it was a gust.
        /// </summary>
        public static int Fold(int failures, bool holding)
        {
            if (holding) return 0;
            return failures < 0 ? 1 : failures + 1;
        }

        /// <summary>
        /// How much of the wind to pass into the target velocity.
        ///
        /// Not all of it, and this is the one number here that is a
        /// judgement rather than a measurement. A freighter that fully
        /// matched the wind would be a balloon; one that ignored it
        /// entirely would be the rails problem again in a different
        /// costume. Two thirds reads as an aircraft crabbing into a
        /// crosswind, which is what it is.
        /// </summary>
        public const double WindCarry = 0.66;

        /// <summary>
        /// The velocity to aim for, given a course and the air it is
        /// flying through.
        ///
        /// Wind is added to the TARGET rather than to the ship, so the
        /// controller flies the aircraft through moving air instead of
        /// being shoved. A gale still blows traffic off course - it just
        /// does it by making the target unreachable, which is how it
        /// works for a real aeroplane too.
        /// </summary>
        /// <summary>
        /// The velocity this aircraft should be flying: its course, the
        /// weather pushing it along, and the vertical rate that keeps it at
        /// the altitude it was given.
        ///
        /// WIND IS HORIZONTAL HERE, DELIBERATELY. It did not used to be,
        /// and that was a reported bug: a ship with no cruise speed still
        /// picked up the wind's vertical component, the force model
        /// faithfully flew that, and the ship rode a one-metre updraft
        /// forever instead of holding station. A player saw grids that
        /// would not fall in gravity. Weather pushes traffic ABOUT; it does
        /// not lift it, because nothing here is a balloon.
        ///
        /// THE VERTICAL RATE IS THE ONLY THING THAT MOVES IT UP OR DOWN,
        /// and it comes from the same altitude law the ordinary model uses
        /// (Flight.VerticalRate). Before this the force model had no
        /// altitude term at all: it followed a velocity, so it held
        /// whatever height it happened to be at and could never come back
        /// to the one it was given.
        /// </summary>
        public static Vector3D TargetVelocity(Vector3D course, double speed,
                                              Vector3D wind, double windCarry,
                                              Vector3D up, double verticalRate)
        {
            if (double.IsNaN(speed) || speed < 0.0) speed = 0.0;
            if (double.IsNaN(verticalRate)) verticalRate = 0.0;

            bool hasUp = up.IsValid() && up.LengthSquared() > 0.0001;
            if (hasUp) up = Vector3D.Normalize(up);
            else verticalRate = 0.0;          // no up, no opinion about altitude

            // The course, flattened. A course with a vertical component
            // would fight the altitude hold for control of the same axis.
            Vector3D target = Vector3D.Zero;
            if (course.IsValid() && course.LengthSquared() > 0.0001)
            {
                Vector3D flat = hasUp ? Vector3D.Reject(course, up) : course;
                if (flat.LengthSquared() > 0.0001)
                    target = Vector3D.Normalize(flat) * speed;
            }

            if (wind.IsValid())
            {
                if (double.IsNaN(windCarry) || windCarry < 0.0) windCarry = WindCarry;
                if (windCarry > 1.0) windCarry = 1.0;

                // Horizontal component only - see the note above.
                Vector3D drift = (hasUp ? Vector3D.Reject(wind, up) : wind) * windCarry;

                // A wind that would more than double the ship's own speed is
                // a storm, and a storm should not fling a freighter backwards
                // at three times cruise. Cap the carry at the ship's own
                // speed so weather pushes traffic about rather than throwing
                // it.
                double cap = speed > 1.0 ? speed : 1.0;
                double magnitude = drift.Length();
                if (magnitude > cap) drift *= cap / magnitude;

                target += drift;
            }

            if (hasUp) target += up * verticalRate;
            return target;
        }

        /// <summary>
        /// The old four-argument form, for a caller that does not know
        /// which way is up. With no up vector there is nothing to hold an
        /// altitude against and nothing to flatten the wind against, so it
        /// behaves as it always did. Every caller in the mod passes an up
        /// vector; this exists so the harness can exercise the degenerate
        /// case rather than pretend it cannot happen.
        /// </summary>
        public static Vector3D TargetVelocity(Vector3D course, double speed,
                                              Vector3D wind, double windCarry)
        {
            return TargetVelocity(course, speed, wind, windCarry, Vector3D.Zero, 0.0);
        }
    }
}
