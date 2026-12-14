// GodsEyeHudExtras - replay timeline and ghosts, route, ballistic paths,
// damage marks, sky names, faction tags. PURE.

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public partial class EyeHud
    {
        public Recorder Recorder;
        bool _tags;
        public int LastGhosts, LastPaths, LastDamageMarks, LastSkyNames;

        /// <summary>A contact's name as shown: with its faction tag when FactionTags=on.</summary>
        string Named(Contact c, int clip)
        {
            string n = EyeSettings.Ascii(c.Name).ToUpperInvariant();
            if (_tags && !string.IsNullOrEmpty(c.FactionTag)) n = "[" + EyeSettings.Ascii(c.FactionTag).ToUpperInvariant() + "] " + n;
            return EyeSettings.Clip(n, clip);
        }

        /// <summary>Paths, damage, ghosts, the route and sky names: drawn under the panels.</summary>
        public bool Sky;
        /// <summary>A wall tile other than the leader: picture and marks only.</summary>
        public bool WallTile;
        /// <summary>Any screen of a wall: the picture's centre is the wall's, not this screen's.</summary>
        public bool OnWall;
        void ExtraOverlays(EyeWorld w, EyeSettings s, Lens lens, OrbitCamera cam, ViewPlan plan)
        {
            if (Sky) { SkyNames(w, lens, cam); return; }
            Paths(w, s, lens, cam, plan);
            if (Translucent) DamageMarks(s, lens, cam, plan);
            SurveyMarks(lens, cam);
            Ghosts(w, lens, cam);
            RouteMarks(lens, cam);
        }

        // ---- replay -------------------------------------------------------

        /// <summary>Where everything was ReplayBack seconds ago: a ring and a short name
        /// for each contact seen then, projected through the current camera.</summary>
        void Ghosts(EyeWorld w, Lens lens, OrbitCamera cam)
        {
            LastGhosts = 0;
            if (Recorder == null || _ui == null || !_ui.Replay) return;
            double at = w.SessionSeconds - _ui.ReplayBack;
            foreach (var kv in Recorder.All)
            {
                V3 p;
                if (!Recorder.At(kv.Value, at, out p)) continue;
                float sx, sy; double d;
                if (!cam.Project(p, out sx, out sy, out d) || !EyeScene.InLens(lens, sx, sy, 0)) continue;
                Rgba c = RelColor(kv.Value.Rel);
                Draw.Ring(_o, sx, sy, _lh * 0.7f, c);
                Draw.Ring(_o, sx, sy, _lh * 0.35f, c.WithAlpha(150));
                T(sx + _lh, sy - _lh * 0.5f, EyeSettings.Clip(EyeSettings.Ascii(kv.Value.Name).ToUpperInvariant(), 14), c.WithAlpha(220), Align.Left);
                LastGhosts++;
            }
        }

        /// <summary>The replay timeline across the bottom of the open view: touch to seek.</summary>
        void Timeline(EyeWorld w, Lens lens)
        {
            if (Recorder == null || _ui == null || !_ui.Replay) return;
            float x0 = lens.Full ? lens.X0 + _pad * 2 : lens.Cx - lens.R, x1 = lens.Full ? lens.X1 - _pad * 2 : lens.Cx + lens.R;
            float y1 = (lens.Full ? lens.Y1 : lens.Cy + lens.R) - _pad * 1.5f, h = _lh * 1.6f, y0 = y1 - h;
            double span = Math.Max(Recorder.Step, Math.Min(Recorder.KeepSec, w.SessionSeconds - Recorder.Oldest));
            Draw.Rect(_o, (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, h, 0, new Rgba(4, 10, 14, 210));
            Draw.Rect(_o, (x0 + x1) / 2, y0, x1 - x0, 1.5f, 0, Border);
            int segs = 60;
            float sw = (x1 - x0) / segs;
            for (int i = 0; i < segs; i++)
            {
                // Left is oldest; each segment seeks to its own time.
                int back = (int)Math.Round(span * (segs - i - 0.5) / segs);
                _ui.AddRegion(x0 + i * sw, y0, x0 + (i + 1) * sw, y1, UiAction.ReplaySeek, back, 0);
                if (i % 10 == 0) Draw.Rect(_o, x0 + i * sw, y1 - h * 0.25f, 1.5f, h * 0.5f, 0, Faint);
            }
            float px = x0 + (float)((1 - _ui.ReplayBack / span) * (x1 - x0));
            px = Math.Max(x0, Math.Min(x1, px));
            Draw.Rect(_o, px, (y0 + y1) / 2, 3, h, 0, Rec);
            T(x0 + _pad * 0.5f, y0 - _lh * 1.2f, "REPLAY  -" + Clock(_ui.ReplayBack) + "   (" + Clock(span) + " KEPT, TOUCH THE BAR)", Rec, Align.Left);
        }

        static string Clock(double s)
        {
            int t = (int)Math.Round(Math.Max(0, s));
            return (t / 60).ToString("00") + ":" + (t % 60).ToString("00");
        }

        // ---- route --------------------------------------------------------

        void RouteMarks(Lens lens, OrbitCamera cam)
        {
            if (_ui == null || _ui.Route.Count == 0) return;
            var c = new Rgba(120, 255, 160);
            float lx = 0, ly = 0; bool have = false;
            double total = 0;
            for (int i = 0; i < _ui.Route.Count; i++)
            {
                if (i > 0) total += (_ui.Route[i] - _ui.Route[i - 1]).Length();
                float sx, sy; double d;
                bool ok = cam.Project(_ui.Route[i], out sx, out sy, out d) && EyeScene.InLens(lens, sx, sy, 0);
                if (ok && have) Draw.Line(_o, lx, ly, sx, sy, 2.5f, c.WithAlpha(220));
                if (ok)
                {
                    Draw.Circle(_o, sx, sy, _lh * 0.55f, new Rgba(4, 30, 12, 220));
                    Draw.Ring(_o, sx, sy, _lh * 0.55f, c);
                    T(sx, sy - _lh * 0.5f, (i + 1).ToString(), c, Align.Center);
                }
                lx = sx; ly = sy; have = ok;
            }
            _routeTotal = total;
        }
        double _routeTotal;

        /// <summary>The route's buttons, top left of the open view, while ROUTE is on.</summary>
        void RoutePanel(Lens lens)
        {
            if (_ui == null || !_ui.Routing) return;
            float x0 = (lens.Full ? lens.X0 : lens.Cx - lens.R) + _pad * 2, y0 = (lens.Full ? lens.Y0 : lens.Cy - lens.R) + _pad * 2;
            float bw = _cw * 7, h = _lh * 1.6f, gap = _pad * 0.5f;
            float w = bw * 4 + gap * 3 + _pad * 2;
            Panel(x0, y0, x0 + w, y0 + _lh * 1.7f + h + _pad * 1.2f, "ROUTE " + _ui.Route.Count + " PTS " + Metres(_routeTotal));
            float by = y0 + _lh * 1.7f, bx = x0 + _pad;
            Button(bx, by, bx + bw, by + h, "UNDO", UiAction.RouteUndo, 0, 0, false); bx += bw + gap;
            Button(bx, by, bx + bw, by + h, "CLEAR", UiAction.RouteClear, 0, 0, false); bx += bw + gap;
            Button(bx, by, bx + bw, by + h, "GPS", UiAction.RouteGps, 0, 0, false); bx += bw + gap;
            Button(bx, by, bx + bw, by + h, "FLY", UiAction.RouteFly, 0, 0, false);
        }

        // ---- ballistic paths ----------------------------------------------

        /// <summary>Where each airborne contact would fall with no thrust: a dotted
        /// arc to the ground and the time to impact. Marked "IF UNPOWERED":
        /// a ship holding itself up with thrusters does not follow it.</summary>
        void Paths(EyeWorld w, EyeSettings s, Lens lens, OrbitCamera cam, ViewPlan plan)
        {
            LastPaths = 0;
            if (!s.Paths || w.GravityAt == null || plan.Candidates == null) return;
            int drawn = 0;
            for (int i = 0; i < plan.Candidates.Count && drawn < 6; i++)
            {
                var c = plan.Candidates[i];
                if (!Ballistic.Worth(c, w.GravityAt)) continue;
                float sx0, sy0; double d0;
                if (!cam.Project(c.Position, out sx0, out sy0, out d0) || !EyeScene.InLens(lens, sx0, sy0, 0)) continue;
                var path = Ballistic.Fly(c.Position, c.Velocity, w.GravityAt, w.Planet, w.GroundSnap, 120, 0.5);
                Rgba col = new Rgba(255, 200, 90, 190);
                float lx = sx0, ly = sy0; bool have = true;
                for (int k = 1; k < path.Points.Count; k++)
                {
                    float sx, sy; double d;
                    bool ok = cam.Project(path.Points[k], out sx, out sy, out d) && EyeScene.InLens(lens, sx, sy, 0);
                    if (ok && have && k % 2 == 1) Draw.Line(_o, lx, ly, sx, sy, 1.6f, col);
                    lx = sx; ly = sy; have = ok;
                }
                if (path.Impact)
                {
                    float ix, iy; double id;
                    if (cam.Project(path.ImpactAt, out ix, out iy, out id) && EyeScene.InLens(lens, ix, iy, 0))
                    {
                        float r = _lh * 0.5f;
                        Draw.Line(_o, ix - r, iy - r, ix + r, iy + r, 2f, Warn); Draw.Line(_o, ix - r, iy + r, ix + r, iy - r, 2f, Warn);
                        T(ix + r * 1.4f, iy - _lh * 0.5f, "IMPACT " + path.ImpactSec.ToString("0") + "S IF UNPOWERED", Warn, Align.Left);
                    }
                }
                drawn++;
            }
            LastPaths = drawn;
        }

        // ---- damage -------------------------------------------------------

        /// <summary>The target's damaged blocks, red by how badly, on the live picture.</summary>
        void DamageMarks(EyeSettings s, Lens lens, OrbitCamera cam, ViewPlan plan)
        {
            LastDamageMarks = 0;
            var t = plan.Target;
            if (!s.Damage || t == null || t.Shape == null) return;
            var shape = t.Shape;
            V3 R = t.Right, U = t.Up, B = -t.Forward;
            int left = 600;
            for (int k = 0; k < shape.Cells.Count && left > 0; k++)
            {
                var sc = shape.Cells[k];
                if (sc.Damage < 16) continue;
                V3 p = t.ShapeOrigin + R * (sc.X * shape.CellM) + U * (sc.Y * shape.CellM) + B * (sc.Z * shape.CellM);
                float sx, sy; double d;
                if (!cam.Project(p, out sx, out sy, out d) || !EyeScene.InLens(lens, sx, sy, 0)) continue;
                float size = Math.Max(3f, (float)(cam.F * shape.CellM / Math.Max(1, d)));
                int a = 90 + sc.Damage * 150 / 255;
                Draw.Rect(_o, sx, sy, size, size, 0, new Rgba(255, 40 + (255 - sc.Damage) / 4, 30, a));
                left--;
            }
            LastDamageMarks = 600 - left;
        }

        // ---- sky -----------------------------------------------------------

        /// <summary>Sky view: the sun, every planet and moon, and contacts above, named
        /// with distance. The stars themselves are the game's sky in the picture.</summary>
        void SkyNames(EyeWorld w, Lens lens, OrbitCamera cam)
        {
            LastSkyNames = 0;
            if (w.SunDirection.LengthSq() > 0.5)
            {
                float sx, sy; double d;
                if (cam.Project(cam.Position + w.SunDirection * 1e6, out sx, out sy, out d) && EyeScene.InLens(lens, sx, sy, 0))
                {
                    var sun = new Rgba(255, 220, 120);
                    Draw.Ring(_o, sx, sy, _lh * 1.2f, sun);
                    T(sx + _lh * 1.6f, sy - _lh * 0.5f, "SUN", sun, Align.Left);
                    LastSkyNames++;
                }
            }
            foreach (var b in w.Bodies)
            {
                float sx, sy; double d;
                if (!cam.Project(b.Position, out sx, out sy, out d) || !EyeScene.InLens(lens, sx, sy, 0)) continue;
                double dist = (b.Position - cam.Position).Length();
                float r = Math.Max(_lh * 0.8f, Math.Min(lens.Full ? (lens.Y1 - lens.Y0) * 0.4f : lens.R, (float)(cam.F * b.Radius / Math.Max(1, d))));
                Draw.Ring(_o, sx, sy, r, Ink.WithAlpha(180));
                T(sx, sy + r + _lh * 0.3f, EyeSettings.Clip(EyeSettings.Ascii(b.Name).ToUpperInvariant(), 20), Ink, Align.Center);
                T(sx, sy + r + _lh * 1.4f, Metres(Math.Max(0, dist - b.Radius)), Dim, Align.Center);
                LastSkyNames++;
            }
        }
    }
}
