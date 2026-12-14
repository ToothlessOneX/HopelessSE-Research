// HOPELESSGATE FOR OTHER MODS: the gate list, and ships brought out of a gate.
//
// Owner, 2026-10-22: traffic through the gates (HopelessEncounters ships arriving and leaving). The contract is
// D:\CChatRecord\GATE_TRAFFIC_CONTRACT.md, written in the style of SYSTEM_MAP_CONTRACT.md and following its rules:
//   * NEITHER MOD REQUIRES THE OTHER. Nothing in metadata.mod; a world with one mod behaves exactly as before.
//   * One channel, owned by this publisher: Channel below, written down here and nowhere else.
//   * Envelope MyTuple<int, object>: Item1 the contract version (1), Item2 the payload. Unknown versions ignored.
//   * Pull, not push: a Dictionary<string, Delegate> is broadcast once from BeforeStart; the other mod registers
//     for Channel in its LoadData and calls the delegates when it wants.
//   * Every delegate catches everything: a neighbour's call must never take this mod down.
//
// DELEGATES (server side; on a multiplayer client they answer "server only"):
//   "Gates"    Func<List<MyTuple<string, Vector3D, Vector3D, Vector3D, double>>>
//              every STANDING working gate: address, ring centre, front (out of the gate), up, opening radius (m)
//   "Arrive"   Func<string, long, float, string>  (address, grid entity id, speed m/s) -> null, or why not
//              the grid's whole physical group comes out of that gate's front, flying out at `speed`, with the
//              gate opening for 6 s around it. ANY size: a ship bigger than the ring still comes out, and on a planet
//              it is lifted until it clears the ground. Refused when the gate is busy or the space in front is
//              blocked; then nothing is moved.
//   "OpenFor"  Func<string, double, string>  (address, seconds) -> null, or why not
//              opens the gate with no far end, for a ship that will fly IN and be removed by the caller.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;
using HopelessGalaxies.Core;

namespace HopelessGalaxies
{
    public static class GateApi
    {
        /// <summary>HopelessGalaxies' channel (0x6A7E0222). Fixed for good: changing it would silently unpair every neighbour.</summary>
        public const long Channel = 1786643490L;
        public const int ContractVersion = 1;

        public static void Broadcast()
        {
            var api = new Dictionary<string, Delegate>
            {
                { "Gates", new Func<List<MyTuple<string, Vector3D, Vector3D, Vector3D, double>>>(ListGates) },
                { "Arrive", new Func<string, long, float, string>(Arrive) },
                { "OpenFor", new Func<string, double, string>(OpenFor) },
            };
            try { MyAPIGateway.Utilities.SendModMessage(Channel, new MyTuple<int, object>(ContractVersion, api)); }
            catch (Exception e) { Log.Error("gate api: broadcast failed", e); }
        }

        static List<MyTuple<string, Vector3D, Vector3D, Vector3D, double>> ListGates()
        {
            var outList = new List<MyTuple<string, Vector3D, Vector3D, Vector3D, double>>();
            try
            {
                if (!Galaxy.IsServer) return outList;
                foreach (var d in GateDial.All.Values)
                {
                    if (d.Ring == null || d.Address == null) continue;
                    var f = d.Frame;
                    outList.Add(new MyTuple<string, Vector3D, Vector3D, Vector3D, double>(d.Address.ToString(), GateDial.ToV(f.C), GateDial.ToV(f.F), GateDial.ToV(f.U), f.Aperture));
                }
            }
            catch (Exception e) { Log.Error("gate api: Gates threw", e); }
            return outList;
        }

        static GateDial Find(string address, out string why)
        {
            why = null;
            var a = GateAddress.Parse(address, out why);
            if (a == null) return null;
            GateDial d; int site;
            why = Gates.Resolve(a, out d, out site);
            if (d == null) { why = why ?? "that gate is not standing yet"; return null; }
            if (d.Ring == null) { why = "that gate has no complete ring"; return null; }
            return d;
        }

        static string OpenFor(string address, double seconds)
        {
            try
            {
                if (!Galaxy.IsServer) return "server only";
                string why; var d = Find(address, out why);
                if (d == null) return why;
                return d.OpenAlone(seconds);
            }
            catch (Exception e) { Log.Error("gate api: OpenFor threw", e); return "error: " + e.GetType().Name; }
        }

        static string Arrive(string address, long gridId, float speed)
        {
            try
            {
                if (!Galaxy.IsServer) return "server only";
                string why; var d = Find(address, out why);
                if (d == null) return why;
                if (d.State != GateState.Idle) return "the gate is busy";
                IMyEntity e;
                if (!MyAPIGateway.Entities.TryGetEntityById(gridId, out e) || !(e is IMyCubeGrid)) return "no grid with that id";
                var grid = (IMyCubeGrid)e;
                var f = d.Frame;
                var front = GateDial.ToV(f.F); var up = GateDial.ToV(f.U);
                // where the group will stand: its own frame turned to face out of the gate, centred on the opening
                var group = grid.GetGridGroup(GridLinkTypeEnum.Physical).GetGrids(new List<IMyCubeGrid>());
                var target = MatrixD.CreateWorld(Vector3D.Zero, front, up);
                var inv = MatrixD.Invert(grid.WorldMatrix);
                var corners = new List<GV>(); double ahead = 0;
                foreach (var g in group)
                    foreach (var c in g.LocalAABB.GetCorners())
                    {
                        var local = Vector3D.Transform(Vector3D.Transform((Vector3D)c, g.WorldMatrix), inv);           // in the lead grid's frame
                        var p = Vector3D.TransformNormal(local - (Vector3D)grid.LocalAABB.Center, target);              // turned, about the lead's centre
                        corners.Add(new GV(f.C.X + p.X, f.C.Y + p.Y, f.C.Z + p.Z));
                        ahead = Math.Max(ahead, -Vector3D.Dot(p, front));                                                 // how far it reaches behind its centre
                    }
                // size does not matter (owner, 2026-10-22); on a planet the ship is lifted clear of the ground
                var at = GateDial.ToV(f.C) + front * (8.0 + ahead);
                var planet = Sandbox.Game.Entities.MyGamePruningStructure.GetClosestPlanet(at);
                if (planet != null)
                {
                    var pc = planet.PositionComp.GetPosition();
                    var ph = new double[corners.Count]; var gh = new double[corners.Count];
                    for (int i = 0; i < corners.Count; i++)
                    {
                        var c = GateDial.ToV(corners[i]) - GateDial.ToV(f.C) + at;
                        ph[i] = (c - pc).Length();
                        var probe = c; gh[i] = (planet.GetClosestSurfacePointGlobal(ref probe) - pc).Length();
                    }
                    double lift = GateTransit.Lift(ph, gh, 5.0);
                    if (lift > 0) at += Vector3D.Normalize(at - pc) * lift;
                }
                double radius = grid.WorldAABB.HalfExtents.Length();
                var free = MyAPIGateway.Entities.FindFreePlace(at, (float)Math.Max(2.5, radius), 20, 5, 1f);
                if (free == null || (free.Value - at).Length() > Math.Max(300.0, radius * 3)) return "the space in front of the gate is blocked";
                var wm = MatrixD.CreateWorld(free.Value - Vector3D.TransformNormal((Vector3D)grid.LocalAABB.Center, target), front, up);
                string opened = d.OpenAlone(6.0);
                if (opened != null) return opened;
                grid.Teleport(wm);
                foreach (var g in group) if (g.Physics != null) { g.Physics.LinearVelocity = (Vector3)(front * Math.Max(0f, speed)); g.Physics.AngularVelocity = Vector3.Zero; }
                d.ShowCrossing();
                Log.Info("gate api: '" + grid.CustomName + "' (" + group.Count + " grid(s)) came out of " + d.Address);
                return null;
            }
            catch (Exception e) { Log.Error("gate api: Arrive threw", e); return "error: " + e.GetType().Name; }
        }
    }
}
