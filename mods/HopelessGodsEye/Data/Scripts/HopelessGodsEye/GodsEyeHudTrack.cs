// GodsEyeHudTrack - overlays drawn into the view: range rings around the
// target, trails behind contacts, velocity vectors ahead of them. PURE.
using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public partial class EyeHud
    {
        /// <summary>The scene's tracker, for trails and NEW tags.</summary>
        public Tracker Tracker;
        static readonly double[] RingM = { 10, 25, 50, 100, 250, 500, 1000, 2500, 5000, 10000, 25000 };
        const int MaxRings = 3;

        /// <summary>Most heat glows drawn in one frame.</summary>
        public const int MaxHeatGlows = 400;
        public int LastHeatGlows;

        /// <summary>
        /// FLIR on the live picture is the game's own post-process: brightness
        /// mapped to the palette. Real heat is added on top here: every hot block
        /// the grid really has (thrusters, burning harder when the grid moves;
        /// reactors and batteries; machines) and every engineer's body glows in
        /// its ironbow colour, projected through the same camera as the picture.
        /// </summary>
        void HeatGlows(EyeSettings s, Lens lens, OrbitCamera cam, ViewPlan plan)
        {
            LastHeatGlows = 0;
            if (plan.Candidates == null) return;
            int left = MaxHeatGlows;
            for (int i = 0; i < plan.Candidates.Count && left > 0; i++)
            {
                var c = plan.Candidates[i];
                float sx, sy; double d;
                if (c.Kind == ContactKind.Character)
                {
                    if (!cam.Project(c.Position, out sx, out sy, out d) || !EyeScene.InLens(lens, sx, sy, 0)) continue;
                    float r = Math.Max(_lh * 0.35f, (float)(cam.F * 0.6 / Math.Max(1, d)));
                    Glow(sx, sy, r, 0.9, s.Ironbow); left--;
                    continue;
                }
                var shape = c.Shape;
                if (shape == null || shape.Cells.Count == 0) continue;
                if (!cam.Project(c.Position, out sx, out sy, out d)) continue;
                float cellPx = (float)(cam.F * shape.CellM / Math.Max(1, d));
                if (cellPx < 0.8f) continue;
                bool moving = c.Velocity.Length() > 1;
                V3 R = c.Right, U = c.Up, B = -c.Forward;
                for (int k = 0; k < shape.Cells.Count && left > 0; k++)
                {
                    var sc = shape.Cells[k];
                    double heat = HeatOf(sc.Kind, moving);
                    if (heat < 0.6) continue;
                    V3 p = c.ShapeOrigin + R * (sc.X * shape.CellM) + U * (sc.Y * shape.CellM) + B * (sc.Z * shape.CellM);
                    if (!cam.Project(p, out sx, out sy, out d) || !EyeScene.InLens(lens, sx, sy, 0)) continue;
                    float r = Math.Max(2f, (float)(cam.F * shape.CellM / Math.Max(1, d)) * (sc.Kind == CellKind.Thrust && moving ? 1.6f : 1.1f));
                    Glow(sx, sy, r, heat, s.Ironbow);
                    left--;
                }
            }
            LastHeatGlows = MaxHeatGlows - left;
        }

        /// <summary>How hot a block class reads, 0..1 (the same values the drawn modes use).</summary>
        public static double HeatOf(CellKind k, bool moving)
        {
            Rgba n; double h;
            EyeStyle.Block(k, moving, out n, out h);
            return h;
        }

        void Glow(float x, float y, float r, double heat, bool ironbow)
        {
            Rgba c = ironbow ? EyeStyle.Ironbow(heat) : new Rgba((int)(255 * heat), (int)(255 * heat), (int)(255 * heat));
            Draw.Circle(_o, x, y, r * 1.8f, c.WithAlpha(70));
            Draw.Circle(_o, x, y, r, c.WithAlpha(190));
        }

        void Overlays(EyeWorld w, EyeSettings s, Lens lens, OrbitCamera cam, ViewPlan plan)
        {
            if (Translucent && s.Mode == Style.Flir && s.Heat) HeatGlows(s, lens, cam, plan);
            if (s.Rings && plan.Target != null) Rings(lens, cam, plan);
            if (plan.Candidates == null) return;
            for (int i = 0; i < plan.Candidates.Count; i++)
            {
                var c = plan.Candidates[i];
                Rgba col = RelColor(c.Rel);
                bool isTarget = plan.Target != null && c.Id == plan.Target.Id;
                if (s.Trails && Tracker != null) Trail(lens, cam, c, col, s.TrailSpeed);
                if (s.Vectors && c.Velocity.Length() > 0.5) Vector(lens, cam, c, col, s.VectorSec, isTarget);
            }
        }

        /// <summary>Rings on the ground plane (or the target's own plane in space)
        /// at the round distances that fit the view.</summary>
        void Rings(Lens lens, OrbitCamera cam, ViewPlan plan)
        {
            V3 up = plan.Up, n = (plan.North - up * V3.Dot(plan.North, up)).Normalized();
            V3 e = V3.Cross(n, up).Normalized();
            V3 o = plan.Focus;
            double mpp = cam.MetresPerPixelAtTarget;
            Rgba c = new Rgba(120, 230, 235, 110);
            int drawn = 0;
            for (int k = 0; k < RingM.Length && drawn < MaxRings; k++)
            {
                double r = RingM[k];
                double px = r / Math.Max(1e-6, mpp);
                if (px < lens.R * 0.15 || px > lens.R * 1.6) continue;   // too small to read, or off the view
                drawn++;
                const int seg = 64;
                float lx = 0, ly = 0; bool have = false;
                float tx = 0, ty = 0; bool label = false;
                for (int i = 0; i <= seg; i++)
                {
                    double a = 2 * Math.PI * i / seg;
                    V3 p = o + (e * Math.Cos(a) + n * Math.Sin(a)) * r;
                    float sx, sy; double d;
                    bool ok = cam.Project(p, out sx, out sy, out d) && EyeScene.InLens(lens, sx, sy, 0);
                    if (ok && have) Draw.Line(_o, lx, ly, sx, sy, 1.4f, c);
                    if (ok && i == 0) { tx = sx; ty = sy; label = true; }
                    lx = sx; ly = sy; have = ok;
                }
                if (label) T(tx + _cw * 0.4f, ty - _lh * 1.1f, Metres(r), c, Align.Left);
            }
        }

        /// <summary>Slow blue, through green and yellow, to fast red (0..150 m/s).</summary>
        public static Rgba SpeedColor(double ms)
        {
            double k = Math.Max(0, Math.Min(1, ms / 150.0));
            if (k < 0.33) return Rgba.Lerp(new Rgba(60, 140, 255), new Rgba(60, 230, 120), k / 0.33);
            if (k < 0.66) return Rgba.Lerp(new Rgba(60, 230, 120), new Rgba(255, 220, 60), (k - 0.33) / 0.33);
            return Rgba.Lerp(new Rgba(255, 220, 60), new Rgba(255, 60, 50), (k - 0.66) / 0.34);
        }

        void Trail(Lens lens, OrbitCamera cam, Contact c, Rgba col, bool bySpeed)
        {
            var t = Tracker.Get(c.Id);
            if (t == null || t.Points.Count < 1) return;
            int n = t.Points.Count;
            float px = 0, py = 0; bool have = false;
            for (int i = 0; i <= n; i++)
            {
                V3 p = i < n ? t.Points[i] : c.Position;
                float sx, sy; double d;
                bool ok = cam.Project(p, out sx, out sy, out d) && EyeScene.InLens(lens, sx, sy, 0);
                if (ok && have)
                {
                    int alpha = 40 + (int)(170.0 * i / n);
                    Rgba sc = bySpeed ? SpeedColor(i < n ? Tracker.SegmentSpeed(t, i) : c.Velocity.Length()) : col;
                    Draw.Line(_o, px, py, sx, sy, 2f, sc.WithAlpha(alpha));
                }
                px = sx; py = sy; have = ok;
            }
        }

        void Vector(Lens lens, OrbitCamera cam, Contact c, Rgba col, double seconds, bool label)
        {
            float x0, y0, x1, y1; double d0, d1;
            if (!cam.Project(c.Position, out x0, out y0, out d0) || !cam.Project(Tracker.Ahead(c, seconds), out x1, out y1, out d1)) return;
            if (!EyeScene.InLens(lens, x0, y0, 0)) return;
            float dx = x1 - x0, dy = y1 - y0;
            if (dx * dx + dy * dy < 16) return;
            // Kept inside the open view: a long vector stops at its edge, without the end mark.
            bool whole = Clip(lens, x0, y0, ref x1, ref y1);
            Draw.Line(_o, x0, y0, x1, y1, 1.6f, col.WithAlpha(200));
            if (!whole) return;
            Draw.Ring(_o, x1, y1, Math.Max(4f, _lh * 0.35f), col.WithAlpha(200));
            if (label) T(x1 + _cw * 0.6f, y1 - _lh * 0.5f, "+" + seconds.ToString("0") + "S", col, Align.Left);
        }

        /// <summary>Cut the segment's far end at the open view's edge (feed mode).
        /// True when nothing was cut.</summary>
        public static bool Clip(Lens lens, float x0, float y0, ref float x1, ref float y1)
        {
            if (!lens.Full) return true;
            float t = 1, dx = x1 - x0, dy = y1 - y0;
            if (dx > 0 && x1 > lens.X1) t = Math.Min(t, (lens.X1 - x0) / dx);
            if (dx < 0 && x1 < lens.X0) t = Math.Min(t, (lens.X0 - x0) / dx);
            if (dy > 0 && y1 > lens.Y1) t = Math.Min(t, (lens.Y1 - y0) / dy);
            if (dy < 0 && y1 < lens.Y0) t = Math.Min(t, (lens.Y0 - y0) / dy);
            if (t >= 1) return true;
            t = Math.Max(0, t);
            x1 = x0 + dx * t; y1 = y0 + dy * t;
            return false;
        }
    }
}
