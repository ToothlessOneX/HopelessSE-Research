using System;
using Sandbox.ModAPI;
using Sandbox.Game;
using VRage.Game.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRageMath;
using VRage.Utils;

namespace HopelessFathom
{
    /// <summary>
    /// THE PARKOUR DRIVER -- the Assassin's Creed model, built from how that series actually works.
    ///
    /// Owner: "I have no idea how those animations are going to fire. in assassins creed they were
    /// tied to keybinds", then "look up how assassins creed black flag handles its animations".
    ///
    /// WHAT THE RESEARCH SAID, AND WHY THERE IS NO VAULT KEY HERE
    ///   Assassin's Creed does not bind a key per move. THE PLAYER STATES AN INTENT AND THE
    ///   ENVIRONMENT CHOOSES THE ANIMATION. Ubisoft Quebec describe the system as layering
    ///   "directional input, button-hold duration, and proximity detection to select appropriate
    ///   animations WITHOUT EXPLICIT MOVE SELECTION MENUS", and parkour up as making the character
    ///   "reach for the highest/furthest point, whether that's climbing walls, jumping gaps, or
    ///   leaping across rooftops" -- one input, many animations. There are two intent inputs, a
    ///   held high-profile modifier for commitment, and small obstacles are an AUTOMATED PASSOVER
    ///   with no button at all.
    ///
    /// THE MAPPING. `Traverse` already classifies the ground ahead into exactly this vocabulary,
    /// so no new keybind is needed -- Jump, Crouch and Sprint are already bound in Space Engineers.
    ///
    ///     Parkour Up   = JUMP    + Vault/Mantle/Gap/Wall -> that clip
    ///     Parkour Down = CROUCH  + LedgeDrop             -> ledge drop
    ///     high profile = SPRINT held                     -> the committed variant
    ///     automatic    = StepUp (a kerb)                 -> fires unprompted, the passover
    ///
    /// *** STOCK BEHAVIOUR IS NEVER REPLACED. *** With no affordance in front of you, Jump is a
    /// jump and Crouch is a crouch. We only ever ADD a clip when the terrain offers one, which is
    /// also why this cannot make the character feel broken if Traverse is wrong -- the worst case
    /// is a clip that should not have played, not a movement input that was eaten.
    ///
    /// INPUT IS LEGAL, AND THE TOOL SAID OTHERWISE. `probekit` reports
    /// `VRage.Input.IMyInput.IsNewGameControlPressed` as DENIED. The owner: "it does work because
    /// other mods do it", and `MyAPIGateway.Input` is ALLOWED while `VRage.Input.MyKeys` is
    /// ALLOWED by an explicit type entry -- exposing the accessor and the key enum while
    /// forbidding every call on it would be meaningless. Second probekit over-strictness today.
    /// </summary>
    public static class Parkour
    {
        public static bool Enabled = true;

        /// <summary>Server-side sessions have no local input; this is a client driver.</summary>
        public static bool Suppressed;

        const int ReadEvery   = 6;    // classify the terrain at ~10 Hz, not 60
        const int CooldownT   = 45;   // 0.75 s between fires, so one obstacle is one move
        const int StepUpEvery = 90;   // a kerb may self-fire at most this often

        static int s_tick, s_cool, s_lastStepUp;
        static Traverse.Affordance s_seen = Traverse.Affordance.None;
        public static int FiredUp, FiredDown, FiredAuto, Blocked;
        public static string Last = "nothing yet";
        static bool s_climbing;
        static int s_mantleAssistTicks;
        static int s_motionTicks, s_motionTotalTicks;
        static Vector3D s_motionStart, s_motionForward, s_motionUp;
        static double s_motionDistance, s_motionArc, s_motionEnd, s_motionDrop;
        static string s_motionClip;
        public static bool Climbing { get { return s_climbing; } }
        public static bool Traversing { get { return s_motionTicks > 0; } }

        static bool Control(MyStringId id, bool pressedThisFrame)
        {
            try
            {
                var inp = MyAPIGateway.Input;
                if (inp == null) return false;
                return pressedThisFrame ? inp.IsNewGameControlPressed(id)
                                        : inp.IsGameControlPressed(id);
            }
            catch { return false; }
        }

        /// <summary>Called every tick from the session component. Returns a line worth logging.</summary>
        public static string Tick(IMyCharacter ch)
        {
            if (!Enabled || Suppressed || ch == null) return null;
            if (SwimAnim.InWater)
            {
                // Water locomotion owns the body. Drop any wall hold silently so a stale
                // climb state cannot suppress swimming after the player enters the water.
                s_climbing = false;
                s_mantleAssistTicks = 0;
                return null;
            }
            if (s_cool > 0) s_cool--;
            s_tick++;

            // The terrain read is the expensive half, so it runs at 10 Hz. The KEY read is cheap
            // and must run every tick or a tap between samples is lost.
            if (s_tick % ReadEvery == 0)
            {
                try { Traverse.Read(ch); s_seen = Traverse.What; }
                catch { s_seen = Traverse.Affordance.None; }
            }

            bool up    = Control(MyControlsSpace.JUMP,   true);
            bool down  = Control(MyControlsSpace.CROUCH, true);
            bool high  = Control(MyControlsSpace.SPRINT, false);
            if (up || down)
            {
                try { Traverse.Read(ch); s_seen = Traverse.What; }
                catch { s_seen = Traverse.Affordance.None; }
            }

            if (s_climbing)
            {
                if (s_seen == Traverse.Affordance.StepUp || s_seen == Traverse.Affordance.Vault
                    || s_seen == Traverse.Affordance.Mantle)
                {
                    s_climbing = false; s_mantleAssistTicks = 0; s_cool = CooldownT;
                    string r = MoveAnim.FireOneShot(ch, "hop_mantle");
                    BeginMotion(ch, "hop_mantle");
                    Last = "wall climb -> mantle; " + r;
                    return "parkour: reached an edge; mantling up. " + r;
                }
                if (down || s_seen != Traverse.Affordance.Wall)
                {
                    s_climbing = false;
                    MoveAnim.Fire(ch, "hop_wall_end");
                    Last = down ? "wall climb dropped" : "wall edge lost";
                    return "parkour: wall climb released";
                }
                return null; // hold against the wall; Jump + Forward climbs, strafe inputs shimmy
            }
            if (s_cool > 0)
            {
                if (up || down) Blocked++;
                return null;
            }

            // ---- PARKOUR UP: the player asks to go up/over, the terrain says which move.
            if (up)
            {
                string clip = null;
                switch (s_seen)
                {
                    case Traverse.Affordance.Vault:  clip = "hop_vault";  break;
                    case Traverse.Affordance.Mantle: clip = "hop_mantle"; break;
                    case Traverse.Affordance.Gap:    clip = "hop_gap";    break;
                    case Traverse.Affordance.Wall:
                        if (Control(MyControlsSpace.FORWARD, false))
                        {
                            s_climbing = true;
                            MoveAnim.Fire(ch, "hop_wall");
                            Last = "wall climb started; hold Jump + Forward to climb";
                            return "parkour: wall contact; hold Jump + Forward to scale it";
                        }
                        clip = null; break;
                    case Traverse.Affordance.StepUp:
                        // High profile turns a kerb into a committed vault, which is the
                        // "button-hold duration raises commitment" half of the AC model.
                        clip = high ? "hop_vault" : "hop_step_up"; break;
                }
                if (clip == null) return null;          // no affordance -> STOCK JUMP, untouched
                return Fire(ch, clip, "up", high);
            }

            // ---- PARKOUR DOWN.
            if (down && s_seen == Traverse.Affordance.LedgeDrop)
                return Fire(ch, "hop_ledge_drop", "down", high);

            // ---- THE AUTOMATED PASSOVER: a kerb is beneath the player's attention.
            if (s_seen == Traverse.Affordance.StepUp && s_tick - s_lastStepUp > StepUpEvery)
            {
                bool moving = false;
                try
                {
                    var st = ch.CurrentMovementState;
                    moving = st == VRage.Game.MyCharacterMovementEnum.Walking
                          || st == VRage.Game.MyCharacterMovementEnum.Running
                          || st == VRage.Game.MyCharacterMovementEnum.Sprinting;
                }
                catch { }
                if (moving)
                {
                    s_lastStepUp = s_tick;
                    return Fire(ch, "hop_step_up", "auto", high);
                }
            }
            return null;
        }

        /// <summary>Apply a bounded upward assist before physics while the player holds on a wall.</summary>
        public static void BeforePhysics()
        {
            if (!Enabled || Suppressed) { StopMotion(); s_climbing = false; s_mantleAssistTicks = 0; return; }
            if (SwimAnim.InWater) { StopMotion(); s_climbing = false; s_mantleAssistTicks = 0; return; }
            IMyCharacter ch = PlanetWater.LocalCharacter();
            if (ch == null || ch.Physics == null) return;

            if (s_motionTicks > 0)
            {
                ApplyMotionAssist(ch);
                return;
            }
            if (!s_climbing && s_mantleAssistTicks <= 0) return;

            try
            {
                Vector3D up = ch.WorldMatrix.Up;
                double ul = up.Length();
                if (ul < 0.5) return;
                up /= ul;
                double gravity = PlanetWater.GravityAt(ch.PositionComp.GetPosition());
                if (double.IsNaN(gravity) || double.IsInfinity(gravity) || gravity < 0.1 || gravity > 40.0)
                    gravity = 9.81;
                double mass = ch.Physics.Mass;
                if (mass < 1.0) mass = 100.0;
                double verticalSpeed = Vector3D.Dot(ch.Physics.LinearVelocity, up);
                bool climbingUp = s_climbing && Control(MyControlsSpace.JUMP, false) && Control(MyControlsSpace.FORWARD, false);
                double targetSpeed = s_climbing ? (climbingUp ? 1.6 : 0.0) : 1.2;
                double accel = gravity + (targetSpeed - verticalSpeed) * 3.0;
                if (accel < 0.0) accel = 0.0;
                if (accel > 22.0) accel = 22.0;
                Vector3D force = up * (mass * accel);
                if (s_climbing)
                {
                    Vector3D forwardHold = ch.WorldMatrix.Forward;
                    forwardHold -= up * Vector3D.Dot(forwardHold, up);
                    double fhl = forwardHold.Length();
                    if (fhl > 0.1) force += forwardHold / fhl * (mass * 2.0);
                    Vector3D side = ch.WorldMatrix.Right;
                    side -= up * Vector3D.Dot(side, up);
                    if (fhl > 0.1) side -= (forwardHold / fhl) * Vector3D.Dot(side, forwardHold / fhl);
                    double sl = side.Length();
                    if (sl > 0.1)
                    {
                        side /= sl;
                        double sideIntent = (Control(MyControlsSpace.STRAFE_RIGHT, false) ? 1.0 : 0.0)
                                          - (Control(MyControlsSpace.STRAFE_LEFT, false) ? 1.0 : 0.0);
                        double sideAccel = (sideIntent - Vector3D.Dot(ch.Physics.LinearVelocity, side)) * 3.0;
                        if (sideAccel < -4.0) sideAccel = -4.0;
                        if (sideAccel > 4.0) sideAccel = 4.0;
                        force += side * (mass * sideAccel);
                    }
                }

                if (s_mantleAssistTicks > 0)
                {
                    Vector3D forward = ch.WorldMatrix.Forward;
                    forward -= up * Vector3D.Dot(forward, up);
                    double fl = forward.Length();
                    if (fl > 0.1) force += forward / fl * (mass * 2.0);
                    s_mantleAssistTicks--;
                }
                ch.Physics.AddForce(MyPhysicsForceType.APPLY_WORLD_FORCE, force, null, null);
            }
            catch (Exception e)
            {
                s_climbing = false; s_mantleAssistTicks = 0;
                try { FathomLog.Line("parkour: climb assist stopped: " + e.ToString(), true); } catch { }
            }
        }
        static string Fire(IMyCharacter ch, string clip, string how, bool high)
        {
            s_cool = CooldownT;
            if (how == "up") FiredUp++; else if (how == "down") FiredDown++; else FiredAuto++;
            string r;
            try
            {
                // Use the controller action route shared with the land locomotion driver.
                // FireOneShot schedules the matching exit after the clip finishes.
                r = MoveAnim.FireOneShot(ch, clip);
            }
            catch (Exception e) { r = "THREW: " + e.Message; }
            // The physics action must still happen if an animation trigger fails; they are
            // separate parts of traversal, and neither should silently depend on the other.
            try { BeginMotion(ch, clip); }
            catch (Exception e) { FathomLog.Line("parkour: could not start " + clip + " assist: " + e.ToString(), true); }
            Last = how + " -> " + clip + (high ? " [high profile]" : "") + "; " + r;
            return "parkour: " + s_seen + " + " + how + " -> '" + clip + "'"
                 + (high ? " (sprint held)" : "") + "  " + r;
        }

        public static string Report()
        {
            return "parkour: " + (Enabled ? "ON" : "OFF") + (Suppressed ? " (suppressed)" : "")
                 + (Traversing ? "; motion " + s_motionClip + " "
                     + (s_motionTotalTicks - s_motionTicks) + "/" + s_motionTotalTicks + " ticks" : "")
                 + "; seeing " + s_seen + "; fired up=" + FiredUp + " down=" + FiredDown
                 + " auto=" + FiredAuto + ", " + Blocked + " blocked by cooldown. Last: " + Last;
        }

        static void BeginMotion(IMyCharacter ch, string clip)
        {
            double seconds = MoveAnim.OneShotSeconds(clip);
            if (ch == null || seconds <= 0.0) return;
            Vector3D up = ch.PositionComp.GetPosition() - PlanetWater.Centre;
            double ul = up.Length();
            if (ul < 0.5) return;
            up /= ul;
            Vector3D forward = ch.WorldMatrix.Forward;
            forward -= up * Vector3D.Dot(forward, up);
            double fl = forward.Length();
            if (fl < 0.1) return;
            forward /= fl;

            double obstacleAt = double.IsNaN(Traverse.ObstacleAtM) ? 0.35 : Traverse.ObstacleAtM;
            double obstacleEnd = double.IsNaN(Traverse.ObstacleEndAtM)
                ? obstacleAt + 0.5 : Traverse.ObstacleEndAtM;
            double surfaceEnd = double.IsNaN(Traverse.SurfaceDy) ? 0.0 : Traverse.SurfaceDy;
            s_motionDistance = 0.0; s_motionArc = 0.0; s_motionEnd = 0.0; s_motionDrop = 0.0;
            switch (clip)
            {
                case "hop_step_up":
                    s_motionDistance = Math.Max(0.7, Math.Min(1.3, obstacleEnd + 0.45));
                    s_motionEnd = Math.Max(0.0, Math.Min(0.55, Traverse.ObstacleH + 0.05));
                    s_motionArc = Math.Max(0.12, Math.Min(0.35, s_motionEnd * 0.35));
                    break;
                case "hop_vault":
                    s_motionDistance = Math.Max(1.3, Math.Min(3.2, obstacleEnd + 0.9));
                    s_motionEnd = Math.Max(-0.5, Math.Min(0.5, surfaceEnd));
                    s_motionArc = Math.Max(0.65, ArcForClearance(obstacleEnd, s_motionDistance,
                                                                 Traverse.ObstacleH + 0.30));
                    break;
                case "hop_mantle":
                    s_motionDistance = Math.Max(1.5, Math.Min(3.4, obstacleEnd + 1.0));
                    s_motionEnd = Math.Max(-0.5, Math.Min(0.5, surfaceEnd));
                    s_motionArc = Math.Max(1.0, ArcForClearance(obstacleEnd, s_motionDistance,
                                                                 Traverse.ObstacleH + 0.35));
                    break;
                case "hop_gap":
                    s_motionDistance = Math.Max(1.6, Math.Min(5.0, Traverse.GapW + 1.0));
                    s_motionEnd = Math.Max(-0.5, Math.Min(0.5, surfaceEnd));
                    s_motionArc = Math.Max(0.8, Math.Min(1.8, 0.75 + Traverse.GapW * 0.18));
                    break;
                case "hop_ledge_drop":
                    s_motionDistance = 0.45;
                    s_motionArc = 0.15;
                    s_motionDrop = Math.Max(0.5, Math.Min(3.5, Traverse.DropH));
                    break;
                default:
                    return;
            }

            s_motionStart = ch.PositionComp.GetPosition();
            s_motionForward = forward;
            s_motionUp = up;
            s_motionTotalTicks = Math.Max(1, (int)Math.Ceiling(seconds * 60.0));
            s_motionTicks = s_motionTotalTicks;
            s_motionClip = clip;
        }

        static double ArcForClearance(double obstacleEnd, double distance, double clearance)
        {
            double t = obstacleEnd / Math.Max(0.1, distance);
            if (t <= 0.0 || t >= 1.0) return Math.Min(3.5, Math.Max(0.5, clearance));
            double shape = 4.0 * t * (1.0 - t);
            return Math.Min(3.5, Math.Max(0.5, clearance / shape));
        }

        static void ApplyMotionAssist(IMyCharacter ch)
        {
            try
            {
                double seconds = s_motionTotalTicks / 60.0;
                double t = 1.0 - (double)s_motionTicks / s_motionTotalTicks;
                double h = s_motionEnd * t + 4.0 * s_motionArc * t * (1.0 - t)
                         - s_motionDrop * t * t;
                double vy = s_motionEnd / seconds + 4.0 * s_motionArc * (1.0 - 2.0 * t) / seconds
                          - 2.0 * s_motionDrop * t / seconds;
                Vector3D target = s_motionStart + s_motionForward * (s_motionDistance * t)
                                               + s_motionUp * h;
                Vector3D targetVelocity = s_motionForward * (s_motionDistance / seconds)
                                        + s_motionUp * vy;
                Vector3D position = ch.PositionComp.GetPosition();
                Vector3D velocity = ch.Physics.LinearVelocity;
                double gravity = PlanetWater.GravityAt(position);
                if (double.IsNaN(gravity) || double.IsInfinity(gravity) || gravity < 0.1 || gravity > 40.0)
                    gravity = 9.81;

                Vector3D acceleration = s_motionUp * (-8.0 * s_motionArc / (seconds * seconds)
                                      - 2.0 * s_motionDrop / (seconds * seconds) + gravity)
                                      + (target - position) * 24.0
                                      + (targetVelocity - velocity) * 9.0;
                double al = acceleration.Length();
                if (al > 28.0) acceleration *= 28.0 / al;
                double mass = ch.Physics.Mass;
                if (mass < 1.0) mass = 100.0;
                ch.Physics.AddForce(MyPhysicsForceType.APPLY_WORLD_FORCE, acceleration * mass, null, null);
                if (--s_motionTicks <= 0) StopMotion();
            }
            catch (Exception e)
            {
                StopMotion();
                try { FathomLog.Line("parkour: traversal assist stopped: " + e.ToString(), true); } catch { }
            }
        }

        static void StopMotion()
        {
            s_motionTicks = s_motionTotalTicks = 0;
            s_motionClip = null;
        }

        public static void Forget()
        {
            s_tick = s_cool = s_lastStepUp = 0; s_climbing = false; s_mantleAssistTicks = 0; StopMotion(); FiredUp = FiredDown = FiredAuto = Blocked = 0;
            s_seen = Traverse.Affordance.None; Last = "nothing yet";
        }
    }
}
