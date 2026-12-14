using System;
using System.Collections.Generic;
using ProtoBuf;
using VRageMath;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Wire protocol.
    //
    //  Deliberately tiny. Two kinds of message, a version int, a string.
    //  Everything a command needs fits in text; anything that does not
    //  fit in text does not belong on the wire in v1.
    //
    //  NOTE ON NetId: 47821 is arbitrary. Handler IDs are a global
    //  namespace shared with every other mod on the server - a collision
    //  means two mods eat each other's packets. If you ever see garbage
    //  deserialization on a heavily modded server, change this first.
    // ==================================================================

    public enum PacketKind
    {
        Command = 1,    // client -> server
        Response = 2,   // server -> client

        /// <summary>
        /// One NPC round, server -> every client, so that it is SEEN.
        ///
        /// This is the only packet in the protocol carrying something
        /// other than text, and it exists because of a specific failure
        /// mode. Damage is applied server-side; tracers and gunshots are
        /// drawn client-side. On a dedicated server there is no player at
        /// the keyboard, so without this a player under fire loses health
        /// with nothing visible or audible happening - the mod would be
        /// shooting them from inside a locked room.
        /// </summary>
        Shot = 3
    }

    [ProtoContract]
    public class NetPacket
    {
        public const int CurrentVersion = 1;

        [ProtoMember(1)] public int Version;
        [ProtoMember(2)] public PacketKind Kind;
        [ProtoMember(3)] public string Text;

        // Shot only. Zero on every other kind, which costs nothing on the
        // wire - protobuf does not send default values.
        [ProtoMember(4)] public long ShooterId;
        [ProtoMember(5)] public double FromX;
        [ProtoMember(6)] public double FromY;
        [ProtoMember(7)] public double FromZ;
        [ProtoMember(8)] public double ToX;
        [ProtoMember(9)] public double ToY;
        [ProtoMember(10)] public double ToZ;

        // Note the absence of a sender field. The client does not get to
        // tell us who it is - the secure handler hands us the SteamID from
        // the transport layer and we resolve identity server-side. Anything
        // self-reported is an authority bypass waiting to happen.

        public NetPacket() { }

        public NetPacket(PacketKind kind, string text)
        {
            Version = CurrentVersion;
            Kind = kind;
            Text = text;
        }

        public static NetPacket ForShot(long shooterId,
                                        double fx, double fy, double fz,
                                        double tx, double ty, double tz)
        {
            return new NetPacket
            {
                Version = CurrentVersion,
                Kind = PacketKind.Shot,
                Text = "",
                ShooterId = shooterId,
                FromX = fx, FromY = fy, FromZ = fz,
                ToX = tx, ToY = ty, ToZ = tz
            };
        }
    }

    public static class Net
    {
        public const ushort NetId = 47821;

        private static bool _registered;
        private static Action<ulong, string> _commandReceiver;
        private static readonly Action<ushort, byte[], ulong, bool> _handler = OnMessage;

        /// <summary>Register on both sides. commandReceiver is server-side only.</summary>
        public static bool Register(Action<ulong, string> commandReceiver)
        {
            if (_registered) return true;
            _commandReceiver = commandReceiver;
            _registered = GameBridge.RegisterHandler(NetId, _handler);

            if (_registered && GameBridge.IsServer)
            {
                // Lets GameBridge.NotifyPlayer reach remote players without
                // knowing anything about NetPacket.
                GameBridge.RemoteNotifier = SendResponse;
            }
            return _registered;
        }

        public static void Unregister()
        {
            if (!_registered) return;
            GameBridge.UnregisterHandler(NetId, _handler);
            GameBridge.RemoteNotifier = null;
            _commandReceiver = null;
            _registered = false;
        }

        private static void OnMessage(ushort id, byte[] data, ulong senderSteamId, bool fromServer)
        {
            NetPacket packet;
            if (!GameBridge.TryDeserialize(data, out packet) || packet == null)
            {
                GameBridge.Log(LogLevel.Warn, "Dropped malformed packet from " + senderSteamId);
                return;
            }

            if (packet.Version != NetPacket.CurrentVersion)
            {
                GameBridge.Log(LogLevel.Warn, string.Format(
                    "Version mismatch from {0}: got {1}, expect {2}. Dropped.",
                    senderSteamId, packet.Version, NetPacket.CurrentVersion));
                return;
            }

            try
            {
                switch (packet.Kind)
                {
                    case PacketKind.Command:
                        // Only the server acts on commands. A client receiving
                        // one means someone is confused or probing; ignore it.
                        if (!GameBridge.IsServer) return;
                        if (_commandReceiver != null)
                            _commandReceiver(senderSteamId, packet.Text);
                        break;

                    case PacketKind.Response:
                        // Only trust responses that actually came from the server.
                        if (!fromServer) return;

                        // A Rich HUD page that asked for this takes it, and
                        // chat is skipped - a panel refreshing every couple
                        // of seconds must not also shout into chat. Nothing
                        // is claimed unless a page is actually waiting.
                        if (HudTerminal.Offer(packet.Text)) break;

                        GameBridge.ShowLocalChat("HopelessEnc", packet.Text);
                        break;

                    case PacketKind.Shot:
                        // Same rule: a client that can forge gunfire can
                        // make every other client see shots that were never
                        // fired. Nothing here applies damage - it is purely
                        // a line and a sound - but a fake muzzle flash next
                        // to a player is still a lie the mod would be
                        // telling on someone else's behalf.
                        if (!fromServer) return;
                        GameBridge.DrawShotById(
                            packet.ShooterId,
                            new Vector3D(packet.FromX, packet.FromY, packet.FromZ),
                            new Vector3D(packet.ToX, packet.ToY, packet.ToZ));
                        break;
                }
            }
            catch (Exception e)
            {
                GameBridge.Log(LogLevel.Error, "Packet handling threw: " + e.Message);
            }
        }

        public static void SendCommand(string text)
        {
            var bytes = GameBridge.Serialize(new NetPacket(PacketKind.Command, text));
            if (bytes != null) GameBridge.SendToServer(NetId, bytes);
        }

        public static void SendResponse(ulong steamId, string text)
        {
            var bytes = GameBridge.Serialize(new NetPacket(PacketKind.Response, text));
            if (bytes != null) GameBridge.SendToPlayer(NetId, bytes, steamId);
        }

        /// <summary>
        /// Tell every client about one round. Server only, and silently
        /// nothing in single player, where the shot has already been drawn
        /// locally by the machine that fired it.
        /// </summary>
        public static void SendShot(long shooterId, Vector3D from, Vector3D to)
        {
            if (!_registered || !GameBridge.IsServer) return;
            if (!GameBridge.MultiplayerActive) return;

            var bytes = GameBridge.Serialize(NetPacket.ForShot(
                shooterId, from.X, from.Y, from.Z, to.X, to.Y, to.Z));
            if (bytes != null) GameBridge.SendToAll(NetId, bytes);
        }
    }
}
