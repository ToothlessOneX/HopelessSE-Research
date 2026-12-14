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

namespace HopelessSun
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
                + (s.AirName != null ? " in " + s.AirName + "'s air" : " (no air round the camera)") + "; disc " + (100 * s.Visible).ToString("0.0") + " % uncovered; " + FlareNote;
        }
    }
}
