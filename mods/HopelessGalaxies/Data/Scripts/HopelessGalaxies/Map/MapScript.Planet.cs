// THE GALAXY MAP, PHASE 2: A PLANET'S WHOLE FACE, AND THE GROUND UNDER YOU.
//
// Two views that replace the map rather than overlay it -- v2's rule: "they are
// two different charts at two scales, and drawn together neither is readable".
//
// THE GLOBE. Tap a body you have visited, then tap it again: its whole surface,
// from our own generator (Core/Globe.cs, built on a worker by MapGlobes.cs),
// shaded and coloured, sea where Water Mod puts the sea. Drag to turn it; it
// turns by itself when nobody has touched it for ten seconds (Spin=). "-" goes
// back to the map, and so does changing View=.
// View=S12-p3 in Custom Data pins it. The picture is a generated texture
// (MapTextures.cs); Globe=Contour draws a flat contour chart of the whole
// planet instead, with nothing generated.
//
// THE GROUND. v2's contour chart of the ground around the screen
// (MapGround.cs). View=Ground always; View=Auto whenever the screen is within
// MapGround.GroundAltitude of the ground. "+"/"-" change the chart's width,
// The galaxy button shows the map until the screen has been left alone for ten seconds.
//
// RENDERING NEVER BLOCKS A FRAME. A 256-pixel globe is ~9 ms of arithmetic
// (measured in mono, 2026-09-21) -- a visible hitch six times a second on the
// game thread. So it is drawn on the thread pool into a fresh array, and the
// next run hands that array to the renderer. The screen shows the previous
// picture until then.
using System;
using System.Collections.Generic;
using System.Threading;
using VRage.Game.GUI.TextPanel;
using VRageMath;
using HopelessGalaxies.Core;

namespace HopelessGalaxies.Map
{
    public partial class MapScript
    {
        static readonly string[] GlobeButtons = { "", "-", "<", ">", MapScene.GalaxyButton };
        static readonly string[] GroundButtons = { "+", "-", "", "", MapScene.GalaxyButton };

        // globe
        int m_globe = -1;                 // body being shown, -1 none
        bool m_globeTapped;               // opened by touch rather than pinned by View=
        MapOptions m_seenOpt;
        double m_yaw = 0.6, m_tilt = 0.35;
        string m_tex;
        int m_texSize;
        bool m_texLive;                   // at least one picture has reached the renderer
        Globe m_rGlobe; double m_rYaw = double.NaN, m_rTilt = double.NaN;
        byte[] m_readyPixels; int m_readySize;
        int m_rendering;                  // 1 while a worker is drawing
        readonly object m_pixLock = new object();
        Globe m_flatFor; List<Relief.Segment> m_flat; int m_flatLevels; int m_flatCoastTag = -1;

        // ground
        readonly MapGround m_ground = new MapGround();
        bool m_mapByTouch;                // the galaxy button pressed on the ground chart: show the map until idle
        bool m_landed; double m_altitude = double.MaxValue;
        Sandbox.Game.Entities.MyPlanet m_planet;

        void EnterGlobe(int body)
        {
            m_globe = body; m_globeTapped = true; m_idle = 0;
        }

        void ReleasePlanetViews()
        {
            if (m_tex != null) MapTextures.Release(m_tex);
            m_tex = null; m_texLive = false;
        }

        /// <summary>True when a planet view drew the frame; false leaves it to the map.</summary>
        bool DrawPlanetViews(Vector2 off, float w, float h, Color fg, Color bg)
        {
            // A new View= (Custom Data or the terminal) takes over at once, and
            // closes a globe that was opened by touch.
            if (!ReferenceEquals(m_opt, m_seenOpt)) { m_seenOpt = m_opt; if (m_globeTapped) { m_globe = -1; m_globeTapped = false; } }

            // What View= pins, once nobody is using the screen. A globe opened
            // by touch stays until "-" or the galaxy button: it is what the player asked to
            // look at, and it turns by itself while they look.
            bool idle = m_idle >= IdleRuns;
            if (idle)
            {
                m_mapByTouch = false;
                int pinned = PinnedBody();
                if (pinned >= 0) { if (m_globe != pinned) { m_globe = pinned; m_globeTapped = false; } }
                else if (m_globe >= 0 && !m_globeTapped) m_globe = -1;      // the pin was removed
            }

            if (m_globe >= 0)
            {
                if (!idle && !m_fast) m_idle++;
                DrawGlobe(off, w, h, fg, bg);
                return true;
            }

            if (m_runs % 3 == 0) Sense();
            bool ground = !m_mapByTouch && m_planet != null
                       && (m_opt.View == MapOptions.ViewGround || (m_opt.View == MapOptions.ViewAuto && m_landed));
            if (!ground) return false;
            if (!idle && !m_fast) m_idle++;
            return DrawGround(off, w, h, fg, bg);
        }

        int PinnedBody()
        {
            string name = m_opt.BodyName;
            var bodies = MapHost.Bodies;
            if (name == null || bodies == null) return -1;
            for (int i = 0; i < bodies.Count; i++)
                if (string.Equals(bodies[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return MapHost.Found.HasBody(i) ? i : -1;        // only what this player has visited
            return -1;
        }

        bool BlockPosition(out Vector3D at)
        {
            at = Vector3D.Zero;
            var e = m_block as VRage.ModAPI.IMyEntity;
            if (e == null) return false;
            at = e.GetPosition();
            return true;
        }

        void Sense()
        {
            Vector3D at;
            m_planet = null; m_landed = false; m_altitude = double.MaxValue;
            try
            {
                if (!BlockPosition(out at)) return;
                double alt;
                m_planet = MapGround.PlanetUnder(at, out alt);
                m_altitude = alt;
                m_landed = m_planet != null && alt < MapGround.GroundAltitude;
            }
            catch (Exception) { m_planet = null; }
        }

        // ================================================================ globe

        void DrawGlobe(Vector2 off, float w, float h, Color fg, Color bg)
        {
            float mapW = w * (1f - PanelFrac);
            PlanetTouch(off, h, GlobeButtons, true);
            if (m_globe < 0) return;                                        // "-" was pressed this run: the map draws next run

            var g = MapGlobes.For(m_globe);
            if (m_idle >= IdleRuns && m_opt.SpinDeg != 0 && !m_fast) m_yaw += m_opt.SpinDeg * Math.PI / 180.0 / 6.0;   // Update10: six runs a second
            bool shaded = !m_opt.GlobeContour && MapTextures.Available;
            float top = HeaderH, side = Math.Min(mapW, h - HeaderH) * 0.94f;
            Vector2 centre = off + new Vector2(mapW * 0.5f, top + (h - top) * 0.5f);

            if (g != null && shaded) PumpGlobe(g, side);

            using (var f = m_surface.DrawFrame())
            {
                f.Add(new MySprite(SpriteType.TEXTURE, Square, off + new Vector2(w * 0.5f, h * 0.5f), new Vector2(w, h), bg));
                string name = MapHost.Bodies[m_globe].Name;
                if (g == null)
                {
                    // THREE STATES, NOT TWO. A grafted body whose live planet we hold is being
                    // charted from that planet's own heightmap, so saying its ground is "not
                    // charted" would be false and would read as a feature removed. Only a graft
                    // with no live planet behind it gets the old message.
                    string why;
                    if (!MapGlobes.IsAuthored(m_globe))
                        why = "charting " + name + " ...";
                    else if (GraftGlobes.Knows(m_globe))
                        why = "charting " + name + "\nfrom its own heightmap ...";
                    else
                        why = "an authored world:\nits ground is its author's,\nnot charted from the seed";
                    var t = MySprite.CreateText(why, "Monospace", fg, 0.5f, TextAlignment.CENTER);
                    t.Position = centre - new Vector2(0, 12);
                    f.Add(t);
                }
                else if (shaded)
                {
                    if (m_texLive)
                        f.Add(new MySprite(SpriteType.TEXTURE, m_tex, centre, new Vector2(side, side), Color.White));
                    else
                    {
                        var t = MySprite.CreateText("drawing " + name + " ...", "Monospace", fg, 0.5f, TextAlignment.CENTER);
                        t.Position = centre - new Vector2(0, 8);
                        f.Add(t);
                    }
                }
                else FlatChart(f, g, off, mapW, h, fg, bg);

                GlobeHeader(f, off, w, fg, bg, name, shaded);
                GlobePanel(f, off, w, h, mapW, fg, bg, g);
                if (MapTouch.Ready) Buttons(f, off, h, fg, bg, GlobeButtons);
                DrawCursor(f, off, fg, bg);
            }
        }

        /// <summary>Hand a finished picture to the renderer, and start the next one if the view has moved.</summary>
        void PumpGlobe(Globe g, float side)
        {
            int size = side > 160 ? 256 : 128;
            if (m_tex == null)
            {
                int sh = 0; try { sh = m_surface.GetHashCode(); } catch { }
                long id = 0; try { id = m_block.EntityId; } catch { }
                m_tex = MapTextures.NameFor(id, sh);
            }
            byte[] ready = null; int readySize = 0;
            lock (m_pixLock) { if (m_readyPixels != null) { ready = m_readyPixels; readySize = m_readySize; m_readyPixels = null; } }
            if (ready != null && MapTextures.Upload(m_tex, readySize, ready)) { m_texLive = true; m_texSize = readySize; }

            bool moved = !ReferenceEquals(g, m_rGlobe) || (size != m_texSize && m_texLive)
                      || double.IsNaN(m_rYaw) || Math.Abs(m_yaw - m_rYaw) > 0.004 || Math.Abs(m_tilt - m_rTilt) > 0.004;
            if (!moved || Interlocked.CompareExchange(ref m_rendering, 1, 0) != 0) return;
            m_rGlobe = g; m_rYaw = m_yaw; m_rTilt = m_tilt;
            double yaw = m_yaw, tilt = m_tilt;
            // UNREACHABLE, AND KEPT HONEST RATHER THAN DELETED.
            //
            // `ThreadPool` is prohibited in a mod -- measured in game, 2026-10-05. It was pooled
            // here because a full shaded globe is far too expensive for one frame.
            //
            // But this whole method is dead in the mod: `MapTextures.Available` is permanently
            // false (there is no mod-side generated-texture API), so `shaded` is always false and
            // `PumpGlobe` is never called. Rather than leave a prohibited call in an unreachable
            // branch -- which the IL checker rejects whether it runs or not -- the render is done
            // inline and the method stays, so the plugin version remains diffable against it and
            // the single file that changes if a texture route is ever found is still MapTextures.
            try
            {
                var px = new byte[size * size * 4];
                g.Render(px, size, yaw, tilt);
                lock (m_pixLock) { m_readyPixels = px; m_readySize = size; }
            }
            catch (Exception) { }
            finally { Interlocked.Exchange(ref m_rendering, 0); }
        }

        /// <summary>Globe=Contour: the whole planet as a flat chart, coastline bold. Nothing generated.</summary>
        void FlatChart(MySpriteDrawFrame f, Globe g, Vector2 off, float mapW, float h, Color fg, Color bg)
        {
            if (!ReferenceEquals(g, m_flatFor))
            {
                const int N = 48;
                var grid = new Relief.Grid { N = N, HalfWidth = Math.PI * g.RadiusM, H = new double[N * N], Min = double.MaxValue, Max = double.MinValue };
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        double fi = x / (double)(N - 1) * g.LonN, fj = y / (double)(N - 1) * g.LatN - 0.5;
                        int i0 = (int)Math.Floor(fi), j0 = (int)Math.Floor(fj);
                        double ti = fi - i0, tj = fj - j0;
                        double v = (g.At(i0, j0) * (1 - ti) + g.At(i0 + 1, j0) * ti) * (1 - tj) + (g.At(i0, j0 + 1) * (1 - ti) + g.At(i0 + 1, j0 + 1) * ti) * tj;
                        grid.H[y * N + x] = v;
                        if (v < grid.Min) grid.Min = v;
                        if (v > grid.Max) grid.Max = v;
                    }
                int used;
                m_flat = Relief.ContourWithinBudget(grid, 6, Relief.SegmentBudget - 120, out used);
                m_flatLevels = used; m_flatCoastTag = -1;
                if (g.SeaH >= 0 && g.SeaH > grid.Min && g.SeaH < grid.Max) { m_flatCoastTag = 99; Relief.ContourAt(grid, g.SeaH, 99, m_flat, Relief.SegmentBudget); }
                m_flatFor = g;
            }
            float cw = mapW * 0.94f, ch = cw * 0.5f;
            if (ch > (h - HeaderH) * 0.9f) { ch = (h - HeaderH) * 0.9f; cw = ch * 2; }
            float ox = off.X + (mapW - cw) * 0.5f, oy = off.Y + HeaderH + (h - HeaderH - ch) * 0.5f;
            f.Add(new MySprite(SpriteType.TEXTURE, Square, new Vector2(ox + cw * 0.5f, oy + ch * 0.5f), new Vector2(cw, ch), Mix(bg, fg, 0.05f)));
            Color line = Mix(bg, fg, 0.8f), coast = new Color(90, 150, 230);
            foreach (var sg in m_flat)
            {
                bool isCoast = sg.Level == m_flatCoastTag;
                float t = isCoast ? 1f : m_flatLevels <= 1 ? 1f : 0.45f + 0.55f * (sg.Level / (float)(m_flatLevels - 1));
                Segment(f, ox + sg.X0 * cw, oy + (1f - sg.Y0) * ch, ox + sg.X1 * cw, oy + (1f - sg.Y1) * ch,
                        isCoast ? coast : Mix(bg, line, t), isCoast ? 2f : 1.4f);
            }
        }

        void GlobeHeader(MySpriteDrawFrame f, Vector2 off, float w, Color fg, Color bg, string name, bool shaded)
        {
            f.Add(new MySprite(SpriteType.TEXTURE, Square, off + new Vector2(w * 0.5f, HeaderH * 0.5f), new Vector2(w, HeaderH), Mix(bg, fg, 0.10f)));
            var l = MySprite.CreateText(name + (shaded ? "  GLOBE" : "  CHART"), "Monospace", fg, 0.45f, TextAlignment.LEFT);
            l.Position = off + new Vector2(4, 2);
            f.Add(l);
            var r = MySprite.CreateText(MapTouch.Ready ? "drag to turn   - back" : "View=Auto to go back", "Monospace", Mix(bg, fg, 0.7f), 0.4f, TextAlignment.RIGHT);
            r.Position = off + new Vector2(w - 4, 3);
            f.Add(r);
        }

        void GlobePanel(MySpriteDrawFrame f, Vector2 off, float w, float h, float mapW, Color fg, Color bg, Globe g)
        {
            float pw = w - mapW;
            f.Add(new MySprite(SpriteType.TEXTURE, Square, off + new Vector2(mapW + pw * 0.5f, HeaderH + (h - HeaderH) * 0.5f), new Vector2(pw, h - HeaderH), Mix(bg, fg, 0.06f)));
            f.Add(new MySprite(SpriteType.TEXTURE, Square, off + new Vector2(mapW + 0.75f, HeaderH + (h - HeaderH) * 0.5f), new Vector2(1.5f, h - HeaderH), Mix(bg, fg, 0.3f)));
            var sb = new System.Text.StringBuilder(BodyInfo(m_globe).Replace("\nvisited", ""));
            if (g != null)
            {
                sb.Append('\n');
                if (g.SeaKind != 0)
                    sb.Append(g.SeaKind == 2 ? "methane" : g.SeaKind == 3 ? "lava" : "sea").Append(' ').Append((g.SeaFraction * 100).ToString("0")).Append("% of the surface\n")
                      .Append("highest +").Append(Km(g.MetresAbove(g.MaxH))).Append('\n')
                      .Append("deepest -").Append(Km(Math.Max(0, (g.SeaH - g.MinH) * g.MetresPerUnit))).Append('\n');
                else
                    sb.Append("no sea\nrelief ").Append(Km(g.MetresAbove(g.MaxH))).Append('\n');
            }
            int cols = Math.Max(8, (int)((pw - 8) / m_charW));
            var t = MySprite.CreateText(Wrap(sb.ToString(), cols), "Monospace", fg, 0.4f, TextAlignment.LEFT);
            t.Position = off + new Vector2(mapW + 5, HeaderH + 4);
            f.Add(t);
        }

        // ================================================================ ground

        bool DrawGround(Vector2 off, float w, float h, Color fg, Color bg)
        {
            PlanetTouch(off, h, GroundButtons, false);
            if (m_mapByTouch) return false;
            Vector3D at;
            if (!BlockPosition(out at) || m_planet == null) return false;
            try
            {
                if (m_ground.NeedsRebuild(m_planet.EntityId, at) && !m_ground.Build(m_planet, at)) return false;
            }
            catch (Exception) { return false; }
            if (!m_ground.Ready) return false;

            using (var f = m_surface.DrawFrame())
            {
                f.Add(new MySprite(SpriteType.TEXTURE, Square, off + new Vector2(w * 0.5f, h * 0.5f), new Vector2(w, h), bg));
                // Square, centred, below the header, room for the legend. v2's layout.
                float top = HeaderH + 4, bottom = 18f;
                float side = Math.Min(w, h - top - bottom) * 0.96f;
                float ox = off.X + (w - side) * 0.5f, oy = off.Y + top + (h - top - bottom - side) * 0.5f;
                Color line = Mix(bg, fg, 0.8f);
                var segs = m_ground.Segments;
                for (int i = 0; i < segs.Count; i++)
                {
                    var sg = segs[i];
                    // Higher bands brighter, so it reads as terrain rather than a puzzle (v2).
                    float t = m_ground.Levels <= 1 ? 1f : 0.55f + 0.45f * (sg.Level / (float)(m_ground.Levels - 1));
                    Segment(f, ox + sg.X0 * side, oy + (1f - sg.Y0) * side, ox + sg.X1 * side, oy + (1f - sg.Y1) * side, Mix(bg, line, t), 1.6f);
                }
                float cx, cy;
                m_ground.Locate(at, out cx, out cy);
                var me = new Vector2(ox + cx * side, oy + (1f - cy) * side);
                f.Add(new MySprite(SpriteType.TEXTURE, m_circle, me, new Vector2(8f, 8f), bg));
                f.Add(new MySprite(SpriteType.TEXTURE, m_circle, me, new Vector2(5f, 5f), fg));
                var n = MySprite.CreateText("N", "Monospace", Mix(bg, fg, 0.8f), 0.45f, TextAlignment.CENTER);
                n.Position = new Vector2(ox + side * 0.5f, oy + 1);
                f.Add(n);

                f.Add(new MySprite(SpriteType.TEXTURE, Square, off + new Vector2(w * 0.5f, HeaderH * 0.5f), new Vector2(w, HeaderH), Mix(bg, fg, 0.10f)));
                var l = MySprite.CreateText("GROUND  " + m_ground.Body, "Monospace", fg, 0.45f, TextAlignment.LEFT);
                l.Position = off + new Vector2(4, 2);
                f.Add(l);
                var r = MySprite.CreateText(m_altitude < 1e9 ? m_altitude.ToString("0") + " m above ground" : "", "Monospace", Mix(bg, fg, 0.7f), 0.4f, TextAlignment.RIGHT);
                r.Position = off + new Vector2(w - 4, 3);
                f.Add(r);
                var legend = MySprite.CreateText(m_ground.Legend(), "Monospace", fg, 0.4f, TextAlignment.CENTER);
                legend.Position = off + new Vector2(w * 0.5f, h - bottom + 2);
                f.Add(legend);
                if (MapTouch.Ready) Buttons(f, off, h, fg, bg, GroundButtons);
                DrawCursor(f, off, fg, bg);
            }
            return true;
        }

        // ================================================================ shared

        /// <summary>Touch for the planet views: buttons, and on the globe a drag that turns it.</summary>
        void PlanetTouch(Vector2 off, float h, string[] labels, bool globe)
        {
            var r = NextReading();
            if (!r.Available) { m_down = false; return; }
            Vector2 c = r.Cursor - off;
            if (r.JustPressed) { m_down = true; m_dragging = false; m_downAt = c; m_last = c; m_idle = 0; }
            if (m_down && r.Pressed)
            {
                if (!m_dragging && (c - m_downAt).Length() > TapSlop) m_dragging = true;
                if (m_dragging && globe)
                {
                    m_yaw -= (c.X - m_last.X) * 0.012;
                    m_tilt = Math.Max(-1.4, Math.Min(1.4, m_tilt + (c.Y - m_last.Y) * 0.012));
                    m_idle = 0;
                }
                m_last = c;
            }
            if (!(m_down && r.JustReleased)) return;
            m_down = false; m_idle = 0;
            if (m_dragging) return;
            int b = ButtonAt(c, h, labels);
            if (b < 0 || labels[b].Length == 0) return;
            if (globe)
            {
                if (b == 1) { m_globe = -1; m_globeTapped = false; }                 // back to the map
                else if (b == 2) m_yaw -= 0.35;
                else if (b == 3) m_yaw += 0.35;
                else if (b == 4) { m_globe = -1; m_view.FitGalaxy(); }
            }
            else
            {
                if (b == 0) m_ground.HalfWidth = Math.Max(MapGround.MinHalfWidth, m_ground.HalfWidth * 0.5);
                else if (b == 1) m_ground.HalfWidth = Math.Min(MapGround.MaxHalfWidth, m_ground.HalfWidth * 2.0);
                else if (b == 4) m_mapByTouch = true;
            }
        }

        void Segment(MySpriteDrawFrame f, float x0, float y0, float x1, float y1, Color c, float width)
        {
            float dx = x1 - x0, dy = y1 - y0;
            float len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 0.5f) return;
            f.Add(new MySprite(SpriteType.TEXTURE, Square, new Vector2((x0 + x1) * 0.5f, (y0 + y1) * 0.5f),
                               new Vector2(len + 1f, width), c, null, TextAlignment.CENTER, (float)Math.Atan2(dy, dx)));
        }
    }
}
