// ORDERS OUT OF THE SCREEN (mod): route GPS, route FLY, and the alarm output.
//
//   GPS    one marker per route point, "GE Route <n>", for the local player
//          (MyAPIGateway.Session.GPS). Done on the player's own machine.
//   FLY    the first working remote control on the screen's own grid gets the
//          route points as autopilot waypoints, one way, and autopilot on.
//   ALARM  Alarm=<name> names a block or a block group on the screen's ship.
//          When the alarm rises, lights and switchable blocks go on, timers are
//          triggered, sound blocks play; when it clears they go off and stop.
//
// FLY and ALARM change blocks, so the SERVER does them: in single player and on
// the host directly; a multiplayer client sends the order on channel 39519 and
// the server checks who sent it (the sender must have access to the screen and
// to the remote control) before it changes anything.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRageMath;

namespace HopelessGodsEye
{
    public static class Orders
    {
        public const ushort Channel = 39519;
        const byte Version = 1, KindFly = 1, KindAlarm = 2;
        static bool s_handler;
        public static int GpsMade, Flights, AlarmsOn, AlarmsOff, Sent, Received, Refused, Failures;

        public static void Load()
        {
            try
            {
                if (MyAPIGateway.Multiplayer != null) { MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(Channel, OnMessage); s_handler = true; }
            }
            catch (Exception e) { Credit.Log("orders: could not register the message handler: " + e.Message); }
        }

        public static void Unload()
        {
            try { if (s_handler) MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(Channel, OnMessage); } catch { }
            s_handler = false;
        }

        static bool IsServer { get { return MyAPIGateway.Multiplayer == null || MyAPIGateway.Multiplayer.IsServer; } }
        static long LocalIdentity { get { var p = MyAPIGateway.Session.Player; return p != null ? p.IdentityId : 0; } }

        // ---- GPS: on this machine ----
        public static string ToGps(List<V3> route, string from)
        {
            try
            {
                var player = MyAPIGateway.Session.Player;
                if (player == null) return "no player for gps";
                int n = 0;
                for (int i = 0; i < route.Count; i++)
                {
                    var p = route[i];
                    var gps = MyAPIGateway.Session.GPS.Create("GE Route " + (i + 1), "God's Eye route from " + from, new Vector3D(p.X, p.Y, p.Z), true, false);
                    MyAPIGateway.Session.GPS.AddGps(player.IdentityId, gps);
                    n++;
                }
                GpsMade += n;
                Credit.Log("route: " + n + " gps markers made");
                return n + " gps markers made";
            }
            catch (Exception e) { Failures++; Credit.Log("route: gps failed: " + e.Message); return "gps failed: " + e.Message; }
        }

        // ---- FLY ----
        public static string Fly(IMyCubeBlock screen, List<V3> route)
        {
            if (screen == null || route.Count == 0) return "nothing to fly";
            if (IsServer) return FlyNow(screen, route, LocalIdentity);
            var b = new List<byte> { Version, KindFly };
            PutLong(b, screen.EntityId);
            int n = Math.Min(route.Count, 64);
            b.Add((byte)n);
            for (int i = 0; i < n; i++) { PutLong(b, Mm(route[i].X)); PutLong(b, Mm(route[i].Y)); PutLong(b, Mm(route[i].Z)); }
            return Send(b, "autopilot asked of the server");
        }

        static string FlyNow(IMyCubeBlock screen, List<V3> route, long identity)
        {
            try
            {
                var grid = screen.CubeGrid;
                if (grid == null) return "nothing to fly";
                var gts = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                if (gts == null) return "no terminal system";
                var rcs = new List<Sandbox.ModAPI.Ingame.IMyRemoteControl>();
                gts.GetBlocksOfType(rcs, r => r.IsFunctional && r.IsWorking && (identity == 0 || r.HasPlayerAccess(identity, MyRelationsBetweenPlayerAndBlock.NoOwnership)));
                if (rcs.Count == 0) return "no working remote control on this ship that you may use";
                var rc = rcs[0];
                rc.ClearWaypoints();
                for (int i = 0; i < route.Count; i++) rc.AddWaypoint(new Vector3D(route[i].X, route[i].Y, route[i].Z), "GE Route " + (i + 1));
                rc.FlightMode = Sandbox.ModAPI.Ingame.FlightMode.OneWay;
                rc.SetAutoPilotEnabled(true);
                Flights++;
                Credit.Log("route: " + route.Count + " waypoints to remote control '" + rc.CustomName + "', autopilot on");
                return "autopilot on: " + EyeSettings.Clip(rc.CustomName, 16).ToLowerInvariant();
            }
            catch (Exception e) { Failures++; Credit.Log("route: autopilot failed: " + e.Message); return "autopilot failed: " + e.Message; }
        }

        // ---- ALARM ----
        public static string Alarm(IMyCubeBlock screen, string name, bool on)
        {
            if (screen == null || string.IsNullOrEmpty(name)) return "";
            if (IsServer) return AlarmNow(screen, name, on);
            var b = new List<byte> { Version, KindAlarm };
            PutLong(b, screen.EntityId);
            b.Add((byte)(on ? 1 : 0));
            var nb = Encoding.UTF8.GetBytes(name.Length > 100 ? name.Substring(0, 100) : name);
            b.Add((byte)nb.Length);
            b.AddRange(nb);
            return Send(b, "alarm " + (on ? "on" : "off") + " asked of the server");
        }

        static string AlarmNow(IMyCubeBlock screen, string name, bool on)
        {
            try
            {
                var grid = screen.CubeGrid;
                if (grid == null) return "";
                var gts = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
                if (gts == null) return "alarm: no terminal system";
                var list = new List<Sandbox.ModAPI.Ingame.IMyTerminalBlock>();
                var group = gts.GetBlockGroupWithName(name);
                if (group != null) group.GetBlocks(list);
                else gts.SearchBlocksOfName(name, list, x => string.Equals(x.CustomName, name, StringComparison.OrdinalIgnoreCase));
                if (list.Count == 0) return "alarm: no block or group '" + name + "'";
                foreach (var x in list)
                {
                    var timer = x as SpaceEngineers.Game.ModAPI.Ingame.IMyTimerBlock;
                    var sound = x as SpaceEngineers.Game.ModAPI.Ingame.IMySoundBlock;
                    if (timer != null) { if (on) timer.Trigger(); continue; }
                    if (sound != null) { if (on) sound.Play(); else sound.Stop(); continue; }
                    var fb = x as Sandbox.ModAPI.Ingame.IMyFunctionalBlock;
                    if (fb != null) fb.Enabled = on;
                }
                if (on) AlarmsOn++; else AlarmsOff++;
                Credit.Log("alarm " + (on ? "on" : "off") + ": " + list.Count + " block(s) in '" + name + "'");
                return "alarm " + (on ? "on" : "off") + ": " + list.Count + " block(s)";
            }
            catch (Exception e) { Failures++; Credit.Log("alarm: could not switch '" + name + "': " + e.Message); return "alarm failed"; }
        }

        // ---- wire ----
        static string Send(List<byte> b, string ok)
        {
            try { MyAPIGateway.Multiplayer.SendMessageToServer(Channel, b.ToArray(), true); Sent++; return ok; }
            catch (Exception e) { Failures++; return "could not send: " + e.Message; }
        }

        static void OnMessage(ushort channel, byte[] d, ulong sender, bool fromServer)
        {
            try
            {
                if (!IsServer) return;
                Received++;
                if (d == null || d.Length < 10 || d[0] != Version) { Refused++; return; }
                long identity = MyAPIGateway.Players.TryGetIdentityId(sender);
                int at = 2;
                long screenId = GetLong(d, ref at);
                var screen = MyAPIGateway.Entities.GetEntityById(screenId) as Sandbox.ModAPI.IMyTerminalBlock;
                if (identity == 0 || screen == null || !screen.HasPlayerAccess(identity, MyRelationsBetweenPlayerAndBlock.NoOwnership)) { Refused++; Credit.Log("orders: refused an order from " + sender + " (no access to the screen)"); return; }
                if (d[1] == KindFly)
                {
                    int n = d[at++];
                    if (d.Length != at + n * 24) { Refused++; return; }
                    var route = new List<V3>();
                    for (int i = 0; i < n; i++) { double x = GetLong(d, ref at) / 1000.0, y = GetLong(d, ref at) / 1000.0, z = GetLong(d, ref at) / 1000.0; route.Add(new V3(x, y, z)); }
                    FlyNow(screen, route, identity);
                }
                else if (d[1] == KindAlarm)
                {
                    bool on = d[at++] == 1;
                    int len = d[at++];
                    if (d.Length != at + len) { Refused++; return; }
                    AlarmNow(screen, Encoding.UTF8.GetString(d, at, len), on);
                }
                else Refused++;
            }
            catch (Exception e) { Refused++; Credit.Log("orders: bad message: " + e.Message); }
        }

        static long Mm(double v) { return (long)Math.Round(v * 1000.0); }
        static void PutLong(List<byte> b, long v) { for (int i = 0; i < 8; i++) b.Add((byte)((ulong)v >> (8 * i))); }
        static long GetLong(byte[] d, ref int at) { ulong v = 0; for (int i = 0; i < 8; i++) v |= (ulong)d[at + i] << (8 * i); at += 8; return (long)v; }
    }
}
