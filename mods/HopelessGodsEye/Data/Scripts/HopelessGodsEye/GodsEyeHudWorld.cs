// GodsEyeHudWorld - waypoints, the measure line, weapon rings, the search
// keyboard and the world readouts. PURE.
using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public partial class EyeHud
    {
        void WorldOverlays(EyeWorld w, EyeSettings s, Lens lens, OrbitCamera cam, ViewPlan plan)
        {
            if (s.Waypoints) WaypointMarks(w, lens, cam, plan);
            if (s.WeaponRings) WeaponRings(w, lens, cam, plan);
            MeasureLine(lens, cam);
        }

        void WaypointMarks(EyeWorld w, Lens lens, OrbitCamera cam, ViewPlan plan)
        {
            var self = Intel.SelfOf(plan.Candidates);
            V3 from = self != null ? self.Position : w.ScreenPosition;
            for (int i = 0; i < w.Waypoints.Count; i++)
            {
                var p = w.Waypoints[i];
                float sx, sy; double d;
                if (!cam.Project(p.Position, out sx, out sy, out d) || !EyeScene.InLens(lens, sx, sy, _lh)) continue;
                float r = _lh * 0.55f;
                Rgba c = p.Color.A == 0 ? new Rgba(120, 230, 235) : p.Color;
                Draw.Rect(_o, sx, sy, r * 1.4f, r * 1.4f, (float)(Math.PI / 4), c.WithAlpha(90));
                Draw.Rect(_o, sx, sy, r * 0.5f, r * 0.5f, (float)(Math.PI / 4), c);
                T(sx + r * 1.4f, sy - _lh * 0.5f, EyeSettings.Clip(EyeSettings.Ascii(p.Name).ToUpperInvariant(), 18), c, Align.Left);
                T(sx + r * 1.4f, sy + _lh * 0.5f, Metres((p.Position - from).Length()), Dim, Align.Left);
            }
        }

        /// <summary>Your own ship's weapon ranges as red rings round it.</summary>
        void WeaponRings(EyeWorld w, Lens lens, OrbitCamera cam, ViewPlan plan)
        {
            var self = Intel.SelfOf(plan.Candidates);
            if (self == null || w.WeaponRanges.Count == 0) return;
            V3 up = plan.Up, n = (plan.North - up * V3.Dot(plan.North, up)).Normalized(), e = V3.Cross(n, up).Normalized();
            Rgba c = new Rgba(255, 90, 70, 120);
            int drawn = 0;
            for (int k = 0; k < w.WeaponRanges.Count && drawn < 2; k++)
            {
                double r = w.WeaponRanges[k];
                if (k > 0 && Math.Abs(r - w.WeaponRanges[k - 1]) < 50) continue;
                drawn++;
                float lx = 0, ly = 0; bool have = false, label = false; float tx = 0, ty = 0;
                for (int i = 0; i <= 72; i++)
                {
                    double a = 2 * Math.PI * i / 72;
                    V3 p = self.Position + (e * Math.Cos(a) + n * Math.Sin(a)) * r;
                    float sx, sy; double d;
                    bool ok = cam.Project(p, out sx, out sy, out d) && EyeScene.InLens(lens, sx, sy, 0);
                    if (ok && have && (i % 2 == 0)) Draw.Line(_o, lx, ly, sx, sy, 1.6f, c);   // dashed
                    if (ok && !label) { tx = sx; ty = sy; label = true; }
                    lx = sx; ly = sy; have = ok;
                }
                if (label) T(tx + _cw * 0.5f, ty, "WEAPONS " + Metres(r), c.WithAlpha(220), Align.Left);
            }
        }

        void MeasureLine(Lens lens, OrbitCamera cam)
        {
            if (_ui == null || !_ui.Measuring || _ui.MeasureCount == 0) return;
            Rgba c = new Rgba(255, 220, 90);
            float ax, ay, bx, by; double da, db;
            bool a = cam.Project(_ui.MeasureA, out ax, out ay, out da);
            if (a) { Draw.Ring(_o, ax, ay, _lh * 0.5f, c); T(ax + _cw, ay - _lh, "A", c, Align.Left); }
            V3 end = _ui.MeasureCount >= 2 ? _ui.MeasureB : (_ui.HasCursorGround ? _ui.CursorGround : _ui.MeasureA);
            if (!cam.Project(end, out bx, out by, out db)) return;
            if (a) Draw.Line(_o, ax, ay, bx, by, 2f, c);
            if (_ui.MeasureCount >= 2) { Draw.Ring(_o, bx, by, _lh * 0.5f, c); T(bx + _cw, by - _lh, "B", c, Align.Left); }
            double m = (end - _ui.MeasureA).Length();
            T((ax + bx) / 2, (ay + by) / 2 - _lh * 1.4f, Metres(m) + (_ui.MeasureCount < 2 ? " ..." : ""), c, Align.Center);
        }

        /// <summary>The search keyboard over the view: letters, digits, space, back, clear, done.</summary>
        void Keyboard(Lens lens)
        {
            if (_ui == null || !_ui.SearchOpen) return;
            string rows0 = "1234567890", rows1 = "QWERTYUIOP", rows2 = "ASDFGHJKL-", rows3 = "ZXCVBNM ";
            string[] rows = { rows0, rows1, rows2, rows3 };
            float key = Math.Min(_lh * 2.6f, (lens.Full ? lens.X1 - lens.X0 : lens.R * 2) / 13f), gap = key * 0.12f;
            float w0 = 10 * key + 9 * gap, h0 = 5 * key + 6 * gap + _lh * 2;
            float x0 = lens.Cx - w0 / 2, y0 = (lens.Full ? lens.Y1 : lens.Cy + lens.R) - h0 - _pad * 2;
            Draw.Rect(_o, lens.Cx, y0 + h0 / 2, w0 + gap * 4, h0, 0, new Rgba(4, 10, 14, 235));
            T(x0, y0 + gap, "SEARCH: " + _ui.Search + "_", Ink, Align.Left);
            float y = y0 + _lh * 1.6f + gap;
            for (int r = 0; r < rows.Length; r++)
            {
                for (int i = 0; i < rows[r].Length; i++)
                {
                    char ch = rows[r][i];
                    float kx = x0 + i * (key + gap);
                    Button(kx, y, kx + key, y + key, ch == ' ' ? "SPC" : ch.ToString(), UiAction.Key, ch, 0, false);
                }
                y += key + gap;
            }
            float bw = (w0 - 2 * gap) / 3;
            Button(x0, y, x0 + bw, y + key, "BACK", UiAction.Key, 8, 0, false);
            Button(x0 + bw + gap, y, x0 + 2 * bw + gap, y + key, "CLEAR", UiAction.Key, 27, 0, false);
            Button(x0 + 2 * (bw + gap), y, x0 + w0, y + key, "DONE", UiAction.Key, 13, 0, false);
        }
    }
}
