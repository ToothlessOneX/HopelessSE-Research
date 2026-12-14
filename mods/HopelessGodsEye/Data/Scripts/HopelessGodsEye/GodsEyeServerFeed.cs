// CONTACTS FOR MULTIPLAYER CLIENTS (mod, server side).
//
// A client only has what the server streams to it (sync distance). Every two
// seconds the server sends each connected player the ships, stations and
// engineers within RangeM of them, nearest first (up to ContactWire.MaxContacts),
// with the relation worked out for that player and the owner's faction tag.
// The God's Eye PLUGIN on the client merges them into its screens. Players
// without the plugin have no handler and the message is dropped.
// The host's own player is skipped: the host already has everything.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessGodsEye
{
    public static class ServerFeed
    {
        public const double RangeM = 50000;
        public const int EveryTicks = 120;
        static readonly List<IMyPlayer> s_players = new List<IMyPlayer>();
        static readonly List<WireContact> s_list = new List<WireContact>();
        static readonly List<double> s_dist = new List<double>();
        public static int Sent, Bytes, Failures;

        public static void Tick(int tick)
        {
            if (tick % EveryTicks != 7) return;
            var mp = MyAPIGateway.Multiplayer;
            if (mp == null || !mp.MultiplayerActive || !mp.IsServer) return;
            try
            {
                // A dedicated server draws no screens, so nothing else keeps its scan fresh.
                if (MyAPIGateway.Utilities.IsDedicated) Scanner.Scan();
                s_players.Clear();
                MyAPIGateway.Players.GetPlayers(s_players);
                double now = MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds;
                foreach (var p in s_players)
                {
                    if (p == null || p.IsBot || p.SteamUserId == 0 || p.SteamUserId == mp.MyId) continue;
                    IMyEntity at = p.Controller != null && p.Controller.ControlledEntity != null ? p.Controller.ControlledEntity.Entity : p.Character;
                    if (at == null) continue;
                    Vector3D c = at.GetPosition();
                    Build(c, p.IdentityId);
                    var bytes = ContactWire.Encode(s_list, now);
                    mp.SendMessageTo(ContactWire.Channel, bytes, p.SteamUserId, true);
                    Sent++; Bytes += bytes.Length;
                }
            }
            catch (Exception e)
            {
                Failures++;
                if (Failures <= 3) Credit.Log("server contacts failed (logged 3 times at most): " + e.Message);
            }
        }

        static void Build(Vector3D center, long viewer)
        {
            s_list.Clear(); s_dist.Clear();
            var items = Scanner.Items;
            for (int i = 0; i < items.Count; i++)
            {
                var t = items[i];
                if (t.Kind != ContactKind.Ship && t.Kind != ContactKind.Station && t.Kind != ContactKind.Character) continue;
                var e = t.Entity;
                if (e == null || e.MarkedForClose || e.Closed) continue;
                Vector3D pos = e.GetPosition();
                double d = Vector3D.Distance(pos, center);
                if (d > RangeM) continue;
                Vector3 v = e.Physics != null ? (Vector3)e.Physics.LinearVelocity : Vector3.Zero;
                string tag = "";
                try { var f = t.OwnerId != 0 ? MyAPIGateway.Session.Factions.TryGetPlayerFaction(t.OwnerId) : null; if (f != null) tag = f.Tag ?? ""; } catch { }
                var w = new WireContact
                {
                    Id = e.EntityId, Kind = t.Kind, Rel = Scanner.RelationOf(viewer, t.OwnerId), Large = t.Large,
                    Name = t.Name, FactionTag = tag, Position = new V3(pos.X, pos.Y, pos.Z), Velocity = new V3(v.X, v.Y, v.Z), Radius = t.Radius
                };
                // Keep the nearest: insert sorted, drop the farthest past the cap.
                int k = s_dist.Count;
                while (k > 0 && s_dist[k - 1] > d) k--;
                if (k >= ContactWire.MaxContacts) continue;
                s_dist.Insert(k, d); s_list.Insert(k, w);
                if (s_list.Count > ContactWire.MaxContacts) { s_list.RemoveAt(s_list.Count - 1); s_dist.RemoveAt(s_dist.Count - 1); }
            }
        }
    }
}
