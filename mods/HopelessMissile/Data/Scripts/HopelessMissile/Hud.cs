// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using VRage.Game.GUI.TextPanel;
using VRageMath;

namespace HopelessMissile
{
    /// Everything the screen app shows. Built on the server, sent to clients as one short line.
    public class HudData
    {
        public string State = "Idle", Mode = "HOST", Target = "", Capture = "", Problems = "", Warning = "", Parent = "", RangeText = "", Notice = "", Damage = "", Fault = "";
        public bool RangeOk;
        public bool Flying, Ready, Armed, Terminal, Auto = true, Cluster;
        public float T, Dist = -1, Vel, Closing, Clear, Track, ArmDelay, ArmDist, HostDist = -1, Fuse, NavN, TermN, TermRange;
        // pre-launch checklist (server counts every 3 s)
        public int Thr, Gyro, War, LaunchTags, ClusterTags, Released, ReleaseLimit, Cam, Riders;
        public float FwdKN, OtherKN;
        public long HostGrid;              // in flight: the grid it launched from (launcher app lists it there)

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string Clean(string s) { return (s ?? "").Replace(";", ",").Replace("=", ":").Replace("\n", " "); }

        public string Serialize()
        {
            var b = new StringBuilder(256);
            Action<string, string> a = (k, v) => b.Append(k).Append('=').Append(v).Append(';');
            a("S", Clean(State)); a("M", Clean(Mode)); a("Tg", Clean(Target)); a("Cp", Clean(Capture)); a("Pr", Clean(Problems)); a("W", Clean(Warning)); a("Pa", Clean(Parent)); a("Rg", Clean(RangeText)); a("Nt", Clean(Notice)); a("Dm", Clean(Damage)); a("Ft", Clean(Fault)); a("Ro", RangeOk ? "1" : "0"); a("Hg", HostGrid.ToString(Inv));
            int f = (Flying ? 1 : 0) | (Ready ? 2 : 0) | (Armed ? 4 : 0) | (Terminal ? 8 : 0) | (Auto ? 16 : 0) | (Cluster ? 32 : 0);
            a("F", f.ToString(Inv));
            foreach (var kv in new[] { "T", "D", "V", "C", "Cl", "Tr", "Ad", "Am", "Hd", "Fu", "N", "TN", "TR", "Fk", "Ok" })
                a(kv, Num(kv).ToString("0.##", Inv));
            foreach (var kv in new[] { "Th", "Gy", "Wa", "Lt", "Ct", "Rl", "RL", "Cm", "Ri" }) a(kv, Int(kv).ToString(Inv));
            return b.ToString();
        }

        float Num(string k)
        {
            switch (k)
            {
                case "T": return T; case "D": return Dist; case "V": return Vel; case "C": return Closing; case "Cl": return Clear;
                case "Tr": return Track; case "Ad": return ArmDelay; case "Am": return ArmDist; case "Hd": return HostDist; case "Fu": return Fuse;
                case "N": return NavN; case "TN": return TermN; case "TR": return TermRange; case "Fk": return FwdKN; default: return OtherKN;
            }
        }
        int Int(string k)
        {
            switch (k) { case "Th": return Thr; case "Gy": return Gyro; case "Wa": return War; case "Lt": return LaunchTags; case "Ct": return ClusterTags; case "Rl": return Released; case "Cm": return Cam; case "Ri": return Riders; default: return ReleaseLimit; }
        }

        public static HudData Parse(string s)
        {
            var h = new HudData();
            if (string.IsNullOrEmpty(s)) return h;
            foreach (var part in s.Split(';'))
            {
                int e = part.IndexOf('='); if (e <= 0) continue;
                string k = part.Substring(0, e), v = part.Substring(e + 1);
                float f; int i;
                float.TryParse(v, NumberStyles.Float, Inv, out f); int.TryParse(v, NumberStyles.Integer, Inv, out i);
                switch (k)
                {
                    case "S": h.State = v; break; case "M": h.Mode = v; break; case "Tg": h.Target = v; break; case "Cp": h.Capture = v; break;
                    case "Pr": h.Problems = v; break; case "W": h.Warning = v; break; case "Pa": h.Parent = v; break; case "Rg": h.RangeText = v; break; case "Nt": h.Notice = v; break; case "Dm": h.Damage = v; break; case "Ft": h.Fault = v; break; case "Ro": h.RangeOk = v == "1"; break; case "Hg": long.TryParse(v, NumberStyles.Integer, Inv, out h.HostGrid); break;
                    case "F": h.Flying = (i & 1) != 0; h.Ready = (i & 2) != 0; h.Armed = (i & 4) != 0; h.Terminal = (i & 8) != 0; h.Auto = (i & 16) != 0; h.Cluster = (i & 32) != 0; break;
                    case "T": h.T = f; break; case "D": h.Dist = f; break; case "V": h.Vel = f; break; case "C": h.Closing = f; break;
                    case "Cl": h.Clear = f; break; case "Tr": h.Track = f; break; case "Ad": h.ArmDelay = f; break; case "Am": h.ArmDist = f; break;
                    case "Hd": h.HostDist = f; break; case "Fu": h.Fuse = f; break; case "N": h.NavN = f; break; case "TN": h.TermN = f; break;
                    case "TR": h.TermRange = f; break; case "Fk": h.FwdKN = f; break; case "Ok": h.OtherKN = f; break;
                    case "Th": h.Thr = i; break; case "Gy": h.Gyro = i; break; case "Wa": h.War = i; break; case "Lt": h.LaunchTags = i; break;
                    case "Ct": h.ClusterTags = i; break; case "Rl": h.Released = i; break; case "RL": h.ReleaseLimit = i; break; case "Cm": h.Cam = i; break; case "Ri": h.Riders = i; break;
                }
            }
            return h;
        }

        /// Plain text for the terminal's detailed info and the PB property HM.Status.
        public string ToText()
        {
            var sb = new StringBuilder();
            sb.Append("State: ").Append(State);
            if (Flying)
            {
                sb.Append("  t=").Append(T.ToString("0.0")).Append(" s\n");
                sb.Append("Target: ").Append(Target.Length > 0 ? Target : "none");
                if (Dist >= 0) sb.Append("  ").Append(Dist.ToString("0")).Append(" m");
                sb.Append("\nWarheads: ").Append(Armed ? "ARMED" : "SAFE");
                if (Capture.Length > 0) sb.Append("\nLaunch: ").Append(Capture);
            }
            else
            {
                sb.Append(State == "Riding" ? "  (rides on '" + Parent + "', released by its [Cluster] link)" : Ready ? "  (ready for launch)" : "").Append('\n');
                sb.Append("Mode: ").Append(Mode).Append(Auto ? ", auto-launch on separation" : ", launch on command only");
                sb.Append("\nForward thrust ").Append(FwdKN.ToString("0.#")).Append(" kN, gyros ").Append(Gyro).Append(", warheads ").Append(War);
            }
            if (Warning.Length > 0) sb.Append("\nWARNING: ").Append(Warning);
            return sb.ToString();
        }
    }

    /// The "Missile Controller" screen app layout: data in, sprites (and touch buttons) out. Pure code (no
    /// game state), so the same function is run offline to render the preview and to test the clicks.
    public static class HudLayout
    {
        // palette
        // palette, set from the screen theme at the start of each frame
        static Color Bg, Panel, Line, Txt, Dim, Ok, Warn, Bad, Cyan, Mag, BtnBg, BtnHover, BtnDown, BtnOff;
        static int s_theme = -1;

        public static void Theme(int t)
        {
            if (t == s_theme) return; s_theme = t;
            Ok = new Color(60, 220, 110); Warn = new Color(255, 185, 40); Bad = new Color(255, 70, 60); Mag = new Color(230, 110, 255);
            switch (t)
            {
                case 1: // amber
                    Bg = new Color(16, 10, 4); Panel = new Color(36, 24, 10); Line = new Color(200, 120, 30); Txt = new Color(255, 214, 160); Dim = new Color(170, 120, 70); Cyan = new Color(255, 190, 90);
                    BtnBg = new Color(54, 34, 12); BtnHover = new Color(90, 58, 20); BtnDown = new Color(150, 96, 30); BtnOff = new Color(28, 18, 8); break;
                case 2: // green phosphor
                    Bg = new Color(4, 14, 8); Panel = new Color(10, 32, 18); Line = new Color(40, 170, 80); Txt = new Color(170, 255, 190); Dim = new Color(90, 150, 105); Cyan = new Color(120, 255, 170);
                    BtnBg = new Color(14, 50, 26); BtnHover = new Color(24, 84, 44); BtnDown = new Color(40, 140, 70); BtnOff = new Color(8, 24, 14); break;
                case 3: // night: red only, low glare
                    Bg = new Color(8, 0, 0); Panel = new Color(24, 4, 4); Line = new Color(120, 20, 20); Txt = new Color(230, 90, 80); Dim = new Color(140, 50, 45); Cyan = new Color(255, 110, 90);
                    Ok = new Color(200, 110, 60); Warn = new Color(230, 120, 50); Bad = new Color(255, 50, 40); Mag = new Color(220, 80, 120);
                    BtnBg = new Color(40, 8, 8); BtnHover = new Color(70, 14, 14); BtnDown = new Color(120, 24, 24); BtnOff = new Color(18, 3, 3); break;
                default: // blue
                    Bg = new Color(6, 12, 24); Panel = new Color(14, 26, 46); Line = new Color(40, 110, 200); Txt = new Color(200, 225, 255); Dim = new Color(100, 130, 170); Cyan = new Color(80, 200, 255);
                    BtnBg = new Color(22, 42, 72); BtnHover = new Color(38, 74, 122); BtnDown = new Color(60, 120, 190); BtnOff = new Color(14, 22, 36); break;
            }
        }
        const string Font = "White";

        static HudLayout() { Theme(0); }

        /// State colour in the current theme (controller screen).
        public static Color StateColor(HudData h) { return StateColor(h, Ok, Warn, Bad, Cyan, Mag, Dim, Txt); }

        /// State colour in the fixed blue theme (launcher app and others).
        public static Color StateColorFixed(HudData h)
        {
            return StateColor(h, new Color(60, 220, 110), new Color(255, 185, 40), new Color(255, 70, 60), new Color(80, 200, 255), new Color(230, 110, 255), new Color(100, 130, 170), new Color(200, 225, 255));
        }

        static Color StateColor(HudData h, Color Ok, Color Warn, Color Bad, Color Cyan, Color Mag, Color Dim, Color Txt)
        {
            switch (h.State)
            {
                case "Ready": return Ok;
                case "Riding": return Mag;
                case "Idle": return Warn;
                case "LaunchDetected": case "Clearance": case "TrackingDelay": case "Acquisition": return Warn;
                case "Cruise": return Cyan;
                case "Terminal": return Bad;
                case "Operator": return Mag;
                case "ClusterDeploy": return Mag;
                case "TargetLost": case "Failed": return Bad;
                case "Complete": return Dim;
                default: return Txt;
            }
        }

        static string StateName(string s)
        {
            switch (s)
            {
                case "LaunchDetected": return "LAUNCH";
                case "TrackingDelay": return "TRACKING";
                case "Acquisition": return "ACQUIRE";
                case "ClusterDeploy": return "CLUSTER";
                case "Operator": return "TV GUIDED";
                case "TargetLost": return "TGT LOST";
                default: return s.ToUpperInvariant();
            }
        }

        /// vp = drawable viewport in surface pixels. st = the controller's settings (null: use h).
        /// ui = touch state (null: no touch, buttons are drawn but not registered). tick drives the blink.
        public static void Build(HudData h, Settings st, TouchUi ui, RectangleF vp, int tick, List<MySprite> o)
        {
            float W = vp.Width, H = vp.Height, s = Math.Min(W / 512f, H / 419f);
            Vector2 p0 = vp.Position;
            Func<float, float, Vector2> P = (x, y) => p0 + new Vector2(x * W, y * H);
            if (ui != null) ui.Hits.Clear();
            Theme(st != null ? st.Theme : 0);
            string mode = st != null ? (st.Mode == TargetMode.GpsNeighbourhood ? "GPS" : "HOST") : h.Mode;
            bool done = h.State == "Complete" || h.State == "Failed";

            Rect(o, P(0, 0), new Vector2(W, H), Bg);
            // header
            Rect(o, P(0, 0), new Vector2(W, H * 0.105f), Panel);
            Rect(o, P(0, 0.105f), new Vector2(W, 2 * s), Line);
            Text(o, "MISSILE CTRL", P(0.03f, 0.018f), 0.8f * s, Txt, TextAlignment.LEFT);
            Badge(o, mode, P(0.97f, 0.018f), s, mode == "GPS" ? Cyan : Warn);
            if (ui != null && !h.Flying && h.State != "Complete" && h.State != "Failed")
                Button(o, ui, Btn.Test, new RectangleF(P(0.97f, 0.018f) - new Vector2(70 * s + 86 * s, 0), new Vector2(78 * s, 28 * s)), "", "TEST", true, null, Cyan, s);

            // state line
            var sc = StateColor(h);
            bool blink = (tick / 3) % 2 == 0;
            Text(o, StateName(h.State), P(0.5f, 0.118f), 1.65f * s, (h.State == "Terminal" || h.State == "TargetLost") && !blink ? sc * 0.6f : sc, TextAlignment.CENTER);

            // one line under the state: toast > problem > (warning alternating with status) > status
            bool auto = st != null ? st.AutoLaunch : h.Auto;
            string sub = h.Flying ? "T+" + h.T.ToString("0.0") + " s" + (h.Terminal ? "   TERMINAL N " + h.TermN.ToString("0.#") : "")
                       : h.State == "Riding" ? "ON " + Trim(h.Parent.ToUpperInvariant(), 22) + " - waits for release"
                       : h.Ready ? (auto ? "READY - separate or press LAUNCH" : "READY - press LAUNCH")
                       : h.State == "Complete" ? "Flight complete - RESET to reuse" : h.State == "Failed" ? "Flight failed - see log, RESET to reuse"
                       : "NOT READY";
            float ly = 0.258f, lh = 0.058f;
            if (ui != null && ui.Draw < ui.ToastUntil)
            {
                Rect(o, P(0.02f, ly), new Vector2(W * 0.96f, H * lh), new Color(60, 46, 6));
                Text(o, Trim(ui.Toast, 44), P(0.5f, ly + 0.006f), 0.56f * s, Warn, TextAlignment.CENTER);
            }
            else if (h.Notice.Length > 0)
            {
                bool good = h.Notice.Contains(" OK");
                Rect(o, P(0.02f, ly), new Vector2(W * 0.96f, H * lh), good ? new Color(10, 50, 24) : new Color(70, 10, 10));
                Text(o, Trim(h.Notice, 46), P(0.5f, ly + 0.006f), 0.52f * s, good ? Ok : Bad, TextAlignment.CENTER);
            }
            else if (h.Problems.Length > 0 || (h.Warning.Length > 0 && (tick / 12) % 2 == 0))
            {
                Rect(o, P(0.02f, ly), new Vector2(W * 0.96f, H * lh), new Color(70, 10, 10));
                Text(o, Trim(h.Problems.Length > 0 ? h.Problems : h.Warning, 46), P(0.5f, ly + 0.006f), 0.52f * s, Bad, TextAlignment.CENTER);
            }
            else Text(o, sub, P(0.5f, ly + 0.004f), 0.6f * s, Dim, TextAlignment.CENTER);

            // page
            int page = ui != null && !h.Flying ? ui.Page : 0;
            if (h.Flying) Flight(h, o, P, W, H, s);
            else if (page == 0) Checklist(h, o, P, W, H, s);
            else if (page == Btn.PresetPage) PresetPage(ui, o, P, W, H, s);
            else Setup(st, page, ui, o, P, W, H, s, true);

            // touch bar
            Bar(h, st, ui, o, P, W, H, s, done);

            // cursor: where the aim is, so the player sees what a click will hit
            if (ui != null && ui.Over)
            {
                var at = new Vector2(ui.X, ui.Y);
                o.Add(new MySprite(SpriteType.TEXTURE, "Circle", at, new Vector2(14 * s, 14 * s), Color.White, null, TextAlignment.CENTER, 0f));
                o.Add(new MySprite(SpriteType.TEXTURE, "Circle", at, new Vector2(7 * s, 7 * s), Bg, null, TextAlignment.CENTER, 0f));
            }
        }

        // ---------------- bottom bar ----------------
        const float BarY = 0.815f, BarH = 0.17f, BarX = 0.02f, BarGap = 0.015f;
        static float SlotW { get { return (0.96f - 3 * BarGap) / 4f; } }

        static RectangleF Slot(Func<float, float, Vector2> P, float W, float H, int i, int span = 1)
        {
            var a = P(BarX + i * (SlotW + BarGap), BarY);
            return new RectangleF(a, new Vector2((SlotW * span + BarGap * (span - 1)) * W, BarH * H));
        }

        static void Bar(HudData h, Settings st, TouchUi ui, List<MySprite> o, Func<float, float, Vector2> P, float W, float H, float s, bool done)
        {
            if (h.Flying)
            {
                Button(o, ui, Btn.Tv, Slot(P, W, H, 0), "MISSILE CAMERA", "TV VIEW", h.Cam > 0, "No camera on this missile", Mag, s);
                var info = Slot(P, W, H, 1, 3);
                Rect(o, info.Position, info.Size, Panel);
                Text(o, "N " + h.NavN.ToString("0.#") + "/" + h.TermN.ToString("0.#") + "   FUSE " + h.Fuse.ToString("0") + " m   TERM " + h.TermRange.ToString("0") + " m",
                    info.Position + new Vector2(info.Width / 2, 12 * s), 0.5f * s, Dim, TextAlignment.CENTER);
                Text(o, "ARM " + h.ArmDelay.ToString("0.#") + " s / " + h.ArmDist.ToString("0") + " m" + (h.HostDist >= 0 ? "   HOST " + h.HostDist.ToString("0") + " m" : ""),
                    info.Position + new Vector2(info.Width / 2, 38 * s), 0.5f * s, Dim, TextAlignment.CENTER);
                return;
            }
            if (ui != null && ui.ConfirmingLaunch)
            {
                int left = Math.Max(0, (ui.ConfirmUntil - ui.Draw + 5) / 6);
                Button(o, ui, Btn.Go, Slot(P, W, H, 0), "CONFIRM", "LAUNCH", true, null, Bad, s);
                Button(o, ui, Btn.GoTv, Slot(P, W, H, 1), "CONFIRM", "LAUNCH+TV", h.Cam > 0, "No camera: use LAUNCH", Bad, s);
                var r = Slot(P, W, H, 2);
                Text(o, left + " s", r.Position + new Vector2(r.Width / 2, 18 * s), 0.9f * s, Warn, TextAlignment.CENTER);
                Button(o, ui, Btn.Cancel, Slot(P, W, H, 3), "", "CANCEL", true, null, Txt, s);
                return;
            }
            string mode = st != null ? (st.Mode == TargetMode.GpsNeighbourhood ? "GPS" : "HOST") : h.Mode;
            bool auto = st != null ? st.AutoLaunch : h.Auto;
            int page = ui != null ? ui.Page : 0;
            if (done)
            {
                Button(o, ui, Btn.Reset, Slot(P, W, H, 0, 2), "CONTROLLER", "RESET", true, null, Warn, s);
            }
            else
            {
                Button(o, ui, Btn.Mode, Slot(P, W, H, 0), "TARGET MODE", mode, true, null, mode == "GPS" ? Cyan : Warn, s);
                Button(o, ui, Btn.Auto, Slot(P, W, H, 1), "AUTO LAUNCH", auto ? "ON" : "OFF", true, null, auto ? Ok : Dim, s);
            }
            Button(o, ui, Btn.Page, Slot(P, W, H, 2), page == 0 ? "CHECKLIST" : page == Btn.PresetPage ? "PRESETS" : "SETTINGS " + page + "/" + (Btn.Pages - 2), "PAGE " + (page + 1) + "/" + Btn.Pages, true, null, Txt, s);
            bool riding = h.State == "Riding";
            if (!done) Button(o, ui, Btn.Launch, Slot(P, W, H, 3), "", "LAUNCH", h.Ready && !riding,
                riding ? "Riding: launch the parent missile" : h.Problems.Length > 0 ? Trim(h.Problems, 44) : "Not ready - see checklist", Bad, s);
        }

        static void Button(List<MySprite> o, TouchUi ui, int id, RectangleF r, string caption, string value, bool enabled, string why, Color accent, float s)
        {
            bool hover = ui != null && ui.Hover == id, down = ui != null && ui.Pressed == id && hover;
            var bg = !enabled ? BtnOff : down ? BtnDown : hover ? BtnHover : BtnBg;
            Rect(o, r.Position, r.Size, bg);
            Rect(o, r.Position, new Vector2(r.Width, 3 * s), enabled ? accent : Dim * 0.5f);
            var c = enabled ? accent : Dim * 0.7f;
            float cx = r.X + r.Width / 2;
            if (caption.Length > 0)
            {
                Text(o, caption, new Vector2(cx, r.Y + 9 * s), 0.42f * s, enabled ? Dim : Dim * 0.7f, TextAlignment.CENTER);
                Text(o, value, new Vector2(cx, r.Y + 30 * s), Fit(value, r.Width, 0.68f, s), c, TextAlignment.CENTER);
            }
            else Text(o, value, new Vector2(cx, r.Y + r.Height / 2 - 14 * s), Fit(value, r.Width, 0.8f, s), c, TextAlignment.CENTER);
            if (ui != null) ui.Hits.Add(new Hit { R = r, Id = id, Enabled = enabled, Why = why });
        }

        /// Text scale that keeps a label inside a width (SE "White" glyphs are about 0.55 em wide at scale 1 = 28 px).
        static float Fit(string t, float width, float want, float s)
        {
            float need = t.Length * 15.5f * s;
            return need * want <= width * 0.9f ? want * s : Math.Max(0.4f, width * 0.9f / need) * s;
        }

        // ---------------- pages ----------------
        const float ContentY = 0.33f, ContentH = 0.47f;

        static void Flight(HudData h, List<MySprite> o, Func<float, float, Vector2> P, float W, float H, float s)
        {
            // target panel
            Rect(o, P(0.03f, ContentY), new Vector2(W * 0.56f, H * ContentH), Panel);
            Text(o, "TGT", P(0.05f, 0.345f), 0.55f * s, Dim, TextAlignment.LEFT);
            Text(o, Trim(h.Target.Length > 0 ? h.Target : "none", 20), P(0.05f, 0.40f), 0.7f * s, Txt, TextAlignment.LEFT);
            Text(o, "RNG", P(0.05f, 0.49f), 0.55f * s, Dim, TextAlignment.LEFT);
            Text(o, h.Dist >= 0 ? Range(h.Dist) : "---", P(0.05f, 0.54f), 1.05f * s, h.Terminal ? Bad : Cyan, TextAlignment.LEFT);
            Text(o, "VC " + h.Closing.ToString("0") + " m/s   V " + h.Vel.ToString("0"), P(0.05f, 0.665f), 0.52f * s, Dim, TextAlignment.LEFT);
            if (h.Damage.Length > 0) Text(o, h.Damage, P(0.05f, 0.725f), 0.48f * s, Bad, TextAlignment.LEFT);

            // warhead panel
            var wc = h.Armed ? Bad : Ok;
            Rect(o, P(0.62f, ContentY), new Vector2(W * 0.35f, H * 0.17f), h.Armed ? new Color(80, 10, 10) : Panel);
            Text(o, h.Armed ? "ARMED" : "SAFE", P(0.795f, 0.35f), 0.95f * s, wc, TextAlignment.CENTER);
            if (h.Cluster) Text(o, "CLUSTER " + h.Released + "/" + h.ReleaseLimit, P(0.795f, 0.44f), 0.5f * s, Mag, TextAlignment.CENTER);

            // timers from launch
            Bar(o, "CLR", h.T, h.Clear, P(0.62f, 0.535f), W * 0.35f, s);
            Bar(o, "TRK", h.T, Math.Max(h.Clear, h.Track), P(0.62f, 0.62f), W * 0.35f, s);
            Bar(o, "ARM", h.T, h.ArmDelay, P(0.62f, 0.705f), W * 0.35f, s, h.Armed);
        }

        static void Checklist(HudData h, List<MySprite> o, Func<float, float, Vector2> P, float W, float H, float s)
        {
            Rect(o, P(0.03f, ContentY), new Vector2(W * 0.94f, H * ContentH), Panel);
            float y = 0.338f, dy = 0.065f;
            Row(o, h.FwdKN > 0, "THRUST FWD", h.FwdKN > 0 ? h.FwdKN.ToString("0.#") + " kN" : (h.OtherKN > 0 ? "NOT AT NOSE" : "NONE"), P(0.05f, y), W, s); y += dy;
            Row(o, h.Gyro > 0, "GYROS", h.Gyro.ToString(), P(0.05f, y), W, s); y += dy;
            Row(o, h.War > 0, "WARHEADS", h.War > 0 ? h.War.ToString() : "NONE (inert)", P(0.05f, y), W, s, h.War == 0); y += dy;
            Row(o, true, "LAUNCH LINK", h.LaunchTags > 0 ? h.LaunchTags + " [Launch]" : "own links", P(0.05f, y), W, s); y += dy;
            string cl = h.ClusterTags > 0 ? (h.Cluster ? h.ClusterTags + " [Cluster]" : "OFF") : "none";
            if (h.Riders > 0) cl += ", " + h.Riders + " nested";
            if (h.State == "Riding") cl = "RIDING";
            Row(o, true, "CLUSTER", cl, P(0.05f, y), W, s); y += dy;
            Row(o, true, "CAMERA (TV)", h.Cam > 0 ? "nose camera" : "none", P(0.05f, y), W, s); y += dy;
            Row(o, h.RangeOk, "RANGE EST", h.RangeText.Length > 0 ? h.RangeText : "...", P(0.05f, y), W, s, true);
        }

        /// Presets page: four slots, LOAD and SAVE (SAVE asks for a second tap).
        static void PresetPage(TouchUi ui, List<MySprite> o, Func<float, float, Vector2> P, float W, float H, float s)
        {
            float dy = 0.118f, rh = 0.105f;
            for (int i = 0; i < 4; i++)
            {
                float y = ContentY + i * dy;
                string name = ui != null && ui.PresetNames != null && i < ui.PresetNames.Length && ui.PresetNames[i] != null ? ui.PresetNames[i] : "empty";
                bool empty = name == "empty";
                Rect(o, P(0.03f, y), new Vector2(W * 0.94f, H * rh), Panel);
                Text(o, "P" + (i + 1), P(0.05f, y + 0.024f), 0.62f * s, Txt, TextAlignment.LEFT);
                Text(o, Trim(name, 18), P(0.12f, y + 0.03f), 0.5f * s, empty ? Dim : Cyan, TextAlignment.LEFT);
                var rl = new RectangleF(P(0.62f, y + 0.008f), new Vector2(W * 0.16f, H * (rh - 0.016f)));
                var rs = new RectangleF(P(0.80f, y + 0.008f), new Vector2(W * 0.16f, H * (rh - 0.016f)));
                Button(o, ui, Btn.PresetLoad + i, rl, "", "LOAD", !empty, "P" + (i + 1) + " is empty", Ok, s);
                bool arm = ui != null && ui.Confirming && ui.ConfirmId == Btn.PresetSave + i;
                Button(o, ui, Btn.PresetSave + i, rs, "", arm ? "SURE?" : "SAVE", true, null, arm ? Bad : Warn, s);
            }
        }

        /// Settings page 1..3: four rows, each with - and + (or one ON/OFF switch).
        static void Setup(Settings st, int page, TouchUi ui, List<MySprite> o, Func<float, float, Vector2> P, float W, float H, float s, bool enabled)
        {
            if (st == null) st = new Settings();
            float dy = 0.118f, rh = 0.105f;
            for (int i = 0; i < Btn.RowsPerPage; i++)
            {
                int row = (page - 1) * Btn.RowsPerPage + i;
                if (row >= Btn.RowKey.Length) break;
                float y = ContentY + i * dy;
                Rect(o, P(0.03f, y), new Vector2(W * 0.94f, H * rh), Panel);
                Text(o, Btn.RowName[row], P(0.05f, y + 0.028f), 0.56f * s, Txt, TextAlignment.LEFT);
                string key = Btn.RowKey[row];
                if (key[0] == '#')
                {
                    var r = new RectangleF(P(0.62f, y + 0.008f), new Vector2(W * 0.34f, H * (rh - 0.016f)));
                    if (key == "#Aim")
                        Button(o, ui, Btn.ToggleBase + row, r, "", TouchUi.AimName(st.Aim), enabled, null, st.Aim == AimAt.Center ? Txt : Warn, s);
                    else if (key == "#Access")
                        Button(o, ui, Btn.ToggleBase + row, r, "", TouchUi.AccessName(st.Access), enabled, null, st.Access == FireAccess.BlockAccess ? Txt : Warn, s);
                    else if (key == "#Theme")
                        Button(o, ui, Btn.ToggleBase + row, r, "", TouchUi.ThemeName(st.Theme), enabled, null, Cyan, s);
                    else if (key == "#Training")
                        Button(o, ui, Btn.ToggleBase + row, r, "", st.Training ? "ON" : "OFF", enabled, null, st.Training ? Warn : Dim, s);
                    else if (key == "#CopyBay")
                    {
                        bool arm = ui != null && ui.Confirming && ui.ConfirmId == Btn.CopyBay;
                        Button(o, ui, Btn.CopyBay, r, "", arm ? "SURE?" : "COPY", enabled, null, arm ? Bad : Cyan, s);
                    }
                    else if (key == "#Guard")
                        Button(o, ui, Btn.ToggleBase + row, r, "", st.FriendlyGuard ? "ON" : "OFF", enabled, null, st.FriendlyGuard ? Ok : Bad, s);
                    else
                    {
                        bool on = key == "#Host" ? st.UseHostTarget : st.ClusterOn;
                        Button(o, ui, Btn.ToggleBase + row, r, "", on ? "ON" : "OFF", enabled, null, on ? Ok : Dim, s);
                    }
                }
                else
                {
                    int ni = Settings.NumIndex(key);
                    var d = Settings.Nums[ni];
                    float v = st.Num[ni];
                    string val = (Math.Abs(v) >= 100 ? v.ToString("0") : v.ToString("0.0")) + (d.Unit.Length > 0 ? " " + d.Unit : "");
                    Text(o, val, P(0.555f, y + 0.022f), 0.66f * s, Cyan, TextAlignment.RIGHT);
                    var rm = new RectangleF(P(0.62f, y + 0.008f), new Vector2(W * 0.16f, H * (rh - 0.016f)));
                    var rp = new RectangleF(P(0.80f, y + 0.008f), new Vector2(W * 0.16f, H * (rh - 0.016f)));
                    Button(o, ui, Btn.NumBase + row * 2, rm, "", "-", enabled && v > d.Min, "Minimum " + d.Min + " " + d.Unit, Txt, s);
                    Button(o, ui, Btn.NumBase + row * 2 + 1, rp, "", "+", enabled && v < d.Max, "Maximum " + d.Max + " " + d.Unit, Txt, s);
                }
            }
        }

        static void Row(List<MySprite> o, bool ok, string label, string value, Vector2 at, float W, float s, bool warnOnly = false)
        {
            var c = ok ? Ok : (warnOnly ? Warn : Bad);
            float box = 22 * s;
            o.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", at + new Vector2(box / 2, box / 2 + 3 * s), new Vector2(box, box), c, null, TextAlignment.CENTER, 0f));
            if (ok) o.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", at + new Vector2(box / 2, box / 2 + 3 * s), new Vector2(box * 0.45f, box * 0.45f), Bg, null, TextAlignment.CENTER, 0f));
            Text(o, label, at + new Vector2(box + 10 * s, 0), 0.62f * s, Txt, TextAlignment.LEFT);
            Text(o, value, at + new Vector2(W * 0.88f, 0), 0.62f * s, c, TextAlignment.RIGHT);
        }

        static void Bar(List<MySprite> o, string label, float t, float total, Vector2 at, float w, float s, bool done = false)
        {
            float frac = total <= 0 ? 1 : MathHelper.Clamp(t / total, 0, 1);
            if (done) frac = 1;
            float lw = 46 * s, bh = 14 * s, bw = w - lw - 6 * s;
            Text(o, label, at, 0.5f * s, Dim, TextAlignment.LEFT);
            var b0 = at + new Vector2(lw, 6 * s);
            Rect(o, b0, new Vector2(bw, bh), new Color(30, 45, 70));
            // the ARM bar is green only when the warheads really are armed (time AND safe distance)
            bool complete = frac >= 1 && (label != "ARM" || done);
            Rect(o, b0, new Vector2(bw * frac, bh), complete ? Ok : Warn);
        }

        static void Badge(List<MySprite> o, string t, Vector2 topRight, float s, Color c)
        {
            float w = 70 * s, h = 28 * s;
            o.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", topRight + new Vector2(-w / 2, h / 2), new Vector2(w, h), c * 0.35f, null, TextAlignment.CENTER, 0f));
            Text(o, t, topRight + new Vector2(-w / 2, 2 * s), 0.6f * s, c, TextAlignment.CENTER);
        }

        static void Rect(List<MySprite> o, Vector2 topLeft, Vector2 size, Color c)
        {
            o.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", topLeft + size / 2, size, c, null, TextAlignment.CENTER, 0f));
        }

        static void Text(List<MySprite> o, string t, Vector2 pos, float scale, Color c, TextAlignment a)
        {
            var sp = MySprite.CreateText(t, Font, c, scale, a);
            sp.Position = pos;
            o.Add(sp);
        }

        static string Range(float d) { return d >= 10000 ? (d / 1000).ToString("0.0") + " km" : d.ToString("0") + " m"; }
        static string Trim(string t, int n) { return t.Length <= n ? t : t.Substring(0, n - 1) + "~"; }
    }
}
