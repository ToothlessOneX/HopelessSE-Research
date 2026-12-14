// THE GALAXY MAP, AS ARITHMETIC.
//
// ProceduralSystems v2 had a system map on an LCD, and its best idea was the
// split: all the projection, zoom, hit testing and label placement lived in a
// class that named no game type (SystemMapView), so an offline test could hold
// it to account, and the LCD script that drew it stayed thin enough to read.
// That technique is taken from v2 and built on here; the code is v3's own,
// because v3's world is a different shape:
//
//   * v2 drew one system, top down. v3 has 125 systems on a cube lattice, five
//     deep. Seen from straight above, five stars sit on every point and the
//     galaxy reads as a 5x5 grid. So this is a 3D view: the camera has a YAW
//     (turn about the vertical) and a PITCH (how far above the plane it looks
//     down from; 90 degrees is v2's top-down view). Orbits lie in the XZ plane,
//     so under any yaw and pitch a circular orbit projects to an ellipse whose
//     axes are the screen's -- which is what lets a circle sprite, stretched,
//     draw it. No rotated ellipse is ever needed.
//
//   * ZOOM IS CONTINUOUS FROM GALAXY TO SYSTEM, like No Man's Sky. There is no
//     "galaxy mode" and "system mode", only metres per pixel. A system is drawn
//     as a star until it is big enough on the glass to hold its orbits
//     (DetailPixels); then, if it has been discovered, its planets and moons
//     appear around it. An undiscovered system stays a star at every zoom: the
//     star is visible across the galaxy, what orbits it is not.
//
// Nothing in here reads the game. The LCD script (Plugin/MapScript.cs) hands it
// a screen size and a discovery record, asks it for a frame, and draws the
// sprites it describes.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public enum MapKind { Star, Planet, Moon, Player }

    /// <summary>One thing to draw, in surface pixels.</summary>
    public struct MapItem
    {
        public MapKind Kind;
        public int Index;          // star index, or body (catalogue) index; -1 for the player
        public float X, Y, R;      // centre and radius, pixels
        public double Depth;       // larger is nearer the viewer; draw ascending
        public int Rgb;            // 0xRRGGBB
        public bool Known;         // discovered (stars) -- undiscovered stars draw dim
        public bool Current;       // the system you are in / nearest to
    }

    /// <summary>One orbit, as an axis-aligned ellipse in pixels.</summary>
    public struct MapOrbit
    {
        public float X, Y, Rx, Ry;
        public bool Moon;
        public double Depth;
    }

    /// <summary>One label, already placed.</summary>
    public struct MapLabel
    {
        public float X, Y;         // top-left, pixels
        public string Text;
        public int Rgb;
        public float Scale;
    }

    public sealed class GalaxyView
    {
        // ------------------------------------------------------------ the world
        List<Star> m_stars;
        List<Body> m_bodies;
        List<int>[] m_bySystem;
        double[] m_extent;          // per system: outermost reach from the star, metres
        double m_galMinX, m_galMaxX, m_galMinY, m_galMaxY, m_galMinZ, m_galMaxZ;

        public int StarCount { get { return m_stars == null ? 0 : m_stars.Count; } }
        public List<Star> Stars { get { return m_stars; } }
        public List<Body> Bodies { get { return m_bodies; } }

        public void SetWorld(List<Star> stars, List<Body> bodies)
        {
            m_stars = stars; m_bodies = bodies;
            int n = stars == null ? 0 : stars.Count;
            m_bySystem = new List<int>[n];
            m_extent = new double[n];
            for (int i = 0; i < n; i++) m_bySystem[i] = new List<int>();
            if (bodies != null)
                for (int b = 0; b < bodies.Count; b++)
                {
                    int s = bodies[b].System;
                    if (s < 0 || s >= n) continue;
                    m_bySystem[s].Add(b);
                    double dx = bodies[b].X - stars[s].X, dz = bodies[b].Z - stars[s].Z, dy = bodies[b].Y - stars[s].Y;
                    double reach = Math.Sqrt(dx * dx + dy * dy + dz * dz) + bodies[b].Radius;
                    if (reach > m_extent[s]) m_extent[s] = reach;
                }
            m_galMinX = m_galMinY = m_galMinZ = double.MaxValue;
            m_galMaxX = m_galMaxY = m_galMaxZ = double.MinValue;
            for (int i = 0; i < n; i++)
            {
                if (m_extent[i] <= 0) m_extent[i] = 100000;          // a system with nothing in it still has a size
                var s = stars[i];
                m_galMinX = Math.Min(m_galMinX, s.X); m_galMaxX = Math.Max(m_galMaxX, s.X);
                m_galMinY = Math.Min(m_galMinY, s.Y); m_galMaxY = Math.Max(m_galMaxY, s.Y);
                m_galMinZ = Math.Min(m_galMinZ, s.Z); m_galMaxZ = Math.Max(m_galMaxZ, s.Z);
            }
        }

        public double Extent(int system) { return m_extent[system]; }
        public List<int> BodiesOf(int system) { return m_bySystem[system]; }

        // ------------------------------------------------------------ the camera
        public double FX, FY, FZ;          // focus, world metres
        public double Mpp = 1e5;           // metres per pixel
        public double Yaw = 0.52;          // radians about +Y
        public double Pitch = 0.61;        // radians above the plane; pi/2 = straight down
        public float W = 512, H = 512;     // map area, pixels

        public double MinMpp = 20;         // a 48 km world is ~2400 px across: close enough
        public double MaxMpp = 1e7;

        public const double MinPitch = 0.17;   // ~10 degrees: flatter and the lattice folds onto itself
        public const double MaxPitch = Math.PI / 2;

        double m_cy, m_sy, m_cp, m_sp;      // cached trig

        void Trig()
        {
            if (Pitch < MinPitch) Pitch = MinPitch;
            if (Pitch > MaxPitch) Pitch = MaxPitch;
            m_cy = Math.Cos(Yaw); m_sy = Math.Sin(Yaw);
            m_cp = Math.Cos(Pitch); m_sp = Math.Sin(Pitch);
        }

        /// <summary>
        /// World to screen. x right, y DOWN. At pitch 90 and yaw 0 this is v2's
        /// convention exactly: +X right, +Z down, so the map agrees with the GPS
        /// list and the F11 view. Depth is larger for things nearer the viewer.
        /// </summary>
        public void Project(double x, double y, double z, out float sx, out float sy, out double depth)
        {
            double rx = x - FX, ry = y - FY, rz = z - FZ;
            double x1 = rx * m_cy - rz * m_sy;
            double z1 = rx * m_sy + rz * m_cy;
            sx = W * 0.5f + (float)(x1 / Mpp);
            sy = H * 0.5f + (float)((z1 * m_sp - ry * m_cp) / Mpp);
            depth = z1 * m_cp + ry * m_sp;        // toward the camera is positive (f = d x r, see ScreenAxes)
        }

        /// <summary>The world direction of one screen pixel right, and one pixel down, on the focal plane.</summary>
        void ScreenAxes(out double rx, out double ry, out double rz, out double dx, out double dy, out double dz)
        {
            rx = m_cy; ry = 0; rz = -m_sy;                       // x1 = r . R
            dx = m_sy * m_sp; dy = -m_cp; dz = m_cy * m_sp;      // screen-down = d . R
        }

        public void PanByPixels(float dxPx, float dyPx)
        {
            Trig();
            double rx, ry, rz, ux, uy, uz; ScreenAxes(out rx, out ry, out rz, out ux, out uy, out uz);
            FX -= (dxPx * rx + dyPx * ux) * Mpp;
            FY -= (dxPx * ry + dyPx * uy) * Mpp;
            FZ -= (dxPx * rz + dyPx * uz) * Mpp;
        }

        /// <summary>
        /// Zoom about a fixed point on the glass. The thing under the finger stays
        /// under the finger -- zooming about the middle instead is the classic
        /// mistake, and on a touch screen it feels broken (v2's note, kept).
        /// </summary>
        public void ZoomAt(double factor, float ax, float ay)
        {
            if (factor <= 0) return;
            Trig();
            double next = Mpp * factor;
            if (next < MinMpp) next = MinMpp;
            if (next > MaxMpp) next = MaxMpp;
            double ox = ax - W * 0.5, oy = ay - H * 0.5;
            double k = Mpp - next;                   // how far the anchor's world point must come toward it
            double rx, ry, rz, ux, uy, uz; ScreenAxes(out rx, out ry, out rz, out ux, out uy, out uz);
            FX += (ox * rx + oy * ux) * k;
            FY += (ox * ry + oy * uy) * k;
            FZ += (ox * rz + oy * uz) * k;
            Mpp = next;
        }

        public void Rotate(double dYaw, double dPitch)
        {
            Yaw += dYaw;
            if (Yaw > Math.PI) Yaw -= 2 * Math.PI;
            if (Yaw < -Math.PI) Yaw += 2 * Math.PI;
            Pitch += dPitch;
            Trig();
        }

        // ------------------------------------------------------------ framing

        /// <summary>The whole galaxy on the glass, with a margin.</summary>
        public void FitGalaxy()
        {
            FX = (m_galMinX + m_galMaxX) * 0.5; FY = (m_galMinY + m_galMaxY) * 0.5; FZ = (m_galMinZ + m_galMaxZ) * 0.5;
            Mpp = 1; Trig();
            // Project the eight corners at 1 m/px and scale to fit.
            double maxX = 1, maxY = 1;
            for (int c = 0; c < 8; c++)
            {
                double x = (c & 1) != 0 ? m_galMaxX : m_galMinX, y = (c & 2) != 0 ? m_galMaxY : m_galMinY, z = (c & 4) != 0 ? m_galMaxZ : m_galMinZ;
                float sx, sy; double d; Project(x, y, z, out sx, out sy, out d);
                maxX = Math.Max(maxX, Math.Abs(sx - W * 0.5)); maxY = Math.Max(maxY, Math.Abs(sy - H * 0.5));
            }
            double fit = Math.Max(maxX / (W * 0.5 * 0.88), maxY / (H * 0.5 * 0.88));
            Mpp = Math.Max(MinMpp, fit);
            MaxMpp = Math.Max(Mpp * 3, MinMpp * 10);
        }

        /// <summary>One system filling the glass: its star in the middle, its outermost body in view.</summary>
        public void FitSystem(int s)
        {
            if (m_stars == null || s < 0 || s >= m_stars.Count) return;
            var st = m_stars[s];
            FX = st.X; FY = st.Y; FZ = st.Z;
            Trig();
            // A system is a tilted disc: its width is its extent, its height the
            // extent times sin(pitch). Iconic (the LCD map) fits both, so a wide
            // screen is used; otherwise the square fit the gates were written for.
            double half = Math.Min(W, H) * 0.5 * 0.88;
            if (Iconic) half = Math.Min(W * 0.5 * 0.86, H * 0.5 * 0.80 / Math.Max(0.35, Math.Sin(Pitch)));
            Mpp = Math.Max(MinMpp, m_extent[s] / Math.Max(1.0, half));
        }

        /// <summary>Metres per pixel at which system s would be drawn in detail.</summary>
        public double DetailMpp(int s) { return m_extent[s] / DetailPixels; }

        // ------------------------------------------------------------ building a frame

        /// <summary>A system's reach must be this many pixels before its planets are drawn.</summary>
        public float DetailPixels = 40f;
        public float StarMinPx = 1.6f, StarMaxPx = 3.4f;
        public float MinBodyPx = 3f, MinMoonPx = 2f;
        public float MinOrbitPx = 4f;

        /// <summary>
        /// Draw bodies as readable icons rather than to scale (the LCD map sets
        /// this). To scale, a 90 km world 800 km from its star is a speck: every
        /// finished star map (Starfield's, Stellaris') exaggerates. Planets get
        /// 5..12 px by radius, moons 3..6, a star in a system view 9..14 by class;
        /// never smaller than true size, and hit testing uses the same radius.
        /// </summary>
        public bool Iconic;

        public static float IconRadius(bool moon, double radiusMetres)
        {
            double t = (radiusMetres / 1000.0 - (moon ? 5.0 : 30.0)) / (moon ? 30.0 : 90.0);
            if (t < 0) t = 0; if (t > 1) t = 1;
            return moon ? (float)(3.0 + 3.0 * t) : (float)(6.0 + 7.0 * t);
        }

        public readonly List<MapItem> Items = new List<MapItem>();
        public readonly List<MapOrbit> Orbits = new List<MapOrbit>();

        /// <summary>
        /// Build the frame. known(s) says whether system s has been discovered;
        /// bodyRgb(b) colours a body. current is the system the player is in (-1 none).
        /// </summary>
        public void Build(Func<int, bool> known, Func<int, int> bodyRgb, int current,
                          bool havePlayer, double px, double py, double pz)
        {
            Items.Clear(); Orbits.Clear();
            if (m_stars == null) return;
            Trig();
            float margin = 24f;
            for (int s = 0; s < m_stars.Count; s++)
            {
                var st = m_stars[s];
                float sx, sy; double d;
                Project(st.X, st.Y, st.Z, out sx, out sy, out d);
                bool isKnown = known != null && known(s);
                double sysPx = m_extent[s] / Mpp;
                if (sx < -sysPx - margin || sx > W + sysPx + margin || sy < -sysPx - margin || sy > H + sysPx + margin) continue;

                float starR = StarMinPx + (StarMaxPx - StarMinPx) * (st.Class / 5f);
                if (sysPx >= DetailPixels) starR = Math.Max(starR, Iconic && isKnown ? 12f + 2f * st.Class : 4f);
                Items.Add(new MapItem { Kind = MapKind.Star, Index = s, X = sx, Y = sy, R = starR, Depth = d,
                                        Rgb = BodyKind.StarRgb(st.Class), Known = isKnown, Current = s == current });

                // FOG: an undiscovered system never shows what orbits it, at any zoom.
                if (!isKnown || sysPx < DetailPixels || m_bodies == null) continue;

                foreach (int b in m_bySystem[s])
                {
                    var bd = m_bodies[b];
                    // Orbit centre: the star for a planet, the parent for a moon.
                    double cx = st.X, cy = st.Y, cz = st.Z;
                    if (bd.IsMoon && bd.Parent >= 0 && bd.Parent < m_bodies.Count)
                    { cx = m_bodies[bd.Parent].X; cy = m_bodies[bd.Parent].Y; cz = m_bodies[bd.Parent].Z; }
                    double ox = bd.X - cx, oz = bd.Z - cz;
                    double r = Math.Sqrt(ox * ox + oz * oz);
                    float ocx, ocy; double od;
                    Project(cx, cy, cz, out ocx, out ocy, out od);
                    float rx = (float)(r / Mpp), ry = (float)(r * m_sp / Mpp);
                    if (rx >= MinOrbitPx && !(bd.IsMoon && rx < MinOrbitPx * 2))
                        Orbits.Add(new MapOrbit { X = ocx, Y = ocy, Rx = rx, Ry = ry, Moon = bd.IsMoon, Depth = od });

                    float bx, by; double bdp;
                    Project(bd.X, bd.Y, bd.Z, out bx, out by, out bdp);
                    float br = (float)(bd.Radius / Mpp);
                    br = Math.Max(br, Iconic ? IconRadius(bd.IsMoon, bd.Radius) : bd.IsMoon ? MinMoonPx : MinBodyPx);
                    if (bx < -br - margin || bx > W + br + margin || by < -br - margin || by > H + br + margin) continue;
                    Items.Add(new MapItem { Kind = bd.IsMoon ? MapKind.Moon : MapKind.Planet, Index = b, X = bx, Y = by, R = br,
                                            Depth = bdp, Rgb = bodyRgb != null ? bodyRgb(b) : 0xCCCCCC, Known = true, Current = s == current });
                }
            }
            if (havePlayer)
            {
                float sx, sy; double d; Project(px, py, pz, out sx, out sy, out d);
                Items.Add(new MapItem { Kind = MapKind.Player, Index = -1, X = sx, Y = sy, R = 4f, Depth = double.MaxValue, Rgb = 0xFFFFFF, Known = true });
            }
            Items.Sort((a, b) => a.Depth.CompareTo(b.Depth));
            Orbits.Sort((a, b) => b.Rx.CompareTo(a.Rx));        // outermost first: rings are disc-minus-disc
        }

        // ------------------------------------------------------------ hit testing

        /// <summary>
        /// The item nearest a tap, within slop pixels of its edge. Bodies win over
        /// the star they orbit when both are under the finger, because a body is
        /// the smaller and more deliberate target.
        /// </summary>
        public bool HitTest(float x, float y, float slop, out MapItem hit)
        {
            hit = default(MapItem);
            double best = double.MaxValue; bool found = false;
            foreach (var it in Items)
            {
                if (it.Kind == MapKind.Player) continue;
                double dx = it.X - x, dy = it.Y - y;
                double dist = Math.Sqrt(dx * dx + dy * dy) - it.R;
                if (dist > slop) continue;
                double score = dist + (it.Kind == MapKind.Star ? 3.0 : 0.0);
                if (score < best) { best = score; hit = it; found = true; }
            }
            return found;
        }

        // ------------------------------------------------------------ labels

        /// <summary>
        /// Place labels without collisions, most important first.
        ///
        /// Queued and placed together rather than drawn on sight, so labels can
        /// see each other -- v2 learned this when "Primary" and the player's own
        /// name came out as one smear. Each candidate tries right, left, above
        /// and below its point; a label with nowhere to go is dropped rather
        /// than drawn through another.
        /// </summary>
        public static List<MapLabel> PlaceLabels(List<KeyValuePair<MapItem, string>> wanted, List<int> rank,
                                                 float charW, float lineH, float w, float h, int max)
        {
            var order = new List<int>();
            for (int i = 0; i < wanted.Count; i++) order.Add(i);
            order.Sort((a, b) => rank[a] != rank[b] ? rank[a].CompareTo(rank[b]) : a.CompareTo(b));
            var placed = new List<MapLabel>();
            var boxes = new List<float[]>();
            foreach (int i in order)
            {
                if (placed.Count >= max) break;
                var it = wanted[i].Key; string text = wanted[i].Value;
                if (string.IsNullOrEmpty(text)) continue;
                float tw = text.Length * charW, th = lineH;
                float gap = it.R + 2f;
                float[][] tries = {
                    new[] { it.X + gap, it.Y - th * 0.5f },
                    new[] { it.X - gap - tw, it.Y - th * 0.5f },
                    new[] { it.X - tw * 0.5f, it.Y - gap - th },
                    new[] { it.X - tw * 0.5f, it.Y + gap } };
                foreach (var t in tries)
                {
                    float x0 = t[0], y0 = t[1];
                    if (x0 < 0 || y0 < 0 || x0 + tw > w || y0 + th > h) continue;
                    bool clash = false;
                    foreach (var b in boxes)
                        if (x0 < b[2] && x0 + tw > b[0] && y0 < b[3] && y0 + th > b[1]) { clash = true; break; }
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
