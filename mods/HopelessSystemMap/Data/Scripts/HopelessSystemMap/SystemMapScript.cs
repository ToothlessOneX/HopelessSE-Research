// THE SYSTEM MAP, ON A SCREEN.
//
// A text surface script: any LCD, cockpit or control-seat screen offers it in its Content dropdown as
// "Hopeless System Map", beside the game's own scripts. No programmable block, no plugin. The shape is
// ProcSys v2's system map via v3's galaxy map: a thin script over Core classes that name no game type
// (SystemView, SystemScene -- held to account offline by test/ModelCheck.cs). What is here is only what
// cannot run without the game: reading the surface, touch, and turning Prims into sprites.
//
// WHAT YOU SEE. Every planet and moon in the world, at its real position, lit from the side the sun is on;
// the sun as a marker at the edge of the map; you as a marker. Tap a body for its details; tap it again to
// frame it and its moons; tap it a third time for its whole surface as a contour chart. When nobody has
// touched the screen for ten seconds it eases back to what View= asks for (SystemMap section of Custom
// Data, or the screen's terminal controls).
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using VRage.Game.GUI.TextPanel;
using VRageMath;
using HopelessSystemMap.Core;
using IngameTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;
using IngameCubeBlock = VRage.Game.ModAPI.Ingame.IMyCubeBlock;

namespace HopelessSystemMap
{
    [MyTextSurfaceScript(SystemMapScript.Id, "Hopeless System Map")]
    public partial class SystemMapScript : MyTSSCommon
    {
        public const string Id = "HopelessSystemMap";

        const string Square = "SquareSimple";
        static readonly string[] CircleCandidates = { "Circle", "SquareSimple" };   // v2 learned: ask, never assume
        const float HeaderH = 20f;
        const float PanelFrac = 0.36f;
        const float TapSlop = 10f;
        const int IdleRuns = 60;                  // Update10 runs six times a second: ten seconds

        readonly SystemView m_view = new SystemView();
        readonly StringBuilder m_sb = new StringBuilder();
        string m_circle = Square, m_half = Square, m_ring = Square, m_tri = Square;
        MapOptions m_opt = new MapOptions();
        string m_lastData;
        int m_runs, m_idle = IdleRuns, m_modelVersion = -1;
        bool m_framed, m_loggedError;
        float m_charW = 7f, m_lineH = 12f;
        int m_sel = -1; long m_selId;            // selection, remembered by entity id across model rebuilds
        bool m_down, m_dragging; Vector2 m_downAt, m_last;

        public SystemMapScript(IngameTextSurface surface, IngameCubeBlock block, Vector2 size) : base(surface, block, size)
        {
            try
            {
                var have = new List<string>();
                surface.GetSprites(have);
                foreach (var c in CircleCandidates) if (have.Contains(c)) { m_circle = c; break; }
                if (have.Contains("SemiCircle")) m_half = "SemiCircle";
                if (have.Contains("CircleHollow")) m_ring = "CircleHollow";
                if (have.Contains("Triangle")) m_tri = "Triangle";
                m_sb.Clear().Append("0000000000");
                var v = surface.MeasureStringInPixels(m_sb, "Monospace", 0.4f);
                if (v.X > 1) { m_charW = v.X / 10f; m_lineH = Math.Max(8f, v.Y); }
            }
            catch (Exception) { }
            long id = 0; try { id = block.EntityId; } catch { }
            m_facts.Seed = Credit.StarfieldSeed(id, surface.GetHashCode());
            m_view.SetModel(SystemMapHost.Model);
            s_live.Add(this);
        }

        // ------------------------------------------------------------------ every frame (from the session)

        static readonly List<SystemMapScript> s_live = new List<SystemMapScript>();
        static int s_frame;
        bool m_cursorOn, m_pressed, m_jp, m_jr, m_fast;
        Vector2 m_cursorAt;

        public static void FrameTick()
        {
            s_frame++;
            for (int i = s_live.Count - 1; i >= 0; i--)
            {
                if (i >= s_live.Count) continue;
                try { s_live[i].Poll(); } catch (Exception) { }
            }
        }

        public static void ForgetAll() { s_live.Clear(); }

        /// <summary>Touch, every frame: latch the edges; a screen being aimed at redraws at 20 Hz.</summary>
        void Poll()
        {
            if (!MapTouch.Ready) { m_cursorOn = false; return; }
            bool was = m_cursorOn;
            var r = MapTouch.Read(m_block, m_surface);
            m_cursorOn = r.Available;
            if (r.Available) { m_cursorAt = r.Cursor; m_pressed = r.Pressed; m_jp |= r.JustPressed; m_jr |= r.JustReleased; }
            else if (m_pressed) { m_pressed = false; m_jr = true; }
            if ((m_cursorOn && s_frame % 3 == 0) || (was && !m_cursorOn) || m_jp || m_jr)
            {
                m_fast = true;
                try { Run(); } finally { m_fast = false; }
            }
        }

        MapTouch.Reading NextReading()
        {
            var r = new MapTouch.Reading { Available = m_cursorOn || m_jr, Cursor = m_cursorAt, Pressed = m_pressed, JustPressed = m_jp, JustReleased = m_jr };
            m_jp = m_jr = false;
            return r;
        }

        public override ScriptUpdate NeedsUpdate { get { return ScriptUpdate.Update10; } }

        public override void Dispose()
        {
            s_live.Remove(this);
            try { MapTouch.Release(m_block, m_surface); } catch { }
            base.Dispose();
        }

        public override void Run()
        {
            try { base.Run(); Draw(); }
            catch (Exception e)
            {
                if (!m_loggedError) { m_loggedError = true; SystemMapHost.Log("map draw failed on one screen: " + e); }
                try
                {
                    using (var f = m_surface.DrawFrame())
                        f.Add(MySprite.CreateText("Map error -- see the game log", "Monospace", m_foregroundColor, 0.6f, TextAlignment.LEFT));
                }
                catch { }
            }
        }

        // ------------------------------------------------------------------ frame

        readonly MapFacts m_facts = new MapFacts();

        void Draw()
        {
            if (!m_fast) m_runs++;
            var model = SystemMapHost.Model;
            Vector2 tex = m_surface.TextureSize, surf = m_surface.SurfaceSize;
            Vector2 off = (tex - surf) * 0.5f;
            float w = surf.X, h = surf.Y;
            Color bg = Rgb(MapInk.Ground(m_backgroundColor.R, m_backgroundColor.G, m_backgroundColor.B));
            Color fg = Rgb(MapInk.Ink(m_foregroundColor.R, m_foregroundColor.G, m_foregroundColor.B));

            if (model.Version != m_modelVersion)
            {
                m_modelVersion = model.Version; m_framed = false;
                m_sel = -1;
                if (m_selId != 0) for (int i = 0; i < model.Bodies.Count; i++) if (model.Bodies[i].S.Id == m_selId) m_sel = i;
                ResetPlanetViews();
            }
            if (m_runs % 3 == 1 || m_lastData == null) ReadOptions();

            if (DrawPlanetViews(off, w, h, fg, bg)) return;

            bool sel = m_sel >= 0 && m_sel < model.Bodies.Count;
            if (!sel) m_sel = -1;
            float mapW = sel ? w * (1f - PanelFrac) : w;
            m_view.W = mapW; m_view.H = h;
            m_view.Pitch = m_opt.TiltDeg * Math.PI / 180.0;

            Touch(off, mapW, h);
            Steer();

            var sun = SystemMapHost.Sun; var me = SystemMapHost.Player;
            m_view.Build(SystemMapHost.HavePlayer, me.X, me.Y, me.Z, SystemMapHost.HaveSun, sun.X, sun.Y, sun.Z);

            m_facts.Fg = Pack(fg); m_facts.Bg = Pack(bg);
            m_facts.WorldName = SystemMapHost.WorldName ?? "";
            m_facts.SelKind = sel ? (int)(model.Bodies[m_sel].IsMoon ? MapKind.Moon : MapKind.Planet) : -1;
            m_facts.Sel = m_sel;
            m_facts.PanelText = sel ? BodyInfo(m_sel) : null;
            m_facts.LabelLevel = m_opt.Labels;
            m_facts.CharW = m_charW; m_facts.LineH = m_lineH;
            m_facts.TouchReady = MapTouch.Ready;
            m_facts.ScaleText = Km(m_view.Mpp * 60);
            m_facts.SunKnown = SystemMapHost.HaveSun;
            m_facts.CursorOn = m_cursorOn && MapTouch.Ready;
            m_facts.CursorX = m_cursorAt.X - off.X; m_facts.CursorY = m_cursorAt.Y - off.Y;
            MapItem over;
            if (m_facts.CursorOn && m_facts.CursorX <= mapW && m_view.HitTest(m_facts.CursorX, m_facts.CursorY, TapSlop, out over))
            { m_facts.HoverKind = (int)over.Kind; m_facts.Hover = over.Index; }
            else { m_facts.HoverKind = -1; m_facts.Hover = -1; }
            var prims = SystemScene.Build(m_view, m_facts, w, h, mapW);

            using (var f = m_surface.DrawFrame())
                foreach (var p in prims) f.Add(ToSprite(p, off));
        }

        static int Pack(Color c) { return (c.R << 16) | (c.G << 8) | c.B; }

        void DrawCursor(MySpriteDrawFrame f, Vector2 off, Color fg, Color bg)
        {
            if (!m_cursorOn || !MapTouch.Ready) return;
            var ps = new List<Prim>();
            SystemScene.Cursor(ps, m_cursorAt.X - off.X, m_cursorAt.Y - off.Y, Pack(fg), Pack(bg));
            foreach (var p in ps) f.Add(ToSprite(p, off));
        }

        /// <summary>One Prim, one sprite. Colours PREMULTIPLIED (Color * alpha, as Keen's scripts do).</summary>
        MySprite ToSprite(Prim p, Vector2 off)
        {
            var col = Rgb(p.Rgb);
            if (p.A < 255) col = col * (p.A / 255f);
            var at = off + new Vector2(p.X, p.Y);
            if (p.Kind == PrimKind.Text)
            {
                var t = MySprite.CreateText(p.Text ?? "", "Monospace", col, p.Scale,
                                            p.Align == 1 ? TextAlignment.CENTER : p.Align == 2 ? TextAlignment.RIGHT : TextAlignment.LEFT);
                t.Position = at;
                return t;
            }
            string tex = p.Kind == PrimKind.Disc ? m_circle : p.Kind == PrimKind.Half ? m_half
                       : p.Kind == PrimKind.Ring ? m_ring : p.Kind == PrimKind.Tri ? m_tri : Square;
            return new MySprite(SpriteType.TEXTURE, tex, at, new Vector2(p.W, p.H), col, null, TextAlignment.CENTER, p.Rot);
        }

        // ------------------------------------------------------------------ camera

        void ReadOptions()
        {
            string data = "";
            try { var tb = m_block as Sandbox.ModAPI.Ingame.IMyTerminalBlock; if (tb != null) data = tb.CustomData ?? ""; } catch { }
            if (data == m_lastData) return;
            m_lastData = data;
            var next = MapOptions.Parse(data);
            if (!next.SameView(m_opt)) { m_idle = IdleRuns; m_framed = false; }
            m_opt = next;
        }

        /// <summary>The body View= names, or -1.</summary>
        int PinnedBody() { return m_opt.View == ViewMode.Body || m_opt.View == ViewMode.Chart ? SystemMapHost.Model.Find(m_opt.BodyName) : -1; }

        void FrameTarget()
        {
            int b = m_opt.View == ViewMode.Body ? PinnedBody() : -1;
            if (b >= 0) m_view.FitBody(b); else m_view.FitAll();
        }

        /// <summary>Ease toward what View= asks for, unless someone is using the screen.</summary>
        void Steer()
        {
            if (!m_framed) { FrameTarget(); m_framed = true; return; }
            if (m_fast) return;
            if (m_idle < IdleRuns) { m_idle++; return; }
            double fx = m_view.FX, fy = m_view.FY, fz = m_view.FZ, mpp = m_view.Mpp;
            FrameTarget();
            double gx = m_view.FX, gy = m_view.FY, gz = m_view.FZ, gm = m_view.Mpp;
            m_view.FX = fx; m_view.FY = fy; m_view.FZ = fz; m_view.Mpp = mpp;
            const double k = 0.2;                                          // settles in about two seconds
            m_view.FX += (gx - m_view.FX) * k; m_view.FY += (gy - m_view.FY) * k; m_view.FZ += (gz - m_view.FZ) * k;
            m_view.Mpp = Math.Exp(Math.Log(m_view.Mpp) + (Math.Log(gm) - Math.Log(m_view.Mpp)) * k);
            if (m_opt.SpinDeg != 0) m_view.Rotate(m_opt.SpinDeg * Math.PI / 180.0 / 6.0, 0);
        }

        // ------------------------------------------------------------------ touch

        void Touch(Vector2 off, float mapW, float h)
        {
            var r = NextReading();
            if (!r.Available) { m_down = false; return; }
            Vector2 c = r.Cursor - off;
            if (r.JustPressed) { m_down = true; m_dragging = false; m_downAt = c; m_last = c; m_idle = 0; }
            if (m_down && r.Pressed)
            {
                if (!m_dragging && (c - m_downAt).Length() > TapSlop) m_dragging = true;
                if (m_dragging) { m_view.PanByPixels(c.X - m_last.X, c.Y - m_last.Y); m_idle = 0; }
                m_last = c;
            }
            if (m_down && r.JustReleased) { m_down = false; m_idle = 0; if (!m_dragging) Tap(c, mapW, h); }
        }

        void Tap(Vector2 c, float mapW, float h)
        {
            int b = ButtonAt(c, h, SystemScene.Buttons);
            if (b >= 0)
            {
                float cx = m_view.W * 0.5f, cy = m_view.H * 0.5f;
                switch (b)
                {
                    case 0: m_view.ZoomAt(0.5, cx, cy); break;
                    case 1: m_view.ZoomAt(2.0, cx, cy); break;
                    case 2: m_view.Rotate(-0.26, 0); break;
                    case 3: m_view.Rotate(0.26, 0); break;
                    case 4: m_view.FitAll(); m_sel = -1; m_selId = 0; break;
                }
                return;
            }
            if (c.X > mapW || c.Y < 0) return;
            MapItem hit;
            if (m_view.HitTest(c.X, c.Y, TapSlop, out hit))
            {
                bool again = m_sel == hit.Index;
                bool framed = again && m_bodyFramed == hit.Index;
                m_sel = hit.Index; m_selId = SystemMapHost.Model.Bodies[hit.Index].S.Id;
                if (framed) EnterChart(hit.Index);                         // third tap: its whole surface
                else if (again) { m_view.FitBody(hit.Index); m_bodyFramed = hit.Index; }   // second tap: it and its moons
                else m_bodyFramed = -1;
            }
            else { m_sel = -1; m_selId = 0; m_bodyFramed = -1; }
        }
        int m_bodyFramed = -1;

        static int ButtonAt(Vector2 p, float h, string[] labels)
        {
            for (int i = 0; i < labels.Length; i++)
            {
                float x, y; SystemScene.ButtonBox(i, h, out x, out y);
                if (p.X >= x && p.X <= x + SystemScene.ButtonSize && p.Y >= y && p.Y <= y + SystemScene.ButtonSize) return i;
            }
            return -1;
        }

        void Buttons(MySpriteDrawFrame f, Vector2 off, float h, Color fg, Color bg, string[] labels)
        {
            for (int i = 0; i < labels.Length; i++)
            {
                if (labels[i].Length == 0) continue;
                var c = off + new Vector2(SystemScene.ButtonMargin + i * SystemScene.ButtonStep + SystemScene.ButtonSize * 0.5f, h - SystemScene.ButtonBottom + SystemScene.ButtonSize * 0.5f);
                f.Add(new MySprite(SpriteType.TEXTURE, Square, c, new Vector2(SystemScene.ButtonSize, SystemScene.ButtonSize), Mix(bg, fg, 0.35f)));
                f.Add(new MySprite(SpriteType.TEXTURE, Square, c, new Vector2(SystemScene.ButtonSize - 2, SystemScene.ButtonSize - 2), bg));
                if (labels[i] == SystemScene.AllButton)
                {
                    var icon = new List<Prim>();
                    SystemScene.AllIcon(icon, 0, 0, SystemScene.ButtonSize - 8, Pack(fg));
                    foreach (var p in icon) f.Add(ToSprite(p, c));
                    continue;
                }
                var t = MySprite.CreateText(labels[i], "Monospace", fg, 0.6f, TextAlignment.CENTER);
                t.Position = c - new Vector2(0, 9);
                f.Add(t);
            }
        }

        // ------------------------------------------------------------------ text

        string BodyInfo(int b)
        {
            var model = SystemMapHost.Model;
            if (b < 0 || b >= model.Bodies.Count) return "";
            var B = model.Bodies[b]; var s = B.S;
            var sb = new StringBuilder();
            sb.Append(B.Label).Append('\n').Append(B.Kind).Append('\n');
            if (B.IsMoon && B.Parent >= 0) sb.Append("moon of ").Append(model.Bodies[B.Parent].Label).Append('\n');
            sb.Append("radius ").Append((s.Radius / 1000).ToString("0.0")).Append(" km\n");
            if (s.MaxRadius > s.MinRadius) sb.Append("relief ").Append(Km(s.MaxRadius - s.MinRadius)).Append('\n');
            if (s.SurfaceGravity > 0) sb.Append("gravity ").Append(s.SurfaceGravity.ToString("0.00")).Append(" g\n");
            if (s.HasAtmosphere)
            {
                sb.Append("air ").Append((s.AirDensity * 100).ToString("0")).Append("%");
                if (s.Oxygen > 0) sb.Append(", oxygen ").Append((s.Oxygen * 100).ToString("0")).Append("%");
                sb.Append('\n');
                if (s.AtmosphereRadius > s.Radius) sb.Append("air to ").Append(Km(s.AtmosphereRadius - s.Radius)).Append(" up\n");
            }
            else sb.Append("no air\n");
            if (B.Moons.Count > 0)
            {
                sb.Append(B.Moons.Count == 1 ? "moon: " : "moons: ");
                for (int i = 0; i < B.Moons.Count; i++) sb.Append(i > 0 ? ", " : "").Append(model.Bodies[B.Moons[i]].Label);
                sb.Append('\n');
            }
            if (SystemMapHost.HavePlayer)
            {
                var me = SystemMapHost.Player;
                double dx = s.X - me.X, dy = s.Y - me.Y, dz = s.Z - me.Z;
                double d = Math.Sqrt(dx * dx + dy * dy + dz * dz) - s.Radius;
                sb.Append(d <= 0 ? "you are on it\n" : Km(d) + " to surface\n");
            }
            sb.Append(m_bodyFramed == b ? "\ntap again: whole surface" : "\ntap again: zoom in");
            return sb.ToString();
        }

        static string Wrap(string text, int cols)
        {
            var sb = new StringBuilder();
            foreach (var line in text.Split('\n'))
            {
                foreach (var part in SystemScene.Wrap(line, cols)) sb.Append(part).Append('\n');
            }
            return sb.ToString();
        }

        public static string Km(double m)
        {
            double km = m / 1000.0;
            return km >= 10000 ? (km / 1000).ToString("0") + "k km" : km >= 100 ? km.ToString("N0") + " km" : km >= 1 ? km.ToString("0.0") + " km" : m.ToString("0") + " m";
        }

        static Color Rgb(int rgb) { return new Color((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        static Color Mix(Color a, Color b, float t) { return new Color((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
    }
}
