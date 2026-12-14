// Hopeless Battleship -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// THE PLAY AREA IN THE GAME.
// Server: when a battle starts, spawns both fleets (one ship every 20 ticks), shows every shot (marker pole
// over the cell + effect), switches the lights of a sunk ship off, clears it all for the next match.
// Client: hides the enemy's afloat ships on this machine (render only), so the board stays secret.
// Probes: every spawn, clear and hide is logged; /bs status shows the counters.
using System;
using System.Collections.Generic;
using Sandbox.Game;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessBattleship
{
    public static class ArenaGame
    {
        public static int Spawned, SpawnFailed, MarkersMade, Hidden, Shown, Cleared;
        static int s_next = -1, s_nextTick;
        static readonly List<IMyCubeGrid> s_tmp = new List<IMyCubeGrid>();
        static readonly List<IMySlimBlock> s_blocks = new List<IMySlimBlock>();
        static readonly bool[] s_hiddenNow = new bool[10];

        // ---------------- server, every 10 ticks
        public static void ServerTick(Host h, int tick)
        {
            if (h.PendingClear)
            {
                int n = 0;
                for (int i = 0; i < 10; i++) { if (Close(h.FleetGrids[i])) n++; h.FleetGrids[i] = 0; }
                foreach (var id in h.Markers) if (Close(id)) n++;
                h.Markers.Clear(); h.PendingClear = false; s_next = -1; Cleared += n; h.Rev++;
                if (n > 0) Credit.Log("arena: cleared " + n + " grid(s) of the last match");
            }
            if (h.M.Phase == Phase.Battle && !h.FleetSpawned)
            {
                if (s_next < 0) { s_next = 0; s_nextTick = tick; Credit.Log("arena: spawning both fleets"); }
                if (tick >= s_nextTick && s_next < 10)
                {
                    SpawnShip(h, s_next / 5, s_next % 5);
                    s_next++; s_nextTick = tick + 20;
                    if (s_next == 10) { h.FleetSpawned = true; s_next = -1; h.Rev++; Credit.Log("arena: fleets spawned (" + Spawned + " ok, " + SpawnFailed + " failed so far)"); }
                }
            }
            if (h.Events.Count > 0)
            {
                foreach (var e in h.Events) ShowShot(h, e);
                h.Events.Clear(); h.Rev++;
            }
        }

        static bool Close(long id)
        {
            if (id == 0) return false;
            var e = MyAPIGateway.Entities.GetEntityById(id);
            if (e == null || e.Closed) return false;
            e.Close(); return true;
        }

        static void SpawnShip(Host h, int side, int t)
        {
            var sh = h.M.Fleets[side].Ships[t];
            if (sh == null) return;
            var origin = ArenaMap.Origin(side, t, sh.X, sh.Y, sh.Down);
            var fwd = ArenaMap.Forward(side, sh.Down);
            string prefab = ArenaMap.PrefabName(t, side);
            try
            {
                s_tmp.Clear();
                int slot = side * 5 + t;
                MyAPIGateway.PrefabManager.SpawnPrefab(s_tmp, prefab, origin, (Vector3)fwd, Vector3.Up, Vector3.Zero, Vector3.Zero, null,
                    SpawningOptions.UseGridOrigin, 0L, false, () =>
                    {
                        if (s_tmp.Count > 0) { h.FleetGrids[slot] = s_tmp[0].EntityId; Spawned++; h.Rev++;
                            Credit.Log("arena: " + prefab + " at " + Fleet.CellName(sh.X, sh.Y) + (sh.Down ? " down" : " across") + " -> grid " + s_tmp[0].EntityId + ", origin " + Fmt(s_tmp[0].PositionComp.GetPosition()) + " (wanted " + Fmt(origin) + ")"); }
                        else { SpawnFailed++; Credit.Log("arena: spawn of " + prefab + " gave no grid"); }
                    });
            }
            catch (Exception ex) { SpawnFailed++; Credit.Log("arena: spawn of " + prefab + " failed: " + ex.Message); }
        }

        static void ShowShot(Host h, ShotEvent e)
        {
            bool hit = e.R != Result.Miss;
            var at = ArenaMap.MarkerPos(e.Side, e.X, e.Y);
            var list = new List<IMyCubeGrid>();
            try
            {
                MyAPIGateway.PrefabManager.SpawnPrefab(list, hit ? "HB_Marker_Hit" : "HB_Marker_Miss", at, Vector3.Forward, Vector3.Up, Vector3.Zero, Vector3.Zero, null,
                    SpawningOptions.UseGridOrigin, 0L, false, () => { if (list.Count > 0) { h.Markers.Add(list[0].EntityId); MarkersMade++; } });
                var fx = ArenaMap.CellCentre(e.Side, e.X, e.Y) + new Vector3D(0, ArenaMap.Keel + 15, 0);
                MyVisualScriptLogicProvider.CreateParticleEffectAtPosition(hit ? "Explosion_LargeCaliberShell" : "Explosion_MediumCaliberShell", fx);
                if (e.R == Result.Won) MyVisualScriptLogicProvider.CreateParticleEffectAtPosition("Explosion_Firework_Rainbow", Vector3D.Zero + new Vector3D(0, 60, 0));
            }
            catch (Exception ex) { Credit.Log("arena: shot effect failed: " + ex.Message); }
            if (e.SunkType >= 0) Lights(h.FleetGrids[e.Side * 5 + e.SunkType], false);
            Credit.Log("arena: shot " + (e.Side == 0 ? "BLUE" : "RED") + " zone " + Fleet.CellName(e.X, e.Y) + " " + e.R + (e.SunkType >= 0 ? " sunk " + Fleet.Types[e.SunkType].Name : ""));
        }

        static void Lights(long id, bool on)
        {
            var g = MyAPIGateway.Entities.GetEntityById(id) as IMyCubeGrid;
            if (g == null) return;
            s_blocks.Clear(); g.GetBlocks(s_blocks, b => b.FatBlock is Sandbox.ModAPI.IMyLightingBlock);
            foreach (var b in s_blocks) ((Sandbox.ModAPI.IMyLightingBlock)b.FatBlock).Enabled = on;
            s_blocks.Clear();
        }

        // ---------------- client, every 60 ticks: the enemy's afloat ships are not drawn on this machine
        public static void ClientTick(ViewState v)
        {
            for (int i = 0; i < 10; i++)
            {
                long id = v.Grids[i]; if (id == 0) continue;
                var e = MyAPIGateway.Entities.GetEntityById(id); if (e == null) continue;
                bool hide = ArenaMap.Hide(v, i);                             // the enemy view carries only sunk ships
                if (hide == s_hiddenNow[i] && e.Visible == !hide) continue;
                e.Visible = !hide; s_hiddenNow[i] = hide;
                if (hide) Hidden++; else Shown++;
            }
        }

        static string Fmt(Vector3D p) { return p.X.ToString("0") + "," + p.Y.ToString("0") + "," + p.Z.ToString("0"); }
    }
}
