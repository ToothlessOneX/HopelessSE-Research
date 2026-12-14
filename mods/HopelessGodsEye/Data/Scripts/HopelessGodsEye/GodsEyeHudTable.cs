// GodsEyeHudTable - the Console block's table top under the sand table (Role=table). PURE.
//
// The hologram above the table cannot carry text, so the table top is the
// legend: the same square of the world seen from straight above, in the same
// frame as the hologram (north along the table's forward edge), with every
// contact's name and distance, a scale bar, the area size, and the
// hologram's state. Black is the background: under the hologram only the
// lines and names show. Buttons: zoom (the area follows the camera distance),
// previous / auto / next target.

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public partial class EyeHud
    {
        public int LastTableMarks;

        public void Table(List<EyeSprite> o, EyeWorld w, EyeSettings s, Viewport vp, ViewPlan plan, UiState ui)
        {
            _o = o; _vp = vp; _ui = ui;
            _tags = s.FactionTags;
            float lineH = vp.LineH > 1 ? vp.LineH : 30f;
            float px = Math.Max(9f, Math.Min(vp.W, vp.H) / 48f);
            _small = px / lineH; _cw = (vp.CharW > 0 ? vp.CharW : lineH * 0.6f) * _small; _lh = lineH * _small; _pad = px * 0.8f;
            LastTableMarks = 0;
            var holo = new Rgba(90, 230, 255);
            var st = w.Sand;
            double side = st.SideM > 0 ? st.SideM : SandTable.SideFor(plan, s);

            // The map square, centred, with room for a title line above and buttons below.
            // Two title lines and the N above the map; the scale bar row and the button row below it.
            float top = vp.Y + _pad + _lh * 3.6f, bottom = vp.Y + vp.H - _pad - _lh * 1.7f - _lh * 2.2f;
            float size = Math.Min(vp.W - _pad * 2, bottom - top);
            float cx = vp.X + vp.W / 2, cy = (top + bottom) / 2;
            float half = size / 2;
            float mpp = (float)(side / size);     // metres per pixel

            // Frame and a 4 x 4 grid.
            for (int k = 0; k <= 4; k++)
            {
                float t = -half + k * size / 4;
                var gc = k == 0 || k == 4 ? holo.WithAlpha(150) : holo.WithAlpha(45);
                Draw.Rect(o, cx + t, cy, 1.5f, size, 0, gc);
                Draw.Rect(o, cx, cy + t, size, 1.5f, 0, gc);
            }
            // North tick at the forward edge.
            T(cx, cy - half - _lh * 1.1f, "N", holo, Align.Center);

            V3 e, n, up;
            SandTable.Frame(plan, st.Heading, out e, out n, out up);

            // Contacts: a dot, the name and the distance from the target.
            var t0 = plan.Target;
            foreach (var c in w.Contacts)
            {
                if (c.Kind == ContactKind.Planet) continue;
                V3 d = c.Position - plan.Focus;
                double x = V3.Dot(d, e), y = V3.Dot(d, n);
                if (Math.Abs(x) > side / 2 || Math.Abs(y) > side / 2) continue;
                float sx = cx + (float)(x / mpp), sy = cy - (float)(y / mpp);
                bool isT = t0 != null && c.Id == t0.Id;
                Rgba col = isT ? new Rgba(255, 255, 255) : RelColor(c.Rel);
                float r = isT ? _lh * 0.45f : _lh * 0.3f;
                if (c.Kind == ContactKind.Asteroid) { Draw.Ring(o, sx, sy, Math.Max(r, (float)(c.Radius / mpp)), new Rgba(140, 132, 120, 160)); continue; }
                Draw.Rect(o, sx, sy, r, r, (float)(Math.PI / 4), col);
                if (isT) Draw.Ring(o, sx, sy, r * 2.2f, col.WithAlpha(180));
                string label = Named(c, 14);
                if (!isT && t0 != null) label += " " + Metres((c.Position - t0.Position).Length());
                T(sx + r * 1.4f, sy - _lh * 0.55f, label, col, Align.Left);
                if (ui != null) ui.AddRegion(sx - r * 2, sy - r * 2, sx + r * 2, sy + r * 2, UiAction.Pick, 0, c.Id);
                LastTableMarks++;
            }

            // Scale bar: a round length near a quarter of the side.
            double bar = NiceLength(side / 4);
            float barPx = (float)(bar / mpp);
            float bx = cx - half, by = cy + half + _lh * 0.9f;
            Draw.Rect(o, bx + barPx / 2, by, barPx, 2, 0, holo);
            Draw.Rect(o, bx, by, 2, _lh * 0.5f, 0, holo);
            Draw.Rect(o, bx + barPx, by, 2, _lh * 0.5f, 0, holo);
            T(bx + barPx + _cw, by - _lh * 0.5f, Metres(bar), holo, Align.Left);

            // Title line: what the table shows, and the hologram's state.
            string title = "SAND TABLE  " + Metres(side) + "  RELIEF x" + (st.Relief > 0 ? st.Relief : s.HoloRelief).ToString("0.#");
            T(vp.X + _pad, vp.Y + _pad, title, holo, Align.Left);
            string state;
            if (!s.Holo) state = "HOLOGRAM OFF (HOLO=OFF)";
            else if (!st.OnProjector) state = "NOT A HOLO TABLE";
            else if (!string.IsNullOrEmpty(st.Note)) state = st.Note.ToUpperInvariant();
            else if (st.Projecting) state = st.Blocks + " BLOCKS, " + st.N + " CELLS, " + (st.SentAgoSec >= 0 ? st.SentAgoSec.ToString("0") + " S AGO" : "");
            else state = "WAITING";
            T(vp.X + vp.W - _pad, vp.Y + _pad, state, st.Projecting ? Dim : Warn, Align.Right);
            if (t0 != null) T(vp.X + _pad, vp.Y + _pad + _lh * 1.1f, "TARGET " + Named(t0, 22) + " / " + RelName(t0), RelColor(t0.Rel), Align.Left);

            // Buttons along the bottom edge.
            if (ui != null)
            {
                string[] labels = { "ZOOM -", "ZOOM +", "< PREV", ui.AutoCycle ? "AUTO" : "HOLD", "NEXT >" };
                UiAction[] acts = { UiAction.ZoomOut, UiAction.ZoomIn, UiAction.Prev, UiAction.Auto, UiAction.Next };
                float bw = Math.Min(_cw * 10, (vp.W - _pad * 6) / 5), bh = _lh * 1.7f, gap = _pad;
                float total = bw * 5 + gap * 4, x0 = cx - total / 2, y0 = vp.Y + vp.H - bh - _pad;
                for (int k = 0; k < 5; k++)
                    Button(x0 + k * (bw + gap), y0, x0 + k * (bw + gap) + bw, y0 + bh, labels[k], acts[k], 0, 0, k == 3 && ui.AutoCycle);
                if (ui.Hover) Cursor(new Lens());
            }
        }

        /// <summary>1, 2 or 5 times a power of ten, not above v.</summary>
        public static double NiceLength(double v)
        {
            if (!(v > 0)) return 1;
            double p = Math.Pow(10, Math.Floor(Math.Log10(v)));
            double f = v / p;
            return (f >= 5 ? 5 : f >= 2 ? 2 : 1) * p;
        }
    }
}
