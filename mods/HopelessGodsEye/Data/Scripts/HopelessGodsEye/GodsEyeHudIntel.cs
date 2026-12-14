// GodsEyeHudIntel - collision banner, events panel, hover tooltip, click
// feedback and the mini-map. PURE.
using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public partial class EyeHud
    {
        /// <summary>The scene's event log, newest last.</summary>
        public List<EyeEvent> Events;
        /// <summary>The world's GPS markers this frame (for the mini-map).</summary>
        public List<Waypoint> Waypoints;
        static readonly Rgba Warn = new Rgba(255, 190, 60);

        /// <summary>Flashing banner at the top of the view for the soonest collision.</summary>
        void CollisionBanner(EyeWorld w, Lens lens, ViewPlan plan)
        {
            if (plan.Candidates == null) return;
            var self = Intel.SelfOf(plan.Candidates);
            double sr = self != null ? self.Radius : 0;
            Contact worst = null;
            for (int i = 0; i < plan.Candidates.Count; i++)
            {
                var c = plan.Candidates[i];
                if (Intel.Collision(c, sr) && (worst == null || c.Approach.Tcpa < worst.Approach.Tcpa)) worst = c;
            }
            if (worst == null) return;
            // (banner below)
            if (((int)(w.SessionSeconds * 3)) % 2 == 1) return;          // flash
            string msg = (Intel.IsOwnBase(self) ? "INCOMING  " : "COLLISION WARNING  ") + EyeSettings.Clip(EyeSettings.Ascii(worst.Name).ToUpperInvariant(), 18) +
                         "  " + Metres(worst.Approach.Dcpa) + " IN " + worst.Approach.Tcpa.ToString("0") + "S";
            float y = (lens.Full ? lens.Y0 : lens.Cy - lens.R) + _lh * 0.6f;
            float bw = msg.Length * _cw + _cw * 2;
            Draw.Rect(_o, lens.Cx, y + _lh * 0.6f, bw, _lh * 1.6f, 0, new Rgba(60, 8, 6, 230));
            T(lens.Cx, y, msg, Warn, Align.Center);
        }

        /// <summary>The event log: contacts arriving and leaving, warnings, lock changes.</summary>
        void EventsPanel(EyeWorld w, float x0, float y0, float x1, float y1)
        {
            Panel(x0, y0, x1, y1, "EVENTS");
            if (Events == null) return;
            float rowH = _lh * 1.25f, yy = y0 + _lh * 1.7f;
            int fit = Math.Max(0, (int)((y1 - _pad - yy) / rowH));
            int cols = Math.Max(8, (int)((x1 - x0 - 2 * _pad) / _cw) - 7);
            int start = Math.Max(0, Events.Count - fit);
            for (int i = Events.Count - 1; i >= start; i--)
            {
                var e = Events[i];
                double ago = Math.Max(0, w.SessionSeconds - e.Time);
                string when = ago < 60 ? ago.ToString("0") + "S" : (ago / 60).ToString("0") + "M";
                T(x0 + _pad, yy, when.PadLeft(4), Faint, Align.Left);
                T(x0 + _pad + _cw * 5.5f, yy, EyeSettings.Clip(e.Text, cols), RelColor(e.Rel), Align.Left);
                yy += rowH;
            }
        }

        /// <summary>Aim near a contact in the view: its details beside the cursor.</summary>
        void Tooltip(Lens lens, OrbitCamera cam, ViewPlan plan)
        {
            if (_ui == null || !_ui.Hover || plan.Candidates == null || !EyeScene.InLens(lens, _ui.HX, _ui.HY, 0)) return;
            Contact best = null; float bestD = 40f * 40f;
            for (int i = 0; i < plan.Candidates.Count; i++)
            {
                var c = plan.Candidates[i];
                float sx, sy; double d;
                if (!cam.Project(c.Position, out sx, out sy, out d)) continue;
                float dx = sx - _ui.HX, dy = sy - _ui.HY, dd = dx * dx + dy * dy;
                if (dd < bestD) { bestD = dd; best = c; }
            }
            if (best == null) return;
            var lines = new List<string>();
            lines.Add(EyeSettings.Clip(EyeSettings.Ascii(best.Name).ToUpperInvariant(), 22));
            lines.Add(Kind(best) + " / " + RelName(best));
            lines.Add(best.Rel == Relation.Self ? (best.Kind == ContactKind.Station ? "YOUR BASE" : "YOUR SHIP") : Metres(best.Distance) + "  " + best.Velocity.Length().ToString("0") + " M/S");
            if (best.Approach.Valid) lines.Add(ApproachText(best.Approach));
            int chars = 0; foreach (var l in lines) chars = Math.Max(chars, l.Length);
            float bw = chars * _cw + _cw * 1.4f, bh = _lh * (lines.Count + 0.6f);
            float bx = _ui.HX + _lh * 1.8f, by = _ui.HY + _lh * 1.2f;
            if (bx + bw > lens.Cx + lens.R * 2) bx = _ui.HX - _lh * 1.8f - bw;
            Draw.Rect(_o, bx + bw / 2, by + bh / 2, bw, bh, 0, Box);
            Draw.Rect(_o, bx + bw / 2, by + 1, bw, 2, 0, RelColor(best.Rel));
            for (int i = 0; i < lines.Count; i++) T(bx + _cw * 0.7f, by + _lh * (0.3f + i), lines[i], i == 0 ? RelColor(best.Rel) : Dim, Align.Left);
        }

        public static string ApproachText(Approach a)
        {
            string closing = (a.Closing >= 0 ? "CLOSING " : "OPENING ") + Math.Abs(a.Closing).ToString("0") + " M/S";
            return a.Tcpa > 0 ? closing + "  CPA " + Metres(a.Dcpa) + " " + a.Tcpa.ToString("0") + "S" : closing;
        }

        /// <summary>A ring at the cursor while the button is held, and a fading one after a click.</summary>
        void ClickFeedback()
        {
            if (_ui == null) return;
            if (_ui.IsDown && _ui.Hover) Draw.Circle(_o, _ui.HX, _ui.HY, _lh * 0.35f, new Rgba(255, 255, 255, 200));
            double age = _ui.Now - _ui.LastClickAt;
            if (age >= 0 && age < 0.5)
            {
                float r = _lh * (1f + (float)age * 4f);
                Draw.Ring(_o, _ui.LastClickX, _ui.LastClickY, r, new Rgba(255, 255, 255, (int)(220 * (1 - age / 0.5))));
            }
        }

        /// <summary>Top-down radar in the view's lower right: north up, your ship in the middle.</summary>
        void MiniMap(Lens lens, ViewPlan plan, OrbitCamera cam)
        {
            if (plan.Candidates == null) return;
            float r = Math.Min(lens.R * 0.2f, (lens.Full ? (lens.Y1 - lens.Y0) : lens.R * 2) * 0.11f);
            float cx = (lens.Full ? lens.X1 : lens.Cx + lens.R) - r - _pad * 2;
            float cy = (lens.Full ? lens.Y1 : lens.Cy + lens.R) - r - _pad * 2;
            var self = Intel.SelfOf(plan.Candidates);
            V3 o = self != null ? self.Position : plan.Focus;
            V3 up = plan.Up, n = (plan.North - up * V3.Dot(plan.North, up)).Normalized(), e = V3.Cross(n, up).Normalized();
            double range = 100;
            for (int i = 0; i < plan.Candidates.Count; i++) range = Math.Max(range, (plan.Candidates[i].Position - o).Length() * 1.1);
            range = NiceRange(range);
            Draw.Circle(_o, cx, cy, r, new Rgba(4, 10, 14, 190));
            Draw.Ring(_o, cx, cy, r, Faint);
            Draw.Ring(_o, cx, cy, r * 0.5f, Faint.WithAlpha(120));
            Draw.Line(_o, cx - r, cy, cx + r, cy, 1f, Faint.WithAlpha(120));
            Draw.Line(_o, cx, cy - r, cx, cy + r, 1f, Faint.WithAlpha(120));
            T(cx, cy - r - _lh * 1.1f, "N", Rec, Align.Center);
            T(cx + r, cy + r - _lh * 0.4f, Metres(range), Faint, Align.Right);
            // Where the camera looks from.
            V3 lk = cam.Look - up * V3.Dot(cam.Look, up);
            if (lk.LengthSq() > 1e-6)
            {
                lk = lk.Normalized();
                float lx = (float)V3.Dot(lk, e), ly = (float)-V3.Dot(lk, n);
                Draw.Line(_o, cx, cy, cx + lx * r * 0.9f, cy + ly * r * 0.9f, 1.5f, Dim);
            }
            if (Waypoints != null)
                for (int i = 0; i < Waypoints.Count; i++)
                {
                    V3 d = Waypoints[i].Position - o;
                    float px = (float)(V3.Dot(d, e) / range * r), py = (float)(-V3.Dot(d, n) / range * r);
                    if (px * px + py * py > r * r) continue;
                    Draw.Rect(_o, cx + px, cy + py, _lh * 0.4f, _lh * 0.4f, (float)(Math.PI / 4), new Rgba(120, 230, 235, 200));
                }
            for (int i = 0; i < plan.Candidates.Count; i++)
            {
                var c = plan.Candidates[i];
                V3 d = c.Position - o;
                float px = (float)(V3.Dot(d, e) / range * r), py = (float)(-V3.Dot(d, n) / range * r);
                if (px * px + py * py > r * r) continue;
                bool isT = plan.Target != null && c.Id == plan.Target.Id;
                Draw.Circle(_o, cx + px, cy + py, isT ? _lh * 0.35f : _lh * 0.22f, RelColor(c.Rel));
                if (isT) Draw.Ring(_o, cx + px, cy + py, _lh * 0.6f, RelColor(c.Rel));
            }
        }

        public static double NiceRange(double m)
        {
            double[] steps = { 100, 250, 500, 1000, 2500, 5000, 10000, 25000, 50000, 100000, 250000 };
            for (int i = 0; i < steps.Length; i++) if (m <= steps[i]) return steps[i];
            return steps[steps.Length - 1];
        }
    }
}
