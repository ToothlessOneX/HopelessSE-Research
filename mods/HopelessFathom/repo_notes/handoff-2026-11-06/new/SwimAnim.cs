using System;
using VRage.Game;
using Sandbox.ModAPI;
using Sandbox.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>
    /// *** THE PLAYER ANIMATION DOOR, FOUND. ***
    ///
    /// Owner, 2026-10-04: "we never finished adding that function because you couldnt figure out
    /// player animations. you should be able to figure it out now since you have the probe suite."
    ///
    /// He was right, and the probe suite answered it. What was recorded in PlanetWater as the
    /// reason for giving up was:
    ///
    ///   "It existed only to call PlayCharacterAnimation, no swim clip has ever been authored,
    ///    and it was measured in game making the call while the astronaut did not move."
    ///
    /// BOTH HALVES OF THAT WERE WRONG ABOUT THE CAUSE.
    ///
    /// 1. `PlayCharacterAnimation` IS NOT IN ModAPI AT ALL. Reflected over every shipped
    ///    assembly, the only declaration anywhere is
    ///    `Sandbox.Game.World.MyEntityRemoteController.PlayCharacterAnimation(String)`. There is
    ///    no ModAPI route to it, whitelisted or otherwise. The astronaut did not move because
    ///    nothing was ever being called -- not because a clip was missing.
    ///
    /// 2. The character is driven by an ANIMATION CONTROLLER STATE MACHINE, not by clip playback.
    ///    `Content/Data/AnimationControllers/AC_Astronaut.sbc` (subtype `Default_Astronaut`,
    ///    918 KB) has 25 layers, 57 state machines, 388 transitions -- and of those, **86 carry a
    ///    `Name` attribute**, which is the complete vocabulary of events that can be fired at the
    ///    astronaut from outside. A one-off clip handed to the Body layer loses to the locomotion
    ///    state every frame, which is what "the astronaut did not move" actually looked like.
    ///
    /// 3. THE DOOR IS THE EVENT NAMED `emote`, and it is the only one that reaches any state:
    ///
    ///        &lt;Transition Name="emote" From="Any" To="BeforeEmote" ... /&gt;
    ///
    ///    `From="Any"` means it fires from Idle, WalkRun, JumpFall or Jetpack alike -- which is
    ///    what a swimmer needs, because he arrives with thrusters lit.
    ///
    /// 4. AND THE TARGET STATE TAKES THE CLIP AS A PARAMETER. The `Emote` node is a
    ///    `MyObjectBuilder_AnimationTreeNodeDynamicTrack` with `&lt;DefaultAnimation&gt;Idle&lt;/DefaultAnimation&gt;`
    ///    -- a DYNAMIC track. It plays whatever animation name it is handed, which is why
    ///    `MyAnimationControllerComponent.TriggerAction(MyStringId, string[])` takes a string
    ///    array. That parameter is the animation subtype.
    ///
    /// WHITELIST, checked rather than hoped (probekit):
    ///   VRage.Game.Components.MyAnimationControllerComponent   ALLOWED (ModApi)
    ///   VRage.Utils.MyStringId                                 ALLOWED (ModApi)
    ///   VRage.Game.ModAPI.IMyCharacter                         ALLOWED (ModApi)
    ///   VRage.Game.Definitions.Animation.MyAnimationDefinition DENIED  <-- the parent-namespace
    ///       trap: VRage.Game.Definitions is listed and does NOT cover its children. So a mod may
    ///       SHIP an AnimationDefinition as SBC DATA but may never touch the type in CODE. Worth
    ///       stating because it looks like a blocker and is not one.
    ///   VRage.Generics.MyStateMachine                          DENIED (same trap)
    ///
    /// *** NO ART IS NEEDED TO PROVE THIS. *** 58 animation subtypes already ship, referenced by
    /// the 30 emotes in Content/Data/Emotes.sbc -- Stretching, Dance, Salute, Charge and so on.
    /// Any of them can be fired through the dynamic track right now. So the mechanism can be
    /// proven in engine today, and only the swim CLIP itself is art work.
    ///
    /// THREE ROUTES ARE KEPT, because which one survives is an in-engine question and I am not
    /// going to assume it again. `/swim anim &lt;clip&gt;` fires the current one; `/swim route N`
    /// switches. All three compile against the real assemblies.
    /// </summary>
    public static class SwimAnim
    {
        public enum Route
        {
            /// <summary>`IMyCharacter.TriggerCharacterAnimationEvent("emote", sync)`. No parameter,
            /// so the dynamic track falls back to its DefaultAnimation (Idle) -- expected to fire
            /// the transition but show nothing. Kept as the control case.</summary>
            CharacterEvent = 0,
            /// <summary>`TryGet` the controller component, then TriggerAction WITH the clip name.
            /// This is the one the dynamic track is built for.</summary>
            ControllerTryGet = 1,
            /// <summary>Same call, reached by `Components.Get&lt;T&gt;()`. Separate because a
            /// container miss and a null component look identical from outside.</summary>
            ControllerGet = 2
        }

        public static Route Which = Route.ControllerTryGet;

        /// <summary>The event the controller listens for. NOT a guess -- read out of
        /// AC_Astronaut.sbc, where it is the only named transition with From="Any".</summary>
        public const string EventName = "emote";

        /// <summary>
        /// The clip. `Stretching` is a SHIPPED emote animation and is a placeholder chosen to
        /// prove the pipeline, not because it looks like swimming. A real swim clip is a .mwm
        /// authored in Blender with the SE exporter and shipped as an AnimationDefinition.
        /// </summary>
        public static string Clip = "Stretching";

        public static int Fired, Failed;
        public static string LastResult = "not fired";

        /// <summary>
        /// Fire `clip` at the character. Returns a human-readable result rather than a bool,
        /// because "it did nothing" needs to be distinguishable from "the component was absent".
        /// </summary>
        /// <summary>
        /// *** WHY THE EMOTE NEVER PLAYED, FOUND IN THE CONTROLLER ITSELF. ***
        ///
        /// Owner, 2026-10-04: "the character didnt move when i used the command."
        ///
        /// The call was right and the transition fires. `BeforeEmote` is a PassThrough, and it has
        /// TWO exits:
        ///
        ///     &lt;Transition From="BeforeEmote" To="JetpackSwitcher"&gt;  flying == 1
        ///     &lt;Transition From="BeforeEmote" To="Emote"&gt;            flying == 0
        ///
        /// **If `flying` is 1, the emote is routed to JetpackSwitcher and the Emote node is never
        /// reached.** Every exit FROM `Emote` bails the same way -- to JetpackSwitcher when
        /// flying, to JumpFall when falling. So the vanilla controller REFUSES to play any emote
        /// while the character is airborne, and a swimmer floating in water is exactly that.
        ///
        /// That is a structural refusal, not a bug and not something a mod can condition around:
        /// `flying` is set by the engine from the character's movement state, and
        /// `VRage.Generics.IMyVariableStorage&lt;float&gt;` -- the only way to read or write a
        /// controller variable -- is DENIED to mods (VRage.Generics is not a listed namespace).
        ///
        /// `MyCharacterMovementEnum` IS allowed, so the movement state is logged at the exact
        /// moment of the trigger. That turns the diagnosis into a record instead of an argument.
        /// </summary>
        public static MyCharacterMovementEnum LastState;

        public static string Play(IMyCharacter ch, string clip)
        {
            if (ch == null) { LastResult = "no character"; Failed++; return LastResult; }
            if (string.IsNullOrEmpty(clip)) clip = Clip;
            string state = "unknown";
            try { LastState = ch.CurrentMovementState; state = LastState.ToString(); } catch { }
            try
            {
                switch (Which)
                {
                    case Route.CharacterEvent:
                        ch.TriggerCharacterAnimationEvent(EventName, true);
                        LastResult = "route CharacterEvent: fired '" + EventName
                                   + "' with NO clip parameter, so the dynamic track plays its"
                                   + " DefaultAnimation (Idle). This is the control case.";
                        break;

                    case Route.ControllerTryGet:
                    {
                        MyAnimationControllerComponent acc;
                        if (!ch.Components.TryGet<MyAnimationControllerComponent>(out acc) || acc == null)
                        {
                            LastResult = "route ControllerTryGet: the character has NO "
                                       + "MyAnimationControllerComponent -- that is the finding, "
                                       + "not a failure of the call.";
                            Failed++; return LastResult;
                        }
                        acc.TriggerAction(MyStringId.GetOrCompute(EventName), new string[] { clip });
                        LastResult = "route ControllerTryGet: TriggerAction('" + EventName
                                   + "', ['" + clip + "']) returned without throwing.";
                        break;
                    }

                    case Route.ControllerGet:
                    {
                        var acc = ch.Components.Get<MyAnimationControllerComponent>();
                        if (acc == null)
                        {
                            LastResult = "route ControllerGet: Components.Get returned null.";
                            Failed++; return LastResult;
                        }
                        acc.TriggerAction(MyStringId.GetOrCompute(EventName), new string[] { clip });
                        LastResult = "route ControllerGet: TriggerAction('" + EventName
                                   + "', ['" + clip + "']) returned without throwing.";
                        break;
                    }
                }
                Fired++;
                // SAYING SO IS NOT SEEING IT. The call not throwing proves the API accepted the
                // name; only the owner's eyes prove the astronaut moved. Stated here so the log
                // can never be mistaken for a success.
                // THE MOVEMENT STATE IS THE WHOLE DIAGNOSIS. Flying/falling means the
                // controller routes BeforeEmote to JetpackSwitcher and the clip never plays.
                bool airborne = LastState == MyCharacterMovementEnum.Flying
                             || LastState == MyCharacterMovementEnum.Falling
                             || LastState == MyCharacterMovementEnum.Jump;
                LastResult += " state=" + state
                           + (airborne
                              ? "  <-- AIRBORNE, so the controller sends BeforeEmote to"
                                + " JetpackSwitcher and the Emote node is NEVER REACHED."
                                + " This clip cannot play in this state. Try it standing on land."
                              : "  (not airborne, so the Emote node is reachable -- if he still"
                                + " did not move, the fault is the clip name or the route)");
                return LastResult;
            }
            catch (Exception e)
            {
                Failed++;
                LastResult = "route " + Which + " THREW: " + e.Message;
                return LastResult;
            }
        }

        // ================================================================================
        //  THE SWIM STATE, DRIVEN ON THE WATER EDGE
        // ================================================================================
        //
        // This is the payoff of owning the controller. `HopelessAstronaut` ships a `Swim` node in
        // SMBody with a FIXED clip and two NAMED transitions:
        //
        //     <Transition Name="swim_start" From="Any" To="Swim" />
        //     <Transition Name="swim_stop"  From="Swim" To="Idle" />
        //
        // Neither carries a `flying` condition, which is the entire reason the vanilla controller
        // could not be used. And because the node holds a fixed clip rather than a dynamic track,
        // the ONE-ARGUMENT `TriggerCharacterAnimationEvent` is enough -- no parameter, no
        // `VRage.Generics` (which is denied to mods anyway).
        //
        // FIRED ON THE EDGE, NOT PER TICK. A transition re-fired every frame with Sync="Restart"
        // would restart the clip 60 times a second and look frozen -- the same shape as the
        // splash-fountain bug. So entry fires once on dry->wet and exit once on wet->dry.
        //
        // IF THE OWNER IS NOT USING OUR CHARACTER, NOTHING HAPPENS. The vanilla astronaut has no
        // `swim_start` transition, so the event is simply ignored. That is why this is safe to
        // leave on: it is a no-op on `Default_Astronaut` rather than an error.
        public static bool DriveSwimState = true;
        public static int Entered, Exited;
        static bool s_inSwim;
        static long s_characterId;
        static int s_moveDelayTicks;
        static int s_poseDelayTicks;
        static string s_activePose;
        static string s_pendingPose;

        public static bool InWater { get { return s_inSwim; } }

        public static void SetWet(IMyCharacter ch, bool wet)
        {
            if (!DriveSwimState || ch == null) return;
            if (s_characterId != ch.EntityId)
            {
                s_characterId = ch.EntityId;
                s_inSwim = false; s_moving = false; s_moveDelayTicks = 0;
                s_poseDelayTicks = 0; s_activePose = null; s_pendingPose = null;
            }
            if (wet == s_inSwim) return;              // only the edge
            try
            {
                string eventName = wet ? "swim_start" : "swim_stop";
                MoveAnim.Fire(ch, eventName);
                s_inSwim = wet;
                s_activePose = wet ? "SwimIdle" : null;
                s_poseDelayTicks = 0; s_pendingPose = null;
                s_moveDelayTicks = wet ? 1 : 0;
                if (!wet) s_moving = false;              // so the next entry re-fires swim_move
                if (wet) Entered++; else Exited++;
                FathomLog.Line("swim anim: fired '" + (wet ? "swim_start" : "swim_stop")
                    + "' (state " + ch.CurrentMovementState
                    + "). Expected state " + (wet ? "SwimIdle" : "Idle")
                    + "; " + MoveAnim.LastResult, true);
            }
            catch (Exception e)
            {
                DriveSwimState = false;
                FathomLog.Line("swim anim: OFF -- " + e.Message, true);
            }
        }

        public static void ForgetState() { s_inSwim = false; s_moving = false; s_moveDelayTicks = 0; s_poseDelayTicks = 0; s_activePose = null; s_pendingPose = null; s_characterId = 0; Entered = Exited = 0; }

        static bool s_moving;
        public static int Strokes;

        /// <summary>
        /// Drive tread, forward stroke, and vertical swim states from live controls.
        /// State changes are edge-triggered so looping tracks are not restarted every tick.
        /// </summary>
        static bool Pressed(MyStringId control)
        {
            try { return MyAPIGateway.Input != null && MyAPIGateway.Input.IsGameControlPressed(control); }
            catch { return false; }
        }

        static void MovePose(IMyCharacter ch, string pose)
        {
            if (pose == "Swim") MoveAnim.Fire(ch, "swim_move");
            else if (pose == "SwimIdle")
            {
                if (s_activePose == "Swim") MoveAnim.Fire(ch, "swim_hold");
            }
            else if (pose == "HopSwimUp") MoveAnim.Fire(ch, "hop_swim_up");
            else if (pose == "HopSwimDown") MoveAnim.Fire(ch, "hop_swim_down");
            s_activePose = pose;
        }

        /// <summary>
        /// Drive tread, forward stroke, and vertical swim states from live controls.
        /// State changes are edge-triggered so looping tracks are not restarted every tick.
        /// </summary>
        /// <summary>
        /// Sample the same waterline, body geometry, suit buoyancy and ground contact as the
        /// physics path, then drive the custom swim states for the local character.
        /// </summary>
        public static void UpdateFromWater(IMyCharacter ch)
        {
            if (!DriveSwimState || ch == null) return;
            try
            {
                if (!PlanetWater.Bound || ch.Physics == null || ch.PositionComp == null)
                {
                    SetWet(ch, false);
                    return;
                }

                Vector3D p = ch.PositionComp.GetPosition();
                double depth = PlanetWater.DepthAt(p);
                if (!(depth > 0.0))
                {
                    SetWet(ch, false);
                    return;
                }

                double heightM, bottomOffsetM;
                PlanetWater.CharacterExtent(ch, out heightM, out bottomOffsetM);
                double submerged = Suit.Enabled
                    ? Suit.SubmergedFraction(depth - bottomOffsetM, heightM) : 1.0;
                double radius = (p - PlanetWater.Centre).Length();
                bool feetDown = (radius + bottomOffsetM) - PlanetWater.GroundRadius(p) < 0.3;
                double mass = ch.Physics.Mass;
                if (!(mass > 0.0)) mass = 100.0;
                bool sealedSuit = PlanetWater.HelmetSealed(ch);
                double meanDensity = Suit.MeanDensityKgM3(mass, sealedSuit);
                double liquidDensity = WaterPhysics.DensityOf(WaterLiquids.At(p));   // 2026-11-06
                double speed = ch.Physics.LinearVelocity.Length();
                SwimState state = Swim.StateFor(submerged, feetDown, meanDensity,
                                                     liquidDensity, speed);
                bool swimming = state == SwimState.Swimming
                             || state == SwimState.Treading
                             || state == SwimState.Sinking;
                SetWet(ch, swimming);
                if (!swimming) return;

                bool moving = Pressed(MyControlsSpace.FORWARD) || Pressed(MyControlsSpace.BACKWARD)
                           || Pressed(MyControlsSpace.STRAFE_LEFT) || Pressed(MyControlsSpace.STRAFE_RIGHT);
                SetMoving(ch, moving);
            }
            catch (Exception e)
            {
                FathomLog.Line("swim anim: water-state sample failed: " + e.Message);
            }
        }

        public static void SetMoving(IMyCharacter ch, bool moving)
        {
            if (!DriveSwimState || ch == null) return;
            if (!s_inSwim) { s_moving = false; return; }
            if (s_moveDelayTicks > 0) { s_moveDelayTicks--; return; }
            if (s_poseDelayTicks > 0)
            {
                s_poseDelayTicks--;
                if (s_poseDelayTicks == 0 && !string.IsNullOrEmpty(s_pendingPose))
                {
                    string pending = s_pendingPose; s_pendingPose = null;
                    MovePose(ch, pending);
                }
                return;
            }

            bool up = Pressed(MyControlsSpace.JUMP);
            bool down = Pressed(MyControlsSpace.CROUCH);
            string desired = down ? "HopSwimDown" : (up ? "HopSwimUp" : (moving ? "Swim" : "SwimIdle"));
            if (desired == s_activePose) { s_moving = moving; return; }

            if (s_activePose == "HopSwimUp" || s_activePose == "HopSwimDown")
            {
                MoveAnim.Fire(ch, s_activePose == "HopSwimUp" ? "hop_swim_up_end" : "hop_swim_down_end");
                s_activePose = "SwimIdle";
                s_pendingPose = desired == "SwimIdle" ? null : desired;
                s_poseDelayTicks = 1;
                s_moving = moving;
                return;
            }

            MovePose(ch, desired);
            s_moving = moving;
            if (desired == "Swim") Strokes++;
            FathomLog.Line("swim anim: state -> " + desired + ".", true);
        }
        public static string Report()
        {
            return "swim anim: route " + Which + ", event '" + EventName + "', clip '" + Clip
                 + "', last state " + LastState
                 + "; swim state: " + (s_inSwim ? "IN" : "out")
                 + ", entered " + Entered + ", exited " + Exited
                 + ", drive " + (DriveSwimState ? "on" : "OFF")
                 + "'; fired " + Fired + ", failed " + Failed + "; last: " + LastResult;
        }

        public static void Forget() { Fired = Failed = 0; LastResult = "not fired"; ForgetState(); }
    }
}
