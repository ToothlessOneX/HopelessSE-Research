// THE GALAXY MAP, ON AN LCD.
//
// A text surface script: it appears in any screen's Content dropdown as
// "Hopeless Galaxies Map", beside Energy and Artificial Horizon, and the game makes
// one per surface that picks it. No programmable block. The shape is v2's system
// map (Integration/SystemMapScript.cs) -- a thin script over a class that names
// no game type -- and the class it draws is Core/GalaxyView.cs, which the
// offline gate tools/Map.cs holds to account. What is here is only what cannot
// run without the game: reading the surface, touch, and turning the view's
// frame into sprites.
//
// WHAT YOU SEE. All 125 stars, coloured by class; the ones you have not been to
// are dim, and nothing that orbits them is shown at any zoom. Zoom in on a star
// you HAVE been to and, once the system is big enough to read, its orbits,
// planets and moons appear -- continuously, no mode switch, like No Man's Sky.
// "+" marks you. Tap anything for its details; tap a selected star again to fly
// the view into its system.
//
// WHEN NOBODY TOUCHES IT the view eases back to what View= asks for: the system
// you are in (Auto), the whole galaxy (Galaxy, turning slowly -- Spin=), or one
// system pinned (View=S12). Ten seconds after the last touch.
//
// PLUGIN, NOT MOD, and it matters here in one place: the game rebuilds its list
// of screen scripts at every session load, from the game's own assemblies and
// the mods' -- a plugin is not guaranteed to be among them. Patch_TssFactory
// adds this assembly right after that rebuild, before any block asks for a
// script, so a map saved on a screen is there when the world loads.
using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using VRage.Game.GUI.TextPanel;
using VRageMath;
using HopelessGalaxies.Core;
using IngameTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;
using IngameCubeBlock = VRage.Game.ModAPI.Ingame.IMyCubeBlock;

namespace HopelessGalaxies.Map
{
    [MyTextSurfaceScript(MapScript.Id, "Hopeless Galaxies Map")]
    public partial class MapScript : MyTSSCommon
    {
        public const string Id = "HopelessGalaxies_Map";

        const string Square = "SquareSimple";
        static readonly string[] CircleCandidates = { "Circle", "SquareSimple" };   // v2 learned: ask, never assume
        const float HeaderH = 20f;
        const float PanelFrac = 0.36f;
        const float TapSlop = 10f;                // generous: a finger on a far screen is not a mouse
        const int IdleRuns = 60;                  // Update10 is six runs a second: ten seconds

        readonly GalaxyView m_view = new GalaxyView();
        readonly StringBuilder m_sb = new StringBuilder();
        string m_circle = Square, m_half = Square, m_ring = Square, m_tri = Square;
        MapOptions m_opt = new MapOptions();
        string m_lastData;
        int m_runs, m_idle = IdleRuns;
        bool m_framed, m_loggedError;
        float m_charW = 7f, m_lineH = 12f;

        // selection
        MapKind m_selKind; int m_sel = -1;
        // touch
        bool m_down, m_dragging; Vector2 m_downAt, m_last;

        public MapScript(IngameTextSurface surface, IngameCubeBlock block, Vector2 size) : base(surface, block, size)
        {
            try
            {
                var have = new List<string>();
                surface.GetSprites(have);
                foreach (var c in CircleCandidates) if (have.Contains(c)) { m_circle = c; break; }
                // the rest of the shapes the map draws, asked for the same way
                if (have.Contains("SemiCircle")) m_half = "SemiCircle";
                if (have.Contains("CircleHollow")) m_ring = "CircleHollow";
                if (have.Contains("Triangle")) m_tri = "Triangle";
                m_sb.Clear().Append("0000000000");
                var v = surface.MeasureStringInPixels(m_sb, "Monospace", 0.4f);
                if (v.X > 1) { m_charW = v.X / 10f; m_lineH = Math.Max(8f, v.Y); }
            }
            catch (Exception) { }
            s_live.Add(this);
        }

        // ------------------------------------------------------------------ every frame
        //
        // A screen script runs at most six times a second (ScriptUpdate.Update10
        // is the fastest the enum has: 1.210 IL). Reading touch only then lost
        // clicks -- TouchScreenAPI's JustPressed/JustReleased last one frame --
        // and a cursor drawn six times a second trails the hand. So the plugin's
        // own Update calls FrameTick every frame: every screen reads its touch
        // (cheap) and LATCHES the edges, and a screen being aimed at redraws at
        // 20 Hz (the scene costs ~0.25 ms to build; a programmable block
        // redrawing every tick is the same DrawFrame, so this is a supported
        // use). The six-a-second Run still drives the clocks -- idle, easing,
        // spin -- so aiming at a screen does not speed anything up.

        static readonly List<MapScript> s_live = new List<MapScript>();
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

        void Poll()
        {
            if (!MapTouch.Ready) { m_cursorOn = false; return; }
            bool was = m_cursorOn;
            var r = MapTouch.Read(m_block, m_surface);
            m_cursorOn = r.Available;
            if (r.Available)
            {
                m_cursorAt = r.Cursor;
                m_pressed = r.Pressed;
                m_jp |= r.JustPressed; m_jr |= r.JustReleased;
            }
            else if (m_pressed) { m_pressed = false; m_jr = true; }      // slid off the screen mid-press
            if ((m_cursorOn && s_frame % 3 == 0) || (was && !m_cursorOn) || m_jp || m_jr)
            {
                m_fast = true;
                try { Run(); } finally { m_fast = false; }
            }
        }

        /// <summary>The touch since the last draw: the latest cursor, and any press or release that happened in between.</summary>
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
            try { ReleasePlanetViews(); } catch { }
            base.Dispose();
        }

        public override void Run()
        {
            try
            {
                base.Run();
                Draw();
            }
            catch (Exception e)
            {
                if (!m_loggedError) { m_loggedError = true; VRage.Utils.MyLog.Default.WriteLineAndConsole("[HopelessGalaxies] galaxy map draw failed on one screen: " + e); }
                try
                {
                    using (var f = m_surface.DrawFrame())
                        f.Add(MySprite.CreateText("Map error -- see the game log", "Monospace", m_foregroundColor, 0.6f, TextAlignment.LEFT));
                }
                catch { }
            }
        }

        // ------------------------------------------------------------------ frame

        void Draw()
        {
            if (!m_fast) m_runs++;
            var stars = MapHost.Stars;
            Vector2 tex = m_surface.TextureSize, surf = m_surface.SurfaceSize;
            Vector2 off = (tex - surf) * 0.5f;
            float w = surf.X, h = surf.Y;
            // v2's rule (Core/MapInk.cs): keep the block's hue, but never let its
            // colours wash the map out. Every shape below is drawn in these two.
            Color bg = Rgb(MapInk.Ground(m_backgroundColor.R, m_backgroundColor.G, m_backgroundColor.B));
            Color fg = Rgb(MapInk.Ink(m_foregroundColor.R, m_foregroundColor.G, m_foregroundColor.B));

            if (stars == null)
            {
                using (var f = m_surface.DrawFrame())
                {
                    f.Add(new MySprite(SpriteType.TEXTURE, Square, off + new Vector2(w * 0.5f, h * 0.5f), new Vector2(w, h), bg));
                    f.Add(MySprite.CreateText("Hopeless Galaxies map\nno galaxy in this world", "Monospace", fg, 0.6f, TextAlignment.LEFT));
                }
                return;
            }

            if (m_view.StarCount != stars.Count) { m_view.SetWorld(stars, MapHost.Bodies); m_framed = false; }
            if (m_runs % 3 == 1) ReadOptions();

            // Phase 2: a visited body's globe, or the ground under the screen,
            // instead of the map. See MapScript.Planet.cs.
            if (DrawPlanetViews(off, w, h, fg, bg)) return;

            bool sel = m_sel >= 0;
            float mapW = sel ? w * (1f - PanelFrac) : w;
            m_view.Iconic = true;
            m_view.W = mapW; m_view.H = h;
            m_view.Pitch = m_opt.TiltDeg * Math.PI / 180.0;

            Touch(off, mapW, h);
            Steer();

            m_view.Build(s => MapHost.Found.HasSystem(s), MapHost.BodyRgb, MapHost.Current,
                         MapHost.HavePlayer, MapHost.Player.X, MapHost.Player.Y, MapHost.Player.Z);

            // THE LOOK is Core/MapScene.cs: one Prim, one sprite. Seen offline
            // with the game's own textures by tools/MapPreview.cs + mappreview.py.
            int focus = m_selKind == MapKind.Star && m_sel >= 0 ? m_sel : Target();
            if (focus >= 0 && m_view.Mpp > m_view.DetailMpp(focus) * 1.5) focus = -1;
            m_facts.Fg = Pack(fg); m_facts.Bg = Pack(bg);
            m_facts.Explored = MapHost.Found.SystemCount; m_facts.StarsTotal = MapHost.Stars.Count;
            m_facts.Focus = focus; m_facts.Current = MapHost.Current;
            m_facts.SelKind = sel ? (int)m_selKind : -1; m_facts.Sel = m_sel;
            m_facts.PanelText = sel ? (m_selKind == MapKind.Star ? StarInfo(m_sel) : BodyInfo(m_sel)) : null;
            m_facts.LabelLevel = m_opt.Labels;
            m_facts.CharW = m_charW; m_facts.LineH = m_lineH;
            m_facts.TouchReady = MapTouch.Ready;
            m_facts.ScaleText = Km(m_view.Mpp * 60);
            m_facts.RingMetres = Config.GalaxySpacing;
            m_facts.CursorOn = m_cursorOn && MapTouch.Ready;
            m_facts.CursorX = m_cursorAt.X - off.X; m_facts.CursorY = m_cursorAt.Y - off.Y;
            MapItem over;
            if (m_facts.CursorOn && m_facts.CursorX <= mapW && m_view.HitTest(m_facts.CursorX, m_facts.CursorY, TapSlop, out over))
            { m_facts.HoverKind = (int)over.Kind; m_facts.Hover = over.Index; }
            else { m_facts.HoverKind = -1; m_facts.Hover = -1; }
            MapIcons.Pump();                                              // finished body faces onto the GPU
            var prims = MapScene.Build(m_view, m_facts, w, h, mapW);

            using (var f = m_surface.DrawFrame())
                foreach (var p in prims) f.Add(ToSprite(p, off));
        }

        readonly MapFacts m_facts = MakeFacts();

        static MapFacts MakeFacts()
        {
            var f = new MapFacts();
            f.VisitedBody = b => MapHost.Found.HasBody(b);
            f.KnownSystem = s => MapHost.Found.HasSystem(s);
            // POSTS COME FROM HopelessEncounters, WHICH IS A DIFFERENT MOD.
            // The plugin asked ProcSys3.Hope.HopeStations directly because it was all one
            // assembly. A standalone map has no such reference and must not invent one, so
            // nothing is marked as having a post until a provider is wired in. ONE call site.
            f.PostsOn = b => 0;
            f.IconOf = b => MapIcons.For(b);
            f.BodyRgb = MapHost.BodyRgb;
            f.LabelOf = b =>
            {
                string name = b >= 0 && b < MapHost.Bodies.Count ? MapHost.Bodies[b].Name ?? "" : "";
                int dash = name.IndexOf('-');
                return dash < 0 ? name : name.Substring(dash + 1);
            };
            return f;
        }

        static int Pack(Color c) { return (c.R << 16) | (c.G << 8) | c.B; }

        /// <summary>The cursor, for the views that draw themselves (globe, ground chart).</summary>
        void DrawCursor(MySpriteDrawFrame f, Vector2 off, Color fg, Color bg)
        {
            if (!m_cursorOn || !MapTouch.Ready) return;
            var ps = new List<Prim>();
            MapScene.Cursor(ps, m_cursorAt.X - off.X, m_cursorAt.Y - off.Y, Pack(fg), Pack(bg));
            foreach (var p in ps) f.Add(ToSprite(p, off));
        }

        /// <summary>
        /// One Prim, one sprite. Colours are PREMULTIPLIED (Color * alpha, the
        /// form Keen's own scripts use for transparency), so a translucent shape
        /// darkens toward what is under it rather than brightening it.
        /// </summary>
        MySprite ToSprite(Prim p, Vector2 off)
        {
            var col = Rgb(p.Rgb);
            if (p.A < 255) col = col * (p.A / 255f);
            var at = off + new Vector2(p.X, p.Y);
            if (p.Kind == PrimKind.Image)
                return new MySprite(SpriteType.TEXTURE, p.Text, at, new Vector2(p.W, p.H), Color.White, null, TextAlignment.CENTER, p.Rot);
            if (p.Kind == PrimKind.Text)
            {
                var t = MySprite.CreateText(p.Text ?? "", "Monospace", col, p.Scale,
                                            p.Align == 1 ? TextAlignment.CENTER : p.Align == 2 ? TextAlignment.RIGHT : TextAlignment.LEFT);
                t.Position = at;
                return t;
            }
            string tex = p.Kind == PrimKind.Disc ? m_circle
                       : p.Kind == PrimKind.Half ? m_half
                       : p.Kind == PrimKind.Ring ? m_ring
                       : p.Kind == PrimKind.Tri ? m_tri : Square;
            return new MySprite(SpriteType.TEXTURE, tex, at, new Vector2(p.W, p.H), col, null, TextAlignment.CENTER, p.Rot);
        }

        // ------------------------------------------------------------------ camera

        void ReadOptions()
        {
            string data = null;
            try { var tb = m_block as Sandbox.ModAPI.Ingame.IMyTerminalBlock; if (tb != null) data = tb.CustomData; } catch { }
            if (data == m_lastData) return;
            m_lastData = data;
            var next = MapOptions.Parse(data, MapHost.Stars.Count);
            if (next.View != m_opt.View) m_idle = IdleRuns;               // a new View= takes effect at once
            m_opt = next;
        }

        /// <summary>Ease toward what View= asks for, unless someone is using the screen.</summary>
        void Steer()
        {
            if (!m_framed)
            {
                m_view.Yaw = 0.52;
                if (m_opt.View == MapOptions.ViewGalaxy || MapHost.Current < 0) m_view.FitGalaxy(); else m_view.FitSystem(Target());
                m_framed = true;
                return;
            }
            if (m_fast) return;                                             // an extra redraw: the clock does not move
            if (m_idle < IdleRuns) { m_idle++; return; }

            int target = Target();
            // Where the view WOULD be if framed now -- measured by framing and
            // putting the camera back, so no second view (and no second copy of
            // the catalogue's per-system lists) is built six times a second.
            double fx = m_view.FX, fy = m_view.FY, fz = m_view.FZ, mpp = m_view.Mpp, max = m_view.MaxMpp;
            if (target < 0) m_view.FitGalaxy(); else m_view.FitSystem(target);
            double gx = m_view.FX, gy = m_view.FY, gz = m_view.FZ, gm = m_view.Mpp;
            m_view.FX = fx; m_view.FY = fy; m_view.FZ = fz; m_view.Mpp = mpp; m_view.MaxMpp = Math.Max(max, m_view.MaxMpp);

            // 20% of the way each run: settles in about two seconds, never jumps.
            const double k = 0.2;
            m_view.FX += (gx - m_view.FX) * k; m_view.FY += (gy - m_view.FY) * k; m_view.FZ += (gz - m_view.FZ) * k;
            m_view.Mpp = Math.Exp(Math.Log(m_view.Mpp) + (Math.Log(gm) - Math.Log(m_view.Mpp)) * k);
            if (target < 0 && m_opt.SpinDeg != 0) m_view.Rotate(m_opt.SpinDeg * Math.PI / 180.0 / 6.0, 0);
        }

        int Target()
        {
            if (m_opt.View == MapOptions.ViewGalaxy) return -1;
            if (m_opt.View >= 0) return m_opt.View;
            return MapHost.Current;                                       // Auto
        }

        // ------------------------------------------------------------------ touch

        void Touch(Vector2 off, float mapW, float h)
        {
            var r = NextReading();
            if (!r.Available) { m_down = false; return; }
            Vector2 c = r.Cursor - off;                                     // into map pixels (the map has no header band)
            if (r.JustPressed) { m_down = true; m_dragging = false; m_downAt = c; m_last = c; m_idle = 0; }
            if (m_down && r.Pressed)
            {
                if (!m_dragging && (c - m_downAt).Length() > TapSlop) m_dragging = true;
                if (m_dragging) { m_view.PanByPixels(c.X - m_last.X, c.Y - m_last.Y); m_idle = 0; }
                m_last = c;
            }
            if (m_down && r.JustReleased)
            {
                m_down = false; m_idle = 0;
                if (!m_dragging) Tap(c, mapW, h);
            }
        }

        void Tap(Vector2 c, float mapW, float h)
        {
            // buttons first
            int b = ButtonAt(c, h);
            if (b >= 0)
            {
                float cx = m_view.W * 0.5f, cy = m_view.H * 0.5f;
                switch (b)
                {
                    case 0: m_view.ZoomAt(0.5, cx, cy); break;
                    case 1: m_view.ZoomAt(2.0, cx, cy); break;
                    case 2: m_view.Rotate(-0.26, 0); break;
                    case 3: m_view.Rotate(0.26, 0); break;
                    case 4:
                        int s = m_selKind == MapKind.Star && m_sel >= 0 ? m_sel : MapHost.Current;
                        bool galaxyScale = s < 0 || m_view.Mpp > m_view.DetailMpp(s) * 1.5;
                        if (galaxyScale && s >= 0) m_view.FitSystem(s); else m_view.FitGalaxy();
                        break;
                }
                return;
            }
            if (c.X > mapW || c.Y < 0) return;                              // the info panel is not the map
            MapItem hit;
            if (m_view.HitTest(c.X, c.Y, TapSlop, out hit))
            {
                bool again = m_sel == hit.Index && ((hit.Kind == MapKind.Star) == (m_selKind == MapKind.Star));
                m_sel = hit.Index; m_selKind = hit.Kind;
                if (again && hit.Kind == MapKind.Star) m_view.FitSystem(hit.Index);          // second tap: fly in
                else if (again && MapHost.Found.HasBody(hit.Index)) EnterGlobe(hit.Index);               // second tap on a visited body: its globe
                else if (again) m_view.ZoomAt(0.5, hit.X, hit.Y);
            }
            else m_sel = -1;
        }

        static readonly string[] ButtonText = { "+", "-", "<", ">", MapScene.GalaxyButton };

        int ButtonAt(Vector2 p, float h) { return ButtonAt(p, h, ButtonText); }

        static int ButtonAt(Vector2 p, float h, string[] labels)
        {
            for (int i = 0; i < labels.Length; i++)
            {
                float x, y; MapScene.ButtonBox(i, h, out x, out y);
                if (p.X >= x && p.X <= x + MapScene.ButtonSize && p.Y >= y && p.Y <= y + MapScene.ButtonSize) return i;
            }
            return -1;
        }

        void Buttons(MySpriteDrawFrame f, Vector2 off, float h, Color fg, Color bg) { Buttons(f, off, h, fg, bg, ButtonText); }

        void Buttons(MySpriteDrawFrame f, Vector2 off, float h, Color fg, Color bg, string[] labels)
        {
            for (int i = 0; i < labels.Length; i++)
            {
                var c = off + new Vector2(6 + i * 30 + 13, h - 30 + 13);
                f.Add(new MySprite(SpriteType.TEXTURE, Square, c, new Vector2(26, 26), Mix(bg, fg, 0.35f)));
                f.Add(new MySprite(SpriteType.TEXTURE, Square, c, new Vector2(24, 24), bg));
                if (labels[i] == MapScene.GalaxyButton)
                {
                    var icon = new List<Prim>();
                    MapScene.GalaxyIcon(icon, 0, 0, MapScene.ButtonSize - 6, Pack(fg));
                    foreach (var p in icon) f.Add(ToSprite(p, c));
                    continue;
                }
                var t = MySprite.CreateText(labels[i], "Monospace", fg, 0.6f, TextAlignment.CENTER);
                t.Position = c - new Vector2(0, 9);
                f.Add(t);
            }
        }

        // ------------------------------------------------------------------ text

        string StarInfo(int s)
        {
            if (s < 0 || s >= MapHost.Stars.Count) return "";
            var st = MapHost.Stars[s];
            var sb = new StringBuilder();
            sb.Append("S").Append(s).Append(" system\n")
              .Append(Catalogue.StarName[st.Class]).Append(" star, luminosity ").Append(st.Luminosity.ToString("0.00")).Append('\n');
            if (MapHost.HavePlayer)
                sb.Append(s == MapHost.Current ? "you are here\n" : Km(StarIndex.Distance(st, MapHost.Player.X, MapHost.Player.Y, MapHost.Player.Z)) + " away\n");
            if (!MapHost.Found.HasSystem(s)) { sb.Append("\nunexplored -- go there to\nsee what orbits it\n\ntap again to fly in"); return sb.ToString(); }
            sb.Append('\n');
            foreach (int b in m_view.BodiesOf(s))
            {
                var bd = MapHost.Bodies[b];
                string n = bd.Name ?? ""; int dash = n.IndexOf('-');
                sb.Append(dash >= 0 ? n.Substring(dash + 1) : n).Append(' ').Append(MapHost.BodyKindWord(b))
                  .Append(bd.IsMoon ? " moon " : " ").Append((bd.Radius / 1000).ToString("0")).Append(" km\n");
            }
            sb.Append("\ntap again to fly in");
            return sb.ToString();
        }

        string BodyInfo(int b)
        {
            if (b < 0 || b >= MapHost.Bodies.Count) return "";
            var bd = MapHost.Bodies[b];
            var sb = new StringBuilder();
            sb.Append(bd.Name).Append('\n')
              .Append(MapHost.BodyKindWord(b)).Append(bd.IsMoon ? " moon" : " world").Append('\n')
              .Append("radius ").Append((bd.Radius / 1000).ToString("0.0")).Append(" km\n")
              .Append("gravity ").Append(bd.Gravity.ToString("0.00")).Append(" g\n")
              .Append("orbit ").Append(bd.OrbitAu.ToString("0.00")).Append(" AU\n")
              .Append(Catalogue.StarName[bd.StarClass]).Append(" star S").Append(bd.System).Append('\n');
            if (MapHost.HavePlayer)
            {
                double dx = bd.X - MapHost.Player.X, dy = bd.Y - MapHost.Player.Y, dz = bd.Z - MapHost.Player.Z;
                double d = Math.Max(0, Math.Sqrt(dx * dx + dy * dy + dz * dz) - bd.Radius);
                sb.Append(Km(d)).Append(" to surface\n");
            }
            sb.Append(MapHost.Found.HasBody(b) ? "\nvisited" : "\nseen from its system");
            return sb.ToString();
        }

        static string Wrap(string text, int cols)
        {
            var sb = new StringBuilder();
            foreach (var line in text.Split('\n'))
            {
                string l = line;
                while (l.Length > cols)
                {
                    int cut = l.LastIndexOf(' ', cols);
                    if (cut <= 0) cut = cols;
                    sb.Append(l.Substring(0, cut)).Append('\n');
                    l = l.Substring(cut).TrimStart();
                }
                sb.Append(l).Append('\n');
            }
            return sb.ToString();
        }

        static string Km(double m)
        {
            double km = m / 1000.0;
            return km >= 10000 ? (km / 1000).ToString("0") + "k km" : km >= 100 ? km.ToString("N0") + " km" : km.ToString("0.0") + " km";
        }

        static Color Rgb(int rgb) { return new Color((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        static Color Mix(Color a, Color b, float t) { return new Color((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
    }
}
