// HOPELESSGATE, STAGE G4: THE PLANNED GATES, STOOD UP ON THEIR PLANETS.
//
// Server only. A planned gate (Core/GatePlan.cs) is built once its planet exists in the world -- a home
// planet at once, a generated one when the spawner makes it, or AHEAD of a traveller when a gate dials it.
// Where exactly, and what it is made of, is Core/GateBuild.cs: the real ground is asked through the planet's
// own surface query, the sea through the Water Mod (Game/WaterLink.cs), and the gate walks to dry, flat ground
// near its planned spot. A water world gets no gate rather than a drowned one; that is logged.
//
// THE GATE IS A GRID, NEVER A CARVE: static, indestructible, not editable (welders and grinders refuse it),
// unowned so anyone may use its dial. It is named "HopelessGate:<body key>", which is how a reload knows it is
// already standing (the save holds the grid; nothing else is stored) and how its dial learns it is this
// planet's gate and takes the plan's 7th glyph.
//
// One gate per pass, every second, so a world with many home planets does not stall on its first frame.
using System;
using System.Collections.Generic;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRageMath;
using HopelessGalaxies.Core;
using HopelessGalaxies.Map;

namespace HopelessGalaxies
{
    public static class PlanetGates
    {
        public const string Tag = "HopelessGate:";
        static readonly HashSet<ulong> s_standing = new HashSet<ulong>();
        static readonly Dictionary<ulong, string> s_failed = new Dictionary<ulong, string>();
        static readonly HashSet<ulong> s_urgent = new HashSet<ulong>();
        static bool s_scanned;
        static int s_tick;
        public static int Built { get; private set; }

        public static void Forget() { s_standing.Clear(); s_failed.Clear(); s_urgent.Clear(); s_scanned = false; s_tick = 0; Built = 0; }

        public static bool Standing(ulong key) { return s_standing.Contains(key); }
        public static string Failed(ulong key) { string w; return s_failed.TryGetValue(key, out w) ? w : null; }

        /// <summary>A gate that is dialling this site: build it as soon as its planet exists, ahead of the queue.</summary>
        public static void Hurry(ulong key) { s_urgent.Add(key); }

        public static bool TryKey(IMyCubeGrid grid, out ulong key)
        {
            key = 0;
            var n = grid != null ? grid.Name : null;
            return n != null && n.StartsWith(Tag, StringComparison.Ordinal) && ulong.TryParse(n.Substring(Tag.Length), out key);
        }

        static void Scan()
        {
            s_scanned = true;
            var set = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(set, e => e is IMyCubeGrid);
            foreach (var e in set) { ulong k; if (TryKey(e as IMyCubeGrid, out k)) s_standing.Add(k); }
            if (s_standing.Count > 0) Log.Info("gates: " + s_standing.Count + " planet gate(s) already standing in this save");
        }

        public static void Tick()
        {
            if (!Galaxy.IsServer || Gates.Sites == null) return;
            if (++s_tick % 60 != 0) return;
            if (!s_scanned) Scan();
            var sites = Gates.Sites;
            int pick = -1;
            for (int k = 0; k < sites.Count; k++)
            {
                var s = sites[k];
                if (s_standing.Contains(s.Key) || s_failed.ContainsKey(s.Key)) continue;
                var onPlanet = GraftGlobes.PlanetOf(s.Body);
                if (onPlanet == null) continue;
                if (SeaMaker.Pending(onPlanet)) continue;          // its sea is still being decided: a gate needs dry ground
                if (s_urgent.Contains(s.Key)) { pick = k; break; }
                if (pick < 0) pick = k;
            }
            if (pick >= 0) Build(sites[pick]);
        }

        static void Build(GateSite site)
        {
            var planet = GraftGlobes.PlanetOf(site.Body);
            if (planet == null) return;
            try
            {
                Vector3D centre = planet.PositionComp.GetPosition();
                double radius = planet.AverageRadius;
                double? seaR = WaterLink.SeaRadius(planet);
                Func<GV, double> ground = d =>
                {
                    var probe = centre + new Vector3D(d.X, d.Y, d.Z) * (planet.MaximumRadius + 1000.0);
                    var hit = planet.GetClosestSurfacePointGlobal(ref probe);
                    return (hit - centre).Length();
                };
                Func<GV, double?> sea = d => seaR;
                var rng = new DeterministicRandom(SeedFactory.Derive(site.Key, "gate-yaw"));
                var r = GateBuild.FindSite(site.LatDeg, site.LonDeg, rng.NextDouble(0, Math.PI * 2), radius, ground, sea);
                string name = Gates.BodyName(site.Body);
                if (!r.Ok)
                {
                    s_failed[site.Key] = r.Why;
                    Log.Warn("gates: the gate on " + name + " (" + site.Address + ") cannot stand: " + r.Why);
                    return;
                }
                var origin = centre + GateDial.ToV(r.Origin);
                var up = GateDial.ToV(r.Up); var front = GateDial.ToV(r.Forward);
                var ob = new MyObjectBuilder_CubeGrid
                {
                    GridSizeEnum = MyCubeSize.Large,
                    IsStatic = true,
                    DestructibleBlocks = false,
                    Editable = false,
                    PersistentFlags = MyPersistentEntityFlags2.InScene | MyPersistentEntityFlags2.Enabled,
                    // the layout's front is +Z (grid Backward), so the grid's Forward is the opposite of the gate's front
                    PositionAndOrientation = new MyPositionAndOrientation(origin, (Vector3)(-front), (Vector3)up),
                    DisplayName = "HopelessGate " + site.Address + " (" + name + ")",
                    CubeBlocks = new List<MyObjectBuilder_CubeBlock>(),
                };
                foreach (var p in GateBuild.Layout(r.PadAboveLowM))
                {
                    MyObjectBuilder_CubeBlock b = p.Dial ? new MyObjectBuilder_TextPanel() : new MyObjectBuilder_CubeBlock();
                    b.SubtypeName = p.Subtype;
                    b.Min = new SerializableVector3I(p.X, p.Y, p.Z);
                    b.BlockOrientation = new SerializableBlockOrientation(Base6Directions.Direction.Forward, Base6Directions.Direction.Up);
                    b.ColorMaskHSV = new SerializableVector3(0.58f, -0.6f, -0.35f);
                    if (p.Dial) ((MyObjectBuilder_TextPanel)b).CustomName = "HopelessGate Dial " + site.Address;
                    ob.CubeBlocks.Add(b);
                }
                MyAPIGateway.Entities.RemapObjectBuilder(ob);
                var ent = MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(ob);
                if (ent == null) { s_failed[site.Key] = "the game refused the grid"; Log.Warn("gates: the gate on " + name + " was refused by the game"); return; }
                ent.Name = Tag + site.Key;
                try { MyAPIGateway.Entities.SetEntityName(ent, true); } catch (Exception) { }
                s_standing.Add(site.Key); s_urgent.Remove(site.Key); Built++;
                Log.Info("gates: raised the gate " + site.Address + (site.Main ? " (main)" : "") + " on " + name + ", "
                         + (r.Tried > 1 ? r.Tried + " spots tried, " : "") + "ground relief " + r.Relief.ToString("0.0") + " m"
                         + (r.Dry < 1e6 ? ", " + r.Dry.ToString("0") + " m above the sea" : "") + (r.Why != null ? " -- " + r.Why : ""));
            }
            catch (Exception e)
            {
                s_failed[site.Key] = e.GetType().Name;
                Log.Error("gates: raising the gate on body " + site.Body + " threw; it is not retried this session", e);
            }
        }
    }
}
