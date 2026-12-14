using System;
using Sandbox.ModAPI;
using Sandbox.Game;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRageMath;
using VRage.Utils;

namespace HopelessFathom
{
    /// <summary>
    /// *** PLAYER COLLISION WITH THE WATER. A FRESH PATH, NOT A SALVAGE. ***
    ///
    /// Owner, 2026-10-04: "We need player collision with water. They worked on it before and it
    /// didn't seem to make it into this build. I never actually got to see it working so let's
    /// just redo it instead of trying to grab something from a broken plug-in."
    ///
    /// WHY THE OLD ONE NEVER SHOWED UP, measured rather than assumed:
    /// The code was all there and all legal. `PlanetWater.Physics()` computes buoyancy, drag and
    /// a splash, it IS called (Fathom.cs), and every API it touches is whitelisted for ModApi --
    /// `MyPhysicsComponentBase`, `MyPhysicsForceType`, `IMyCharacter`, `IMyEntity` all checked
    /// against probekit. So the usual suspects were all innocent.
    ///
    /// What is wrong is WHEN. `Fathom` is `[MySessionComponentDescriptor(AfterSimulation)]` and
    /// drives `Physics()` from `UpdateAfterSimulation`. Havok has already stepped by then, so a
    /// force handed to a CHARACTER at that point has to survive until the next step -- and a
    /// character is not a free rigid body. Space Engineers drives it through a character
    /// controller that recomputes its velocity every step from input and state, which is exactly
    /// the kind of thing that eats an external force. **An AddForce on a character after
    /// simulation is a force with nobody listening.**
    ///
    /// THIS CLASS DOES NOT ASSUME THAT DIAGNOSIS IS RIGHT. It MEASURES it. `Mode` selects
    /// Velocity or Force, both paths record what they asked for, and the next tick reads the
    /// velocity back and reports the difference. If the engine kept our number, `/swim` says so;
    /// if it threw it away, `/swim` says that too, with the metres per second. That is the
    /// difference between "I never got to see it working" and a number.
    ///
    /// *** IT RUNS ON ITS OWN COMPONENT, BEFORE SIMULATION. ***
    /// A second session component rather than a change to `Fathom`, because `Fathom` works and
    /// the standing rule is that a new path goes BESIDE the working one. If this is wrong,
    /// `Buoyancy.Mode = Off` leaves the old behaviour exactly as it was.
    /// </summary>
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class Buoyancy : MySessionComponentBase
    {
        public enum How
        {
            /// <summary>Nothing. The old AfterSimulation force path is left to it.</summary>
            Off = 0,
            /// <summary>Integrate the forces ourselves and WRITE the velocity. Survives the controller.</summary>
            Velocity = 1,
            /// <summary>AddForce, but from BEFORE the step so it enters the solver.</summary>
            Force = 2,
            /// <summary>The `LinearVelocity` SETTER instead of `SetSpeeds`. Same intent, different
            /// entry point, and on a character they do not have to behave the same -- so it is a
            /// route to be measured, not an alias to be assumed.</summary>
            LinearVel = 3,
            /// <summary>
            /// *** THE ONE THAT WORKS WITH THE CONTROLLER INSTEAD OF AGAINST IT. ***
            /// Measured in game 2026-10-04: BOTH velocity setters land (`setter gap 0.0000`) and
            /// are then EXACTLY reverted -- the LinearVelocity route came back with
            /// `next->before 0.0000`, i.e. the controller restored the old value to the last
            /// decimal. A character's controller recomputes its velocity every step, so writing
            /// velocity at it can never win.
            ///
            /// Set effective gravity before the controller integrates character movement.
            /// </summary>
            GravityOverride = 4
        }

        public static How Mode = How.GravityOverride;

        /// <summary>True while this class is applying the water's effect, so the old path stands down.</summary>
        public static bool Owns { get { return Mode != How.Off; } }

        // ---- WHAT WE CHANGED, SO IT CAN ALWAYS BE PUT BACK ----
        // Gravity is persistent entity state, so restore it on every exit path.
        // entity state, not a per-tick force: if we lower a player's gravity and never put it
        // back, he walks the planet at half weight for the rest of the session and the cause is
        // invisible. The owner is testing in SURVIVAL in SINGLE PLAYER, so this is restored when
        // he leaves the water, when the mode changes, when the character changes, and on unload.
        static bool s_held;
        static Vector3 s_gravity0;
        static long s_heldOn = -1;          // EntityId we took the originals from

        static int s_nullPhysLogged;

        /// <summary>The character whose gravity we overwrote -- restore THIS one.</summary>
        static IMyCharacter s_heldCh;

        static void Hold(IMyCharacter ch)
        {
            if (s_held && s_heldOn == ch.EntityId) return;
            if (s_held) Release();                      // a different character: put the old one back

            // *** `Release` HAS NULL-CHECKED THIS SINCE IT WAS WRITTEN. `Hold` NEVER DID. ***
            // A character's physics body is null for a tick around a respawn, a cryo exit, a seat
            // change or an unload. Measured in the owner's log, three times in six minutes:
            //     swim: STEP THREW -- System.NullReferenceException
            //        at Sandbox.Engine.Physics.MyPhysicsBody.get_LinearDamping()
            //        at HopelessFathom.Buoyancy.Hold(IMyCharacter ch)
            // `Step` catches it, so the game survives -- and buoyancy is skipped for that tick,
            // which in survival is the first half of a fall.
            //
            // NOT HOLDING is the safe answer, not holding half of it: `s_held` stays false, so
            // `Release` cannot later restore gravity captured from a body that no
            // longer exists.
            var ph = ch.Physics;
            if (ph == null) return;
            s_gravity0 = ph.Gravity;
            s_heldOn = ch.EntityId; s_heldCh = ch; s_held = true;
        }

        /// <summary>Put gravity back exactly as it was. Safe to call any time.</summary>
        public static void Release()
        {
            if (!s_held) return;
            try
            {
                // *** RESTORE THE BODY WE CHANGED, NOT WHOEVER IS LOCAL NOW. ***
                //
                // This asked `PlanetWater.LocalCharacter()` and restored only if its EntityId
                // matched -- then cleared `s_held` regardless. So when the local character CHANGED
                // between hold and release (a respawn, a seat, a remote view), the character whose
                // gravity we had overwritten was never put back, and the record of it
                // was dropped in the same breath. It kept mod-set gravity with nothing left that
                // knew to undo it.
                //
                // Holding the character reference fixes it: the thing we modified is the thing we
                // restore. `Closed`/`MarkedForClose` are checked because a dead or removed
                // character has nothing to put back, and `Physics` is checked because it is null
                // for a tick around exactly these transitions -- that null is what crashed the
                // game today, from the engine's side.
                var ch = s_heldCh;
                if (ch != null && !ch.Closed && !ch.MarkedForClose && ch.Physics != null)
                {
                    ch.Physics.Gravity = s_gravity0;
                    Restored++;
                }
                else LostHolds++;
            }
            catch { LostHolds++; }
            s_held = false; s_heldOn = -1; s_heldCh = null;
        }

        /// <summary>Holds put back on the body that took them, and holds whose body was gone.</summary>
        public static long Restored, LostHolds;

        /// <summary>Water damping, 1/s. Water is ~800x the viscosity of air; this is the knob.</summary>

        public static double LastGravityScale = 1.0;

        /// <summary>
        /// A character denser than water standing on the bed should STAND, not be nudged. Within
        /// this distance of the ground the vertical solve is handed back to the engine.
        /// </summary>
        public static double StandClearanceM = 0.35;

        /// <summary>
        /// Terminal speed cap in water, metres/second. Not a physical constant -- a safety rail,
        /// because this writes velocity directly and the owner is testing in single player.
        /// Human free-swim is ~2 m/s; a sinking suited body settles a few m/s.
        /// </summary>
        public static double MaxWaterSpeed = 12.0;

        /// <summary>
        /// KEPT AS AN ESCAPE HATCH, NOT AS BEHAVIOUR. This was `true` and it zeroed the vertical
        /// force whenever the jetpack was lit, which is why the owner saw no collision at all.
        /// Buoyancy now applies regardless; set this true only to reproduce the old behaviour.
        /// </summary>
        public static bool YieldToJetpack = false;

        // ---- what actually happened, which is the whole point of this file ----
        public static int Ticks, Applied, Wet;
        public static double LastDepth, LastSub, LastNetN, LastDragN, LastStrokeN, LastAskedDv, LastKeptDv;
        public static double LastWaveHeightM;
        public static double WorstLostDv;
        public static string LastWhy = "not run yet";
        // *** A THREE-WAY COMPARISON, BECAUSE THE TWO-WAY ONE WAS USELESS. ***
        // The first metric was |v(next tick) - asked| and I called it "engine discarded". It
        // cannot tell "the controller reset our write" from "the step ran and the world moved
        // on", and worse, it reads 0.000 when nothing was ASKED -- which is exactly what the
        // first in-game run produced. I read `asked 0.000, discarded 0.000` as proof that
        // velocity writes stick. IT PROVED NOTHING: with nothing asked there is nothing to
        // discard. A metric whose null case looks like a pass is not a metric.
        //
        // So three numbers are kept now:
        //   vBefore     -- velocity read before we touch it
        //   vAfterWrite -- read back IMMEDIATELY after the write, same tick. If this is still
        //                  vBefore, the SETTER ITSELF did not take, which is a different fault
        //                  from the controller overriding us a step later.
        //   vNext       -- next tick. Whichever of vBefore/vWant it is CLOSER to names the winner.
        static Vector3D s_asked;          // the velocity we wrote last tick
        static Vector3D s_before;         // what it was before we wrote
        static bool s_haveAsked;
        public static double LastSetterGap;   // |vAfterWrite - vWant| : 0 = the setter took
        public static double LastToWant;      // |vNext - vWant|
        public static double LastToBefore;    // |vNext - vBefore|
        public static string LastVerdict = "no write yet";

        // ---- THE DEATH SIGNATURE ----
        // Owner: "the water magically disappears and when that happens the player drops out of
        // the water and dies in survival." Flooding caverns fixes the cause we FOUND. This
        // catches the case we have not found: wet last tick, dry this tick, and still below the
        // water level -- which is not a player leaving the water, it is water leaving the player.
        // It is logged with the position so the next one is a coordinate instead of a guess.
        static bool s_wasWet;
        static double s_wasDepth;
        /// <summary>How far under the waterline counts as "the water left him" rather than
        /// "he swam out". 2 m: the first version used 0 and reported ordinary surfacing.</summary>
        public static double VanishMarginM = 2.0;

        public static int Vanishings;
        public static string LastVanish = "none";

        // ---- MEASURING THE CUBEMAP'S ERROR BAR ----
        // Hydro.SurfaceSlackM is provisional at 2.0 m. This is the quantity it has to cover:
        // how far BELOW the cubemap's ground radius the player actually gets while underwater,
        // which is the gap that was flipping wetness to dry on landing. Reported by /swim so the
        // constant can be replaced by a number taken from the game rather than reasoned about.
        public static double WorstBelowGroundM;
        public static double LastBelowGroundM;
        public static int OnBottomTicks;
        static bool s_said;
        static int s_saidTick;
        static string s_saidVerdict = "";
        static int s_errors;

        public override void UpdateBeforeSimulation()
        {
            Ticks++;
            try { Step(); }
            catch (Exception e)
            {
                // e.Message ALONE IS USELESS HERE. On 2026-10-05 this logged
                // "Object reference not set to an instance of an object" three times and then
                // switched buoyancy OFF -- which is why swim never fired AND why the player could
                // not rise, since the same switch carries the suit's lift. Three identical
                // useless lines and the feature dead. e.ToString() carries the stack, which names
                // the line.
                //
                // RULE: an exception handler that discards the stack turns a five-minute fix into
                // a reading exercise. Log ToString(), not Message.
                if (s_errors++ < 3) FathomLog.Line("swim: STEP THREW (will retry) -- " + e.ToString(), true);
                else if (s_errors == 4) FathomLog.Line("swim: repeated physics errors; keeping buoyancy active and retrying.", true);
            }
        }

        static void Step()
        {
            if (Mode == How.Off) { Release(); LastWhy = "mode off"; return; }
            if (Water.Draw != Water.Source.Own) { Release(); LastWhy = "another water mod owns the sea"; return; }

            var ch = PlanetWater.LocalCharacter();
            if (ch == null || ch.Physics == null) { LastWhy = "no local character"; s_haveAsked = false; return; }
            if (PlanetWater.BoundPlanet == null) { LastWhy = "no bound planet"; s_haveAsked = false; return; }

            Vector3D p = ch.PositionComp.GetPosition();

            // ---- DID THE ENGINE KEEP WHAT WE WROTE LAST TICK? ----
            // Read FIRST, before anything this tick touches it. This is the measurement that
            // answers "is it working" without anyone having to feel it in the water.
            Vector3D vNow = ch.Physics.LinearVelocity;
            if (s_haveAsked)
            {
                LastToWant   = (vNow - s_asked).Length();
                LastToBefore = (vNow - s_before).Length();
                LastKeptDv   = LastToWant;          // kept for the old field's readers
                if (LastToWant > WorstLostDv) WorstLostDv = LastToWant;

                // WHO WON, stated rather than left to be inferred from two numbers.
                double span = (s_asked - s_before).Length();
                if (span < 1e-6) LastVerdict = "nothing was asked (dv ~ 0) -- INCONCLUSIVE";
                else if (LastSetterGap > span * 0.5)
                    LastVerdict = "the SETTER did not take at all (read-back still the old value)";
                else if (LastToWant <= LastToBefore)
                    LastVerdict = "our velocity SURVIVED the step";
                else
                    LastVerdict = "the CONTROLLER overrode us (next tick is nearer the old value)";
            }
            s_haveAsked = false;

            double depth = PlanetWater.DepthAt(p);
            if (!(depth > 0.0))
            {
                // Was he in it a moment ago, and is he STILL under the waterline? Then the water
                // went away, he did not. That is the bug, and this is the only place it can be
                // seen from.
                if (s_wasWet)
                {
                    double rr = (p - PlanetWater.Centre).Length();
                    double lv = Lakes.Ready ? Lakes.LevelAt(p - PlanetWater.Centre) : PlanetWater.SeaRadius;
                    // A margin, because leaving the water at the surface is NOT a vanishing and
                    // the first version reported three of them at depth 1.0-1.2 m -- which was
                    // just the player swimming up and out. A real vanishing leaves him WELL
                    // under the line.
                    bool stillUnder = !double.IsNaN(lv) && rr <= lv - VanishMarginM;
                    if (stillUnder)
                    {
                        Vanishings++;
                        double gr = PlanetWater.GroundRadius(p);
                        // EVERY NUMBER THAT COULD BE THE CAUSE, ON ONE LINE. The first version
                        // of this line said "open=False" and left me unable to tell a solid
                        // voxel from a failed read -- so it named the symptom and hid the cause.
                        bool op = Cavity.OpenAt(PlanetWater.BoundPlanet, p);
                        LastVanish = "depth was " + s_wasDepth.ToString("0.0")
                                   + " m; r " + rr.ToString("0")
                                   + ", cubemap ground " + gr.ToString("0")
                                   + " (r is " + (gr - rr).ToString("0") + " m under it)"
                                   + ", waterline used " + lv.ToString("0")
                                   + ", OCEAN seaR " + PlanetWater.SeaRadius.ToString("0")
                                   + (Math.Abs(lv - PlanetWater.SeaRadius) > 1.0
                                        ? " <-- WATERLINE IS NOT THE OCEAN (Lakes.LevelAt won)" : "")
                                   + "; voxel open=" + op + " [" + Cavity.LastReason + "]"
                                   + "; planet " + (PlanetWater.BoundPlanet == null ? "NULL"
                                        : PlanetWater.BoundPlanet.StorageName)
                                   + " at " + p.ToString("0");
                        if (Vanishings <= 5)
                            FathomLog.Line("swim: WATER VANISHED UNDER THE PLAYER -- " + LastVanish, true);
                    }
                }
                s_wasWet = false;
                SwimAnim.SetWet(ch, false);     // leave the Swim state on the edge
                Release();                      // out of the water: gravity goes back
                LastWhy = "dry"; LastDepth = 0.0; return;
            }
            s_wasWet = true; s_wasDepth = depth;
            SwimAnim.SetWet(ch, true);          // enter the Swim state on the edge
            Wet++;
            LastDepth = depth;

            double r = (p - PlanetWater.Centre).Length();
            if (r < 1.0) { LastWhy = "degenerate radius"; return; }
            Vector3D up = (p - PlanetWater.Centre) / r;

            double g = PlanetWater.GravityAt(p);
            double mass = ch.Physics.Mass;
            if (mass <= 0.0) mass = 100.0;

            bool sealedSuit = true;
            try { sealedSuit = PlanetWater.HelmetSealed(ch); } catch { }

            // THE SAME MEASURED MATH THE OLD PATH USED. Reusing Suit/WaterPhysics/Swim is not
            // salvaging the broken plugin -- these are this mod's own files, with constants that
            // were measured and gated. What was broken was the APPLICATION, and that is the part
            // being rewritten. Duplicating the math here would create a second opinion about
            // where the surface is, which is the fault this file exists to avoid.
            double vol = Suit.DisplacedVolumeM3(mass, sealedSuit);
            if (!(vol > 0.0)) vol = mass / Suit.BodyDensityKgM3;

            double heightM = 1.8, bottomOffsetM = 0.0;
            try { PlanetWater.CharacterExtent(ch, out heightM, out bottomOffsetM); } catch { }
            // Buoyancy follows the same moving wave the renderer shows. Keep the ordinary
            // depth test above as the stable wet/dry gate, and use the wave offset only for
            // immersion so a passing trough cannot repeatedly tear down swimming state.
            LastWaveHeightM = PlanetWater.WaveHeightAt(p);
            double bottomDepth = depth + LastWaveHeightM - bottomOffsetM;
            double sub = Suit.Enabled ? Suit.SubmergedFraction(bottomDepth, heightM) : 1.0;
            LastSub = sub;

            // The splash still comes from the old site: it works, it is driven by the same
            // crossing, and moving it would be a change with no measurement behind it.

            Liquid liq = WaterLiquids.At(p);   // 2026-11-06: this body's own liquid (methane: he sinks, as in the plugin)
            double net = WaterPhysics.NetVertical(liq, mass, vol, sub, g);
            LastNetN = net;

            Vector3D accel = up * (net / mass);

            // ---- DRAG, tapered by how much of him is actually in the water ----
            double speed = vNow.Length();
            double dragN = 0.0;
            if (speed > 0.01)
            {
                double area = Swim.Enabled
                    ? Swim.DragAreaM2
                    : Math.PI * Math.Pow(3.0 * vol / (4.0 * Math.PI), 2.0 / 3.0);
                dragN = Swim.EntryDragN(WaterPhysics.DensityOf(liq), speed, area,
                                        sub, mass, MyEngineConstants.PHYSICS_STEP_SIZE_IN_SECONDS);
                accel -= (vNow / speed) * (dragN / mass);
            }
            LastDragN = dragN;

            // Swim controls must create movement as well as select an animation. Crouch dives
            // against the suit's positive buoyancy; Jump ascends, and WASD strokes in the
            // direction the helmet is facing. With no input, buoyancy alone carries the player
            // to the surface and the idle/treading animation remains selected.
            bool swimInput;
            Vector3D strokeAccel = SwimStroke(ch, up, sub, mass, net, out swimInput);
            accel += strokeAccel;
            LastStrokeN = strokeAccel.Length() * mass;
            // Pose selection follows what the player is asking the character to do, not whether
            // this tick produced a physical stroke. SwimStroke intentionally returns inactive
            // when the jetpack is on or the body is at the surface edge; using that result for
            // animation left a visibly moving swimmer in the quiet tread pose.
            bool swimIntent = ControlPressed(MyControlsSpace.FORWARD)
                           || ControlPressed(MyControlsSpace.BACKWARD)
                           || ControlPressed(MyControlsSpace.STRAFE_LEFT)
                           || ControlPressed(MyControlsSpace.STRAFE_RIGHT);
            try { SwimAnim.SetMoving(ch, swimInput || swimIntent); }
            catch (Exception e2) { FathomLog.Line("swim: SetMoving threw -- " + e2.ToString(), true); }

            // ---- STANDING ON THE BOTTOM is the engine's job, not ours ----
            double groundR = PlanetWater.GroundRadius(p);
            bool feetDown = (r + bottomOffsetM) - groundR < StandClearanceM;

            // How far under the cubemap surface did he actually get? This is the measurement that
            // retires the provisional Hydro.SurfaceSlackM.
            double below = groundR - r;
            if (below > 0.0)
            {
                OnBottomTicks++;
                LastBelowGroundM = below;
                if (below > WorstBelowGroundM)
                {
                    WorstBelowGroundM = below;
                    if (below > Hydro.SurfaceSlackM)
                        FathomLog.Line("swim: player reached " + below.ToString("0.00")
                            + " m BELOW the cubemap ground while wet -- that is past"
                            + " Hydro.SurfaceSlackM (" + Hydro.SurfaceSlackM.ToString("0.0")
                            + " m), so the slack needs raising to at least this.", true);
                }
            }
            if (feetDown && net <= 0.0)
            {
                // Denser than the water and touching the bed: let him stand. Only the horizontal
                // drag is kept, or walking on the seabed would feel like walking in air.
                accel -= up * Vector3D.Dot(accel, up);
                LastWhy = "standing on the bed (horizontal drag only)";
            }
            else if (JetpackOn(ch))
            {
                // *** THIS USED TO ZERO THE BUOYANCY, AND THAT IS WHY HE SAW NOTHING. ***
                // Owner, 2026-10-04: "The player collision didn't work last time I loaded game."
                // The log says exactly why, in its own words:
                //
                //   swim: mode Velocity; JETPACK ON (HORIZONTAL DRAG ONLY); depth 340.41 m,
                //   submerged 100%, net 86 N, drag 0 N; ASKED DV 0.000 m/s
                //
                // Buoyancy was computed correctly -- 86 N up, 100% submerged, at 340 m depth --
                // and then I threw the vertical component away because the jetpack was on. He
                // flew down into the sea with thrusters lit, which is how anyone arrives, so the
                // water never touched him. `asked dv 0.000` is the whole bug in one number.
                //
                // And it was wrong as physics too. Water pushes up on you whether or not your
                // thrusters are firing; a jetpack does not switch off displacement. The thrust
                // and the buoyancy should SUM and let the player feel he is pushing through
                // water, which is the thing being asked for. The only reason to special-case the
                // jetpack is to avoid a fight the player cannot win, and 86 N against a jetpack
                // is not a fight.
                LastWhy = "in water (jetpack on, buoyancy still applies)";
            }
            else LastWhy = "in water";

            double dt = MyEngineConstants.PHYSICS_STEP_SIZE_IN_SECONDS;
            if (!(dt > 0.0)) dt = 1.0 / 60.0;

            // THE WHOLE BLOCK NEEDS THE BODY, not just `Hold`. Guarding `Hold` alone would have
            // moved the same NullReferenceException three lines down to `ch.Physics.Gravity`.
            var body = ch.Physics;
            if (body == null)
            {
                // *** RECORD WHY, BECAUSE THIS NULL CRASHED HIS GAME. ***
                // `MySectorWeatherComponent.ApplyParticle` reads
                //     Session.Player.Character.Physics.LinearVelocity
                // with NO null check on `Physics` -- read out of the engine's own IL at
                // IL_01cd..IL_01e1, where `Player` and `Character` ARE checked and `Physics` is
                // not. So whenever this is null and weather particles are running, the ENGINE
                // crashes, and nothing a mod does can stop it dereferencing.
                //
                // What a mod CAN do is say what the character was at that moment, so the next
                // occurrence tells us whether this is a death, a respawn or something we caused.
                // Silently returning would have hidden exactly the evidence we need.
                LastWhy = "no physics body this tick";
                LastVerdict = "skipped: the character has no physics body right now";
                if (s_nullPhysLogged < 6)
                {
                    s_nullPhysLogged++;
                    string who;
                    try
                    {
                        who = "dead=" + ch.IsDead
                            + " entity=" + ch.EntityId
                            + " oxygen=" + ch.OxygenLevel.ToString("0.00")
                            + " closed=" + ch.Closed
                            + " markedForClose=" + ch.MarkedForClose;
                    }
                    catch (Exception e2) { who = "state unreadable: " + e2.Message; }
                    FathomLog.Line("buoyancy: CHARACTER HAS NO PHYSICS BODY -- " + who
                                 + " | this exact null is what MySectorWeatherComponent."
                                 + "ApplyParticle dereferences unguarded, so it is the engine's"
                                 + " crash trigger, not ours", true);
                }
                return;
            }

            if (Mode == How.GravityOverride)
            {
                Hold(ch);
                // net is buoyancy MINUS weight, so net/mass is the acceleration the body should
                // feel. Handing that to Gravity means the controller does the integrating, which
                // is the whole point -- it will not revert its own gravity.
                body.Gravity = (Vector3)accel;
                // Drag as DAMPING, tapered by how much of him is in the water. A body 2% in the
                // water must not be damped as though fully immersed -- the same rule that the
                // entry-drag fix turned on, applied to the right mechanism this time.
                LastGravityScale = g > 1e-6 ? (net / mass) / g : 0.0;
                LastAskedDv = Math.Abs(net / mass) * dt;
                LastVerdict = "effective gravity set -- the controller integrates buoyancy and drag";
                Applied++;
                MaybeReport();
                return;
            }

            if (Mode == How.Force)
            {
                // The same force the old path used, but handed over BEFORE the step so the
                // solver sees it. Kept so the two can be compared in game rather than argued about.
                Vector3D f = accel * mass;
                body.AddForce(MyPhysicsForceType.APPLY_WORLD_FORCE, f, null, null);
                LastAskedDv = (accel * dt).Length();
                Applied++;
                return;
            }

            // ---- VELOCITY: integrate it ourselves and write it ----
            // A character's controller recomputes velocity from its own state each step, so the
            // only way to be sure the water is heard is to be the thing that sets it.
            Vector3D want = vNow + accel * dt;

            double wl = want.Length();
            if (wl > MaxWaterSpeed) want *= MaxWaterSpeed / wl;      // the safety rail
            if (double.IsNaN(want.X) || double.IsNaN(want.Y) || double.IsNaN(want.Z)) return;

            LastAskedDv = (want - vNow).Length();
            if (Mode == How.LinearVel) ch.Physics.LinearVelocity = (Vector3)want;
            else                       ch.Physics.SetSpeeds((Vector3)want, ch.Physics.AngularVelocity);

            // READ IT BACK NOW, same tick, before the step. This separates "the setter is a
            // no-op on a character" from "the controller wins a step later" -- two faults that
            // the old single number could not distinguish.
            Vector3D readBack = ch.Physics.LinearVelocity;
            LastSetterGap = (readBack - want).Length();

            s_asked = want; s_before = vNow; s_haveAsked = true;
            Applied++;

            // THE REPORT HAS TO KEEP SPEAKING. The first version latched after one line at tick
            // 13, so the only record of a whole session was a snapshot taken before the owner had
            // touched anything -- and then I tried to read his test results out of it. Every 600
            // ticks (~10 s) while wet, capped, plus immediately when the verdict CHANGES.
            MaybeReport();
        }

        /// <summary>
        /// Jetpack state, in its OWN method because a member the runtime does not have fails when
        /// the METHOD is jitted, not when the call is reached -- so a risky read inlined into
        /// Step() would kill all of Step(). Unknown reads as OFF, which is the quiet answer.
        /// </summary>
        static bool JetpackOn(IMyCharacter ch)
        {
            try { return ch.EnabledThrusts; } catch { return false; }
        }

        static bool ControlPressed(MyStringId control)
        {
            try
            {
                var input = MyAPIGateway.Input;
                return input != null && input.IsGameControlPressed(control);
            }
            catch { return false; }
        }

        /// <summary>
        /// Adds a bounded swim stroke in the direction of the player's movement controls.
        /// Crouch is the dive stroke and cancels only positive buoyancy before pushing down;
        /// releasing it restores the suit's normal rise to the waterline.
        /// </summary>
        static Vector3D SwimStroke(IMyCharacter ch, Vector3D up, double submerged,
                                  double mass, double netVerticalN, out bool active)
        {
            active = false;
            if (!Swim.Enabled || submerged <= 0.0 || mass <= 0.0 || JetpackOn(ch))
                return Vector3D.Zero;

            double forwardInput = (ControlPressed(MyControlsSpace.FORWARD) ? 1.0 : 0.0)
                                - (ControlPressed(MyControlsSpace.BACKWARD) ? 1.0 : 0.0);
            double sideInput = (ControlPressed(MyControlsSpace.STRAFE_RIGHT) ? 1.0 : 0.0)
                             - (ControlPressed(MyControlsSpace.STRAFE_LEFT) ? 1.0 : 0.0);
            double verticalInput = (ControlPressed(MyControlsSpace.JUMP) ? 1.0 : 0.0)
                                 - (ControlPressed(MyControlsSpace.CROUCH) ? 1.0 : 0.0);

            Vector3D move = Vector3D.Zero;
            try
            {
                MatrixD head = ch.GetHeadMatrix(true, true);
                if (Math.Abs(forwardInput) > 0.0) move += head.Forward * forwardInput;
                if (Math.Abs(sideInput) > 0.0) move += head.Right * sideInput;
            }
            catch { }
            move += up * verticalInput;

            double length = move.Length();
            if (length < 1e-6) return Vector3D.Zero;
            active = true;
            move /= length;

            double immersion = Math.Max(0.0, Math.Min(1.0, submerged));
            Vector3D force = move * (Swim.ThrustN * immersion);
            if (verticalInput < 0.0 && netVerticalN > 0.0)
                force -= up * netVerticalN; // lets a sealed, buoyant suit intentionally dive
            return force / mass;
        }

        /// <summary>
        /// Every number that decides whether you are wet, at your position, on demand.
        ///
        /// This exists because the first diagnostic could only speak when something went wrong,
        /// and "it didn't work" is not a moment the code notices. `/swim where` asks the same
        /// questions `DepthAt` asks and prints each answer separately, so a disagreement between
        /// the ocean level, the lake level, the cubemap ground and the voxel is visible in one
        /// line instead of inferred from a symptom.
        /// </summary>
        static void MaybeReport()
        {
            if (Applied > 5 && FathomLog.Lines < 380
                && (!s_said || LastVerdict != s_saidVerdict || Ticks - s_saidTick > 600))
            {
                s_said = true; s_saidTick = Ticks; s_saidVerdict = LastVerdict;
                FathomLog.Line("swim: " + Report(), true);
            }
        }

        public static string Where()
        {
            var ch = PlanetWater.LocalCharacter();
            if (ch == null) return "swim/where: no local character.";
            var lp = PlanetWater.BoundPlanet;
            if (lp == null) return "swim/where: no bound planet -- nothing can be wet.";

            Vector3D p = ch.PositionComp.GetPosition();
            Vector3D c = PlanetWater.Centre;
            double r = (p - c).Length();
            double gr = PlanetWater.GroundRadius(p);
            double sea = PlanetWater.SeaRadius;
            double lake = Lakes.Ready ? Lakes.LevelAt(p - c) : double.NaN;
            bool open = Cavity.OpenAt(lp, p);
            double depth = PlanetWater.DepthAt(p);

            return "swim/where: planet " + lp.StorageName
                 + "; you r=" + r.ToString("0.0")
                 + "; cubemap ground=" + gr.ToString("0.0")
                 + " (you are " + (r - gr).ToString("0.0") + " m above it)"
                 + "; OCEAN seaR=" + sea.ToString("0.0")
                 + "; Lakes.LevelAt=" + (double.IsNaN(lake) ? "NaN (no lake cell)" : lake.ToString("0.0"))
                 + (!double.IsNaN(lake) && Math.Abs(lake - sea) > 1.0
                      ? " <-- DISAGREES WITH THE OCEAN BY " + Math.Abs(lake - sea).ToString("0") + " m" : "")
                 + "; voxel open=" + open + " [" + Cavity.LastReason + "]"
                 + "; slack=" + Hydro.SurfaceSlackM.ToString("0.0") + " m"
                 + "; => DepthAt=" + depth.ToString("0.00") + " m"
                 + (depth > 0.0 ? " (WET)" : " (DRY)");
        }

        public static string Report()
        {
            return "mode " + Mode
                 + "; " + LastWhy
                 + "; depth " + LastDepth.ToString("0.00") + " m"
                 + ", surface wave " + LastWaveHeightM.ToString("+0.00;-0.00;0.00") + " m"
                 + ", submerged " + (LastSub * 100.0).ToString("0") + "%"
                 + ", net " + LastNetN.ToString("0") + " N"
                 + ", drag " + LastDragN.ToString("0") + " N"
                 + ", swim stroke " + LastStrokeN.ToString("0") + " N"
                 + "; asked dv " + LastAskedDv.ToString("0.000") + " m/s"
                 + "; held=" + (s_held ? "YES (gravity ours, restore armed)" : "no")
                 + ", gScale " + LastGravityScale.ToString("0.000")
                 + "; VERDICT: " + LastVerdict
                 + " [setter gap " + LastSetterGap.ToString("0.0000")
                 + ", next->want " + LastToWant.ToString("0.0000")
                 + ", next->before " + LastToBefore.ToString("0.0000")
                 + ", worst " + WorstLostDv.ToString("0.000") + "]"
                 + "; ticks " + Ticks + ", wet " + Wet + ", applied " + Applied
                 + "; below-cubemap now " + LastBelowGroundM.ToString("0.00")
                 + " m, worst " + WorstBelowGroundM.ToString("0.00")
                 + " m vs slack " + Hydro.SurfaceSlackM.ToString("0.0") + " m"
                 + " (" + OnBottomTicks + " ticks on the bottom)"
                 + "; vanishings " + Vanishings + (Vanishings > 0 ? (" [" + LastVanish + "]") : "")
                 + "; " + Cavity.Report()
                 + "; " + SwimAnim.Report();
        }

        public static void Reset()
        {
            Release();
            Ticks = Applied = Wet = 0; WorstLostDv = 0.0; s_said = false; s_errors = 0;
            s_haveAsked = false; s_wasWet = false; Vanishings = 0; LastVanish = "none";
            WorstBelowGroundM = LastBelowGroundM = 0.0; OnBottomTicks = 0;
            Cavity.Forget(); LastWhy = "reset";
        }

        protected override void UnloadData()
        {
            // NEVER leave a player with our gravity. This is the last line of defence.
            try { Release(); } catch { }
            s_haveAsked = false; s_said = false;
        }
    }
}
