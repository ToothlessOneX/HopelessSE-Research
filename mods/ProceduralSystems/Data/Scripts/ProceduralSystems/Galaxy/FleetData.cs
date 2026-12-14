using System;
using System.Collections.Generic;
using ProtoBuf;
using VRage.Game.ModAPI;

namespace ProceduralSystems
{
    /// <summary>
    /// One person on the map.
    ///
    /// Sent from the server rather than read locally, and that is the whole
    /// design. A client's copy of a player who is not streamed to it has no
    /// character entity, so asking it where they are returns the world origin
    /// -- and a map built that way would draw the entire faction sitting in a
    /// neat pile at 0,0,0 while reporting confident distances to it. Wrong and
    /// plausible is the worst combination, so the client is never asked.
    /// </summary>
    [ProtoContract]
    public class FleetMember
    {
        [ProtoMember(1)] public long IdentityId;

        /// <summary>Display name. Shown on the map, so it is worth the bytes.</summary>
        [ProtoMember(2)] public string Name;

        [ProtoMember(3)] public SerializableVector3D Position;

        /// <summary>
        /// True for the player this message was addressed to.
        ///
        /// Drawn differently, because "where am I" and "where is everyone
        /// else" are different questions, and on a station screen they have
        /// different answers: the block marks the station, this marks you.
        /// </summary>
        [ProtoMember(4)] public bool IsSelf;
    }

    /// <summary>
    /// Where this client's faction currently is.
    ///
    /// Same shape as SystemMapData and for the same reasons: a surface script
    /// is built per screen by the game, cannot reach the session, and may exist
    /// before anything has been sent. The session pushes; screens pull.
    ///
    /// WHAT IS AND IS NOT SENT
    ///
    /// A player only ever receives their OWN faction's positions. The filtering
    /// happens on the server, per recipient, rather than broadcasting everyone
    /// and trusting each client to hide what is not theirs -- a client can be
    /// modified, so anything it is sent is public. A player in no faction
    /// receives only themselves.
    ///
    /// That is a deliberate limit rather than an oversight. An LCD showing
    /// every player on the server is a tracking device, and it is one an enemy
    /// can build just as easily.
    /// </summary>
    public static class FleetData
    {
        private static readonly List<FleetMember> Empty = new List<FleetMember>();

        private static List<FleetMember> _members = Empty;
        private static int _version;

        /// <summary>Never null. An empty list means "nobody to draw", not an error.</summary>
        public static List<FleetMember> Members { get { return _members; } }

        public static int Version { get { return _version; } }

        public static void Publish(List<FleetMember> members)
        {
            _members = members ?? Empty;
            unchecked { _version++; }
        }

        /// <summary>
        /// Session unload. Without this the previous world's crew would be
        /// drawn on the next world's screens until the first push arrived.
        /// </summary>
        public static void Clear()
        {
            _members = Empty;
            unchecked { _version++; }
        }

        // ------------------------------------------------------------------
        //  Building the list (server side)
        // ------------------------------------------------------------------

        /// <summary>
        /// Everyone in <paramref name="recipient"/>'s faction, including the
        /// recipient, with positions taken from the server's own view.
        ///
        /// Returns an empty list rather than null when the recipient has no
        /// faction, so the caller has one case fewer to handle.
        ///
        /// <paramref name="factions"/> is passed in rather than reached for so
        /// this stays testable without a session.
        /// </summary>
        public static List<FleetMember> BuildFor(IMyPlayer recipient,
                                                 List<IMyPlayer> allPlayers,
                                                 IMyFactionCollection factions)
        {
            var outList = new List<FleetMember>();
            if (recipient == null || allPlayers == null) return outList;

            IMyFaction mine = null;
            if (factions != null)
            {
                try { mine = factions.TryGetPlayerFaction(recipient.IdentityId); }
                catch { mine = null; }
            }

            for (int i = 0; i < allPlayers.Count; i++)
            {
                IMyPlayer p = allPlayers[i];
                if (p == null || p.IdentityId == 0) continue;

                // Bots are not crew. An NPC identity has a position and a
                // faction and would otherwise be drawn as a colleague.
                if (GpsManager.IsBot(p)) continue;

                bool self = p.IdentityId == recipient.IdentityId;

                if (!self)
                {
                    if (mine == null) continue;              // no faction: only yourself
                    bool member;
                    try { member = mine.IsMember(p.IdentityId); }
                    catch { member = false; }
                    if (!member) continue;
                }

                VRageMath.Vector3D pos;
                try { pos = p.GetPosition(); }
                catch { continue; }

                outList.Add(new FleetMember
                {
                    IdentityId = p.IdentityId,
                    Name = p.DisplayName ?? "",
                    Position = new SerializableVector3D
                    {
                        X = pos.X, Y = pos.Y, Z = pos.Z
                    },
                    IsSelf = self
                });
            }

            return outList;
        }
    }
}
