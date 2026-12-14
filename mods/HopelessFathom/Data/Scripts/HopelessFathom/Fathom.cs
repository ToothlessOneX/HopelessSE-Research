using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.Game.Entities;
using VRageMath;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Game.Components;

namespace HopelessFathom
{
    /// <summary>
    /// *** THE ONE THING THE ENGINE CALLS. Everything else in this mod is called by this file. ***
    ///
    /// THIS FILE EXISTS BECAUSE ITS ABSENCE ALREADY COST A BUILD. On 2026-10-03, checking how the
    /// plugin drove the sea so this component could copy the order, `PlanetWater.Draw()` and
    /// `Water.Select()` turned out to have ZERO callers anywhere in the live v3 tree. The water
    /// port had carried the modules and left behind the two lines that run them, so the shipped
    /// plugin tracked every ocean and rendered none. Verified against the other tree, which has
    /// both, so the absence was real and not a bad search.
    ///
    /// A renderer with no caller compiles, deploys, verifies by hash and does nothing. That is the
    /// failure mode this file is written to make impossible to repeat: there is exactly one driver,
    /// it is this class, and it is the first place to look when the sea does not appear.
    ///
    /// THE CALL ORDER IS NOT MINE. It is the order the plugin proved, carried over whole:
    ///
    ///     PlanetWater.Ensure()   release a dead binding, nothing more
    ///     Water.Sweep()          pick up any ocean already live (throttled inside)
    ///     Water.Select()         the one the camera is at; Water finds the camera itself
    ///     PlanetWater.Draw()     the surface, and with it the spray and the sheet
    ///     PlanetWater.Physics()  buoyancy, drag, the swimmer
    ///
    /// WHAT CHANGED FOR A MOD, and why each change:
    ///
    ///   * `Draw()` is its own engine callback here, on the render frame, instead of being the
    ///     fourth line of a plugin's Update. The sim work stays in UpdateAfterSimulation. They run
    ///     at different rates and that is correct -- the surface should be drawn as often as there
    ///     are frames, and stepped as often as there are ticks.
    ///   * Discovery is `Water.Sweep()` alone. The plugin had a Streamer calling `Water.Apply` on
    ///     spawn; a mod has no Streamer, and Sweep already enumerates entities and asks
    ///     `EarthLike.ClimateFor` about each planet, so it IS the discovery path, not a backstop.
    ///   * On a throw the route goes to `Source.Off`, not `Source.Mod`. There is no mod to fall
    ///     back to. Fathom is the only thing drawing water here.
    ///
    /// THE DELAY IS A RULE, NOT A PRECAUTION. "Every probe needs a delay" -- no readings at load.
    /// A planet's generator, its material rules and the session's own settings are not all in place
    /// on the first tick, and a climate read then is a reading of a half-built world that then gets
    /// cached. So nothing is swept, selected, drawn or stepped until the world has run for
    /// StartupTicks.
    /// </summary>
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public class Fathom : MySessionComponentBase
    {
        /// <summary>
        /// *** THE CAP, NOT THE DELAY. ***
        ///
        /// Owner: *"180 tics is very jaring on world load for water."* He is right, and the
        /// number was never defended -- the comment above says "roughly three seconds at 60 Hz",
        /// which is a description, not a reason. It gated EVERYTHING: no sweep, no select, no
        /// lake solve and no draw for three full seconds, and then the sea appears all at once.
        ///
        /// A FIXED TICK COUNT IS THE WRONG INSTRUMENT. The delay rule is right -- a climate read
        /// on tick one reads a half-built world and then caches it -- but the rule says "wait
        /// until the world is built", and 180 is a guess at how long that takes. Waiting for the
        /// CONDITION is both faster and safer: on a quick load it starts in a fraction of the
        /// time, and on a slow one it waits longer than 180 would have, which the fixed count
        /// never did.
        ///
        /// So this is now only the ceiling: if the conditions never come true we start anyway and
        /// say so in the log, because a sea that never appears is worse than one read slightly
        /// early. Ready() below is the actual gate.
        /// </summary>
        public const int StartupTicks = 180;

        /// <summary>
        /// Ticks to settle AFTER the world reports ready. Small and real: it exists so the first
        /// climate read is not taken on the very tick the generator appeared, which is the
        /// half-built-world case the delay rule is actually about.
        /// </summary>
        public const int SettleTicks = 6;

        /// <summary>
        /// Is the world actually built enough to read?
        ///
        /// Each condition is one of the things the old comment listed as "not all in place on the
        /// first tick", turned into a test instead of a wait:
        ///
        ///   * a session and the utilities exist at all
        ///   * a planet entity exists
        ///   * that planet's GENERATOR is resolved -- named explicitly in the original comment
        ///   * its radii are NON-ZERO. This is the one that could not have been guessed:
        ///     MinimumRadius / AverageRadius / MaximumRadius are Shape.InnerRadius / Radius /
        ///     OuterRadius and EACH RETURNS 0.0f WHEN Provider IS NULL rather than throwing. So a
        ///     planet can be in the entity list, fully named, and still report radius zero --
        ///     which is exactly the window the three-second wait was blindly covering, and
        ///     exactly what a (r - lo) / (hi - lo) turns into NaN across a whole ocean.
        ///
        /// On a world with no planet at all this never passes, and the cap starts us anyway --
        /// correct, because there is no sea to get wrong.
        /// </summary>
        static bool Ready(out string why)
        {
            why = "";
            try
            {
                if (MyAPIGateway.Session == null)   { why = "no session"; return false; }
                if (MyAPIGateway.Utilities == null) { why = "no utilities"; return false; }
                if (MyAPIGateway.Entities == null)  { why = "no entities"; return false; }
                s_scan.Clear();
                MyAPIGateway.Entities.GetEntities(s_scan, null);
                MyPlanet found = null;
                foreach (var e in s_scan)
                {
                    var p = e as MyPlanet;
                    if (p != null && !p.MarkedForClose) { found = p; break; }
                }
                if (found == null) { why = "no planet yet"; return false; }
                if (found.Generator == null) { why = "planet " + found.StorageName + " has no generator yet"; return false; }
                float lo = found.MinimumRadius, avg = found.AverageRadius, hi = found.MaximumRadius;
                if (!(avg > 0f) || !(hi > lo))
                {
                    why = "planet " + found.StorageName + " radii still " + lo.ToString("0") + "/"
                        + avg.ToString("0") + "/" + hi.ToString("0") + " (shape provider not up)";
                    return false;
                }
                why = "planet " + found.StorageName + " radii " + lo.ToString("0") + "/"
                    + avg.ToString("0") + "/" + hi.ToString("0");
                return true;
            }
            catch (Exception e) { why = "probe threw: " + e.Message; return false; }
        }

        static readonly HashSet<VRage.ModAPI.IMyEntity> s_scan = new HashSet<VRage.ModAPI.IMyEntity>();
        int m_settle = -1;

        int  m_ticks;
        bool m_started;
        bool m_dedicated;
        bool m_drawFailed;      // the PICTURE is off; physics and water data are not
        int m_drawFaults;
        readonly List<IMyPlayer> m_drownPlayers = new List<IMyPlayer>();
        double m_drawQuietUntil;

        /// <summary>Quiet period after a draw fault before trying to render again.</summary>
        public static double DrawRetrySeconds = 5.0;
        /// <summary>Draw faults before the picture is given up for the session.</summary>
        public static int MaxDrawFaults = 5;

        static double Seconds()
        {
            try { return MyAPIGateway.Session == null ? 0.0 : MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds; }
            catch { return 0.0; }
        }
        bool m_saidReady;
        bool m_saidBed;
        Lakes.Phase m_lakePhase = Lakes.Phase.Idle;

        public override void LoadData()
        {
            try
            {
                m_dedicated = MyAPIGateway.Utilities != null && MyAPIGateway.Utilities.IsDedicated;

                FathomLog.Begin(
                    Brand.Credit + " -- ocean water for EarthLike. "
                  + "Session started " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss") + "Z. "
                  + (m_dedicated ? "DEDICATED SERVER: physics only, nothing is drawn."
                                 : "Client: surface, spray, sheet and physics."));

                // 2026-11-06: where this mod's shipped water manifests are read from (WaterManifest.For)
                try { WaterManifest.ModItem = ModContext.ModItem; } catch (Exception e) { FathomLog.Line("manifest: mod location not known -- " + e.Message); }

                // PlanetWater keeps its own hook so it can be used without this component.
                PlanetWater.UseLog(FathomLog.Line);
                PlanetWaterSelection.Initialize();
                FathomOxygenProvider.Register();
                WaterAudio.Reset();

                FathomLog.Line("waiting for the world to report ready (planet present, generator "
                    + "resolved, radii non-zero) then " + SettleTicks + " ticks to settle; hard cap "
                    + StartupTicks + " ticks. A climate read on tick one reads a half-built world "
                    + "and then caches it, but the right gate is the CONDITION, not a tick count.");

                // The chat command. Hooked in LoadData rather than on first tick so
                // that /lakes answers even before the lakes are solved -- it says
                // which phase it is in, which is a better answer than silence.
                if (!m_dedicated) LakeFinder.Hook();
            }
            catch (Exception e)
            {
                // Nothing here may take the session down, including the logger itself.
                try { FathomLog.Line("load failed: " + e.Message); } catch { }
            }
        }

        public override void UpdateAfterSimulation()
        {
            if (!m_started)
            {
                m_ticks++;
                string why;
                if (m_settle < 0)
                {
                    if (Ready(out why)) { m_settle = SettleTicks; FathomLog.Line("ready at tick "
                        + m_ticks + " -- " + why + "; settling " + SettleTicks + " ticks."); }
                    else if (m_ticks < StartupTicks) return;
                    else { m_settle = 0; FathomLog.Line("CAP: " + StartupTicks
                        + " ticks elapsed and the world still reports '" + why
                        + "' -- starting anyway. A sea that never appears is worse than one read early."); }
                }
                if (m_settle-- > 0) return;
                m_started = true;
                try
                {
                    FathomLog.Line("start at tick " + m_ticks + " (cap was " + StartupTicks
                        + "). " + Sun.Report(), true);
                    FathomLog.Line("material: " + PlanetWaterMaterial.Report(), true);
                }
                catch { }
            }

            // *** THE BONE PROBE, pumped every tick while it is running. ***
            // It samples the skeleton for ~0.8 s after firing a transition, so it needs a tick
            // and cannot live inside the chat handler. Runs only when /anim probe started it,
            // and reports itself when finished -- no eyeballing required.
            // *** A SCHEDULED END TRANSITION. No clip may strand the player. ***
            if (!m_dedicated)
            {
                try
                {
                    var ech = PlanetWater.LocalCharacter();
                    if (ech != null && MoveAnim.OursLive(ech))
                    {
                        string eline = MoveAnim.EndPump(ech);
                        if (eline != null) FathomLog.Line("  -> " + eline);
                    }
                }
                catch { }
            }

            if (!m_dedicated)
            {
                try
                {
                    var ach = PlanetWater.LocalCharacter();
                    if (ach != null && MoveAnim.OursLive(ach))
                    {
                        // Buoyancy is the authoritative wetness source and drives SwimAnim on the
                        // same water/depth test as the physics. Do not re-sample the render
                        // binding here: a camera/render rebind must not cancel a valid swim pose.
                        string aline = AstronautLocomotion.Tick(ach);
                        if (aline != null) FathomLog.Line("  -> " + aline);
                    }
                }
                catch (Exception ae) { FathomLog.Line("  -> astronaut animation THREW: " + ae.ToString()); }
            }

            // *** PARKOUR: the Assassin's Creed model. Jump/Crouch + what Traverse sees. ***
            // Client only -- a dedicated server has no local input to read.
            if (!m_dedicated && Parkour.Enabled)
            {
                try
                {
                    var pch = PlanetWater.LocalCharacter();
                    if (pch != null && MoveAnim.OursLive(pch))
                    {
                        string pline = Parkour.Tick(pch);
                        if (pline != null)
                        {
                            FathomLog.Line("  -> " + pline);   // log only: no chat line while the player moves (workshop release)
                        }
                    }
                }
                catch (Exception pe)
                {
                    Parkour.Suppressed = true;   // never let input reading break the session
                    try { FathomLog.Line("  -> parkour SUPPRESSED after: " + pe.Message); } catch { }
                }
            }

            long perfTick = WaterPerformance.BeginTick();

            // *** THE RECORDER: real movement, per state, pumped every tick. ***
            if (MoveAnim.RecOn && !m_dedicated)
            {
                try
                {
                    var rch = PlanetWater.LocalCharacter();
                    if (rch != null)
                    {
                        string rline = MoveAnim.RecPump(rch);
                        if (rline != null)
                        {
                            FathomLog.Line("  -> " + rline);
                            try { MyAPIGateway.Utilities.ShowMessage("Fathom", rline); } catch { }
                        }
                    }
                }
                catch (Exception re)
                {
                    try { FathomLog.Line("  -> rec THREW: " + re.Message); } catch { }
                }
            }

            // *** AUTO MODE: the trigger comes from gameplay, never from the chat box. ***
            if (MoveAnim.AutoOn && !m_dedicated)
            {
                try
                {
                    var ach = PlanetWater.LocalCharacter();
                    if (ach != null)
                    {
                        string aline = MoveAnim.AutoPump(ach);
                        if (aline != null)
                        {
                            FathomLog.Line("  -> " + aline);
                            try { MyAPIGateway.Utilities.ShowMessage("Fathom", aline); } catch { }
                        }
                    }
                }
                catch (Exception ae)
                {
                    try { FathomLog.Line("  -> auto THREW: " + ae.Message); } catch { }
                }
            }

            if (MoveAnim.TraceRunning)
            {
                try
                {
                    string tdone = MoveAnim.TracePump();
                    if (tdone != null)
                    {
                        FathomLog.Line("  -> " + tdone);
                        try { MyAPIGateway.Utilities.ShowMessage("Fathom", tdone); } catch { }
                    }
                }
                catch (Exception te)
                {
                    try { FathomLog.Line("  -> trace THREW: " + te.Message); } catch { }
                }
            }

            if (MoveAnim.CalRunning)
            {
                try
                {
                    string cdone = MoveAnim.CalPump();
                    if (cdone != null)
                    {
                        FathomLog.Line("  -> " + cdone);
                        try { MyAPIGateway.Utilities.ShowMessage("Fathom", cdone); } catch { }
                    }
                }
                catch (Exception ce)
                {
                    try { FathomLog.Line("  -> cal THREW: " + ce.Message); } catch { }
                }
            }

            if (MoveAnim.ProbeRunning)
            {
                try
                {
                    string done = MoveAnim.Pump();
                    if (done != null)
                    {
                        FathomLog.Line("  -> " + done);
                        try { MyAPIGateway.Utilities.ShowMessage("Fathom", done); } catch { }
                    }
                }
                catch (Exception pe)
                {
                    try { FathomLog.Line("  -> probe THREW: " + pe.Message); } catch { }
                }
            }

            long waterStepPerf = WaterPerformance.Begin();
            try
            {
                PlanetWater.Ensure();
                Water.Sweep();
                Water.Select();
                FathomOxygenProvider.Register();
                if (!m_dedicated)
                {
                    WaterAudio.Update();
                    WaterInstruments.Update();
                }

                // THE LAKE SOLVER. Samples the planet a few hundred points per tick, then fills
                // every depression to its own level once. Driven from here and not from the draw
                // so it keeps running on a dedicated server, where nothing is drawn but buoyancy
                // still has to know where the water is.
                var lp = PlanetWater.BoundPlanet;
                var lakeProbe = SeaBedPreparation.ProbePlanet(lp);
                if (lakeProbe != null) Lakes.Tick(lakeProbe);

                PlanetWater.Physics();

                // *** WHAT THE WATER DOES TO YOU. See Drown.cs. ***
                // Driven from the SIM half, beside the buoyancy, and for the same reason: it is
                // authoritative state, not a picture. Server-gated inside `Step`.
                try
                {
                    if (PlanetWater.Bound && MyAPIGateway.Session != null
                        && MyAPIGateway.Session.IsServer && MyAPIGateway.Players != null)
                    {
                        m_drownPlayers.Clear();
                        MyAPIGateway.Players.GetPlayers(m_drownPlayers);
                        double drownNow = Seconds();
                        for (int i = 0; i < m_drownPlayers.Count; i++)
                        {
                            var player = m_drownPlayers[i];
                            var dch = player == null ? null : player.Character;
                            if (dch == null || dch.Closed || dch.MarkedForClose) continue;
                            Drown.Step(dch, drownNow,
                                       PlanetWater.GravityAt(dch.PositionComp.GetPosition()));
                        }
                    }
                }
                catch (Exception e) { FathomLog.Line("drown: " + e.ToString(), true); }

                // ---- the two openings, both driven from the SIM half ----
                // Neither belongs in Draw: SeaBed is a budgeted cache fill and SeaLight is world
                // state the engine lights from, and both must keep working on a dedicated server
                // where nothing is drawn. SeaLight checks Client itself for the light; SeaBed's
                // material read is useful to a server too, because foam scale feeds physics-side
                // surf behaviour as well as colour.
                if (lp != null)
                {
                    SeaBed.Tick(lp, PlanetWater.LastEye, PlanetWater.SeaRadius, PlanetWater.Centre);
                    // Tree culling is runtime state and safe, so it is always on. Painting is
                    // written into the save and only advances when the player has asked for it.
                    SeaFloor.CullTick(PlanetWater.LastEye, PlanetWater.Centre, PlanetWater.SeaRadius);
                    SeaFloor.PaintTick(lp, PlanetWater.Centre, PlanetWater.SeaRadius);
                    if (!m_dedicated)
                    {
                        Vector3D up = PlanetWater.LastEye - PlanetWater.Centre;
                        double upl = up.Length();
                        if (upl > 1.0)
                            SeaLight.Update(PlanetWater.LastEye, up / upl,
                                            PlanetWater.DepthAt(PlanetWater.LastEye),
                                            PlanetWater.PhoticGameDepth);
                    }
                }

                if (!m_saidReady && Water.TrackedCount > 0)
                {
                    m_saidReady = true;
                    FathomLog.Line("ocean registry: " + Water.Status2(), true);
                    // What the water is doing TO you, beside what it is doing. A drowning
                    // that leaves no number is a death the owner cannot account for.
                    FathomLog.Line(Drown.Report(), true);
                }
                if (!m_saidBed && SeaBed.Ready)
                {
                    m_saidBed = true;
                    FathomLog.Line(SeaBed.Report() + " | " + SeaLight.Report()
                        + " | " + SeaFloor.Report(), true);
                }
                if (m_lakePhase != Lakes.State)
                {
                    m_lakePhase = Lakes.State;
                    FathomLog.Line(Lakes.Report(), true);
                }
            }
            catch (Exception e)
            {
                // The sim half failing is not a reason to stop drawing, and vice versa, so this
                // catch is separate from the draw one and does NOT disable the renderer.
                FathomLog.Line("water step failed this tick -- " + e.Message);
            }
            WaterPerformance.RecordWaterStep(waterStepPerf);
            WaterPerformance.RecordTick(perfTick);
        }

        public override void Draw()
        {
            if (m_dedicated || !m_started || m_drawFailed) return;
            // A CONTROLLED RETRY, not a permanent surrender on the first throw. A transient fault
            // -- a frame where an entity vanished mid-draw -- costs a few quiet seconds instead of
            // the rest of the session.
            if (m_drawFaults > 0 && Seconds() < m_drawQuietUntil) return;
            if (Water.Draw != Water.Source.Own) return;

            try
            {
                PlanetWater.Draw();
            }
            catch (Exception e)
            {
                // *** A DRAWING FAULT MUST NOT REMOVE THE WATER'S PHYSICAL SUPPORT. ***
                //
                // This used to do three things: set `m_drawFailed`, set `Water.Draw = Off`, and
                // call `PlanetWater.Forget()`. The second and third are the bug.
                //
                // `Water.Draw` is the ROUTE -- it answers "who owns the sea", us or another water
                // mod -- and `Buoyancy.Step` reads it:
                //     if (Water.Draw != Water.Source.Own) { Release(); ... return; }
                // So one rendering exception released the character's buoyancy FOR THE SESSION.
                // In survival that is: you are swimming, a billboard throws, and you sink. And
                // `Forget()` threw away the binding and the grid that the physics needs, so even
                // a later recovery had nothing to stand on.
                //
                // Rendering, physics and the water DATA are three different things. A renderer
                // that throws loses only the picture.
                m_drawFaults++;
                m_drawQuietUntil = Seconds() + DrawRetrySeconds;
                bool giveUp = m_drawFaults >= MaxDrawFaults;
                if (giveUp) m_drawFailed = true;          // the picture, and only the picture
                // Drop the PATCH, which is what a draw fault is likely to have left bad, and keep
                // the binding the physics stands on. See PlanetWater.DropGrid.
                try { PlanetWater.DropGrid(); } catch (Exception) { }
                FathomLog.Line("water: the renderer threw (" + m_drawFaults + " of "
                    + MaxDrawFaults + ") -- "
                    + (giveUp ? "DRAWING IS OFF for this session"
                              : "retrying in " + DrawRetrySeconds.ToString("0") + " s")
                    + ". Buoyancy and the water data are UNTOUCHED. -- "
                    + e.Message + " | " + e.StackTrace);
                FathomLog.Flush();
            }
        }

        protected override void UnloadData()
        {
            try { SeaFloor.CancelPaint(); } catch { }
            try { SeaBedFill.Cancel(); }   catch { }
            try { SeaBedPreparation.Forget(); } catch { }
            try { SeaBedFill.Forget(); }   catch { }
            try { SeaFloor.Forget(); }     catch { }
            try { SeaLight.Forget(); }     catch { }
            try { SeaBed.Forget(); }       catch { }
            try { Cavity.Forget(); }       catch { }
            try { SwimAnim.Forget(); }     catch { }
            try { Traverse.Forget(); }     catch { }
            try { Parkour.Forget(); }      catch { }
            try { AstronautLocomotion.Forget(); } catch { }
            // Buoyancy owns PERSISTENT entity state (gravity, damping) while the player is wet,
            // so a session teardown that forgets to hand it back leaves a half-weight astronaut.
            try { Buoyancy.Release(); }    catch { }
            try { LakeFinder.Unhook(); }   catch { }
            try { WaterAudio.Reset(); }    catch { }
            try { WaterInstruments.Reset(); } catch { }
            try { FathomOxygenProvider.Unregister(); } catch { }
            try { PlanetWaterSelection.Unload(); } catch { }
            try { PlanetWater.FogOff(); }  catch { }
            try { PlanetWater.Forget(); }  catch { }
            try { Water.Forget(); }        catch { }
            try
            {
                FathomLog.Line("session ended. " + FathomLog.Lines + " lines.");
                FathomLog.Flush();
            }
            catch { }
        }
    }
}
