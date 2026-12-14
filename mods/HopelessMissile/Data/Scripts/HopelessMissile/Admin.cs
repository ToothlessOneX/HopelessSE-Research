// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// 0.10.0: server admin settings, performance probes, statistics, HUD markers for your own missiles.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRageMath;

namespace HopelessMissile
{
    // ---------------------------------------------------------------- server admin settings
    /// World Storage "config.txt", written with every default ON when missing. The server sends it to clients.
    public static class Config
    {
        public const string File = "config.txt";
        public static int MaxInFlightPerOwner = 0;     // 0 = no limit
        public static bool Tv = true, NewTarget = true, Nesting = true, Cluster = true, Rearm = true, Touch = true, ForceGuard = false, Markers = true, Sounds = true, StatusLights = true;
        public static int RearmAlertBelow = 2, AutoTestMinutes = 10;
        public static bool FromServer;

        public static string Serialize()
        {
            var b = new StringBuilder();
            b.Append("MaxInFlightPerOwner=").Append(MaxInFlightPerOwner).Append('\n');
            b.Append("RearmAlertBelow=").Append(RearmAlertBelow).Append('\n');
            b.Append("AutoTestMinutes=").Append(AutoTestMinutes).Append('\n');
            Action<string, bool> a = (k, v) => b.Append(k).Append('=').Append(v ? 1 : 0).Append('\n');
            a("TvGuidance", Tv); a("NewTarget", NewTarget); a("Nesting", Nesting); a("Cluster", Cluster); a("Rearm", Rearm); a("Touch", Touch); a("ForceFriendlyGuard", ForceGuard); a("HudMarkers", Markers); a("Sounds", Sounds); a("StatusLights", StatusLights);
            return b.ToString();
        }

        public static void Parse(string s)
        {
            foreach (var raw in (s ?? "").Split('\n'))
            {
                var line = raw.Trim(); if (line.Length == 0 || line[0] == '#') continue;
                int e = line.IndexOf('='); if (e <= 0) continue;
                string k = line.Substring(0, e).Trim(); int v; if (!int.TryParse(line.Substring(e + 1).Trim(), out v)) continue;
                switch (k)
                {
                    case "MaxInFlightPerOwner": MaxInFlightPerOwner = Math.Max(0, v); break;
                    case "TvGuidance": Tv = v != 0; break;
                    case "NewTarget": NewTarget = v != 0; break;
                    case "Nesting": Nesting = v != 0; break;
                    case "Cluster": Cluster = v != 0; break;
                    case "Rearm": Rearm = v != 0; break;
                    case "Touch": Touch = v != 0; break;
                    case "ForceFriendlyGuard": ForceGuard = v != 0; break;
                    case "HudMarkers": Markers = v != 0; break;
                    case "Sounds": Sounds = v != 0; break;
                    case "StatusLights": StatusLights = v != 0; break;
                    case "RearmAlertBelow": RearmAlertBelow = Math.Max(0, v); break;
                    case "AutoTestMinutes": AutoTestMinutes = Math.Max(0, v); break;
                }
            }
        }

        /// Server: read, or write the defaults.
        public static void Load()
        {
            try
            {
                if (MyAPIGateway.Utilities.FileExistsInWorldStorage(File, typeof(Config)))
                    using (var r = MyAPIGateway.Utilities.ReadFileInWorldStorage(File, typeof(Config))) Parse(r.ReadToEnd());
                using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(File, typeof(Config)))
                {
                    w.Write("# Hopeless Missile server settings. 1 = on, 0 = off. MaxInFlightPerOwner 0 = no limit.\n# Edit with the world closed, or as admin type /hm reload in chat.\n");
                    w.Write(Serialize());
                }
                Credit.Log("server settings: " + Serialize().Replace('\n', ' '));
            }
            catch (Exception e) { Credit.Log("server settings could not be read or written: " + e.Message); }
        }
    }

    // ---------------------------------------------------------------- performance probes
    public static class Perf
    {
        public const int Flight = 0, Update10 = 1, Touch = 2, Nest = 3, Rearm = 4, Screens = 5, Markers = 6, Lights = 7, Logs = 8, N = 9;
        static readonly string[] Names = { "flight", "controller 6Hz", "touch", "nest map", "rearm", "screen apps", "HUD markers", "status lights", "logs app" };
        static readonly double[] s_total = new double[N], s_worst = new double[N];
        static readonly int[] s_calls = new int[N];
        static readonly double TickMs = 1000.0 / Stopwatch.Frequency;

        public static long Start() { return Stopwatch.GetTimestamp(); }
        public static void Stop(int k, long start)
        {
            double ms = (Stopwatch.GetTimestamp() - start) * TickMs;
            s_total[k] += ms; s_calls[k]++; if (ms > s_worst[k]) s_worst[k] = ms;
        }

        /// One line per minute: total ms, calls, worst single call, per probe.
        public static string Report(double seconds, bool reset)
        {
            var b = new StringBuilder("perf over " + seconds.ToString("0") + " s:");
            bool any = false;
            for (int k = 0; k < N; k++)
            {
                if (s_calls[k] == 0) continue; any = true;
                b.Append(' ').Append(Names[k]).Append(' ').Append(s_total[k].ToString("0.0")).Append(" ms/").Append(s_calls[k]).Append(" calls (")
                 .Append((s_total[k] / Math.Max(1, seconds)).ToString("0.00")).Append(" ms/s, worst ").Append(s_worst[k].ToString("0.00")).Append(");");
            }
            if (reset) for (int k = 0; k < N; k++) { s_total[k] = 0; s_worst[k] = 0; s_calls[k] = 0; }
            return any ? b.ToString() : null;
        }
    }

    // ---------------------------------------------------------------- statistics (server keeps, clients show)
    public static class Stats
    {
        const string File = "stats.csv";
        class Row { public string Who, Faction = ""; public int Shots, Hits; public double Best = double.MaxValue, Fuel; public int FuelN; }
        static readonly Dictionary<string, Row> s_rows = new Dictionary<string, Row>();
        static bool s_loaded;
        public static string ClientText = "";   // what the LCD app shows

        static void Load()
        {
            if (s_loaded) return; s_loaded = true;
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInWorldStorage(File, typeof(Stats))) return;
                using (var r = MyAPIGateway.Utilities.ReadFileInWorldStorage(File, typeof(Stats)))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        if (line.Length == 0 || line[0] == '#') continue;
                        var f = line.Split('\t'); if (f.Length < 6) continue;
                        var row = new Row { Who = f[0] };
                        int.TryParse(f[1], out row.Shots); int.TryParse(f[2], out row.Hits);
                        double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out row.Best);
                        double.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out row.Fuel); int.TryParse(f[5], out row.FuelN);
                        if (f.Length > 6) row.Faction = f[6];
                        s_rows[row.Who] = row;
                    }
                }
            }
            catch (Exception e) { Credit.Log("stats: could not read: " + e.Message); }
        }

        /// Server: one finished flight. hit = it detonated within fuse range of its target.
        public static void Add(string who, string faction, bool hit, double closest, double fuelPct)
        {
            Load();
            if (string.IsNullOrEmpty(who)) who = "unknown";
            Row r; if (!s_rows.TryGetValue(who, out r)) { r = new Row { Who = who }; s_rows[who] = r; }
            if (!string.IsNullOrEmpty(faction)) r.Faction = faction;
            r.Shots++; if (hit) r.Hits++;
            if (closest >= 0 && closest < r.Best) r.Best = closest;
            if (fuelPct >= 0) { r.Fuel += fuelPct; r.FuelN++; }
            try
            {
                using (var w = MyAPIGateway.Utilities.WriteFileInWorldStorage(File, typeof(Stats)))
                {
                    w.WriteLine("# who\tshots\thits\tbest closest m\tfuel % sum\tfuel samples\tfaction");
                    foreach (var x in s_rows.Values) w.WriteLine(x.Who + "\t" + x.Shots + "\t" + x.Hits + "\t" + x.Best.ToString("R", CultureInfo.InvariantCulture) + "\t" + x.Fuel.ToString("R", CultureInfo.InvariantCulture) + "\t" + x.FuelN + "\t" + x.Faction);
                }
            }
            catch (Exception e) { Credit.Log("stats: could not write: " + e.Message); }
            Publish();
        }

        /// Server: the table as text lines, to everyone.
        public static void Publish()
        {
            Load();
            var list = new List<Row>(s_rows.Values);
            list.Sort((a, b) => b.Hits != a.Hits ? b.Hits.CompareTo(a.Hits) : a.Shots.CompareTo(b.Shots));
            var sb = new StringBuilder();
            foreach (var r in list)
                sb.Append(r.Who.Replace('|', '/').Replace('\n', ' ')).Append('|').Append(r.Shots).Append('|').Append(r.Hits).Append('|')
                  .Append(r.Best < double.MaxValue ? r.Best.ToString("0.0", CultureInfo.InvariantCulture) : "-").Append('|')
                  .Append(r.FuelN > 0 ? (r.Fuel / r.FuelN).ToString("0", CultureInfo.InvariantCulture) : "-").Append('\n');
            // faction totals: "F|tag|shots|hits|best|fuel"
            var fac = new Dictionary<string, Row>();
            foreach (var r in list)
            {
                if (string.IsNullOrEmpty(r.Faction)) continue;
                Row t; if (!fac.TryGetValue(r.Faction, out t)) { t = new Row { Who = r.Faction }; fac[r.Faction] = t; }
                t.Shots += r.Shots; t.Hits += r.Hits; if (r.Best < t.Best) t.Best = r.Best; t.Fuel += r.Fuel; t.FuelN += r.FuelN;
            }
            var fl = new List<Row>(fac.Values);
            fl.Sort((a, b) => b.Hits != a.Hits ? b.Hits.CompareTo(a.Hits) : a.Shots.CompareTo(b.Shots));
            foreach (var r in fl)
                sb.Append("F|").Append(r.Who.Replace('|', '/')).Append('|').Append(r.Shots).Append('|').Append(r.Hits).Append('|')
                  .Append(r.Best < double.MaxValue ? r.Best.ToString("0.0", CultureInfo.InvariantCulture) : "-").Append('|')
                  .Append(r.FuelN > 0 ? (r.Fuel / r.FuelN).ToString("0", CultureInfo.InvariantCulture) : "-").Append('\n');
            ClientText = sb.ToString();
            if (MissileSession.Instance != null) MissileSession.Instance.SendStats(ClientText);
        }
    }

    /// PURE layout of the stats app.
    public static class StatsLayout
    {
        static readonly Color Bg = new Color(6, 12, 24), Panel = new Color(14, 26, 46), Line = new Color(40, 110, 200), Txt = new Color(200, 225, 255), Dim = new Color(100, 130, 170), Ok = new Color(60, 220, 110), Cyan = new Color(80, 200, 255);

        public static void Build(string data, RectangleF vp, List<MySprite> o)
        {
            float s = Math.Max(0.5f, Math.Min(vp.Width / 512f, vp.Height / 512f)), W = vp.Width, H = vp.Height;
            var p0 = vp.Position;
            Rect(o, p0, vp.Size, Bg);
            Rect(o, p0, new Vector2(W, 62 * s), Panel);
            Rect(o, p0 + new Vector2(0, 62 * s), new Vector2(W, 2 * s), Line);
            Text(o, "MISSILE STATS", p0 + new Vector2(14 * s, 8 * s), 0.8f * s, Txt, TextAlignment.LEFT);
            Text(o, "hit = detonated within fuse range of its target", p0 + new Vector2(14 * s, 38 * s), 0.42f * s, Dim, TextAlignment.LEFT);
            float y = 74 * s;
            float[] cx = { 14, 0.50f, 0.64f, 0.78f, 0.95f };
            Text(o, "PLAYER", p0 + new Vector2(cx[0] * s, y), 0.48f * s, Dim, TextAlignment.LEFT);
            Text(o, "SHOTS", p0 + new Vector2(cx[1] * W, y), 0.48f * s, Dim, TextAlignment.RIGHT);
            Text(o, "HITS", p0 + new Vector2(cx[2] * W, y), 0.48f * s, Dim, TextAlignment.RIGHT);
            Text(o, "BEST m", p0 + new Vector2(cx[3] * W, y), 0.48f * s, Dim, TextAlignment.RIGHT);
            Text(o, "FUEL %", p0 + new Vector2(cx[4] * W, y), 0.48f * s, Dim, TextAlignment.RIGHT);
            y += 26 * s;
            var lines = (data ?? "").Split('\n');
            int n = 0; bool facHeader = false;
            foreach (var l0 in lines)
            {
                string l = l0;
                if (l.StartsWith("F|"))
                {
                    if (!facHeader)
                    {
                        facHeader = true; y += 8 * s;
                        if (y + 60 * s > H) break;
                        Text(o, "FACTIONS", p0 + new Vector2(cx[0] * s, y), 0.48f * s, Cyan, TextAlignment.LEFT); y += 26 * s;
                    }
                    l = l.Substring(2);
                }
                var f = l.Split('|'); if (f.Length < 5) continue;
                if (y + 30 * s > H) break;
                if (n % 2 == 0) Rect(o, p0 + new Vector2(6 * s, y - 2 * s), new Vector2(W - 12 * s, 28 * s), Panel);
                Text(o, f[0].Length > 18 ? f[0].Substring(0, 17) + "~" : f[0], p0 + new Vector2(cx[0] * s, y), 0.56f * s, Txt, TextAlignment.LEFT);
                Text(o, f[1], p0 + new Vector2(cx[1] * W, y), 0.56f * s, Txt, TextAlignment.RIGHT);
                Text(o, f[2], p0 + new Vector2(cx[2] * W, y), 0.56f * s, Ok, TextAlignment.RIGHT);
                Text(o, f[3], p0 + new Vector2(cx[3] * W, y), 0.56f * s, Cyan, TextAlignment.RIGHT);
                Text(o, f[4], p0 + new Vector2(cx[4] * W, y), 0.56f * s, Dim, TextAlignment.RIGHT);
                y += 30 * s; n++;
            }
            if (n == 0) Text(o, "No flights yet", p0 + new Vector2(W / 2, y + 20 * s), 0.6f * s, Dim, TextAlignment.CENTER);
        }

        static void Rect(List<MySprite> o, Vector2 tl, Vector2 size, Color c) { o.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", tl + size / 2, size, c, null, TextAlignment.CENTER, 0f)); }
        static void Text(List<MySprite> o, string t, Vector2 pos, float scale, Color c, TextAlignment a) { var sp = MySprite.CreateText(t, "White", c, scale, a); sp.Position = pos; o.Add(sp); }
    }

    [MyTextSurfaceScript("HopelessMissileStats", "Missile Stats")]
    public class StatsScreen : MyTSSCommon
    {
        readonly List<MySprite> m_sprites = new List<MySprite>(64);
        public StatsScreen(Sandbox.ModAPI.Ingame.IMyTextSurface surface, VRage.Game.ModAPI.Ingame.IMyCubeBlock block, Vector2 size) : base(surface, block, size) { }
        public override ScriptUpdate NeedsUpdate { get { return ScriptUpdate.Update100; } }
        public override void Run()
        {
            base.Run();
            long t0 = Perf.Start();
            var vp = new RectangleF((Surface.TextureSize - Surface.SurfaceSize) / 2f, Surface.SurfaceSize);
            m_sprites.Clear();
            StatsLayout.Build(Stats.ClientText, vp, m_sprites);
            using (var f = Surface.DrawFrame()) foreach (var sp in m_sprites) f.Add(sp);
            Perf.Stop(Perf.Screens, t0);
        }
    }

    // ---------------------------------------------------------------- HUD markers (client)
    public static class Markers
    {
        static readonly Dictionary<long, IMyGps> s_gps = new Dictionary<long, IMyGps>();
        static readonly Dictionary<long, string> s_lastState = new Dictionary<long, string>();
        static readonly List<long> s_gone = new List<long>();
        public static bool On = true;      // the player's own switch: /hm markers

        public static void Update(int tick)
        {
            if (tick % 10 != 0 || MyAPIGateway.Session == null || MyAPIGateway.Session.Player == null || MissileSession.Instance == null) return;
            long t0 = Perf.Start();
            long me = MyAPIGateway.Session.Player.IdentityId;
            bool show = On && Config.Markers;
            var seen = new HashSet<long>();
            foreach (var c in MissileSession.Instance.Controllers.Values)
            {
                if (c.Block == null || c.Block.Closed || c.Block.OwnerId != me) continue;
                long id = c.Block.EntityId;
                string st = c.Hud.State;
                string last; s_lastState.TryGetValue(id, out last);
                if (last != null && last != st && (st == "Complete" || st == "Failed"))
                    MyAPIGateway.Utilities.ShowNotification(c.Block.CustomName + ": " + (st == "Complete" ? "FLIGHT COMPLETE" : "FLIGHT FAILED") + (c.Hud.Dist >= 0 ? ", last distance " + c.Hud.Dist.ToString("0") + " m" : ""), 4000, st == "Complete" ? "White" : "Red");
                s_lastState[id] = st;
                if (!show || !c.FlyingAnySide) continue;
                seen.Add(id);
                string name = "> " + c.Block.CustomName + " " + st.ToUpperInvariant() + (c.Hud.Dist >= 0 ? " " + (c.Hud.Dist >= 10000 ? (c.Hud.Dist / 1000).ToString("0.0") + " km" : c.Hud.Dist.ToString("0") + " m") : "") + (c.Hud.Armed ? " ARMED" : "");
                IMyGps g;
                if (!s_gps.TryGetValue(id, out g))
                {
                    g = MyAPIGateway.Session.GPS.Create(name, "Hopeless Missile in flight", c.Block.GetPosition(), true, true);
                    MyAPIGateway.Session.GPS.AddLocalGps(g);
                    s_gps[id] = g;
                }
                g.Name = name; g.Coords = c.Block.GetPosition();
            }
            s_gone.Clear();
            foreach (var kv in s_gps) if (!seen.Contains(kv.Key)) s_gone.Add(kv.Key);
            foreach (var id in s_gone) { try { MyAPIGateway.Session.GPS.RemoveLocalGps(s_gps[id]); } catch { } s_gps.Remove(id); }
            Perf.Stop(Perf.Markers, t0);
        }

        public static void Clear()
        {
            foreach (var g in s_gps.Values) try { MyAPIGateway.Session.GPS.RemoveLocalGps(g); } catch { }
            s_gps.Clear(); s_lastState.Clear();
        }
    }
}
