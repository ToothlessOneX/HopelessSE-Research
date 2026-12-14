// A WHOLE PLANET'S RELIEF, FROM OUR OWN GENERATOR, AS A PICTURE.
//
// Phase 2 of the galaxy map (2026-09-21): once you have visited a body, the map
// can show you all of it -- not just the patch under your feet -- as a shaded,
// coloured globe you can turn. Nothing here is guessed at. The heights are
// Terrain.ShapedHeightAt: the very numbers Heightmaps.Generate quantises into
// the cubemap the game builds the planet from, with the same seed, the same
// climate and the same donor shaping. The sea is drawn where Water Mod's sea
// is put (Plugin/Water.cs RadiusFraction), and only for the kinds it puts
// there. The hill span is Worlds.cs's. So a coastline on the map is the
// coastline you will find.
//
// ENGINE-FREE ON PURPOSE. The globe is sampled on a background thread and
// rendered into an RGBA byte array; getting those bytes onto a screen is
// Plugin/MapTextures.cs's business. That keeps everything that can be wrong
// about the picture -- which way is north, where the sea is, whether a
// longitude seam shows -- inside tools/Map.cs's reach.
//
// FRAME. Directions are planet-local, +Y the north pole, and
//     dir(lon, lat) = (cos lat sin lon, sin lat, cos lat cos lon)
// so lon 0 faces +Z and lon +90 faces +X. Planets are spawned unrotated, so
// planet-local is world-aligned.
using System;

namespace HopelessGalaxies.Core
{
    public sealed class Globe
    {
        public const int DefaultLon = 256, DefaultLat = 128;

        public int LonN, LatN;
        /// <summary>Shaped height 0..1 per cell; row j = 0 is the southernmost band.</summary>
        public float[] H;
        /// <summary>Shaded colour per cell, 0xRRGGBB, ready to be looked up.</summary>
        public int[] Rgb;
        public double MinH, MaxH;
        /// <summary>The sea surface in the same 0..1 units, or -1 for no sea.</summary>
        public double SeaH = -1;
        public int SeaKind;                 // 0 none, 1 water, 2 methane, 3 lava (Water.Kind order)
        public double RadiusM;
        /// <summary>Metres of radius per unit of H: radius * (hillMax - hillMin).</summary>
        public double MetresPerUnit;
        public double SeaFraction;
        public long BuildMs;

        /// <summary>Vertical exaggeration of the hillshade. The globe is a few hundred pixels across; true slopes would not show.</summary>
        public static double Exaggeration = 6.0;

        // ------------------------------------------------------------ hills

        /// <summary>
        /// The hill span Worlds.cs gives a synthesized body:
        ///     float span = (float)(0.03 + 0.09 * c.Relief);
        ///     def.HillParams = new SerializableRange(-span * 0.35f, span);
        /// Copied, not shared, because Worlds.cs is engine code this file cannot
        /// see; tools/Map.cs reads Worlds.cs's source and fails if the two drift.
        /// </summary>
        public static float HillSpan(Climate c) { return (float)(0.03 + 0.09 * c.Relief); }
        public static float HillMin(Climate c) { return -HillSpan(c) * 0.35f; }
        public static float HillMax(Climate c) { return HillSpan(c); }

        /// <summary>Where a sea at Water Mod radius fraction f sits in 0..1 height units.</summary>
        public static double SeaHeight(double radiusFraction, double hillMin, double hillMax)
        {
            double span = hillMax - hillMin;
            if (span <= 0) return -1;
            return (radiusFraction - 1.0) * (1.0 + hillMin) / span;
        }

        public static void Direction(double lon, double lat, out double x, out double y, out double z)
        {
            double cl = Math.Cos(lat);
            x = cl * Math.Sin(lon); y = Math.Sin(lat); z = cl * Math.Cos(lon);
        }

        public static double LonOf(int i, int lonN) { return i * 2.0 * Math.PI / lonN; }
        public static double LatOf(int j, int latN) { return -Math.PI / 2 + (j + 0.5) * Math.PI / latN; }

        // ------------------------------------------------------------ build

        /// <summary>
        /// Sample a body. terrain must be CALIBRATED (CalibrateRange), as for
        /// Face(). seaH &lt; 0 for no sea. Safe off the game thread: it touches
        /// nothing but its own arrays and a read-only Terrain.
        /// </summary>
        public static Globe Build(Terrain terrain, double radiusM, double hillMin, double hillMax,
                                  double seaH, int seaKind, int landRgb, int lonN, int latN)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var g = new Globe { LonN = lonN, LatN = latN, H = new float[lonN * latN], Rgb = new int[lonN * latN] };
            g.RadiusM = radiusM;
            g.MetresPerUnit = radiusM * (hillMax - hillMin);
            g.SeaKind = seaH >= 0 ? seaKind : 0;
            g.SeaH = g.SeaKind != 0 ? seaH : -1;
            double lo = double.MaxValue, hi = double.MinValue;
            for (int j = 0; j < latN; j++)
            {
                double lat = LatOf(j, latN);
                for (int i = 0; i < lonN; i++)
                {
                    double x, y, z;
                    Direction(LonOf(i, lonN), lat, out x, out y, out z);
                    double h = terrain.ShapedHeightAt(new V3(x, y, z));
                    g.H[j * lonN + i] = (float)h;
                    if (h < lo) lo = h;
                    if (h > hi) hi = h;
                }
            }
            g.MinH = lo; g.MaxH = hi;
            g.Paint(landRgb);
            g.BuildMs = sw.ElapsedMilliseconds;
            return g;
        }

        /// <summary>
        /// Same globe, from a FINISHED HEIGHTMAP CUBEMAP instead of a Terrain.
        ///
        /// This is the base-game path. A Keen or modded planet is not generated by
        /// us, so there is no Terrain to ask -- Heightmaps samples the planet's own
        /// shape through MyPlanet.GetClosestSurfacePointLocal into six ushort faces
        /// and this reads them. The faces are already normalised 0..1 across the
        /// planet's inner-to-outer radius, which is exactly what ShapedHeightAt
        /// returns for a generated body, so EVERYTHING DOWNSTREAM IS UNCHANGED:
        /// Paint, At, Wet, MetresAbove, Render and Sample cannot tell which source
        /// filled H and do not need to.
        ///
        /// It goes BESIDE Build(Terrain,...), not instead of it. Bodies we generate
        /// still take the Terrain path; a body with no live planet entity still has
        /// to be generated to be drawn at all.
        ///
        /// Safe off the game thread: it touches nothing but its own arrays and the
        /// ushort faces, which are finished and never written again. The SAMPLING
        /// is the part that must stay on the game thread, and that is in Heightmaps.
        /// </summary>
        public static Globe BuildFromHeightmap(ushort[][] faces, int size,
                                               double radiusM, double hillMin, double hillMax,
                                               double seaH, int seaKind, int landRgb,
                                               int lonN, int latN)
        {
            if (faces == null || size <= 0) return null;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var g = new Globe { LonN = lonN, LatN = latN, H = new float[lonN * latN], Rgb = new int[lonN * latN] };
            g.RadiusM = radiusM;
            g.MetresPerUnit = radiusM * (hillMax - hillMin);
            g.SeaKind = seaH >= 0 ? seaKind : 0;
            g.SeaH = g.SeaKind != 0 ? seaH : -1;
            double lo = double.MaxValue, hi = double.MinValue;
            for (int j = 0; j < latN; j++)
            {
                double lat = LatOf(j, latN);
                for (int i = 0; i < lonN; i++)
                {
                    double x, y, z;
                    Direction(LonOf(i, lonN), lat, out x, out y, out z);
                    double h = HopelessGalaxies.Map.Heightmaps.HeightAt(faces, size, new V3(x, y, z));
                    g.H[j * lonN + i] = (float)h;
                    if (h < lo) lo = h;
                    if (h > hi) hi = h;
                }
            }
            g.MinH = lo; g.MaxH = hi;
            g.Paint(landRgb);
            g.BuildMs = sw.ElapsedMilliseconds;
            return g;
        }

        public double At(int i, int j)
        {
            i %= LonN; if (i < 0) i += LonN;
            if (j < 0) j = 0; else if (j >= LatN) j = LatN - 1;
            return H[j * LonN + i];
        }

        /// <summary>True where the sea covers this cell.</summary>
        public bool Wet(int i, int j) { return SeaH >= 0 && At(i, j) < SeaH; }

        /// <summary>Height above the sea (or above the lowest ground, with no sea), metres.</summary>
        public double MetresAbove(double h) { return (h - (SeaH >= 0 ? SeaH : MinH)) * MetresPerUnit; }

        void Paint(int landRgb)
        {
            double baseH = SeaH >= 0 ? Math.Max(SeaH, MinH) : MinH;
            double top = Math.Max(MaxH, baseH + 1e-6);
            double dlon = 2 * Math.PI / LonN, dlat = Math.PI / LatN;
            // Light from the north-west, 45 degrees up: the cartographer's convention.
            const double Lx = -0.5, Ly = 0.5, Lz = 0.70710678;
            int wet = 0;
            for (int j = 0; j < LatN; j++)
            {
                double lat = LatOf(j, LatN);
                double dx = Math.Max(RadiusM * Math.Cos(lat) * dlon, RadiusM * dlat * 0.25);
                double dy = RadiusM * dlat;
                for (int i = 0; i < LonN; i++)
                {
                    double h = At(i, j);
                    int k = j * LonN + i;
                    if (SeaH >= 0 && h < SeaH)
                    {
                        wet++;
                        double depth = (SeaH - h) / Math.Max(1e-6, SeaH - MinH);   // 0 at the shore
                        Rgb[k] = Lerp(SeaShallow(SeaKind), SeaDeep(SeaKind), Math.Sqrt(Clamp01(depth)));
                        continue;
                    }
                    double t = Clamp01((h - baseH) / (top - baseH));
                    int col = Lerp(Scale(landRgb, 0.55), Scale(landRgb, 1.10), Math.Min(1.0, t * 1.25));
                    if (t > 0.82) col = Lerp(col, 0xE8E4DC, (t - 0.82) / 0.18 * 0.6);     // the peaks pale out
                    double p = (At(i + 1, j) - At(i - 1, j)) * MetresPerUnit / (2 * dx) * Exaggeration;
                    double q = (At(i, j + 1) - At(i, j - 1)) * MetresPerUnit / (2 * dy) * Exaggeration;
                    double nl = Math.Sqrt(p * p + q * q + 1);
                    double shade = (-p * Lx - q * Ly + Lz) / nl;           // n = (-p, -q, 1)/|n|
                    double f = Clamp(shade / Lz, 0.45, 1.35);             // flat ground = 1
                    Rgb[k] = Scale(col, f);
                }
            }
            SeaFraction = (double)wet / (LonN * LatN);
        }

        // ------------------------------------------------------------ render

        /// <summary>
        /// Draw the globe seen from longitude yaw and latitude tilt (radians),
        /// orthographic, north up, into size x size RGBA pixels (R,G,B,A per
        /// pixel, row 0 at the top). Outside the disc is transparent.
        /// </summary>
        public void Render(byte[] rgba, int size, double yaw, double tilt) { Render(rgba, size, yaw, tilt, true); }

        /// <summary>
        /// As above; lit = false leaves out the fixed upper-left light and keeps
        /// only a gentle limb darkening -- for the map's small body icons, which
        /// take their day and night sides from where their own star is.
        /// </summary>
        public void Render(byte[] rgba, int size, double yaw, double tilt, bool lit)
        {
            double r = size * 0.5 - 1.0, c = size * 0.5;
            double ct = Math.Cos(tilt), st = Math.Sin(tilt), cy = Math.Cos(yaw), sy = Math.Sin(yaw);
            double lx = -0.45, ly = 0.55, lz = 0.70; double ll = Math.Sqrt(lx * lx + ly * ly + lz * lz); lx /= ll; ly /= ll; lz /= ll;
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    int o = (py * size + px) * 4;
                    double x = (px + 0.5 - c) / r, y = -(py + 0.5 - c) / r;
                    double d2 = x * x + y * y;
                    if (d2 > 1.0 + 2.0 / r) { rgba[o] = rgba[o + 1] = rgba[o + 2] = rgba[o + 3] = 0; continue; }
                    double z = d2 < 1.0 ? Math.Sqrt(1.0 - d2) : 0.0;
                    double bx, by, bz;
                    ToBody(x, y, z, ct, st, cy, sy, out bx, out by, out bz);
                    int col = Sample(Math.Atan2(bx, bz), Math.Asin(Math.Max(-1, Math.Min(1, by))));
                    if (lit) col = Scale(col, 0.42 + 0.62 * Math.Max(0.0, x * lx + y * ly + z * lz));
                    else col = Scale(col, 0.80 + 0.25 * z);
                    double edge = Clamp01((1.0 - Math.Sqrt(d2)) * r + 0.5);            // one pixel of antialias at the rim
                    rgba[o] = (byte)((col >> 16) & 255); rgba[o + 1] = (byte)((col >> 8) & 255); rgba[o + 2] = (byte)(col & 255);
                    rgba[o + 3] = (byte)(255 * edge);
                }
            }
        }

        /// <summary>View space (x right, y up, z toward the viewer) to planet-local, for a camera over (yaw, tilt).</summary>
        public static void ToBody(double x, double y, double z, double ct, double st, double cy, double sy,
                                  out double bx, out double by, out double bz)
        {
            double y1 = y * ct + z * st, z1 = -y * st + z * ct;       // tilt about X
            bx = x * cy + z1 * sy; by = y1; bz = -x * sy + z1 * cy;   // then yaw about Y
        }

        /// <summary>Bilinear colour at a longitude/latitude, wrapping in longitude.</summary>
        public int Sample(double lon, double lat)
        {
            double fi = lon / (2 * Math.PI) * LonN;
            double fj = (lat + Math.PI / 2) / Math.PI * LatN - 0.5;
            int i0 = (int)Math.Floor(fi), j0 = (int)Math.Floor(fj);
            double ti = fi - i0, tj = fj - j0;
            int a = Cell(i0, j0), b = Cell(i0 + 1, j0), c = Cell(i0, j0 + 1), d = Cell(i0 + 1, j0 + 1);
            return Lerp(Lerp(a, b, ti), Lerp(c, d, ti), tj);
        }

        int Cell(int i, int j)
        {
            i %= LonN; if (i < 0) i += LonN;
            if (j < 0) j = 0; else if (j >= LatN) j = LatN - 1;
            return Rgb[j * LonN + i];
        }

        // ------------------------------------------------------------ colour

        static int SeaShallow(int kind) { return kind == 2 ? 0xB08A52 : kind == 3 ? 0xF06A1E : 0x3C7DBE; }
        static int SeaDeep(int kind) { return kind == 2 ? 0x6A4A26 : kind == 3 ? 0x6E1606 : 0x12325E; }

        public static int Lerp(int a, int b, double t)
        {
            t = Clamp01(t);
            int r = (int)(((a >> 16) & 255) + ((((b >> 16) & 255) - ((a >> 16) & 255)) * t));
            int g = (int)(((a >> 8) & 255) + ((((b >> 8) & 255) - ((a >> 8) & 255)) * t));
            int bl = (int)((a & 255) + (((b & 255) - (a & 255)) * t));
            return (r << 16) | (g << 8) | bl;
        }

        public static int Scale(int rgb, double f)
        {
            int r = Math.Min(255, (int)(((rgb >> 16) & 255) * f));
            int g = Math.Min(255, (int)(((rgb >> 8) & 255) * f));
            int b = Math.Min(255, (int)((rgb & 255) * f));
            return (r << 16) | (g << 8) | b;
        }

        static double Clamp01(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
        static double Clamp(double v, double lo, double hi) { return v < lo ? lo : v > hi ? hi : v; }
    }
}
