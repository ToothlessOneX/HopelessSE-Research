// GodsEyeHudHolo - the hologram (Role=holo) and the ore survey marks. PURE.
//
// The hologram is drawn, not rendered: the target's real block cells (the
// same shape the drawn view uses), turned slowly, lit cyan by depth, damaged
// cells red. Black is the background, so on a transparent LCD only the
// hologram shows.

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public partial class EyeHud
    {
        public const double HoloTurnDegPerSec = 15, HoloTilt = 25;
        public const int HoloBudget = 2000;
        public int LastHoloCells, LastOreMarks;

        public void Holo(List<EyeSprite> o, EyeWorld w, EyeSettings s, Viewport vp, ViewPlan plan, UiState ui)
        {
            _o = o; _vp = vp; _ui = ui;
            _tags = s.FactionTags;
            float lineH = vp.LineH > 1 ? vp.LineH : 30f;
            float px = Math.Max(9f, Math.Min(vp.W, vp.H) / 40f);
            _small = px / lineH; _cw = (vp.CharW > 0 ? vp.CharW : lineH * 0.6f) * _small; _lh = lineH * _small; _pad = px * 0.8f;
            LastHoloCells = 0;
            var holo = new Rgba(90, 230, 255);
            float cx = vp.X + vp.W / 2, cy = vp.Y + vp.H * 0.44f;
            // The emitter: two glowing bars under the model.
            float ew = Math.Min(vp.W, vp.H) * 0.5f;
            Draw.Rect(o, cx, vp.Y + vp.H * 0.80f, ew, 3, 0, holo.WithAlpha(150));
            Draw.Rect(o, cx, vp.Y + vp.H * 0.80f + 6, ew * 0.7f, 2, 0, holo.WithAlpha(90));
            var t = plan.Target;
            if (t == null || t.Shape == null || t.Shape.Cells.Count == 0)
            {
                T(cx, cy - _lh / 2, t == null ? "NO TARGET" : "NO BLOCK DATA FOR " + Named(t, 18), holo, Align.Center);
                HoloSystemButton(vp);
                return;
            }
            var shape = t.Shape;
            // Model extent, in grid units, for the camera distance.
            double ext = 1;
            foreach (var c in shape.Cells) ext = Math.Max(ext, Math.Max(Math.Abs((double)c.X), Math.Max(Math.Abs((double)c.Y), Math.Abs((double)c.Z))));
            double size = (ext + 1) * shape.CellM;
            // Camera in the grid's own frame: the hologram turns, not the ship.
            V3 up = new V3(0, 1, 0), north = new V3(0, 0, -1);
            double yaw = w.SessionSeconds * HoloTurnDegPerSec * Math.PI / 180 + (ui != null ? ui.YawOffsetRad : 0);
            float halfH = Math.Min(vp.W, vp.H) * 0.5f;
            var cam = OrbitCamera.Make(new V3(0, 0, 0), up, north, yaw, HoloTilt, size * 4.0, 40, cx, cy, halfH);
            var cells = new List<KeyValuePair<double, int>>();
            int step = shape.Cells.Count > HoloBudget ? (shape.Cells.Count + HoloBudget - 1) / HoloBudget : 1;
            var proj = new float[shape.Cells.Count * 2];
            var depth = new double[shape.Cells.Count];
            double dMin = double.MaxValue, dMax = double.MinValue;
            for (int k = 0; k < shape.Cells.Count; k += step)
            {
                var sc = shape.Cells[k];
                // Grid-local: X right, Y up, Z backward.
                V3 p = new V3(sc.X * shape.CellM, sc.Y * shape.CellM, sc.Z * shape.CellM);
                float sx, sy; double d;
                if (!cam.Project(p, out sx, out sy, out d)) continue;
                proj[k * 2] = sx; proj[k * 2 + 1] = sy; depth[k] = d;
                dMin = Math.Min(dMin, d); dMax = Math.Max(dMax, d);
                cells.Add(new KeyValuePair<double, int>(d, k));
            }
            cells.Sort((a, b) => b.Key.CompareTo(a.Key));
            double span = Math.Max(1e-6, dMax - dMin);
            foreach (var kv in cells)
            {
                int k = kv.Value;
                var sc = shape.Cells[k];
                double near = 1 - (depth[k] - dMin) / span;          // 1 nearest .. 0 farthest
                float sz = (float)(cam.F * shape.CellM / depth[k]) * 1.02f;
                Rgba c;
                if (s.Damage && sc.Damage >= 16) c = new Rgba(255, 70, 50, 140 + sc.Damage / 3);
                else
                {
                    double k2 = 0.35 + 0.65 * near;
                    c = new Rgba((int)(holo.R * k2), (int)(holo.G * k2), (int)(holo.B * k2), 110 + (int)(100 * near));
                    if (sc.Kind == CellKind.Thrust) c = new Rgba((int)(255 * k2), (int)(170 * k2), (int)(60 * k2), c.A);
                }
                Draw.Rect(o, proj[k * 2], proj[k * 2 + 1], sz, sz, 0, c);
                LastHoloCells++;
            }
            // Scan line sweeping up the model.
            float sweep = (float)((w.SessionSeconds * 0.4) % 1.0);
            float yTop = cy - halfH * 0.75f, yBot = cy + halfH * 0.75f;
            Draw.Rect(o, cx, yBot - (yBot - yTop) * sweep, vp.W * 0.6f, 2, 0, holo.WithAlpha(90));
            // Caption.
            Rgba rc = RelColor(t.Rel);
            T(cx, vp.Y + vp.H * 0.90f - _lh * 1.3f, Named(t, 28), rc, Align.Center);
            T(cx, vp.Y + vp.H * 0.90f, Kind(t) + " / " + RelName(t), holo.WithAlpha(200), Align.Center);
            if (t.Detail != null)
                T(cx, vp.Y + vp.H * 0.90f + _lh * 1.2f, t.Detail.Blocks + " BLOCKS" + (t.Detail.Damaged > 0 ? ", " + t.Detail.Damaged + " DAMAGED" : ""), t.Detail.Damaged > 0 ? Warn : holo.WithAlpha(200), Align.Center);
            if (ui != null)
            {
                // Touch the hologram to step to the next contact.
                ui.AddRegion(vp.X, vp.Y, vp.X + vp.W, vp.Y + vp.H * 0.85f, UiAction.Next, 0, 0);
                HoloSystemButton(vp);
                if (ui.Hover) Cursor(new Lens());
            }
        }

        /// <summary>Bottom left of the ship hologram: switch to the system hologram.</summary>
        void HoloSystemButton(Viewport vp)
        {
            if (_ui == null) return;
            float bw = _cw * 9, bh = _lh * 1.6f;
            Button(vp.X + _pad, vp.Y + vp.H - bh - _pad, vp.X + _pad + bw, vp.Y + vp.H - _pad, "SYSTEM", UiAction.HoloView, 1, 0, false);
        }

        // ---- survey -------------------------------------------------------

        public OreSurvey Survey;

        void SurveyMarks(Lens lens, OrbitCamera cam)
        {
            LastOreMarks = 0;
            if (Survey == null || _ui == null || !_ui.Surveying) return;
            for (int i = 0; i < Survey.Found.Count && LastOreMarks < 900; i++)
            {
                var m = Survey.Found[i];
                float sx, sy; double d;
                if (!cam.Project(m.At, out sx, out sy, out d) || !EyeScene.InLens(lens, sx, sy, 0)) continue;
                Draw.Rect(_o, sx, sy, _lh * 0.45f, _lh * 0.45f, (float)(Math.PI / 4), OreSurvey.ColorOf(m.Ore).WithAlpha(220));
                LastOreMarks++;
            }
        }

        /// <summary>Legend: each ore found and how many 20 m cells hold it.</summary>
        void SurveyLegend(Lens lens)
        {
            if (Survey == null || _ui == null || !_ui.Surveying) return;
            var l = Survey.Legend();
            float x0 = (lens.Full ? lens.X0 : lens.Cx - lens.R) + _pad * 2;
            float rows = Math.Max(1, Math.Min(10, l.Count));
            float h = _lh * 1.7f + rows * _lh * 1.25f + _pad;
            float y1 = (lens.Full ? lens.Y1 : lens.Cy + lens.R) - _pad * 2 - (_ui.Replay ? _lh * 4 : 0);
            float w = _cw * 22;
            Panel(x0, y1 - h, x0 + w, y1, "SURVEY " + Survey.Probes + " PROBES");
            float y = y1 - h + _lh * 1.7f;
            if (l.Count == 0) { T(x0 + _pad, y, "NO ORE FOUND YET", Dim, Align.Left); return; }
            for (int i = 0; i < l.Count && i < 10; i++)
            {
                Rgba c = OreSurvey.ColorOf(l[i].Key);
                Draw.Rect(_o, x0 + _pad + _lh * 0.3f, y + _lh * 0.5f, _lh * 0.45f, _lh * 0.45f, (float)(Math.PI / 4), c);
                T(x0 + _pad + _lh, y, EyeSettings.Clip(EyeSettings.Ascii(l[i].Key).ToUpperInvariant(), 12), c, Align.Left);
                T(x0 + w - _pad, y, l[i].Value.ToString(), Dim, Align.Right);
                y += _lh * 1.25f;
            }
        }
    }
}
