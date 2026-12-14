// MAKING A GENERATED SYSTEM REAL WHEN SOMEONE ARRIVES.
//
// ONE RULE: a system's planets spawn when any player comes within the system's reach (star to outermost
// body surface) plus BodyRange -- the same figure the map discovers a system at, so what the map shows is
// what exists. Server only; clients receive the planets through the engine like any other entity.
//
// THE CALL, AND ITS TRAPS (read out of ProceduralSystems v2's PlanetSpawner, not guessed):
//   * SpawnPlanet(generator, SIZE, SEED, minCorner): size is the SECOND argument and the seed the third.
//   * The corner is not centre - size/2; see Planets.MinCornerFor.
//   * Occupancy first, every time; a blocked spot is declined and retried later, never forced.
//   * Entity Name is set after the call. Ours is "HopelessGalaxies:<key>", which is how a reload recognises
//     the planet as ours (HomeSystem) and how this file knows not to spawn it again.
//
// BUDGETED: at most SpawnPerTick planets per server tick, and only every 10th tick. A sixteen-body system in
// one frame is a multi-second stall.
//
// NOT PERSISTED YET (stage 2 adds the store): the spawned planet IS the record, found again by its name.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;
using HopelessGalaxies.Core;
using HopelessGalaxies.Map;

namespace HopelessGalaxies
{
    public static class Spawner
    {
        static List<Body> s_bodies;
        static List<Star> s_stars;
        static double[] s_reach;
        static int s_first = -1;
        static readonly List<int> s_queue = new List<int>();
        static readonly HashSet<int> s_queued = new HashSet<int>();
        static readonly HashSet<int> s_done = new HashSet<int>();
        static readonly HashSet<int> s_arrived = new HashSet<int>();
        static int s_tick, s_spawned, s_declined, s_failed;
        static readonly List<IMyPlayer> s_players = new List<IMyPlayer>();

        // ---- rocks: belt rocks and captured rocks, as procedural voxel asteroids ----
        public const string RockTag = "HopelessGalaxies:R";
        struct RockJob { public int Feature, K; }
        static readonly List<RockJob> s_rocks = new List<RockJob>();
        static readonly HashSet<string> s_rockDone = new HashSet<string>();
        static int s_rocksMade;
        public static int RocksMade { get { return s_rocksMade; } }
        public static int RocksQueued { get { return s_rocks.Count; } }

        static string RockName(Feature f, int k) { return RockTag + Catalogue.SeedKey(f.Seed) + ":" + k; }

        /// <summary>Every rock already in the world, by its name: a reload must not make a second one.</summary>
        public static void ScanRocks()
        {
            s_rockDone.Clear();
            try
            {
                var maps = new List<IMyVoxelBase>();
                MyAPIGateway.Session.VoxelMaps.GetInstances(maps, v => v != null && v.Name != null && v.Name.StartsWith(RockTag, StringComparison.Ordinal));
                foreach (var v in maps) s_rockDone.Add(v.Name);
            }
            catch (Exception e) { Log.Error("spawner: could not list the rocks already in the world", e); }
        }

        public static int Spawned { get { return s_spawned; } }
        public static int Declined { get { return s_declined; } }
        public static int Failed { get { return s_failed; } }
        public static int Queued { get { return s_queue.Count; } }
        public static int SystemsArrived { get { return s_arrived.Count; } }

        public static void Forget()
        {
            s_bodies = null; s_stars = null; s_reach = null; s_first = -1;
            s_queue.Clear(); s_queued.Clear(); s_done.Clear(); s_arrived.Clear();
            s_rocks.Clear();
            s_tick = 0;
        }

        public static void SetRange(int firstGenerated, List<Star> stars, List<Body> bodies)
        {
            Forget();
            s_first = firstGenerated; s_stars = stars; s_bodies = bodies;
            s_reach = new double[stars.Count];
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (b.System < 0 || b.System >= stars.Count) continue;
                var st = stars[b.System];
                double dx = b.X - st.X, dy = b.Y - st.Y, dz = b.Z - st.Z;
                double r = Math.Sqrt(dx * dx + dy * dy + dz * dz) + b.Radius;
                if (r > s_reach[b.System]) s_reach[b.System] = r;
            }
        }

        public static void MarkDone(int body) { s_done.Add(body); }

        /// <summary>Star to outermost body surface for system s, metres; 0 when unknown.</summary>
        public static double ReachOf(int s) { return s_reach != null && s >= 0 && s < s_reach.Length ? s_reach[s] : 0.0; }

        public static void Tick()
        {
            if (s_first < 0 || s_bodies == null) return;
            if (++s_tick % 10 != 0) return;
            try
            {
                if (s_tick % 60 == 0) WatchPlayers();
                var cfg = Galaxy.Config;
                int budget = cfg != null ? cfg.SpawnPerTick : 1;
                while (budget-- > 0 && s_queue.Count > 0)
                {
                    int at = s_queue[0]; s_queue.RemoveAt(0); s_queued.Remove(at);
                    if (s_done.Contains(at)) continue;
                    if (!TrySpawn(at)) { s_queue.Add(at); s_queued.Add(at); break; }   // declined: back of the queue, try later
                }
                // rocks only once the planets of the queue are out: a rock must never be made before the world it circles
                if (s_queue.Count == 0)
                {
                    int rb = cfg != null ? cfg.RocksPerPass : 4;
                    while (rb-- > 0 && s_rocks.Count > 0) { var j = s_rocks[0]; s_rocks.RemoveAt(0); SpawnRock(j); }
                }
            }
            catch (Exception e)
            {
                Log.Error("spawner: tick threw; spawning stopped for this session", e);
                s_first = -1;
            }
        }

        /// <summary>Which generated systems has any player reached? Queue their bodies, planets before moons.</summary>
        static void WatchPlayers()
        {
            s_players.Clear();
            MyAPIGateway.Players.GetPlayers(s_players);
            foreach (var pl in s_players)
            {
                var ch = pl.Character; var ctl = pl.Controller != null ? pl.Controller.ControlledEntity : null;
                Vector3D at;
                if (ctl != null && ctl.Entity != null) at = ctl.Entity.GetPosition();
                else if (ch != null) at = ch.GetPosition();
                else continue;
                for (int s = 1; s < s_stars.Count; s++)
                {
                    if (s_arrived.Contains(s)) continue;
                    var st = s_stars[s];
                    double d = Vector3D.Distance(at, new Vector3D(st.X, st.Y, st.Z));
                    if (d > s_reach[s] + MapHost.BodyRange) continue;
                    Log.Info("spawner: a player reached system " + s + " (" + (d / 1000.0).ToString("N0") + " km from its star); queueing its planets");
                    Arrive(s);
                }
            }
        }

        /// <summary>
        /// The made home system (Galaxy.MadeHomeBodies): queue it at once, nobody has to travel to it. The starter
        /// world (merged index, or -1) goes first, so the player's planet is the first thing that appears.
        /// </summary>
        public static void ArriveHome(int starter)
        {
            if (s_first < 0 || s_bodies == null) return;
            if (starter >= s_first && starter < s_bodies.Count && !s_done.Contains(starter) && s_queued.Add(starter)) s_queue.Insert(0, starter);
            if (s_arrived.Contains(0)) return;
            Log.Info("spawner: the made home system is queued (starter world first)");
            Arrive(0);
        }

        /// <summary>Make system s real: freeze it and queue its planets (before moons) and rocks. Once only.</summary>
        static void Arrive(int s)
        {
            if (!s_arrived.Add(s)) return;
            Galaxy.Freeze(s);
            for (int pass = 0; pass < 2; pass++)
                for (int i = s_first; i < s_bodies.Count; i++)
                {
                    var b = s_bodies[i];
                    if (b.System != s || b.IsMoon != (pass == 1)) continue;
                    if (s_done.Contains(i) || !s_queued.Add(i)) continue;
                    s_queue.Add(i);
                }
            QueueRocks(s);
        }

        /// <summary>
        /// HopelessGate: get system s ready for an arrival BEFORE anyone is there. True once none of its planets
        /// is still waiting to spawn (rocks may still be coming; they never block a gate). The home system and an
        /// unknown index are always ready.
        /// </summary>
        public static bool Prepare(int s)
        {
            if (s_first < 0 || s_bodies == null || s_stars == null || s <= 0 || s >= s_stars.Count) return true;
            if (!s_arrived.Contains(s)) { Log.Info("spawner: a gate is dialling system " + s + "; queueing its planets ahead of the traveller"); Arrive(s); }
            foreach (int i in s_queue) if (s_bodies[i].System == s) return false;
            return true;
        }

        static void QueueRocks(int system)
        {
            var cfg = Galaxy.Config; var feats = Galaxy.Features;
            if (cfg == null || !cfg.SpawnRocks || feats == null) return;
            int n = 0;
            for (int fi = 0; fi < feats.Count; fi++)
            {
                var f = feats[fi];
                if (f.System != system || f.Kind == FeatureKind.Ring) continue;
                int count = f.Kind == FeatureKind.Belt ? f.Count : 1;
                for (int k = 0; k < count; k++)
                {
                    if (s_rockDone.Contains(RockName(f, k))) continue;
                    s_rocks.Add(new RockJob { Feature = fi, K = k }); n++;
                }
            }
            if (n > 0) Log.Info("spawner: " + n + " rocks queued for system " + system);
        }

        static void SpawnRock(RockJob j)
        {
            var feats = Galaxy.Features;
            if (feats == null || j.Feature < 0 || j.Feature >= feats.Count) return;
            var f = feats[j.Feature];
            string name = RockName(f, j.K);
            if (s_rockDone.Contains(name)) return;
            double x, y, z, r;
            if (f.Kind == FeatureKind.Belt) SystemFeatures.BeltRock(f, j.K, 2.2, out x, out y, out z, out r);
            else { x = f.X; y = f.Y; z = f.Z; r = f.Radius; }
            var at = new Vector3D(x, y, z);
            if (Occupancy.BlockedAt(at, r, 2000.0) != null) { s_rockDone.Add(name); return; }      // a planet is there: skip it, never force
            try
            {
                var made = MyAPIGateway.Session.VoxelMaps.CreateProceduralVoxelMap(unchecked((int)(f.Seed + (ulong)j.K * 0x9E3779B9UL)), (float)r, MatrixD.CreateTranslation(at));
                s_rockDone.Add(name);
                if (made == null) { s_failed++; return; }
                made.Name = name;
                try { MyAPIGateway.Entities.SetEntityName(made, true); } catch (Exception) { }
                s_rocksMade++;
                if (s_rocksMade % 50 == 1) Log.Info("spawner: " + s_rocksMade + " rocks made so far (" + s_rocks.Count + " queued)");
            }
            catch (Exception e) { s_rockDone.Add(name); s_failed++; Log.Error("spawner: rock " + name + " threw", e); }
        }

        /// <returns>false when the spot was declined and should be tried again later</returns>
        static bool TrySpawn(int index)
        {
            var b = s_bodies[index];
            if (string.IsNullOrEmpty(b.Graft)) { s_done.Add(index); return true; }
            Vector3D centre = new Vector3D(b.X, b.Y, b.Z);
            double diameter = b.Radius * 2.0;
            if (!(diameter > 0.0)) { s_done.Add(index); return true; }

            var cfg = Galaxy.Config;
            double gap = cfg != null ? cfg.MinSurfaceGapKm * 1000.0 : 30000.0;
            string why = Occupancy.BlockedAt(centre, b.Radius * (1.0 + Planets.HillMaxFor(b.Graft)), gap * 0.5);
            if (why != null)
            {
                s_declined++;
                Log.Info("spawner: declined " + b.Name + " -- " + why + ". Will retry.");
                return false;
            }

            try
            {
                Vector3D corner = Planets.MinCornerFor(centre, diameter, b.Graft);
                IMyVoxelBase made = MyAPIGateway.Session.VoxelMaps.SpawnPlanet(b.Graft, (float)diameter, unchecked((int)b.Seed), corner);
                s_done.Add(index);
                if (made == null)
                {
                    s_failed++;
                    Log.Warn("spawner: SpawnPlanet returned null for " + b.Name + " (" + b.Graft + "); not retried");
                    return true;
                }
                made.Name = HomeSystem.SpawnTag + Catalogue.SeedKey(b.Seed);
                try { MyAPIGateway.Entities.SetEntityName(made, true); } catch (Exception) { }
                var planet = made as Sandbox.Game.Entities.MyPlanet;
                if (planet != null) { GraftGlobes.Register(index, planet); SeaMaker.Offer(b, planet); }
                s_spawned++;
                Log.Info("spawner: spawned " + b.Name + " as " + b.Graft + ", " + (diameter / 1000.0).ToString("N0")
                       + " km across, " + (centre.Length() / 1000.0).ToString("N0") + " km from the origin ["
                       + s_spawned + " spawned, " + s_declined + " declined]");
                return true;
            }
            catch (Exception e)
            {
                s_done.Add(index); s_failed++;
                Log.Error("spawner: spawning " + b.Name + " threw; not retried", e);
                return true;
            }
        }
    }
}
