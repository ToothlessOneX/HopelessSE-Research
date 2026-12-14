// A PLANET'S WHOLE SURFACE, CHARTED FROM THE LIVE PLANET.
//
// Ported from ProcSys v3/v2's GraftGlobes.cs. The heights are the planet's own, read through
// MyPlanet.GetClosestSurfacePointLocal (Heightmaps.cs) -- the same data the terrain is built from, for a
// Keen planet and a modded one alike, with no knowledge of folders, file formats or seeds. The coastline
// comes from the Water Mod when it is in the world (WaterLink.cs), and is absent otherwise.
//
// GAME THREAD ONLY. Sampling calls into the planet's shape provider, so Tick() runs from the session's
// update and does one budgeted step (Heightmaps.StepBudget samples) per call: charting a planet costs many
// cheap frames, never one long stall. Finished charts are cached in mod storage (Heightmaps.Save), so a
// planet is sampled once per world, not once per session.
//
// Keyed by the planet's ENTITY ID, not its index in the model: the model is rebuilt whenever a planet
// appears or moves, and an index would then point at a different world.
using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using HopelessSystemMap.Core;

namespace HopelessSystemMap
{
    public static class Charts
    {
        public static int MaxCached = 8;
        static readonly Dictionary<long, Globe> s_done = new Dictionary<long, Globe>();
        static readonly List<long> s_order = new List<long>();
        static readonly List<long> s_want = new List<long>();
        static readonly HashSet<long> s_failed = new HashSet<long>();
        static readonly Dictionary<long, int> s_rgb = new Dictionary<long, int>();
        static Heightmaps.Job s_job;
        static long s_jobId;

        public static void Forget()
        {
            s_done.Clear(); s_order.Clear(); s_want.Clear(); s_failed.Clear(); s_rgb.Clear();
            s_job = null; s_jobId = 0;
        }

        /// <summary>Body i's chart if it is done; otherwise null, and it is queued.</summary>
        public static Globe For(int i)
        {
            if (i < 0 || i >= SystemMapHost.Model.Bodies.Count) return null;
            var B = SystemMapHost.Model.Bodies[i];
            long id = B.S.Id;
            s_rgb[id] = B.Rgb;
            Globe g;
            if (s_done.TryGetValue(id, out g)) { s_order.Remove(id); s_order.Insert(0, id); return g; }
            if (s_failed.Contains(id)) return null;
            if (id != s_jobId && !s_want.Contains(id)) s_want.Add(id);
            return null;
        }

        public static bool Failed(int i)
        {
            return i >= 0 && i < SystemMapHost.Model.Bodies.Count && s_failed.Contains(SystemMapHost.Model.Bodies[i].S.Id);
        }

        public static double Progress(int i)
        {
            return i >= 0 && i < SystemMapHost.Model.Bodies.Count && SystemMapHost.Model.Bodies[i].S.Id == s_jobId && s_job != null ? s_job.Progress : 0.0;
        }

        /// <summary>GAME THREAD ONLY. One budgeted step of at most one job. Never throws.</summary>
        public static void Tick()
        {
            try
            {
                if (s_job == null)
                {
                    if (s_want.Count == 0) return;
                    long id = s_want[0]; s_want.RemoveAt(0);
                    MyPlanet p = null;
                    for (int i = 0; i < SystemMapHost.Model.Bodies.Count; i++)
                        if (SystemMapHost.Model.Bodies[i].S.Id == id) { p = SystemMapHost.PlanetOf(i); break; }
                    if (p == null) { s_failed.Add(id); return; }
                    s_job = Heightmaps.Begin(p);
                    s_jobId = id;
                    if (s_job == null) { s_failed.Add(id); s_jobId = 0; return; }
                }
                if (!Heightmaps.Step(s_job)) return;
                var job = s_job; long at = s_jobId;
                s_job = null; s_jobId = 0;
                if (job.Aborted || job.Faces == null) { s_failed.Add(at); return; }
                Finish(at, job);
            }
            catch (Exception e)
            {
                if (s_jobId != 0) s_failed.Add(s_jobId);
                s_job = null; s_jobId = 0;
                SystemMapHost.Log("charting a planet threw -- " + e);
            }
        }

        static void Finish(long id, Heightmaps.Job job)
        {
            double radiusM, hillMin, hillMax;
            if (!Heightmaps.Envelope(job.Planet, out radiusM, out hillMin, out hillMax)) { s_failed.Add(id); return; }
            // The sea, in the chart's own unit: 0 = the planet's lowest ground, 1 its highest (Heightmaps.Step
            // quantises (r - MinimumRadius) / (MaximumRadius - MinimumRadius)). Outside that range there is no
            // shoreline to draw. (v3 measured that Globe.SeaHeight uses a different convention; not used here.)
            double seaH = -1.0; int seaKind = 0;
            double? seaR = WaterLink.SeaRadius(job.Planet);
            if (seaR.HasValue && radiusM > 0)
            {
                double minR = radiusM * (1.0 + hillMin), maxR = radiusM * (1.0 + hillMax);
                if (maxR > minR)
                {
                    double h = (seaR.Value - minR) / (maxR - minR);
                    if (h > 0.0 && h < 1.0) { seaH = h; seaKind = 1; }
                }
            }
            int rgb; if (!s_rgb.TryGetValue(id, out rgb)) rgb = 0xAAAAAA;
            var g = Globe.BuildFromHeightmap(job.Faces, job.Size, radiusM, hillMin, hillMax, seaH, seaKind, rgb, Globe.DefaultLon, Globe.DefaultLat);
            if (g == null) { s_failed.Add(id); return; }
            s_done[id] = g;
            s_order.Remove(id); s_order.Insert(0, id);
            while (s_order.Count > MaxCached) { s_done.Remove(s_order[s_order.Count - 1]); s_order.RemoveAt(s_order.Count - 1); }
            if (Heightmaps.CacheEnabled && !job.FromCache) { try { Heightmaps.Save(job.Key, job.Faces, job.Size); } catch { } }
            SystemMapHost.Log("charted planet " + id + (job.FromCache ? " (from the cache)" : " (" + job.Samples + " samples)")
                + ", radius " + (radiusM / 1000.0).ToString("0.#") + " km" + (seaKind != 0 ? ", sea from the Water Mod" : ", no sea"));
        }
    }
}
