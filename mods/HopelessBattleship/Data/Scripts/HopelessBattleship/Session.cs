// Hopeless Battleship -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// SESSION. The server owns the match (Host). Clients send commands; the server sends each player a
// personal view. Save: world storage "match.txt". Chat: /bs help | new | stop | status.
// Probes in the log: "[HopelessBattleship] ..." for every change, refusal and message count.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;

namespace HopelessBattleship
{
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class BsSession : MySessionComponentBase
    {
        public static BsSession Instance;
        public static bool IsServer;
        public Host Host;
        public ViewState Local = new ViewState();
        public string LocalNote = ""; public int LocalNoteRev;
        int m_tick; long m_sentRev = -1; int m_lastBroadcast;
        public int MsgIn, MsgOut;
        const string SaveFile = "match.txt";
        readonly List<IMyPlayer> m_players = new List<IMyPlayer>();

        public override void LoadData()
        {
            Instance = this;
            IsServer = MyAPIGateway.Multiplayer == null || MyAPIGateway.Multiplayer.IsServer;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(Credit.Channel, OnMessage);
            MyAPIGateway.Utilities.MessageEnteredSender += OnChat;
            if (IsServer)
            {
                Host = new Host((int)(Credit.Seed & 0x7fffffff));
                try
                {
                    if (MyAPIGateway.Utilities.FileExistsInWorldStorage(SaveFile, typeof(BsSession)))
                        using (var r = MyAPIGateway.Utilities.ReadFileInWorldStorage(SaveFile, typeof(BsSession)))
                            Credit.Log("match loaded: " + Host.Load(r.ReadToEnd()) + ", phase " + Host.M.Phase);
                }
                catch (Exception e) { Credit.Log("match load failed: " + e.Message); }
                foreach (var m in MyAPIGateway.Session.Mods)
                    if ((m.Name ?? "").IndexOf("HopelessMissile", StringComparison.OrdinalIgnoreCase) >= 0 || (m.FriendlyName ?? "").IndexOf("Hopeless Missile", StringComparison.OrdinalIgnoreCase) >= 0) Host.MissilesAvailable = true;
                Credit.Log("server ready. Hopeless Missile " + (Host.MissilesAvailable ? "found" : "not loaded") + "; channel " + Credit.Channel);
            }
            Credit.Log(Credit.Banner() + " loaded (" + (IsServer ? "server" : "client") + ")");
        }

        protected override void UnloadData()
        {
            try { MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(Credit.Channel, OnMessage); } catch { }
            try { MyAPIGateway.Utilities.MessageEnteredSender -= OnChat; } catch { }
            Touch.Unload();
            Instance = null;
        }

        public override void SaveData()
        {
            if (!IsServer || Host == null) return;
            try { using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(SaveFile, typeof(BsSession))) w.Write(Host.Save()); }
            catch (Exception e) { Credit.Log("match save failed: " + e.Message); }
        }

        public override void UpdateBeforeSimulation()
        {
            m_tick++;
            try { if (!MyAPIGateway.Utilities.IsDedicated) Touch.ClientTick(m_tick); } catch (Exception e) { Credit.Log("touch error: " + e.Message); }
            if (m_tick % 60 == 30 && !MyAPIGateway.Utilities.IsDedicated) try { ArenaGame.ClientTick(Local); } catch (Exception e) { Credit.Log("arena hide error: " + e.Message); }
            if (!IsServer) { if (m_tick == 120) Send(Cmd.Hello, ""); return; }
            if (m_tick % 60 == 0) Touch.ServerTick(m_tick);
            if (m_tick % 10 == 0) Host.Tick(m_tick / 60.0);
            if (m_tick % 10 == 5) try { ArenaGame.ServerTick(Host, m_tick); } catch (Exception e) { Credit.Log("arena error: " + e.Message); }
            if (Host.Rev != m_sentRev || m_tick - m_lastBroadcast > 300) Broadcast();
        }

        // ---------------- server
        void Broadcast()
        {
            m_sentRev = Host.Rev; m_lastBroadcast = m_tick;
            foreach (var l in Host.Log) Credit.Log(l);
            Host.Log.Clear();
            m_players.Clear(); MyAPIGateway.Players.GetPlayers(m_players);
            var me = MyAPIGateway.Session.Player;
            foreach (var p in m_players)
            {
                var v = Host.ViewFor(p.IdentityId).Serialize();
                if (me != null && p.IdentityId == me.IdentityId) { Local = ViewState.Parse(v); continue; }
                MyAPIGateway.Multiplayer.SendMessageTo(Credit.Channel, Pack('V', v), p.SteamUserId); MsgOut++;
            }
            if (me != null && !m_players.Exists(p => p.IdentityId == me.IdentityId)) Local = ViewState.Parse(Host.ViewFor(me.IdentityId).Serialize());
        }

        void ServerCommand(long id, string name, char cmd, string arg, ulong steam)
        {
            if (cmd == Cmd.Guard) { Touch.ServerApply(id, arg == "1", m_tick); return; }
            if (cmd == Cmd.Hello) { m_sentRev = -1; return; }
            string note = Host.Apply(id, name, cmd, arg, m_tick / 60.0);
            if (note == null) return;
            Credit.Log("refused for " + name + " (" + cmd + " " + arg + "): " + note);
            var me = MyAPIGateway.Session.Player;
            if (me != null && me.IdentityId == id) { LocalNote = note; LocalNoteRev++; }
            else if (steam != 0) { MyAPIGateway.Multiplayer.SendMessageTo(Credit.Channel, Pack('T', note), steam); MsgOut++; }
        }

        // ---------------- both
        public void Send(char cmd, string arg)
        {
            var me = MyAPIGateway.Session != null ? MyAPIGateway.Session.Player : null;
            if (me == null) return;
            if (IsServer) { ServerCommand(me.IdentityId, me.DisplayName, cmd, arg, 0); return; }
            MyAPIGateway.Multiplayer.SendMessageToServer(Credit.Channel, Pack(cmd, arg)); MsgOut++;
        }

        public void RequestGuard(bool on) { Send(Cmd.Guard, on ? "1" : "0"); }

        static byte[] Pack(char k, string body) { return Encoding.UTF8.GetBytes(k + (body ?? "")); }

        void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                MsgIn++;
                if (data == null || data.Length == 0) return;
                string s = Encoding.UTF8.GetString(data); char k = s[0]; string body = s.Substring(1);
                if (!IsServer)
                {
                    if (!fromServer) return;
                    if (k == 'V') Local = ViewState.Parse(body);
                    else if (k == 'T') { LocalNote = body; LocalNoteRev++; }
                    return;
                }
                long id = MyAPIGateway.Players.TryGetIdentityId(sender);
                if (id == 0) return;
                string name = "?";
                m_players.Clear(); MyAPIGateway.Players.GetPlayers(m_players, p => p.SteamUserId == sender);
                if (m_players.Count > 0) name = m_players[0].DisplayName;
                ServerCommand(id, name, k, body, sender);
            }
            catch (Exception e) { Credit.Log("message error: " + e.Message); }
        }

        void OnChat(ulong sender, string text, ref bool send)
        {
            if (text == null || !text.StartsWith("/bs", StringComparison.OrdinalIgnoreCase)) return;
            send = false;
            var a = text.Trim().Split(' ');
            string c = a.Length > 1 ? a[1].ToLowerInvariant() : "help";
            switch (c)
            {
                case "new": case "stop": Send(Cmd.NewGame, c); break;
                case "status":
                    MyAPIGateway.Utilities.ShowMessage("Battleship", "phase " + Local.Phase + ", you are " + (Local.MySide == 0 ? "BLUE" : Local.MySide == 1 ? "RED" : "not in a side") + ", rev " + Local.Rev + ", msgs in " + MsgIn + " out " + MsgOut + ", touch clicks " + Touch.Clicks + "; arena: ships spawned " + ArenaGame.Spawned + " failed " + ArenaGame.SpawnFailed + ", markers " + ArenaGame.MarkersMade + ", hidden " + ArenaGame.Hidden + " shown " + ArenaGame.Shown + ", cleared " + ArenaGame.Cleared);
                    break;
                default:
                    MyAPIGateway.Utilities.ShowMessage("Battleship", "LCD app 'Battleship Board'. Name an LCD with [Target] for the target grid. /bs new = new lobby, /bs stop = end the match, /bs status");
                    break;
            }
        }
    }
}
