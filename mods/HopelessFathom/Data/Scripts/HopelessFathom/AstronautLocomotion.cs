using System;
using Sandbox.ModAPI;
using Sandbox.Game;
using VRage.Game.ModAPI;
using VRage.Utils;

namespace HopelessFathom
{
    /// <summary>Maps the engine's real movement state to the custom Astronaut's animation graph.</summary>
    public static class AstronautLocomotion
    {
        public static bool Enabled = true;
        static long s_characterId;
        static string s_active;
        static bool s_wasAirborne;

        static bool Pressed(MyStringId control)
        {
            try { return MyAPIGateway.Input != null && MyAPIGateway.Input.IsGameControlPressed(control); }
            catch { return false; }
        }

        static bool IsAirborne(string state)
        {
            return state.IndexOf("jump", StringComparison.OrdinalIgnoreCase) >= 0
                || state.IndexOf("fall", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static string GroundAnimation(string state)
        {
            bool forward = Pressed(MyControlsSpace.FORWARD);
            bool backward = Pressed(MyControlsSpace.BACKWARD);
            bool left = Pressed(MyControlsSpace.STRAFE_LEFT);
            bool right = Pressed(MyControlsSpace.STRAFE_RIGHT);
            bool crouch = Pressed(MyControlsSpace.CROUCH)
                       || state.IndexOf("crouch", StringComparison.OrdinalIgnoreCase) >= 0;
            bool reportedMove = state.IndexOf("walk", StringComparison.OrdinalIgnoreCase) >= 0
                             || state.IndexOf("run", StringComparison.OrdinalIgnoreCase) >= 0
                             || state.IndexOf("sprint", StringComparison.OrdinalIgnoreCase) >= 0
                             || state.IndexOf("strafe", StringComparison.OrdinalIgnoreCase) >= 0;
            bool moving = forward || backward || left || right || reportedMove;
            if (crouch) return moving ? "hop_crouch_walk" : "hop_crouch";
            if (state.IndexOf("sprint", StringComparison.OrdinalIgnoreCase) >= 0) return "hop_sprint";
            if (state.IndexOf("run", StringComparison.OrdinalIgnoreCase) >= 0) return "hop_run";
            if (left && !forward && !backward) return "hop_strafe_l";
            if (right && !forward && !backward) return "hop_strafe_r";
            if (backward && !forward) return null;
            if (moving && (forward || reportedMove)) return "hop_walk";
            return null;
        }

        static void Fire(IMyCharacter ch, string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            MoveAnim.Fire(ch, name);
            s_active = name;
        }

        /// <summary>Call once per client simulation tick for the local Astronaut.</summary>
        public static string Tick(IMyCharacter ch)
        {
            if (!Enabled || ch == null) return null;
            if (s_characterId != ch.EntityId)
            {
                s_characterId = ch.EntityId;
                s_active = null;
                s_wasAirborne = false;
            }

            if (Parkour.Climbing)
            {
                s_active = null;
                s_wasAirborne = false;
                return null;
            }
            if (SwimAnim.InWater)
            {
                s_active = null;
                s_wasAirborne = false;
                return null;
            }

            // Parkour and jump/land clips own the body until their measured end event fires.
            if (MoveAnim.HasPendingOneShot)
            {
                string pending = MoveAnim.PendingOneShot;
                s_active = pending == "hop_jump" || pending == "hop_land" ? pending : null;
                return null;
            }

            string state;
            try { state = ch.CurrentMovementState.ToString(); }
            catch { return null; }
            bool airborne = IsAirborne(state);
            if (airborne)
            {
                s_wasAirborne = true;
                string air = state.IndexOf("jump", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "hop_jump" : "hop_fall";
                if (air != s_active)
                {
                    if (air == "hop_jump")
                    {
                        MoveAnim.FireOneShot(ch, air);
                        s_active = air;
                        return "astronaut anim: " + state + " -> " + air;
                    }
                    Fire(ch, air);
                    return "astronaut anim: " + state + " -> " + air;
                }
                return null;
            }

            if (s_wasAirborne)
            {
                s_wasAirborne = false;
                MoveAnim.FireOneShot(ch, "hop_land");
                s_active = "hop_land";
                return "astronaut anim: landed -> hop_land";
            }

            string desired = GroundAnimation(state);
            if (desired == s_active) return null;
            if (desired != null)
            {
                Fire(ch, desired);
                return "astronaut anim: " + state + " -> " + desired;
            }

            if (!string.IsNullOrEmpty(s_active))
            {
                string end = s_active + "_end";
                MoveAnim.Fire(ch, end);
                string previous = s_active;
                s_active = null;
                return "astronaut anim: " + previous + " -> idle";
            }
            return null;
        }

        public static void Forget()
        {
            s_characterId = 0;
            s_active = null;
            s_wasAirborne = false;
        }
    }
}