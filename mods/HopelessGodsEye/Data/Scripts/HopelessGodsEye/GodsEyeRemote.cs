// CONTACTS FROM THE SERVER (mod, multiplayer client).
//
// The server half of this mod (ServerFeed) sends each player the contacts near
// them every two seconds (ContactWire, channel 39518). A client only has what
// the server streams to it (sync distance); with this list the mod's screens
// also show the ships beyond it, like the plugin's. Only messages that come
// from the server are taken. Nothing is sent from here.
//
// The game keeps a list of handlers per channel (measured in Sandbox.Game:
// RegisterSecureMessageHandler adds to a list), so the plugin's listener and
// this one can both be there.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;

namespace HopelessGodsEye
{
    public static class RemoteFeed
    {
        static bool s_on;
        public static readonly RemoteContacts Remote = new RemoteContacts();
        public static int Shown;

        public static void Load()
        {
            if (s_on) return;
            try
            {
                var mp = MyAPIGateway.Multiplayer;
                if (mp == null || !mp.MultiplayerActive || mp.IsServer) return;
                mp.RegisterSecureMessageHandler(ContactWire.Channel, OnMessage);
                s_on = true;
                Credit.Log("server contacts: listening on channel " + ContactWire.Channel);
            }
            catch (Exception e) { Credit.Log("server contacts: could not listen: " + e.Message); }
        }

        public static void Unload()
        {
            if (s_on) { try { MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(ContactWire.Channel, OnMessage); } catch { } }
            s_on = false;
            Remote.Clear();
            Shown = 0;
        }

        public static bool Listening { get { return s_on; } }

        static void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (!fromServer) { Remote.Rejected++; return; }
                List<WireContact> list; double t;
                if (!ContactWire.Decode(data, out list, out t)) { Remote.Rejected++; return; }
                bool first = Remote.Received == 0;
                Remote.Set(list, MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds);
                if (first) Credit.Log("server contacts: first list, " + list.Count + " contacts, " + data.Length + " bytes");
            }
            catch (Exception e) { Remote.Rejected++; Credit.Log("server contacts: bad message: " + e.Message); }
        }
    }
}
