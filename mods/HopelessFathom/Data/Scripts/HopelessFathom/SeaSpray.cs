// WATER THAT HAS LEFT THE SURFACE.
//
// Owner, 2026-09-28: "FSD supercruse uses particle effects. Figure out how it does it and use that
// to create the sea foam that you keep insisting you cant make."
//
// HOW FSD DOES IT, read out of its source on this machine rather than inferred from the workshop
// page (`workshop\content\244850\2640137506\Data\Scripts\WarpDrive\WarpSystem.cs`, and its
// `Data\Particles.sbc`). It is four lines and a definition file:
//
//     MatrixD fromDir = MatrixD.CreateFromDir(-forward);
//     fromDir.Translation = centre + offset;
//     MyParticlesManager.TryCreateParticleEffect("WarpStart", ref fromDir, ref origin,
//                                                uint.MaxValue, out effect);
//     effect.UserScale = gridWidth / 30;
//
// then `effect.SetTranslation(ref origin)` every tick while it runs and `effect.StopEmitting(10f)`
// to let it fade. `uint.MaxValue` means world space, so the effect stays where it is put and the
// caller moves it. THE ENGINE SIMULATES IT ON THE GPU. The mod supplies a rate and a place.
//
// THAT IS THE WHOLE TECHNIQUE, and it is the one thing `PlanetWater` could not do for itself:
// every pixel it draws is a vertex of a surface, so it can make a patch of sea WHITE but it cannot
// make anything LEAVE the sea. Spray rises, arcs, drifts downwind and falls back. No per-vertex
// colour blend of any quality reaches that, because the water is not there any more.
//
// AND THE BLOCKER I HAD RECORDED WAS NOT REAL. `src/Core/Spray.cs`'s header has the full
// correction; the short version is that FSD's effect draws on `Atlas_D_01`, which is a VANILLA
// transparent material, so the "needs a transparent material definition" I wrote into the record
// needed nothing but a lookup to retire.
//
// WHAT IS DELIBERATELY DIFFERENT HERE
//
//   * FSD has ONE effect on ONE grid. A sea has surf everywhere, so this keeps a POOL of handles
//     and moves them to wherever is breaking hardest this frame. Handles are created once and
//     reused; creating and destroying per frame is what makes particle code expensive.
//   * FSD picks its rate from grid width. This picks it from MEASURED PHYSICS -- `Spray.RateAt`,
//     which is Deike (2022)'s entrained-air relation fed by this project's own whitecap coverage,
//     so the spray and the foam cannot disagree about how broken the sea is.
//   * FSD never has to fail. This does: the definition lives in a MOD, and a world without that
//     mod resolves nothing.
//
// A MISSING DEFINITION IS SILENT, AND THIS PROJECT HAS ALREADY PAID FOR THAT ONCE.
// Revale's note states it plainly -- `TryCreateParticleEffect` returns false with a null effect and
// says nothing else. That is EXACTLY the shape of the spawn-patch bug: a silent fall-through is
// indistinguishable from "not installed", and the ABSENCE of a log line was the whole diagnosis.
// So this says so, out loud, once, and names which name failed and what it fell back to.
//
// THE FALLBACK IS A VANILLA EFFECT, per the standing rule that a new path goes BESIDE a working
// one. `Landing_Jet_Ground_Snow` ships with the game, so it resolves in every world including the
// autotest EmptyWorld, which loads no mods at all. It is the same effect `Fathom_SeaSpray` was
// copied from, so the fallback looks like the real thing rather than like nothing.
using System;
using Sandbox.ModAPI;
using VRage.Game;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>Particle spray thrown off the breaking sea. Client-side only.</summary>
    public static class SeaSpray
    {
        /// <summary>The whole feature. False restores the build before it exactly.</summary>
        public static bool Enabled = true;

        /// <summary>The mod-supplied definition, preferred.</summary>
        public static string EffectName = "Fathom_SeaSpray";

        /// <summary>
        /// REMOVED 2026-10-03, on the owner's rule that water is entirely ours to make.
        ///
        /// This used to name a vanilla SNOW effect, so that a world without the particle mod still
        /// got spray. That reasoning belonged to the PLUGIN, where the definition lived in a
        /// separate mod that might not be enabled. In Fathom the definition ships inside this mod:
        /// if Data/Particles.sbc did not load, the mod did not load, and there is nothing to fall
        /// back FROM.
        ///
        /// Keeping it would also have been the snowflake reflex again - the sea once shipped a
        /// recoloured snowflake as foam. Sea spray made of Keen's snow is not sea spray.
        /// No fallback. If our effect does not resolve, spray is off and the log says so.
        /// </summary>
        public const string FallbackEffectName = null;

        /// <summary>
        /// How many emitters may be alive at once. Chosen as a BUDGET, not a look: each is a GPU
        /// effect the engine simulates whether or not it is on screen, and the sea has thousands
        /// of breaking vertices. The pool is filled with the hardest-breaking sites, so raising
        /// this adds weaker surf rather than more of the same.
        /// </summary>
        public static int MaxEmitters = 24;

        /// <summary>
        /// Below this emission strength a site is not worth an emitter. Not zero: the rate goes to
        /// zero smoothly, so without a floor the pool would spend its whole budget on sea that is
        /// barely breaking and starve the surf line that is.
        /// </summary>
        public static double MinStrength = 0.06;

        /// <summary>
        /// Metres a spray plume stands above the water it comes off. Small: the emitter is the
        /// FOOT of the plume, not its top, and the particle definition throws the rest.
        /// </summary>
        public static double StandoffM = 1.0;

        /// <summary>
        /// *** SPRAY BELOW THE SURFACE, AND WHY A 1 m STANDOFF WAS NEVER ENOUGH. ***
        ///
        /// Owner: *"the ocean spray is under the water as well as on top and that does not look
        /// right"*.
        ///
        /// The emitter is placed at the breaking vertex plus StandoffM, and the comment above
        /// calls the emitter the FOOT of the plume on purpose. That is right for the plume's
        /// SHAPE and wrong for its EXTENT: a GPU particle effect throws droplets in every
        /// direction from its origin, so an origin one metre above the water puts a large
        /// fraction of the plume BELOW the waterline, where it is drawn through a transparent
        /// surface and reads as spray underwater. Nothing was culling it, because nothing knew
        /// the surface was there.
        ///
        /// Two gates, and they answer different halves of the complaint:
        ///   * SubmergedCull stops emitting when the CAMERA is below the waterline. Spray is a
        ///     thing that happens where air meets water; seen from underneath there is no
        ///     physical reason for it to be there at all, and Shade already suppresses the sky
        ///     reflection from below for the same reason.
        ///   * LiftByPlume raises the origin by a fraction of the plume's own size, so the
        ///     droplet cloud sits ON the water rather than straddling it.
        /// </summary>
        public static bool SubmergedCull = true;

        /// <summary>
        /// Extra lift as a fraction of the plume scale, on top of StandoffM. 0 restores the old
        /// behaviour exactly, which is how this was measured against itself.
        /// </summary>
        public static double LiftByPlume = 0.6;

        /// <summary>
        /// *** SPENDING THE 24 EMITTERS WHERE THEY CAN BE SEEN. ***
        ///
        /// Owner: *"I still think we are wasting a lot of draw calls on rendering so much of
        /// it."* He is right, and the waste is not the COUNT -- it is the RANKING.
        ///
        /// Offer() kept the hardest-breaking sites and nothing else, with no regard for whether
        /// the player could see them. The comment even claimed the pool holds "the hardest
        /// breaking sites ON SCREEN", which was never true: there was no view test anywhere in
        /// this file. So on a shoreline wrapping behind the camera, emitters went to the biggest
        /// breakers regardless of direction, and a plume two kilometres away got the same budget
        /// as one at fifty metres while covering a few pixels.
        ///
        /// AND IT COSTS MORE THAN ITS OWN DRAW CALLS. GPU particles go into the SAME
        /// MAX_BILLBOARDS_SIZE pool as the water surface -- 32,768 per frame for the WHOLE GAME,
        /// clamped silently -- and the surface is already measured at 16,361 of it. Every droplet
        /// spent behind the camera is budget taken from the sea in front of it.
        ///
        /// So strength is now weighted by visibility before it competes. A site behind the camera
        /// scores zero and never takes a slot.
        /// </summary>
        public static bool ViewWeighted = true;

        /// <summary>Beyond this a plume is a few pixels and not worth an emitter.</summary>
        public static double ViewReachM = 900.0;

        /// <summary>Weight for a site at the edge of the view cone. Not 0 -- surf just off screen
        /// becomes visible as the player turns, and popping in reads worse than a faint plume.</summary>
        public static double EdgeWeight = 0.25;

        /// <summary>Overall plume size multiplier, the one honest taste knob.</summary>
        public static double ScaleMultiplier = 1.0;

        /// <summary>
        /// Apply `Spray.LifeMultiplierFor` so spray hangs longer in low gravity.
        /// OFF, and `Core.Spray` says why: it is NOT established whether the engine already scales
        /// a generation's `Gravity` by ambient gravity, and if it does this double-counts. The
        /// arithmetic is right and the measurement has not been made, so it ships off.
        /// </summary>
        public static bool ScaleLifeWithGravity = false;

        // ---- state ---------------------------------------------------------------------------

        static MyParticleEffect[] s_fx;
        static Vector3D[] s_at;
        static double[] s_strength;
        static int[] s_rank;          // candidate slot -> filled this pass
        static int s_count;           // candidates offered and kept this pass
        /// <summary>Wet vertices offered this pass, and how many cleared the gate. The RATIO is
        /// the fraction of the sea we are calling broken, and it is the number to compare against
        /// SeaState.WhitecapFraction(wind) -- the fit this gate is supposed to reproduce. Reported
        /// rather than assumed, because the onset steepness is a tuned value and this is how it
        /// gets calibrated instead of guessed.</summary>
        static int s_offered, s_qualified;
        public static int Offered { get { return s_offered; } }
        public static int Qualified { get { return s_qualified; } }
        static string s_resolved;     // the name that actually worked, or null
        static bool s_said;
        static bool s_dead;           // neither name resolved; stop trying
        static double s_gravity = 9.81;
        static double s_wind;
        static Vector3D s_camPos, s_camFwd;
        static bool s_haveCam, s_submerged;
        static int s_culled;

        // FOUR CAUSES, ONE NUMBER, 2026-10-05. The log said "7 culled as out of view/too far" --
        // every breaking vertex in the frame discarded -- and that string cannot say WHICH of the
        // four `return`s in Offer() did it. Two of the four are the ones that only bite in third
        // person, which is the view the owner reports as worst: `s_cullSub` (the CAMERA is under
        // the surface, which in third person happens while the body is in air and vice versa) and
        // `s_cullFar` (the reach is measured from the camera, which sits metres further from the
        // wave than the player does). Merging those with "behind the camera" and "lost the weight
        // tie" made the one measurement that distinguishes them unreadable.
        //
        // RULE: a counter shared by several branches cannot diagnose any of them. One per cause.
        static int s_cullSub, s_cullFar, s_cullBehind, s_cullWeight;
        public static string CullBreakdown
        {
            get
            {
                return "sub=" + s_cullSub + " far=" + s_cullFar
                     + " behind=" + s_cullBehind + " weight=" + s_cullWeight;
            }
        }

        /// <summary>Sites rejected this pass for being out of view, behind, or too far.</summary>
        public static int Culled { get { return s_culled; } }
        /// <summary>True when the camera is under the waterline and spray is suppressed.</summary>
        public static bool Submerged { get { return s_submerged; } }

        static void s_log(string m) { FathomLog.Line(m); }

        static bool Client
        {
            get
            {
                try { return MyAPIGateway.Utilities != null && !MyAPIGateway.Utilities.IsDedicated; }
                catch (Exception) { return false; }
            }
        }

        /// <summary>Start a pass. Everything offered afterwards competes for the pool.</summary>
        public static void Begin(double gravityMs2, double windMs)
        {
            s_count = 0; s_offered = 0; s_qualified = 0; s_culled = 0;
            s_cullSub = 0; s_cullFar = 0; s_cullBehind = 0; s_cullWeight = 0;
            s_gravity = gravityMs2 > 0.0 ? gravityMs2 : 9.81;
            s_wind = windMs;
            // The camera, read ONCE per pass rather than per offered vertex. Offer runs up to
            // 16,384 times a frame and a property fetch in there is the same mistake the
            // reflection march made with its cross product.
            s_haveCam = false; s_submerged = false;
            try
            {
                var cam = MyAPIGateway.Session != null ? MyAPIGateway.Session.Camera : null;
                if (cam != null)
                {
                    s_camPos = cam.Position;
                    s_camFwd = cam.WorldMatrix.Forward;
                    s_haveCam = true;
                    // Below the waterline there is no air-water interface here to break on.
                    s_submerged = SubmergedCull && PlanetWater.DepthAt(s_camPos) > 0.0;
                }
            }
            catch { s_haveCam = false; }
            if (s_strength == null || s_strength.Length != MaxEmitters)
            {
                s_strength = new double[MaxEmitters];
                s_at = new Vector3D[MaxEmitters];
                s_rank = new int[MaxEmitters];
            }
            for (int i = 0; i < MaxEmitters; i++) s_strength[i] = 0.0;
        }

        /// <summary>
        /// Offer one breaking vertex. Kept only if it beats the weakest site held so far, so the
        /// pool ends the pass holding the hardest-breaking `MaxEmitters` sites on screen and the
        /// caller does not have to sort anything.
        /// </summary>
        public static void Offer(Vector3D world, Vector3D up, double shoaledHeightM, double depthM,
                                 double localSteepness)
        {
            if (!Enabled || s_dead || s_strength == null) return;
            s_offered++;
            // Nothing breaks on a surface the camera is underneath.
            if (s_submerged) { s_culled++; s_cullSub++; return; }

            double s = Spray.RateAt(s_wind, shoaledHeightM, depthM, localSteepness);
            if (!(s > MinStrength)) return;
            s_qualified++;

            if (ViewWeighted && s_haveCam)
            {
                Vector3D d = world - s_camPos;
                double dist = d.Length();
                if (dist > ViewReachM) { s_culled++; s_cullFar++; return; }
                if (dist > 1e-6)
                {
                    // Dot against forward: 1 dead ahead, 0 abeam, negative behind. Behind the
                    // camera scores zero and the site never competes; abeam keeps EdgeWeight so
                    // surf just off screen does not pop in when the player turns.
                    double fwd = Vector3D.Dot(d / dist, s_camFwd);
                    if (fwd <= 0.0) { s_culled++; s_cullBehind++; return; }
                    double w = EdgeWeight + (1.0 - EdgeWeight) * fwd;
                    // Near sites are worth more: a plume's screen area falls off as 1/dist^2, so
                    // the budget should follow. Held above a floor so a distant breaker inside
                    // the reach is not ranked at exactly zero and lost to a tie.
                    double near = 1.0 - (dist / ViewReachM);
                    w *= 0.25 + 0.75 * near * near;
                    s *= w;
                    if (!(s > 0.0)) { s_culled++; s_cullWeight++; return; }
                }
            }

            int worst = 0;
            for (int i = 1; i < MaxEmitters; i++) if (s_strength[i] < s_strength[worst]) worst = i;
            if (!(s > s_strength[worst])) return;

            s_strength[worst] = s;
            // Lift the origin clear of the waterline. See the note on LiftByPlume: the plume is
            // thrown in every direction from here, so an origin level with the surface puts half
            // the droplets under it.
            s_at[worst] = world + up * (StandoffM + LiftByPlume * ScaleMultiplier * PlumeScale());
            if (s_count < MaxEmitters) s_count++;
        }

        /// <summary>Commit the pass: move, start and stop emitters to match what was offered.</summary>
        public static void End()
        {
            if (!Enabled || s_dead || !Client) { return; }
            try
            {
                if (s_fx == null || s_fx.Length != MaxEmitters) s_fx = new MyParticleEffect[MaxEmitters];

                for (int i = 0; i < MaxEmitters; i++)
                {
                    double s = s_strength[i];
                    if (!(s > 0.0))
                    {
                        // Nothing breaking here any more. Let what is in the air fall rather than
                        // deleting it mid-flight, which reads as the spray blinking out.
                        if (s_fx[i] != null && !s_fx[i].IsStopped) s_fx[i].StopEmitting(2.0f);
                        continue;
                    }

                    Vector3D at = s_at[i];
                    if (s_fx[i] == null || s_fx[i].IsStopped)
                    {
                        if (!Spawn_(at, out s_fx[i])) { s_dead = true; return; }
                    }
                    else
                    {
                        s_fx[i].SetTranslation(ref at);
                        s_fx[i].Play();
                    }

                    MyParticleEffect e = s_fx[i];
                    if (e == null) continue;

                    // The measured strength drives BIRTH RATE, not size: a harder-breaking wave
                    // throws MORE water, it does not throw bigger droplets. Size follows the sea
                    // state instead, through the wave height the caller is already running on.
                    e.UserBirthMultiplier = (float)s;
                    e.UserScale = (float)(ScaleMultiplier * PlumeScale());
                    if (ScaleLifeWithGravity)
                        e.UserLifeMultiplier = (float)Spray.LifeMultiplierFor(s_gravity);

                    // Foam is white but it is bubbles over water, never paper -- the same 0.92
                    // SeaState already uses, so the particles and the surface agree.
                    e.UserColorMultiplier = new Vector4(
                        (float)PlanetWater.FoamWhite, (float)PlanetWater.FoamWhite,
                        (float)PlanetWater.FoamWhite, 1f);
                }
            }
            catch (Exception ex) { s_dead = true; s_log("spray: off after a throw -- " + ex.Message); }
        }

        /// <summary>
        /// Plume size from the sea state. `Hs` is the significant height, so a force-12 sea throws
        /// a plume an order of magnitude bigger than a breeze does, and it is already measured.
        /// Bounded at both ends so a flat calm still shows a wisp and a storm does not fill the
        /// screen with one billboard.
        /// </summary>
        static double PlumeScale()
        {
            double hs = PlanetWater.Sea.SignificantHeightM;
            if (!(hs > 0.0)) return 0.35;
            double r = Math.Sqrt(hs) * 0.5;
            return r < 0.35 ? 0.35 : (r > 4.0 ? 4.0 : r);
        }

        /// <summary>
        /// Create one emitter, preferring the mod definition and falling back to vanilla.
        /// SAYS WHICH ONE IT GOT, once, because a missing definition is otherwise silent.
        /// </summary>
        static bool Spawn_(Vector3D at, out MyParticleEffect fx)
        {
            fx = null;
            MatrixD m = MatrixD.CreateFromDir(Vector3D.Up);
            m.Translation = at;
            Vector3D origin = at;

            if (s_resolved != null)
                return MyParticlesManager.TryCreateParticleEffect(s_resolved, ref m, ref origin, uint.MaxValue, out fx)
                       && fx != null;

            if (MyParticlesManager.TryCreateParticleEffect(EffectName, ref m, ref origin, uint.MaxValue, out fx) && fx != null)
            {
                s_resolved = EffectName;
                if (!s_said) { s_said = true; s_log("spray: '" + EffectName + "' resolved from the mod; up to " + MaxEmitters + " emitters."); }
                return true;
            }

            if (!s_said)
            {
                s_said = true;
                s_log("spray: '" + EffectName + "' did not resolve. It is declared in this mod's own "
                    + "Data/Particles.sbc, so this means the definition failed to load, not that a "
                    + "dependency is missing - there is no dependency. Spray is off for this "
                    + "session; the sea's colour foam is unaffected.");
            }
            return false;
        }

        // ---- A BODY HITTING THE WATER -------------------------------------------
        //
        // Owner, 2026-09-30: "Water also doesn't react to the player like I requested no ripples
        // or spray come up when you hit the water."
        //
        // He is right and the gap is structural rather than a missing constant: everything this
        // file has done since it was written is emit where THE SEA breaks -- surf, chosen from
        // the bathymetry when the wave grid is rebuilt. Nothing ever asked what a body DID to the
        // water, so an astronaut could fall into the ocean in total silence at any speed.
        //
        // This is a ONE-SHOT at a point rather than a pooled emitter, because an impact is an
        // event and not a place: it plays, it is told to stop emitting, and the engine ages the
        // particles out on their own. StopEmitting rather than Stop, so the splash that is
        // already in the air finishes its arc instead of vanishing mid-flight.

        /// <summary>Splashes may be switched off without touching the surf emitters.</summary>
        public static bool Splashes = true;

        /// <summary>Scale of the splash at a full-speed entry, as a multiple of the effect's own.</summary>
        public static double SplashScale = 2.5;

        static int s_splashCount;
        public static int SplashCount { get { return s_splashCount; } }

        /// <summary>
        /// Throw a splash at a point on the surface. <paramref name="strength"/> is 0..1 from the
        /// speed the body crossed the waterline at, so a step off a ledge and a terminal-velocity
        /// arrival do not look the same.
        /// </summary>
        public static bool Splash(Vector3D at, Vector3D up, double strength)
        {
            if (!Enabled || !Splashes || s_dead) return false;
            if (strength <= 0.0) return false;
            if (strength > 1.0) strength = 1.0;

            MyParticleEffect fx;
            // oriented along the LOCAL up, not world up: on a planet those differ, and a splash
            // thrown along world up would lie over sideways everywhere but one spot on the globe.
            MatrixD m = MatrixD.CreateFromDir(up);
            m.Translation = at;
            Vector3D origin = at;

            string name = s_resolved ?? EffectName;
            if (!MyParticlesManager.TryCreateParticleEffect(name, ref m, ref origin, uint.MaxValue, out fx)
                || fx == null)
            {
                if (!Spawn_(at, out fx) || fx == null) return false;
            }

            try
            {
                fx.UserScale = (float)(0.35 + SplashScale * strength);
                fx.UserBirthMultiplier = (float)(0.5 + 2.0 * strength);
                fx.UserVelocityMultiplier = (float)(0.5 + 1.5 * strength);
                fx.StopEmitting(2.0f);      // let what is already thrown finish its arc
            }
            catch { }
            s_splashCount++;
            return true;
        }

        /// <summary>Drop every emitter. Called when the water stops tracking a planet.</summary>
        public static void Forget()
        {
            try
            {
                if (s_fx != null)
                    for (int i = 0; i < s_fx.Length; i++)
                    {
                        if (s_fx[i] == null) continue;
                        try { s_fx[i].Stop(); MyParticlesManager.RemoveParticleEffect(s_fx[i]); }
                        catch (Exception) { }
                        s_fx[i] = null;
                    }
            }
            catch (Exception) { }
            s_resolved = null; s_said = false; s_dead = false; s_count = 0;
        }

        /// <summary>What `/ps3 water` reports.</summary>
        public static string Status()
        {
            if (!Enabled) return "spray=off";
            if (s_dead) return "spray=unavailable";
            int live = 0;
            if (s_fx != null) for (int i = 0; i < s_fx.Length; i++) if (s_fx[i] != null && !s_fx[i].IsStopped) live++;
            return (s_submerged ? "spray=SUBMERGED(off) " : "")
                 + "spray=" + live + "/" + MaxEmitters
                 + (s_resolved == null ? "(not started)" : (s_resolved == EffectName ? "(mod)" : "(vanilla)"))
                 + " rate=" + Spray.Rate(s_wind).ToString("0.00");
        }
    }
}
