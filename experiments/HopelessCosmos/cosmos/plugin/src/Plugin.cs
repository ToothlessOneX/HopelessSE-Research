// HopelessCosmos - Pulsar plugin. A solar system of physical bodies (the Sun first). v0.1.0: the Sun as one physical place and a REAL
// day, tilt and year on every planet: the sun's direction is worked out for where the camera is (Sky.cs), and replaces the game's
// one rotating sun direction every frame. Design and numbers: vault Inbox/hopeless-cosmos-2026-11-07.md; Bodies.cs.
// v0.3.0 (2026-11-07): A GENERATED PLANET IN THE GAME. /cosmos spawn [seed] makes a 120 km planet from the Cosmos generator (plates, climate,
// eroded land, rivers, lakes, Biosphere ground) as a real game planet; Hopeless Waters gets its water over the manifest bridge (src/World).
// v0.3.1 (2026-11-07): PLANNED CAVES in generation (overlord: caves come from planet generation; Caverns is not used on these planets): ~390
// systems from hillside mouths on dry land, measured offline: every mouth open in the game's own voxels.
// v0.3.2 (2026-11-07): CAVES BY THEIR FORMING PROCESS (CosmosCaves.cs): karst branchwork in carbonate country (15.2 % of land) draining to
// springs at rivers and coasts, water table, sink shafts, vadose canyons, beds, rubble, dripstone; lava tubes on volcanic islands; sea caves.
// v0.2.0 (2026-11-07): THE SUN'S LOOK. Hopeless Sun 0.2.0 (overlord 2026-11-07: "that wasnt a physical body so that plugin wont be worth
// much") is folded in (src/Sun/): its disc (NASA SDO photograph, limb darkening, the Sun's colour), the air on the sun at sunset,
// eclipses by any body, the corona and the eye's glare -- now at the PHYSICAL sun's size seen from where you are (asin(radius /
// distance), Cosmos.Apply sets SunPhysics.AngularRadius), in the direction the sky gives. Its chat command /sun stays.
using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Planet;
using Sandbox.Game.SessionComponents;
using Sandbox.Game.World;
using VRage.Plugins;
using VRageMath;

namespace HopelessCosmos
{
#if PACKAGE
    public class Plugin   // 2026-11-08 the package's one entry (Package.cs) runs this
#else
    public class Plugin : IPlugin
#endif
    {
        public const string Version = "0.5.10";   // 0.5.10: THE GROUND BEFORE YOU GET THERE -- the path prefetch (the sector bodies and their collision cells on a fast body's path 2 s ahead, through the game's own job; ClipSim: on-the-spot builds at 1000 m/s 23435 -> 12), the shared ground lattice (a physics cell read 1.5 -> 0.44 ms), the ground function 23 % cheaper (same voxels)   // 0.5.9: the fine collision mesh ON by default; terrain tiles v14 (rebuilt once: the plan sampled seamlessly across the cube faces)   // 0.5.8: THE GROUND THE GAME DRAWS -- no material on air samples (the game's ConsiderContent: its mesher drew our air's Stone at ~70 % of the near ground), layer depth in voxels of the LOD read (the game's unit: the far ground kept its surface material); the CCD guard 9x cheaper; the SDF bricks flooded on the GPU (self-checked); the fine collision mesh near bodies (off until the drawn ground has it)   // 0.5.7: THE CCD GUARD -- every moving body near our planets checked against our ground function (generator, caves, edit log, SDF bricks) in the planet's own metres: fast bodies only, kept contacts, coherence, sub-steps, exact time of impact; the game's TOI optimizer undone before an impact; a body that still tunnels is put back (material friction / restitution) and logged   // 0.5.6: VOXELS SAMPLED WHERE THE GAME PUTS THEM (voxel x at x * lodSize, not (x + 0.5)): the drawn ground stood half a voxel off our function (0.40 m median, 0.96 m max at 1 m; 4 m an axis at LOD 3) -- Hydro's bed and the Lab disagreed with it; the whole planet's coarse bounds built in the background   // 0.5.5: the EDIT LOG -- every drill, ship drill, voxel hand, explosion and crater cut on our planets kept as its exact shape, in order, saved with the world (the cm ground, step 1); the physics probe counts the game's blocking shape asks   // 0.5.4: reads faster and the ground solid sooner -- the ground bounds built ahead of moving entities on a background thread with a lock per block (a lod-0 read 33 -> 12 ms in Bench, same voxels), the brick distance bound, the physics shape probe (late collision shapes)   // 0.5.3: CAVES (Overlord: short, no rooms): passage size by wall retreat x time (Palmer 1991; rate from soil CO2, Brook 1983), so a few systems in warm wet karst grow huge; RIVER CAVES where a river from other rock sinks into the karst; ROOMS (breakdown chambers sized from the largest measured: Miao Room, Sarawak, Majlis al Jinn) with flat bedded roofs and slab floors; springs open at the valley side; room GPS in the log   // 0.5.2: ORE (there was none): Keen's EarthLike deposits laid out by geology on our terrain per seed (CosmosOre, cached in ore/), Keen's depth bands 3-120 m, deep veins under each deposit to the deepest real mine of its ore (gold 4 km); materials read to 121 m   // 0.5.1: glaciers, coasts (exposure-limited cut, cliff limit), dunes (aridity), all ON   // 0.5.0: every process ON in game -- the fine terrain step (uplift, incision, creep, landslides, debris flows), deposition, and the NEW sea floor (marine diffusion of river sediment); first load of a seed builds 1514 tiles (Lab: 898 s on 2 cores), cached after   // 0.4.9: GROUND PROBE (the entity centre vs storage vs our reader; the 27 cells round the camera read through the game storage)   // 0.4.8: the voxel at the planet's centre (IndexOutOfRange in the mesher and voxel ice); every material numbered when the planet is made (33 of 63 were drawn as Stone)   // 0.4.7: read cache, continuous river lift (no LOD jumps)   // 0.4.6: auto spawn of the generated planet (CosmosWorld.AutoSpawn)
        internal static string Folder, LogPath;
        static readonly object LogLock = new object();

        public void Init(object gameInstance)
        {
            Folder = Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers"), "HopelessCosmos");
            Directory.CreateDirectory(Folder);
            LogPath = Path.Combine(Folder, "HopelessCosmos.log");
            try { File.WriteAllText(LogPath, ""); } catch { }
            Log("HopelessCosmos v" + Version + " by David Mulkey (Hopeless Engineering). Folder: " + Folder);
            try {
#if PACKAGE
                Package.PatchOwn(new Harmony("HopelessEngineering.HopelessCosmos"), "HopelessCosmos");
#else
                new Harmony("HopelessEngineering.HopelessCosmos").PatchAll(typeof(Plugin).Assembly);
#endif
                 Log("patched: MySectorWeatherComponent.UpdateBeforeSimulation and UpdateSunProperties (postfix: our sun direction after the game's)"); }
            catch (Exception e) { Log("PATCH FAILED: " + e); }
            try { _sunHarmony = new Harmony(Brand.HarmonyId); SunGame.TryInit(_sunHarmony); } catch (Exception e) { Log("sun look init FAILED: " + e); }
            try { CosmosWorld.Patch(new Harmony("HopelessEngineering.HopelessCosmos.World")); } catch (Exception e) { Log("cosmos world init FAILED: " + e); }
            try { PhysicsProbe.Patch(new Harmony("HopelessEngineering.HopelessCosmos.PhysicsProbe")); } catch (Exception e) { Log("physics probe init FAILED: " + e); }
            try { EditLog.Patch(new Harmony("HopelessEngineering.HopelessCosmos.EditLog")); } catch (Exception e) { Log("edit log init FAILED: " + e); }
            try { CollisionDetail.Patch(new Harmony("HopelessEngineering.HopelessCosmos.CollisionDetail")); } catch (Exception e) { Log("collision detail init FAILED: " + e); }
            GroundBricks.GpuFloodFn = GpuFlood.Flood; GroundBricks.GpuNeedCheck = () => GpuFlood.NeedCheck; GroundBricks.GpuCheck = GpuFlood.Check;   // the bricks' jump flooding on the GPU (self-checked)
        }

        Harmony _sunHarmony; bool _chatHooked; int _renderTries;

        public void Update()
        {
            try { Cosmos.Tick(); } catch (Exception e) { Cosmos.Fault("tick", e); }
            try { CosmosWorld.Update(); } catch (Exception e) { Cosmos.Fault("world", e); }
            SunGame.UpdateRock(); if (CosmosWorld.MainThread < 0) CosmosWorld.MainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            try
            {
                // the renderer's types are there once the game has started its renderer: tried each second until they are (Hopeless Sun's rule)
                if (_sunHarmony != null && !SunRender.Hooked && SunRender.Fault == null && _renderTries < 120 && (_renderTries++ % 60) == 0) SunRender.TryInit(_sunHarmony);
                if (!_chatHooked && Sandbox.ModAPI.MyAPIGateway.Utilities != null) { Sandbox.ModAPI.MyAPIGateway.Utilities.MessageEntered += OnMessage; _chatHooked = true; }
            }
            catch (Exception e) { Cosmos.Fault("sun look", e); }
        }

        public void Dispose()
        {
            try { if (_chatHooked && Sandbox.ModAPI.MyAPIGateway.Utilities != null) Sandbox.ModAPI.MyAPIGateway.Utilities.MessageEntered -= OnMessage; } catch { }
        }

        static void Say(string s) { try { Sandbox.ModAPI.MyAPIGateway.Utilities.ShowMessage("Cosmos", s); } catch { } Log("chat: " + s); }

        /// <summary>/cosmos: the sky here. /sun: the sun's look (Hopeless Sun's commands: off, on, glare n, help).</summary>
        static void OnMessage(string text, ref bool sendToOthers)
        {
            if (text == null) return;
            var t = text.Trim();
            if (t.Equals("/cosmos", StringComparison.OrdinalIgnoreCase)) { sendToOthers = false; Say(Cosmos.StatusLine()); return; }
            if (t.StartsWith("/cosmos ", StringComparison.OrdinalIgnoreCase))
            {
                sendToOthers = false; var w = t.Substring(8).Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                string c0 = w.Length > 0 ? w[0].ToLowerInvariant() : ""; int seed;
                if (c0 == "spawn") { if (w.Length < 2 || !int.TryParse(w[1], out seed)) seed = 1; Say(CosmosWorld.Spawn(seed)); }
                else if (c0 == "world") Say(CosmosWorld.Status() + "; " + CcdGuard.Status() + "; " + CollisionDetail.Status() + "; " + GpuFlood.Status());
                else if (c0 == "go") Say(CosmosWorld.Go());
                else if (c0 == "cave") { int n = 1; string kd = "sink"; for (int i = 1; i < w.Length; i++) { int v; if (int.TryParse(w[i], out v)) n = Math.Max(1, v); else kd = w[i]; } Say(CosmosWorld.Cave(kd, n)); }
                else if (c0 == "patches") Say(string.Join("; ", CosmosWorld.PatchNotes));
                else if (c0 == "detail") { if (w.Length > 1) CollisionDetail.ON = w[1].ToLowerInvariant() == "on"; Say(CollisionDetail.Status()); }
                else if (c0 == "guard") { if (w.Length > 1) CcdGuard.ON = w[1].ToLowerInvariant() != "off"; Say(CcdGuard.Status()); }
                else Say("/cosmos: the sky here; /cosmos spawn [seed]: a generated test planet (120 km, 600 km out on -X); /cosmos go: 300 m over its dry land; /cosmos cave [sink|spring|lava|sea] [n]: 15 m over the nth nearest cave mouth; /cosmos world: the generator's status; /cosmos guard [on|off]: the CCD guard; /cosmos detail [on|off]: the fine collision mesh near bodies (on); /cosmos patches");
                return;
            }
            if (!t.StartsWith(Brand.Command, StringComparison.OrdinalIgnoreCase)) return;
            if (t.Length > Brand.Command.Length && t[Brand.Command.Length] != ' ') return;
            sendToOthers = false;
            var a = t.Substring(Brand.Command.Length).Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string cmd = a.Length > 0 ? a[0].ToLowerInvariant() : "";
            switch (cmd)
            {
                case "off": SunGame.Off = true; Say("the game's own sun disc (diagnosis; " + Brand.Command + " on to come back)"); break;
                case "on": SunGame.Off = false; Say("the sun's look on"); break;
                case "glare":
                    float g;
                    if (a.Length > 1 && float.TryParse(a[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out g) && g >= 0 && g < 1e7) SunGame.GlareLuminance = g;
                    Say("glare computed from a radiance of " + SunGame.GlareLuminance.ToString("0") + " (default 50000)"); break;
                case "help": Say(Brand.Command + ": status; " + Brand.Command + " glare <n>; " + Brand.Command + " off / on: the game's own disc, to compare; /cosmos: the sky here"); break;
                default: Say("Hopeless Cosmos v" + Version + ": " + SunGame.Status() + "; " + SunRender.Status()); break;
            }
        }

        internal static void Log(string s)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + s;
            lock (LogLock) { try { File.AppendAllText(LogPath, line + Environment.NewLine); } catch { } }
            try { VRage.Utils.MyLog.Default.WriteLineAndConsole("[HopelessCosmos] " + s); } catch { }
        }
    }

    /// <summary>The live system: the sky, rebuilt from the world's planets; applied to the game's sun.</summary>
    static class Cosmos
    {
        internal static Sky Sky;
        static int _tick, _faults; static MySession _session;
        static Vector3D _baseSunDir;
        internal static Sky.Answer Last; internal static bool Applied;
        internal static long Applies;

        internal static void Fault(string where, Exception e) { if (_faults++ < 20) Plugin.Log("FAULT " + where + ": " + e); }

        /// <summary>Game thread, once a frame (IPlugin.Update): (re)build the sky when a world loads, and every 10 s for new planets.</summary>
        internal static void Tick()
        {
            var s = MySession.Static;
            if (s == null || !s.Ready) { if (_session != null) { _session = null; Sky = null; } return; }
            _tick++;
            if (_session != s) { _session = s; _baseSunDir = MySector.SunProperties.BaseSunDirectionNormalized; Build("world loaded"); return; }
            if (_tick % 600 == 0) Build(null);
            if (_tick % 3600 == 0) { Status(); PhysicsProbe.Report(); EditLog.Report(); CcdGuard.Report(); }
        }

        static void Build(string why)
        {
            var planets = new List<MyPlanet>(MyPlanets.GetPlanets());
            var bodies = new List<SkyBody>(); SkyBody earthLike = null; var notes = new List<string>();
            foreach (var p in planets)
            {
                if (p == null || p.Closed || p.Generator == null) continue;
                string gen = p.Generator.Id.SubtypeName, src; var prof = Bodies.For(gen, out src);
                double limit = 0;
                try { var g = p.Components.Get<MyGravityProviderComponent>(); if (g != null) limit = g.GravityLimit; } catch { }
                if (!(limit > 0)) limit = p.MaximumRadius * 2;
                var m = p.WorldMatrix; m.Translation = Vector3D.Zero;
                var b = new SkyBody
                {
                    Name = p.StorageName ?? gen, Centre = p.PositionComp.GetPosition(), World = m, Radius = p.AverageRadius, GravityLimit = limit,
                    DaySeconds = Bodies.DaySeconds(prof.DayHours), YearSeconds = Bodies.YearSeconds(prof.YearDays), TiltDeg = prof.TiltDeg, Retrograde = prof.Retrograde,
                    Phase = PhaseSalt.Of(p.StorageName ?? gen), Source = src,
                };
                bodies.Add(b);
                if (earthLike == null && string.Equals(gen, "EarthLike", StringComparison.OrdinalIgnoreCase)) earthLike = b;
                notes.Add(gen + " (" + b.Name + "): day " + (b.DaySeconds / 3600).ToString("0.###") + " h, year " + (b.YearSeconds / 86400).ToString("0.##") + " real days, tilt " + b.TiltDeg
                    + " deg, gravity to " + (limit / 1000).ToString("0.0") + " km [" + src + "]");
            }
            var reference = earthLike ?? (bodies.Count > 0 ? bodies[0] : null);
            var dir = _baseSunDir.LengthSquared() > 0.5 ? Vector3D.Normalize(_baseSunDir) : Vector3D.Forward;
            var sky = new Sky
            {
                Bodies = bodies.ToArray(), SunRadius = Bodies.SunDiameter / 2, RefDistance = Bodies.EarthLikeOrbit,
                // the sun sits 20,000 km from the Earth-like planet, in the game's own sun direction for this world (Sandbox.sbc)
                SunPos = (reference != null ? reference.Centre : Vector3D.Zero) + dir * Bodies.EarthLikeOrbit,
            };
            bool changed = Sky == null || Sky.Bodies.Length != sky.Bodies.Length;
            Sky = sky;
            if (why != null || changed)
            {
                Plugin.Log("sky built (" + (why ?? "planets changed") + "): " + bodies.Count + " bodies; the sun at " + Km(sky.SunPos) + " km, 1,000 km across, 20,000 km from "
                    + (reference != null ? reference.Name : "(no planet)") + " in the world's own sun direction " + dir.ToString("0.###"));
                foreach (var n in notes) Plugin.Log("  " + n);
            }
        }

        /// <summary>The game just set its sun: put ours in its place (Harmony postfix).</summary>
        internal static void Apply()
        {
            var sky = Sky; var s = MySession.Static; var cam = MySector.MainCamera;
            if (sky == null || s == null || cam == null) return;
            double t = s.ElapsedGameTime.TotalSeconds;
            var a = sky.At(cam.Position, t);
            MySector.SunProperties.SunDirectionNormalized = (Vector3)a.ToSun;
            SunPhysics.AngularRadius = MathHelper.ToRadians(a.DiscDeg / 2);        // the sun's look draws the physical sun's real size from here
            // the disc: inner edge at the real half angle; the game's own soft edge is 1.25 x wider (0.9992 / 0.99875 in Environment.sbc)
            double half = MathHelper.ToRadians(a.DiscDeg / 2);
            MySector.SunProperties.EnvironmentLight.SunDiscInnerDot = (float)Math.Cos(half);
            MySector.SunProperties.EnvironmentLight.SunDiscOuterDot = (float)Math.Cos(half * 1.25);
            Last = a; Applied = true; Applies++;
        }

        internal static string StatusLine()
        {
            var a = Last; if (!Applied) return "the sky is not applied yet (no world, or the game's sun update has not run)";
            return (a.Frame == null ? "deep space" : a.Frame.Name + "'s sky " + (a.Weight * 100).ToString("0") + " %") + "; sun " + (a.SunDistance / 1000).ToString("0") + " km away, disc " + a.DiscDeg.ToString("0.00") + " deg";
        }

        static void Status()
        {
            var sky = Sky; var cam = MySector.MainCamera; var s = MySession.Static;
            if (sky == null || cam == null || s == null) return;
            double t = s.ElapsedGameTime.TotalSeconds; var a = sky.At(cam.Position, t);
            string where = a.Frame == null ? "deep space (the sun's true place)" : a.Frame.Name + "'s sky (" + (a.Weight * 100).ToString("0") + " %)";
            string local = "";
            if (a.Frame != null)
            {
                var up = Vector3D.Normalize(cam.Position - a.Frame.Centre);
                double elev = MathHelper.ToDegrees(Math.Asin(MathHelper.Clamp(Vector3D.Dot(up, a.ToSun), -1, 1)));
                double frac = (t % a.Frame.DaySeconds) / a.Frame.DaySeconds, yfrac = ((t / a.Frame.YearSeconds) + a.Frame.Phase / (2 * Math.PI)) % 1.0;
                local = "; sun " + elev.ToString("0.0") + " deg above your horizon, declination " + a.Frame.Declination(t).ToString("0.0") + " deg, day " + (frac * 100).ToString("0") + " % through, year " + (yfrac * 100).ToString("0") + " % through";
            }
            Plugin.Log("status: game time " + (t / 3600).ToString("0.00") + " h; you are in " + where + local + "; disc " + a.DiscDeg.ToString("0.00") + " deg, sun " + (a.SunDistance / 1000).ToString("0") + " km away, intensity it would have " + a.Intensity.ToString("0.0")
                + " (not applied yet: the game's weather owns SunIntensity); applied " + Applies + " times" + (Applied ? "" : " -- NOT APPLIED (the patch did not run)")
                + "; sun look: " + SunGame.WaterNote + "; ground toward the sun: " + SunGame.RockNote + " (" + SunGame.RockHits + " of " + SunGame.RockRays + " rays hit rock; glare off the screen x" + SunGame.RockSeen.ToString("0.00") + ")");
        }

        static string Km(Vector3D v) { return "(" + (v.X / 1000).ToString("0") + ", " + (v.Y / 1000).ToString("0") + ", " + (v.Z / 1000).ToString("0") + ")"; }
    }

    [HarmonyPatch(typeof(MySectorWeatherComponent), "UpdateBeforeSimulation")]
    static class SunAfterWeather { static void Postfix() { try { Cosmos.Apply(); } catch (Exception e) { Cosmos.Fault("apply", e); } } }

    [HarmonyPatch(typeof(MySectorWeatherComponent), "UpdateSunProperties")]
    static class SunAfterProperties { static void Postfix() { try { Cosmos.Apply(); } catch (Exception e) { Cosmos.Fault("apply2", e); } } }
}
