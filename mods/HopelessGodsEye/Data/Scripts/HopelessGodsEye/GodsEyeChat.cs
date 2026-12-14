// CHAT COMMANDS AND THE SELF-TEST (mod).
//
//   /godseye        status: screens, touch, keys, world data, orders, server contacts
//   /godseye test   self-test: core checks in the game's own runtime, then what
//                   the running mod reports; summary to chat, full report to a
//                   file in this mod's local storage and to the game log
//   /godseye log    every screen's state to a file and the game log
//
// When the God's Eye PLUGIN is loaded it draws the screens and answers
// /godseye itself. So the mod answers only while it has screens of its own;
// "/godseye mod ..." always reaches the mod.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;

namespace HopelessGodsEye
{
    public static class Chat
    {
        static bool s_on;

        public static void Load()
        {
            if (s_on) return;
            try { MyAPIGateway.Utilities.MessageEntered += OnChat; s_on = true; }
            catch (Exception e) { Credit.Log("chat: commands not added: " + e.Message); }
        }

        public static void Unload()
        {
            if (s_on) { try { MyAPIGateway.Utilities.MessageEntered -= OnChat; } catch { } }
            s_on = false;
        }

        static void OnChat(string text, ref bool sendToOthers)
        {
            if (text == null || !text.StartsWith("/godseye", StringComparison.OrdinalIgnoreCase)) return;
            var parts = new List<string>(text.Trim().ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            if (parts.Count == 0 || parts[0] != "/godseye") return;
            bool forMod = parts.Count >= 2 && parts[1] == "mod";
            if (forMod) parts.RemoveAt(1);
            if (!forMod && GodsEyeScript.LiveCount == 0) return;     // the plugin (if any) answers
            sendToOthers = false;
            string reply;
            if (parts.Count >= 2 && parts[1] == "test")
            {
                string report;
                reply = "self-test: " + SelfTest.Run(out report);
                reply += " (" + Save("selftest", report) + ")";
                Credit.Log(report);
            }
            else if (parts.Count >= 2 && parts[1] == "log")
            {
                var sb = new StringBuilder();
                sb.AppendLine(Credit.Prefix + " mod diagnostic v" + Credit.Version + ", " + DateTime.Now.ToString("u"));
                sb.AppendLine(Status());
                var live = GodsEyeScript.Live;
                sb.AppendLine(live.Count + " screen(s):");
                for (int i = 0; i < live.Count; i++)
                {
                    try { sb.AppendLine(live[i].Describe()); }
                    catch (Exception e) { sb.AppendLine("  (screen " + i + " could not describe itself: " + e.Message + ")"); }
                }
                Credit.Log(sb.ToString());
                reply = "diagnostic: " + Save("diag", sb.ToString());
            }
            else reply = Status();
            try { MyAPIGateway.Utilities.ShowMessage("God's Eye (mod)", reply); } catch { }
            Credit.Log("chat: " + text + " -> " + reply);
        }

        static string Save(string what, string body)
        {
            try
            {
                string f = what + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt";
                using (var w = MyAPIGateway.Utilities.WriteFileInLocalStorage(f, typeof(Chat))) w.Write(body);
                return "written to the mod's local storage as " + f;
            }
            catch (Exception e) { return "file not written: " + e.Message; }
        }

        public static string Status()
        {
            return string.Format(
                "mod v{0}: {1} screen(s); touch aims {2}, presses {3}, clicks {4}, keys {5} ({6}), tool block: {7}; " +
                "world gps {8} weather {9} ore {10} detail {11} failures {12}; survey probes {13} found {14}; " +
                "route gps {15} flights {16}, alarms on {17} off {18}, orders sent {19} received {20} refused {21}; " +
                "server contacts {22} (lists {23}, rejected {24}, shown {25}{26}); terminal shown {27} writes {28} actions {29}; links {30}; " +
                "encounters: {31}; hydrogen L/Ns def {32:G3} measured {33:G3} ({34} samples)",
                Credit.Version, GodsEyeScript.LiveCount, Touch.AimTicks, Touch.Presses, Touch.Clicks, Touch.KeyPresses, Touch.KeyProbe, Touch.Path,
                WorldFeed.GpsReads, WorldFeed.WeatherReads, WorldFeed.OreReads, WorldFeed.DetailReads, WorldFeed.Failures, OreProbe.Probes, OreProbe.Found,
                Orders.GpsMade, Orders.Flights, Orders.AlarmsOn, Orders.AlarmsOff, Orders.Sent, Orders.Received, Orders.Refused,
                RemoteFeed.Remote.Count, RemoteFeed.Remote.Received, RemoteFeed.Remote.Rejected, RemoteFeed.Shown, RemoteFeed.Listening ? "" : ", not listening",
                Terminal.Shown, Terminal.Writes, Terminal.ActionsRun, GodsEyeScript.Links.Count,
                WorldFeed.EncounterNote, WorldFeed.LastH2PerNsDef, WorldFeed.LastH2PerNsMeasured, WorldFeed.H2Samples)
                + string.Format("; sand tables {0}, sends {1}, placement checks {2}, removed {3}, failures {4}", SandDriver.Made, SandDriver.Sends, SandDriver.Aligns, SandDriver.Removals, SandDriver.Failures);
        }
    }

    /// <summary>/godseye test: it changes nothing.</summary>
    public static class SelfTest
    {
        struct Result { public string Name; public bool Ok; public string Detail; }

        public static string Run(out string report)
        {
            var r = new List<Result>();
            Action<string, bool, string> check = (n, ok, d) => r.Add(new Result { Name = n, Ok = ok, Detail = d ?? "" });

            // ---- core, in the game's runtime ----
            try
            {
                var s = EyeSettings.Parse(EyeSettings.DefaultSection());
                check("core.defaults", s.Problems.Count == 0, string.Join("; ", s.Problems));
                var z = EyeSettings.Parse("[GodsEye]\nZoom=2.5\nCycleRange=1.5km\n");
                check("core.numbersInvariant", Math.Abs(z.Zoom - 2.5) < 1e-9 && Math.Abs(z.CycleRangeM - 1500) < 1e-6, z.Zoom + " " + z.CycleRangeM);
                string cd = EyeSettings.SetKey("[A]\nx=1\n\n[GodsEye]\nMode=crt\n", "Layout", "split");
                var back = EyeSettings.Parse(cd);
                check("core.writer", back.Layout == EyeLayout.Split && back.Mode == Style.Crt && cd.StartsWith("[A]\nx=1\n"), cd.Replace("\n", "|"));
                var q = new ScreenMesh();
                q.Add(new V3(-1, 0.5, 0), 0, 0, new V3(1, 0.5, 0), 1, 0, new V3(1, -0.5, 0), 1, 1);
                q.Add(new V3(-1, 0.5, 0), 0, 0, new V3(1, -0.5, 0), 1, 1, new V3(-1, -0.5, 0), 0, 1);
                double u, v, t;
                check("core.meshHit", q.Ray(new V3(-0.5, 0.25, 2), new V3(0, 0, -1), 5, out u, out v, out t) && Math.Abs(u - 0.25) < 1e-9 && Math.Abs(v - 0.25) < 1e-9, u + "," + v);
                UiRegion k;
                check("core.shortcuts", Shortcuts.For(EyeKey.D7, out k) && k.Action == UiAction.View && k.Arg == 90, null);
                var board = new LinkBoard();
                int ver = board.Publish("bridge", 42);
                check("core.links", ver > 0 && board.Count == 1, null);
            }
            catch (Exception e) { check("core.exception", false, e.ToString()); }

            // ---- live ----
            check("live.terminal", Terminal.Hooked, Terminal.Hooked ? "controls ready" : "not added (see the log)");
            check("live.touchBlock", true, Touch.Path + (Touch.Probe == 0 ? " (fallback: shots stopped " + Touch.Stops + " times)" : ""));
            check("live.keyBlock", !Touch.KeyProbe.StartsWith("FAILED"), Touch.KeyProbe);
            check("live.worldData", WorldFeed.Failures == 0, WorldFeed.Failures == 0 ? "no failures" : WorldFeed.LastFailure);
            check("live.orders", Orders.Failures == 0, "gps " + Orders.GpsMade + ", flights " + Orders.Flights + ", refused " + Orders.Refused);
            bool client = MyAPIGateway.Multiplayer != null && MyAPIGateway.Multiplayer.MultiplayerActive && !MyAPIGateway.Multiplayer.IsServer;
            check("live.serverContacts", !client || RemoteFeed.Listening, client ? (RemoteFeed.Listening ? RemoteFeed.Remote.Received + " lists" : "not listening") : "not a client");
            var live = GodsEyeScript.Live;
            check("live.screens", true, live.Count + " God's Eye screen(s)");
            for (int i = 0; i < live.Count; i++)
            {
                string why;
                bool ok = live[i].Healthy(out why);
                check("live.screen" + (i + 1), ok, why);
            }

            int pass = 0;
            var sb = new StringBuilder();
            sb.AppendLine(Credit.Prefix + " mod self-test v" + Credit.Version + ", " + DateTime.Now.ToString("u"));
            foreach (var x in r) { if (x.Ok) pass++; sb.AppendLine((x.Ok ? "PASS " : "FAIL ") + x.Name + (x.Detail.Length > 0 ? " - " + x.Detail : "")); }
            report = sb.ToString();
            var fails = new List<string>();
            foreach (var x in r) if (!x.Ok) fails.Add(x.Name);
            return pass + "/" + r.Count + " passed" + (fails.Count > 0 ? "; FAILED: " + string.Join(", ", fails) : "");
        }
    }
}
