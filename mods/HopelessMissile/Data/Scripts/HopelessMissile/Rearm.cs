// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// AUTO-REARM (server). On a ship that has a projector named [Rearm] (with the missile blueprint) and
// welders named [Rearm]: while the projection is not complete, the [Rearm] welders are on; when it is
// complete, they turn off. A new controller welded where a launched one stood takes the old one's settings.
// Nothing happens on a ship without [Rearm] tags.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessMissile
{
    public static class Rearm
    {
        public const string Tag = "[Rearm]";
        class Mem { public long Grid; public Vector3D Local; public string Settings; public string Name; }
        class Pad { public List<IMyProjector> Proj = new List<IMyProjector>(); public List<IMyShipWelder> Weld = new List<IMyShipWelder>(); public int Scanned = -9999, PartsAt = -9999; public bool Active, WasWant; public string Parts; }

        static readonly List<Mem> s_mem = new List<Mem>();
        static readonly Dictionary<long, Pad> s_pads = new Dictionary<long, Pad>();
        static readonly HashSet<long> s_watch = new HashSet<long>();
        static readonly List<IMyCubeGrid> s_group = new List<IMyCubeGrid>();
        static readonly List<IMySlimBlock> s_tmp = new List<IMySlimBlock>();
        public static int Restored, WeldStarts, WeldStops;

        public static void Clear() { s_mem.Clear(); s_pads.Clear(); s_watch.Clear(); }

        /// Remember where a controller stands (in its grid's frame) and its settings. Server, every 3 s.
        public static void Remember(MissileController c)
        {
            var g = c.Block.CubeGrid; if (g == null) return;
            var local = Vector3D.Transform(c.Block.GetPosition(), MatrixD.Invert(g.WorldMatrix));
            string set = c.S.Serialize();
            foreach (var m in s_mem)
                if (m.Grid == g.EntityId && Vector3D.DistanceSquared(m.Local, local) < 0.25) { m.Settings = set; m.Name = c.Block.CustomName; return; }
            if (s_mem.Count >= 256) s_mem.RemoveAt(0);
            s_mem.Add(new Mem { Grid = g.EntityId, Local = local, Settings = set, Name = c.Block.CustomName });
            s_watch.Add(g.EntityId);
        }

        /// A brand-new controller (no saved settings): settings of the one that stood here before, if any.
        public static bool TryRestore(MissileController c, out string settings, out string from)
        {
            settings = null; from = null;
            var pos = c.Block.GetPosition();
            for (int i = s_mem.Count - 1; i >= 0; i--)
            {
                var m = s_mem[i];
                var g = MyAPIGateway.Entities.GetEntityById(m.Grid) as IMyCubeGrid;
                if (g == null || g.Closed) continue;
                if (Vector3D.DistanceSquared(Vector3D.Transform(m.Local, g.WorldMatrix), pos) > 0.25) continue;
                if (MissileSession.Instance != null)
                    foreach (var o in MissileSession.Instance.Controllers.Values)
                        if (o != c && o.Block != null && !o.Block.Closed && Vector3D.DistanceSquared(o.Block.GetPosition(), pos) < 0.25) return false;   // someone still stands there
                settings = m.Settings; from = m.Name;
                s_mem.RemoveAt(i);
                Restored++;
                return true;
            }
            return false;
        }

        /// Status lights: [Rearm] welders of this construct (key = lowest grid id) are building.
        public static bool Building(long key) { Pad p; return s_pads.TryGetValue(key, out p) && p.Active; }

        public static void Watch(IMyCubeGrid g) { if (g != null) s_watch.Add(g.EntityId); }

        /// Server, once a second.
        public static void ServerTick(int tick)
        {
            if (!Config.Rearm) return;
            if (MissileSession.Instance != null)
                foreach (var c in MissileSession.Instance.Controllers.Values) if (c.Block != null && c.Block.CubeGrid != null) s_watch.Add(c.Block.CubeGrid.EntityId);
            var seen = new HashSet<long>();
            var dead = new List<long>();
            foreach (var id in s_watch)
            {
                var g = MyAPIGateway.Entities.GetEntityById(id) as IMyCubeGrid;
                if (g == null || g.Closed) { dead.Add(id); continue; }
                s_group.Clear(); MyAPIGateway.GridGroups.GetGroup(g, GridLinkTypeEnum.Physical, s_group);
                long key = long.MaxValue; foreach (var x in s_group) if (x.EntityId < key) key = x.EntityId;
                if (!seen.Add(key)) continue;
                Pad pad; if (!s_pads.TryGetValue(key, out pad)) { pad = new Pad(); s_pads[key] = pad; }
                if (tick - pad.Scanned >= 600) Scan(pad, tick);
                if (pad.Proj.Count == 0 || pad.Weld.Count == 0) continue;
                int remaining = 0;
                foreach (var p in pad.Proj) if (!p.Closed && p.IsWorking && p.IsProjecting) remaining += p.RemainingBlocks;
                bool want = remaining > 0;
                if (want != pad.Active)
                {
                    pad.Active = want;
                    if (want) WeldStarts++; else WeldStops++;
                    Credit.Log("rearm on '" + g.DisplayName + "': " + (want ? "welding, " + remaining + " block(s) to build" : "projection complete, welders off") + " (" + pad.Weld.Count + " [Rearm] welder(s))");
                    if (!want) { Fx.Cue(g, Fx.ReadyTag, tick); if (pad.Proj.Count > 0) Fx.Sound("HM_Ready", pad.Proj[0].GetPosition(), false); }
                }
                // parts check every 10 s while building, once when done
                if (tick - pad.PartsAt >= 600 || want != pad.WasWant)
                {
                    pad.PartsAt = tick; pad.WasWant = want;
                    int stock;
                    string parts = PartsCheck.Run(pad.Proj, s_group, Config.RearmAlertBelow, out stock);
                    if (parts != pad.Parts)
                    {
                        pad.Parts = parts; Board.Put(Board.Parts, g.EntityId, parts, false);
                        if (parts.StartsWith("SHORT") || parts.Contains("LOW:")) Credit.Log("rearm on '" + g.DisplayName + "': " + parts);
                    }
                }
                foreach (var w in pad.Weld) if (!w.Closed && w.Enabled != want) w.Enabled = want;
            }
            foreach (var id in dead) s_watch.Remove(id);
        }

        static void Scan(Pad pad, int tick)
        {
            pad.Scanned = tick; pad.Proj.Clear(); pad.Weld.Clear();
            foreach (var g in s_group)
            {
                s_tmp.Clear();
                g.GetBlocks(s_tmp, b => b.FatBlock is IMyTerminalBlock && ((IMyTerminalBlock)b.FatBlock).CustomName.Contains(Tag));
                foreach (var b in s_tmp)
                {
                    var p = b.FatBlock as IMyProjector; if (p != null) { pad.Proj.Add(p); continue; }
                    var w = b.FatBlock as IMyShipWelder; if (w != null) pad.Weld.Add(w);
                }
            }
            s_tmp.Clear();
        }

        /// Launcher app (any machine): progress of the [Rearm] projections on this construct, -1 if none.
        public static float Progress(IMyCubeGrid grid, out int remaining)
        {
            remaining = 0; int total = 0; bool any = false;
            s_group.Clear(); MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Physical, s_group);
            foreach (var g in s_group)
            {
                s_tmp.Clear();
                g.GetBlocks(s_tmp, b => b.FatBlock is IMyProjector && ((IMyTerminalBlock)b.FatBlock).CustomName.Contains(Tag));
                foreach (var b in s_tmp)
                {
                    var p = (IMyProjector)b.FatBlock;
                    any = true;
                    if (!p.IsProjecting) continue;
                    remaining += p.RemainingBlocks; total += p.TotalBlocks;
                }
            }
            s_tmp.Clear();
            if (!any) return -1;
            return total <= 0 ? 1f : 1f - (float)remaining / total;
        }
    }
}
