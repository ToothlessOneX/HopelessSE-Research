// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// PAD STATUS LIGHTS (server, every 3 s). A light named [Status] shows the state of the missiles on its
// ship. A bay tag in the name ("Pad light [Status] [Bay A]") limits it to that bay.
//   red, blink   a missile has a self-test fault
//   green        at least one missile READY
//   purple       missiles riding on a parent, none ready
//   amber, blink pad empty or not ready, [Rearm] welders building
//   amber        missiles present, not ready (setup problem)
//   dim white    pad empty
// Lights that also carry an FX tag are not touched (the cue owns them). Admin switch: StatusLights.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessMissile
{
    public static class StatusLights
    {
        public const string Tag = "[Status]";
        public enum Look { Empty, Ready, Fault, Building, Riding, NotReady }
        public struct Mix { public int Count, Ready, Fault, Riding; }

        /// PURE: what one light shows.
        public static Look Pick(Mix m, bool building)
        {
            if (m.Fault > 0) return Look.Fault;
            if (m.Ready > 0) return Look.Ready;
            if (m.Riding > 0) return Look.Riding;
            if (building) return Look.Building;
            return m.Count > 0 ? Look.NotReady : Look.Empty;
        }
        /// PURE: colour and blink interval (0 = steady).
        public static Color ColorOf(Look l, out float blink)
        {
            blink = l == Look.Fault ? 0.6f : l == Look.Building ? 1.2f : 0f;
            switch (l)
            {
                case Look.Fault: return new Color(255, 30, 20);
                case Look.Ready: return new Color(40, 255, 70);
                case Look.Riding: return new Color(170, 60, 255);
                case Look.Building: case Look.NotReady: return new Color(255, 160, 20);
                default: return new Color(70, 70, 70);
            }
        }

        static readonly List<IMyCubeGrid> s_group = new List<IMyCubeGrid>();
        static readonly List<IMySlimBlock> s_tmp = new List<IMySlimBlock>();
        static readonly Dictionary<long, List<IMyLightingBlock>> s_lights = new Dictionary<long, List<IMyLightingBlock>>();
        static readonly Dictionary<long, int> s_scanned = new Dictionary<long, int>();
        public static int Sets, Lit;

        public static void Clear() { s_lights.Clear(); s_scanned.Clear(); }

        public static void ServerTick(int tick)
        {
            if (!Config.StatusLights || MissileSession.Instance == null) return;
            // controllers per construct, with their bay
            var byKey = new Dictionary<long, List<MissileController>>();
            var anyGrid = new Dictionary<long, IMyCubeGrid>();
            foreach (var c in MissileSession.Instance.Controllers.Values)
            {
                if (c.Block == null || c.Block.Closed || c.Block.CubeGrid == null || c.InFlight) continue;
                long key = Key(c.Block.CubeGrid);
                List<MissileController> l; if (!byKey.TryGetValue(key, out l)) { l = new List<MissileController>(); byKey[key] = l; anyGrid[key] = c.Block.CubeGrid; }
                l.Add(c);
            }
            // constructs that had lights before keep being served (pad emptied by a launch)
            foreach (var k in new List<long>(s_lights.Keys))
                if (!byKey.ContainsKey(k)) { var ls = s_lights[k]; if (ls.Count > 0 && !ls[0].Closed) { byKey[k] = new List<MissileController>(); anyGrid[k] = ls[0].CubeGrid; } else { s_lights.Remove(k); s_scanned.Remove(k); } }
            Lit = 0;
            foreach (var kv in byKey)
            {
                long key = kv.Key;
                int at; if (!s_scanned.TryGetValue(key, out at) || tick - at >= 600) { Scan(key, anyGrid[key]); s_scanned[key] = tick; }
                List<IMyLightingBlock> lights; if (!s_lights.TryGetValue(key, out lights) || lights.Count == 0) continue;
                bool building = Rearm.Building(key);
                foreach (var light in lights)
                {
                    if (light.Closed) continue;
                    string nm, bay; LaunchRow.SplitName(light.CustomName, out nm, out bay);
                    var m = new Mix();
                    foreach (var c in kv.Value)
                    {
                        if (bay.Length > 0) { string cn, cb; LaunchRow.SplitName(c.Block.CustomName, out cn, out cb); if (cb != bay) continue; }
                        m.Count++;
                        if (c.Hud.Fault.Length > 0) m.Fault++;
                        else if (c.Hud.State == "Ready") m.Ready++;
                        else if (c.Hud.State == "Riding") m.Riding++;
                    }
                    float blink; var col = ColorOf(Pick(m, building), out blink);
                    if (light.Color != col) { light.Color = col; Sets++; }
                    if (Math.Abs(light.BlinkIntervalSeconds - blink) > 0.01f) { light.BlinkIntervalSeconds = blink; light.BlinkLength = 50f; Sets++; }
                    Lit++;
                }
            }
        }

        static long Key(IMyCubeGrid g)
        {
            s_group.Clear(); MyAPIGateway.GridGroups.GetGroup(g, GridLinkTypeEnum.Physical, s_group);
            long key = long.MaxValue; foreach (var x in s_group) if (x.EntityId < key) key = x.EntityId;
            return key;
        }

        static void Scan(long key, IMyCubeGrid g)
        {
            var list = new List<IMyLightingBlock>();
            s_group.Clear(); MyAPIGateway.GridGroups.GetGroup(g, GridLinkTypeEnum.Physical, s_group);
            foreach (var x in s_group)
            {
                s_tmp.Clear();
                x.GetBlocks(s_tmp, b => b.FatBlock is IMyLightingBlock);
                foreach (var b in s_tmp)
                {
                    var l = (IMyLightingBlock)b.FatBlock; string n = l.CustomName;
                    if (n.Contains(Tag) && !n.Contains(Fx.LaunchTag) && !n.Contains(Fx.ReadyTag) && !n.Contains(Fx.ConfirmTag)) list.Add(l);
                }
            }
            s_tmp.Clear();
            s_lights[key] = list;
        }
    }
}
