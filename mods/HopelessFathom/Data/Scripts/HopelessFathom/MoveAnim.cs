using System;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>
    /// FIRE A NAMED TRANSITION IN OUR OWN ANIMATION CONTROLLER.
    ///
    /// Owner, 2026-10-04, after the movement set was deployed: "didnt notice a difference in game".
    /// Correct, and expected from what had actually been shipped. TWO things were missing and
    /// NEITHER of them was the clips:
    ///
    ///   1. The character was still Keen's `Default_Astronaut`, so `AC_Hopeless` -- and every one
    ///      of our 23 states -- was never loaded into the running character at all.
    ///   2. NOTHING FIRED THE TRANSITIONS. All 36 are `From="Any"` and carry a NAME, which means
    ///      they are entered only by an explicit trigger. `Traverse` classifies Vault, Mantle,
    ///      StepUp, LedgeDrop and Gap every time it reads -- and never told the animation system.
    ///      The sensor and the clips were built; the wire between them was not.
    ///
    /// This is that wire, plus a way to prove it by hand before it is made automatic.
    ///
    /// WHY A NAMED TRANSITION AND NOT A BLEND VARIABLE. A node's `Speed` is a literal in the sbc
    /// and `VRage.Generics.IMyVariableStorage&lt;float&gt;` is DENIED to mods, so a mod cannot
    /// write a controller variable. `TriggerAction(MyStringId, string[])` carrying the transition
    /// NAME is the only handle mod code has on this state machine.
    /// </summary>
    public static class MoveAnim
    {
        public static string LastName = "-";
        public static string LastResult = "not fired yet";
        public static int Fired, Failed;

        /// <summary>Fire transition `name`. Returns what happened, in words, for the log.</summary>
        public static string Fire(IMyCharacter ch, string name)
        {
            if (ch == null) { LastResult = "no character"; Failed++; return LastResult; }
            if (string.IsNullOrEmpty(name)) { LastResult = "no transition name"; Failed++; return LastResult; }
            LastName = name;
            string state = "unknown";
            try { state = ch.CurrentMovementState.ToString(); } catch { }
            MyAnimationControllerComponent acc = null;
            bool controllerRoute = false;
            bool characterEventRoute = false;
            string controllerError = null;
            string characterEventError = null;
            try { acc = ch.Components.Get<MyAnimationControllerComponent>(); }
            catch (Exception e) { controllerError = e.Message; }
            if (acc != null)
            {
                try { acc.TriggerAction(MyStringId.GetOrCompute(name)); controllerRoute = true; }
                catch (Exception e) { controllerError = e.Message; }
            }
            else if (controllerError == null) controllerError = "controller component is missing";
            try { ch.TriggerCharacterAnimationEvent(name, false); characterEventRoute = true; }
            catch (Exception e) { characterEventError = e.Message; }
            if (!controllerRoute && !characterEventRoute)
            {
                LastResult = "both animation routes failed for '" + name + "': controller="
                           + controllerError + "; character event=" + characterEventError;
                Failed++; return LastResult;
            }
            Fired++;
            // TriggerAction returns void and does not report whether the transition matched.
            // The character event is also fired: controller builds can expose one route but not
            // the other, and doing both once on an edge keeps swim and movement transitions from
            // silently depending on which route the character definition wires up.
            LastResult = "fired '" + name + "' via "
                       + (controllerRoute ? "controller" : "")
                       + (controllerRoute && characterEventRoute ? "+" : "")
                       + (characterEventRoute ? "character event" : "")
                       + "; state=" + state
                       + ". A void return still does not confirm the state changed.";
            return LastResult;
        }

        /// <summary>The transition that plays a given Traverse affordance, or null for none.</summary>
        public static string ForAffordance(Traverse.Affordance a)
        {
            switch (a)
            {
                case Traverse.Affordance.StepUp:    return "hop_step_up";
                case Traverse.Affordance.Vault:     return "hop_vault";
                case Traverse.Affordance.Mantle:    return "hop_mantle";
                case Traverse.Affordance.LedgeDrop: return "hop_ledge_drop";
                case Traverse.Affordance.Gap:       return "hop_gap";
                case Traverse.Affordance.Wall:      return "hop_wall";
                default:                            return null;
            }
        }


        // ================================================================================
        // THE MEASUREMENT, NOT THE GUESS.
        //
        // Owner, 2026-10-04: "I dont want you to guess, This is bullshit. Yuo should know
        // better by now." Correct. After `/anim vault` did nothing I held three hypotheses
        // -- our controller is not loaded / `From="Any"` is wrong / TriggerAction is not the
        // mechanism -- and reached for the SECOND without ever testing the FIRST. So this
        // reads the first one out of the running game instead.
        //
        // WHAT I TRIED TO BUILD FIRST, AND WHY IT IS NOT HERE. The obvious probe walks the
        // live state machine: `acc.Controller.GetLayerByIndex(i)`, `layer.CurrentNode`,
        // `layer.FindTransitionWithStart(id)` -- which would have printed every transition
        // with its real start node and settled hypothesis (b) by reading too. It all exists
        // in the assemblies and I had it written. `probekit/whitelist.py query` then said:
        //
        //   VRageRender.Animations.MyAnimationController.GetLayerByIndex   DENIED
        //   VRage.Generics.MySingleStateMachine.CurrentNode                DENIED
        //   VRage.Generics.MyStateMachine.FindTransitionWithStart          DENIED
        //   VRage.Generics.MySingleStateMachine.SetState                   DENIED
        //
        // `VRage.Generics` and `VRageRender.Animations` are not listed at any level. The
        // ancestor `VRage` IS listed and does NOT cover them -- probekit's own README proves
        // parents never cover children -- and the record's existing finding that
        // `IMyVariableStorage<float>` is denied is that same namespace, confirmed in game.
        // So the live state machine is unreadable from a mod, full stop. `SetState` would
        // have been the shortcut that forces a node directly past every condition, and it is
        // shut as well. Both are recorded here so neither is attempted a third time.
        //
        // WHAT IS LEFT STILL SETTLES (a), the one that matters: if our controller is not
        // loaded then the transition shape CANNOT be the cause and tuning it is wasted work.
        //
        //   MyAnimationControllerComponent.SourceId          ALLOWED (ModApi) -- the
        //       animation controller definition the live character is ACTUALLY using.
        //   MyAnimationControllerComponent.LastFrameActions  ALLOWED (ModApi) -- whether the
        //       action name reached the component at all. Bears on (c).
        //   IMyCharacter.Definition.Id.SubtypeName           ALLOWED (ModApi)
        //
        // On `.Id.SubtypeName`: probekit reports `VRage.Game.MyDefinitionId` as an explicitly
        // listed type targeting Ingame and so calls it denied to mods. That is the TOOL being
        // over-strict about precedence, not the game. `SeaBed.cs`, `Water.cs`, `Traverse.cs`
        // and `EarthLike.cs` all read `.Id.SubtypeName`, and that mod is the one running in
        // game right now. An explicit Ingame type entry does not subtract from the
        // `VRage.Game` namespace's ModApi grant. Measured against a live mod, not assumed.
        // ================================================================================

        /// <summary>The animation controller our clips live in.</summary>
        public const string Ours = "Hopeless_Astronaut";

        // 2026-11-05 workshop release: Fathom ships without Hopeless Astronaut. Parkour, the Astronaut locomotion and the clip pumps
        // run only when the character's live animation controller is ours; otherwise they stay idle, silently: never a message on
        // screen (owner: "that type of constant nagging will lead the negative feedback"), one line in Fathom's log a session.
        static long s_oursFor = -1; static bool s_ours, s_oursLogged;
        /// <summary>Is the Hopeless Astronaut animation controller live on this character? Read from the running game, cached a character.</summary>
        public static bool OursLive(IMyCharacter ch)
        {
            if (ch == null) return false;
            long id = ch.EntityId;
            if (id == s_oursFor) return s_ours;
            string live = "?";
            try { var acc = ch.Components.Get<MyAnimationControllerComponent>(); if (acc != null) live = acc.SourceId.SubtypeName; } catch { }
            s_oursFor = id; s_ours = live != null && live.StartsWith(Ours, StringComparison.Ordinal);   // Hopeless_Astronaut, Hopeless_Astronaut_Female, ... (the Astronaut drives "Hopeless_Astronaut*")
            if (s_oursLogged) return s_ours;
            s_oursLogged = true;
            FathomLog.Line(s_ours ? "astronaut animations: ON -- the character runs " + live + " (parkour, locomotion and clip pumps active)"
                                  : "astronaut animations: off -- the character runs '" + live + "', not " + Ours + " (parkour, locomotion and clip pumps idle; water, swimming and buoyancy unaffected)");
            return s_ours;
        }

        /// <summary>Read the live animation state out of the running game. No inference.</summary>
        public static System.Collections.Generic.List<string> Diag(IMyCharacter ch)
        {
            var o = new System.Collections.Generic.List<string>();
            if (ch == null) { o.Add("diag: no character"); return o; }

            MyAnimationControllerComponent acc = null;
            try { acc = ch.Components.Get<MyAnimationControllerComponent>(); }
            catch (Exception e) { o.Add("diag: Components.Get THREW: " + e.Message); return o; }
            if (acc == null) { o.Add("diag: no MyAnimationControllerComponent"); return o; }

            // (a) WHICH ANIMATION CONTROLLER IS LIVE. This is the whole question.
            string live = "?";
            try
            {
                live = acc.SourceId.SubtypeName;
                o.Add("diag: live AnimationController SubtypeName = '" + live + "'");
            }
            catch (Exception e) { o.Add("diag: SourceId THREW: " + e.Message); }

            try
            {
                string sub = "?";
                var def = ch.Definition;
                if (def != null) sub = def.Id.SubtypeName;
                o.Add("diag: character subtype='" + sub + "'  movementState="
                    + ch.CurrentMovementState.ToString());
            }
            catch (Exception e) { o.Add("diag: character subtype THREW: " + e.Message); }

            // (c) DID THE NAME EVEN REACH THE COMPONENT.
            try
            {
                var la = acc.LastFrameActions;
                string s = "";
                if (la != null)
                    for (int i = 0; i < la.Count; i++) s += (i > 0 ? "," : "") + la[i].ToString();
                o.Add("diag: LastFrameActions=[" + s + "] count="
                    + (la == null ? -1 : la.Count)
                    + "  (this is the CURRENT frame's queue, so empty is normal unless a"
                    + " trigger fired in the same tick)");
            }
            catch (Exception e) { o.Add("diag: LastFrameActions THREW: " + e.Message); }

            // THE VERDICT, stated so it cannot be read the wrong way round.
            if (live == "?")
                o.Add("diag: VERDICT -- SourceId could not be read, so NOTHING is concluded."
                    + " An absence is only evidence if the search could have found the thing.");
            else if (live == Ours)
                o.Add("diag: VERDICT -- our controller IS loaded. Hypothesis (a) is dead and"
                    + " the fault is the trigger or the transition shape."
                    + " Next: /anim raw emote.");
            else
                o.Add("diag: VERDICT -- the live controller is '" + live + "', NOT '" + Ours
                    + "'. None of our 23 states or 36 transitions exist in the running"
                    + " character, so no trigger name can ever match and the transition shape"
                    + " is irrelevant. Fix the character definition, then RESPAWN -- a reload"
                    + " keeps the saved character entity and its old definition.");
            return o;
        }


        // ================================================================================
        // THE BONE PROBE -- measure whether ANYTHING moved, instead of asking him to look.
        //
        // Owner, 2026-10-04: "Still not fucking working". By this point every static link had
        // been verified and all of them were fine:
        //   * SourceId == Hopeless_Astronaut, so our controller IS live.
        //   * the clips LOAD -- the game log's `Cannot load MWM track` is gone after the tag
        //     dictionary repair.
        //   * the clips ANIMATE -- vault swings a thigh 72 deg, sprint 42 deg, measured out of
        //     the .mwm keys themselves, so they are not static poses.
        //   * `Any` exists in SMBody as Type=AnyExceptTarget, which is enum 3, so
        //     `MyAnimationControllerComponentLoadFromDef.InitLayerNodes` DOES expand
        //     `From="Any"` into a real out-transition on every node, `Idle` included. Read out
        //     of the IL: the matcher in `MyStateMachineNode.ExpandInternal` only ever scans
        //     `cursor.Node.OutTransitions`, so that expansion is the whole reason From="Any"
        //     works at all -- there is no runtime wildcard.
        //   * a nil `<Priority>` is fine: the IL starts best=int.MaxValue and skips on
        //     `candidate > best`, so MaxValue vs MaxValue does not skip.
        //   * `TriggerAction` reached the component without throwing.
        //
        // So the question is purely runtime: IS THE TRANSITION BEING TAKEN? There is no
        // mod-legal way to ask the state machine (VRage.Generics is denied). But
        // `BoneAbsoluteTransforms` and `CharacterBones` ARE allowed, so the skeleton itself can
        // be sampled -- and a clip that plays MUST move bones.
        //
        // AND IT TESTS KEEN'S OWN CLIP IN THE SAME RUN. `emote` is Keen's transition, in our
        // controller, From="Any" To="BeforeEmote", conditions sitting==0 and crouch==0, both
        // satisfied while Standing. Firing it beside ours splits the remaining space in two
        // with no judgement call left to make:
        //
        //   emote moves bones, hop_vault does not  -> the trigger path works; the fault is our
        //                                             node, our clip, or our transition.
        //   NEITHER moves bones                    -> the trigger path itself is dead and
        //                                             nothing in our sbc is the cause.
        //   both move bones                        -> it IS playing, and the complaint is that
        //                                             it looks wrong, which is a different job.
        //
        // `get_LastFrameActions` is a STUB -- its IL is `ldnull; ret`, it ALWAYS returns null.
        // That is why the earlier diag printed count=-1. It is not a signal and is not used
        // here. Also recorded from the IL: `TriggerAction` returns silently without doing
        // anything when `m_componentValid` is false, so the probe reports that it fired and
        // lets the bone numbers speak rather than trusting the call.
        // ================================================================================

        const int BoneSamples = 48;          // ~0.8 s at 60 Hz, longer than the shortest clip
        static int s_tick;
        static string s_phase = "";
        static float[] s_base;
        static float s_maxMove;
        static int s_bonesMoved;
        static string s_emoteResult  = "(not run)";
        static string s_oursResult   = "(not run)";
        static string s_forcedResult = "(not run)";
        static bool s_force;
        public static float LastSpeedSeen = -1f;
        static IMyCharacter s_ch;
        static string s_pendingName;

        /// <summary>Sum of |translation| over all bones -- one number that changes if the pose does.</summary>
        static float[] Snapshot(MyAnimationControllerComponent acc)
        {
            var m = acc.BoneAbsoluteTransforms;
            if (m == null) return null;
            var o = new float[m.Length * 3];
            for (int i = 0; i < m.Length; i++)
            {
                var t = m[i].Translation;
                o[i * 3] = t.X; o[i * 3 + 1] = t.Y; o[i * 3 + 2] = t.Z;
            }
            return o;
        }

        /// <summary>Start the two-phase probe. Call Pump() every tick afterwards.</summary>
        public static string ProbeStart(IMyCharacter ch)
        {
            if (ch == null) return "probe: no character";
            var acc = ch.Components.Get<MyAnimationControllerComponent>();
            if (acc == null) return "probe: no MyAnimationControllerComponent";
            var snap = Snapshot(acc);
            if (snap == null) return "probe: BoneAbsoluteTransforms is null -- cannot measure";
            s_ch = ch; s_emoteResult = "(pending)"; s_oursResult = "(pending)";
            s_forcedResult = "(pending)"; s_force = false;
            s_phase = "emote"; s_pendingName = "emote";
            s_tick = 0; s_base = null; s_maxMove = 0f; s_bonesMoved = 0;
            string view = "?";
            try { view = ch.IsInFirstPersonView ? "FIRST PERSON" : "third person"; } catch { }
            float cd = -1f; try { cd = acc.CameraDistance; } catch { }
            return "probe: measuring " + acc.BoneAbsoluteTransforms.Length + " bones. view="
                 + view + " cameraDistance=" + cd.ToString("F2")
                 + ". Firing Keen's 'emote' first, then 'hop_vault'. Results in ~2 s.";
        }

        /// <summary>Drive the probe. Returns a finished line, or null while still running.</summary>
        public static string Pump()
        {
            if (s_phase.Length == 0 || s_ch == null) return null;
            MyAnimationControllerComponent acc;
            try { acc = s_ch.Components.Get<MyAnimationControllerComponent>(); }
            catch { s_phase = ""; return "probe: character went away"; }
            if (acc == null) { s_phase = ""; return "probe: component went away"; }

            if (s_base == null)                       // tick 0: baseline, then fire
            {
                s_base = Snapshot(acc);
                if (s_base == null) { s_phase = ""; return "probe: no bone data"; }
                try { acc.TriggerAction(MyStringId.GetOrCompute(s_pendingName)); }
                catch (Exception e) { s_phase = ""; return "probe: TriggerAction threw: " + e.Message; }
                s_tick = 0; s_maxMove = 0f; s_bonesMoved = 0;
                return null;
            }

            // *** THE CAUSE, READ OUT OF THE IL. ***
            // MyAnimationControllerComponent.Update does, every frame:
            //     DeltaTimeInSecondsForMainLayer = 0.0166666675f * MainLayerAnimationSpeed
            // so the MAIN LAYER'S CLOCK IS MULTIPLIED BY THAT FIELD. The engine drives it from
            // the character's movement so footsteps do not slide, which means that standing
            // still it is at or near ZERO -- and a one-shot entered while standing never
            // advances past frame 0. The ~1 cm the first probe measured was the transition
            // blending in and nothing after it. `/anim cal` is the proof: 0.9412 m while
            // Running on the same ruler, 0.0098 m while Standing.
            //
            // The field is a public float and ALLOWED (ModApi), so phase three re-asserts it
            // EVERY TICK -- the engine writes it every frame from MyCharacter, so writing it
            // once would be overwritten immediately.
            try { LastSpeedSeen = acc.MainLayerAnimationSpeed; } catch { }
            if (s_force)
            {
                try { acc.MainLayerAnimationSpeed = 1.0f; } catch { }
            }

            var now = Snapshot(acc);
            if (now != null && now.Length == s_base.Length)
            {
                int moved = 0;
                for (int i = 0; i + 2 < now.Length; i += 3)
                {
                    float dx = now[i] - s_base[i];
                    float dy = now[i + 1] - s_base[i + 1];
                    float dz = now[i + 2] - s_base[i + 2];
                    float d = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (d > s_maxMove) s_maxMove = d;
                    if (d > 0.001f) moved++;           // 1 mm, well above float noise
                }
                if (moved > s_bonesMoved) s_bonesMoved = moved;
            }

            s_tick++;
            if (s_tick < BoneSamples) return null;

            string line = "max bone travel " + s_maxMove.ToString("F4") + " m, "
                        + s_bonesMoved + " bones moved >1mm";
            line += " (MainLayerAnimationSpeed seen " + LastSpeedSeen.ToString("F3") + ")";

            if (s_phase == "emote")
            {
                s_emoteResult = line;
                s_phase = "ours"; s_pendingName = "hop_vault"; s_base = null; s_force = false;
                return null;
            }
            if (s_phase == "ours")
            {
                s_oursResult = line;
                s_phase = "forced"; s_pendingName = "hop_vault"; s_base = null; s_force = true;
                return null;                            // same clip, clock held at 1.0
            }

            s_forcedResult = line;
            s_force = false;
            s_phase = "";
            // The comparison that matters is phase 3 against phase 2: SAME clip, SAME trigger,
            // the only difference being whether the main layer's clock was held at 1.0.
            float plain = Amount(s_oursResult), forced = Amount(s_forcedResult);
            string verdict;
            if (forced > plain * 3f && forced > 0.05f)
                verdict = "CONFIRMED AND FIXED. Holding MainLayerAnimationSpeed at 1.0 took"
                        + " hop_vault from " + plain.ToString("F4") + " m to "
                        + forced.ToString("F4") + " m. The clip was never broken -- the main"
                        + " layer's clock is scaled by that field and is ~0 while standing, so a"
                        + " one-shot froze on frame 0. Hold it at 1.0 for the length of every"
                        + " one-shot and the movement set works.";
            else if (forced <= plain * 3f && plain > 0.05f)
                verdict = "it was already playing at full size (" + plain.ToString("F4")
                        + " m); the clock was not the limit. Look elsewhere.";
            else
                verdict = "forcing the clock did NOT help (" + plain.ToString("F4") + " m -> "
                        + forced.ToString("F4") + " m). The main-layer clock is NOT the cause;"
                        + " do not pursue it further. Next suspect: the node's own track time or"
                        + " a layer above Body overriding the pose.";
            return "probe: emote -> " + s_emoteResult
                 + "  ||  hop_vault -> " + s_oursResult
                 + "  ||  hop_vault WITH CLOCK FORCED -> " + s_forcedResult
                 + "  ||  VERDICT: " + verdict;
        }

        public static bool ProbeRunning { get { return s_phase.Length > 0; } }

        /// <summary>Pull the "max bone travel X m" number back out of a result line.</summary>
        static float Amount(string line)
        {
            if (line == null) return 0f;
            const string key = "max bone travel ";
            int i = line.IndexOf(key);
            if (i < 0) return 0f;
            i += key.Length;
            int j = line.IndexOf(' ', i);
            if (j <= i) return 0f;
            float v;
            return float.TryParse(line.Substring(i, j - i),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0f;
        }


        // ================================================================================
        // THE CALIBRATION, WHICH THE FIRST PROBE LACKED AND SHOULD HAVE HAD.
        //
        // `/anim probe` reported `emote -> 0.0128 m` and `hop_vault -> 0.0098 m` and concluded
        // BOTH PLAYED. The first half of that is sound -- bones moved, so the trigger chain does
        // close, which killed the last structural hypothesis. The NUMBER is the problem:
        //
        //   vault rotates a thigh 72 deg. Keen's own `walk.mwm` rotates one 70 deg, and the two
        //   clips' total per-bone rotation is the same order (ours 495 deg, Keen's walk 722 deg),
        //   measured out of both files. The skeleton is NOT mis-scaled -- our bone offsets match
        //   freefall_loop's to a ratio of 1.00000 across all 66 shared bones. On a correctly
        //   scaled rig, 72 deg at the hip must move the knee something like 0.36 m.
        //
        // 0.0098 m is ~40x too small for that, and Keen's `emote` came back just as small. TWO
        // clips both reading tiny, by the same ruler, is evidence about THE RULER. I have no
        // idea what a known-good reading looks like, so I cannot say whether 0.0098 m means
        // "played weakly" or "my measurement is wrong", and I am not going to guess a sixth time.
        //
        // So: measure the SAME number with NO trigger at all while the engine animates the
        // character normally. Walking is unambiguously visible, so whatever it reads IS the
        // scale of a working animation on this ruler.
        //
        //   walking reads ~0.3-0.5 m  -> the ruler is fine and 0.0098 m is a real, tiny motion:
        //                                the clip is being blended at almost no weight.
        //   walking reads ~0.01 m too -> the ruler is the problem. BoneAbsoluteTransforms is not
        //                                reporting what I assumed (most likely it is not updated
        //                                on this path, e.g. in first person), and NOTHING about
        //                                the clip has been shown either way.
        // ================================================================================

        static int s_calTick;
        static float[] s_calBase;
        static float s_calMax;
        static int s_calBones;
        static bool s_calOn;

        public static bool CalRunning { get { return s_calOn; } }

        public static string CalStart(IMyCharacter ch)
        {
            if (ch == null) return "cal: no character";
            var acc = ch.Components.Get<MyAnimationControllerComponent>();
            if (acc == null) return "cal: no MyAnimationControllerComponent";
            if (Snapshot(acc) == null) return "cal: BoneAbsoluteTransforms is null";
            s_ch = ch; s_calOn = true; s_calTick = 0; s_calBase = null;
            s_calMax = 0f; s_calBones = 0;
            string view = "?";
            try { view = ch.IsInFirstPersonView ? "FIRST PERSON" : "third person"; } catch { }
            return "cal: WALK AROUND for the next 2 seconds (view=" + view + "). No trigger is"
                 + " fired -- this measures what a KNOWN-GOOD engine animation reads on the same"
                 + " ruler, which is the control /anim probe was missing.";
        }

        public static string CalPump()
        {
            if (!s_calOn || s_ch == null) return null;
            MyAnimationControllerComponent acc;
            try { acc = s_ch.Components.Get<MyAnimationControllerComponent>(); }
            catch { s_calOn = false; return "cal: character went away"; }
            if (acc == null) { s_calOn = false; return "cal: component went away"; }

            var now = Snapshot(acc);
            if (now == null) { s_calOn = false; return "cal: no bone data"; }
            if (s_calBase == null) { s_calBase = now; s_calTick = 0; return null; }

            if (now.Length == s_calBase.Length)
            {
                int moved = 0;
                for (int i = 0; i + 2 < now.Length; i += 3)
                {
                    float dx = now[i] - s_calBase[i];
                    float dy = now[i + 1] - s_calBase[i + 1];
                    float dz = now[i + 2] - s_calBase[i + 2];
                    float d = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (d > s_calMax) s_calMax = d;
                    if (d > 0.001f) moved++;
                }
                if (moved > s_calBones) s_calBones = moved;
            }

            s_calTick++;
            if (s_calTick < 120) return null;        // ~2 s at 60 Hz
            s_calOn = false;
            string state = "?";
            try { state = s_ch.CurrentMovementState.ToString(); } catch { }
            string verdict = s_calMax > 0.05f
                ? "the ruler WORKS (a real animation reads " + s_calMax.ToString("F4")
                  + " m), so /anim probe's 0.0098 m for hop_vault is a REAL and far-too-small"
                  + " motion -- the clip is being blended at almost no weight."
                : "the ruler is BROKEN -- even normal engine animation reads only "
                  + s_calMax.ToString("F4") + " m. BoneAbsoluteTransforms is not reporting what I"
                  + " assumed on this path, so /anim probe's numbers prove NOTHING about the clip"
                  + " and the 'BOTH PLAYED' verdict must be withdrawn.";
            return "cal: no-trigger baseline -> max bone travel " + s_calMax.ToString("F4")
                 + " m, " + s_calBones + " bones moved >1mm, endState=" + state
                 + "  ||  VERDICT: " + verdict;
        }


        // ================================================================================
        // THE TRACE. Two phases in ONE run, and it prints the TIME STRUCTURE.
        //
        // What is established by measurement and must not be re-litigated:
        //   * standing still, NO trigger:        0.1250 m  (endState=Standing, idle alone)
        //   * standing still, hop_vault fired:   0.0096 m
        //   * forward kinematics of vault.mwm's OWN keys and bone hierarchy: 1.1125 m.
        //     That FK is calibrated -- it predicts 0.9575 m for Keen's walk.mwm and 0.0798 m
        //     for Keen's subtle freefall_loop, both the right magnitude.
        //   * the game log for the session: ZERO error lines. The clips load.
        //
        // So triggering hop_vault makes the astronaut move THIRTEEN TIMES LESS than doing
        // nothing. That is not "too small", it is BACKWARDS, and it is the most informative
        // number of the day: the node IS being entered -- it is overriding the idle animation --
        // and the track it holds is resolving to something almost motionless. 0.0096 m is
        // consistent with the REST POSE, which is what a Replace-mode layer outputs when its
        // track produces nothing.
        //
        // WHAT I STILL CANNOT SEE is the shape over time, and max-over-48-ticks hides it:
        //   FLAT        -> the pose is frozen. The track is not advancing or not resolving.
        //   ONE BUMP    -> it plays and returns; the earlier max simply sampled the wrong window.
        //   RAMP        -> it is blending in and being cut off.
        // A single number cannot tell those apart, so this prints the series.
        //
        // AND IT CARRIES ITS OWN CONTROL, IN THE SAME RUN, UNDER THE SAME CONDITIONS. Phase A
        // fires nothing. Phase B fires hop_vault. Same posture, same tick rate, same ruler, one
        // difference. Every earlier reading failed exactly here: `/anim cal` was a control for
        // the ruler taken while RUNNING, then compared against a probe taken while STANDING --
        // two variables changed at once, so it could attribute the difference to neither.
        // ================================================================================

        const int TraceTicks = 60;                  // 1 s at 60 Hz
        static float[] s_trBase;
        static float[] s_trSeries = new float[TraceTicks];
        static int s_trTick;
        static string s_trPhase = "";
        static string s_trIdle = "(pending)";
        static float s_trIdleMax, s_trFiredMax;

        public static bool TraceRunning { get { return s_trPhase.Length > 0; } }

        public static string TraceStart(IMyCharacter ch)
        {
            if (ch == null) return "trace: no character";
            var acc = ch.Components.Get<MyAnimationControllerComponent>();
            if (acc == null) return "trace: no MyAnimationControllerComponent";
            if (Snapshot(acc) == null) return "trace: BoneAbsoluteTransforms is null";
            s_ch = ch; s_trPhase = "idle"; s_trTick = 0; s_trBase = null;
            s_trIdle = "(pending)"; s_trIdleMax = 0f; s_trFiredMax = 0f;
            string view = "?";
            try { view = ch.IsInFirstPersonView ? "FIRST PERSON" : "third person"; } catch { }
            return "trace: STAND STILL for 2 seconds (view=" + view + "). Phase A fires nothing,"
                 + " phase B fires hop_vault. Same posture for both -- that is the point.";
        }

        static string Series(float[] v)
        {
            // every 5th tick, in millimetres, so the shape is readable at a glance
            string o = "";
            for (int i = 0; i < v.Length; i += 5)
                o += (i > 0 ? " " : "") + ((int)(v[i] * 1000f)).ToString();
            return o;
        }

        public static string TracePump()
        {
            if (s_trPhase.Length == 0 || s_ch == null) return null;
            MyAnimationControllerComponent acc;
            try { acc = s_ch.Components.Get<MyAnimationControllerComponent>(); }
            catch { s_trPhase = ""; return "trace: character went away"; }
            if (acc == null) { s_trPhase = ""; return "trace: component went away"; }

            if (s_trBase == null)
            {
                s_trBase = Snapshot(acc);
                if (s_trBase == null) { s_trPhase = ""; return "trace: no bone data"; }
                s_trTick = 0;
                for (int i = 0; i < TraceTicks; i++) s_trSeries[i] = 0f;
                if (s_trPhase == "fired")
                {
                    try { acc.TriggerAction(MyStringId.GetOrCompute("hop_vault")); }
                    catch (Exception e) { s_trPhase = ""; return "trace: trigger threw: " + e.Message; }
                }
                return null;
            }

            var now = Snapshot(acc);
            if (now != null && now.Length == s_trBase.Length && s_trTick < TraceTicks)
            {
                float mx = 0f;
                for (int i = 0; i + 2 < now.Length; i += 3)
                {
                    float dx = now[i] - s_trBase[i];
                    float dy = now[i + 1] - s_trBase[i + 1];
                    float dz = now[i + 2] - s_trBase[i + 2];
                    float d = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (d > mx) mx = d;
                }
                s_trSeries[s_trTick] = mx;
            }

            s_trTick++;
            if (s_trTick < TraceTicks) return null;

            float peak = 0f;
            for (int i = 0; i < TraceTicks; i++) if (s_trSeries[i] > peak) peak = s_trSeries[i];

            if (s_trPhase == "idle")
            {
                s_trIdle = Series(s_trSeries); s_trIdleMax = peak;
                s_trPhase = "fired"; s_trBase = null;
                return null;
            }

            string firedSeries = Series(s_trSeries);
            s_trFiredMax = peak;
            s_trPhase = "";

            string verdict;
            if (s_trFiredMax < s_trIdleMax * 0.5f)
                verdict = "FIRING hop_vault SUPPRESSES motion (idle peak "
                        + s_trIdleMax.ToString("F4") + " m -> fired peak "
                        + s_trFiredMax.ToString("F4") + " m). The node IS entered and its track"
                        + " resolves to a near-REST pose. The clip is not being evaluated;"
                        + " forward kinematics of its own keys says it should reach 1.11 m."
                        + " Next: the track node, not the transition.";
            else if (s_trFiredMax > s_trIdleMax * 2f)
                verdict = "IT PLAYS (idle peak " + s_trIdleMax.ToString("F4") + " m -> fired peak "
                        + s_trFiredMax.ToString("F4") + " m). Compare the fired series' shape"
                        + " against the 1.11 m FK prediction to judge amplitude.";
            else
                verdict = "firing changes nothing measurable (idle peak "
                        + s_trIdleMax.ToString("F4") + " m vs fired peak "
                        + s_trFiredMax.ToString("F4") + " m). The trigger is not reaching the"
                        + " layer at all -- which CONTRADICTS the suppression seen earlier, so"
                        + " re-run before trusting it.";

            return "trace: mm per 5 ticks over 1 s."
                 + "  IDLE  [" + s_trIdle + "]"
                 + "  FIRED [" + firedSeries + "]"
                 + "  ||  VERDICT: " + verdict;
        }


        // ================================================================================
        // AUTO MODE -- MEASURE IT WHILE HE PLAYS. NO TYPING IN THE MEASUREMENT LOOP.
        //
        // Owner, 2026-10-04: *"It's physically impossible for me to be running while typing a
        // code in"*. He is right, and it invalidates the METHOD, not just one reading.
        //
        // Every instrument I built today started when he pressed enter on a chat command. That
        // means the trigger always fired from a standing, chat-just-closed state -- which is the
        // one state a vault animation is not for. And it explains the pair of readings I treated
        // as comparable: `/anim cal` reported endState=Running at 0.9412 m only because he closed
        // the chat and ran during its 2 s window, while `/anim probe` fired the instant he
        // pressed enter and could not have been anything but standing. I called that "two
        // variables moved at once" and it was worse than that: ONE OF THE TWO CONDITIONS WAS
        // IMPOSSIBLE TO HOLD. A harness that requires typing cannot measure movement.
        //
        // So this one runs itself. `Traverse` already classifies the terrain in front of him --
        // StepUp, Vault, Mantle, Wall, LedgeDrop, Gap -- and it was NEVER DRIVEN per tick; it
        // only ever ran from the `/parkour` command. Here it is read at 10 Hz, and the moment the
        // affordance changes from None to something real, the matching transition is fired and
        // the skeleton is measured. He plays normally; the log fills in.
        //
        // THE CONTROL IS THE SIXTY TICKS IMMEDIATELY BEFORE THE TRIGGER. Same posture, same
        // speed, same ruler, one second earlier, nothing fired. That is the first control today
        // taken under conditions genuinely identical to the measurement, because it is taken
        // DURING the same motion rather than during a different one he had to arrange by hand.
        //
        // This is also the wiring the movement set has needed since it shipped: the sensor and
        // the clips both existed and nothing connected them.
        // ================================================================================

        public static bool AutoOn;
        const int AutoEvery = 6;                    // read Traverse at ~10 Hz, not 60
        const int AutoWindow = 60;                  // 1 s of measurement, and 1 s of control
        static int s_auCount;
        static float[] s_auPrev;                    // last snapshot, for the rolling control
        static float s_auRollPeak;                  // peak over the pre-trigger window
        static float[] s_auRing = new float[AutoWindow];
        static int s_auRingAt;
        static Traverse.Affordance s_auLast = Traverse.Affordance.None;
        static int s_auMeasTick = -1;               // -1 = not measuring
        static float[] s_auBase;
        static float s_auPeak;
        static string s_auName = "", s_auWhyState = "";
        static float s_auControl;

        public static string AutoSet(IMyCharacter ch, bool on)
        {
            AutoOn = on;
            s_auLast = Traverse.Affordance.None; s_auMeasTick = -1; s_auPrev = null;
            s_auRingAt = 0; s_auRollPeak = 0f;
            for (int i = 0; i < AutoWindow; i++) s_auRing[i] = 0f;
            if (!on) return "auto: OFF.";
            return "auto: ON. Just play -- walk at a kerb, a waist-high block, a ledge, a gap."
                 + " When Traverse sees an affordance the matching clip fires and the skeleton is"
                 + " measured, with the second BEFORE the trigger as the control. Nothing to type"
                 + " while it measures. Results go to Fathom.log; /anim auto off to stop.";
        }

        /// <summary>Drive auto mode. Returns a line when a measurement completes.</summary>
        public static string AutoPump(IMyCharacter ch)
        {
            if (!AutoOn || ch == null) return null;
            MyAnimationControllerComponent acc;
            try { acc = ch.Components.Get<MyAnimationControllerComponent>(); }
            catch { return null; }
            if (acc == null) return null;

            var now = Snapshot(acc);
            if (now == null) return null;

            // ---- rolling pre-trigger control: peak frame-to-frame-from-1s-ago displacement
            if (s_auPrev != null && s_auPrev.Length == now.Length && s_auMeasTick < 0)
            {
                float mx = 0f;
                for (int i = 0; i + 2 < now.Length; i += 3)
                {
                    float dx = now[i] - s_auPrev[i];
                    float dy = now[i + 1] - s_auPrev[i + 1];
                    float dz = now[i + 2] - s_auPrev[i + 2];
                    float d = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (d > mx) mx = d;
                }
                s_auRing[s_auRingAt % AutoWindow] = mx;
                s_auRingAt++;
                float peak = 0f;
                for (int i = 0; i < AutoWindow; i++) if (s_auRing[i] > peak) peak = s_auRing[i];
                s_auRollPeak = peak;
            }

            // ---- an active measurement takes priority
            if (s_auMeasTick >= 0)
            {
                if (s_auBase != null && s_auBase.Length == now.Length)
                {
                    float mx = 0f;
                    for (int i = 0; i + 2 < now.Length; i += 3)
                    {
                        float dx = now[i] - s_auBase[i];
                        float dy = now[i + 1] - s_auBase[i + 1];
                        float dz = now[i + 2] - s_auBase[i + 2];
                        float d = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                        if (d > mx) mx = d;
                    }
                    if (mx > s_auPeak) s_auPeak = mx;
                }
                s_auMeasTick++;
                s_auPrev = now;
                if (s_auMeasTick < AutoWindow) return null;
                s_auMeasTick = -1;
                string verdict = s_auPeak > s_auControl * 2f
                    ? "PLAYED (peak " + s_auPeak.ToString("F4") + " m vs control "
                      + s_auControl.ToString("F4") + " m in the second before)."
                    : (s_auPeak < s_auControl * 0.5f
                        ? "SUPPRESSED -- firing it moved him LESS than the second before ("
                          + s_auPeak.ToString("F4") + " m vs " + s_auControl.ToString("F4")
                          + " m). The node is entered and its track resolves to a rest pose."
                        : "NO MEASURABLE CHANGE (peak " + s_auPeak.ToString("F4")
                          + " m vs control " + s_auControl.ToString("F4") + " m).");
                return "auto: '" + s_auName + "' fired at state=" + s_auWhyState
                     + " -> " + verdict;
            }

            s_auPrev = now;
            s_auCount++;
            if (s_auCount % AutoEvery != 0) return null;

            // ---- read the terrain and fire on a NEW affordance
            Traverse.Affordance a;
            try { Traverse.Read(ch); a = Traverse.What; }
            catch { return null; }
            if (a == s_auLast) return null;
            s_auLast = a;
            if (a == Traverse.Affordance.None) return null;

            string name = ForAffordance(a);
            if (name == null) return null;
            if (s_auRingAt < AutoWindow)
                return null;                        // no full control window yet -- do not fire

            s_auControl = s_auRollPeak;
            s_auName = name;
            try { s_auWhyState = ch.CurrentMovementState.ToString(); } catch { s_auWhyState = "?"; }
            s_auBase = now; s_auPeak = 0f; s_auMeasTick = 0;
            try { acc.TriggerAction(MyStringId.GetOrCompute(name)); }
            catch (Exception e) { s_auMeasTick = -1; return "auto: trigger threw: " + e.Message; }
            return "auto: " + a + " detected at state=" + s_auWhyState + ", fired '" + name
                 + "'; measuring 1 s against a control of " + s_auControl.ToString("F4") + " m.";
        }


        // ================================================================================
        // THE RECORDER -- a reference library of REAL engine animation, per movement state.
        //
        // Owner's idea, 2026-10-04: *"I think you would benefit from a probe that records my
        // movements as i transition from standing still to walking to running and to jumping"*.
        // He is right and it is a better instrument than anything I built today, for three
        // reasons I should have seen:
        //
        //   1. IT GIVES EVERY STATE ITS OWN BASELINE. Today's whole mess was comparing a reading
        //      taken Standing against a control taken Running. With a per-state table that
        //      comparison is never made by accident again.
        //   2. IT CAPTURES THE TRANSITIONS, which is exactly what our fault is about -- entering
        //      a one-shot. A steady state cannot show a blend going wrong; a boundary can.
        //   3. HE DOES NOT OPERATE IT. One command to start, then he just plays. That is the
        //      flaw he named in every earlier harness.
        //
        // AND IT SETTLES A THING I HAD BEEN ASSUMING. I read `BoneAbsoluteTransforms` and treated
        // it as model space -- bones relative to the character -- without ever checking. If it is
        // WORLD space, then the 0.9412 m I proudly called "a known-good animation reading" was
        // mostly him TRANSLATING ACROSS THE GROUND and says nothing about animation at all.
        //
        // So this records both, every tick:
        //     bone  = max per-tick displacement over all 81 bone transforms
        //     world = how far the character's own origin moved in the same tick
        // If the two track each other, the transforms are world space and every bone number
        // taken today is contaminated by locomotion. If `bone` stays bounded while `world` grows
        // with speed, it is model space and the earlier readings stand. Either way it is measured
        // rather than assumed, and the answer changes how every previous figure must be read.
        // ================================================================================

        public static bool RecOn;
        // *** HOW LONG IT RUNS -- owner, 2026-10-04: "this will need to be a longer probe to
        // allow me to go through all those states. 2 seconds is not enough". Correct, and the
        // cost of a long run is nothing here: this keeps PER-STATE AGGREGATES only (count, peak,
        // running sum) and never a per-tick history, so an hour of recording uses exactly the
        // same memory as a second. The only reason for any cap at all is that the log should not
        // grow without an end if he walks away. Default 5 minutes, settable up to 30, and it
        // stops the moment he says so.
        const int RecDefaultSecs = 300;
        const int RecMaxSecs     = 1800;
        static int s_rcCapTicks  = RecDefaultSecs * 60;
        const int RecStates   = 48;                 // MyCharacterMovementEnum has 40 members
        static int[] s_rcTicks   = new int[RecStates];
        static float[] s_rcBonePk = new float[RecStates];
        static float[] s_rcBoneSum= new float[RecStates];
        static float[] s_rcWorldPk= new float[RecStates];
        static float[] s_rcWorldSum=new float[RecStates];
        static float[] s_rcSpeedSum=new float[RecStates];
        static string[] s_rcNames = new string[RecStates];
        static int s_rcCount, s_rcTotal, s_rcTrans;
        const int RecMaxTrans = 64;
        static float[] s_rcPrevBones;
        static Vector3D s_rcPrevPos;
        static bool s_rcHavePos;
        static string s_rcLastState = "";

        public static string RecStart(IMyCharacter ch, bool on) { return RecStart(ch, on, 0); }

        public static string RecStart(IMyCharacter ch, bool on, int secs)
        {
            RecOn = on;
            if (!on) return "rec: OFF. " + RecReport();
            if (secs <= 0) secs = RecDefaultSecs;
            if (secs > RecMaxSecs) secs = RecMaxSecs;
            s_rcCapTicks = secs * 60;
            for (int i = 0; i < RecStates; i++)
            {
                s_rcTicks[i] = 0; s_rcBonePk[i] = 0f; s_rcBoneSum[i] = 0f;
                s_rcWorldPk[i] = 0f; s_rcWorldSum[i] = 0f; s_rcSpeedSum[i] = 0f;
                s_rcNames[i] = null;
            }
            s_rcCount = 0; s_rcTotal = 0; s_rcTrans = 0;
            s_rcPrevBones = null; s_rcHavePos = false; s_rcLastState = "";
            return "rec: ON for up to " + secs + " s. Take your time -- stand a while, walk, run,"
                 + " jump, land, crouch, climb. Every movement state gets its own row and each"
                 + " TRANSITION is logged as it happens. Nothing to type while it records."
                 + " '/anim rec off' whenever you are done; '/anim rec <seconds>' to set a"
                 + " different limit (up to " + RecMaxSecs + ").";
        }

        static int RecSlot(string name)
        {
            for (int i = 0; i < RecStates; i++)
            {
                if (s_rcNames[i] == null) { s_rcNames[i] = name; return i; }
                if (s_rcNames[i] == name) return i;
            }
            return -1;
        }

        /// <summary>One tick of recording. Returns a line on a state change or at the cap.</summary>
        public static string RecPump(IMyCharacter ch)
        {
            if (!RecOn || ch == null) return null;
            MyAnimationControllerComponent acc;
            try { acc = ch.Components.Get<MyAnimationControllerComponent>(); }
            catch { return null; }
            if (acc == null) return null;

            var now = Snapshot(acc);
            if (now == null) return null;

            string state = "?";
            try { state = ch.CurrentMovementState.ToString(); } catch { }

            Vector3D pos;
            try { pos = ch.GetPosition(); } catch { s_rcPrevBones = now; return null; }

            float bone = 0f, world = 0f;
            if (s_rcPrevBones != null && s_rcPrevBones.Length == now.Length)
            {
                for (int i = 0; i + 2 < now.Length; i += 3)
                {
                    float dx = now[i] - s_rcPrevBones[i];
                    float dy = now[i + 1] - s_rcPrevBones[i + 1];
                    float dz = now[i + 2] - s_rcPrevBones[i + 2];
                    float d = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (d > bone) bone = d;
                }
            }
            if (s_rcHavePos) world = (float)(pos - s_rcPrevPos).Length();
            s_rcPrevBones = now; s_rcPrevPos = pos; s_rcHavePos = true;

            int sl = RecSlot(state);
            if (sl >= 0)
            {
                s_rcTicks[sl]++;
                s_rcBoneSum[sl] += bone; s_rcWorldSum[sl] += world;
                if (bone > s_rcBonePk[sl]) s_rcBonePk[sl] = bone;
                if (world > s_rcWorldPk[sl]) s_rcWorldPk[sl] = world;
                float msp = 0f; try { msp = acc.MainLayerAnimationSpeed; } catch { }
                s_rcSpeedSum[sl] += msp;
            }

            s_rcTotal++;
            string line = null;
            if (state != s_rcLastState && s_rcLastState.Length > 0 && s_rcTrans < RecMaxTrans)
            {
                s_rcTrans++;
                line = "rec: TRANSITION " + s_rcLastState + " -> " + state
                     + "  at that tick bone " + (bone * 1000f).ToString("0") + " mm, world "
                     + (world * 1000f).ToString("0") + " mm, mainLayerSpeed "
                     + (acc.MainLayerAnimationSpeed).ToString("F2");
            }
            s_rcLastState = state;

            if (s_rcTotal >= s_rcCapTicks)
            {
                RecOn = false;
                return (line != null ? line + "  ||  " : "")
                     + "rec: " + (s_rcCapTicks / 60) + " s limit reached. " + RecReport();
            }
            // a heartbeat every 30 s so a long run visibly stays alive
            if (s_rcTotal % 1800 == 0)
            {
                string hb = "rec: " + (s_rcTotal / 60) + " s elapsed, states seen:";
                for (int i = 0; i < RecStates; i++)
                    if (s_rcNames[i] != null && s_rcTicks[i] > 0) hb += " " + s_rcNames[i];
                return (line != null ? line + "  ||  " : "") + hb;
            }
            return line;
        }

        public static string RecReport()
        {
            string o = "rec: per-tick motion by movement state (peak / mean, mm):";
            float bTot = 0f, wTot = 0f;
            for (int i = 0; i < RecStates; i++)
            {
                if (s_rcNames[i] == null || s_rcTicks[i] == 0) continue;
                int n = s_rcTicks[i];
                o += "  [" + s_rcNames[i] + " n=" + n
                   + " bone " + (s_rcBonePk[i] * 1000f).ToString("0") + "/"
                   + (s_rcBoneSum[i] / n * 1000f).ToString("0")
                   + " world " + (s_rcWorldPk[i] * 1000f).ToString("0") + "/"
                   + (s_rcWorldSum[i] / n * 1000f).ToString("0")
                   + " mls " + (s_rcSpeedSum[i] / n).ToString("F2") + "]";
                bTot += s_rcBoneSum[i]; wTot += s_rcWorldSum[i];
            }
            // THE SPACE QUESTION, answered from the data rather than assumed.
            if (wTot > 0.001f)
            {
                float ratio = bTot / wTot;
                o += "  ||  bone/world total ratio " + ratio.ToString("F2") + " -- ";
                o += (ratio > 0.8f && ratio < 1.3f)
                   ? "THESE TRACK EACH OTHER, so BoneAbsoluteTransforms is WORLD space and every"
                     + " bone figure measured today is contaminated by locomotion. Re-read them all."
                   : "bone motion is INDEPENDENT of how far he travelled, so the transforms are"
                     + " MODEL space and the earlier bone figures stand as animation.";
            }
            else o += "  ||  he never moved, so the space question is still open.";
            return o;
        }


        // ================================================================================
        // EVERY CLIP MUST END. THE STRANDING BUG, AND WHY IT EXPLAINS EVERYTHING.
        //
        // Owner, 2026-10-04: *"some of the animations are playing but need tuning. crouch 100
        // percent is our animation"*. That sentence is the whole diagnosis, because nothing in
        // our code fires `hop_crouch` on a loop -- so if crouch is PERMANENTLY ours, he is STUCK
        // in HopCrouch.
        //
        // He was. Measured from the sbc: ELEVEN of our twenty-three nodes had NO out-transition
        // at all -- HopCrouch, HopCrouchWalk, HopFall, HopRun, HopSprint, HopStrafeL/R,
        // HopSwimUp/Down, HopWalk, HopWall. Once entered, nothing could leave. And the other
        // twelve could only be left by a `*_end` transition THAT NOTHING EVER FIRED. So all 23
        // were one-way doors.
        //
        // THAT RECONCILES EVERY SYMPTOM OF THE DAY, including the one I could not explain:
        //   * "crouch 100% ours"  -> stranded in HopCrouch.
        //   * "running looks funny" -> stranded in a looping Hop node while actually running, so
        //     the body plays our clip regardless of what he is doing.
        //   * hop_vault measured 0.0096 m, THIRTEEN TIMES LESS than idle -> HopVault is
        //     Loop=false, so it plays its 0.767 s once and then HOLDS ITS FINAL FRAME FOREVER.
        //     Our one-shots were authored to end at neutral, so the held frame is ~the rest pose.
        //     A frozen rest pose moves less than a breathing idle. The "suppression" that made
        //     no sense was the clip ENDING CORRECTLY and never being allowed to leave.
        //
        // I built the exits for twelve nodes, forgot them on eleven, and wired a trigger for
        // none of them. The fix is in two places and both are needed: the sbc now has an exit
        // from every node, and this fires it.
        //
        // RULE: A STATE A MOD CAN ENTER MUST HAVE A WAY OUT THAT THE MOD ITSELF FIRES. An
        // animation graph is not a place to leave a player. Check reachability BOTH ways before
        // shipping a node.
        // ================================================================================

        /// <summary>Clip lengths, measured from the .mwm files themselves (seconds).</summary>
        public static double OneShotSeconds(string trigger)
        {
            switch (trigger)
            {
                case "hop_vault":      return 0.767;
                case "hop_mantle":     return 1.233;
                case "hop_step_up":    return 0.567;
                case "hop_ledge_drop": return 0.833;
                case "hop_gap":        return 0.833;
                case "hop_jump":       return 0.367;
                case "hop_land":       return 0.633;
                case "hop_roll":       return 0.967;
                case "hop_turn_l":     return 0.767;
                case "hop_turn_r":     return 0.767;
                default:               return 0.0;    // looping clip: no automatic end
            }
        }

        /// <summary>The transition that leaves the node a trigger enters. Null if none.</summary>
        public static string EndFor(string trigger)
        {
            if (string.IsNullOrEmpty(trigger)) return null;
            if (!trigger.StartsWith("hop_")) return null;
            if (trigger.EndsWith("_end")) return null;
            return trigger + "_end";
        }

        static string s_pendingEnd;
        static int s_pendingEndTicks;

        public static bool HasPendingOneShot { get { return s_pendingEnd != null; } }
        public static string PendingOneShot { get { return s_pendingEnd == null ? null : s_pendingEnd.Substring(0, s_pendingEnd.Length - 4); } }

        /// <summary>Fire a one-shot and schedule the transition that leaves it.</summary>
        public static string FireOneShot(IMyCharacter ch, string trigger)
        {
            string r = Fire(ch, trigger);
            double secs = OneShotSeconds(trigger);
            if (secs > 0.0)
            {
                s_pendingEnd = EndFor(trigger);
                s_pendingEndTicks = (int)(secs * 60.0) + 6;   // +0.1 s so the clip finishes
                r += "  [will fire '" + s_pendingEnd + "' in " + secs.ToString("F2")
                   + " s so it does not strand you]";
            }
            return r;
        }

        /// <summary>Pumped every tick. Fires a scheduled end transition.</summary>
        public static string EndPump(IMyCharacter ch)
        {
            if (s_pendingEnd == null || ch == null) return null;
            if (--s_pendingEndTicks > 0) return null;
            string n = s_pendingEnd; s_pendingEnd = null;
            try
            {
                var acc = ch.Components.Get<MyAnimationControllerComponent>();
                if (acc == null) return null;
                acc.TriggerAction(MyStringId.GetOrCompute(n));
                ch.TriggerCharacterAnimationEvent(n, false);   // both routes, see the research note
            }
            catch (Exception e) { return "end '" + n + "' threw: " + e.Message; }
            return "anim: fired '" + n + "' to return to Idle.";
        }

        /// <summary>
        /// THE ESCAPE HATCH. Fires every exit transition we own, by both routes, so a stranded
        /// character gets out whatever node he is in. Costs nothing when he is not stuck: an
        /// unmatched transition name is a silent no-op.
        /// </summary>
        public static string Reset(IMyCharacter ch)
        {
            if (ch == null) return "reset: no character";
            string[] ends = {
                "hop_vault_end","hop_mantle_end","hop_step_up_end","hop_ledge_drop_end",
                "hop_gap_end","hop_jump_end","hop_land_end","hop_roll_end","hop_turn_l_end",
                "hop_turn_r_end","hop_crouch_end","hop_crouch_walk_end","hop_fall_end",
                "hop_run_end","hop_sprint_end","hop_strafe_l_end","hop_strafe_r_end",
                "hop_swim_up_end","hop_swim_down_end","hop_walk_end","hop_wall_end","swim_stop" };
            int n = 0;
            MyAnimationControllerComponent acc = null;
            try { acc = ch.Components.Get<MyAnimationControllerComponent>(); } catch { }
            for (int i = 0; i < ends.Length; i++)
            {
                try
                {
                    if (acc != null) acc.TriggerAction(MyStringId.GetOrCompute(ends[i]));
                    ch.TriggerCharacterAnimationEvent(ends[i], false);
                    n++;
                }
                catch { }
            }
            s_pendingEnd = null;
            return "reset: fired " + n + " exit transitions by both routes. If you were stuck in"
                 + " one of our nodes you are back on Keen's graph now. Crouch, run and sprint"
                 + " should look like the stock game again.";
        }

        public static string Report()
        {
            return "anim: last '" + LastName + "' -> " + LastResult
                 + "  (fired " + Fired + ", failed " + Failed + ")";
        }
    }
}
