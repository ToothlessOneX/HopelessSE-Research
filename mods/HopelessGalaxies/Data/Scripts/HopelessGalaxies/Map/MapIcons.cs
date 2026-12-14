// EACH VISITED BODY'S OWN FACE, SMALL, FOR THE SYSTEM MAP.
//
// The globe view proved the route in game on 2026-09-21 (owner's video: S62-p3
// drawn as a shaded desert globe from a generated texture). So the map's planet
// icons use it too: a visited body is drawn as a 64 px picture of its own
// ground -- Core/Globe from the same Terrain the game builds the planet from --
// instead of a flat disc of its colour. The star-facing night side is still
// laid over it by MapScene, so the picture is rendered unlit (Globe.Render
// lit=false) and shared by every screen: one texture per body, not per screen.
//
// Worker-built like the globe view: MapGlobes charts the body (~0.1 s), a
// worker renders 64 px (~1 ms), and the game thread uploads it the next time a
// map draws. Until then the body is the flat disc it was.
using System;
using System.Collections.Generic;
using System.Threading;
using HopelessGalaxies.Core;

namespace HopelessGalaxies.Map
{
    public static class MapIcons
    {
        public const int Size = 64;

        static readonly object s_lock = new object();
        static readonly Dictionary<int, string> s_live = new Dictionary<int, string>();   // uploaded: body -> texture
        static readonly Dictionary<int, byte[]> s_ready = new Dictionary<int, byte[]>();  // rendered, not yet uploaded
        static readonly HashSet<int> s_busy = new HashSet<int>();
        static int s_generation;

        /// <summary>A legal generated-texture name: letters and digits only.</summary>
        public static string NameOf(int body) { return "HopelessGalaxiesBody" + body.ToString("x"); }

        /// <summary>The body's icon texture if it is on the GPU; otherwise null, and it is on its way.</summary>
        public static string For(int body)
        {
            if (!MapTextures.Available) return null;
            string name;
            lock (s_lock) { if (s_live.TryGetValue(body, out name)) return name; }
            var g = MapGlobes.For(body);                  // queues the charting if needed
            if (g == null) return null;
            lock (s_lock)
            {
                if (s_ready.ContainsKey(body) || !s_busy.Add(body)) return null;
            }
            int gen = s_generation;
            // INLINE, NOT POOLED. `ThreadPool` is prohibited in a mod (measured in game,
            // 2026-10-05). An icon is Size x Size -- small enough that one render costs less
            // than the frame it is drawn on, and only ONE is started per call because the
            // caller gates on s_busy. The expensive path is MapGlobes, which is budgeted.
            {
                byte[] px = null;
                try { px = new byte[Size * Size * 4]; g.Render(px, Size, 0.0, 0.35, false); }
                catch (Exception) { px = null; }
                lock (s_lock)
                {
                    s_busy.Remove(body);
                    if (px != null && gen == s_generation) s_ready[body] = px;
                }
            }
            return null;
        }

        /// <summary>Game thread, from a map's draw: put finished pictures on the GPU.</summary>
        public static void Pump()
        {
            List<KeyValuePair<int, byte[]>> todo = null;
            lock (s_lock)
            {
                if (s_ready.Count == 0) return;
                todo = new List<KeyValuePair<int, byte[]>>(s_ready);
                s_ready.Clear();
            }
            foreach (var kv in todo)
            {
                string name = NameOf(kv.Key);
                if (MapTextures.Upload(name, Size, kv.Value))
                    lock (s_lock) s_live[kv.Key] = name;
            }
        }

        /// <summary>Session end (MapTextures.Forget destroys the textures themselves).</summary>
        public static void Forget()
        {
            lock (s_lock) { s_live.Clear(); s_ready.Clear(); s_busy.Clear(); s_generation++; }
        }
    }
}
