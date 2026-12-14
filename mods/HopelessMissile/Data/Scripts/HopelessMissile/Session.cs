// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRageMath;

namespace HopelessMissile
{
    /// Session-wide plumbing: network handler, controller registry, terminal setup.
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class MissileSession : MySessionComponentBase
    {
        public static MissileSession Instance;
        public readonly Dictionary<long, MissileController> Controllers = new Dictionary<long, MissileController>();
        public static readonly Guid StorageGuid = new Guid("61025977-39f8-4934-a259-068a9206699c");

        public static bool IsServer { get { return MyAPIGateway.Session == null || MyAPIGateway.Multiplayer == null || MyAPIGateway.Multiplayer.IsServer; } }

        const char MsgSettings = 'S', MsgStatus = 'T', MsgLaunch = 'L', MsgReset = 'R', MsgOperator = 'G', MsgGuard = 'B', MsgRetarget = 'N', MsgBoard = 'P', MsgSelfTest = 'X', MsgConfig = 'C', MsgStats = 'Z';
        public static int Tick { get { return Instance != null ? Instance.m_tick : 0; } }

        public override void LoadData()
        {
            Instance = this;
            Credit.Log(Credit.Banner() + " loading; channel " + Credit.Channel + "; server=" + IsServer);
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(Credit.Channel, OnMessage);
            MyAPIGateway.Utilities.MessageEntered += OnChat;
            if (IsServer) Config.Load();
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(Credit.Channel, OnMessage);
            MyAPIGateway.Utilities.MessageEntered -= OnChat;
            Controllers.Clear();
            MissileTouch.Unload();
            NestMap.Clear();
            Rearm.Clear();
            Board.Clear(); StatusLights.Clear();
            Fx.Clear();
            Markers.Clear();
            TouchScreens.Live.Clear();
            Instance = null;
        }

        // ---------------- submunitions without their own controller (stage 4) ----------------

        class Sub
        {
            public IMyCubeGrid Grid; public List<IMyWarhead> Warheads = new List<IMyWarhead>();
            public VRage.ModAPI.IMyEntity Target; public VRageMath.Vector3D Point;
            public int ArmTick, EndTick; public double Fuse, MinDist = double.MaxValue; public bool Armed; public string Parent;
        }
        readonly List<Sub> m_subs = new List<Sub>();
        int m_tick, m_lastPresses;

        public void AddSubmunition(IMyCubeGrid g, VRage.ModAPI.IMyEntity target, VRageMath.Vector3D point, double safety, double fuse, string parent)
        {
            var s = new Sub { Grid = g, Target = target, Point = point, Fuse = fuse, Parent = parent, ArmTick = m_tick + (int)(safety * 60), EndTick = m_tick + 60 * 300 };
            var blocks = new List<IMySlimBlock>();
            g.GetBlocks(blocks, b => b.FatBlock is Sandbox.ModAPI.IMyWarhead);
            foreach (var b in blocks) { var w = (Sandbox.ModAPI.IMyWarhead)b.FatBlock; w.IsArmed = false; s.Warheads.Add(w); }
            m_subs.Add(s);
            Credit.Log(parent + " submunition '" + g.DisplayName + "' [" + g.EntityId + "]: " + s.Warheads.Count + " warhead(s), arms in " + safety.ToString("0.0") + " s, target " + (target != null ? target.DisplayName : "point"));
        }

        public override void UpdateBeforeSimulation()
        {
            m_tick++;
            if (MyAPIGateway.Utilities != null && !MyAPIGateway.Utilities.IsDedicated)
            {
                try { OperatorClient.Update(m_tick); } catch (Exception e) { if (m_tick % 600 == 0) Credit.Log("operator error: " + e.Message); }
                long tt = Perf.Start(); try { MissileTouch.ClientTick(m_tick); } catch (Exception e) { if (m_tick % 600 == 0) Credit.Log("touch error: " + e.Message); }
                Perf.Stop(Perf.Touch, tt);
                if (m_tick % 3600 == 0 && MissileTouch.Presses != m_lastPresses) { m_lastPresses = MissileTouch.Presses; Credit.Log(MissileTouch.Stats()); }
                try { Markers.Update(m_tick); } catch (Exception e) { if (m_tick % 600 == 0) Credit.Log("markers error: " + e.Message); }
                if (!IsServer && m_tick == 120) MyAPIGateway.Multiplayer.SendMessageToServer(Credit.Channel, Pack(MsgConfig, 0, "?"));   // ask for server settings and stats
            }
            if (IsServer && m_tick == 60) Stats.Publish();
            if (m_tick % 3600 == 0) { var pr = Perf.Report(60, true); if (pr != null) Credit.Log(pr); }
            if (IsServer) MissileTouch.ServerTick(m_tick);
            if (IsServer) Fx.Tick(m_tick);
            if (IsServer && m_tick % 180 == 90) { long t0 = Perf.Start(); try { StatusLights.ServerTick(m_tick); } catch (Exception e) { Credit.Log("status lights error: " + e.Message); } Perf.Stop(Perf.Lights, t0); }
            if (IsServer && m_tick % 60 == 0) { long t0 = Perf.Start(); try { Rearm.ServerTick(m_tick); } catch (Exception e) { Credit.Log("rearm error: " + e.Message); } Perf.Stop(Perf.Rearm, t0); }
            if (!IsServer || m_subs.Count == 0 || m_tick % 10 != 0) return;
            for (int i = m_subs.Count - 1; i >= 0; i--)
            {
                var s = m_subs[i];
                if (!EntitySource.Alive(s.Grid) || m_tick > s.EndTick) { m_subs.RemoveAt(i); continue; }
                if (!s.Armed)
                {
                    if (m_tick < s.ArmTick) { foreach (var w in s.Warheads) if (!w.Closed && w.IsArmed) w.IsArmed = false; continue; }
                    foreach (var w in s.Warheads) if (!w.Closed) w.IsArmed = true;
                    s.Armed = true; Credit.Log(s.Parent + " submunition [" + s.Grid.EntityId + "] ARMED");
                }
                var mb = s.Grid.WorldAABB;
                double d = EntitySource.Alive(s.Target) ? EntitySource.BoxGap(mb, s.Target.WorldAABB) : VRageMath.Vector3D.Distance(mb.Center, s.Point);
                if (d < s.MinDist) s.MinDist = d;
                bool passed = s.MinDist < s.Fuse * 4 && d > s.MinDist + 1;
                if (d <= s.Fuse || passed)
                {
                    int n = 0; foreach (var w in s.Warheads) if (!w.Closed && w.IsFunctional) { w.Detonate(); n++; }
                    Credit.Log(s.Parent + " submunition [" + s.Grid.EntityId + "] detonated " + n + " warhead(s) at " + d.ToString("0.0") + " m" + (passed ? " (closest approach " + s.MinDist.ToString("0.0") + ")" : ""));
                    m_subs.RemoveAt(i);
                }
            }
        }

        // ---------------- outgoing ----------------

        static byte[] Pack(char kind, long id, string body)
        {
            var s = kind + "\n" + id + "\n" + (body ?? "");
            var b = new byte[Encoding.UTF8.GetByteCount(s)];
            Encoding.UTF8.GetBytes(s, 0, s.Length, b, 0);
            return b;
        }

        /// A player changed settings on this machine.
        public void SendSettings(MissileController c)
        {
            if (MyAPIGateway.Multiplayer == null || !MyAPIGateway.Multiplayer.MultiplayerActive) return;
            var data = Pack(MsgSettings, c.Entity.EntityId, c.S.Serialize());
            if (IsServer) MyAPIGateway.Multiplayer.SendMessageToOthers(Credit.Channel, data);
            else MyAPIGateway.Multiplayer.SendMessageToServer(Credit.Channel, data);
        }

        public void SendStatus(MissileController c, string hudWire)
        {
            if (MyAPIGateway.Multiplayer == null || !MyAPIGateway.Multiplayer.MultiplayerActive || !IsServer) return;
            MyAPIGateway.Multiplayer.SendMessageToOthers(Credit.Channel, Pack(MsgStatus, c.Entity.EntityId, hudWire));
        }

        public void RequestLaunch(MissileController c)
        {
            if (IsServer) { c.ServerLaunchCommand(MyAPIGateway.Session.Player != null ? MyAPIGateway.Session.Player.IdentityId : 0); return; }
            MyAPIGateway.Multiplayer.SendMessageToServer(Credit.Channel, Pack(MsgLaunch, c.Entity.EntityId, ""));
        }

        public void RequestSelfTest(MissileController c)
        {
            if (IsServer) { c.ServerSelfTest(); return; }
            MyAPIGateway.Multiplayer.SendMessageToServer(Credit.Channel, Pack(MsgSelfTest, c.Entity.EntityId, ""));
        }

        /// Server: the stats table to every client.
        public void SendStats(string text)
        {
            if (!IsServer || MyAPIGateway.Multiplayer == null || !MyAPIGateway.Multiplayer.MultiplayerActive) return;
            MyAPIGateway.Multiplayer.SendMessageToOthers(Credit.Channel, Pack(MsgStats, 0, text));
        }

        /// Server: a board note (last fire, flight report, parts) to every client.
        public void SendBoard(int kind, long gridId, string text)
        {
            if (!IsServer || MyAPIGateway.Multiplayer == null || !MyAPIGateway.Multiplayer.MultiplayerActive) return;
            MyAPIGateway.Multiplayer.SendMessageToOthers(Credit.Channel, Pack(MsgBoard, gridId, kind + "|" + text));
        }

        /// Mid-course retarget: the flying missile takes its launch ship's current target.
        public void RequestRetarget(MissileController c)
        {
            if (IsServer) { c.ServerRetarget(); return; }
            MyAPIGateway.Multiplayer.SendMessageToServer(Credit.Channel, Pack(MsgRetarget, c.Entity.EntityId, ""));
        }

        public void RequestReset(MissileController c)
        {
            if (IsServer) { c.Reset(); return; }
            MyAPIGateway.Multiplayer.SendMessageToServer(Credit.Channel, Pack(MsgReset, c.Entity.EntityId, ""));
        }

        /// Ask the server to switch this player's tool buttons off (true) or on (false) while touching.
        public void SendGuard(bool block)
        {
            MyAPIGateway.Multiplayer.SendMessageToServer(Credit.Channel, Pack(MsgGuard, 0, block ? "1" : "0"));
        }

        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

        /// TV guidance command from the player looking through the missile's camera.
        public void SendOperator(MissileController c, int kind, Vector3D v, long entityId)
        {
            if (IsServer) { c.OperatorCommand(kind, v, entityId); return; }
            string body = kind + "|" + v.X.ToString("R", Inv) + "|" + v.Y.ToString("R", Inv) + "|" + v.Z.ToString("R", Inv) + "|" + entityId;
            MyAPIGateway.Multiplayer.SendMessageToServer(Credit.Channel, Pack(MsgOperator, c.Entity.EntityId, body));
        }

        static bool ParseOp(string s, out int kind, out Vector3D v, out long id)
        {
            kind = 0; v = Vector3D.Zero; id = 0;
            var f = s.Split('|'); if (f.Length != 5) return false;
            double x, y, z;
            if (!int.TryParse(f[0], out kind) || !double.TryParse(f[1], System.Globalization.NumberStyles.Float, Inv, out x) || !double.TryParse(f[2], System.Globalization.NumberStyles.Float, Inv, out y)
                || !double.TryParse(f[3], System.Globalization.NumberStyles.Float, Inv, out z) || !long.TryParse(f[4], out id)) return false;
            if (double.IsNaN(x + y + z) || double.IsInfinity(x + y + z)) return false;
            v = new Vector3D(x, y, z); return true;
        }

        void OnChat(string text, ref bool send)
        {
            if (text == null || !text.StartsWith("/hm", StringComparison.OrdinalIgnoreCase)) return;
            send = false;
            if (text.Trim().Equals("/hm cam", StringComparison.OrdinalIgnoreCase)) OperatorClient.CycleCamera();
            else if (text.Trim().Equals("/hm perf", StringComparison.OrdinalIgnoreCase)) { var pr = Perf.Report(Math.Max(1, (m_tick % 3600) / 60.0), false) ?? "perf: nothing measured yet"; MyAPIGateway.Utilities.ShowMessage("HopelessMissile", pr); Credit.Log(pr); }
            else if (text.Trim().Equals("/hm markers", StringComparison.OrdinalIgnoreCase)) { Markers.On = !Markers.On; MyAPIGateway.Utilities.ShowMessage("HopelessMissile", "HUD markers for your missiles " + (Markers.On ? "ON" : "OFF")); }
            else if (text.Trim().Equals("/hm reload", StringComparison.OrdinalIgnoreCase))
            {
                if (!IsServer) MyAPIGateway.Utilities.ShowMessage("HopelessMissile", "/hm reload works on the server (single player or the host)");
                else if (MyAPIGateway.Session.Player != null && !MyAPIGateway.Session.IsUserAdmin(MyAPIGateway.Session.Player.SteamUserId)) MyAPIGateway.Utilities.ShowMessage("HopelessMissile", "admins only");
                else { Config.Load(); if (MyAPIGateway.Multiplayer.MultiplayerActive) MyAPIGateway.Multiplayer.SendMessageToOthers(Credit.Channel, Pack(MsgConfig, 0, Config.Serialize())); MyAPIGateway.Utilities.ShowMessage("HopelessMissile", "server settings reloaded: " + Config.Serialize().Replace('\n', ' ')); }
            }
            else if (text.Trim().Equals("/hm touch", StringComparison.OrdinalIgnoreCase)) { var st = MissileTouch.Stats() + ", screens " + TouchScreens.Live.Count; MyAPIGateway.Utilities.ShowMessage("HopelessMissile", st); Credit.Log(st); }
            else MyAPIGateway.Utilities.ShowMessage("HopelessMissile", "/hm cam - next missile camera | /hm touch - touch counters | /hm perf - performance | /hm markers - HUD markers on/off | /hm reload - server settings (admin)");
        }

        // ---------------- incoming ----------------

        void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                var s = Encoding.UTF8.GetString(data, 0, data.Length);
                int a = s.IndexOf('\n'); if (a < 1) return;
                int b = s.IndexOf('\n', a + 1); if (b < 0) return;
                char kind = s[0];
                long id; if (!long.TryParse(s.Substring(a + 1, b - a - 1), out id)) return;
                string body = s.Substring(b + 1);
                if (kind == MsgGuard) { if (IsServer && !fromServer) MissileTouch.ServerRequest(sender, body == "1"); return; }
                if (kind == MsgConfig)
                {
                    if (IsServer && !fromServer) { MyAPIGateway.Multiplayer.SendMessageTo(Credit.Channel, Pack(MsgConfig, 0, Config.Serialize()), sender); MyAPIGateway.Multiplayer.SendMessageTo(Credit.Channel, Pack(MsgStats, 0, Stats.ClientText), sender); }
                    else if (!IsServer && fromServer) { Config.Parse(body); Config.FromServer = true; Credit.Log("server settings received: " + body.Replace('\n', ' ')); }
                    return;
                }
                if (kind == MsgStats) { if (!IsServer && fromServer) Stats.ClientText = body; return; }
                if (kind == MsgBoard) { if (!IsServer && fromServer && body.Length > 2 && body[0] >= '0' && body[0] <= '2') Board.Put(body[0] - '0', id, body.Substring(2), true); return; }
                MissileController c;
                if (!Controllers.TryGetValue(id, out c)) return;

                if (IsServer && !fromServer)
                {
                    if (!SenderMayUse(sender, c)) { Credit.Log("rejected message from " + sender + " for " + id + ": no access"); return; }
                    if (kind == MsgSettings)
                    {
                        // with "who may fire" set to owner or faction, the same rule guards the settings; only the owner changes the rule
                        long who = MyAPIGateway.Players.TryGetIdentityId(sender); string deny;
                        var ns = Settings.Parse(body); bool refused = false;
                        if (!FriendlyGuard.MayFire(c, who, out deny)) { Credit.Log("settings change for " + id + " refused: " + deny); ns = c.S; refused = true; }
                        else if (ns.Access != c.S.Access && who != c.Block.OwnerId) { Credit.Log("settings change for " + id + ": only the owner sets who may fire"); ns.Access = c.S.Access; refused = true; }
                        c.ApplySettings(ns, false);
                        MyAPIGateway.Multiplayer.SendMessageToOthers(Credit.Channel, Pack(MsgSettings, id, c.S.Serialize()));
                        if (refused) MyAPIGateway.Multiplayer.SendMessageTo(Credit.Channel, Pack(MsgSettings, id, c.S.Serialize()), sender);   // put the sender's copy back
                    }
                    else if (kind == MsgLaunch) c.ServerLaunchCommand(MyAPIGateway.Players.TryGetIdentityId(sender));
                    else if (kind == MsgSelfTest) c.ServerSelfTest();
                    else if (kind == MsgReset) c.Reset();
                    else if (kind == MsgRetarget) c.ServerRetarget();
                    else if (kind == MsgOperator) { int k; Vector3D v; long eid; if (ParseOp(body, out k, out v, out eid)) c.OperatorCommand(k, v, eid); }
                }
                else if (!IsServer && fromServer)
                {
                    if (kind == MsgSettings) c.ApplySettings(Settings.Parse(body), false);
                    else if (kind == MsgStatus) c.ClientStatus(body);
                }
            }
            catch (Exception e) { Credit.Log("message error: " + e); }
        }

        static readonly List<IMyPlayer> s_players = new List<IMyPlayer>();
        static bool SenderMayUse(ulong steamId, MissileController c)
        {
            s_players.Clear();
            MyAPIGateway.Players.GetPlayers(s_players, p => p.SteamUserId == steamId);
            if (s_players.Count == 0) return false;
            return c.Block.HasPlayerAccess(s_players[0].IdentityId);
        }
    }
}
