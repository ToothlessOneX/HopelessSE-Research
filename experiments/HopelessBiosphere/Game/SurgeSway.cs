// SurgeSway (2026-10-31, "kelp sways with the current"): under water, plants move with the wave surge, not the air wind.
// The game sways every foliage model by WindScale*10*|wind|*sin(t*WindFrequency + x)*normal (VertexTemplateBase.hlsli, measured), and
// |wind| is one global number: MyRenderSettings.WindStrength, read by the render thread in VRageRender.MyCommon.UpdateFrameConstants into
// frame_.Foliage.wind_vec (measured from the IL, 2026-10-31). A transpiler puts our Wind(float) on that read: in air it returns the game's
// value unchanged; with the CAMERA under water (first or third person: the camera, not the character) it returns the swell's orbital
// excursion at the camera's depth, so kelp, seagrass and lake plants move as far as the water around them does.
// Physics (linear wave theory, deep water: Airy): a wave of height H and period T moves the water in circles of radius (H/2) e^(-k z) at depth
// z, with k = w^2/g, w = 2 pi/T (e.g. Dean & Dalrymple, Water Wave Mechanics; WikiWaves "Linear Plane Progressive Regular Wave").
// H, T: Hopeless Water's own sea state at the camera (WaterBody.At(p).Owner.Waves: Hs, Tp -- its JONSWAP/Pierson-Moskowitz waves from the
// wind). Mapping: the 3D kelp's tip band has WindScale 0.10, so its tip moves 10*0.10*|wind| = |wind| m: |wind| = the excursion, m.
// What else this changes: while the camera is under water, land foliage also uses this value -- it is above the surface and not seen.
// Water missing or changed: logged once; the game's wind is left alone.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Sandbox.Game.World;
using VRageMath;

namespace HopelessBiosphere
{
    static class SurgeSway
    {
        static volatile float _wind = -1f;                // < 0: in air (the game's value); else the surge, written by the game thread
        internal static float Excursion = float.NaN, Hs = float.NaN, Tp = float.NaN, Depth = float.NaN; internal static string Note = "not started";
        internal static long Frames;
        static MethodInfo _at; static FieldInfo _hit, _depth, _owner, _waves, _hs, _tp; static bool _looked;
        /// <summary>Called by the render thread (inserted after the WindStrength read).</summary>
        public static float Wind(float game) { Frames++; float w = _wind; return w < 0 ? game : w; }

        /// <summary>Game thread, every 10 frames.</summary>
        internal static void Tick()
        {
            try
            {
                if (!Plugin.Settings.SurgeSway) { _wind = -1f; return; }
                var cam = MySector.MainCamera; if (cam == null) { _wind = -1f; return; }
                if (!Find()) { _wind = -1f; return; }
                var s = _at.Invoke(null, new object[] { (Vector3D)cam.Position });
                if (!(bool)_hit.GetValue(s)) { _wind = -1f; Note = "camera not in water"; return; }
                double z = (double)_depth.GetValue(s);
                if (z <= 0.3) { _wind = -1f; Note = "camera above the surface"; return; }
                var owner = _owner.GetValue(s); var waves = owner == null ? null : _waves.GetValue(owner);
                if (waves == null) { _wind = 0.02f; Note = "under water, no waves"; return; }
                double H = (double)_hs.GetValue(waves), T = (double)_tp.GetValue(waves);
                if (!(H > 0) || !(T > 0)) { _wind = 0.02f; Note = "under water, still water"; return; }
                double w = 2 * Math.PI / T, k = w * w / 9.81, a = H / 2 * Math.Exp(-k * z);
                Hs = (float)H; Tp = (float)T; Depth = (float)z; Excursion = (float)a;
                _wind = (float)Math.Max(0.02, Math.Min(1.5, a));            // |wind| = excursion (m); a floor so still water is not frozen
                Note = "under water " + z.ToString("F1") + " m: swell Hs " + H.ToString("F2") + " m, Tp " + T.ToString("F1") + " s -> excursion " + a.ToString("F2") + " m";
            }
            catch (Exception e) { _wind = -1f; Note = "error: " + e.Message; Probe.Error("surge.tick", e); }
        }

        static bool Find()
        {
            if (_at != null) return true;
            if (_looked) return false;
            _looked = true;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                var wb = a.GetType("HopelessWater.WaterBody", false); if (wb == null) continue;
                var sample = a.GetType("HopelessWater.WaterSample", false); var lake = a.GetType("HopelessWater.WaterLake", false); var set = a.GetType("HopelessWater.WaveSet", false);
                _at = wb.GetMethod("At", BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(Vector3D) }, null);
                const BindingFlags I = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                if (sample != null) { _hit = sample.GetField("Hit", I); _depth = sample.GetField("Depth", I); _owner = sample.GetField("Owner", I); }
                if (lake != null) _waves = lake.GetField("Waves", I);
                if (set != null) { _hs = set.GetField("Hs", I); _tp = set.GetField("Tp", I); }
                bool ok = _at != null && _hit != null && _depth != null && _owner != null && _waves != null && _hs != null && _tp != null;
                Plugin.Log("surge sway: Hopeless Water's WaterBody.At " + (_at != null) + ", WaterSample " + (_hit != null && _depth != null && _owner != null) + ", WaterLake.Waves " + (_waves != null) + ", WaveSet Hs/Tp " + (_hs != null && _tp != null) + (ok ? "" : " -> surge sway off (the game's wind stays)"));
                if (!ok) _at = null;
                return ok;
            }
            Plugin.Log("surge sway: Hopeless Water not loaded; the game's wind stays");
            return false;
        }
    }

    /// <summary>Transpiler: after MyRenderSettings.WindStrength is read for the foliage wind vector, pass it through SurgeSway.Wind.</summary>
    [HarmonyPatch]
    static class SurgeSwayPatch
    {
        internal static bool Patched;
        static bool Prepare() { var t = AccessTools.TypeByName("VRageRender.MyCommon"); bool ok = t != null && AccessTools.Method(t, "UpdateFrameConstants") != null; if (!ok) Plugin.Log("surge sway: VRageRender.MyCommon.UpdateFrameConstants not found; sway stays the game's"); return ok; }
        static MethodBase TargetMethod() { return AccessTools.Method(AccessTools.TypeByName("VRageRender.MyCommon"), "UpdateFrameConstants"); }
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
        {
            var strength = AccessTools.Field(AccessTools.TypeByName("VRageRender.MyRenderSettings"), "WindStrength");
            var wind = AccessTools.Method(typeof(SurgeSway), "Wind");
            bool done = false;                                            // per run: Harmony runs the transpilers again whenever anyone patches this method
            foreach (var c in code)
            {
                yield return c;
                if (!done && c.opcode == OpCodes.Ldfld && c.operand as FieldInfo == strength) { done = true; yield return new CodeInstruction(OpCodes.Call, wind); }
            }
            if (done && !Patched) Plugin.Log("surge sway: foliage wind read patched (UpdateFrameConstants)");
            if (!done) Plugin.Log("surge sway: WindStrength read not found in UpdateFrameConstants; sway stays the game's");
            Patched |= done;
        }
    }
}
