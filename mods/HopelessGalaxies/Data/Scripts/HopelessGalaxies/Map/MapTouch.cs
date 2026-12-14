// TOUCH FOR THE GALAXY MAP, WHEN THE TOUCHSCREENAPI MOD IS IN THE WORLD.
//
// Ported from ProceduralSystems v2's Integration/TouchGate.cs: same shape, same
// rule. Touch is an UPGRADE, never a requirement -- with the mod absent, or its
// API failing mid-session, the map keeps drawing and Custom Data and the
// terminal controls drive it. One TouchScreen per block+surface, created on first
// read and released when the screen's script is disposed.
using System;
using System.Collections.Generic;
using Lima.API;
using VRage.Utils;
using VRageMath;
using IngameTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;
using IngameCubeBlock = VRage.Game.ModAPI.Ingame.IMyCubeBlock;

namespace HopelessGalaxies.Map
{
    public static class MapTouch
    {
        public struct Reading
        {
            public bool Available;
            public Vector2 Cursor;
            public bool Pressed, JustPressed, JustReleased;
        }

        static TouchScreenAPI s_api;
        static bool s_tried;
        static readonly Dictionary<long, Entry> s_screens = new Dictionary<long, Entry>();
        sealed class Entry { public TouchScreen Screen; public IngameTextSurface Surface; public IngameCubeBlock Block; }

        /// <summary>Once per session, from the game thread, after the session exists.</summary>
        public static void Load()
        {
            if (s_tried) return;
            s_tried = true;
            try { s_api = new TouchScreenAPI(); s_api.Load(); }
            catch (Exception e) { s_api = null; Log("TouchScreenAPI could not be loaded; the galaxy map draws without touch: " + e.Message); }
        }

        public static void Unload()
        {
            foreach (var kv in s_screens)
                try { if (s_api != null && kv.Value.Block != null) s_api.RemoveTouchScreen(kv.Value.Block, kv.Value.Surface); } catch { }
            s_screens.Clear();
            try { if (s_api != null) s_api.Unload(); } catch { }
            s_api = null; s_tried = false;
        }

        public static bool Ready { get { return s_api != null && s_api.IsReady; } }

        public static Reading Read(IngameCubeBlock block, IngameTextSurface surface)
        {
            var r = new Reading();
            if (!Ready || block == null || surface == null) return r;
            long key = Key(block, surface);
            Entry e;
            try
            {
                if (!s_screens.TryGetValue(key, out e))
                {
                    object handle = s_api.CreateTouchScreen(block, surface);
                    if (handle == null) return r;
                    e = new Entry { Screen = new TouchScreen(handle), Surface = surface, Block = block };
                    s_screens[key] = e;
                }
                r.Available = e.Screen.IsOnScreen;
                if (!r.Available) return r;
                r.Cursor = e.Screen.CursorPosition;
                var m1 = e.Screen.Mouse1;
                if (m1 != null) { r.Pressed = m1.IsPressed; r.JustPressed = m1.JustPressed; r.JustReleased = m1.JustReleased; }
            }
            catch (Exception ex)
            {
                // Their mod unloading mid-session is the realistic cause. Drop this
                // screen and carry on drawing without touch.
                Log("touch reading failed; this screen continues without touch: " + ex.Message);
                s_screens.Remove(key);
                return new Reading();
            }
            return r;
        }

        public static void Release(IngameCubeBlock block, IngameTextSurface surface)
        {
            if (block == null || surface == null) return;
            long key = Key(block, surface);
            Entry e;
            if (!s_screens.TryGetValue(key, out e)) return;
            s_screens.Remove(key);
            try { if (s_api != null) s_api.RemoveTouchScreen(e.Block, e.Surface); } catch { }
        }

        static long Key(IngameCubeBlock block, IngameTextSurface surface)
        {
            return unchecked(block.EntityId * 397L + surface.GetHashCode());
        }

        static void Log(string m) { MyLog.Default.WriteLineAndConsole("[" + HopelessGalaxies.Credit.Prefix + "] " + m); }
    }
}
