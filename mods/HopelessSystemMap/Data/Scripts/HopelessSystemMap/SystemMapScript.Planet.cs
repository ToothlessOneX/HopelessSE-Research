// THE SYSTEM MAP: A PLANET'S WHOLE SURFACE, AND THE GROUND UNDER YOU.
//
// Two views that replace the map rather than overlay it -- v2's rule: "they are two different charts at two
// scales, and drawn together neither is readable". Both come from ProcSys v3's map (MapScript.Planet.cs),
// minus the shaded globe: a picture needs a generated texture, and generated textures are plugin-only.
//
// THE CHART. Tap a body three times (select, frame, chart), or View=Chart:<name>: the whole planet as a
// flat contour chart, longitude across and latitude up, from its own heights (Charts.cs), with the
// coastline in blue where the Water Mod has a sea. "-" or the all-button goes back to the map.
//
// THE GROUND. v2's contour chart of the ground around the screen (MapGround.cs): View=Ground always, and
// View=Auto whenever the screen is within MapGround.GroundAltitude of a planet's surface. "+"/"-" change its
// width; the all-button shows the map until the screen is left alone for ten seconds.
using System;
using System.Collections.Generic;
using VRage.Game.GUI.TextPanel;
using VRageMath;
using HopelessSystemMap.Core;

namespace HopelessSystemMap
{
    public partial class SystemMapScript
    {
        static readonly string[] ChartButtons = { "", "-", "", "", SystemScene.AllButton };
        static readonly string[] GroundButtons = { "+", "-", "", "", SystemScene.AllButton };

        int m_chart = -1; long m_chartId;          // body being charted; -1 none
        bool m_chartTapped;
        Globe m_flatFor; List<Relief.Segment> m_flat; int m_flatLevels; int m_flatCoastTag = -1;

        readonly MapGround m_ground = new MapGround();
        bool m_mapByTouch, m_landed; double m_altitude = double.MaxValue;
        Sandbox.Game.Entities.MyPlanet m_planet;

        void EnterChart(int body) { m_chart = body; m_chartId = SystemMapHost.Model.Bodies[body].S.Id; m_chartTapped = true; m_idle = 0; }

        /// <summary>The model was rebuilt: re-find the charted body by entity id.</summary>
        void ResetPlanetViews()
        {
            int was = m_chart; m_chart = -1;
            if (was >= 0 && m_chartId != 0)
                for (int i = 0; i < SystemMapHost.Model.Bodies.Count; i++) if (SystemMapHost.Model.Bodies[i].S.Id == m_chartId) m_chart = i;
            m_flatFor = null; m_bodyFramed = -1;
        }

        /// <summary>True when a planet view drew the frame; false leaves it to the map.</summary>
        bool DrawPlanetViews(Vector2 off, float w, float h, Color fg, Color bg)
        {
            bool idle = m_idle >= IdleRuns;
            if (idle)
            {
                m_mapByTouch = false;
                int pinned = m_opt.View == ViewMode.Chart ? PinnedBody() : -1;
                if (pinned >= 0) { if (m_chart != pinned) { EnterChart(pinned); m_chartTapped = false; m_idle = IdleRuns; } }
                else if (m_chart >= 0 && !m_chartTapped) m_chart = -1;          // the pin was removed
            }
            if (m_chart >= 0 && m_chart < SystemMapHost.Model.Bodies.Count)
            {
                if (!idle && !m_fast) m_idle++;
                DrawChart(off, w, h, fg, bg);
                return true;
            }
            m_chart = -1;
            if (m_runs % 3 == 0) Sense();
            bool ground = !m_mapByTouch && m_planet != null && (m_opt.View == ViewMode.Ground || (m_opt.View == ViewMode.Auto && m_landed));
            if (!ground) return false;
            if (!idle && !m_fast) m_idle++;
            return DrawGround(off, w, h, fg, bg);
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

        // ================================================================ chart

        void DrawChart(Vector2 off, float w, float h, Color fg, Color bg)
        {
            float mapW = w * (1f - PanelFrac);
            PlanetTouch(off, h, ChartButtons, true);
            if (m_chart < 0) return;                                        // "-" this run: the map draws next run
            var g = Charts.For(m_chart);
            var B = SystemMapHost.Model.Bodies[m_chart];
            using (var f = m_surface.DrawFrame())
            {
                f.Add(new MySprite(SpriteType.TEXTURE, Square, off + new Vector2(w * 0.5f, h * 0.5f), new Vector2(w, h), bg));
                if (g == null)
                {
                    Vector2 centre = off + new Vector2(mapW * 0.5f, HeaderH + (h - HeaderH) * 0.5f);
                    string why = Charts.Failed(m_chart) ? "could not chart " + B.Label
                               : "charting " + B.Label + " ... " + (Charts.Progress(m_chart) * 100).ToString("0") + "%";
                    var t = MySprite.CreateText(why, "Monospace", fg, 0.5f, TextAlignment.CENTER);
                    t.Position = centre - new Vector2(0, 8);
                    f.Add(t);
                }
                else FlatChart(f, g, off, mapW, h, fg, bg);
                Header(f, off, w, fg, bg, B.Label + "  CHART", MapTouch.Ready ? "- back" : "View=Auto to go back");
                ChartPanel(f, off, w, h, mapW, fg, bg, g);
                if (MapTouch.Ready) Buttons(f, off, h, fg, bg, ChartButtons);
                DrawCursor(f, off, fg, bg);
            }
        }

        /// <summary>The whole planet as a flat chart, coastline bold. Nothing generated.</summary>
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
                Segment(f, ox + sg.X0 * cw, oy + (1f - sg.Y0) * ch, ox + sg.X1 * cw, oy + (1f - sg.Y1) * ch, isCoast ? coast : Mix(bg, line, t), isCoast ? 2f : 1.4f);
            }
            var n = MySprite.CreateText("N", "Monospace", Mix(bg, fg, 0.7f), 0.4f, TextAlignment.CENTER);
            n.Position = new Vector2(ox + cw * 0.5f, oy - 13f);
            if (oy - 13f > off.Y + HeaderH - 2) f.Add(n);
        }

        void Header(MySpriteDrawFrame f, Vector2 off, float w, Color fg, Color bg, string left, string right)
        {
            f.Add(new MySprite(SpriteType.TEXTURE, Square, off + new Vector2(w * 0.5f, HeaderH * 0.5f), new Vector2(w, HeaderH), Mix(bg, fg, 0.10f)));
            var l = MySprite.CreateText(left, "Monospace", fg, 0.45f, TextAlignment.LEFT);
            l.Position = off + new Vector2(4, 2); f.Add(l);
            var r = MySprite.CreateText(right, "Monospace", Mix(bg, fg, 0.7f), 0.4f, TextAlignment.RIGHT);
            r.Position = off + new Vector2(w - 4, 3); f.Add(r);
        }

        void ChartPanel(MySpriteDrawFrame f, Vector2 off, float w, float h, float mapW, Color fg, Color bg, Globe g)
        {
            float pw = w - mapW;
            f.Add(new MySprite(SpriteType.TEXTURE, Square, off + new Vector2(mapW + pw * 0.5f, HeaderH + (h - HeaderH) * 0.5f), new Vector2(pw, h - HeaderH), Mix(bg, fg, 0.06f)));
            f.Add(new MySprite(SpriteType.TEXTURE, Square, off + new Vector2(mapW + 0.75f, HeaderH + (h - HeaderH) * 0.5f), new Vector2(1.5f, h - HeaderH), Mix(bg, fg, 0.3f)));
            string info = BodyInfo(m_chart);
            int cut = info.LastIndexOf("\ntap again", StringComparison.Ordinal);
            var sb = new System.Text.StringBuilder(cut > 0 ? info.Substring(0, cut) : info);
            if (g != null)
            {
                sb.Append("\n\n");
                if (g.SeaKind != 0)
                    sb.Append("sea ").Append((g.SeaFraction * 100).ToString("0")).Append("% of the surface\n")
                      .Append("highest +").Append(Km(g.MetresAbove(g.MaxH))).Append('\n')
                      .Append("deepest -").Append(Km(Math.Max(0, (g.SeaH - g.MinH) * g.MetresPerUnit))).Append('\n');
                else sb.Append(WaterLink.Ready ? "no sea\n" : "").Append("relief ").Append(Km(g.MetresAbove(g.MaxH))).Append('\n');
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
            try { if (m_ground.NeedsRebuild(m_planet.EntityId, at) && !m_ground.Build(m_planet, at)) return false; }
            catch (Exception) { return false; }
            if (!m_ground.Ready) return false;

            using (var f = m_surface.DrawFrame())
            {
                f.Add(new MySprite(SpriteType.TEXTURE, Square, off + new Vector2(w * 0.5f, h * 0.5f), new Vector2(w, h), bg));
                float top = HeaderH + 4, bottom = 18f;
                float side = Math.Min(w, h - top - bottom) * 0.96f;
                float ox = off.X + (w - side) * 0.5f, oy = off.Y + top + (h - top - bottom - side) * 0.5f;
                Color line = Mix(bg, fg, 0.8f);
                var segs = m_ground.Segments;
                for (int i = 0; i < segs.Count; i++)
                {
                    var sg = segs[i];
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
                Header(f, off, w, fg, bg, "GROUND  " + m_ground.Body, m_altitude < 1e9 ? m_altitude.ToString("0") + " m above ground" : "");
                var legend = MySprite.CreateText(m_ground.Legend(), "Monospace", fg, 0.4f, TextAlignment.CENTER);
                legend.Position = off + new Vector2(w * 0.5f, h - bottom + 2);
                f.Add(legend);
                if (MapTouch.Ready) Buttons(f, off, h, fg, bg, GroundButtons);
                DrawCursor(f, off, fg, bg);
            }
            return true;
        }

        // ================================================================ shared

        void PlanetTouch(Vector2 off, float h, string[] labels, bool chart)
        {
            var r = NextReading();
            if (!r.Available) { m_down = false; return; }
            Vector2 c = r.Cursor - off;
            if (r.JustPressed) { m_down = true; m_dragging = false; m_downAt = c; m_last = c; m_idle = 0; }
            if (m_down && r.Pressed) { if (!m_dragging && (c - m_downAt).Length() > TapSlop) m_dragging = true; m_last = c; }
            if (!(m_down && r.JustReleased)) return;
            m_down = false; m_idle = 0;
            if (m_dragging) return;
            int b = ButtonAt(c, h, labels);
            if (b < 0 || labels[b].Length == 0) return;
            if (chart)
            {
                if (b == 1) { m_chart = -1; m_chartTapped = false; }
                else if (b == 4) { m_chart = -1; m_chartTapped = false; m_view.FitAll(); m_sel = -1; m_selId = 0; m_bodyFramed = -1; }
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
