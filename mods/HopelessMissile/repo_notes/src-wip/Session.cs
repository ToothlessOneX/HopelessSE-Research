// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;

namespace HopelessMissile
{
    /// Session-wide plumbing: network handler, controller registry, terminal setup.
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class MissileSession : MySessionComponentBase
    {
        public static MissileSession Instance;
        public readonly Dictionary<long, MissileController> Controllers = new Dictionary<long, MissileController>();
        public static readonly Guid StorageGuid = new Guid("61025977-39f8-4934-a259-068a9206699c");

        public static bool IsServer { get { return MyAPIGateway.Session == null || MyAPIGateway.Multiplayer == null || MyAPIGateway.Multiplayer.IsServer; } }

        const char MsgSettings = 'S', MsgStatus = 'T', MsgLaunch = 'L';

        public override void LoadData()
        {
            Instance = this;
            Credit.Log(Credit.Banner() + " loading; channel " + Credit.Channel + "; server=" + IsServer);
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(Credit.Channel, OnMessage);
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(Credit.Channel, OnMessage);
            Controllers.Clear();
            Instance = null;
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

        public void SendStatus(MissileController c)
        {
            if (MyAPIGateway.Multiplayer == null || !MyAPIGateway.Multiplayer.MultiplayerActive || !IsServer) return;
            MyAPIGateway.Multiplayer.SendMessageToOthers(Credit.Channel, Pack(MsgStatus, c.Entity.EntityId, c.StatusText));
        }

        public void RequestLaunch(MissileController c)
        {
            if (IsServer) { c.ServerLaunchCommand(); return; }
            MyAPIGateway.Multiplayer.SendMessageToServer(Credit.Channel, Pack(MsgLaunch, c.Entity.EntityId, ""));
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
                MissileController c;
                if (!Controllers.TryGetValue(id, out c)) return;

                if (IsServer && !fromServer)
                {
                    if (!SenderMayUse(sender, c)) { Credit.Log("rejected message from " + sender + " for " + id + ": no access"); return; }
                    if (kind == MsgSettings) { c.ApplySettings(Settings.Parse(body), false); MyAPIGateway.Multiplayer.SendMessageToOthers(Credit.Channel, Pack(MsgSettings, id, c.S.Serialize())); }
                    else if (kind == MsgLaunch) c.ServerLaunchCommand();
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
