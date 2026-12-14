// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// 0.11.0 screen apps: "Missile Track" (top-down track of the last flight from this ship) and
// "Missile Help" (paged quick guide, touch < > on flat LCD panels).
// 0.12.0: "Missile Logs" (the last 10 flights from this ship; tap one for its track).
using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessMissile
{
    /// Touch rectangle of a flat LCD panel (box face, as in God's Eye). Reach 10 m from the head.
    public static class FlatAim
    {
        public static bool Try(IMyCubeBlock b, Vector2 surf, Vector3D from, Vector3D dir, double extra, out float x, out float y, out double t)
        {
            x = y = 0; t = 0;
            if (b == null || b.Closed || !(b is IMyTextPanel)) return false;
            var ent = (IMyEntity)b;
            double reach = 10 + extra;
            double r = reach + ent.LocalAABB.HalfExtents.Length();
            if (Vector3D.DistanceSquared(from, ent.WorldMatrix.Translation) > r * r) return false;
            MatrixD inv = MatrixD.Invert(ent.WorldMatrix);
            var bb = ent.LocalAABB;
            double u, v;
            if (!FaceRect.Ray(bb.Min, bb.Max, Vector3D.Transform(from, inv), Vector3D.TransformNormal(dir, inv), surf.X / Math.Max(1f, surf.Y), reach, out u, out v, out t)) return false;
            x = (float)(u * surf.X); y = (float)(v * surf.Y);
            return true;
        }
    }

    static class Draw
    {
        public static void Rect(List<MySprite> o, Vector2 tl, Vector2 size, Color c) { o.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", tl + size / 2, size, c, null, TextAlignment.CENTER, 0f)); }
        public static void Text(List<MySprite> o, string t, Vector2 pos, float scale, Color c, TextAlignment a) { var sp = MySprite.CreateText(t, "White", c, scale, a); sp.Position = pos; o.Add(sp); }
        /// A line as a thin rotated square.
        public static void Line(List<MySprite> o, Vector2 a, Vector2 b, float w, Color c)
        {
            var d = b - a; float len = d.Length(); if (len < 0.5f) return;
            o.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", (a + b) / 2, new Vector2(len, w), c, null, TextAlignment.CENTER, (float)Math.Atan2(d.Y, d.X)));
        }
        public static void Dot(List<MySprite> o, Vector2 p, float d, Color c) { o.Add(new MySprite(SpriteType.TEXTURE, "Circle", p, new Vector2(d, d), c, null, TextAlignment.CENTER, 0f)); }
        public static float Scale(RectangleF vp) { return Math.Max(0.5f, Math.Min(vp.Width / 512f, vp.Height / 512f)); }
        public static readonly Color Bg = new Color(6, 12, 24), Panel = new Color(14, 26, 46), LineC = new Color(40, 110, 200), Txt = new Color(200, 225, 255),
            Dim = new Color(100, 130, 170), Ok = new Color(60, 220, 110), Warn = new Color(255, 185, 40), Bad = new Color(255, 70, 60), Cyan = new Color(80, 200, 255), Grid = new Color(20, 36, 60);
    }

    // ---------------------------------------------------------------- track app
    /// PURE.
    public static class TrackLayout
    {
        public static void Build(string track, RectangleF vp, List<MySprite> o)
        {
            float s = Draw.Scale(vp), W = vp.Width, H = vp.Height; var p0 = vp.Position;
            Draw.Rect(o, p0, vp.Size, Draw.Bg);
            Draw.Rect(o, p0, new Vector2(W, 62 * s), Draw.Panel);
            Draw.Rect(o, p0 + new Vector2(0, 62 * s), new Vector2(W, 2 * s), Draw.LineC);
            Draw.Text(o, "MISSILE TRACK", p0 + new Vector2(14 * s, 8 * s), 0.8f * s, Draw.Txt, TextAlignment.LEFT);
            if (string.IsNullOrEmpty(track)) { Draw.Text(o, "No flight from this ship yet", p0 + new Vector2(W / 2, H / 2), 0.6f * s, Draw.Dim, TextAlignment.CENTER); return; }
            var f = track.Split('|');
            string name = f.Length > 0 ? f[0] : "", result = f.Length > 1 ? f[1] : "";
            var pts = new List<Vector2>();
            if (f.Length > 2) foreach (var pr in f[2].Split(';')) { Vector2 v; if (Parse(pr, out v)) pts.Add(v); }
            Vector2 tgt = Vector2.Zero; bool hasT = f.Length > 3 && Parse(f[3], out tgt);
            Draw.Text(o, (name.Length > 26 ? name.Substring(0, 25) + "~" : name), p0 + new Vector2(14 * s, 38 * s), 0.45f * s, Draw.Cyan, TextAlignment.LEFT);
            // fit
            var all = new List<Vector2>(pts); all.Add(Vector2.Zero); if (hasT) all.Add(tgt);
            Vector2 lo = all[0], hi = all[0];
            foreach (var v in all) { lo = Vector2.Min(lo, v); hi = Vector2.Max(hi, v); }
            var area = new RectangleF(p0 + new Vector2(24 * s, 80 * s), new Vector2(W - 48 * s, H - 150 * s));
            float span = Math.Max(Math.Max(hi.X - lo.X, hi.Y - lo.Y), 10f);
            float k = Math.Min(area.Width, area.Height) / span;
            var c0 = (lo + hi) / 2; var ac = area.Center;
            Func<Vector2, Vector2> M = v => ac + new Vector2((v.X - c0.X) * k, -(v.Y - c0.Y) * k);
            // grid: 5 lines each way, with the step in metres
            float step = Nice(span / 4);
            Draw.Rect(o, area.Position, area.Size, new Color(8, 16, 30));
            for (float gx = (float)Math.Floor((c0.X - span) / step) * step; gx <= c0.X + span; gx += step)
            { var a = M(new Vector2(gx, 0)); if (a.X > area.X && a.X < area.Right) Draw.Rect(o, new Vector2(a.X, area.Y), new Vector2(1 * s, area.Height), Draw.Grid); }
            for (float gy = (float)Math.Floor((c0.Y - span) / step) * step; gy <= c0.Y + span; gy += step)
            { var a = M(new Vector2(0, gy)); if (a.Y > area.Y && a.Y < area.Bottom) Draw.Rect(o, new Vector2(area.X, a.Y), new Vector2(area.Width, 1 * s), Draw.Grid); }
            // path
            for (int i = 1; i < pts.Count; i++) Draw.Line(o, M(pts[i - 1]), M(pts[i]), 3 * s, Draw.Cyan);
            var l = M(Vector2.Zero); Draw.Rect(o, l - new Vector2(6 * s, 6 * s), new Vector2(12 * s, 12 * s), Draw.Ok);
            if (hasT) { var tp = M(tgt); Draw.Dot(o, tp, 18 * s, Draw.Bad); Draw.Dot(o, tp, 10 * s, Draw.Bg); }
            if (pts.Count > 0) Draw.Dot(o, M(pts[pts.Count - 1]), 10 * s, Color.White);
            // legend and result
            float fy = H - 64 * s;
            Draw.Text(o, "grid " + Metres(step), p0 + new Vector2(14 * s, fy), 0.45f * s, Draw.Dim, TextAlignment.LEFT);
            // legend: marker, then its name
            Draw.Rect(o, p0 + new Vector2(W * 0.34f, fy + 3 * s), new Vector2(10 * s, 10 * s), Draw.Ok);
            Draw.Text(o, "launch", p0 + new Vector2(W * 0.34f + 16 * s, fy), 0.45f * s, Draw.Dim, TextAlignment.LEFT);
            Draw.Dot(o, p0 + new Vector2(W * 0.58f, fy + 8 * s), 10 * s, Color.White);
            Draw.Text(o, "end", p0 + new Vector2(W * 0.58f + 12 * s, fy), 0.45f * s, Draw.Dim, TextAlignment.LEFT);
            Draw.Dot(o, p0 + new Vector2(W * 0.76f, fy + 8 * s), 16 * s, Draw.Bad); Draw.Dot(o, p0 + new Vector2(W * 0.76f, fy + 8 * s), 9 * s, Draw.Bg);
            Draw.Text(o, "target", p0 + new Vector2(W * 0.76f + 14 * s, fy), 0.45f * s, Draw.Dim, TextAlignment.LEFT);
            Draw.Text(o, result.Length > 46 ? result.Substring(0, 45) + "~" : result, p0 + new Vector2(14 * s, fy + 24 * s), 0.45f * s, result.StartsWith("detonated") || result.StartsWith("training hit") ? Draw.Ok : Draw.Warn, TextAlignment.LEFT);
        }

        static bool Parse(string s, out Vector2 v)
        {
            v = Vector2.Zero; var p = s.Split(','); float x, y;
            if (p.Length != 2 || !float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) || !float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)) return false;
            v = new Vector2(x, y); return true;
        }
        static float Nice(float v) { float p = (float)Math.Pow(10, Math.Floor(Math.Log10(Math.Max(v, 1)))); float m = v / p; return (m < 1.5f ? 1 : m < 3.5f ? 2 : m < 7.5f ? 5 : 10) * p; }
        static string Metres(float m) { return m >= 1000 ? (m / 1000).ToString("0.#") + " km" : m.ToString("0") + " m"; }
    }

    [MyTextSurfaceScript("HopelessMissileTrack", "Missile Track")]
    public class TrackScreen : MyTSSCommon
    {
        readonly List<MySprite> m_sprites = new List<MySprite>(160);
        readonly List<IMyCubeGrid> m_group = new List<IMyCubeGrid>();
        readonly List<long> m_ids = new List<long>();
        public TrackScreen(Sandbox.ModAPI.Ingame.IMyTextSurface surface, VRage.Game.ModAPI.Ingame.IMyCubeBlock block, Vector2 size) : base(surface, block, size) { }
        public override ScriptUpdate NeedsUpdate { get { return ScriptUpdate.Update100; } }
        public override void Run()
        {
            base.Run();
            long t0 = Perf.Start();
            var b = Block as IMyCubeBlock;
            m_ids.Clear();
            if (b != null && b.CubeGrid != null) { m_group.Clear(); MyAPIGateway.GridGroups.GetGroup(b.CubeGrid, GridLinkTypeEnum.Physical, m_group); foreach (var g in m_group) m_ids.Add(g.EntityId); }
            var vp = new RectangleF((Surface.TextureSize - Surface.SurfaceSize) / 2f, Surface.SurfaceSize);
            m_sprites.Clear();
            TrackLayout.Build(Board.Get(Board.Track, m_ids), vp, m_sprites);
            using (var f = Surface.DrawFrame()) foreach (var sp in m_sprites) f.Add(sp);
            Perf.Stop(Perf.Screens, t0);
        }
    }

    // ---------------------------------------------------------------- help app
    /// PURE.
    public static class HelpLayout
    {
        public static readonly string[][] Pages =
        {
            new[] { "QUICK START",
                "1. Build the missile: thrusters toward",
                "   the nose, a gyro, warhead(s), power",
                "   or hydrogen.",
                "2. Put the Missile Controller with its",
                "   screen (FWD arrows) toward the nose,",
                "   UP tag away from gravity.",
                "3. Attach to the ship: merge block,",
                "   connector or rotor, named [Launch].",
                "4. Lock a target. On the screen: LAUNCH,",
                "   then CONFIRM LAUNCH." },
            new[] { "TARGET MODES",
                "HOST: takes the ship's target at launch",
                "(your lock, turret controller, AI block,",
                "turrets).",
                "GPS: searches a radius around a GPS",
                "point; fallback if nothing is found.",
                "TV: camera on the nose. Toolbar action",
                "\"Missile camera\" or /hm cam. Hold right",
                "mouse = steer, left click = lock,",
                "middle click = autonomous." },
            new[] { "SCREEN AND TOUCH",
                "Aim at the controller screen and left-",
                "click. The white dot shows the aim.",
                "Tools do not fire while you aim at it.",
                "TEST: self-test of the missile.",
                "PAGE: checklist, 5 settings pages,",
                "presets (SAVE needs a second tap).",
                "Hold + or - to repeat.",
                "Reach: setting TOUCH REACH." },
            new[] { "LAUNCHER APP",
                "Any LCD: app \"Missile Launcher\".",
                "Every missile on the ship and the ones",
                "it launched. FIRE: tap, then CONFIRM.",
                "TV: missile camera. NEW TGT: the ship's",
                "current target.",
                "Bays: name it \"Missile 3 [Bay A]\".",
                "SORT: name, state, bay.",
                "Strips: last flight, rearm parts." },
            new[] { "CLUSTER AND NESTING",
                "[Cluster] on merge/rotor/connector:",
                "released near the target.",
                "A missile with its own controller",
                "behind a [Cluster] link RIDES until the",
                "parent releases it, then flies on its",
                "own (GPS mode: its own GPS area).",
                "Put the tag on the PARENT's side." },
            new[] { "REARM AND CUES",
                "Projector + welders named [Rearm]:",
                "welders run until the projection is",
                "complete. The new controller keeps the",
                "old settings. Launcher: REARM % and",
                "PARTS OK / SHORT.",
                "[Launch FX], [Ready FX]: sound blocks",
                "and lights. [Confirm FX]: beep." },
            new[] { "SAFETY",
                "Warheads arm only after the arm delay",
                "AND the safe distance from the ship.",
                "FRIENDLY GUARD refuses a launch with a",
                "friendly in the way out or on the line",
                "to the target.",
                "WHO MAY FIRE: access / owner / faction.",
                "TRAINING MODE: warheads never arm; a",
                "close pass scores a training hit." },
            new[] { "CHAT AND SCRIPTS",
                "/hm cam    next missile camera",
                "/hm perf   performance",
                "/hm markers  HUD markers on/off",
                "/hm touch  touch counters",
                "/hm reload server settings (admin)",
                "PB: HM.Status, HM.Phase, HM.RangeEst,",
                "HM.Ready, HM.LastEvent ... actions",
                "HM.Launch, HM.SelfTest, HM.Retarget." },
            new[] { "LIGHTS, LOGS, BAYS",
                "Light named [Status] (+ [Bay A]):",
                "green ready, red blink fault, purple",
                "riding, amber blink rebuilding.",
                "Self-test runs alone every 10 min.",
                "COPY TO BAY (settings page 5): this",
                "missile's settings to its whole bay.",
                "\"Missile Logs\" app: last 10 flights,",
                "tap one for its track." },
        };

        public static void Build(TouchUi ui, RectangleF vp, List<MySprite> o)
        {
            float s = Draw.Scale(vp), W = vp.Width, H = vp.Height; var p0 = vp.Position;
            if (ui != null) ui.Hits.Clear();
            int page = ui != null ? Math.Max(0, Math.Min(ui.Page, Pages.Length - 1)) : 0;
            if (ui != null) ui.Page = page;
            var pg = Pages[page];
            Draw.Rect(o, p0, vp.Size, Draw.Bg);
            Draw.Rect(o, p0, new Vector2(W, 62 * s), Draw.Panel);
            Draw.Rect(o, p0 + new Vector2(0, 62 * s), new Vector2(W, 2 * s), Draw.LineC);
            Draw.Text(o, "MISSILE HELP", p0 + new Vector2(14 * s, 8 * s), 0.8f * s, Draw.Txt, TextAlignment.LEFT);
            Draw.Text(o, pg[0], p0 + new Vector2(14 * s, 38 * s), 0.5f * s, Draw.Cyan, TextAlignment.LEFT);
            float y = 76 * s;
            for (int i = 1; i < pg.Length; i++) { Draw.Text(o, pg[i], p0 + new Vector2(16 * s, y), 0.55f * s, Draw.Txt, TextAlignment.LEFT); y += 30 * s; }
            float fy = H - 56 * s;
            Draw.Rect(o, p0 + new Vector2(0, fy - 2 * s), new Vector2(W, 2 * s), Draw.LineC);
            Draw.Text(o, (page + 1) + " / " + Pages.Length, p0 + new Vector2(W / 2, fy + 14 * s), 0.55f * s, Draw.Dim, TextAlignment.CENTER);
            Button(o, ui, HopelessMissile.Btn.Prev, new RectangleF(p0 + new Vector2(8 * s, fy + 4 * s), new Vector2(100 * s, 46 * s)), "<", page > 0, s);
            Button(o, ui, HopelessMissile.Btn.Next, new RectangleF(p0 + new Vector2(W - 108 * s, fy + 4 * s), new Vector2(100 * s, 46 * s)), ">", page < Pages.Length - 1, s);
            if (ui != null && ui.Over) { Draw.Dot(o, new Vector2(ui.X, ui.Y), 14 * s, Color.White); Draw.Dot(o, new Vector2(ui.X, ui.Y), 7 * s, Draw.Bg); }
        }

        static void Button(List<MySprite> o, TouchUi ui, int id, RectangleF r, string label, bool on, float s)
        {
            bool hover = ui != null && ui.Hover == id;
            Draw.Rect(o, r.Position, r.Size, !on ? new Color(14, 22, 36) : hover ? new Color(38, 74, 122) : new Color(22, 42, 72));
            Draw.Rect(o, r.Position, new Vector2(r.Width, 3 * s), on ? Draw.Txt : Draw.Dim * 0.5f);
            Draw.Text(o, label, r.Center - new Vector2(0, 13 * s), 0.72f * s, on ? Draw.Txt : Draw.Dim * 0.7f, TextAlignment.CENTER);
            if (ui != null) ui.Hits.Add(new Hit { R = r, Id = id, Enabled = on });
        }
    }

    [MyTextSurfaceScript("HopelessMissileHelp", "Missile Help")]
    public class HelpScreen : MyTSSCommon, ITouchScreen
    {
        readonly TouchLatch m_latch = new TouchLatch();
        public TouchLatch Latch { get { return m_latch; } }
        readonly TouchUi m_ui = new TouchUi();
        readonly List<MySprite> m_sprites = new List<MySprite>(64);
        readonly List<Command> m_cmds = new List<Command>();
        public HelpScreen(Sandbox.ModAPI.Ingame.IMyTextSurface surface, VRage.Game.ModAPI.Ingame.IMyCubeBlock block, Vector2 size) : base(surface, block, size) { TouchScreens.Live.Add(this); }
        public override void Dispose() { TouchScreens.Live.Remove(this); base.Dispose(); }
        public override ScriptUpdate NeedsUpdate { get { return ScriptUpdate.Update10; } }
        public IMyCubeBlock CubeBlock { get { return Block as IMyCubeBlock; } }
        public string LogId { get { var b = CubeBlock; return b != null ? "[help " + b.EntityId + "]" : "[help ?]"; } }
        public bool TryAim(Vector3D from, Vector3D dir, double extra, out float x, out float y, out double t) { return FlatAim.Try(CubeBlock, Surface.SurfaceSize, from, dir, extra, out x, out y, out t); }
        public override void Run()
        {
            base.Run();
            long t0 = Perf.Start();
            var vp = new RectangleF((Surface.TextureSize - Surface.SurfaceSize) / 2f, Surface.SurfaceSize);
            m_cmds.Clear(); Latch.Drain(m_ui, vp.Position, m_cmds);
            m_sprites.Clear();
            HelpLayout.Build(m_ui, vp, m_sprites);
            using (var f = Surface.DrawFrame()) foreach (var sp in m_sprites) f.Add(sp);
            Perf.Stop(Perf.Screens, t0);
        }
    }

    // ---------------------------------------------------------------- logs app
    /// PURE. Page 0 = list (tap a row), page 1 = the track of the chosen flight with a BACK button.
    public static class LogsLayout
    {
        public static void Build(List<Board.Entry> list, string chosen, TouchUi ui, RectangleF vp, List<MySprite> o)
        {
            float s = Draw.Scale(vp), W = vp.Width, H = vp.Height; var p0 = vp.Position;
            if (ui != null) ui.Hits.Clear();
            bool detail = ui != null && ui.Page > 0 && chosen != null;
            if (ui != null && !detail) ui.Page = 0;
            if (detail)
            {
                TrackLayout.Build(chosen, vp, o);
                Btn(o, ui, HopelessMissile.Btn.Prev, new RectangleF(p0 + new Vector2(W - 130 * s, 10 * s), new Vector2(120 * s, 44 * s)), "BACK", s);
            }
            else
            {
                Draw.Rect(o, p0, vp.Size, Draw.Bg);
                Draw.Rect(o, p0, new Vector2(W, 62 * s), Draw.Panel);
                Draw.Rect(o, p0 + new Vector2(0, 62 * s), new Vector2(W, 2 * s), Draw.LineC);
                Draw.Text(o, "MISSILE LOGS", p0 + new Vector2(14 * s, 8 * s), 0.8f * s, Draw.Txt, TextAlignment.LEFT);
                Draw.Text(o, list.Count == 0 ? "No flight from this ship yet" : "Last " + list.Count + " flight(s) - tap for the track", p0 + new Vector2(14 * s, 38 * s), 0.45f * s, Draw.Cyan, TextAlignment.LEFT);
                float y = 74 * s, rh = 41 * s;
                for (int i = 0; i < list.Count; i++)
                {
                    if (y + rh > H) break;
                    var f = list[i].Text.Split('|');
                    string name = f.Length > 0 ? f[0] : "?", result = f.Length > 1 ? f[1] : "";
                    bool hit = result.StartsWith("detonated") || result.StartsWith("training hit");
                    var r = new RectangleF(p0 + new Vector2(8 * s, y), new Vector2(W - 16 * s, rh - 4 * s));
                    bool hover = ui != null && ui.Hover == HopelessMissile.Btn.RowTv + i;
                    Draw.Rect(o, r.Position, r.Size, hover ? new Color(38, 74, 122) : Draw.Panel);
                    Draw.Rect(o, r.Position, new Vector2(5 * s, r.Height), hit ? Draw.Ok : Draw.Warn);
                    Draw.Text(o, list[i].Local.ToString("HH:mm", CultureInfo.InvariantCulture), r.Position + new Vector2(14 * s, 3 * s), 0.5f * s, Draw.Dim, TextAlignment.LEFT);
                    Draw.Text(o, Cut(name, 22), r.Position + new Vector2(84 * s, 3 * s), 0.5f * s, Draw.Txt, TextAlignment.LEFT);
                    Draw.Text(o, Cut(result, 40), r.Position + new Vector2(84 * s, 20 * s), 0.38f * s, hit ? Draw.Ok : Draw.Warn, TextAlignment.LEFT);
                    if (ui != null) ui.Hits.Add(new Hit { R = r, Id = HopelessMissile.Btn.RowTv + i, Enabled = true });
                    y += rh;
                }
            }
            if (ui != null && ui.Over) { Draw.Dot(o, new Vector2(ui.X, ui.Y), 14 * s, Color.White); Draw.Dot(o, new Vector2(ui.X, ui.Y), 7 * s, Draw.Bg); }
        }
        static string Cut(string t, int n) { return t.Length > n ? t.Substring(0, n - 1) + "~" : t; }
        static void Btn(List<MySprite> o, TouchUi ui, int id, RectangleF r, string label, float s)
        {
            bool hover = ui != null && ui.Hover == id;
            Draw.Rect(o, r.Position, r.Size, hover ? new Color(38, 74, 122) : new Color(22, 42, 72));
            Draw.Rect(o, r.Position, new Vector2(r.Width, 3 * s), Draw.Txt);
            Draw.Text(o, label, r.Center - new Vector2(0, 12 * s), 0.62f * s, Draw.Txt, TextAlignment.CENTER);
            if (ui != null) ui.Hits.Add(new Hit { R = r, Id = id, Enabled = true });
        }
    }

    [MyTextSurfaceScript("HopelessMissileLogs", "Missile Logs")]
    public class LogsScreen : MyTSSCommon, ITouchScreen
    {
        readonly TouchLatch m_latch = new TouchLatch();
        public TouchLatch Latch { get { return m_latch; } }
        readonly TouchUi m_ui = new TouchUi();
        readonly List<MySprite> m_sprites = new List<MySprite>(160);
        readonly List<Command> m_cmds = new List<Command>();
        readonly List<IMyCubeGrid> m_group = new List<IMyCubeGrid>();
        readonly List<long> m_ids = new List<long>();
        readonly List<Board.Entry> m_list = new List<Board.Entry>();
        string m_chosen;
        public LogsScreen(Sandbox.ModAPI.Ingame.IMyTextSurface surface, VRage.Game.ModAPI.Ingame.IMyCubeBlock block, Vector2 size) : base(surface, block, size) { TouchScreens.Live.Add(this); }
        public override void Dispose() { TouchScreens.Live.Remove(this); base.Dispose(); }
        public override ScriptUpdate NeedsUpdate { get { return ScriptUpdate.Update10; } }
        public IMyCubeBlock CubeBlock { get { return Block as IMyCubeBlock; } }
        public string LogId { get { var b = CubeBlock; return b != null ? "[logs " + b.EntityId + "]" : "[logs ?]"; } }
        public bool TryAim(Vector3D from, Vector3D dir, double extra, out float x, out float y, out double t) { return FlatAim.Try(CubeBlock, Surface.SurfaceSize, from, dir, extra, out x, out y, out t); }
        public override void Run()
        {
            base.Run();
            long t0 = Perf.Start();
            var b = CubeBlock;
            m_ids.Clear();
            if (b != null && b.CubeGrid != null) { m_group.Clear(); MyAPIGateway.GridGroups.GetGroup(b.CubeGrid, GridLinkTypeEnum.Physical, m_group); foreach (var g in m_group) m_ids.Add(g.EntityId); }
            Board.History(m_ids, m_list);
            var vp = new RectangleF((Surface.TextureSize - Surface.SurfaceSize) / 2f, Surface.SurfaceSize);
            m_cmds.Clear(); Latch.Drain(m_ui, vp.Position, m_cmds);
            foreach (var c in m_cmds)
                if (c.Kind == Cmd.RowTv && c.Row >= 0 && c.Row < m_list.Count) { m_chosen = m_list[c.Row].Text; m_ui.Page = 1; }
            m_sprites.Clear();
            LogsLayout.Build(m_list, m_chosen, m_ui, vp, m_sprites);
            using (var f = Surface.DrawFrame()) foreach (var sp in m_sprites) f.Add(sp);
            Perf.Stop(Perf.Logs, t0);
        }
    }
}
