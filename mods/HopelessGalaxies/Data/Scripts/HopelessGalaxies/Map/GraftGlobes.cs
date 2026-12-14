// CHARTING A GRAFTED BODY FROM THE LIVE PLANET, NOT FROM A SEED.
//
// WHY THIS FILE EXISTS. Owner, 2026-10-05:
//
//     "the heightmap in the main system can not stand down"
//     "that goes against my promise"
//
// He is right, and this is a defect in the port rather than a design choice. Measured:
//
//   * `MapGlobes.Make()` charts a body from `new Terrain(b.Seed, ground)` -- PURE SEED NOISE.
//     So `MapGlobes.For`'s early return on `Graft != null` is correct GIVEN that function:
//     charting someone's hand-built world from a seed would draw the wrong planet, and the
//     panel's "an authored world: its ground is its author's, not charted from the seed" is an
//     honest refusal.
//   * But refusing is a REGRESSION against what ProcSys v2 ships today. `MapGround.cs` in this
//     very tree is a port of **v2's own `Galaxy/ReliefLayer.cs`**, which already builds its chart
//     from `MyPlanet.GetClosestSurfacePointGlobal`. v2's map shows real ground now. A replacement
//     map that shows an apology instead is a thing taken away from people who already have it.
//   * And the fix was already sitting in the tree, unused. `Heightmaps.cs` here is NOT v3's --
//     its header says "the planet's OWN heightmap, read out of the live planet", through
//     `MyPlanet.GetClosestSurfacePointLocal`, "the same data the terrain is built from, for a Keen
//     planet and a modded one alike". `Globe.BuildFromHeightmap(ushort[][] faces, ...)` takes
//     exactly that. **Nothing in the tree called either of them** -- zero references to
//     `Heightmaps.Begin`, `Heightmaps.Step`, `Heightmaps.BuildNow` or `Globe.BuildFromHeightmap`.
//     The capability was built and never wired.
//
// SO `Graft != null` MEANS "DO NOT INVENT THIS BODY'S TERRAIN FROM A SEED". It does not mean
// "do not draw it". A grafted body gets charted from the live planet, which is BETTER data than a
// seed rather than worse: the real heights, read through the engine's own shape provider, with no
// knowledge of folder names, file formats or seeds.
//
// *** THE THREADING RULE, AND IT IS THE OPPOSITE OF MapGlobes'. ***
//
// `MapGlobes` charts on a `ThreadPool` worker, because seed noise is pure arithmetic and can run
// anywhere. This path CANNOT. `Heightmaps.Step` calls into `MyPlanet`'s shape provider, and
// `Globe.cs` says so plainly: that "is the part that must stay on the game thread".
//
// So `Tick()` is a GAME-THREAD method and must be called from the session's update. It pumps ONE
// job, and `Heightmaps.StepBudget` (1500 samples) caps the work per call, so a system full of
// planets costs many cheap frames instead of one long stall. Calling `Tick()` off the game thread
// would be a race against the engine's own voxel reads.
//
// WHAT IS STILL SEED-DERIVED, STATED RATHER THAN HIDDEN. The globe's HEIGHTS and its radius and
// hill bounds all come from the live planet (`Heightmaps.Envelope` reads `MinimumRadius` and
// `MaximumRadius` off the planet itself). The land COLOUR comes from `MapHost.BodyRgb(body)`,
// which `MapHost.Prepare` already computes for every body including grafts -- so it is the colour
// the rest of the map is already using for that body, not a new invention here.
//
// *** THE SEA: ASKED, NOT GUESSED, AND NOT ASSUMED ABSENT EITHER. ***
// Owner, 2026-10-05: "The seeded galaxy needs to support the water mod in the same way that v2
// already does."
//
// My first version of this file passed `seaH = -1` unconditionally, reasoning that guessing a
// shoreline onto someone's authored world is the same error as guessing its mountains. The first
// half of that was right and the conclusion was wrong: a planet that really does have Water Mod
// water would have been drawn DRY. Avoiding an invention by asserting the opposite invention is
// not neutrality.
//
// The real sea is readable. v2's `WaterApi` binds four methods from the Water Mod and all four
// are READS -- `HasWater`, `GetDepth`, `GetClosestWater`, `GetPhysicsData`. v2 does not create
// water; it respects water the Water Mod placed, which is what "the same way v2 does" means.
// `GetDepth(position, planet)` is negative below the surface, so at a sample radius r the sea
// radius is simply `r - depth`, and `Globe.SeaHeight`'s own doc says its argument is a "Water Mod
// radius fraction" -- it was written for precisely this input.
//
// `SeaRadiusOf` is the hook. The HOST fills it in; this file never names `WaterApi`, because
// ProcSys3.Plugin must not depend on ProceduralSystems -- the same inversion v2 already uses for
// `SystemMapData.LayoutChanged` and `ManualHook`, "so the core keeps knowing nothing about Rich
// HUD". Unset, or returning null, means no sea is drawn, which is the correct answer for a world
// that has none and for a session with no Water Mod at all.

using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using VRage.Utils;
using HopelessGalaxies.Core;

namespace HopelessGalaxies.Map
{
    /// <summary>
    /// Globes for bodies the world supplied, charted from the live planet.
    /// `Tick()` is game-thread only -- see the header.
    /// </summary>
    public static class GraftGlobes
    {
        /// <summary>How many finished globes to keep. Same budget idea as MapGlobes.</summary>
        public static int MaxCached = 8;

        static readonly Dictionary<int, MyPlanet> s_planet = new Dictionary<int, MyPlanet>();
        static readonly Dictionary<int, Globe> s_done = new Dictionary<int, Globe>();
        static readonly List<int> s_order = new List<int>();
        static readonly List<int> s_want = new List<int>();
        static readonly HashSet<int> s_failed = new HashSet<int>();

        /// <summary>
        /// HOST HOOK. Given a live planet, return its liquid surface radius in metres, or null
        /// when it has none. Filled in by the mod-side adapter from v2's `WaterApi`; this class
        /// deliberately does not know that type exists. See the header.
        /// </summary>
        public static Func<MyPlanet, double?> SeaRadiusOf;

        static Heightmaps.Job s_job;
        static int s_jobBody = -1;

        /// <summary>
        /// Tell this class which live planet backs a grafted body. Called by the mod-side adapter
        /// as it walks the world, which is the only place that knows the mapping.
        /// </summary>
        public static void Register(int body, MyPlanet planet)
        {
            if (body < 0 || planet == null) return;
            s_planet[body] = planet;
            s_failed.Remove(body);          // a new planet for this slot deserves a new attempt
        }

        public static bool Knows(int body) { return s_planet.ContainsKey(body); }

        /// <summary>The live planet behind body `body`, or null (not spawned, or gone).</summary>
        public static MyPlanet PlanetOf(int body) { MyPlanet p; return s_planet.TryGetValue(body, out p) && p != null && !p.MarkedForClose ? p : null; }

        public static void Forget()
        {
            s_planet.Clear(); s_done.Clear(); s_order.Clear(); s_want.Clear(); s_failed.Clear();
            s_job = null; s_jobBody = -1;
            // SeaRadiusOf is NOT cleared: it belongs to the host and outlives a world rebuild.
            // Clearing it here would silently drop the sea on the next world.
        }

        /// <summary>
        /// The grafted body's globe if it is charted; otherwise null, and it is queued.
        /// Same contract as `MapGlobes.For`, so the caller does not care which path a body took.
        /// </summary>
        public static Globe For(int body)
        {
            if (body < 0) return null;
            Globe g;
            if (s_done.TryGetValue(body, out g))
            {
                s_order.Remove(body); s_order.Insert(0, body);      // most recently wanted
                return g;
            }
            // A body with no live planet, or one that has already failed, is not retried every
            // frame. Returning null lets the panel fall back to its existing message.
            if (s_failed.Contains(body) || !s_planet.ContainsKey(body)) return null;
            if (body != s_jobBody && !s_want.Contains(body)) s_want.Add(body);
            return null;
        }

        /// <summary>Charting progress 0..1 for the body being worked on, for a "charting ..." line.</summary>
        public static double Progress(int body)
        {
            return (body == s_jobBody && s_job != null) ? s_job.Progress : 0.0;
        }

        /// <summary>
        /// GAME THREAD ONLY. Advance at most one heightmap job by one budgeted step.
        ///
        /// Never throws: a map that cannot chart a body must still draw the rest of the galaxy, so
        /// a failure marks that one body and moves on. The stack goes to the log, not `e.Message`
        /// alone -- a handler that discards the stack turns a five-minute fix into a reading
        /// exercise.
        /// </summary>
        public static void Tick()
        {
            try
            {
                if (s_job == null)
                {
                    if (s_want.Count == 0) return;
                    int body = s_want[0]; s_want.RemoveAt(0);

                    MyPlanet p;
                    if (!s_planet.TryGetValue(body, out p) || p == null || p.MarkedForClose)
                    { s_failed.Add(body); return; }

                    s_job = Heightmaps.Begin(p);
                    s_jobBody = body;
                    if (s_job == null) { s_failed.Add(body); s_jobBody = -1; return; }
                }

                // Begin may already be Done when the pcube cache had it.
                if (!Heightmaps.Step(s_job)) return;          // not finished; next tick continues

                var job = s_job; int at = s_jobBody;
                s_job = null; s_jobBody = -1;

                if (job.Aborted || job.Faces == null) { s_failed.Add(at); return; }

                Finish(at, job);
            }
            catch (Exception e)
            {
                int at = s_jobBody;
                s_job = null; s_jobBody = -1;
                if (at >= 0) s_failed.Add(at);
                Log("charting a grafted body threw -- " + e.ToString());
            }
        }

        static void Finish(int body, Heightmaps.Job job)
        {
            double radiusM, hillMin, hillMax;
            if (!Heightmaps.Envelope(job.Planet, out radiusM, out hillMin, out hillMax))
            { s_failed.Add(body); return; }

            // THE REAL SEA, if the world has one. Never throws out of here: a water query that
            // fails must cost the sea overlay, not the whole globe.
            double seaH = -1.0; int seaKind = 0;
            var ask = SeaRadiusOf;
            if (ask != null)
            {
                try
                {
                    double? seaR = ask(job.Planet);
                    if (seaR.HasValue && seaR.Value > 0.0 && radiusM > 0.0)
                    {
                        // *** NOT `Globe.SeaHeight`. MEASURED 2026-10-05, AND IT DISAGREES WITH
                        // *** THE UNIT `H` IS ACTUALLY IN.
                        //
                        // `Heightmaps.HeightAt` returns 0..1 and says so: "the same number
                        // Terrain.ShapedHeightAt returns for a generated body". `Heightmaps.Step`
                        // quantises `(r - MinimumRadius) / (MaximumRadius - MinimumRadius)`, so
                        // H = 0 is the planet's LOWEST ground and H = 1 its HIGHEST. `Globe.Wet`
                        // compares `At(i,j) < SeaH` directly, so SeaH must be in that same unit.
                        //
                        // `Globe.SeaHeight(f, hillMin, hillMax)` returns `(f-1)*(1+hillMin)/span`,
                        // which is ZERO when the sea sits at the AVERAGE radius -- but zero means
                        // the MINIMUM radius. On a 60 km planet with ground from 59 to 61.2 km and
                        // a sea at 60.3 km it returns 0.1341 where the convention wants 0.5909:
                        // wrong by 0.46 of the entire height range, which on screen is a coastline
                        // most of a planet's relief away from the water.
                        //
                        // I am NOT changing `SeaHeight`. Its other caller is `MapGlobes.Make`, the
                        // seed path, which pairs it with `Water.RadiusFraction` -- a different
                        // convention I have not measured, and "fixing" a function for one caller
                        // by breaking an unmeasured one is how this project lost a week to vertical
                        // exaggeration. Filed instead; the live path uses the correct inverse of
                        // what Step encoded.
                        double minR = radiusM * (1.0 + hillMin);
                        double maxR = radiusM * (1.0 + hillMax);
                        double range = maxR - minR;
                        if (range > 0.0)
                        {
                            double h = (seaR.Value - minR) / range;
                            // Outside the ground envelope there is no shoreline to draw.
                            if (h > 0.0 && h < 1.0) { seaH = h; seaKind = (int)Water.Kind.Water; }
                        }
                    }
                }
                catch (Exception e) { Log("sea radius query threw for body " + body + " -- " + e.ToString()); }
            }

            var g = Globe.BuildFromHeightmap(job.Faces, job.Size,
                                             radiusM, hillMin, hillMax,
                                             seaH, seaKind, MapHost.BodyRgb(body),
                                             Globe.DefaultLon, Globe.DefaultLat);
            if (g == null) { s_failed.Add(body); return; }

            s_done[body] = g;
            s_order.Remove(body); s_order.Insert(0, body);
            while (s_order.Count > MaxCached)
            {
                s_done.Remove(s_order[s_order.Count - 1]);
                s_order.RemoveAt(s_order.Count - 1);
            }

            if (Heightmaps.CacheEnabled && !job.FromCache)
            {
                try { Heightmaps.Save(job.Key, job.Faces, job.Size); } catch (Exception) { }
            }

            Log("charted grafted body " + body + " from the live planet"
                + (job.FromCache ? " (cache)" : " (" + job.Samples + " samples)")
                + " -- radius " + (radiusM / 1000.0).ToString("0.#") + " km, hills "
                + hillMin.ToString("0.0000") + ".." + hillMax.ToString("0.0000")
                + (seaKind != 0 ? ", SEA at height " + seaH.ToString("0.0000") + " (from the Water Mod)"
                                : ", no sea" + (SeaRadiusOf == null ? " (no water hook set)" : "")));
        }

        static void Log(string m) { MyLog.Default.WriteLineAndConsole("[HopelessGalaxies] map: " + m); }
    }
}
