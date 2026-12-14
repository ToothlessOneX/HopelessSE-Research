// HOPELESS SUN -- THE GAME THREAD: every drawn frame the game builds the environment it sends to the renderer (MyGuiScreenGamePlay.Draw
// -> MyRenderProxy.UpdateRenderEnvironment(ref MyEnvironmentData, bool), read out of Sandbox.Game IL, 2026-10-25). A prefix there has the
// frame's final light: its colour is multiplied by the sun's light factor (SunPhysics.LightFactor: the share of the disc not behind a body,
// the air on the way over the air at noon), and -- while our own disc is drawn (SunRender.Live) -- the game's own disc is turned off
// (SunDiscIntensity 0; its hard-edged 4.6-degree disc is drawn in the light pass, LightDir.hlsl). The frame's numbers are published for
// the render thread (State) and for the other Hopeless plugins ("HopelessSun.Light/1").
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using VRageMath;
using VRageRender;

namespace HopelessCosmos
{
    /// <summary>One frame's sun, for the render thread (immutable once published).</summary>
    internal sealed class SunState
    {
        internal Vector3 Sun, Frame1, Frame2;      // unit, world
        internal float Alpha;                      // angular radius
        internal Vector3 Disc;                     // the disc's centre radiance outside the air
        internal Vector3 Glare;                    // the glare's scale (the air on the sun included)
        internal float Visible;                    // the CPU's share of the disc not behind a body
        internal Vector3 Tau, Up; internal bool InAir;
        internal Vector3 TOut;                     // outside every atmosphere: the transmittance toward the sun
        internal float CoronaBoost;
        internal Vector3 Factor, T;                // the light's factor, the transmittance (for status)
        internal string AirName;
        internal int Frame;
    }

    internal static class SunGame
    {
        internal const float DiscLuminance = 120f;          // CHOSEN: the disc's luminance outside the air (linear HDR; the game's own is ~110)
        internal static float GlareLuminance = 5e4f;         // CHOSEN: the radiance the glare is computed from (1/6 of the "real" sun-to-sky ratio x the game's sky); /sun glare
        internal const float CoronaBoostMax = 3000f;         // CHOSEN: the eye's adaptation past the game's exposure range at totality
        internal static volatile SunState State;
        internal static bool Off;                            // /sun off: the game's own sun, untouched
        internal static string Fault;
        internal static int Frames;
        static readonly List<Atmo> _atmos = new List<Atmo>();
        static readonly List<Occluder> _bodies = new List<Occluder>();
        static FieldInfo _sunFlare; static PropertyInfo _glareOn; static MethodInfo _updateLight;
        static bool _flareOffByUs; static int _flareTick = int.MinValue;
        static Vector3D _lastE2 = Vector3D.UnitZ;
        internal static string FlareNote = "untouched";

        internal static void TryInit(Harmony h)
        {
            var m = typeof(MyRenderProxy).GetMethod("UpdateRenderEnvironment", BindingFlags.Public | BindingFlags.Static);
            if (m == null) { Fault = "MyRenderProxy.UpdateRenderEnvironment not found"; Log.Line("sun: OFF -- " + Fault); return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(SunGame).GetMethod("EnvPrefix", BindingFlags.NonPublic | BindingFlags.Static)));
            _sunFlare = typeof(MySector).GetField("m_sunFlare", BindingFlags.NonPublic | BindingFlags.Static);
            var lightT = _sunFlare != null ? _sunFlare.FieldType : null;
            _glareOn = lightT != null ? lightT.GetProperty("GlareOn", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
            _updateLight = lightT != null ? lightT.GetMethod("UpdateLight", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null) : null;
            Log.Line("sun: the light and the disc follow the air (a prefix on MyRenderProxy.UpdateRenderEnvironment)" + (_glareOn == null || _updateLight == null ? "; the game's flare could not be reached (MySector.m_sunFlare)" : ""));
            PublishBridge();
        }

        static void EnvPrefix(ref MyEnvironmentData data)
        {
            try
            {
                if (Off || Fault != null) { Flare(false); return; }
                var cam = MySector.MainCamera; if (cam == null) return;
                Vector3D eye = cam.Position;
                Vector3D sun = MySector.SunProperties.SunDirectionNormalized; if (sun.LengthSquared() < 0.5) return; sun.Normalize();
                Bodies(eye, sun);
                double visible; Vector3D T, Tz; SunPhysics.Air air;
                var F = SunPhysics.LightFactor(eye, sun, _atmos, _bodies, out visible, out T, out Tz, out air);
                var L = data.EnvironmentLight;
                L.SunColorRaw = new Vector3((float)(L.SunColorRaw.X * F.X), (float)(L.SunColorRaw.Y * F.Y), (float)(L.SunColorRaw.Z * F.Z));
                L.SunSpecularColorRaw = new Vector3((float)(L.SunSpecularColorRaw.X * F.X), (float)(L.SunSpecularColorRaw.Y * F.Y), (float)(L.SunSpecularColorRaw.Z * F.Z));
                bool ours = SunRender.Live;
                if (ours) L.SunDiscIntensity = 0;
                data.EnvironmentLight = L;
                Flare(ours);
                // the frame for the render thread
                // the disc's frame: its "up" (e2: the picture's top) is the sky's up -- the camera's local vertical on a planet, the nearest
                // planet's away from it in space -- so the photograph stands as it was taken (its plume to the left); e1 = sun x e2 (the right)
                Vector3D vert = air.In != null ? air.Up : Vector3D.Zero;
                if (vert == Vector3D.Zero && _bodies.Count > 0)
                {
                    double best = double.MaxValue;
                    foreach (var b in _bodies) { var rel = eye - b.Centre; double dd = rel.Length() - b.Radius; if (dd < best && rel.LengthSquared() > 1) { best = dd; vert = Vector3D.Normalize(rel); } }
                }
                var e2 = vert - sun * Vector3D.Dot(vert, sun);
                if (e2.LengthSquared() < 1e-6) e2 = _lastE2 - sun * Vector3D.Dot(_lastE2, sun);            // the sun overhead: keep the last
                if (e2.LengthSquared() < 1e-6) e2 = Vector3D.Cross(sun, Math.Abs(sun.Z) < 0.9 ? Vector3D.UnitZ : Vector3D.UnitX);
                e2.Normalize(); _lastE2 = e2;
                var e1 = Vector3D.Cross(sun, e2);
                var rgb = SunPhysics.SunRgb;
                double omega = Math.PI * SunPhysics.AngularRadius * SunPhysics.AngularRadius;
                double cover = 1 - visible, boost = 1 + (CoronaBoostMax - 1) * Smooth(0.9, 1.0, cover);
                State = new SunState
                {
                    Sun = sun, Frame1 = e1, Frame2 = e2, Alpha = (float)SunPhysics.AngularRadius,
                    Disc = rgb * DiscLuminance,
                    Glare = new Vector3((float)(rgb.X * T.X), (float)(rgb.Y * T.Y), (float)(rgb.Z * T.Z)) * (float)(GlareLuminance * omega),
                    Visible = (float)visible,
                    InAir = air.In != null, Tau = air.In != null ? air.Tau : Vector3D.Zero, Up = air.In != null ? air.Up : Vector3D.Zero,
                    TOut = T, CoronaBoost = (float)boost, Factor = F, T = T, AirName = air.In != null ? air.In.Name : null, Frame = ++Frames,
                };
            }
            catch (Exception ex) { Fault = ex.Message; Log.Line("sun: OFF -- the frame threw: " + ex); }
        }

        // 2026-11-07 (overlord's video, a cave on the HopelessCosmos planet: "our sun is doing this even when below ground"): with the sun off the
        // screen the glare stood on the CPU's share (the bodies' spheres only), so under a cave roof it came on in full. The ground near the
        // camera is now asked too: a voxel-only physics ray to the sun (ROCK_RAY_M), on the game thread, once a frame; rock in the way: no glare.
        // The sun's light on the scene is not changed (a lit cave mouth stays lit). The share eases over ~0.2 s so a crack does not flicker.
        internal const double ROCK_RAY_M = 2000;
        internal static float RockSeen = 1; static float _rockTarget = 1;
        static readonly List<VRage.Game.ModAPI.IHitInfo> _hits = new List<VRage.Game.ModAPI.IHitInfo>(); internal static long RockRays, RockHits; internal static string RockNote = "not asked yet";
        internal static void UpdateRock()
        {
            try
            {
                var cam = MySector.MainCamera; if (cam == null) return;
                Vector3D sun = MySector.SunProperties.SunDirectionNormalized; if (sun.LengthSquared() < 0.5) return; sun.Normalize();
                Vector3D eye = cam.Position; RockRays++; _hits.Clear();
                if (Sandbox.ModAPI.MyAPIGateway.Physics != null) Sandbox.ModAPI.MyAPIGateway.Physics.CastRay(eye, eye + sun * ROCK_RAY_M, _hits, (int)Sandbox.Engine.Physics.MyPhysics.CollisionLayers.VoxelCollisionLayer);
                double at = -1; foreach (var hh in _hits) if (hh.HitEntity is Sandbox.Game.Entities.MyVoxelBase) { double dd = (hh.Position - eye).Length(); if (at < 0 || dd < at) at = dd; }   // rock only: never the character or a grid
                bool blocked = at >= 0; if (blocked) RockHits++;
                _rockTarget = blocked ? 0 : 1; RockSeen += (_rockTarget - RockSeen) * 0.15f; if (Math.Abs(RockSeen - _rockTarget) < 0.01f) RockSeen = _rockTarget;
                UpdateWater(eye, sun);
                RockNote = blocked ? "rock between you and the sun (" + at.ToString("0") + " m): no glare off the screen" : "clear sky toward the sun for " + ROCK_RAY_M.ToString("0") + " m";
            }
            catch (Exception ex) { RockSeen = 1; RockNote = "the ray threw: " + ex.Message; }
        }

        // 2026-11-07 (overlord: "the sun glow is still showing full strength under water ... the sunlight is dispersed by water in the form of god
        // rays"): under water the direct beam is what is left after absorption and scattering (the scattered share is the god rays, the water's
        // own business): Beer-Lambert exp(-c L) per channel. c(530 nm) = 0.151 /m, clear ocean (Petzold 1972, SIO Ref. 72-78, the Bahamas
        // station); the colour from pure water's absorption a_w (Pope & Fry 1997, Applied Optics 36): c(l) = 0.151 + a_w(l) - a_w(530).
        // L = depth / cos(the beam's angle under the surface), Snell with n = 1.34. The disc and the glare both take it.
        internal const double C530 = 0.151, N_WATER = 1.34;
        static readonly double[] AwNm = { 400, 450, 500, 550, 600, 650, 700 }, Aw = { 0.00663, 0.00922, 0.0204, 0.0565, 0.2224, 0.340, 0.624 };
        internal static double AwAt(double nm)
        {
            if (nm <= AwNm[0]) return Aw[0]; for (int i = 1; i < AwNm.Length; i++) if (nm <= AwNm[i]) { double t = (nm - AwNm[i - 1]) / (AwNm[i] - AwNm[i - 1]); return Aw[i - 1] + (Aw[i] - Aw[i - 1]) * t; }
            return Aw[Aw.Length - 1];
        }
        internal static Vector3 WaterT = Vector3.One; internal static double WaterDepth = double.NaN; internal static string WaterNote = "not under water";
        static Vector3 _waterTarget = Vector3.One;
        static void UpdateWater(Vector3D eye, Vector3D sun)
        {
            Vector3D up; double z = HopelessCosmos.CosmosWorld.DepthUnderWater(eye, out up), src = 0;
            if (double.IsNaN(z)) { z = SwimDepth(out up); src = 1; }
            WaterDepth = z;
            if (double.IsNaN(z) || z <= 0) { _waterTarget = Vector3.One; WaterNote = "not under water"; }
            else
            {
                double cz = up == Vector3D.Zero ? 1 : Vector3D.Dot(up, sun);                      // cos of the sun's zenith angle in the air
                double sinA = Math.Sqrt(Math.Max(0, 1 - cz * cz)), sinW = sinA / N_WATER, cosW = Math.Sqrt(1 - sinW * sinW);
                double L = cz > 0 ? z / cosW : double.PositiveInfinity;                            // the sun under the horizon: no beam
                var t = new double[3]; double a530 = AwAt(530);
                for (int c = 0; c < 3; c++) t[c] = double.IsInfinity(L) ? 0 : Math.Exp(-(C530 + AwAt(SunPhysics.ChannelNm[c]) - a530) * L);
                _waterTarget = new Vector3((float)t[0], (float)t[1], (float)t[2]);
                WaterNote = z.ToString("0.0") + " m under water (" + (src == 0 ? "the planet's own sea or lake" : "Hopeless Waters' swim depth") + "), the beam " + L.ToString("0") + " m through it: direct sun x " + t[0].ToString("0.000") + " / " + t[1].ToString("0.000") + " / " + t[2].ToString("0.000") + " (R/G/B)";
            }
            WaterT += (_waterTarget - WaterT) * 0.2f;
        }
        /// <summary>The controlled character's eye depth from Hopeless Waters' swim tables (Water's and Hydro's: the deeper), NaN: none fresh.</summary>
        static double SwimDepth(out Vector3D up)
        {
            up = Vector3D.Zero;
            try
            {
                var ch = Sandbox.Game.World.MySession.Static != null ? Sandbox.Game.World.MySession.Static.LocalCharacter : null; if (ch == null) return double.NaN;
                double now = System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency, best = double.NaN;
                foreach (var src in new[] { "Water", "Hydro" })
                {
                    var t = AppDomain.CurrentDomain.GetData("HopelessWorlds.Swim/1/" + src) as System.Collections.Concurrent.ConcurrentDictionary<long, double[]>; double[] row;
                    if (t == null || !t.TryGetValue(ch.EntityId, out row) || row.Length < 5 || now - row[0] > 1000) continue;
                    if (double.IsNaN(best) || row[4] > best) best = row[4];
                }
                if (!double.IsNaN(best))
                {
                    var g = ch.Physics != null ? (Vector3D)ch.Physics.Gravity : Vector3D.Zero;
                    up = g.LengthSquared() > 1e-6 ? -Vector3D.Normalize(g) : Vector3D.Zero;
                }
                return best;
            }
            catch (Exception) { return double.NaN; }
        }

        static double Smooth(double a, double b, double x) { double t = Math.Max(0, Math.Min(1, (x - a) / (b - a))); return t * t * (3 - 2 * t); }

        /// <summary>The planets: their atmospheres (renderer units come from Atmo.Prepare) and their spheres against the disc.</summary>
        static void Bodies(Vector3D eye, Vector3D sun)
        {
            _atmos.Clear(); _bodies.Clear();
            var planets = Sandbox.Game.Entities.Planet.MyPlanets.GetPlanets();
            if (planets == null) return;
            foreach (var p in planets)
            {
                if (p == null || p.Closed) continue;
                string name = p.Generator != null ? p.Generator.Id.SubtypeName : p.StorageName ?? "";
                // a body that IS a star (a voxel sun some worlds place where the light comes from) does not eclipse itself
                string low = (name ?? "").ToLowerInvariant();
                if (low.Contains("star") || low.Contains("sun")) continue;
                var c = p.PositionComp.GetPosition();
                _bodies.Add(new Occluder { Centre = c, Radius = p.AverageRadius, Name = name });
                if (!p.HasAtmosphere || p.AtmosphereRadius <= p.AverageRadius) continue;
                var s = p.AtmosphereSettings;
                _atmos.Add(new Atmo
                {
                    Centre = c, PlanetR = p.AverageRadius, AtmoR = p.AtmosphereRadius, Name = name,
                    RayleighScattering = s.RayleighScattering, MieColorScattering = s.MieColorScattering,
                    RayleighHeight = s.RayleighHeight, RayleighHeightSpace = s.RayleighHeightSpace, RayleighTransitionModifier = s.RayleighTransitionModifier,
                    MieHeight = s.MieHeight, MieG = s.MieG, SeaLevelModifier = s.SeaLevelModifier, AtmosphereTopModifier = s.AtmosphereTopModifier,
                });
            }
        }

        /// <summary>The game's sun flare (MySector.m_sunFlare): off while our glare is drawn, back as it was otherwise.</summary>
        static void Flare(bool ours)
        {
            if (_sunFlare == null || _glareOn == null || _updateLight == null) return;
            if (ours == _flareOffByUs && Environment.TickCount - _flareTick < 1000) return;   // re-checked every second (a new world makes a new flare)
            _flareTick = Environment.TickCount;
            try
            {
                var light = _sunFlare.GetValue(null); if (light == null) return;
                bool on = (bool)_glareOn.GetValue(light, null);
                if (ours && on) { _glareOn.SetValue(light, false, null); _updateLight.Invoke(light, null); _flareOffByUs = true; FlareNote = "the game's sun flare is off (our glare is drawn)"; }
                else if (!ours && _flareOffByUs && !on) { _glareOn.SetValue(light, Sandbox.Engine.Utils.MyFakes.SUN_GLARE, null); _updateLight.Invoke(light, null); _flareOffByUs = false; FlareNote = "the game's sun flare is back"; }
            }
            catch (Exception ex) { _sunFlare = null; FlareNote = "the game's flare could not be changed: " + ex.Message; Log.Line("sun: " + FlareNote); }
        }

        /// <summary>"HopelessSun.Light/1" Func&lt;double[]&gt;: {the light's factor (3), the transmittance toward the sun (3), the visible share
        /// of the disc}, or null before the first frame -- for the other Hopeless plugins (the water's sun glint, the clouds).</summary>
        internal static void PublishBridge()
        {
            AppDomain.CurrentDomain.SetData("HopelessSun.Light/1", (Func<double[]>)(() =>
            {
                var s = State; if (s == null || Off) return null;
                return new double[] { s.Factor.X, s.Factor.Y, s.Factor.Z, s.T.X, s.T.Y, s.T.Z, s.Visible };
            }));
        }

        internal static string Status()
        {
            var s = State;
            if (Off) return "the game's own sun (" + Brand.Command + " on)";
            if (Fault != null) return "OFF: " + Fault;
            if (s == null) return "no frame yet";
            return "light x (" + s.Factor.X.ToString("0.000") + ", " + s.Factor.Y.ToString("0.000") + ", " + s.Factor.Z.ToString("0.000") + "); air on the sun (" + s.T.X.ToString("0.000") + ", " + s.T.Y.ToString("0.000") + ", " + s.T.Z.ToString("0.000") + ")"
                + (s.AirName != null ? " in " + s.AirName + "'s air" : " (no air round the camera)") + "; disc " + (100 * s.Visible).ToString("0.0") + " % uncovered; ground toward the sun: " + RockNote + " (" + RockHits + " of " + RockRays + " rays hit rock); " + FlareNote;
        }
    }
}
