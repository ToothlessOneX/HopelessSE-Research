using System;
using System.Collections.Generic;
using ProtoBuf;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;

namespace ProceduralSystems
{
    /// <summary>
    /// What a message is. Sent explicitly, because it cannot be inferred.
    ///
    /// The four message types used to be four separate ProtoContracts sent on
    /// one channel, and the receiver worked out which was which by trying to
    /// deserialise each in turn and seeing which "succeeded". Protobuf makes
    /// that impossible: the wire format carries field NUMBERS and WIRE TYPES,
    /// not names or a schema, and unknown fields are skipped rather than
    /// rejected. So:
    ///
    ///   CommandRequest {ulong @1, string @2} parses perfectly as
    ///   LayoutRequest {ulong @1} -- field 2 is simply ignored, and the
    ///   RequesterSteamId comes out non-zero. Every command a client sent was
    ///   answered with a layout push and never executed.
    ///
    ///   LayoutResponse {SystemLayout @1} parses as CommandReply {string @1} --
    ///   both are field 1, wire type 2, so the layout's bytes were handed to
    ///   UTF8.GetString, which does not throw. Clients printed the layout to
    ///   chat as mojibake and never received it.
    ///
    /// The result was that multiplayer did not work at all: no markers on
    /// clients, no working commands, garbage in chat. A single explicit tag
    /// removes the guesswork.
    /// </summary>
    public enum MsgKind
    {
        None = 0,
        LayoutRequest = 1,
        LayoutResponse = 2,
        Command = 3,
        Reply = 4,

        /// <summary>
        /// Server -> one client: where that client's own faction is.
        ///
        /// Per recipient, never broadcast. What a client is sent is public,
        /// because a client can be modified, so the filtering that keeps one
        /// faction's positions away from another has to happen before the
        /// message is built rather than after it arrives.
        /// </summary>
        FleetPositions = 5,

        /// <summary>
        /// The "Show the system map" tick on a Console Block.
        ///
        /// Client -> server it is a REQUEST: the client that ticked the box is
        /// asking. Server -> client it is the ANSWER, and it goes to everybody,
        /// because the flag lives on the block and the block is shared.
        ///
        /// It has to travel. MyModStorageComponent replicates when the entity
        /// first streams to a client, which covers joining and reloading, but a
        /// change made at run time does not replicate on its own. Without this
        /// message a client's tick would light a hologram for that one player,
        /// vanish on relog because the server never learned of it, and never be
        /// saved.
        /// </summary>
        ConsoleMap = 6,
    }

    /// <summary>
    /// One message type on the channel, with a tag that says what it is.
    ///
    /// One envelope rather than four contracts: with four, nothing stops a
    /// future contract being wire-compatible with an existing one again, and
    /// the failure is silent both times.
    /// </summary>
    [ProtoContract]
    public class Envelope
    {
        [ProtoMember(1)] public int Kind;
        [ProtoMember(2)] public ulong SteamId;
        [ProtoMember(3)] public string Text;
        [ProtoMember(4)] public SystemLayout Layout;

        /// <summary>
        /// Faction positions, for MsgKind.FleetPositions.
        ///
        /// ProtoMember 5, which was free: 1 to 4 are Kind, SteamId, Text and
        /// Layout. Reusing a number here would decode one message type's bytes
        /// into another's field, which is exactly the class of bug the Kind tag
        /// above exists to prevent.
        /// </summary>
        [ProtoMember(5)] public List<FleetMember> Fleet;

        /// <summary>Which block, for MsgKind.ConsoleMap. 6 and 7 were free.</summary>
        [ProtoMember(6)] public long EntityId;

        /// <summary>On or off, for MsgKind.ConsoleMap.</summary>
        [ProtoMember(7)] public bool Flag;
    }

    /// <summary>
    /// Client/server messaging for the layout.
    ///
    /// Design rule: the server is the only authority. Clients never generate,
    /// never spawn, never persist. They ask once, receive the layout, and use
    /// it purely to draw GPS markers. This is what makes desync impossible --
    /// there is no second copy of the generator that could disagree.
    ///
    /// Lifetime rule: whatever Register() hooks, Unregister() must unhook. A
    /// message handler left registered against a disposed session is a
    /// textbook cause of the NullReferenceException-on-unload that aborts
    /// MySession.UnloadDataComponents() and corrupts the next world load.
    /// </summary>
    public class Net
    {
        /// <summary>
        /// Arbitrary channel id. MUST NOT collide with another mod in the
        /// world. If you see cross-talk, change it -- there is no registry,
        /// so picking an unusual number is the whole mitigation.
        /// </summary>
        public const ushort ChannelId = 51947;

        private readonly Func<SystemLayout> _getLayout;
        private readonly Action<SystemLayout> _onLayoutReceived;
        private CommandHandler _commands;

        private bool _registered;
        private bool _disposed;
        private int _serverTick;
        private const int MaxMessageBytes = 4 * 1024 * 1024;
        private const int MaxCommandCharacters = 512;
        private readonly Dictionary<ulong, int> _lastLayoutRequest = new Dictionary<ulong, int>();
        private readonly Dictionary<ulong, int> _lastCommand = new Dictionary<ulong, int>();
        private readonly Dictionary<ulong, int> _lastConsoleMap = new Dictionary<ulong, int>();
        private readonly Dictionary<ulong, ulong> _lastFleetSig = new Dictionary<ulong, ulong>();
        private readonly List<IMyPlayer> _playersBuffer = new List<IMyPlayer>();

        public Net(Func<SystemLayout> getLayout, Action<SystemLayout> onLayoutReceived)
        {
            _getLayout = getLayout;
            _onLayoutReceived = onLayoutReceived;
        }

        public void SetCommandHandler(CommandHandler handler)
        {
            _commands = handler;
        }

        public void Register()
        {
            if (_registered) return;

            try
            {
                MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(ChannelId, OnMessage);
                _registered = true;
                Log.Debug("Net handler registered on channel " + ChannelId);
            }
            catch (Exception ex)
            {
                Log.Error("Failed to register net handler", ex);
            }
        }

        /// <summary>
        /// Idempotent and exception-proof. Called from UnloadData, where
        /// throwing is not an option.
        /// </summary>
        public void Unregister()
        {
            _disposed = true;
            _lastLayoutRequest.Clear();
            _lastCommand.Clear();
            _lastConsoleMap.Clear();
            _lastFleetSig.Clear();
            _playersBuffer.Clear();

            if (!_registered) return;

            try
            {
                MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(ChannelId, OnMessage);
                Log.Debug("Net handler unregistered");
            }
            catch (Exception ex)
            {
                Log.Error("Failed to unregister net handler", ex);
            }
            finally
            {
                _registered = false;
            }
        }

        /// <summary>Advance server-side request cooldowns from the session tick.</summary>
        public void AdvanceTick()
        {
            unchecked { _serverTick++; }
            if (_serverTick % 600 != 0) return;
            Prune(_lastLayoutRequest, _serverTick);
            Prune(_lastCommand, _serverTick);
            Prune(_lastConsoleMap, _serverTick);
        }

        private bool Admit(Dictionary<ulong, int> lastBySender, ulong sender, int cooldownTicks)
        {
            int last;
            if (lastBySender.TryGetValue(sender, out last) &&
                unchecked(_serverTick - last) < cooldownTicks) return false;
            lastBySender[sender] = _serverTick;
            return true;
        }

        private static void Prune(Dictionary<ulong, int> lastBySender, int now)
        {
            var expired = new List<ulong>();
            foreach (var entry in lastBySender)
                if (unchecked(now - entry.Value) > 3600) expired.Add(entry.Key);
            foreach (ulong sender in expired) lastBySender.Remove(sender);
        }

        /// <summary>Client -> server: "send me the layout".</summary>
        public void RequestLayout()
        {
            if (_disposed) return;

            try
            {
                var req = new Envelope
                {
                    Kind = (int)MsgKind.LayoutRequest,
                    SteamId = MyAPIGateway.Multiplayer.MyId,
                };

                byte[] data = MyAPIGateway.Utilities.SerializeToBinary(req);
                MyAPIGateway.Multiplayer.SendMessageToServer(ChannelId, data);
                Log.Debug("Requested layout from server");
            }
            catch (Exception ex)
            {
                Log.Error("Failed to request layout", ex);
            }
        }

        /// <summary>
        /// Server -> every client: "the system has changed, here it is".
        ///
        /// WHY THIS HAD TO EXIST
        ///
        /// A client asked for the layout exactly once, in BeforeStart, and the
        /// server never volunteered another. That was survivable while a
        /// client's copy was only consulted now and then: GPS markers are
        /// written server-side, and every /procsys command is forwarded to the
        /// server and answered from ITS layout, so a client's stale copy had
        /// almost nothing to be wrong about.
        ///
        /// The LCD map changed that. It draws a client's own copy, six times a
        /// second, continuously. After a reseed a client's screens would go on
        /// showing a system that had already been deleted -- orbits with
        /// nothing on them, and a range readout to a planet that no longer
        /// exists -- until they reconnected. Nothing in the log would say so.
        ///
        /// Sent twice per reseed on purpose: once as soon as the new layout
        /// exists, so the map is drawing the right system immediately, and
        /// again when staged spawning finishes, so the Spawned flags and entity
        /// ids the first message could not have are corrected.
        ///
        /// Bots are skipped -- an NPC identity has no client to send to -- and
        /// so is the host of a listen server, who already has this object and
        /// would only bump the map's version and make every screen re-frame for
        /// nothing.
        /// </summary>
        public void BroadcastLayout()
        {
            if (_disposed) return;

            try
            {
                if (MyAPIGateway.Multiplayer == null) return;
                if (!MyAPIGateway.Multiplayer.IsServer) return;
                if (!MyAPIGateway.Multiplayer.MultiplayerActive) return;

                SystemLayout layout = _getLayout != null ? _getLayout() : null;
                if (layout == null)
                {
                    Log.Error("BroadcastLayout called before generation completed");
                    return;
                }

                ulong hostId = MyAPIGateway.Multiplayer.MyId;

                _playersBuffer.Clear();
                MyAPIGateway.Players.GetPlayers(_playersBuffer);

                byte[] data = null;
                int sent = 0;
                for (int i = 0; i < _playersBuffer.Count; i++)
                {
                    IMyPlayer p = _playersBuffer[i];
                    if (p == null) continue;
                    if (GpsManager.IsBot(p)) continue;
                    if (p.SteamUserId == hostId) continue;

                    if (data == null)
                    {
                        var response = new Envelope
                        {
                            Kind = (int)MsgKind.LayoutResponse,
                            Layout = layout,
                        };
                        data = MyAPIGateway.Utilities.SerializeToBinary(response);
                    }

                    MyAPIGateway.Multiplayer.SendMessageTo(ChannelId, data, p.SteamUserId);
                    sent++;
                }
                _playersBuffer.Clear();

                if (sent > 0) Log.Info("Pushed the new layout to " + sent + " client(s) (" + data.Length + " bytes each).");
            }
            catch (Exception ex)
            {
                Log.Error("Failed to broadcast the layout to clients", ex);
            }
        }

        /// <summary>
        /// Server -> each client: where their own faction is, right now.
        ///
        /// Called on the ordinary sync interval, so this is the only part of
        /// the mod that sends anything repeatedly. It is deliberately small: a
        /// handful of members, each an id, a name and three doubles. A faction
        /// of ten costs a few hundred bytes a second.
        ///
        /// BUILT PER RECIPIENT. Every player gets a list containing only their
        /// own faction and themselves. Nothing is broadcast and then hidden
        /// client-side, because a client can be modified and anything it
        /// receives is public.
        ///
        /// The server's own player is served locally rather than over the wire.
        /// In single player there is no wire at all, and on a listen server
        /// sending the host a message it could have computed is pure waste.
        /// </summary>
        public void PushFleetPositions(List<IMyPlayer> playersSnapshot = null)
        {
            if (_disposed) return;

            try
            {
                if (MyAPIGateway.Multiplayer != null && !MyAPIGateway.Multiplayer.IsServer) return;
                if (MyAPIGateway.Players == null) return;

                IMyFactionCollection factions =
                    MyAPIGateway.Session != null ? MyAPIGateway.Session.Factions : null;

                List<IMyPlayer> players = playersSnapshot;
                bool ownBuffer = false;
                if (players == null)
                {
                    _playersBuffer.Clear();
                    MyAPIGateway.Players.GetPlayers(_playersBuffer);
                    players = _playersBuffer;
                    ownBuffer = true;
                }

                ulong hostId = MyAPIGateway.Multiplayer != null
                    ? MyAPIGateway.Multiplayer.MyId
                    : 0UL;

                for (int i = 0; i < players.Count; i++)
                {
                    IMyPlayer p = players[i];
                    if (p == null || p.IdentityId == 0) continue;
                    if (GpsManager.IsBot(p)) continue;

                    List<FleetMember> crew = FleetData.BuildFor(p, players, factions);

                    // The host draws from the same list everyone else is sent,
                    // just without the round trip.
                    if (p.SteamUserId == hostId)
                    {
                        FleetData.Publish(crew);
                        continue;
                    }

                    var msg = new Envelope
                    {
                        Kind = (int)MsgKind.FleetPositions,
                        Fleet = crew,
                    };
                    byte[] data = MyAPIGateway.Utilities.SerializeToBinary(msg);

                    // Skip re-sending identical fleet payloads to stationary clients.
                    ulong sig = ((ulong)(uint)data.Length << 32) |
                                LayoutCodec.ComputeFnv1a(data, data.Length);
                    ulong prevSig;
                    if (_lastFleetSig.TryGetValue(p.SteamUserId, out prevSig) && prevSig == sig)
                        continue;

                    _lastFleetSig[p.SteamUserId] = sig;
                    MyAPIGateway.Multiplayer.SendMessageTo(ChannelId, data, p.SteamUserId);
                }

                if (ownBuffer) _playersBuffer.Clear();
            }
            catch (Exception ex)
            {
                Log.Error("Failed to push faction positions", ex);
            }
        }

        /// <summary>Server -> one client.</summary>
        private void SendLayoutTo(ulong steamId)
        {
            try
            {
                SystemLayout layout = _getLayout != null ? _getLayout() : null;
                if (layout == null)
                {
                    Log.Error("Layout requested before generation completed");
                    return;
                }

                var response = new Envelope
                {
                    Kind = (int)MsgKind.LayoutResponse,
                    Layout = layout,
                };
                byte[] data = MyAPIGateway.Utilities.SerializeToBinary(response);
                MyAPIGateway.Multiplayer.SendMessageTo(ChannelId, data, steamId);
                Log.Debug("Sent layout to " + steamId);
            }
            catch (Exception ex)
            {
                Log.Error("Failed to send layout to " + steamId, ex);
            }
        }

        /// <summary>
        /// Single entry point for both directions. Note the fromServer flag:
        /// without checking it, a malicious or buggy client could push a
        /// layout to other clients. We only accept a LayoutResponse that
        /// genuinely came from the server.
        /// </summary>
        /// <summary>Client calls this to forward a /procsys command to the server.</summary>
        public static void SendCommand(string commandText, ulong senderSteamId)
        {
            try
            {
                var req = new Envelope
                {
                    Kind = (int)MsgKind.Command,
                    SteamId = senderSteamId,
                    Text = commandText,
                };
                byte[] data = MyAPIGateway.Utilities.SerializeToBinary(req);
                MyAPIGateway.Multiplayer.SendMessageToServer(ChannelId, data);
            }
            catch (Exception ex) { Log.Error("SendCommand failed", ex); }
        }

        /// <summary>
        /// Applies a console-map flag locally. Set by Integration/ConsoleMap.
        ///
        /// A hook rather than a direct call because Net.cs is top level and
        /// ConsoleMap is under Integration/, which the offline harness does not
        /// compile. A direct call would break that build for a reason nobody
        /// reading the error would guess. Null on a dedicated server is normal:
        /// it has no hologram to light. It still relays the message, so the
        /// clients that do have one stay in step.
        /// </summary>
        public static Action<long, bool> ConsoleMapApply;

        /// <summary>Server-side validation hook for client console-map requests.</summary>
        public static Func<long, ulong, bool> ConsoleMapValidate;

        /// <summary>
        /// Ask for a console's map to be switched on or off.
        ///
        /// On the server (single player included) this applies it and tells
        /// everybody. On a client it asks and applies nothing: the server
        /// answers, and the answer arrives back here as a broadcast, so the
        /// client that ticked the box takes the same path as every other.
        /// </summary>
        public static void SendConsoleMap(long entityId, bool on)
        {
            try
            {
                if (MyAPIGateway.Multiplayer == null) return;

                if (MyAPIGateway.Multiplayer.IsServer)
                {
                    ApplyAndBroadcastConsoleMap(entityId, on);
                    return;
                }

                var req = new Envelope
                {
                    Kind = (int)MsgKind.ConsoleMap,
                    EntityId = entityId,
                    Flag = on,
                };
                byte[] data = MyAPIGateway.Utilities.SerializeToBinary(req);
                MyAPIGateway.Multiplayer.SendMessageToServer(ChannelId, data);
            }
            catch (Exception ex) { Log.Error("SendConsoleMap failed", ex); }
        }

        /// <summary>
        /// Server side. Writes the flag here, where the save happens, then
        /// broadcasts so every client draws the same thing.
        /// </summary>
        private static void ApplyAndBroadcastConsoleMap(long entityId, bool on)
        {
            try
            {
                var apply = ConsoleMapApply;
                if (apply != null) apply(entityId, on);

                if (MyAPIGateway.Multiplayer == null) return;
                if (!MyAPIGateway.Multiplayer.MultiplayerActive) return;

                var msg = new Envelope
                {
                    Kind = (int)MsgKind.ConsoleMap,
                    EntityId = entityId,
                    Flag = on,
                };
                byte[] data = MyAPIGateway.Utilities.SerializeToBinary(msg);

                ulong hostId = MyAPIGateway.Multiplayer.MyId;
                var players = new List<IMyPlayer>();
                MyAPIGateway.Players.GetPlayers(players);
                for (int i = 0; i < players.Count; i++)
                {
                    IMyPlayer pl = players[i];
                    if (pl == null) continue;
                    if (GpsManager.IsBot(pl)) continue;
                    if (pl.SteamUserId == hostId) continue;
                    MyAPIGateway.Multiplayer.SendMessageTo(ChannelId, data, pl.SteamUserId);
                }
            }
            catch (Exception ex) { Log.Error("ApplyAndBroadcastConsoleMap failed", ex); }
        }

        /// <summary>Server calls this to send a text reply back to one client.</summary>
        public static void SendReply(ulong targetSteamId, string text)
        {
            try
            {
                var reply = new Envelope { Kind = (int)MsgKind.Reply, Text = text };
                byte[] data = MyAPIGateway.Utilities.SerializeToBinary(reply);
                MyAPIGateway.Multiplayer.SendMessageTo(ChannelId, data, targetSteamId);
            }
            catch (Exception ex) { Log.Error("SendReply failed", ex); }
        }

        private void OnMessage(ushort channel, byte[] data, ulong senderSteamId, bool fromServer)
        {
            if (_disposed || data == null || data.Length > MaxMessageBytes) return;

            try
            {
                var msg = MyAPIGateway.Utilities.SerializeFromBinary<Envelope>(data);
                if (msg == null) return;

                if (MyAPIGateway.Multiplayer.IsServer && !fromServer)
                {
                    switch ((MsgKind)msg.Kind)
                    {
                        case MsgKind.LayoutRequest:
                            if (!Admit(_lastLayoutRequest, senderSteamId, 60)) return;
                            _lastFleetSig.Remove(senderSteamId);
                            SendLayoutTo(senderSteamId);
                            return;

                        case MsgKind.Command:
                            // senderSteamId, not msg.SteamId. The id in the
                            // message is whatever the sender chose to put
                            // there; the one the engine hands us is the
                            // connection it actually arrived on. Trusting the
                            // payload would let any client run admin commands
                            // as somebody else.
                            if (_commands != null && !string.IsNullOrEmpty(msg.Text) &&
                                msg.Text.Length <= MaxCommandCharacters &&
                                Admit(_lastCommand, senderSteamId, 5))
                                _commands.HandleRaw(msg.Text, senderSteamId, true);
                            return;

                        case MsgKind.ConsoleMap:
                            // Entity ids are client-supplied data. Verify this
                            // is an actual Console Block the sender can access,
                            // and limit request rate before changing shared block
                            // storage or rebroadcasting.
                            var validate = ConsoleMapValidate;
                            if (!Admit(_lastConsoleMap, senderSteamId, 30) ||
                                validate == null || !validate(msg.EntityId, senderSteamId)) return;
                            ApplyAndBroadcastConsoleMap(msg.EntityId, msg.Flag);
                            return;

                        default:
                            Log.Debug("Ignoring client message of kind " + msg.Kind);
                            return;
                    }
                }

                if (fromServer)
                {
                    switch ((MsgKind)msg.Kind)
                    {
                        case MsgKind.Reply:
                            if (string.IsNullOrEmpty(msg.Text)) return;

                            // LOGGED ON ARRIVAL as well as on send. The server
                            // wrote this line to ITS log when it sent it, which
                            // is no help at all when the person who can see the
                            // problem is a player on somebody else's server and
                            // the only log anybody can attach to a report is
                            // their own. See CommandHandler.Reply.
                            Log.Info("reply <- server | " + msg.Text);

                            try
                            {
                                if (MyAPIGateway.Utilities != null)
                                    MyAPIGateway.Utilities.ShowMessage("ProcSys", msg.Text);
                            }
                            catch (Exception ex) { Log.Error("ShowMessage failed", ex); }
                            return;

                        case MsgKind.LayoutResponse:
                            if (msg.Layout == null)
                            {
                                Log.Error("Received null layout from server");
                                return;
                            }
                            if (msg.Layout.FormatVersion != SystemLayout.CurrentFormatVersion)
                            {
                                Log.Error("Layout format mismatch: server sent v" +
                                          msg.Layout.FormatVersion + ", client expects v" +
                                          SystemLayout.CurrentFormatVersion +
                                          ". Update the mod on both ends.");
                                return;
                            }
                            _onLayoutReceived?.Invoke(msg.Layout);
                            return;

                        case MsgKind.FleetPositions:
                            // Only reached when fromServer is true -- the same
                            // guard that stops a client pushing a layout to
                            // other clients stops one inventing a fleet.
                            FleetData.Publish(msg.Fleet);
                            return;

                        case MsgKind.ConsoleMap:
                            {
                                // fromServer is already true here, which is what
                                // stops one client lighting another's consoles.
                                var apply = ConsoleMapApply;
                                if (apply != null) apply(msg.EntityId, msg.Flag);
                            }
                            return;

                        default:
                            Log.Debug("Ignoring server message of kind " + msg.Kind);
                            return;
                    }
                }
            }
            catch (Exception ex)
            {
                // Never let a malformed packet escape into the game loop.
                Log.Error("Malformed message on channel " + channel + " from " + senderSteamId, ex);
            }
        }
    }
}
