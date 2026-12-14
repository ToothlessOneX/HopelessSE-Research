// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// "Missile Launcher" screen app: any LCD on a ship or station lists every Missile Controller on that
// construct (and the ones that launched from it and still fly). Touch on flat LCD panels: FIRE (tap twice
// within 5 s), TV (view a flying missile's camera), page buttons.
using System;
using System.Collections.Generic;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessMissile
{
    public class LaunchRow
    {
        public string Name = "", Bay = ""; public HudData H = new HudData(); public long Id;
        static readonly string[] Ours = { "[launch]", "[cluster]", "[rearm]", "[launch fx]", "[ready fx]", "[confirm fx]", "[status]" };
        /// "Missile 3 [Bay A]" -> name "Missile 3", bay "BAY A". PURE.
        public static void SplitName(string full, out string name, out string bay)
        {
            name = full ?? ""; bay = "";
            int a = name.IndexOf('['); 
            while (a >= 0)
            {
                int b = name.IndexOf(']', a + 1); if (b < 0) break;
                string tag = name.Substring(a, b - a + 1);
                if (Array.IndexOf(Ours, tag.ToLowerInvariant()) < 0) { bay = tag.Substring(1, tag.Length - 2).Trim().ToUpperInvariant(); name = (name.Substring(0, a) + name.Substring(b + 1)).Trim(); break; }
                a = name.IndexOf('[', b + 1);
            }
            while (name.Contains("  ")) name = name.Replace("  ", " ");
        }
        public static int StateRank(HudData h) { return h.Flying ? 0 : h.State == "Ready" ? 1 : h.State == "Riding" ? 2 : h.State == "Complete" || h.State == "Failed" ? 4 : 3; }
        public static readonly string[] SortNames = { "NAME", "STATE", "BAY" };
        public static void Sort(List<LaunchRow> rows, int mode)
        {
            rows.Sort((p, q) =>
            {
                int n = 0;
                if (mode == 1) n = StateRank(p.H).CompareTo(StateRank(q.H));
                else if (mode == 2) n = string.CompareOrdinal(p.Bay.Length == 0 ? "~" : p.Bay, q.Bay.Length == 0 ? "~" : q.Bay);
                if (n == 0) n = string.CompareOrdinal(p.Name, q.Name);
                return n != 0 ? n : p.Id.CompareTo(q.Id);
            });
        }
    }

    /// PURE layout of the launcher app.
    public static class LauncherLayout
    {
        static readonly Color Bg = new Color(6, 12, 24), Panel = new Color(14, 26, 46), Line = new Color(40, 110, 200),
            Txt = new Color(200, 225, 255), Dim = new Color(100, 130, 170), Ok = new Color(60, 220, 110), Warn = new Color(255, 185, 40),
            Bad = new Color(255, 70, 60), Cyan = new Color(80, 200, 255), Mag = new Color(230, 110, 255),
            BtnBg = new Color(22, 42, 72), BtnHover = new Color(38, 74, 122), BtnDown = new Color(60, 120, 190), BtnOff = new Color(14, 22, 36);

        public static int RowsPerPage(RectangleF vp, int strips = 0) { float s = Scale(vp); return Math.Max(1, (int)((vp.Height - 2 * 62 * s - strips * 22 * s) / (58 * s))); }
        static float Scale(RectangleF vp) { return Math.Max(0.5f, Math.Min(vp.Width / 512f, vp.Height / 512f)); }

        /// rearm: progress 0..1 of the [Rearm] projections, -1 when the ship has none.
        public static void Build(List<LaunchRow> rows, TouchUi ui, RectangleF vp, int tick, List<MySprite> o, float rearm = -1, int rearmLeft = 0, int sort = 0, string eventLine = null, string partsLine = null)
        {
            float s = Scale(vp), W = vp.Width, H = vp.Height;
            Vector2 p0 = vp.Position;
            if (ui != null) ui.Hits.Clear();
            Rect(o, p0, vp.Size, Bg);

            // header
            int ready = 0, flying = 0;
            foreach (var r in rows) { if (r.H.Flying) flying++; else if (r.H.Ready && r.H.State != "Riding") ready++; }
            float hh = 62 * s;
            Rect(o, p0, new Vector2(W, hh), Panel);
            Rect(o, p0 + new Vector2(0, hh), new Vector2(W, 2 * s), Line);
            Text(o, "MISSILE LAUNCHER", p0 + new Vector2(14 * s, 8 * s), 0.8f * s, Txt, TextAlignment.LEFT);
            int strips = (string.IsNullOrEmpty(eventLine) ? 0 : 1) + (string.IsNullOrEmpty(partsLine) ? 0 : 1);
            int per = RowsPerPage(vp, strips);
            int pages = Math.Max(1, (rows.Count + per - 1) / per);
            int page = ui != null ? Math.Min(ui.Page, pages - 1) : 0;
            if (ui != null) ui.Page = page;
            Text(o, ready + " READY  " + flying + " FLYING  " + rows.Count + " TOTAL  PAGE " + (page + 1) + "/" + pages, p0 + new Vector2(14 * s, 36 * s), 0.5f * s, Dim, TextAlignment.LEFT);
            if (rearm >= 0)
            {
                bool done = rearmLeft <= 0;
                float bw2 = 150 * s; var bx = p0 + new Vector2(W - bw2 - 12 * s, 12 * s);
                Text(o, done ? "REARM READY" : "REARM " + (rearm * 100).ToString("0") + "%", bx + new Vector2(bw2, 0), 0.5f * s, done ? Ok : Warn, TextAlignment.RIGHT);
                Rect(o, bx + new Vector2(0, 26 * s), new Vector2(bw2, 10 * s), new Color(30, 45, 70));
                Rect(o, bx + new Vector2(0, 26 * s), new Vector2(bw2 * MathHelper.Clamp(rearm, 0, 1), 10 * s), done ? Ok : Warn);
            }

            // board strips: last launch / flight report, rearm parts
            float y = hh + 4 * s;
            if (!string.IsNullOrEmpty(eventLine)) { Rect(o, p0 + new Vector2(0, y), new Vector2(W, 20 * s), new Color(10, 20, 36)); Text(o, Trim(eventLine, (int)(W / (9.5f * s))), p0 + new Vector2(12 * s, y + 2 * s), 0.45f * s, Cyan, TextAlignment.LEFT); y += 22 * s; }
            if (!string.IsNullOrEmpty(partsLine)) { bool sh = partsLine.StartsWith("SHORT") || partsLine.Contains("LOW:"); Rect(o, p0 + new Vector2(0, y), new Vector2(W, 20 * s), sh ? new Color(60, 30, 4) : new Color(10, 36, 20)); Text(o, Trim("REARM " + partsLine, (int)(W / (9.5f * s))), p0 + new Vector2(12 * s, y + 2 * s), 0.45f * s, sh ? Warn : Ok, TextAlignment.LEFT); y += 22 * s; }

            // rows
            y += 4 * s;
            float rh = 58 * s, bw = 120 * s;
            if (rows.Count == 0) Text(o, "No Missile Controller on this ship", p0 + new Vector2(W / 2, y + 30 * s), 0.6f * s, Dim, TextAlignment.CENTER);
            for (int k = 0; k < per; k++)
            {
                int i = page * per + k;
                if (i >= rows.Count) break;
                var r = rows[i]; var h = r.H;
                var top = p0 + new Vector2(8 * s, y + k * rh);
                var size = new Vector2(W - 16 * s, rh - 6 * s);
                var sc = HudLayout.StateColorFixed(h);
                Rect(o, top, size, Panel);
                Rect(o, top, new Vector2(6 * s, size.Y), sc);
                Text(o, Trim(r.Name, 20), top + new Vector2(16 * s, 4 * s), 0.6f * s, Txt, TextAlignment.LEFT);
                if (r.Bay.Length > 0) Text(o, Trim(r.Bay, 10), top + new Vector2(size.X - (h.Flying ? 2 * bw + 16 * s : bw + 12 * s), 6 * s), 0.45f * s, Cyan * 0.8f, TextAlignment.RIGHT);
                Text(o, Line2(h), top + new Vector2(16 * s, 28 * s), 0.48f * s, h.Fault.Length > 0 && h.Notice.Length == 0 ? new Color(255, 70, 60) : sc, TextAlignment.LEFT);
                var br = new RectangleF(top + new Vector2(size.X - bw - 4 * s, 4 * s), new Vector2(bw, size.Y - 8 * s));
                if (h.Flying)
                {
                    // two buttons: NEW TGT (take the ship's current target) and TV
                    var b1 = new RectangleF(br.Position + new Vector2(-bw - 6 * s, 0), br.Size);
                    Button(o, ui, Btn.RowNew + i, b1, "NEW TGT", true, null, Cyan, s);
                    Button(o, ui, Btn.RowTv + i, br, "TV", h.Cam > 0, "No camera on this missile", Mag, s);
                }
                else if (h.State == "Riding")
                    Text(o, "RIDING", br.Center - new Vector2(0, 11 * s), 0.55f * s, Mag, TextAlignment.CENTER);
                else if (h.State == "Complete" || h.State == "Failed")
                    Text(o, "SPENT", br.Center - new Vector2(0, 11 * s), 0.55f * s, Dim, TextAlignment.CENTER);
                else
                {
                    bool arm = ui != null && ui.ConfirmingRow(i);
                    bool blink = (tick / 3) % 2 == 0;
                    Button(o, ui, Btn.RowFire + i, br, arm ? "CONFIRM" : "FIRE", h.Ready, h.Problems.Length > 0 ? Trim(h.Problems, 44) : "Not ready", arm && blink ? Warn : Bad, s);
                }
            }

            // footer: pages + toast
            float fy = H - 56 * s;
            Rect(o, p0 + new Vector2(0, fy - 2 * s), new Vector2(W, 2 * s), Line);
            if (ui != null && ui.Draw < ui.ToastUntil)
            {
                Rect(o, p0 + new Vector2(0, fy - 28 * s), new Vector2(W, 24 * s), new Color(60, 46, 6));
                Text(o, Trim(ui.Toast, 44), p0 + new Vector2(W / 2, fy - 26 * s), 0.5f * s, Warn, TextAlignment.CENTER);
            }
            else if (ui != null && ui.Confirming)
                Text(o, "tap CONFIRM again to fire", p0 + new Vector2(W / 2, fy - 24 * s), 0.5f * s, Warn, TextAlignment.CENTER);
            Button(o, ui, Btn.Sort, new RectangleF(p0 + new Vector2(W / 2 - 90 * s, fy + 4 * s), new Vector2(180 * s, 46 * s)), "SORT " + LaunchRow.SortNames[Math.Max(0, Math.Min(2, sort))], true, null, Txt, s);
            if (pages > 1)
            {
                Button(o, ui, Btn.Prev, new RectangleF(p0 + new Vector2(8 * s, fy + 4 * s), new Vector2(100 * s, 46 * s)), "<", page > 0, null, Txt, s);
                Button(o, ui, Btn.Next, new RectangleF(p0 + new Vector2(W - 108 * s, fy + 4 * s), new Vector2(100 * s, 46 * s)), ">", page < pages - 1, null, Txt, s);
            }

            if (ui != null && ui.Over)
            {
                var at = new Vector2(ui.X, ui.Y);
                o.Add(new MySprite(SpriteType.TEXTURE, "Circle", at, new Vector2(14 * s, 14 * s), Color.White, null, TextAlignment.CENTER, 0f));
                o.Add(new MySprite(SpriteType.TEXTURE, "Circle", at, new Vector2(7 * s, 7 * s), Bg, null, TextAlignment.CENTER, 0f));
            }
        }

        static string Line2(HudData h)
        {
            string st = h.State == "TrackingDelay" ? "TRACKING" : h.State == "LaunchDetected" ? "LAUNCH" : h.State == "Operator" ? "TV GUIDED" : h.State.ToUpperInvariant();
            // flying rows have two buttons: keep the line short, most important first
            if (h.Flying) return Trim(st + (h.Armed ? " ARMED" : "") + (h.Dist >= 0 ? " " + (h.Dist >= 10000 ? (h.Dist / 1000).ToString("0.0") + " km" : h.Dist.ToString("0") + " m") : "") + " " + (h.Target.Length > 0 ? h.Target : "no target"), 27);
            if (h.Notice.Length > 0) return Trim(h.Notice, 34);
            if (h.Fault.Length > 0) return Trim(h.Fault, 34);
            if (h.State == "Riding") return "RIDING ON " + Trim(h.Parent.ToUpperInvariant(), 18);
            if (h.Problems.Length > 0) return Trim(h.Problems, 34);
            return st + "  " + h.Mode + (h.Riders > 0 ? "  +" + h.Riders + " NESTED" : "") + (h.War > 0 ? "  " + h.War + " WH" : "  INERT");
        }

        static void Button(List<MySprite> o, TouchUi ui, int id, RectangleF r, string label, bool enabled, string why, Color accent, float s)
        {
            bool hover = ui != null && ui.Hover == id, down = ui != null && ui.Pressed == id && hover;
            Rect(o, r.Position, r.Size, !enabled ? BtnOff : down ? BtnDown : hover ? BtnHover : BtnBg);
            Rect(o, r.Position, new Vector2(r.Width, 3 * s), enabled ? accent : Dim * 0.5f);
            Text(o, label, r.Center - new Vector2(0, 13 * s), 0.72f * s, enabled ? accent : Dim * 0.7f, TextAlignment.CENTER);
            if (ui != null) ui.Hits.Add(new Hit { R = r, Id = id, Enabled = enabled, Why = why });
        }

        static void Rect(List<MySprite> o, Vector2 tl, Vector2 size, Color c) { o.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple", tl + size / 2, size, c, null, TextAlignment.CENTER, 0f)); }
        static void Text(List<MySprite> o, string t, Vector2 pos, float scale, Color c, TextAlignment a) { var sp = MySprite.CreateText(t, "White", c, scale, a); sp.Position = pos; o.Add(sp); }
        static string Trim(string t, int n) { return t.Length <= n ? t : t.Substring(0, n - 1) + "~"; }
    }

    [MyTextSurfaceScript("HopelessMissileLauncher", "Missile Launcher")]
    public class LauncherScreen : MyTSSCommon, ITouchScreen
    {
        readonly TouchLatch m_latch = new TouchLatch();
        public TouchLatch Latch { get { return m_latch; } }
        public readonly TouchUi Ui = new TouchUi();
        readonly List<MySprite> m_sprites = new List<MySprite>(128);
        readonly List<Command> m_cmds = new List<Command>();
        readonly List<LaunchRow> m_rows = new List<LaunchRow>();
        readonly List<long> m_lastIds = new List<long>();
        readonly List<IMyCubeGrid> m_group = new List<IMyCubeGrid>();
        readonly HashSet<long> m_groupIds = new HashSet<long>();
        int m_tick, m_rearmLeft, m_sort;
        bool m_wasConfirming;
        float m_rearm = -1;
        static bool s_logged;

        public LauncherScreen(Sandbox.ModAPI.Ingame.IMyTextSurface surface, VRage.Game.ModAPI.Ingame.IMyCubeBlock block, Vector2 size)
            : base(surface, block, size)
        {
            TouchScreens.Live.Add(this);
            if (!s_logged) { s_logged = true; Credit.Log("launcher app running on " + (block != null ? block.EntityId.ToString() : "?") + ", surface " + surface.SurfaceSize + " of " + surface.TextureSize + ", touch " + (block is IMyTextPanel)); }
        }

        public override void Dispose() { TouchScreens.Live.Remove(this); base.Dispose(); }
        public override ScriptUpdate NeedsUpdate { get { return ScriptUpdate.Update10; } }
        public IMyCubeBlock CubeBlock { get { return Block as IMyCubeBlock; } }
        public string LogId { get { var b = CubeBlock; return b != null ? "[launcher " + b.EntityId + "]" : "[launcher ?]"; } }

        /// Touch only on flat LCD panels (box-face rectangle, as in God's Eye). Reach 10 m from the head.
        public bool TryAim(Vector3D from, Vector3D dir, double extra, out float x, out float y, out double t)
        {
            x = y = 0; t = 0;
            var b = CubeBlock;
            if (b == null || b.Closed || !(b is IMyTextPanel)) return false;
            var ent = (IMyEntity)b;
            double reach = 10 + extra;
            double r = reach + ent.LocalAABB.HalfExtents.Length();
            if (Vector3D.DistanceSquared(from, ent.WorldMatrix.Translation) > r * r) return false;
            MatrixD inv = MatrixD.Invert(ent.WorldMatrix);
            var bb = ent.LocalAABB;
            Vector2 surf = Surface.SurfaceSize;
            double u, v;
            if (!FaceRect.Ray(bb.Min, bb.Max, Vector3D.Transform(from, inv), Vector3D.TransformNormal(dir, inv), surf.X / Math.Max(1f, surf.Y), reach, out u, out v, out t)) return false;
            x = (float)(u * surf.X); y = (float)(v * surf.Y);
            return true;
        }

        void CollectRows()
        {
            m_rows.Clear();
            var b = CubeBlock;
            if (b == null || b.CubeGrid == null || MissileSession.Instance == null) return;
            m_group.Clear(); m_groupIds.Clear();
            MyAPIGateway.GridGroups.GetGroup(b.CubeGrid, GridLinkTypeEnum.Physical, m_group);
            foreach (var g in m_group) m_groupIds.Add(g.EntityId);
            foreach (var c in MissileSession.Instance.Controllers.Values)
            {
                if (c.Block == null || c.Block.Closed) continue;
                bool onShip = m_groupIds.Contains(c.Block.CubeGrid.EntityId);
                bool fromShip = c.Hud.Flying && c.Hud.HostGrid != 0 && m_groupIds.Contains(c.Hud.HostGrid);
                if (onShip || fromShip) { string nm, bay; LaunchRow.SplitName(c.Block.CustomName, out nm, out bay); m_rows.Add(new LaunchRow { Name = nm, Bay = bay, H = c.Hud, Id = c.Block.EntityId }); }
            }
            LaunchRow.Sort(m_rows, m_sort);
        }

        public override void Run()
        {
            long t0 = Perf.Start();
            try { RunInner(); } finally { Perf.Stop(Perf.Screens, t0); }
        }

        void RunInner()
        {
            base.Run();
            m_tick++;
            var vp = new RectangleF((Surface.TextureSize - Surface.SurfaceSize) / 2f, Surface.SurfaceSize);
            m_cmds.Clear();
            Latch.Drain(Ui, vp.Position, m_cmds);
            for (int i = 0; i < m_cmds.Count; i++) Execute(m_cmds[i]);

            CollectRows();
            // the list changed under a pending FIRE: cancel it, so a tap never fires a different missile
            bool same = m_rows.Count == m_lastIds.Count;
            for (int i = 0; same && i < m_rows.Count; i++) same = m_rows[i].Id == m_lastIds[i];
            if (!same && Ui.Confirming) { Ui.ConfirmUntil = -1; Ui.ConfirmId = -1; Ui.Say("List changed - FIRE cancelled"); }

            if (m_tick % 18 == 1 && CubeBlock != null && CubeBlock.CubeGrid != null) m_rearm = Rearm.Progress(CubeBlock.CubeGrid, out m_rearmLeft);   // every 3 s
            m_sprites.Clear();
            bool conf = Ui.Confirming;
            if (conf && !m_wasConfirming && CubeBlock != null) try { Fx.LocalBeep(CubeBlock.CubeGrid, CubeBlock.GetPosition()); } catch { }
            m_wasConfirming = conf;
            LauncherLayout.Build(m_rows, Ui, vp, m_tick, m_sprites, m_rearm, m_rearmLeft, m_sort, Board.Get(Board.Event, m_groupIds), Board.Get(Board.Parts, m_groupIds));
            m_lastIds.Clear(); foreach (var r in m_rows) m_lastIds.Add(r.Id);
            using (var f = Surface.DrawFrame())
                foreach (var sp in m_sprites) f.Add(sp);
        }

        void Execute(Command cmd)
        {
            try
            {
                if (cmd.Kind == Cmd.Sort) { m_sort = (m_sort + 1) % 3; Ui.Say("Sorted by " + LaunchRow.SortNames[m_sort]); return; }
                if (cmd.Kind != Cmd.RowLaunch && cmd.Kind != Cmd.RowTv && cmd.Kind != Cmd.RowRetarget) return;
                if (cmd.Row < 0 || cmd.Row >= m_lastIds.Count) return;        // rows as drawn on the frame that was touched
                MissileController c;
                if (MissileSession.Instance == null || !MissileSession.Instance.Controllers.TryGetValue(m_lastIds[cmd.Row], out c)) return;
                var p = MyAPIGateway.Session != null ? MyAPIGateway.Session.Player : null;
                if (p == null || !c.Block.HasPlayerAccess(p.IdentityId)) { Ui.Say("NO ACCESS to " + c.Block.CustomName); return; }
                if (cmd.Kind == Cmd.RowLaunch)
                {
                    MissileSession.Instance.RequestLaunch(c);
                    Ui.Say("FIRE: " + c.Block.CustomName);
                    Credit.Log("launcher " + LogId + ": fire " + c.LogId);
                }
                else if (cmd.Kind == Cmd.RowRetarget)
                {
                    MissileSession.Instance.RequestRetarget(c);
                    Ui.Say("NEW TGT: " + c.Block.CustomName + " takes the ship's target");
                    Credit.Log("launcher " + LogId + ": retarget " + c.LogId);
                }
                else if (!OperatorClient.View(c)) Ui.Say("No working camera on " + c.Block.CustomName);
            }
            catch (Exception e) { Credit.Log("launcher: command failed: " + e.Message); }
        }
    }
}
