// THE SYSTEM MAP, AS ARITHMETIC.
//
// Forked from ProcSys v3's GalaxyView (itself built on v2's SystemMapView split: every bit of
// projection, zoom, hit testing and label placement in a class that names no game type, so an
// offline test can hold it to account and the screen script stays thin). What changed for a
// standard world, and why:
//
//   * NO GALAXY, NO STAR. A standard world has one system, and its sun is a direction, not a
//     body -- the game lights everything from infinitely far away. So there is no star item and no
//     galaxy zoom; the map frames the bodies the save has. The sun is drawn as a marker at the edge
//     of the map in the direction it lies (SunX/SunY), and lights every body from that direction.
//   * NO ORBIT RINGS. Space Engineers planets do not orbit, and a ring would claim a path nothing
//     follows. A moon is joined to its planet by a faint TETHER instead.
//   * DEPTH STALKS. Planets in a standard world are spread in all three dimensions (the base game's
//     Triton sits 2,400 km below the rest). Projected, "above" and "behind" look the same, so each
//     body stands on a stalk down (or up) to the plane through the system's centre, with a small foot
//     -- the way flight-sim star maps show height.
//
// Camera conventions are v3's, unchanged: yaw about +Y, pitch above the plane, x right and y DOWN on
// the glass; at pitch 90 and yaw 0, +X is right and +Z is down, matching the GPS list.
using System;
using System.Collections.Generic;

namespace HopelessSystemMap.Core
{
    public enum MapKind { Planet, Moon, Player }

    /// <summary>One thing to draw, in surface pixels.</summary>
    public struct MapItem
    {
        public MapKind Kind;
        public int Index;          // body index; -1 for the player
        public float X, Y, R;      // centre and radius, pixels
        public double Depth;       // larger is nearer the viewer; draw ascending
        public int Rgb;
    }

    /// <summary>A line on the glass: a moon's tether or a body's depth stalk.</summary>
    public struct MapLine
    {
        public float X0, Y0, X1, Y1;
        public bool Stalk;         // false: tether
        public bool Below;         // stalk: the body is below the plane
    }

    public struct MapLabel
    {
        public float X, Y;
        public string Text;
        public int Rgb;
    }

    public sealed class SystemView
    {
        SystemModel m_model;
        public SystemModel Model { get { return m_model; } }
        public void SetModel(SystemModel m) { m_model = m; }

        // ------------------------------------------------------------ the camera
        public double FX, FY, FZ;          // focus, world metres
        public double Mpp = 1e4;           // metres per pixel
        public double Yaw = 0.52;          // radians about +Y
        public double Pitch = 0.61;        // radians above the plane; pi/2 = straight down
        public float W = 512, H = 512;     // map area, pixels
        public double MinMpp = 20, MaxMpp = 1e8;
        /// <summary>Pixels at the top and bottom of the glass that framing keeps clear: the system panel and the
        /// button bar are drawn there, and a body framed under them is hidden (seen in the first preview: Pertam
        /// sat under the panel).</summary>
        public float TopReserve = 104f, BottomReserve = 34f;
        public const double MinPitch = 0.17, MaxPitch = Math.PI / 2;
        double m_cy, m_sy, m_cp, m_sp;

        void Trig()
        {
            if (Pitch < MinPitch) Pitch = MinPitch;
            if (Pitch > MaxPitch) Pitch = MaxPitch;
            m_cy = Math.Cos(Yaw); m_sy = Math.Sin(Yaw);
            m_cp = Math.Cos(Pitch); m_sp = Math.Sin(Pitch);
        }

        public void Project(double x, double y, double z, out float sx, out float sy, out double depth)
        {
            Trig();
            double rx = x - FX, ry = y - FY, rz = z - FZ;
            double x1 = rx * m_cy - rz * m_sy;
            double z1 = rx * m_sy + rz * m_cy;
            sx = W * 0.5f + (float)(x1 / Mpp);
            sy = H * 0.5f + (float)((z1 * m_sp - ry * m_cp) / Mpp);
            depth = z1 * m_cp + ry * m_sp;
        }

        /// <summary>A world DIRECTION on the glass (no translation, no scale): unit-free x right, y down.</summary>
        public void ProjectDir(double x, double y, double z, out double sx, out double sy)
        {
            Trig();
            double x1 = x * m_cy - z * m_sy, z1 = x * m_sy + z * m_cy;
            sx = x1; sy = z1 * m_sp - y * m_cp;
        }

        void ScreenAxes(out double rx, out double ry, out double rz, out double dx, out double dy, out double dz)
        {
            rx = m_cy; ry = 0; rz = -m_sy;
            dx = m_sy * m_sp; dy = -m_cp; dz = m_cy * m_sp;
        }

        public void PanByPixels(float dxPx, float dyPx)
        {
            Trig();
            double rx, ry, rz, ux, uy, uz; ScreenAxes(out rx, out ry, out rz, out ux, out uy, out uz);
            FX -= (dxPx * rx + dyPx * ux) * Mpp; FY -= (dxPx * ry + dyPx * uy) * Mpp; FZ -= (dxPx * rz + dyPx * uz) * Mpp;
        }

        /// <summary>Zoom about a point on the glass: what is under the finger stays under it.</summary>
        public void ZoomAt(double factor, float ax, float ay)
        {
            if (factor <= 0) return;
            Trig();
            double next = Math.Max(MinMpp, Math.Min(MaxMpp, Mpp * factor));
            double ox = ax - W * 0.5, oy = ay - H * 0.5, k = Mpp - next;
            double rx, ry, rz, ux, uy, uz; ScreenAxes(out rx, out ry, out rz, out ux, out uy, out uz);
            FX += (ox * rx + oy * ux) * k; FY += (ox * ry + oy * uy) * k; FZ += (ox * rz + oy * uz) * k;
            Mpp = next;
        }

        public void Rotate(double dYaw, double dPitch)
        {
            Yaw += dYaw;
            if (Yaw > Math.PI) Yaw -= 2 * Math.PI;
            if (Yaw < -Math.PI) Yaw += 2 * Math.PI;
            Pitch += dPitch; Trig();
        }

        // ------------------------------------------------------------ framing

        /// <summary>
        /// Every body on the glass. Fits the bodies' projected extent under the current yaw and pitch (not the
        /// bounding sphere, which on a flat system wastes most of a wide screen), with a margin for the icons.
        /// </summary>
        public void FitAll()
        {
            if (m_model == null || m_model.Bodies.Count == 0) { FX = FY = FZ = 0; Mpp = 1e5; return; }
            var idx = new List<int>();
            for (int i = 0; i < m_model.Bodies.Count; i++) idx.Add(i);
            Fit(idx, 0.86);
        }

        /// <summary>One planet and its moons filling the glass.</summary>
        public void FitBody(int b)
        {
            if (m_model == null || b < 0 || b >= m_model.Bodies.Count) return;
            var B = m_model.Bodies[b];
            if (B.IsMoon && B.Parent >= 0) B = m_model.Bodies[B.Parent];
            var idx = new List<int> { B.Index };
            idx.AddRange(B.Moons);
            Fit(idx, 0.7);
        }

        void Fit(List<int> idx, double frac)
        {
            Trig();
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            // projected extent at 1 m/px about the world origin; the focus follows from its centre
            double fx = FX, fy = FY, fz = FZ, mpp = Mpp; float w = W, h = H;
            FX = FY = FZ = 0; Mpp = 1; W = 0; H = 0;
            foreach (int i in idx)
            {
                var B = m_model.Bodies[i];
                float sx, sy; double d; Project(B.X, B.Y, B.Z, out sx, out sy, out d);
                minX = Math.Min(minX, sx - B.Radius); maxX = Math.Max(maxX, sx + B.Radius);
                minY = Math.Min(minY, sy - B.Radius); maxY = Math.Max(maxY, sy + B.Radius);
            }
            W = w; H = h; FX = fx; FY = fy; FZ = fz; Mpp = mpp;
            double cx = (minX + maxX) * 0.5, cy = (minY + maxY) * 0.5;
            // back from the glass to a world point on the plane through the bodies' mean height
            double meanY = 0; foreach (int i in idx) meanY += m_model.Bodies[i].Y; meanY /= idx.Count;
            double rx, ry, rz, ux, uy, uz; ScreenAxes(out rx, out ry, out rz, out ux, out uy, out uz);
            // screen (cx, cy) at 1 m/px about the origin = world point cx*R + cy*D (+ anything along the view)
            FX = cx * rx + cy * ux; FY = cx * ry + cy * uy; FZ = cx * rz + cy * uz;
            // slide along the view direction until the focus sits at the mean height (keeps rotation natural)
            double vx = m_sy * m_cp, vy = m_sp, vz = m_cy * m_cp;                   // toward the viewer
            if (Math.Abs(vy) > 1e-6) { double t = (meanY - FY) / vy; FX += vx * t; FY += vy * t; FZ += vz * t; }
            float top = Math.Min(TopReserve, H * 0.3f), bottom = Math.Min(BottomReserve, H * 0.15f);
            double usable = Math.Max(1.0, H - top - bottom);
            double span = Math.Max((maxX - minX) / Math.Max(1.0, W * frac), (maxY - minY) / (usable * frac));
            // icons are drawn at least IconMin px: leave room so the outermost is not cut off
            Mpp = Math.Max(MinMpp, span * 1.04);
            MaxMpp = Math.Max(MaxMpp, Mpp * 8);
            // centre the bodies in the clear band, not on the whole glass
            PanByPixels(0f, (top - bottom) * 0.5f);
        }

        // ------------------------------------------------------------ building a frame

        /// <summary>Draw bodies as readable icons rather than to scale: planets 6..13 px, moons 3..6 px by radius,
        /// never smaller than true size (v3's rule; hit testing uses the same radius).</summary>
        public bool Iconic = true;
        public bool Stalks = true;

        public static float IconRadius(bool moon, double radiusMetres)
        {
            double t = (radiusMetres / 1000.0 - (moon ? 5.0 : 30.0)) / (moon ? 30.0 : 90.0);
            if (t < 0) t = 0; if (t > 1) t = 1;
            return moon ? (float)(3.0 + 3.0 * t) : (float)(6.0 + 7.0 * t);
        }

        public readonly List<MapItem> Items = new List<MapItem>();
        public readonly List<MapLine> Lines = new List<MapLine>();
        /// <summary>The sun's direction on the glass, unit length (x right, y down); 0,0 when unknown or straight
        /// toward / away from the viewer.</summary>
        public float SunX, SunY;
        /// <summary>The plane the stalks stand on: the bodies' mean height.</summary>
        public double PlaneY;

        public void Build(bool havePlayer, double px, double py, double pz, bool haveSun, double sunX, double sunY, double sunZ)
        {
            Items.Clear(); Lines.Clear(); SunX = SunY = 0;
            if (m_model == null) return;
            Trig();
            var bodies = m_model.Bodies;
            PlaneY = 0; foreach (var b in bodies) PlaneY += b.Y; if (bodies.Count > 0) PlaneY /= bodies.Count;
            float margin = 24f;
            var at = new float[bodies.Count * 2]; var vis = new bool[bodies.Count];
            for (int i = 0; i < bodies.Count; i++)
            {
                var B = bodies[i];
                float bx, by; double bd; Project(B.X, B.Y, B.Z, out bx, out by, out bd);
                at[2 * i] = bx; at[2 * i + 1] = by;
                float br = (float)(B.Radius / Mpp);
                br = Math.Max(br, Iconic ? IconRadius(B.IsMoon, B.Radius) : B.IsMoon ? 2f : 3f);
                vis[i] = !(bx < -br - margin || bx > W + br + margin || by < -br - margin || by > H + br + margin);
                if (vis[i]) Items.Add(new MapItem { Kind = B.IsMoon ? MapKind.Moon : MapKind.Planet, Index = i, X = bx, Y = by, R = br, Depth = bd, Rgb = B.Rgb });
                if (Stalks && !B.IsMoon)
                {
                    float fx, fy; double fd; Project(B.X, PlaneY, B.Z, out fx, out fy, out fd);
                    if (Math.Abs(fy - by) > br + 2f)
                        Lines.Add(new MapLine { X0 = bx, Y0 = by, X1 = fx, Y1 = fy, Stalk = true, Below = B.Y < PlaneY });
                }
            }
            for (int i = 0; i < bodies.Count; i++)
            {
                var B = bodies[i];
                if (!B.IsMoon || B.Parent < 0) continue;
                float x0 = at[2 * B.Parent], y0 = at[2 * B.Parent + 1], x1 = at[2 * i], y1 = at[2 * i + 1];
                float len = (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
                if (len >= 6f) Lines.Add(new MapLine { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Stalk = false });
            }
            if (havePlayer)
            {
                float sx, sy; double d; Project(px, py, pz, out sx, out sy, out d);
                Items.Add(new MapItem { Kind = MapKind.Player, Index = -1, X = sx, Y = sy, R = 4f, Depth = double.MaxValue, Rgb = 0xFFFFFF });
            }
            if (haveSun)
            {
                double dx, dy; ProjectDir(sunX, sunY, sunZ, out dx, out dy);
                double l = Math.Sqrt(dx * dx + dy * dy);
                if (l > 0.05) { SunX = (float)(dx / l); SunY = (float)(dy / l); }
            }
            Items.Sort((a, b) => a.Depth.CompareTo(b.Depth));
        }

        // ------------------------------------------------------------ hit testing

        /// <summary>The body nearest a tap, within slop pixels of its edge; moons win ties (smaller target).</summary>
        public bool HitTest(float x, float y, float slop, out MapItem hit)
        {
            hit = default(MapItem); double best = double.MaxValue; bool found = false;
            foreach (var it in Items)
            {
                if (it.Kind == MapKind.Player) continue;
                double dx = it.X - x, dy = it.Y - y;
                double dist = Math.Sqrt(dx * dx + dy * dy) - it.R;
                if (dist > slop) continue;
                double score = dist + (it.Kind == MapKind.Planet ? 1.5 : 0.0);
                if (score < best) { best = score; hit = it; found = true; }
            }
            return found;
        }

        // ------------------------------------------------------------ labels

        /// <summary>
        /// Place labels without collisions, most important first: each tries right, left, above and below its
        /// point, and one with nowhere to go is dropped rather than drawn through another (v2's rule, via v3).
        /// </summary>
        public static List<MapLabel> PlaceLabels(List<KeyValuePair<MapItem, string>> wanted, List<int> rank,
                                                 float charW, float lineH, float w, float h, int max, List<float[]> blocked)
        {
            var order = new List<int>();
            for (int i = 0; i < wanted.Count; i++) order.Add(i);
            order.Sort((a, b) => rank[a] != rank[b] ? rank[a].CompareTo(rank[b]) : a.CompareTo(b));
            var placed = new List<MapLabel>();
            var boxes = new List<float[]>();
            if (blocked != null) boxes.AddRange(blocked);
            foreach (int i in order)
            {
                if (placed.Count >= max) break;
                var it = wanted[i].Key; string text = wanted[i].Value;
                if (string.IsNullOrEmpty(text)) continue;
                float tw = text.Length * charW, th = lineH, gap = it.R + 2f;
                float[][] tries = {
                    new[] { it.X + gap, it.Y - th * 0.5f }, new[] { it.X - gap - tw, it.Y - th * 0.5f },
                    new[] { it.X - tw * 0.5f, it.Y - gap - th }, new[] { it.X - tw * 0.5f, it.Y + gap } };
                foreach (var t in tries)
                {
                    float x0 = t[0], y0 = t[1];
                    if (x0 < 0 || y0 < 0 || x0 + tw > w || y0 + th > h) continue;
                    bool clash = false;
                    foreach (var b in boxes) if (x0 < b[2] && x0 + tw > b[0] && y0 < b[3] && y0 + th > b[1]) { clash = true; break; }
                    if (clash) continue;
                    boxes.Add(new[] { x0, y0, x0 + tw, y0 + th });
                    placed.Add(new MapLabel { X = x0, Y = y0, Text = text, Rgb = it.Rgb });
                    break;
                }
            }
            return placed;
        }
    }
}
