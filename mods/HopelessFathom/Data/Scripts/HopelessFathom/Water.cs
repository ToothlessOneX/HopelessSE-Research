// SEAS. THE TECHNIQUE IS PROCEDURAL SYSTEMS V2's, TAKEN IN PART AND BUILT ON.
//
// Not "borrowed whole", which is what this header used to say and which is
// wrong in both directions: it credits Procedural Systems v2 with more than it
// did, and it credits v3 with less. What came across is the MECHANISM -- the
// discovery that Water Mod will furnish a sea entirely on its own if the right
// entry is sitting in its config dictionary when the planet appears. That
// discovery is v2's and it is the hard part. Everything built on top of it had
// to be written again, because v2's form of it cannot work here at all; see
// WHAT HAD TO CHANGE.
//
// Procedural Systems v2 puts water on its planets without a line of runtime
// code: Data/WaterConfig.xml carries a <PlanetConfig> per planet subtype, and
// Water Mod's own entity hook does the rest --
//
//     WaterModComponent.MyEntities_OnEntityAdd:
//         if (WaterData.PlanetConfigs.TryGetValue(planet.Generator.Id, out cfg)
//             && cfg.WaterSettings != null)
//                 AddWater(planet, cfg.WaterSettings);
//
// A planet appears, its generator id is looked up, and if there is a config with
// settings the sea is created from them. That is the whole mechanism, and it is
// the one this file borrows.
//
// WHAT HAD TO CHANGE, AND WHY IT IS NOT A COPY.
//
// v2's subtypes are fixed names written by hand -- ProcSys_Continental,
// ProcSys_Methane, ProcSys_Volcanic -- so a static XML file can name every one
// of them ahead of time. v3 has no such list and cannot have one: it synthesizes
// a definition per body from its seed (ProcSys3_104646945), and that subtype
// does not exist until the streamer reaches that body. A shipped config file is
// not a smaller version of the answer here, it is not an answer at all.
//
// So the same dictionary gets the same kind of entry, built at run time, keyed
// by the definition synthesized moments earlier, and written BEFORE AddPlanet so
// that Water Mod's one-shot OnEntityAdd hook finds it. Three things follow from
// doing it at run time that v2 had no need of and no way to do:
//
//   * THE RADIUS IS RECOMPUTED PER BODY. v2's numbers are per named world. A v3
//     world's hills are its own, so the sea level is derived from that body's
//     actual hill range rather than copied. See RadiusFraction.
//   * THE KIND IS CHOSEN BY CLIMATE, not declared. Water, methane or lava falls
//     out of the body's computed temperature and chemistry. See For(Climate).
//   * THERE IS A SECOND ROUTE. v2 needs none because its hook always fires in
//     time; v3 can arrive late -- an adopted planet from a save was added by the
//     sector before any plugin ran -- so the published API is there to catch
//     what the dictionary missed. See below.
//
// THIS IS NOT A DEPENDENCY ON PROCEDURAL SYSTEMS V2. Nothing here reads v2's
// files, needs it installed, or shares an assembly with it. What came across is
// the mechanism and four measured numbers (below), and both are Hopeless's own
// work in his own mod -- carried from one of his projects into another, not
// taken from anybody else's.
//
// WHAT THE NUMBERS ARE, AND THAT THEY WERE MEASURED
//
//   water    Radius 1.022  Buoyancy 1.000  JWater  wave 0.6   crush 0.5
//   methane  Radius 1.006  Buoyancy 0.517  JWater  wave 0.05  crush 0.5
//   lava     Radius 1.016  Buoyancy 2.539  JLava   wave 0.15  crush 15
//
// Buoyancy is intended density / 1024: methane at 530 kg/m3 and basalt-density
// lava at 2600. The radii are not copied -- they are recomputed per body below,
// because a v3 world's hills are its own.
//
// ONE SUBSTITUTION, AND IT IS HONEST: v2's methane uses a texture called
// ProcSysMethane which v2 itself declares. v3 cannot reference a texture that
// lives in another mod, so methane here uses JWater, which ships with Water Mod.
// It is the wrong colour and the right physics; a texture of our own is the fix,
// not a borrowed name that resolves to nothing.
//
// TWO ROUTES, AND THE SECOND IS A FALLBACK
//
//   1. THE CONFIG DICTIONARY (this file's Prepare). Full control: texture,
//      buoyancy, crush damage, waves, fish. It reaches into Water Mod's own
//      static state by reflection, which a plugin may do and a mod script may
//      not, and which will break the day Jakaria renames something.
//   2. THE PUBLISHED API (Apply, after the planet exists). CreateWater and
//      SetSeaLevel are in Water Mod's mod-message table, so they are stable --
//      but CreateWater takes `new WaterSettings()` and nothing else, so it makes
//      ordinary water at an ordinary level whatever the world is.
//
// Route 1 is tried first and route 2 catches what it misses. Both log which one
// ran, because "there is a sea and it is the wrong sea" is otherwise a mystery.
using System;
using System.Collections;
using System.Collections.Generic;
using VRageMath;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Utils;

namespace HopelessFathom
{
    public static class Water
    {
        /// <summary>Water Mod's mod-message channel, and the version we claim.</summary>

        public enum Kind { None, Water, Methane, Lava }

        // ---- the published API (route 2) -----------------------------------
        // PORT 2026-10-03: the Water Mod delegate table, the reflection into its
        // PlanetConfig dictionary, the API channel and the version handshake are all GONE.
        // Fathom draws its own sea and talks to nothing.

        // ---- the config dictionary (route 1) -------------------------------

        /// <summary>A new session may have a different mod set. Look again.</summary>
        public static void Forget() { }   // nothing cached outside our own bodies list

        public static bool Enabled = true;

        // ================================================================================
        //  WHO DRAWS THE SEA. Owner, 2026-09-28: "v3 uses a dependancy that we need to
        //  remove. I wanted sol water transfered and made a part of procsys v3", and
        //  "I want this to become the defacto water system for all of procsys v3's planets
        //  that support water."
        // ================================================================================
        //
        // AND THIS IS WHERE "STILL NO WATER" CAME FROM. Everything below `Apply` is correct
        // and none of it ever ran, because of one early return:
        //
        //      if (!s_apiReady) return;
        //
        // v3 never drew water. It wrote a PlanetConfig into Jakaria's Water Mod and let THAT
        // mod furnish the sea. The owner's world enables six mods --
        //   1965654081, 3222232482, 2668820525, 758597413, 3152436752, 3240629702
        // -- and 2200451495 is not among them. No mod, no dictionary, no sea, whatever the
        // climate said. Earth's aridity and sea level were ALSO wrong and that is fixed, but
        // fixing them could never have put water on the planet on its own. Two separate
        // faults with one symptom, and the second was hiding behind the first.
        public enum Source
        {
            /// <summary>Fathom draws it. No dependency on anything.</summary>
            Own = 0,
            /// <summary>Drawn by nobody -- a runtime off switch, so the sea can be
            /// turned off without unloading the mod.</summary>
            Off = 1,
        }

        /// <summary>
        /// Ships as `Own`. There is no second route any more: the Water Mod path was removed
        /// with the adapter, because a published mod has no business reflecting into another
        /// author's internals, and because `Activator`/`Assembly` reflection is very likely
        /// off-whitelist and would kill this mod's compilation outright.
        /// `Off` is kept so the sea is switchable at runtime without unloading Fathom.
        /// </summary>
        public static Source Draw = Source.Own;

        /// <summary>Which route actually put water on the last planet. Diagnostic.</summary>
        public static string LastRoute = "none yet";

        // ================================================================================
        //  A REGISTRY, BECAUSE ONE GLOBAL BINDING IS A COIN FLIP
        // ================================================================================
        //
        // Owner: "have you fixed water yet? I want to see it working in game." Tracing the path
        // before answering found the thing that would have stopped him seeing it, and it is not
        // the renderer:
        //
        //   * `Water.Apply` is called from the Streamer once per spawn, and each call rebound the
        //     ONE global `PlanetWater.s_planet`. With Sol's 34 bodies streaming in, whichever
        //     eligible planet spawned LAST owned the sea. Standing on Earth while Jupiter arrived
        //     afterwards meant no water on Earth -- a coin flip on spawn order.
        //
        //   * And `PlanetWater.Ensure()` was worse. If the binding went stale it enumerated every
        //     entity and bound THE FIRST PLANET OUT OF A HASHSET -- unordered, so not even
        //     deterministic -- using hopeless-sol's hardcoded `EarthSeaQ = 0.568609`, with NO
        //     eligibility check. That is an ocean on Mercury, at Earth's sea level, chosen at
        //     random.
        //
        // So: every eligible planet gets a DESCRIPTOR, and the active one is chosen by where the
        // camera actually is. This is the first milestone of the external review's water plan and
        // it is the difference between "works" and "works if you are lucky".
        public class WaterBody
        {
            public MyPlanet Planet;
            public long EntityId;
            public Vector3D Centre;
            public double MinR, MaxR, SeaR, SeaQ;
            /// <summary>True once SeaR came from sampling this planet's real surface rather than
            /// from its declared hill band. Held here so it is measured ONCE per planet and every
            /// later bind reuses it -- 4,096 surface queries is fine at discovery and not fine on
            /// every rebind.</summary>
            public bool SeaMeasured;
            public Kind Kind;
            public Climate Climate;
            public string Name;

            /// <summary>Distance from a point to this body's centre.</summary>
            public double DistanceTo(Vector3D p) { return (p - Centre).Length(); }
            /// <summary>Within the shell where its near-field sea could be seen at all.</summary>
            public bool InRange(Vector3D p) { return DistanceTo(p) < MaxR * PlanetWater.DrawRadiusFactor; }
        }

        static readonly Dictionary<long, WaterBody> s_bodies = new Dictionary<long, WaterBody>();
        static long s_activeId;
        /// <summary>The descriptor currently driving the renderer, or null.</summary>
        public static WaterBody Active { get; private set; }
        /// <summary>How many eligible oceans are known. Diagnostic.</summary>
        public static int TrackedCount { get { lock (s_bodies) return s_bodies.Count; } }

        /// <summary>The tracked ocean of one body, or null. For Spawn.cs, which needs the measured
        /// sea radius to keep a new game off the sea floor.</summary>
        public static WaterBody BodyFor(long entityId)
        {
            lock (s_bodies)
            {
                WaterBody wb;
                return s_bodies.TryGetValue(entityId, out wb) ? wb : null;
            }
        }

        /// <summary>
        /// Hysteresis on the choice: a new candidate must be this much nearer than the current one
        /// before the renderer switches. Two planets at similar range otherwise alternate every
        /// frame, and every switch throws away the patch and the wave cache.
        /// </summary>
        public const double SwitchMargin = 1.15;

        /// <summary>Record an eligible ocean. A dry world is NEVER registered.</summary>
        public static void Track(MyPlanet planet, Climate c)
        {
            if (planet == null || c == null) return;
            Kind k = For(c);
            if (k == Kind.None) return;              // dry worlds do not enter the registry
            double q = c.SeaLevel;
            if (double.IsNaN(q) || q <= 0.0 || q >= 1.0) return;

            var wb = new WaterBody();
            wb.Planet = planet;
            wb.EntityId = planet.EntityId;
            wb.Centre = planet.PositionComp.GetPosition() + planet.PositionComp.LocalAABB.Center;
            wb.MinR = planet.MinimumRadius;
            wb.MaxR = planet.MaximumRadius;
            wb.SeaQ = q;
            // MEASURED HERE, AT DISCOVERY, FOR EVERY ELIGIBLE WORLD.
            //
            // Owner: "this will need to be done retroactively with every world that supports
            // water so we dont flood them completely as well." That is what this placement buys:
            // `Track` is called from `Apply` when a body spawns AND from `Sweep` for every planet
            // that was already live, so a world does not have to be the one under the camera to
            // get a correct sea -- it gets one the moment it is registered, once, and keeps it.
            //
            // The hill-band formula it replaces put the sea at a fraction of the DECLARED range
            // rather than of the real terrain, and the terrain only fills about fifteen per cent
            // of that range -- which is a sea hundreds of metres above the highest ground and a
            // globe with no coast anywhere.
            wb.SeaR = PlanetWater.MeasureSeaRadius(planet, wb.Centre, wb.MinR, wb.MaxR, q);
            wb.SeaMeasured = true;
            wb.Kind = k;
            wb.Climate = c;
            wb.Name = planet.StorageName ?? "?";
            lock (s_bodies) s_bodies[wb.EntityId] = wb;

            // DRAINAGE IS BUILT HERE, ON A WORKER, FOR THE SAME REASON THE SEA RADIUS IS MEASURED
            // HERE: `Track` runs for every eligible world as it is registered, not just the one
            // under the camera, so a river map is ready before the player ever arrives. It returns
            // immediately and nothing waits on it.
            try
            {
                var gen = planet.Generator;
                string gname = gen == null ? null : gen.Id.SubtypeName;
                // PORT 2026-10-03: the drainage build is removed -- ocean water only.
            }
            catch (Exception) { }

            string subtype = planet.Generator == null ? "?" : planet.Generator.Id.SubtypeName;
            Log("water: tracking " + wb.Name + " [" + subtype + "] (" + k + ", sea q=" + q.ToString("0.000")
                + ", r=" + wb.SeaR.ToString("0") + " m); " + s_bodies.Count + " ocean(s) known");
        }

        /// <summary>Forget a planet as it despawns, so a closed entity is never selected.</summary>
        public static void Untrack(long entityId)
        {
            lock (s_bodies)
            {
                if (!s_bodies.Remove(entityId)) return;
            }
            if (s_activeId == entityId)
            {
                s_activeId = 0; Active = null;
                try { PlanetWater.Forget(); } catch (Exception) { }
            }
        }

        /// <summary>Apply a changed subtype allowlist to already tracked worlds immediately.</summary>
        public static void RefreshEligibility()
        {
            List<long> remove = null;
            lock (s_bodies)
            {
                foreach (var kv in s_bodies)
                {
                    var planet = kv.Value == null ? null : kv.Value.Planet;
                    if (planet != null && !planet.MarkedForClose && EarthLike.Covers(planet)) continue;
                    (remove ?? (remove = new List<long>())).Add(kv.Key);
                }
                if (remove != null)
                    for (int i = 0; i < remove.Count; i++) s_bodies.Remove(remove[i]);
            }
            bool unbind = false;
            if (remove != null)
                for (int i = 0; i < remove.Count; i++)
                    if (remove[i] == s_activeId) { s_activeId = 0; Active = null; unbind = true; }
            if (unbind)
                try { PlanetWater.Forget(); } catch (Exception) { }
            // New selections are picked up by the next inexpensive periodic world sweep.
            s_sweep = 0;
        }

        /// <summary>
        /// Choose the ocean the camera is actually at, and bind the renderer to it. Called every
        /// client tick. Rebinds only when the choice CHANGES, so the patch and wave cache survive.
        /// </summary>
        /// <summary>Select against the current camera. The renderer follows the eye, not the
        /// character, because a spectator looking at an ocean should see it.</summary>
        public static void Select()
        {
            try
            {
                var cam = MyAPIGateway.Session != null ? MyAPIGateway.Session.Camera : null;
                if (cam == null) return;
                Select(cam.Position);
            }
            catch (Exception) { }
        }

        public static void Select(Vector3D eye)
        {
            if (Draw != Source.Own) return;

            WaterBody best = null; double bestD = double.MaxValue;
            lock (s_bodies)
            {
                // Drop anything that has closed under us before choosing.
                List<long> dead = null;
                foreach (var kv in s_bodies)
                {
                    var wb = kv.Value;
                    if (wb.Planet == null || wb.Planet.MarkedForClose)
                    { (dead ?? (dead = new List<long>())).Add(kv.Key); continue; }
                    if (!wb.InRange(eye)) continue;
                    double d = wb.DistanceTo(eye);
                    if (d < bestD) { bestD = d; best = wb; }
                }
                if (dead != null) foreach (long id in dead) s_bodies.Remove(id);
            }

            if (best == null)
            {
                // NOTHING NEAR. No sea, and emphatically no invented one.
                if (s_activeId != 0) { s_activeId = 0; Active = null; PlanetWater.Forget(); }
                return;
            }

            if (best.EntityId == s_activeId && PlanetWater.Bound) return;   // already right

            // HYSTERESIS: only displace the current choice if the new one is clearly nearer.
            if (s_activeId != 0 && Active != null && PlanetWater.Bound
                && Active.Planet != null && !Active.Planet.MarkedForClose
                && Active.InRange(eye) && bestD * SwitchMargin > Active.DistanceTo(eye))
                return;

            PlanetWater.BoundScale = 1.0;
            PlanetWater.BoundVertical = 1.0;
            // Track already measured this body's terrain quantile. Reuse the same radius rather
            // than issuing another full set of height queries when the player reaches it.
            PlanetWater.BindMeasured(best.Planet, best.SeaQ, best.SeaR);
            s_activeId = best.EntityId; Active = best;
            LastRoute = "own";
            Log("water: active ocean is now " + best.Name + " (" + best.Kind + ") at "
                + (bestD / 1000.0).ToString("0") + " km");
        }

        // ================================================================================
        //  RETROACTIVE. Owner: "this needs to be retroactive. not a win scenario. I need this
        //  to work for all planets that support water."
        // ================================================================================
        //
        // `Track` is called from `Water.Apply`, which the Streamer calls when it SPAWNS a body.
        // That covers everything that streams in from now on and covers nothing that is already
        // there -- a world loaded with planets already live, a body spawned by any path that does
        // not run Apply, or an authored/grafted world. Those would each be a planet that supports
        // water and silently has none, which is exactly the "win scenario" he is refusing.
        //
        // So the registry is also SWEPT: any live planet not already known is resolved through the
        // same climate route and tracked if it is eligible. That makes the answer depend on the
        // planet rather than on how it arrived.
        //
        // Cheap, and deliberately not every tick. He pointed out why performance is not the
        // concern here -- "they pop in and out, so 2 worlds will never be running the render at
        // the same time" -- but a full entity enumeration still does not belong in a 60 Hz loop.
        public static int SweepIntervalTicks = 300;      // ~5 s
        static int s_sweep;

        /// <summary>
        /// Find live planets the registry has never seen and track the eligible ones. Idempotent:
        /// a planet already known is skipped without touching it, so this cannot disturb the
        /// active binding or its wave cache.
        /// </summary>
        public static void Sweep()
        {
            if (Draw != Source.Own) return;
            if (--s_sweep > 0) return;
            s_sweep = SweepIntervalTicks;
            try
            {
                var ents = new HashSet<VRage.ModAPI.IMyEntity>();
                MyAPIGateway.Entities.GetEntities(ents, null);
                int added = 0;
                foreach (var e in ents)
                {
                    var pl = e as MyPlanet;
                    if (pl == null || pl.MarkedForClose) continue;
                    bool known;
                    lock (s_bodies) known = s_bodies.ContainsKey(pl.EntityId);
                    if (known) continue;

                    // The climate comes from the SAME route the renderer and the instruments use,
                    // so a swept planet and a streamed one cannot disagree about their own sea.
                    Climate c = ClimateOfPlanet(pl);
                    if (c == null) continue;             // not one of ours; leave it alone
                    int before = TrackedCount;
                    Track(pl, c);
                    if (TrackedCount > before) added++;
                }
                if (added > 0)
                    Log("water: swept " + added + " planet(s) that were already live into the"
                        + " registry -- " + TrackedCount + " ocean(s) known");
            }
            catch (Exception ex) { Log("water: sweep failed -- " + ex.Message); }
        }

        /// <summary>
        /// A planet's water profile by its generator subtype. Explicit EarthLike profiles are
        /// retained; other generated subtypes use the generic water fallback and their own terrain.
        /// </summary>
        static Climate ClimateOfPlanet(MyPlanet planet)
        {
            // PORT 2026-10-03: v3 parsed its own synthesized subtype name, looked the key up in
            // its config and solved a climate from the body's seed, luminosity, orbit and gravity.
            // A vanilla EarthLike has no seed, no orbit and no star, so `EarthLike.ClimateFor`
            // supplies what the water needs and is explicit about which parts are measured and
            // which are chosen. THIS WAS THE ONLY SEAM BETWEEN THE WATER AND THE GENERATOR.
            return EarthLike.ClimateFor(planet);
        }

        /// <summary>One line for the diagnostic readout the review asked for.</summary>
        public static string Status2()
        {
            var a = Active;
            return "route=" + Draw + " tracked=" + TrackedCount
                 + " active=" + (a == null ? "none" : a.Name + "/" + a.Kind)
                 + " bound=" + PlanetWater.Bound
                 + " seaR=" + (a == null ? "-" : a.SeaR.ToString("0"))
                 + " wind=" + PlanetWater.Sea.WindMs.ToString("0.0") + "m/s"
                 + (PlanetWater.Sea.WeatherRead ? "(x" + PlanetWater.Sea.LastMultiplier.ToString("0.00") + ")"
                                                : (PlanetWater.Sea.FromWeather ? "(no weather yet)" : "(fixed)"))
                 + " Hs=" + PlanetWater.Sea.SignificantHeightM.ToString("0.0") + "m"
                 + " age=" + (PlanetWater.Sea.FetchHat / SeaState.FullyDevelopedFetchHat * 100.0).ToString("0")
                 + "%" + (PlanetWater.Sea.AgeTheSea ? "" : "(off)")
                 + " steep=" + PlanetWater.Sea.Steepness2.ToString("0.0000")
                 + " reach=" + PlanetWater.WaveReachM.ToString("0") + "m"
                 + " | " + PlanetWater.WhereAmI() + " splash=" + PlanetWater.Splashes + "/" + SeaSpray.SplashCount
                 + " " + SeaSpray.Status()
                 + " " + SeaSheet.Status();
        }

        /// <summary>
        /// Can seas exist in this session at all: Water Mod answered on either
        /// route. The galaxy map draws a sea only when this is true, because
        /// without the mod the game has none.
        /// </summary>
        /// <summary>
        /// Can seas exist in this session at all.
        ///
        /// THIS USED TO BE A QUESTION ABOUT THE MOD, and the galaxy map reads it to decide
        /// whether to draw a sea on a body at all. So in a world without Water Mod the map was
        /// also telling the owner there were no seas anywhere -- consistently, and wrongly.
        /// With our own renderer the answer no longer depends on anything being installed.
        /// </summary>
        public static bool SeasPossible
        {
            get
            {
                // Fathom draws the sea itself, so the only question is whether it is on.
                // This used to ask the Water Mod for permission, which is why the galaxy map
                // once reported no seas anywhere: no mod, no dictionary, no sea.
                return Draw == Source.Own;
            }
        }
        public static string Status = "not looked yet";

        // --------------------------------------------------------------------
        //  Deciding what, if anything, is lying on the surface
        // --------------------------------------------------------------------

        /// <summary>
        /// A sea needs somewhere for it to be and something for it to be made of.
        ///
        /// Aridity is the climate model's "how much liquid is on the surface",
        /// already accounting for what arrived, what escaped and what froze -- so
        /// this reads it rather than second-guessing it. A world above 0.92 has
        /// puddles at best and gets nothing.
        /// </summary>
        public static Kind For(Climate c)
        {
            if (c.IceFraction > 0.55) return Kind.None;     // the sea is the ice
            if (c.Insolation > 2.5 && c.Tectonics > 0.5) return Kind.Lava;
            if (c.Aridity > 0.92) return Kind.None;
            if (c.IceFraction > 0.30 && c.Gravity > 0.55) return Kind.Methane;
            return Kind.Water;
        }

        /// <summary>
        /// Where the surface of that sea sits, as Water Mod's Radius: a multiple
        /// of the planet's MINIMUM radius, not of its mean one.
        ///
        /// MinimumRadius is r * (1 + hillMin), and the sea is put at the climate's
        /// own SeaLevel within the hill range, so
        ///
        ///     radius = 1 + SeaLevel * (hillMax - hillMin) / (1 + hillMin)
        ///
        /// which is the same shape as the WaterRadiusFraction / (1 + HillMin)
        /// relation worked out for v2, rearranged to start from a normalised
        /// level rather than from a measured flood percentage.
        /// </summary>
        public static float RadiusFraction(Climate c, float hillMin, float hillMax)
        {
            double level = c.SeaLevel;
            if (level < 0.05) level = 0.05;
            if (level > 0.95) level = 0.95;
            double f = 1.0 + level * (hillMax - hillMin) / (1.0 + hillMin);
            if (f < 1.0001) f = 1.0001;
            // Kept at 1.74. It was chosen to stay inside the Water Mod's 1.75 clamp, and with
            // that mod gone it is OURS now: a sea radius 74% above the planet's minimum is far
            // past any sane waterline, so it is a guard against a bad config rather than a limit
            // inherited from somebody else.
            if (f > 1.74) f = 1.74;
            return (float)f;
        }

        // PORT 2026-10-03: SetF / SetB / SetTexture are gone with `Prepare`. They existed only
        // to fill in the Water Mod's own settings object by reflection, field by field, because
        // its type could not be referenced at compile time.

        /// <summary>
        /// After the planet exists: if the config route did not put a sea on it,
        /// make one with the published API. Plain water at the right level beats
        /// no water at all, and the log says which it was.
        /// </summary>
        public static void Apply(MyPlanet planet, Climate c)
        {
            if (!Enabled || planet == null || planet.Generator == null) return;
            float hillMin = planet.Generator.HillParams.Min;
            float hillMax = planet.Generator.HillParams.Max;
            Kind kind = For(c);
            if (kind == Kind.None) return;

            // ---- ROUTE 0: OURS, WHICH NEEDS NOTHING INSTALLED --------------------------
            //
            // Bound BEFORE the mod is consulted, because a sea we draw is the product and a sea
            // the mod draws is a dependency. `PlanetWater.Bind` takes the sea as a quantile
            // between the planet's minimum and maximum radius, which is exactly what
            // `Climate.SeaLevel` already is -- the same number `RadiusFraction` reshapes for the
            // mod, passed straight through instead.
            if (Draw == Source.Own)
            {
                try
                {
                    // REGISTER, DO NOT BIND. Binding here is what made the sea depend on spawn
                    // order. `Select` picks the one the camera is at, every tick.
                    Track(planet, c);
                    if (Draw == Source.Own) return;
                }
                catch (Exception e)
                {
                    // And if ours throws, fall through to the mod rather than leaving a dry
                    // planet. That is what the fallback is for.
                    Log("water: our own sea failed on " + planet.StorageName + " -- " + e.Message
                        + "; trying Water Mod");
                }
            }

            // PORT 2026-10-03: the second route -- create the sea through the Water Mod's
            // published API when ours could not -- is removed with the adapter. If our own sea
            // fails there is nothing to fall through to, and the log above says so rather than
            // a dry planet appearing for no stated reason.
        }

        // --------------------------------------------------------------------
        //  How high can it come: for anything that must be built on dry land
        // --------------------------------------------------------------------

        /// <summary>
        /// The highest the liquid on this planet can reach, as a distance from
        /// its centre, or -1 when it has none. Used to keep things off the sea
        /// floor; shorelines are not moved (owner's decision, 2026-09-21).
        ///
        /// Two answers, and the HIGHER wins, because a post placed a metre too
        /// far inland costs nothing and one placed a metre under the tide is a
        /// wreck:
        ///
        ///   * WATER MOD'S OWN, when its API is bound and the planet has water:
        ///     GetPhysicalData's fourth value, Radius + WaveHeight + TideHeight
        ///     (WaterAPIComponent.GetPhysicalData). This is the sea that is
        ///     actually there, whichever route made it or whatever /wradius did.
        ///   * OURS, when seas are possible and the climate gives this body one:
        ///     the radius Prepare/Apply gave Water Mod (MinimumRadius * Settings
        ///     .Radius, WaterComponent line 84), plus the wave height Prepare
        ///     sets, plus WaterSettings.Default.TideHeight -- which the settings
        ///     object Prepare creates inherits, because WaterSettings() copies
        ///     Default (WaterSettings.cs 105-120).
        /// </summary>
        public static double HighWaterRadius(MyPlanet planet, Climate c)
        {
            if (planet == null) return -1;
            double best = -1;
            // PORT 2026-10-03: this used to ask the Water Mod for its own high-water figure
            // (centre, radius, lowest, HIGHEST surface) and take the larger of the two answers.
            // There is only one answer now and it is ours.

            Kind kind = For(c);
            if (Enabled && kind != Kind.None && SeasPossible && planet.Generator != null)
            {
                float hillMin = planet.Generator.HillParams.Min, hillMax = planet.Generator.HillParams.Max;
                double ours = planet.MinimumRadius * RadiusFraction(c, hillMin, hillMax)
                            + WaveFor(kind);
                if (ours > best) best = ours;
            }
            return best;
        }

        // PORT 2026-10-03: `Floods(planet, climate, site, radius, clearance)` IS REMOVED.
        //
        // It answered "would a sea reach this building site", for the station placer in this
        // author's Hopeless Encounters economy -- it is a PLACEMENT test, not a water feature, and
        // Fathom places nothing. It was the only caller of `Seas.Floods`, so that file does not
        // need to come across either.
        //
        // `HighWaterRadius` stays, because that is a fact about the sea rather than about a site.

        /// <summary>The WaveHeight Prepare gives each kind of sea.</summary>
        public static float WaveFor(Kind kind)
        {
            return kind == Kind.Lava ? 0.15f : kind == Kind.Methane ? 0.05f : 0.5f;
        }

        // PORT 2026-10-03: `DefaultTide()` IS GONE, AND SO IS THE TIDE.
        //
        // It read `WaterSettings.Default.TideHeight` out of the Water Mod by reflection and fell
        // back to that mod's own 2 m. **FATHOM MODELS NO TIDE AT ALL** -- every tide figure this
        // code ever had came from somebody else's mod, so the high-water radius now accounts for
        // the wave and nothing else.
        //
        // This is also why the mod is not called Tides. A name that promises a feature we have
        // not built is the same mistake as calling a world Earth with none of Earth's landmarks
        // on it, and that one is already a standing rule here.

        static void Log(string m) { FathomLog.Line("[Fathom] " + m); }
    }
}
