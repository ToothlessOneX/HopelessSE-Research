// WHOLE-PLANET RELIEF FOR THE GALAXY MAP, BUILT OFF THE GAME THREAD.
//
// A visited body's globe is Core/Globe.cs sampled from the same Terrain the
// game's heightmap comes from. About 0.1 s of noise per body -- measured in mono
// on the catalogue's own bodies -- which is nothing on a worker and a visible
// hitch on the game thread, so it is always a worker: a screen asks, gets null
// ("charting..."), and asks again next run.
//
// THE CLIMATES ARE THE GAME'S, BOTH OF THEM. The heightmap is built from
// Climate.For(..., generator.SurfaceGravity) -- a FLOAT, the synthesized
// definition's (Patches.cs) -- while the hill span and the sea are set from
// Climate.For(..., body.Gravity), a double (Streamer.cs -> Worlds.Ensure,
// Water.Prepare; the prebake uses the double too, and shares the cache key).
// Measured over all 750 bodies on 2026-09-21: the two give heights at most
// 4.6e-5 of the hill range apart (about 0.1 m) and never a different kind of
// world. Each is still rebuilt the way the game builds it.
//
// Authored worlds (Body.Graft) are not ours: their ground comes from their
// author's maps, not from Terrain, so they are never charted from the seed.
using System;
using System.Collections.Generic;
using System.Threading;          // Interlocked/Monitor only -- see the note below
using VRage.Utils;
using HopelessGalaxies.Core;

namespace HopelessGalaxies.Map
{
    public static class MapGlobes
    {
        public const int MaxCached = 12;

        static readonly object s_lock = new object();
        static readonly Dictionary<int, Globe> s_done = new Dictionary<int, Globe>();
        // Plain Lists, not Queue/LinkedList: those live in System.dll on .NET
        // Framework and mscorlib on Mono -- see build.sh, THE MONO SUPERSET TRAP.
        static readonly List<int> s_order = new List<int>();        // most recently used first
        static readonly List<int> s_want = new List<int>();
        static readonly HashSet<int> s_queued = new HashSet<int>();
        static bool s_working, s_seas;
        static int s_generation;

        /// <summary>The body's globe if it is ready; otherwise null, and it is queued.</summary>
        public static Globe For(int body)
        {
            var bodies = MapHost.Bodies;
            if (bodies == null || body < 0 || body >= bodies.Count) return null;
            // A GRAFTED BODY IS NOT UNCHARTABLE -- IT IS CHARTED FROM THE LIVE PLANET.
            // `Make()` below can only work from a seed, and charting a hand-built world from a
            // seed would draw the wrong planet. But refusing outright is a regression against
            // v2's shipped map, which already draws real ground via its own ReliefLayer. So the
            // grafted case goes to GraftGlobes, which reads the planet's real heightmap through
            // MyPlanet. Owner, 2026-10-05: "the heightmap in the main system can not stand down".
            if (bodies[body].Graft != null) return GraftGlobes.For(body);
            bool seas = Water.Enabled && Water.SeasPossible;
            lock (s_lock)
            {
                if (seas != s_seas) { s_seas = seas; s_done.Clear(); s_order.Clear(); }   // Water Mod appeared: the old ones have no sea
                Globe g;
                if (s_done.TryGetValue(body, out g)) { s_order.Remove(body); s_order.Insert(0, body); return g; }
                if (s_queued.Add(body)) s_want.Add(body);
                // No pool. `Pump()` from the game thread drains s_want -- see the header.
            }
            return null;
        }

        public static bool IsAuthored(int body)
        {
            var bodies = MapHost.Bodies;
            return bodies != null && body >= 0 && body < bodies.Count && bodies[body].Graft != null;
        }

        public static void Forget()
        {
            lock (s_lock) { s_done.Clear(); s_order.Clear(); s_want.Clear(); s_queued.Clear(); s_generation++; }
        }

        // *** MOD-LEGAL THREADING: THERE IS NONE. BUDGETED GAME-THREAD WORK INSTEAD. ***
        //
        // Measured in game, 2026-10-05: the in-game IL checker rejected
        //   'ThreadPool' is prohibited
        //   'bool ThreadPool.QueueUserWorkItem(WaitCallback callBack)' is prohibited
        // A plugin may queue work on a pool; a MOD may not. Confirmed against the whitelist: of the
        // threading types a mod gets, only `Interlocked`, `Monitor`, `AutoResetEvent`,
        // `ManualResetEvent`, `SpinLock` and `ParallelTasks.IWork/Task/WorkOptions` are listed --
        // `System.Threading.ThreadPool`, `System.Threading.Tasks.Task` and `ParallelTasks.Parallel` are
        // not.
        //
        // AND THE SETTLED ANSWER IS NOT TO FIND ANOTHER POOL. ProcSys v2 -- which has shipped and loaded
        // for forty-nine Workshop updates -- does NO background work at all: zero hits for ThreadPool,
        // MyAPIGateway.Parallel or StartBackground anywhere in it. The proven pattern in this very tree
        // is `Heightmaps.Job` / `Heightmaps.Step`: keep a cursor, do a bounded slice per call on the
        // game thread, resume next call. That cannot race the engine and cannot be rejected.
        //
        // So this file pumps. `Pump()` is called from the session update and does at most one unit of
        // work; the locks stay because they cost nothing and keep the code honest if a future caller
        // ever does come from elsewhere.
        /// <summary>
        /// GAME THREAD. Chart at most `PerPump` queued globes, then return. Called from the
        /// session update; safe to call when there is nothing to do.
        /// </summary>
        public static int PerPump = 1;

        public static void Pump()
        {
            int gen = s_generation;
            for (int done = 0; done < (PerPump > 0 ? PerPump : 1); done++)
            {
                int b; bool seas; List<Body> bodies = MapHost.Bodies;
                lock (s_lock)
                {
                    if (gen != s_generation || s_want.Count == 0 || bodies == null) return;
                    b = s_want[0]; s_want.RemoveAt(0); seas = s_seas;
                }
                Globe g = null;
                try { g = Make(bodies[b], seas); }
                catch (Exception e) { Log("map: charting " + bodies[b].Name + " failed: " + e.Message); }
                lock (s_lock)
                {
                    s_queued.Remove(b);
                    if (gen != s_generation) return;
                    if (g != null)
                    {
                        s_done[b] = g; s_order.Remove(b); s_order.Insert(0, b);
                        while (s_order.Count > MaxCached) { s_done.Remove(s_order[s_order.Count - 1]); s_order.RemoveAt(s_order.Count - 1); }
                    }
                }
            }
        }

        static Globe Make(Body b, bool seas)
        {
            var ground = Climate.For(b.Seed, b.Luminosity, b.OrbitAu, (double)(float)b.Gravity);   // Patches.cs: generator.SurfaceGravity
            var world = Climate.For(b.Seed, b.Luminosity, b.OrbitAu, b.Gravity);                   // Streamer.cs -> Worlds / Water
            var t = new Terrain(b.Seed, ground);
            t.CalibrateRange(48);                                                                  // Heightmaps.Generate
            float hillMin = Globe.HillMin(world), hillMax = Globe.HillMax(world);
            double seaH = -1; int kind = 0;
            if (seas)
            {
                var k = Water.For(world);
                if (k != Water.Kind.None)
                {
                    kind = (int)k;
                    seaH = Globe.SeaHeight(Water.RadiusFraction(world, hillMin, hillMax), hillMin, hillMax);
                }
            }
            return Globe.Build(t, b.Radius, hillMin, hillMax, seaH, kind, BodyKind.Rgb(world), Globe.DefaultLon, Globe.DefaultLat);
        }

        static void Log(string m) { MyLog.Default.WriteLineAndConsole("[HopelessGalaxies] " + m); }
    }
}
