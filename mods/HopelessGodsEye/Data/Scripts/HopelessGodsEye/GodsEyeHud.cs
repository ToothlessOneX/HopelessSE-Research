// GodsEyeHud - readouts around the lens, the target lock and name tags. PURE.
//
// The layout follows God's Eye View's screen (a lens with text in the dark
// around it); the wording is this mod's own. Every number shown is computed
// from the game: position on the planet, metres per pixel, altitude over the
// ground, the sun's elevation, the target's speed and heading.

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public partial class EyeHud
    {
        static readonly Rgba Ink = new Rgba(120, 230, 235);
        static readonly Rgba Dim = new Rgba(70, 130, 140);
        static readonly Rgba Faint = new Rgba(40, 80, 88);
        static readonly Rgba Rec = new Rgba(255, 70, 60);
        static readonly Rgba Box = new Rgba(6, 12, 16, 220);

        const string Deg = "\u00B0";

        List<EyeSprite> _o;
        float[] _lockRect;
        Viewport _vp;
        float _small, _big, _cw, _lh;

        public void Paint(List<EyeSprite> o, EyeWorld w, EyeSettings s, Viewport vp, Lens lens, OrbitCamera cam, ViewPlan plan, UiState ui)
        {
            _o = o; _vp = vp; _ui = ui;
            _tags = s.FactionTags;
            if (lens.Hd) { PaintHd(o, w, s, vp, lens, cam, plan, ui); return; }
            float lineH = vp.LineH > 1 ? vp.LineH : 30f;
            float px = Math.Max(9f, Math.Min(vp.W, vp.H) / 38f);
            _small = px / lineH;
            _big = px * 1.9f / lineH;
            _cw = (vp.CharW > 0 ? vp.CharW : lineH * 0.6f) * _small;
            _lh = lineH * _small;
            _pad = px * 0.8f;

            // The lock box first, so name tags can keep clear of it.
            Overlays(w, s, lens, cam, plan);
            ExtraOverlays(w, s, lens, cam, plan);
            _lockRect = null;
            if (plan.Target != null) Lock(w, s, lens, cam, plan);
            Tags(w, s, lens, cam, plan);
            Timeline(w, lens);
            RoutePanel(lens);
            SurveyLegend(lens);
            if (!s.Hud) return;

            float pad = Math.Max(6, vp.W * 0.015f);
            float x0 = vp.X + pad, x1 = vp.X + vp.W - pad;
            float y0 = vp.Y + pad, y1 = vp.Y + vp.H - pad;

            // ---- top left: title, feed, mode, what we are looking at ----
            Logo(x0, y0);
            float y = y0 + _lh * 2.6f;
            if (lens.Wide)
            {
                T(x0, y, "ORBITAL SURVEY // FEED " + FeedNo(w), Ink, Align.Left); y += _lh * 1.2f;
                T(x0, y, "HOPELESS ENGINEERING", Dim, Align.Left); y += _lh * 1.3f;
                Draw.Text(_o, x0, y, EyeSettings.ModeName(s.Mode), _big, Ink, Align.Left); y += _lh * 2.2f;
                T(x0, y, "SUBJECT", Faint, Align.Left); y += _lh;
                T(x0, y, Subject(w, plan), Dim, Align.Left);
            }
            else
            {
                // A square screen has only its corners outside the lens.
                T(x0, y, "FEED " + FeedNo(w), Dim, Align.Left); y += _lh * 1.1f;
                Draw.Text(_o, x0, y, EyeSettings.ModeName(s.Mode), _big * 0.8f, Ink, Align.Left);
            }

            // ---- top right: clocks ----
            DateTime utc = w.Utc;
            int secs = (int)w.SessionSeconds;
            if (lens.Wide) T(x1, y0, EyeSettings.ModeName(s.Mode), Dim, Align.Right);
            string clock = utc.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "Z";
            T(x1, y0 + _lh * 2.6f, clock, Rec, Align.Right);
            if (secs % 2 == 0) Draw.Circle(_o, x1 - _cw * (clock.Length + 1.2f), y0 + _lh * 3.1f, _lh * 0.28f, Rec);
            T(x1, y0 + _lh * 3.8f, string.Format("T+{0:00}:{1:00}:{2:00}  TRK {3}/{4}",
                secs / 3600, (secs / 60) % 60, secs % 60, plan.TargetIndex + 1, plan.CandidateCount), Dim, Align.Right);

            // ---- bottom left: where ----
            string l1, l2;
            Position(w, plan, out l1, out l2);
            T(x0, y1 - _lh * 2.3f, l1, Ink, Align.Left);
            T(x0, y1 - _lh * 1.1f, l2, Dim, Align.Left);

            // ---- bottom right: optics ----
            double gsd = cam.MetresPerPixelAtTarget * Math.Max(1, w.CellPx);
            string alt = "--";
            double a;
            if (GroundAltitude(w, plan, out a)) alt = Metres(a);
            else if (w.Planet.Valid) alt = Metres(Math.Max(0, (plan.Focus - w.Planet.Center).Length() - w.Planet.Radius));
            string sun = "--";
            if (w.SunDirection.LengthSq() > 0.5)
                sun = (Math.Asin(Math.Max(-1, Math.Min(1, V3.Dot(w.SunDirection, plan.Up)))) * 180 / Math.PI).ToString("0.0") + Deg;
            float xr = lens.Wide ? vp.X + vp.W * 0.66f : x1;
            T(xr, y1 - _lh * 2.3f, "GSD " + gsd.ToString("0.00") + "M  RNG " + Metres(cam.Distance), Ink, Align.Right);
            T(xr, y1 - _lh * 1.1f, "ALT " + alt + "  SUN " + sun + " EL", Dim, Align.Right);

            if (lens.Wide && s.Contacts) Roster(w, plan, vp.X + vp.W * 0.70f, y0 + _lh * 6f, vp.W * 0.29f - pad, vp.H - _lh * 10f);

            if (s.Problems.Count > 0)
                T(lens.Cx, lens.Cy + lens.R - _lh * 2, "CUSTOM DATA: " + s.Problems[0], Rec, Align.Center);
        }

        // ---- pieces ---------------------------------------------------

        void Logo(float x, float y)
        {
            // An eye of our own: a ring with a pupil.
            float r = _lh * 0.85f;
            Draw.Circle(_o, x + r, y + r, r, Faint);
            Draw.Ring(_o, x + r, y + r, r, Ink);
            Draw.Circle(_o, x + r, y + r, r * 0.4f, Ink);
            float tx = x + r * 2.6f;
            string a = "GOD'S EYE ";
            Draw.Text(_o, tx, y, a, _small * 1.35f, Ink, Align.Left);
            Draw.Text(_o, tx + _cw * 1.35f * a.Length, y, "VIEW", _small * 1.35f, Dim, Align.Left);
        }

        string FeedNo(EyeWorld w)
        {
            return ((Math.Abs(w.ScreenId) % 9000) + 1000).ToString();
        }

        static string Subject(EyeWorld w, ViewPlan plan)
        {
            string where = plan.OnPlanet && w.Planet.Valid ? "OVER " + EyeSettings.Ascii(w.Planet.Name).ToUpperInvariant() : "DEEP SPACE";
            if (plan.Target == null) return where;
            return EyeSettings.Clip(EyeSettings.Ascii(plan.Target.Name).ToUpperInvariant(), 20) + " " + where;
        }

        void Position(EyeWorld w, ViewPlan plan, out string l1, out string l2) { PositionOf(w, plan, plan.Focus, out l1, out l2); }

        void PositionOf(EyeWorld w, ViewPlan plan, V3 p, out string l1, out string l2)
        {
            if (w.Planet.Valid && plan.OnPlanet)
            {
                V3 v = (p - w.Planet.Center).Normalized();
                double lat = Math.Asin(Math.Max(-1, Math.Min(1, v.Y))) * 180 / Math.PI;
                double lon = Math.Atan2(v.X, -v.Z) * 180 / Math.PI;
                l1 = "SECTOR " + Sector(lat, lon, w.Planet.Radius, v);
                l2 = Dms(lat, true) + " " + Dms(lon, false);
            }
            else
            {
                l1 = "GRID X " + (p.X / 1000).ToString("0.0") + " Y " + (p.Y / 1000).ToString("0.0") + " Z " + (p.Z / 1000).ToString("0.0") + " KM";
                l2 = w.Planet.Valid ? "ORBIT OVER " + EyeSettings.Ascii(w.Planet.Name).ToUpperInvariant() : "NO PLANET IN REACH";
            }
        }

        /// <summary>A planet-scaled grid reference: zone by longitude, band by
        /// latitude, then the 1 km square and metres within it.</summary>
        static string Sector(double lat, double lon, double radius, V3 v)
        {
            int zone = (int)Math.Floor((lon + 180) / 6) + 1;
            if (zone > 60) zone = 60;
            const string bands = "CDEFGHJKLMNPQRSTUVWX";
            int bi = (int)Math.Floor((lat + 80) / 8);
            if (bi < 0) bi = 0; if (bi > bands.Length - 1) bi = bands.Length - 1;
            double xm = lon * Math.PI / 180 * radius * Math.Cos(lat * Math.PI / 180);
            double ym = lat * Math.PI / 180 * radius;
            const string cols = "ABCDEFGHJKLMNPQRSTUVWXYZ", rows = "ABCDEFGHJKLMNPQRSTUV";
            long cx = (long)Math.Floor(xm / 1000), cy = (long)Math.Floor(ym / 1000);
            int ci = (int)(((cx % 24) + 24) % 24), ri = (int)(((cy % 20) + 20) % 20);
            int ex = (int)(((xm % 1000) + 1000) % 1000), ny = (int)(((ym % 1000) + 1000) % 1000);
            return zone.ToString("00") + bands[bi] + " " + cols[ci] + rows[ri] + " " + ex.ToString("000") + " " + ny.ToString("000");
        }

        static string Dms(double v, bool lat)
        {
            char h = lat ? (v >= 0 ? 'N' : 'S') : (v >= 0 ? 'E' : 'W');
            v = Math.Abs(v);
            int d = (int)v; double mf = (v - d) * 60; int m = (int)mf; double sec = (mf - m) * 60;
            return d.ToString(lat ? "00" : "000") + Deg + m.ToString("00") + "'" + sec.ToString("00.00") + "\"" + h;
        }

        bool GroundAltitude(EyeWorld w, ViewPlan plan, out double alt)
        {
            alt = 0;
            var f = w.Terrain;
            if (f == null || !plan.OnPlanet) return false;
            V3 d = plan.Focus - f.Center;
            double x = V3.Dot(d, f.East), y = V3.Dot(d, f.North);
            if (!f.Inside(x, y)) return false;
            alt = Math.Max(0, V3.Dot(d, f.Up) - f.Height(x, y));
            return true;
        }

        /// <summary>Corner brackets round the target and a callout box beside it.</summary>
        void Lock(EyeWorld w, EyeSettings s, Lens lens, OrbitCamera cam, ViewPlan plan)
        {
            var t = plan.Target;
            float sx, sy; double depth;
            if (!cam.Project(t.Position, out sx, out sy, out depth)) return;
            // While the camera glides to a new target it can still be off the
            // lens; the lock waits until it is inside.
            if (!EyeScene.InLens(lens, sx, sy, 0)) return;
            float r = Math.Max(12f, (float)(cam.F * Math.Max(2, t.Radius) / depth) * 1.1f);
            Rgba c = RelColor(t.Rel);
            float l = r * 0.45f, th = 2f;
            Draw.Rect(_o, sx - r + l / 2, sy - r, l, th, 0, c); Draw.Rect(_o, sx - r, sy - r + l / 2, th, l, 0, c);
            Draw.Rect(_o, sx + r - l / 2, sy - r, l, th, 0, c); Draw.Rect(_o, sx + r, sy - r + l / 2, th, l, 0, c);
            Draw.Rect(_o, sx - r + l / 2, sy + r, l, th, 0, c); Draw.Rect(_o, sx - r, sy + r - l / 2, th, l, 0, c);
            Draw.Rect(_o, sx + r - l / 2, sy + r, l, th, 0, c); Draw.Rect(_o, sx + r, sy + r - l / 2, th, l, 0, c);

            string n1 = Named(t, 22);
            string n2 = Kind(t) + " / " + RelName(t);
            string n3 = t.Kind == ContactKind.Station ? "STATIC" : t.Velocity.Length().ToString("0") + " M/S  HDG " + Heading(t, plan).ToString("000") + Deg;
            int chars = Math.Max(n1.Length, Math.Max(n2.Length, n3.Length));
            float bw = chars * _cw + _cw * 1.6f, bh = _lh * 3.5f;
            float bx = sx - bw / 2, by = sy - r - bh - _lh * 0.6f;
            if (by < lens.Cy - lens.R) by = sy + r + _lh * 0.6f;
            _lockRect = new float[] { Math.Min(bx, sx - r), Math.Min(by, sy - r), Math.Max(bx + bw, sx + r), Math.Max(by + bh, sy + r) };
            Draw.Rect(_o, bx + bw / 2, by + bh / 2, bw, bh, 0, Box);
            Draw.Rect(_o, bx + bw / 2, by + 1, bw, 2, 0, c);
            T(bx + bw / 2, by + _lh * 0.25f, n1, c, Align.Center);
            T(bx + bw / 2, by + _lh * 1.25f, n2, Dim, Align.Center);
            T(bx + bw / 2, by + _lh * 2.25f, n3, Dim, Align.Center);
        }

        /// <summary>Small name tags on the nearest other contacts inside the lens.</summary>
        void Tags(EyeWorld w, EyeSettings s, Lens lens, OrbitCamera cam, ViewPlan plan)
        {
            if (s.Labels <= 0 || plan.Candidates == null) return;
            var placed = new List<float[]>();
            if (_lockRect != null) placed.Add(_lockRect);
            int n = 0;
            for (int i = 0; i < plan.Candidates.Count && n < s.Labels; i++)
            {
                var c = plan.Candidates[i];
                if (plan.Target != null && c.Id == plan.Target.Id) continue;
                float sx, sy; double depth;
                if (!cam.Project(c.Position, out sx, out sy, out depth)) continue;
                if (!EyeScene.InLens(lens, sx, sy, _lh * 2)) continue;
                string name = Named(c, 16);
                float bw = name.Length * _cw + _cw, bh = _lh * 1.2f;
                float bx = sx + _lh * 0.8f, by = sy - _lh * 1.8f;
                var rect = new float[] { bx, by, bx + bw, by + bh };
                bool clash = false;
                for (int k = 0; k < placed.Count; k++)
                {
                    var p = placed[k];
                    if (rect[0] < p[2] && rect[2] > p[0] && rect[1] < p[3] && rect[3] > p[1]) { clash = true; break; }
                }
                if (clash) continue;
                placed.Add(rect);
                if (_ui != null) _ui.AddRegion(Math.Min(sx, bx) - 4, by - 4, bx + bw + 4, Math.Max(sy, by + bh) + 4, UiAction.Pick, 0, c.Id);
                Rgba col = RelColor(c.Rel);
                Draw.Line(_o, sx, sy, bx, by + bh, 1.2f, col.WithAlpha(160));
                Draw.Rect(_o, bx + bw / 2, by + bh / 2, bw, bh, 0, Box);
                T(bx + _cw * 0.5f, by + _lh * 0.1f, name, col, Align.Left);
                n++;
            }
        }

        void Roster(EyeWorld w, ViewPlan plan, float x, float y, float width, float height)
        {
            Draw.Rect(_o, x + width / 2, y + height / 2, width, height, 0, new Rgba(5, 12, 16, 230));
            Draw.Rect(_o, x + width / 2, y, width, 1.5f, 0, Faint);
            var list = plan.Candidates;
            int total = list != null ? list.Count : 0;
            int fit = Math.Max(1, (int)((height - _lh * 2.4f) / (_lh * 1.1f)));
            int shown = Math.Min(total, fit);
            T(x + _cw * 0.6f, y + _lh * 0.4f, "CONTACTS " + shown + (total > shown || w.Capped ? "+" : ""), Ink, Align.Left);
            int cols = Math.Max(8, (int)(width / _cw) - 2);
            float yy = y + _lh * 1.8f;
            for (int i = 0; i < shown; i++)
            {
                var c = list[i];
                bool cur = plan.Target != null && c.Id == plan.Target.Id;
                string dist = c.Rel == Relation.Self ? "HERE" : Metres(c.Distance);
                int nameCols = Math.Max(3, cols - dist.Length - 3);
                string name = EyeSettings.Clip(EyeSettings.Ascii(c.Name).ToUpperInvariant(), nameCols);
                Rgba col = RelColor(c.Rel);
                if (cur) Draw.Rect(_o, x + width / 2, yy + _lh * 0.5f, width - 2, _lh * 1.05f, 0, new Rgba(20, 50, 58, 220));
                T(x + _cw * 0.6f, yy, (cur ? ">" : " ") + name, col, Align.Left);
                T(x + width - _cw * 0.6f, yy, dist, Dim, Align.Right);
                yy += _lh * 1.1f;
            }
        }

        // ---- helpers --------------------------------------------------

        void T(float x, float y, string text, Rgba c, Align a) { Draw.Text(_o, x, y, text, _small, c, a); }

        static double Heading(Contact t, ViewPlan p)
        {
            V3 f = t.Forward;
            if (f.LengthSq() < 0.5) f = t.Velocity;
            V3 n = (p.North - p.Up * V3.Dot(p.North, p.Up)).Normalized();
            V3 e = V3.Cross(n, p.Up).Normalized();
            double deg = Math.Atan2(V3.Dot(f, e), V3.Dot(f, n)) * 180 / Math.PI;
            return deg < 0 ? deg + 360 : deg;
        }

        static string Kind(Contact c)
        {
            if (c.Kind == ContactKind.Character) return "ENGINEER";
            string size = c.LargeGrid ? "LARGE" : "SMALL";
            return size + (c.Kind == ContactKind.Station ? " STATION" : " SHIP");
        }

        /// <summary>The relation's name; the screen's own construct is THIS BASE or THIS SHIP.</summary>
        static string RelName(Contact c)
        {
            if (c != null && c.Rel == Relation.Self) return c.Kind == ContactKind.Station ? "THIS BASE" : c.Kind == ContactKind.Character ? "YOU" : "THIS SHIP";
            return RelName(c != null ? c.Rel : Relation.Unowned);
        }

        static string RelName(Relation r)
        {
            switch (r)
            {
                case Relation.Self: return "THIS SHIP";
                case Relation.Own: return "OWNED";
                case Relation.Friend: return "FRIENDLY";
                case Relation.Neutral: return "NEUTRAL";
                case Relation.Hostile: return "HOSTILE";
            }
            return "UNOWNED";
        }

        public static Rgba RelColor(Relation r)
        {
            switch (r)
            {
                case Relation.Self: return new Rgba(255, 255, 255);
                case Relation.Own: return new Rgba(110, 230, 240);
                case Relation.Friend: return new Rgba(110, 235, 130);
                case Relation.Neutral: return new Rgba(245, 200, 80);
                case Relation.Hostile: return new Rgba(255, 85, 70);
            }
            return new Rgba(160, 168, 176);
        }

        public static string Metres(double m)
        {
            if (m < 1000) return m.ToString("0") + "M";
            if (m < 10000) return (m / 1000).ToString("0.0") + "KM";
            return (m / 1000).ToString("0") + "KM";
        }
    }
}
