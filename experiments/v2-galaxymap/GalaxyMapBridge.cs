// THE ADAPTER: ProcSys v2's world -> the ported galaxy map.
//
// This is the first file that lives inside ProceduralSystems and touches v2's own types. Every
// other piece of this work (CatalogueFrame, WorldMerge, Discovery) is pure and proven by harness;
// this one can only be proven in a running session, and that is stated rather than implied.
//
// WHAT IT DOES, IN ORDER
//   1. notices the layout changed, via SystemMapData.Version
//   2. turns v2's PlanetSpecs and StarSpecs into SuppliedBody / Catalogue.Star
//   3. adds FOREIGN planets -- ones in the world that v2 did not place
//   4. optionally generates the seeded exterior galaxy
//   5. merges (supplied first, exterior appended), hands the lists to MapHost
//   6. marks every supplied body pre-known, and registers its live planet for charting
//
// WHY IT POLLS `SystemMapData.Version` RATHER THAN BEING CALLED
// ------------------------------------------------------------
// v2 already solved this. `SystemMapData`'s own header: "Session PUSHES here instead, and the
// screens PULL... Version exists so a screen can notice a reseed cheaply, by comparing an int
// rather than walking the layout looking for differences." Five separate places assign the
// layout, and the comment on that property says a sixth will be added one day by somebody who has
// never heard of the map. Polling the version is immune to that; a new call site is not.
//
// So NOTHING IN v2 HAS TO CHANGE for this to work, which is the whole point. No edit to Session,
// no edit to SystemGenerator, no new call inserted into a shipped path. If this file is deleted,
// v2 is exactly what it was.
//
// *** MULTIPLAYER: THE EXTERIOR IS SERVER-SIDE ONLY, AND THAT IS A KNOWN GAP, NOT AN OVERSIGHT ***
//
// `SystemMapData.Config` is null on a client, deliberately and permanently -- its own doc says
// "NULL ON A CLIENT, ALWAYS, and that is not a gap to be filled in later. The config is
// server-only by design". The exterior frame is derived from that config, so a client cannot
// build the same frame the server used.
//
// A client COULD regenerate the exterior deterministically -- `SystemLayout.Seed` is replicated
// and `Catalogue.Build` is deterministic -- but only if it had the same nine frame values, and it
// does not. Generating one from v2's defaults instead would give the client a DIFFERENT galaxy
// from the server's, with the same body indices meaning different worlds on each machine. That is
// strictly worse than not drawing it: a discovery record would be wrong, and a GPS marker would
// point at nothing.
//
// So: no config, no exterior. The authored and foreign bodies still appear, which is everything a
// client had before. Replicating the nine frame values (or the frame's label plus a version) is
// the fix and it is NOT done here. `ExteriorSkippedNoConfig` records that it happened so a log
// can say why rather than leaving someone to wonder.
//
// RULE THIS FOLLOWS: when two machines would disagree about generated content, draw nothing
// rather than draw something different on each. A visible gap is a bug report; a silent
// divergence is a week of confusion.

using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;
using ProcSys3.Core;
using ProcSys3.Plugin;

namespace ProceduralSystems
{
    /// <summary>
    /// Feeds the ported galaxy map from v2's world. Call <see cref="Tick"/> from the session's
    /// BeforeSimulation update; it is cheap on the frames where nothing has changed.
    /// </summary>
    public static class GalaxyMapBridge
    {
        /// <summary>
        /// Off by default. The exterior galaxy is opt-in, read at BUILD time, never a live toggle
        /// -- the layout is persisted and Session loads before it generates, so switching this on
        /// in an existing world must not add systems to a world whose layout was written without
        /// them. See the note on the config setting.
        /// </summary>
        public static bool ExteriorEnabled = false;

        /// <summary>Systems and bodies-per-system for the exterior, when it is on.</summary>
        public static int ExteriorSystems = 64;
        public static int ExteriorBodiesPerSystem = 8;

        /// <summary>Set when the exterior was wanted but could not be built. See the header.</summary>
        public static bool ExteriorSkippedNoConfig { get; private set; }

        // ------------------------------------------------------------------
        //  WATER: SUPPORTED THE WAY v2 ALREADY SUPPORTS IT
        // ------------------------------------------------------------------
        //
        // Owner: "The seeded galaxy needs to support the water mod in the same way that v2
        // already does." Measured what that way IS before building anything: `WaterApi` binds
        // four methods from the Water Mod -- `HasWater`, `GetDepth`, `GetClosestWater`,
        // `GetPhysicsData` -- and every one is a READ. **v2 does not create water.** It respects
        // water the Water Mod placed: steering a spawn out of an ocean, reporting depth, printing
        // the effective density in `/procsys doctor`.
        //
        // So the seeded galaxy gets water support for free in the parts that matter, because all
        // of that machinery keys off a live `MyPlanet` and does not care which generator made it.
        // A spawned exterior planet is as visible to `HasLiquid` and `Depth` as an authored one.
        //
        // What did NOT come for free is the MAP. The ported map decides a sea from
        // `Water.For(climate)` -- a pure function of a SEED. For a body that really has Water Mod
        // water, that is a guess standing in front of a fact. So the map asks instead.
        //
        // ONE HOOK, ONE ASSIGNMENT. `WaterApi` is private to `Session`, so rather than reach into
        // it this takes the depth function itself -- the SAME SHAPE as `WaterApi.Depth`, so the
        // host's line is `GalaxyMapBridge.DepthAt = _water.Depth;` and nothing else moves.
        // Leaving it unset means no sea is drawn, which is correct for a session with no Water Mod.
        //
        /// <summary>
        /// Depth at a world position on a planet: NEGATIVE below the liquid surface, positive
        /// above, NULL when there is no liquid there. Exactly `WaterApi.Depth`.
        /// </summary>
        public static Func<Vector3D, MyPlanet, float?> DepthAt;

        /// <summary>
        /// Derive a planet's liquid surface radius from one depth probe.
        ///
        /// At a point at radius r from the centre, Water Mod's depth is `r - seaRadius` (negative
        /// below), so `seaRadius = r - depth`. One query, no search.
        ///
        /// The probe is taken at the planet's MAXIMUM radius along +Y, which is above any sea by
        /// construction, so the query lands inside the planet's water volume rather than off the
        /// edge of it. A null answer there means this planet has no liquid at all.
        /// </summary>
        static double? SeaRadiusOf(MyPlanet p)
        {
            var depth = DepthAt;
            if (depth == null || p == null) return null;
            try
            {
                double probeR = p.MaximumRadius;
                if (!(probeR > 0.0)) return null;
                Vector3D centre = p.PositionComp.GetPosition();
                Vector3D at = centre + new Vector3D(0.0, probeR, 0.0);

                float? d = depth(at, p);
                if (!d.HasValue) return null;                       // no liquid: not the same as zero

                double seaR = probeR - d.Value;
                // A sea cannot sit below the lowest ground or above the highest; outside that the
                // answer is not usable and a drawn shoreline would be a lie.
                if (seaR <= p.MinimumRadius || seaR > p.MaximumRadius) return null;
                return seaR;
            }
            catch (Exception) { return null; }
        }

        static int s_builtVersion = -1;
        static int s_lastPlanetCount = -1;
        static bool s_failed;

        /// <summary>Game thread. Rebuilds when the layout changes, then pumps the chart queue.</summary>
        public static void Tick()
        {
            try
            {
                int v = SystemMapData.Version;
                var layout = SystemMapData.Layout;

                if (layout == null)
                {
                    // A normal state -- a client that has not been sent the system. Drop anything
                    // built from a previous world so the next one does not inherit it.
                    if (s_builtVersion != -1)
                    {
                        MapHost.Forget();
                        GraftGlobes.Forget();
                        s_builtVersion = -1; s_lastPlanetCount = -1; s_failed = false;
                    }
                    return;
                }

                // A FOREIGN PLANET CAN ARRIVE WITHOUT THE LAYOUT CHANGING. Somebody installs Real
                // Solar Systems, or an admin spawns a world: the layout version does not move,
                // but the map is now missing a body the player can see. So the planet count is
                // part of the trigger, not just the version.
                int planets = CountPlanets();

                if (!s_failed && v == s_builtVersion && planets == s_lastPlanetCount) { GraftGlobes.Tick(); return; }

                s_builtVersion = v; s_lastPlanetCount = planets;
                try { Build(layout); s_failed = false; }
                catch (Exception e)
                {
                    // One complaint, then stop retrying every frame. The stack, not e.Message --
                    // a handler that discards it turns a five-minute fix into a reading exercise.
                    if (!s_failed) Log.Error("galaxy map bridge: build failed, map left empty", e);
                    s_failed = true;
                }
            }
            catch (Exception e)
            {
                if (!s_failed) Log.Error("galaxy map bridge: tick threw", e);
                s_failed = true;
            }
        }

        static int CountPlanets()
        {
            int n = 0;
            var ents = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(ents, e => e is MyPlanet);
            n = ents.Count;
            return n;
        }

        static void Build(SystemLayout layout)
        {
            ExteriorSkippedNoConfig = false;

            // ---- 1. every live planet, by entity id, so a spec can be matched exactly ----
            var live = new Dictionary<long, MyPlanet>();
            var ents = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(ents, e => e is MyPlanet);
            foreach (var e in ents)
            {
                var p = e as MyPlanet;
                if (p != null && !p.MarkedForClose) live[p.EntityId] = p;
            }

            // ---- 2. v2's own bodies ----
            var supplied = new List<SuppliedBody>();
            var planetAt = new List<MyPlanet>();          // parallel to `supplied`
            var claimed = new HashSet<long>();

            var specs = layout.Planets;
            // Index map so a moon's ParentRef (a LAYOUT-WIDE index) survives being filtered.
            var specToSupplied = new Dictionary<int, int>();

            if (specs != null)
                for (int i = 0; i < specs.Count; i++)
                {
                    var sp = specs[i];
                    if (sp == null) continue;

                    // `Generator` is the definition subtype that actually makes this world. It
                    // becomes Graft, which is what stops the seed charting it. Without one the
                    // merge refuses the body rather than let it read as procedural.
                    if (string.IsNullOrEmpty(sp.Generator)) continue;

                    var s = new SuppliedBody();
                    s.Name    = sp.Name;
                    s.Subtype = sp.Generator;
                    var c = sp.GetCenter();
                    s.X = c.X; s.Y = c.Y; s.Z = c.Z;

                    // *** v2 STORES DIAMETER IN `Size`. HALVE IT. ***
                    // Confirmed in five places across three shipped files, all doing `Size * 0.5`
                    // to obtain a radius: PlanetSpawner.cs:139, SystemGenerator.cs:1061, :1305,
                    // :1482, :1791. SuppliedBody names its field RadiusM for this reason.
                    s.RadiusM = sp.Size * 0.5;
                    if (!(s.RadiusM > 0.0)) continue;

                    s.System         = sp.SystemIndex;
                    s.IsMoon         = sp.IsMoon;
                    s.ParentSupplied = -1;                    // filled in a second pass
                    s.Seed           = unchecked((ulong)(uint)sp.PlanetSeed);

                    specToSupplied[i] = supplied.Count;
                    supplied.Add(s);

                    MyPlanet lp;
                    planetAt.Add(sp.EntityId != 0 && live.TryGetValue(sp.EntityId, out lp) ? lp : null);
                    if (sp.EntityId != 0) claimed.Add(sp.EntityId);
                }

            // second pass: remap parents now that every spec has a supplied index
            if (specs != null)
                foreach (var kv in specToSupplied)
                {
                    var sp = specs[kv.Key];
                    int pi = sp.ParentIndex;                  // zero-based, or -1
                    int mapped;
                    if (pi >= 0 && specToSupplied.TryGetValue(pi, out mapped))
                    {
                        var s = supplied[kv.Value];
                        s.ParentSupplied = mapped;
                        supplied[kv.Value] = s;
                    }
                }

            // ---- 3. FOREIGN planets: in the world, not placed by v2 ----
            // This is the modded-world case v2's whole compatibility layer exists for. They are on
            // screen and the player can fly to them, so the map must show them -- and they are
            // never ours to chart, so they are grafted like any authored body.
            foreach (var kv in live)
            {
                if (claimed.Contains(kv.Key)) continue;
                var p = kv.Value;

                string subtype = null;
                try { subtype = p.Generator != null ? p.Generator.Id.SubtypeName : null; }
                catch (Exception) { }
                if (string.IsNullOrEmpty(subtype)) subtype = "foreign";

                var s = new SuppliedBody();
                s.Name    = string.IsNullOrEmpty(p.StorageName) ? subtype : p.StorageName;
                s.Subtype = subtype;
                Vector3D c = p.PositionComp.GetPosition();
                s.X = c.X; s.Y = c.Y; s.Z = c.Z;
                s.RadiusM = p.AverageRadius;
                if (!(s.RadiusM > 0.0)) continue;

                // System 0 by convention: a foreign planet belongs to whatever is at the origin
                // as far as this map is concerned. Guessing it into a seeded system would be
                // worse -- it would claim a relationship that does not exist.
                s.System         = 0;
                s.IsMoon         = false;
                s.ParentSupplied = -1;

                supplied.Add(s);
                planetAt.Add(p);
            }

            // ---- 4. the stars ----
            var stars = BuildStars(layout, supplied);

            // ---- 5. the optional exterior ----
            List<Body> exterior = null;
            if (ExteriorEnabled)
            {
                var cfg = SystemMapData.Config;
                if (cfg == null)
                {
                    // See the header: a client cannot build the server's frame, and a different
                    // one would be worse than none.
                    ExteriorSkippedNoConfig = true;
                }
                else
                {
                    var frame = CatalogueFrame.FromV2Config("exterior",
                        cfg.MinPlanetSize, cfg.MaxPlanetSize, cfg.MoonMaxSizeRatio,
                        cfg.MinSurfaceGap, cfg.SystemSpacing);

                    List<Star> exStars;
                    exterior = Catalogue.Build(frame,
                        unchecked((ulong)(uint)layout.Seed),
                        ExteriorSystems, ExteriorBodiesPerSystem,
                        frame.GalaxySpacing, cfg.InnerOrbit, 1.6, out exStars);

                    // The exterior's systems are numbered from 0 in its own catalogue, so they
                    // have to be pushed past the systems the world already has, or two different
                    // systems would share an index and the map would draw one over the other.
                    int baseSystem = stars.Count;
                    for (int i = 0; i < exterior.Count; i++)
                    {
                        var b = exterior[i];
                        b.System += baseSystem;
                        exterior[i] = b;
                    }
                    for (int i = 0; i < exStars.Count; i++)
                    {
                        var st = exStars[i];
                        st.Index += baseSystem;
                        stars.Add(st);
                    }
                }
            }

            // ---- 6. merge, publish, mark, register ----
            List<int> preKnown;
            var bodies = WorldMerge.Merge(supplied, exterior, out preKnown);

            MapHost.Prepare(stars, bodies, null, unchecked((ulong)(uint)layout.Seed));

            WorldMerge.MarkSupplied(MapHost.Found, bodies, preKnown);

            // The map asks for a real sea rather than predicting one from a seed. Set every
            // build so a Water Mod that registered late is picked up.
            GraftGlobes.SeaRadiusOf = SeaRadiusOf;

            // Register the live planet behind each supplied body, so GraftGlobes can chart it
            // from the real heightmap instead of the panel apologising.
            GraftGlobes.Forget();
            for (int i = 0; i < planetAt.Count && i < bodies.Count; i++)
                if (planetAt[i] != null) GraftGlobes.Register(i, planetAt[i]);

            int charted = 0;
            for (int i = 0; i < planetAt.Count; i++) if (planetAt[i] != null) charted++;

            Log.Info(WorldMerge.Report(supplied, exterior)
                + "; " + charted + " of " + supplied.Count + " supplied bodies are live and chartable"
                + "; " + stars.Count + " stars"
                + (ExteriorSkippedNoConfig
                   ? "; EXTERIOR SKIPPED -- no config on this machine (client), so it would not match the server"
                   : ""));
        }

        /// <summary>
        /// v2's stars, and a fallback when it has none.
        ///
        /// A star is what the map hangs a system off -- `MapHost.Prepare` indexes `s_reach` by
        /// `Body.System`, so a body whose system has no star would be skipped by the reach pass
        /// and then never discovered. So every system referenced by a body must have an entry.
        /// </summary>
        static List<Star> BuildStars(SystemLayout layout, List<SuppliedBody> supplied)
        {
            var stars = new List<Star>();
            var src = layout.Stars;

            if (src != null)
                for (int i = 0; i < src.Count; i++)
                {
                    var ss = src[i];
                    var st = new Star();
                    st.Index = i;
                    if (ss != null)
                    {
                        Vector3D p = ss.Position.ToVector3D();
                        st.X = p.X; st.Y = p.Y; st.Z = p.Z;
                        st.Class = ClassOf(ss.SpectralClass);
                        st.Luminosity = 1.0;
                    }
                    stars.Add(st);
                }

            // Every system a body claims must have a star entry, or MapHost skips it.
            int highest = -1;
            for (int i = 0; i < supplied.Count; i++) if (supplied[i].System > highest) highest = supplied[i].System;
            while (stars.Count <= highest)
            {
                var st = new Star();
                st.Index = stars.Count; st.Class = 2; st.Luminosity = 1.0;   // G, at the origin
                stars.Add(st);
            }
            if (stars.Count == 0)
            {
                var st = new Star();
                st.Index = 0; st.Class = 2; st.Luminosity = 1.0;
                stars.Add(st);
            }
            return stars;
        }

        /// <summary>
        /// v2 stores a spectral class as text; the catalogue wants 0..5 = M K G F A B.
        /// Unknown falls back to G rather than 0 -- M is a red dwarf and would recolour the
        /// system, and a wrong colour read as a fact is worse than a neutral one.
        /// </summary>
        static int ClassOf(string spectral)
        {
            if (string.IsNullOrEmpty(spectral)) return 2;
            switch (char.ToUpperInvariant(spectral[0]))
            {
                case 'M': return 0;
                case 'K': return 1;
                case 'G': return 2;
                case 'F': return 3;
                case 'A': return 4;
                case 'B': return 5;
                default:  return 2;
            }
        }
    }
}
