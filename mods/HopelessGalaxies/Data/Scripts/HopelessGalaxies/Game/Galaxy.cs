// THE GALAXY: THE WORLD'S OWN PLANETS AT THE CENTRE, GENERATED SYSTEMS AROUND THEM.
//
// Built from the configuration's seed and nothing else, so the same world gives the same galaxy on every
// load and on every machine that has the same settings. Rebuilt when the world's OWN planet set changes
// (an admin spawns one, another mod adds a system); NOT rebuilt when this mod spawns one of its planets --
// that planet is simply handed to the body it belongs to.
//
// WHERE THE OUTER SYSTEMS GO. Spacing is derived from how far the home system reaches (its furthest
// planet's surface from the origin, never less than 20,000 km), measured on the first build of the world
// and then stored in the config (HomeExtentKm), so adding a home planet later cannot slide the galaxy. Each
// outer system is then pushed straight outward, keeping its bearing, until it clears the home system by half
// that system's size again (ExteriorPlacement).
//
// WHAT EACH GENERATED BODY IS MADE OF: a planet definition chosen from the body's climate and seed
// (GeneratorPick), stored in Body.Graft. Graft is what tells the map "draw this from the real planet once it
// exists, never from a seed", which is the truth: a base-game EarthLike looks like EarthLike, not like the
// catalogue's noise.
//
// MULTIPLAYER: the config lives in the server's world storage, so only the server (and single player) can
// build the outer galaxy for now. A client draws the home system only. Replicating the settings to clients
// is a known gap, recorded rather than papered over: a client guessing its own settings would draw a
// DIFFERENT galaxy, which is worse than drawing none.
using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRageMath;
using HopelessGalaxies.Core;
using HopelessGalaxies.Map;

namespace HopelessGalaxies
{
    public static class Galaxy
    {
        public static GalaxyConfig Config;            // null on a client
        public static bool IsServer;

        public static int HomeBodies { get; private set; }
        public static int OuterBodies { get; private set; }
        public static int OuterSystems { get; private set; }
        public static int Unbuildable { get; private set; }
        public static string LastReport { get; private set; }

        /// <summary>Seed key -> merged body index, for every generated body.</summary>
        static readonly Dictionary<int, int> s_byKey = new Dictionary<int, int>();
        static int s_homeCount = -1;
        static bool s_failed;
        static int s_tick;

        // ---- the frozen systems (Core/GalaxyStore.cs) ----
        public const string StoreFile = "HopelessGalaxies-reached.txt";
        static GalaxyStore s_store;
        static bool s_storeDirty;
        /// <summary>Set when the stored galaxy could not be read: generation is off and the file is never written.</summary>
        public static string StoreRefused { get; private set; }
        static List<Star> s_stars;
        static List<Body> s_bodies;
        public static int FrozenSystems { get { return s_store != null ? s_store.Systems.Count : 0; } }

        public static void Forget()
        {
            s_byKey.Clear(); s_homeCount = -1; s_failed = false; s_tick = 0; s_waitLogged = false; s_settleLogged = false; s_settle = new HomeSettle(); MadeHomeStarter = -1; MadeHomeReport = null;
            HomeBodies = 0; OuterBodies = 0; OuterSystems = 0; Unbuildable = 0; LastReport = null;
            s_store = null; s_storeDirty = false; StoreRefused = null; s_stars = null; s_bodies = null;
            Spawner.Forget(); Gates.Forget(); PlanetGates.Forget(); SeaMaker.Forget();
        }

        /// <summary>Server, LoadData: read the frozen systems. A file that cannot be read switches generation OFF.</summary>
        public static void LoadStore()
        {
            s_store = null; StoreRefused = null;
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInWorldStorage(StoreFile, typeof(Galaxy))) return;
                string text;
                using (var r = MyAPIGateway.Utilities.ReadFileInWorldStorage(StoreFile, typeof(Galaxy))) text = r.ReadToEnd();
                string why;
                s_store = GalaxyStore.Parse(text, out why);
                if (s_store == null) StoreRefused = why;
                else Log.Info("store: " + s_store.Systems.Count + " reached system(s) read from " + StoreFile);
            }
            catch (Exception e) { StoreRefused = e.GetType().Name; Log.Error("store: reading " + StoreFile + " threw", e); }
            if (StoreRefused != null)
                Log.Warn("store: " + StoreFile + " was REFUSED (" + StoreRefused + "). The generated galaxy is OFF for this session and the file is left untouched -- regenerating would move planets that already stand in this save. Fix or remove the file to continue.");
        }

        /// <summary>Server, SaveData: write the frozen systems if anything changed. Never while refused.</summary>
        public static void SaveStore()
        {
            if (StoreRefused != null || s_store == null || !s_storeDirty) return;
            try
            {
                using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(StoreFile, typeof(Galaxy))) { w.Write(s_store.ToText()); w.Flush(); }
                s_storeDirty = false;
                Log.Info("store: " + s_store.Systems.Count + " reached system(s) written to " + StoreFile);
            }
            catch (Exception e) { Log.Error("store: writing " + StoreFile + " threw", e); }
        }

        /// <summary>The made home system is frozen as soon as it exists: it spawns at once, so it must never move.</summary>
        static void FreezeMadeHome()
        {
            if (StoreRefused != null || s_stars == null || s_bodies == null || s_stars.Count == 0) return;
            if (s_store == null) s_store = new GalaxyStore { Seed = Config != null ? unchecked((ulong)Config.Seed) : 0UL };
            if (s_store.Systems.ContainsKey(0)) return;
            s_store.Snapshot(0, s_stars, s_bodies, Features);
            s_storeDirty = true;
            Log.Info("store: the made home system frozen (" + s_store.Systems[0].Bodies.Count + " bodies); it will not move again");
        }

        /// <summary>A player reached generated system `s`: freeze it now (written at the next world save).</summary>
        public static void Freeze(int s)
        {
            if (StoreRefused != null || s_stars == null || s_bodies == null || s <= 0 || s >= s_stars.Count) return;
            if (s_store == null) s_store = new GalaxyStore { Seed = Config != null ? unchecked((ulong)Config.Seed) : 0UL };
            if (s_store.Systems.ContainsKey(s)) return;
            s_store.Snapshot(s, s_stars, s_bodies, Features);
            s_storeDirty = true;
            Log.Info("store: system " + s + " frozen (" + s_store.Systems[s].Bodies.Count + " bodies); it will not move again");
        }

        public static bool TryBodyForKey(int key, out int body) { return s_byKey.TryGetValue(key, out body); }

        /// <summary>Game thread, every frame. Cheap unless something changed.</summary>
        public static void Tick()
        {
            if (s_failed) return;
            try
            {
                if (++s_tick % 120 == 1)                                  // every two seconds: did the home set change?
                {
                    var home = HomeSystem.Read();
                    if (home.Bodies.Count != s_homeCount) { if (!WaitForAnchor(home)) { s_homeCount = home.Bodies.Count; Build(home); } }
                    else AdoptSpawned(home);
                }
                GraftGlobes.Tick();
                MapGlobes.Pump();
                if (IsServer) { Spawner.Tick(); SeaMaker.Tick(); PlanetGates.Tick(); }
            }
            catch (Exception e)
            {
                Log.Error("galaxy: tick failed; the galaxy is stopped for this session", e);
                s_failed = true;
            }
        }

        static bool s_waitLogged, s_settleLogged;
        static HomeSettle s_settle = new HomeSettle();

        /// <summary>Workshop id and folder name of the published ProceduralSystems: a mod that makes its own planets.</summary>
        const ulong ProcSysWorkshopId = 3785906100UL;

        /// <summary>Is a mod loaded that makes its own planets (the published ProceduralSystems, or a local copy of it)?</summary>
        static bool PlanetModLoaded(out string which)
        {
            which = null;
            try
            {
                var mods = MyAPIGateway.Session != null ? MyAPIGateway.Session.Mods : null;
                if (mods == null) return false;
                foreach (var m in mods)
                {
                    string name = m.Name ?? "", friendly = m.FriendlyName ?? "";
                    if (m.PublishedFileId == ProcSysWorkshopId
                        || name.IndexOf("ProceduralSystems", StringComparison.OrdinalIgnoreCase) >= 0
                        || friendly.IndexOf("Procedural Systems", StringComparison.OrdinalIgnoreCase) >= 0
                        || friendly.IndexOf("ProceduralSystems", StringComparison.OrdinalIgnoreCase) >= 0)
                    { which = string.IsNullOrEmpty(friendly) ? name : friendly; return true; }
                }
            }
            catch (Exception e) { Log.Error("home: could not read the world's mod list", e); }
            return false;
        }
        /// <summary>The starter world of a made home system (merged body index), or -1.</summary>
        public static int MadeHomeStarter { get; private set; }
        public static string MadeHomeReport { get; private set; }

        /// <summary>
        /// A world with no planets gets a home system (Core/MadeHome.cs), placed from the first player's position.
        /// Decides MadeHome once; true while it must wait for a player to be somewhere (nothing is built until then,
        /// so the galaxy is never measured from an empty home and then moved).
        /// </summary>
        static bool WaitForAnchor(HomeSystem.Reading home)
        {
            var cfg = Config;
            if (cfg == null || !cfg.Enabled || !IsServer || StoreRefused != null) return false;
            // the FIRST build of a world waits until its planets have stopped arriving (Core/HomeSettle.cs)
            if (cfg.HomeExtentKm <= 0)
            {
                double now = MyAPIGateway.Session != null ? MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds : 0.0;
                if (!s_settle.Settled(home.Bodies.Count + home.Spawned.Count, now))
                {
                    if (!s_settleLogged) { s_settleLogged = true; Log.Info("home: first load of this world; waiting " + HomeSettle.SettleS.ToString("0") + " s for every mod's planets to arrive before measuring the home system"); }
                    return true;
                }
            }
            if (cfg.MadeHome < 0)
            {
                string which;
                bool planetMod = PlanetModLoaded(out which);
                bool make = HomeSettle.MakeHome(cfg.HomeExtentKm > 0, home.Bodies.Count, home.Spawned.Count, planetMod);
                cfg.MadeHome = make ? 1 : 0;
                cfg.Save();
                Log.Info(make ? "home: this world has no planets of its own; a home system will be made where the first player is"
                         : home.Bodies.Count > 0 ? "home: the world's own " + home.Bodies.Count + " planets are the home system"
                         : planetMod ? "home: no planets yet, but " + which + " is loaded and makes its own, so no home system is made"
                         : "home: the home system is the one this world already has");
            }
            if (cfg.MadeHome != 1 || cfg.MadeHomeAnchored) return false;
            Vector3D at;
            if (!FirstPlayerAt(out at))
            {
                if (!s_waitLogged) { s_waitLogged = true; Log.Info("home: waiting for a player to spawn before making the home system"); }
                return true;
            }
            cfg.MadeHomeX = at.X; cfg.MadeHomeY = at.Y; cfg.MadeHomeZ = at.Z; cfg.MadeHomeAnchored = true;
            cfg.Save();
            Log.Info("home: anchored at the first player, " + (at.Length() / 1000.0).ToString("N0") + " km from the origin");
            return false;
        }

        static bool FirstPlayerAt(out Vector3D at)
        {
            at = Vector3D.Zero;
            var players = new List<VRage.Game.ModAPI.IMyPlayer>();
            MyAPIGateway.Players.GetPlayers(players);
            foreach (var pl in players)
            {
                var ctl = pl.Controller != null ? pl.Controller.ControlledEntity : null;
                if (ctl != null && ctl.Entity != null) { at = ctl.Entity.GetPosition(); return true; }
                if (pl.Character != null && !pl.Character.IsDead) { at = pl.Character.GetPosition(); return true; }
            }
            return false;
        }

        /// <summary>The made home system: from the store when it was frozen, else made now. Null when there is none.</summary>
        static List<Body> MadeHomeBodies(GalaxyConfig cfg, ulong seed, List<Star> stars)
        {
            MadeHomeStarter = -1; MadeHomeReport = null;
            if (cfg == null || cfg.MadeHome != 1 || !cfg.MadeHomeAnchored) return null;
            StoredSystem ss;
            if (s_store != null && s_store.Seed == seed && s_store.Systems.TryGetValue(0, out ss))
            {
                var list = new List<Body>();
                foreach (var sb in ss.Bodies) { var b = sb; b.System = 0; list.Add(b); }
                var st = ss.Star; st.Index = 0; stars[0] = st;
                int best = -1, rank = int.MaxValue;
                for (int i = 0; i < list.Count; i++) { int r = list[i].IsMoon ? -1 : MadeHome.Rank(list[i].Graft); if (r >= 0 && r < rank) { rank = r; best = i; } }
                MadeHomeStarter = best;
                MadeHomeReport = "made home system put back as stored (" + list.Count + " bodies)";
                return list;
            }
            Func<string, bool> exists = Planets.Count > 0 ? (Func<string, bool>)Planets.Exists : null;
            var m = MadeHome.Build(cfg.Plan(), cfg.MadeHomeX, cfg.MadeHomeY, cfg.MadeHomeZ, exists, g => Planets.HillMaxFor(g));
            if (m == null) { Log.Warn("home: no roll of the home system had a breathable planet type loaded; no home system made"); return null; }
            stars[0] = m.Star;
            MadeHomeStarter = m.Starter;
            var sw = m.Bodies[m.Starter];
            MadeHomeReport = "made home system (roll " + m.Roll + ", " + m.Bodies.Count + " bodies): starter world " + sw.Name + " (" + sw.Graft + ", "
                           + (sw.Radius * 2 / 1000.0).ToString("N0") + " km across), its highest ground " + (m.SurfaceGapM / 1000.0).ToString("N0")
                           + " km from the first player; nearest other body " + (m.NearestOtherM / 1000.0).ToString("N0") + " km";
            return m.Bodies;
        }

        public static void Build(HomeSystem.Reading home)
        {
            s_byKey.Clear();
            var supplied = home.Bodies;
            HomeBodies = supplied.Count;

            var stars = new List<Star>();
            stars.Add(new Star { Index = 0, X = 0, Y = 0, Z = 0, Class = 2, Luminosity = 1.0 });   // the home sun, at the origin

            List<Body> outer = null;
            var cfg = Config;
            ulong seed = cfg != null ? unchecked((ulong)cfg.Seed) : 0UL;
            List<Body> made = null;
            if (cfg != null && cfg.Enabled)
            {
                if (s_store != null && s_store.Seed != seed && StoreRefused == null)
                {
                    Log.Warn("store: the stored systems belong to seed " + s_store.Seed + ", the world now uses " + seed + " -- the seed was changed on purpose, so they are discarded");
                    s_store = null;
                }
                if (StoreRefused == null) made = MadeHomeBodies(cfg, seed, stars);
                double extent;
                if (cfg.HomeExtentKm > 0) extent = cfg.HomeExtentKm * 1000.0;
                else
                {
                    extent = ExteriorPlacement.AuthoredExtent(supplied);
                    if (made != null)
                        foreach (var b in made) extent = Math.Max(extent, Math.Sqrt(b.X * b.X + b.Y * b.Y + b.Z * b.Z) + b.Radius);
                    cfg.HomeExtentKm = Math.Round(extent / 1000.0, 3);
                    if (IsServer) cfg.Save();
                    Log.Info("galaxy: home system measured at " + cfg.HomeExtentKm.ToString("N0") + " km and stored; it will not be re-measured");
                }
                if (StoreRefused != null) Log.Warn("galaxy: generation skipped -- " + StoreFile + " was refused (" + StoreRefused + ")");
                else
                {
                    outer = Generate(cfg, seed, extent, stars);
                    if (s_store == null) s_store = new GalaxyStore { Seed = seed };
                    if (!s_store.HasCentre) { s_store.HasCentre = true; s_store.CentreX = CentreX; s_store.CentreY = CentreY; s_store.CentreZ = CentreZ; s_storeDirty = true; }
                    else
                    {
                        double drift = Math.Sqrt((s_store.CentreX - CentreX) * (s_store.CentreX - CentreX) + (s_store.CentreY - CentreY) * (s_store.CentreY - CentreY) + (s_store.CentreZ - CentreZ) * (s_store.CentreZ - CentreZ));
                        if (drift > 1000.0) Log.Warn("galaxy: the generator now puts the galactic centre " + (drift / 1000.0).ToString("N0") + " km from where this world stored it; the stored centre is kept");
                        CentreX = s_store.CentreX; CentreY = s_store.CentreY; CentreZ = s_store.CentreZ;
                    }
                    if (s_store.Systems.Count > 0)
                    {
                        outer = s_store.Apply(stars, outer, 1);
                        Features = s_store.ApplyFeatures(Features, outer);
                        Log.Info("store: " + s_store.Systems.Count + " reached system(s) put back exactly as stored");
                    }
                    if (made != null)
                    {
                        // the made home goes first in the exterior list: system 0 before the generated ones; every
                        // exterior index (body parents, feature parents) moves along by its size
                        int n = made.Count;
                        for (int i = 0; i < outer.Count; i++) { var b = outer[i]; if (b.Parent >= 0) b.Parent += n; outer[i] = b; }
                        if (Features != null)
                            for (int i = 0; i < Features.Count; i++) { var f = Features[i]; if (f.ParentBody >= 0) f.ParentBody += n; Features[i] = f; }
                        outer.InsertRange(0, made);
                        Log.Info("home: " + MadeHomeReport);
                    }
                }
            }

            List<int> preKnown;
            var bodies = WorldMerge.Merge(supplied, outer, out preKnown);
            s_stars = stars; s_bodies = bodies;
            if (cfg != null) Gates.Build(seed, stars, bodies, cfg.Gates()); else Gates.Forget();
            MapHost.Prepare(stars, bodies, null, seed);
            WorldMerge.MarkSupplied(MapHost.Found, bodies, preKnown);
            MapHost.Found.MarkPreKnownSystem(0);

            GraftGlobes.SeaRadiusOf = WaterLink.SeaRadius;
            GraftGlobes.Forget();
            for (int i = 0; i < home.PlanetAt.Count && i < bodies.Count; i++)
                if (home.PlanetAt[i] != null) GraftGlobes.Register(i, home.PlanetAt[i]);

            int first = supplied.Count;
            for (int i = first; i < bodies.Count; i++)
            {
                int key = Catalogue.SeedKey(bodies[i].Seed);
                if (!s_byKey.ContainsKey(key)) s_byKey[key] = i;
            }
            if (outer != null && outer.Count > 0)
            {
                Spawner.SetRange(first, stars, bodies);
                AdoptSpawned(home);          // after SetRange, which starts the spawner afresh: planets already standing are done
                if (IsServer)
                {
                    Spawner.ScanRocks();
                    if (made != null)
                    {
                        FreezeMadeHome();
                        Spawner.ArriveHome(MadeHomeStarter >= 0 ? first + MadeHomeStarter : -1);
                    }
                }
            }
            else { Spawner.Forget(); AdoptSpawned(home); }

            LastReport = WorldMerge.Report(supplied, outer) + "; " + stars.Count + " stars"
                       + (cfg == null ? "; no settings on this machine (client), home system only"
                          : !cfg.Enabled ? "; generation is switched off in " + GalaxyConfig.FileName : "")
                       + (Unbuildable > 0 ? "; " + Unbuildable + " generated bodies have no loadable planet type and will not spawn" : "");
            Log.Info("galaxy: " + LastReport);
        }

        /// <summary>Every star of the galaxy as last built (home is 0), or null.</summary>
        public static List<Star> Stars { get { return s_stars; } }
        public static List<Feature> Features { get; private set; }
        public static double CentreX, CentreY, CentreZ;

        /// <summary>The generated systems: shapes, catalogue, spiral, planet types, belts/rings/rocks.</summary>
        public static List<Body> Generate(GalaxyConfig cfg, ulong seed, double extent, List<Star> stars)
        {
            int baseSystem = stars.Count;
            Func<string, bool> exists = Planets.Count > 0 ? (Func<string, bool>)Planets.Exists : null;
            var res = GalaxyPlan.Build(cfg.Plan(), extent, stars, exists);
            if (res.Layout == null) Log.Warn("galaxy: the spiral could not hold " + cfg.Systems + " systems; they are on a lattice instead");
            else Log.Info("galaxy: barred spiral, disc radius " + (res.Layout.DiscRadius / 1000.0).ToString("N0") + " km, closest allowed star pair "
                          + (res.Layout.MinSeparation / 1000.0).ToString("N0") + " km; galactic centre "
                          + (Math.Sqrt(res.CentreX * res.CentreX + res.CentreY * res.CentreY + res.CentreZ * res.CentreZ) / 1000.0).ToString("N0") + " km from the origin");
            Log.Info(ExteriorPlacement.Report(stars, extent, baseSystem, res.Moved));
            Unbuildable = res.Unbuildable;
            OuterBodies = res.Bodies.Count; OuterSystems = stars.Count - baseSystem;
            Features = res.Features; CentreX = res.CentreX; CentreY = res.CentreY; CentreZ = res.CentreZ;
            int belts = 0, rings = 0, rocks = 0;
            foreach (var f in res.Features) { if (f.Kind == FeatureKind.Belt) belts++; else if (f.Kind == FeatureKind.Ring) rings++; else rocks++; }
            Log.Info("galaxy: " + belts + " belts, " + rings + " rings (drawn only), " + rocks + " captured rocks");
            return res.Bodies;
        }

        /// <summary>Hand each of our spawned planets to its body, so the map charts it from the real thing.</summary>
        static void AdoptSpawned(HomeSystem.Reading home)
        {
            foreach (var kv in home.Spawned)
            {
                int body;
                if (!s_byKey.TryGetValue(kv.Key, out body)) continue;
                if (!GraftGlobes.Knows(body)) GraftGlobes.Register(body, kv.Value);
                Spawner.MarkDone(body);
                if (s_bodies != null && body < s_bodies.Count) SeaMaker.Offer(s_bodies[body], kv.Value);   // a world that gained Water Mod later
            }
        }
    }
}
