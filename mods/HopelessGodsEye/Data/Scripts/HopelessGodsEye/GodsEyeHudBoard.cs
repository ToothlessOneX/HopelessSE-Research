// GodsEyeHudBoard - the INTEL role: a contact board, no picture. PURE.
//
//   +------------------------------------------------------------------+
//   | GOD'S EYE     INTEL BOARD // FEED 1234 // SHOW ALL        clock   |
//   +---------------------------------------------+--------------------+
//   | CONTACTS  name  rel  kind  dist  closing     | SUMMARY            |
//   |           cpa  in  threat   (touch a row)    |  counts, nearest   |
//   |                                              |  hostile, soonest  |
//   |                                              |  collision         |
//   |                                              +--------------------+
//   |                                              | EVENTS             |
//   +---------------------------------------------+--------------------+
//
// A row touched here locks that contact; with Link= the screens beside it
// follow the lock.

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public partial class EyeHud
    {
        public void Board(List<EyeSprite> o, EyeWorld w, EyeSettings s, Viewport vp, ViewPlan plan, UiState ui)
        {
            _o = o; _vp = vp; _ui = ui;
            _tags = s.FactionTags;
            Translucent = false;
            float lineH = vp.LineH > 1 ? vp.LineH : 30f;
            float px = Math.Max(9f, vp.H / (vp.H >= 900 ? 46f : 34f));   // read from across a room
            _small = px / lineH; _big = px * 2f / lineH;
            _cw = (vp.CharW > 0 ? vp.CharW : lineH * 0.6f) * _small;
            _lh = lineH * _small;
            _pad = px * 0.8f;

            float x0 = vp.X, x1 = vp.X + vp.W, y0 = vp.Y, y1 = vp.Y + vp.H;
            float topH = _lh * 2.6f;
            Draw.Rect(o, vp.X + vp.W / 2, y0 + topH / 2, vp.W, topH, 0, PanelSolid);
            Draw.Rect(o, vp.X + vp.W / 2, y0 + topH, vp.W, 2, 0, Border);
            Logo(x0 + _pad * 1.5f, y0 + (topH - _lh * 1.7f) / 2);
            T(vp.X + vp.W / 2, y0 + (topH - _lh) / 2, "INTEL BOARD // FEED " + FeedNo(w) + " // SHOW " + EyeSettings.ShowName(s.Show).ToUpperInvariant(), Ink, Align.Center);
            string clock = w.Utc.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "Z";
            T(x1 - _pad * 1.5f, y0 + (topH - _lh) / 2, clock, Rec, Align.Right);

            float top = y0 + topH + _pad, bottom = y1 - _pad - _lh * 1.4f;
            bool wide = vp.W >= vp.H * 1.2f;
            float split = wide ? x0 + vp.W * 0.62f : x1 - _pad;
            BoardTable(w, plan, x0 + _pad, top, split - (wide ? _pad / 2 : 0), wide ? bottom : top + (bottom - top) * 0.62f);
            if (wide)
            {
                float mid = top + (bottom - top) * 0.45f;
                BoardSummary(w, plan, split + _pad / 2, top, x1 - _pad, mid);
                EventsPanel(w, split + _pad / 2, mid + _pad, x1 - _pad, bottom);
            }
            else
            {
                float t2 = top + (bottom - top) * 0.62f + _pad;
                float mid = (t2 + bottom) / 2;
                BoardSummary(w, plan, x0 + _pad, t2, x1 - _pad, mid);
                EventsPanel(w, x0 + _pad, mid + _pad, x1 - _pad, bottom);
            }
            if (!string.IsNullOrEmpty(_ui.LastEvent)) T(x0 + _pad * 1.5f, y1 - _lh * 1.3f, "TOUCH: " + _ui.LastEvent.ToUpperInvariant(), Faint, Align.Left);
            if (s.Problems.Count > 0) T(x1 - _pad * 1.5f, y1 - _lh * 1.3f, "CUSTOM DATA: " + s.Problems[0], Rec, Align.Right);
            ClickFeedback();
            if (_ui.Hover) Cursor(new Lens());
        }

        /// <summary>One row per contact, columns sized to the panel; touch a row to lock it.</summary>
        void BoardTable(EyeWorld w, ViewPlan plan, float x0, float y0, float x1, float y1)
        {
            var list = plan.Candidates;
            int total = list != null ? list.Count : 0;
            Panel(x0, y0, x1, y1, "CONTACTS");
            T(x1 - _pad, y0 + _pad * 0.6f, total + (w.Capped ? "+" : "") + " IN " + Metres(plan.CycleRangeM), Dim, Align.Right);
            // Columns, from the right: threat, in, cpa, closing, dist, kind, rel; the name takes the rest.
            string[] head = { "REL", "KIND", "DIST", "CLOSING", "CPA", "IN", "THREAT" };
            int[] width = { 5, 5, 9, 9, 9, 6, 7 };
            float[] at = new float[head.Length];
            float x = x1 - _pad;
            for (int i = head.Length - 1; i >= 0; i--) { at[i] = x; x -= width[i] * _cw; }
            float nameX = x0 + _pad + _cw * 1.4f;
            int nameCols = Math.Max(4, (int)((x - nameX) / _cw) - 1);
            float hy = y0 + _lh * 1.7f;
            T(nameX, hy, "NAME", Faint, Align.Left);
            for (int i = 0; i < head.Length; i++) T(at[i], hy, head[i], Faint, Align.Right);
            float rowH = _lh * 1.45f, yy = hy + _lh * 1.4f;
            int fit = Math.Max(1, (int)((y1 - _pad - yy) / rowH));
            int shown = Math.Min(total, fit);
            for (int r = 0; r < shown; r++)
            {
                var c = list[r];
                bool cur = plan.Target != null && c.Id == plan.Target.Id;
                bool hover = _ui.IsHovering(UiAction.Pick, 0, c.Id);
                bool hit = Intel.Collision(c, SelfRadius(plan));
                if (cur || hover || hit)
                    Draw.Rect(_o, (x0 + x1) / 2, yy + rowH / 2, x1 - x0 - 4, rowH * 0.95f, 0,
                              hit ? new Rgba(60, 8, 6, 235) : cur ? new Rgba(22, 58, 66, 235) : new Rgba(14, 36, 42, 235));
                Rgba col = RelColor(c.Rel);
                float ty = yy + (rowH - _lh) / 2;
                Draw.Rect(_o, x0 + _pad + _cw * 0.4f, yy + rowH / 2, _cw * 0.5f, rowH * 0.6f, 0, col);
                if (_tags && c.FactionColor.A > 0) Draw.Rect(_o, x0 + _pad + _cw * 0.95f, yy + rowH / 2, _cw * 0.3f, rowH * 0.6f, 0, c.FactionColor);
                T(nameX, ty, Named(c, nameCols), col, Align.Left);
                bool self = c.Rel == Relation.Self;
                string[] v =
                {
                    RelShort(c.Rel),
                    c.Kind == ContactKind.Station ? "STN" : c.Kind == ContactKind.Character ? "ENG" : (c.LargeGrid ? "LG" : "SG"),
                    self ? "HERE" : Metres(c.Distance),
                    self || !c.Approach.Valid ? "--" : (c.Approach.Closing >= 0 ? "+" : "-") + Math.Abs(c.Approach.Closing).ToString("0"),
                    self || !c.Approach.Valid || c.Approach.Tcpa <= 0 ? "--" : Metres(c.Approach.Dcpa),
                    self || !c.Approach.Valid || c.Approach.Tcpa <= 0 ? "--" : (c.Approach.Tcpa < 600 ? c.Approach.Tcpa.ToString("0") + "S" : (c.Approach.Tcpa / 60).ToString("0") + "M"),
                    c.Rel == Relation.Hostile ? c.Threat.ToString("0.0") : "--",
                };
                for (int i = 0; i < v.Length; i++) T(at[i], ty, v[i], i == 3 && c.Approach.Closing > 0 && !self ? Warn : Dim, Align.Right);
                _ui.AddRegion(x0, yy, x1, yy + rowH, UiAction.Pick, 0, c.Id);
                yy += rowH;
            }
            if (total == 0) T(nameX, yy, "NO CONTACTS IN RANGE", Dim, Align.Left);
        }

        static double SelfRadius(ViewPlan plan)
        {
            var self = plan.Candidates != null ? Intel.SelfOf(plan.Candidates) : null;
            return self != null ? self.Radius : 0;
        }

        static string RelShort(Relation r)
        {
            switch (r)
            {
                case Relation.Self: return "SELF";
                case Relation.Own: return "OWN";
                case Relation.Friend: return "FRND";
                case Relation.Hostile: return "HOST";
                case Relation.Neutral: return "NEUT";
            }
            return "--";
        }

        /// <summary>Counts by relation, the nearest hostile and the soonest collision.</summary>
        void BoardSummary(EyeWorld w, ViewPlan plan, float x0, float y0, float x1, float y1)
        {
            Panel(x0, y0, x1, y1, "SUMMARY");
            int own = 0, friend = 0, neutral = 0, hostile = 0;
            Contact nearH = null, soon = null;
            double sr = SelfRadius(plan);
            if (plan.Candidates != null)
                foreach (var c in plan.Candidates)
                {
                    switch (c.Rel)
                    {
                        case Relation.Self: case Relation.Own: own++; break;
                        case Relation.Friend: friend++; break;
                        case Relation.Hostile: hostile++; if (nearH == null || c.Distance < nearH.Distance) nearH = c; break;
                        default: neutral++; break;
                    }
                    if (Intel.Collision(c, sr) && (soon == null || c.Approach.Tcpa < soon.Approach.Tcpa)) soon = c;
                }
            float x = x0 + _pad, vx = x + _cw * 17, y = y0 + _lh * 1.7f;
            KV(x, vx, ref y, "OWN", own.ToString());
            KV(x, vx, ref y, "FRIENDLY", friend.ToString());
            KV(x, vx, ref y, "NEUTRAL", neutral.ToString());
            KV(x, vx, ref y, "HOSTILE", hostile.ToString());
            int cols = Math.Max(6, (int)((x1 - vx - _pad) / _cw));
            if (y + _lh < y1) KV(x, vx, ref y, "NEAREST HOSTILE", nearH == null ? "NONE" : EyeSettings.Clip(EyeSettings.Ascii(nearH.Name).ToUpperInvariant() + " " + Metres(nearH.Distance), cols));
            if (y + _lh < y1)
            {
                if (soon == null) KV(x, vx, ref y, "COLLISION", "NONE");
                else
                {
                    T(x, y, "COLLISION", Faint, Align.Left);
                    T(vx, y, EyeSettings.Clip(EyeSettings.Ascii(soon.Name).ToUpperInvariant() + " " + Metres(soon.Approach.Dcpa) + " IN " + soon.Approach.Tcpa.ToString("0") + "S", cols), Warn, Align.Left);
                    y += _lh * 1.25f;
                }
            }
            if (plan.Target != null && y + _lh < y1) KV(x, vx, ref y, "LOCKED", EyeSettings.Clip(EyeSettings.Ascii(plan.Target.Name).ToUpperInvariant(), cols));
        }
    }
}
