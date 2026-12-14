using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;

namespace HopelessFathom
{
    /// <summary>World-wide allowlist for generator subtypes that receive Fathom water.</summary>
    public static class PlanetWaterSelection
    {
        const ushort MessageId = 48371;
        const string FileName = "Fathom-water-planets.txt";
        const string Header = "#fathom-water-planets 2";
        static readonly HashSet<string> s_enabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static bool s_loaded;
        static bool s_hooked;
        static bool s_synced;

        public static bool IsEnabled(string subtype)
        {
            if (string.IsNullOrWhiteSpace(subtype)) return false;
            EnsureDefaults();
            return s_enabled.Contains(subtype.Trim());
        }

        static void EnsureDefaults()
        {
            if (s_loaded) return;
            s_enabled.Clear();
            string[] defaults = EarthLike.Subtypes;
            if (defaults != null)
                for (int i = 0; i < defaults.Length; i++)
                    if (ValidSubtype(defaults[i])) s_enabled.Add(defaults[i].Trim());
            s_loaded = true;
        }

        public static void Initialize()
        {
            EnsureDefaults();
            try
            {
                var mp = MyAPIGateway.Multiplayer;
                if (mp != null && !s_hooked)
                {
                    mp.RegisterSecureMessageHandler(MessageId, OnNetworkMessage);
                    s_hooked = true;
                }
                if (IsServer()) LoadWorldSelection();
                else RequestSync();
            }
            catch (Exception e) { FathomLog.Line("water selection: init failed: " + e.Message); }
        }

        public static void Unload()
        {
            try
            {
                if (s_hooked && MyAPIGateway.Multiplayer != null)
                    MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(MessageId, OnNetworkMessage);
            }
            catch { }
            s_hooked = false;
            s_synced = false;
        }

        static bool IsServer()
        {
            try { return MyAPIGateway.Session != null && MyAPIGateway.Session.IsServer; }
            catch { return false; }
        }

        static void LoadWorldSelection()
        {
            EnsureDefaults();
            try
            {
                var u = MyAPIGateway.Utilities;
                if (u == null || !u.FileExistsInWorldStorage(FileName, typeof(PlanetWaterSelection)))
                { s_synced = true; return; }
                var loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool current = false;
                using (TextReader r = u.ReadFileInWorldStorage(FileName, typeof(PlanetWaterSelection)))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        if (line.Trim() == Header) current = true;
                        else if (ValidSubtype(line)) loaded.Add(line.Trim());
                    }
                }
                s_enabled.Clear();
                foreach (string name in loaded) s_enabled.Add(name);
                if (!current)
                {
                    // 2026-11-06: a list saved before the base system's other watered planets existed gets them once (the owner does not
                    // want switches to flip); "/water off <planet>" afterwards is kept, because the saved list then carries the header.
                    int added = 0;
                    foreach (string d in EarthLike.Subtypes) if (ValidSubtype(d) && s_enabled.Add(d.Trim())) added++;
                    SaveWorldSelection();
                    FathomLog.Line("water selection: older list -- added " + added + " planet(s) the plugin waters: " + string.Join(", ", EarthLike.Subtypes));
                }
                s_synced = true;
            }
            catch (Exception e) { FathomLog.Line("water selection: load failed: " + e.Message); }
        }

        static bool SaveWorldSelection()
        {
            try
            {
                var u = MyAPIGateway.Utilities;
                if (u == null) return false;
                using (TextWriter w = u.WriteFileInWorldStorage(FileName, typeof(PlanetWaterSelection)))
                {
                    w.WriteLine(Header);
                    var names = new List<string>(s_enabled);
                    names.Sort(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < names.Count; i++) w.WriteLine(names[i]);
                }
                return true;
            }
            catch (Exception e) { FathomLog.Line("water selection: save failed: " + e.Message); return false; }
        }

        static bool ValidSubtype(string s)
        {
            if (string.IsNullOrWhiteSpace(s) || s.Length > 96) return false;
            s = s.Trim();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!(char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.')) return false;
            }
            return true;
        }

        /// <summary>Commands: /water perf|list|planets|on &lt;subtype&gt;|off &lt;subtype&gt;.</summary>
        public static string[] Command(string args)
        {
            EnsureDefaults();
            string[] words = (args ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words[0].Equals("help", StringComparison.OrdinalIgnoreCase))
                return new[] { "/water list", "/water planets", "/water on <generator subtype>",
                               "/water off <generator subtype>", "/water perf", "/water perf reset",
                               "/water audio [on|off]", "/water instruments [on|off|status]" };
            if (words[0].Equals("planets", StringComparison.OrdinalIgnoreCase))
                return ListPlanets();
            if (words[0].Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                if (!IsServer() && !s_synced) { RequestSync(); return new[] { "water: requesting server selection; run /water list again shortly." }; }
                if (s_enabled.Count == 0) return new[] { "water: no planet subtypes enabled." };
                var names = new List<string>(s_enabled); names.Sort(StringComparer.OrdinalIgnoreCase);
                return new[] { "water enabled for: " + string.Join(", ", names.ToArray()) };
            }
            bool enable = words[0].Equals("on", StringComparison.OrdinalIgnoreCase);
            bool disable = words[0].Equals("off", StringComparison.OrdinalIgnoreCase);
            if ((!enable && !disable) || words.Length != 2 || !ValidSubtype(words[1]))
                return new[] { "water: use /water list, /water planets, /water on <subtype>, or /water off <subtype>." };
            string subtype = words[1].Trim();
            if (!IsServer())
            {
                if (MyAPIGateway.Multiplayer == null) return new[] { "water: server connection is unavailable." };
                byte[] request = Encoding.UTF8.GetBytes((enable ? "A\n" : "D\n") + subtype);
                MyAPIGateway.Multiplayer.SendMessageToServer(MessageId, request, true);
                return new[] { "water: request sent to the server; waiting for its response." };
            }
            return Apply(enable, subtype, 0UL);
        }

        static string[] ListPlanets()
        {
            var lines = new List<string>();
            var entities = new HashSet<VRage.ModAPI.IMyEntity>();
            try
            {
                if (MyAPIGateway.Entities != null) MyAPIGateway.Entities.GetEntities(entities, null);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entity in entities)
                {
                    var p = entity as MyPlanet;
                    if (p == null || p.MarkedForClose || p.Generator == null) continue;
                    string subtype = p.Generator.Id.SubtypeName;
                    if (!ValidSubtype(subtype) || !seen.Add(subtype)) continue;
                    lines.Add((IsEnabled(subtype) ? "[on] " : "[off] ") + subtype
                              + " -- " + (p.StorageName ?? "planet"));
                    if (lines.Count >= 24) break;
                }
            }
            catch (Exception e) { lines.Add("water: planet scan failed: " + e.Message); }
            entities.Clear();
            if (lines.Count == 0) lines.Add("water: no generated planets are currently loaded.");
            lines.Insert(0, "loaded generator subtypes:");
            return lines.ToArray();
        }

        static string[] Apply(bool enable, string subtype, ulong requester)
        {
            EnsureDefaults();
            bool changed = enable ? s_enabled.Add(subtype) : s_enabled.Remove(subtype);
            if (!changed) return new[] { "water: " + subtype + (enable ? " is already enabled." : " is already disabled.") };
            bool saved = !IsServer() || SaveWorldSelection();
            Water.RefreshEligibility();
            string result = "water: " + subtype + (enable ? " enabled." : " disabled.");
            if (!saved) result += " Could not save the selection to this world.";
            else if (IsServer()) result += " Saved with this world.";
            if (IsServer()) BroadcastSelection(requester);
            return new[] { result };
        }

        static byte[] SelectionPacket()
        {
            var names = new List<string>(s_enabled); names.Sort(StringComparer.OrdinalIgnoreCase);
            return Encoding.UTF8.GetBytes("L\n" + string.Join("\n", names.ToArray()));
        }

        static void RequestSync()
        {
            try
            {
                var mp = MyAPIGateway.Multiplayer;
                if (mp != null && !IsServer()) mp.SendMessageToServer(MessageId, new byte[] { (byte)'?' }, true);
            }
            catch { }
        }

        static void BroadcastSelection(ulong requester)
        {
            try
            {
                var mp = MyAPIGateway.Multiplayer;
                if (mp == null) return;
                byte[] packet = SelectionPacket();
                if (requester != 0UL) mp.SendMessageTo(MessageId, packet, requester, true);
                mp.SendMessageToOthers(MessageId, packet, true);
            }
            catch (Exception e) { FathomLog.Line("water selection: broadcast failed: " + e.Message); }
        }

        static void SendTo(ulong recipient, string message)
        {
            try
            {
                var mp = MyAPIGateway.Multiplayer;
                if (mp != null && recipient != 0UL)
                    mp.SendMessageTo(MessageId, Encoding.UTF8.GetBytes("E\n" + message), recipient, true);
            }
            catch { }
        }

        static void OnNetworkMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                if (data == null || data.Length == 0) return;
                string message = Encoding.UTF8.GetString(data);
                if (fromServer)
                {
                    if (message.StartsWith("L\n", StringComparison.Ordinal))
                    {
                        s_enabled.Clear();
                        string[] names = message.Substring(2).Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                        for (int i = 0; i < names.Length; i++) if (ValidSubtype(names[i])) s_enabled.Add(names[i].Trim());
                        s_loaded = true; s_synced = true;
                        Water.RefreshEligibility();
                    }
                    else if (message.StartsWith("E\n", StringComparison.Ordinal))
                        MyAPIGateway.Utilities.ShowMessage("Fathom", message.Substring(2));
                    return;
                }
                if (!IsServer()) return;
                if (message == "?")
                {
                    var mp = MyAPIGateway.Multiplayer;
                    if (mp != null) mp.SendMessageTo(MessageId, SelectionPacket(), sender, true);
                    return;
                }
                string[] words = message.Split(new[] { '\n' }, 2, StringSplitOptions.None);
                if (words.Length != 2 || (words[0] != "A" && words[0] != "D") || !ValidSubtype(words[1])) return;
                if (MyAPIGateway.Session == null || !MyAPIGateway.Session.IsUserAdmin(sender))
                {
                    SendTo(sender, "Only a world administrator can change water planet selection.");
                    return;
                }
                string[] result = Apply(words[0] == "A", words[1].Trim(), sender);
                for (int i = 0; i < result.Length; i++)
                    SendTo(sender, result[i]);
            }
            catch (Exception e) { FathomLog.Line("water selection: network message failed: " + e.Message); }
        }
    }
}
