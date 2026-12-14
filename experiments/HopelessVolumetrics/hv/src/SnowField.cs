// WHERE THE SNOW IS, PLANET-WIDE, WITHOUT ASKING THE ENGINE ANYTHING.
//
// Snowpack.Step is a column: one square metre of ground, one hour at a time.
// This is the planet's worth of those columns - a cube map of them, stepped
// from the climatology the model has already cached, written to disk, and read
// back in milliseconds on every later visit.
//
// WHY A CUBE MAP AND NOT A LAT-LON GRID. The same reason HeightField uses one:
// a lat-lon grid crowds its samples into the poles, which is exactly where
// snow lives. The addressing is HeightField's own Direction and Face, so the
// snow and the terrain are indexed the same way and a texel of one lines up
// with a texel of the other.
//
// WHY TWO ELEVATION BANDS PER TEXEL. The snow line is the most visible thing
// about mountain snow: bare valley, white summit, a sharp edge between them
// that moves through the season. A single pack per texel cannot have one - at
// 400 m per texel a mountain and its valley share a cell, and the cell is
// either all white or all bare, which looks like a bug and is one.
//
// So each texel carries TWO packs, one at the texel's own mean elevation and
// one a kilometre above it, each stepped with its own temperature off the
// lapse rate. A sample between them interpolates; above the upper band it
// extrapolates along the same gradient. That gives a snow line that sits at
// the right height, moves when the weather moves it, and costs one extra
// array.
//
// COST. At 64 texels a face: 6 * 64 * 64 * 2 = 49,152 columns, 32 bytes each,
// 1.5 MB in memory and rather less on disk. Stepping all of them for an hour
// is 49,152 calls to Snowpack.Step, which is microseconds. Stepping a whole
// year is 8,760 of those, which is why it is done once and cached.

using System;

namespace HopelessVolumetrics
{
    /// <summary>What the forcing at one column looks like for one hour. The
    /// field does not compute any of this - the climatology does - and that
    /// separation is what lets the whole year be run offline.</summary>
    public struct SnowForcing
    {
        public double SnowfallMmPerHour;
        public double RainMmPerHour;
        public double SurfaceTempC;
        public double AirTempC;
        public double Rh;
        public double WindMs;
        public double NetRadiationWPerM2;
        public double SensibleWPerM2;
    }

    /// <summary>A planet's snow, as two elevation bands of Snowpack columns on
    /// a cube map.</summary>
    public class SnowField
    {
        public const string Kind = "snowfield.v1";

        /// <summary>How far above a texel's own ground the upper band sits, m.
        /// A kilometre is about 6.5 K of lapse rate, which is the difference
        /// between a valley that rains and a summit that snows.</summary>
        public const double BandSpacingM = 1000.0;

        public int Size;
        public double RadiusM;

        /// <summary>face * 2 + band, each Size*Size, row major in v.</summary>
        public SnowState[][] Packs;

        /// <summary>The ground elevation each lower band was stepped at, so a
        /// sample can tell where it sits between the bands. Same
        /// indexing.</summary>
        public float[][] GroundM;

        /// <summary>What left each column in the last stepped hour, mm. This
        /// is the hydrology's inflow and nothing else reads it.</summary>
        public float[][] OutflowMm;

        public double HoursStepped;

        public SnowField(int size, double radiusM)
        {
            Size = Math.Max(size, 2);
            RadiusM = radiusM;
            int n = Size * Size;
            Packs = new SnowState[12][];
            GroundM = new float[12][];
            OutflowMm = new float[12][];
            for (int i = 0; i < 12; i++)
            {
                Packs[i] = new SnowState[n];
                GroundM[i] = new float[n];
                OutflowMm[i] = new float[n];
            }
        }

        static int Slot(int face, int band) { return face * 2 + band; }

        /// <summary>Record the ground height under every texel once, from the
        /// terrain the plugin has already cached. Without this the bands do
        /// not know where they are and a sample cannot place itself.</summary>
        public void SetGround(ITerrain terrain)
        {
            if (terrain == null || !terrain.Ready) return;
            for (int face = 0; face < 6; face++)
                for (int iv = 0; iv < Size; iv++)
                    for (int iu = 0; iu < Size; iu++)
                    {
                        double u = (iu + 0.5) / Size, v = (iv + 0.5) / Size;
                        double x, y, z;
                        HeightField.Direction(face, u, v, out x, out y, out z);
                        // ITerrain speaks latitude and longitude, and this is
                        // the exact inverse of the convention FieldTerrain
                        // uses going the other way: x = cos(lat) cos(lon),
                        // y = sin(lat), z = cos(lat) sin(lon).
                        double n = Math.Sqrt(x * x + y * y + z * z);
                        if (n <= 0.0) continue;
                        double latDeg = Math.Asin(y / n) * 180.0 / Math.PI;
                        double lonRad = Math.Atan2(z, x);
                        float h = (float)terrain.HeightAt(latDeg, lonRad);
                        int i = iv * Size + iu;
                        GroundM[Slot(face, 0)][i] = h;
                        GroundM[Slot(face, 1)][i] = h + (float)BandSpacingM;
                    }
        }

        /// <summary>Step every column one interval. The forcing callback is
        /// handed the direction and the band's elevation and returns what that
        /// column sees; everything else is Snowpack's.</summary>
        public void Step(double hours,
            Func<double, double, double, double, SnowForcing> forcing)
        {
            if (hours <= 0.0 || forcing == null) return;
            for (int face = 0; face < 6; face++)
                for (int band = 0; band < 2; band++)
                {
                    int slot = Slot(face, band);
                    var packs = Packs[slot];
                    var ground = GroundM[slot];
                    var outflow = OutflowMm[slot];
                    for (int iv = 0; iv < Size; iv++)
                        for (int iu = 0; iu < Size; iu++)
                        {
                            double u = (iu + 0.5) / Size;
                            double v = (iv + 0.5) / Size;
                            double x, y, z;
                            HeightField.Direction(face, u, v,
                                out x, out y, out z);
                            int i = iv * Size + iu;
                            SnowForcing f = forcing(x, y, z, ground[i]);
                            var step = Snowpack.Step(ref packs[i],
                                f.SnowfallMmPerHour, f.RainMmPerHour,
                                f.SurfaceTempC, f.AirTempC, f.Rh, f.WindMs,
                                f.NetRadiationWPerM2, f.SensibleWPerM2, hours);
                            outflow[i] = (float)step.OutflowMm;
                        }
                }
            HoursStepped += hours;
        }

        // ---- sampling ------------------------------------------------------

        /// <summary>Bilinear within a band, linear between the bands, and the
        /// gradient continued above the upper one - so a summit above the
        /// upper band still gets more snow than the band itself, instead of
        /// being clamped flat.</summary>
        double Sample(double x, double y, double z, double elevationM,
            Func<SnowState, double> of)
        {
            int face; double u, v;
            HeightField.Face(x, y, z, out face, out u, out v);
            double lo = Band(face, 0, u, v, of);
            double hi = Band(face, 1, u, v, of);
            double g = BandGround(face, u, v);
            double t = (elevationM - g) / BandSpacingM;
            double r = lo + (hi - lo) * t;
            return r > 0.0 ? r : 0.0;
        }

        double Band(int face, int band, double u, double v,
            Func<SnowState, double> of)
        {
            var a = Packs[Slot(face, band)];
            int i0, i1, j0, j1; double fu, fv;
            Weights(u, v, out i0, out i1, out j0, out j1, out fu, out fv);
            double a00 = of(a[j0 * Size + i0]), a10 = of(a[j0 * Size + i1]);
            double a01 = of(a[j1 * Size + i0]), a11 = of(a[j1 * Size + i1]);
            return (a00 * (1 - fu) + a10 * fu) * (1 - fv)
                 + (a01 * (1 - fu) + a11 * fu) * fv;
        }

        double BandGround(int face, double u, double v)
        {
            var a = GroundM[Slot(face, 0)];
            int i0, i1, j0, j1; double fu, fv;
            Weights(u, v, out i0, out i1, out j0, out j1, out fu, out fv);
            return (a[j0 * Size + i0] * (1 - fu) + a[j0 * Size + i1] * fu)
                     * (1 - fv)
                 + (a[j1 * Size + i0] * (1 - fu) + a[j1 * Size + i1] * fu)
                     * fv;
        }

        void Weights(double u, double v, out int i0, out int i1,
            out int j0, out int j1, out double fu, out double fv)
        {
            double su = u * Size - 0.5, sv = v * Size - 0.5;
            i0 = (int)Math.Floor(su); j0 = (int)Math.Floor(sv);
            fu = su - i0; fv = sv - j0;
            i1 = i0 + 1; j1 = j0 + 1;
            if (i0 < 0) i0 = 0; if (j0 < 0) j0 = 0;
            if (i1 > Size - 1) i1 = Size - 1; if (j1 > Size - 1) j1 = Size - 1;
            if (i0 > Size - 1) i0 = Size - 1; if (j0 > Size - 1) j0 = Size - 1;
        }

        /// <summary>Water held as snow at this point, mm. The reservoir.</summary>
        public double SweAt(double x, double y, double z, double elevationM)
        {
            return Sample(x, y, z, elevationM, SweOf);
        }

        /// <summary>How deep it looks, mm. What the renderer wants.</summary>
        public double DepthAt(double x, double y, double z, double elevationM)
        {
            return Sample(x, y, z, elevationM, DepthOf);
        }

        /// <summary>Albedo of the surface here - 0 where there is no snow, so
        /// a caller can blend on it directly.</summary>
        public double AlbedoAt(double x, double y, double z, double elevationM)
        {
            return Sample(x, y, z, elevationM, AlbedoOf);
        }

        static double SweOf(SnowState s) { return s.SweMm; }
        static double DepthOf(SnowState s) { return s.DepthMm; }
        static double AlbedoOf(SnowState s)
        {
            return s.Exists ? Snowpack.Albedo(s.AgeDays, -1.0) : 0.0;
        }

        /// <summary>What left the pack here in the last stepped hour, mm -
        /// Hydro's inflow.</summary>
        public double OutflowAt(double x, double y, double z)
        {
            int face; double u, v;
            HeightField.Face(x, y, z, out face, out u, out v);
            var a = OutflowMm[Slot(face, 0)];
            var b = OutflowMm[Slot(face, 1)];
            int i0, i1, j0, j1; double fu, fv;
            Weights(u, v, out i0, out i1, out j0, out j1, out fu, out fv);
            double lo = (a[j0 * Size + i0] * (1 - fu) + a[j0 * Size + i1] * fu)
                          * (1 - fv)
                      + (a[j1 * Size + i0] * (1 - fu) + a[j1 * Size + i1] * fu)
                          * fv;
            double hi = (b[j0 * Size + i0] * (1 - fu) + b[j0 * Size + i1] * fu)
                          * (1 - fv)
                      + (b[j1 * Size + i0] * (1 - fu) + b[j1 * Size + i1] * fu)
                          * fv;
            return 0.5 * (lo + hi);
        }

        /// <summary>The height at which the pack runs out, m, looking along
        /// this direction - the snow line, which is the number worth printing
        /// on a screen. Returns NaN where there is no snow in either band and
        /// the ground elevation where even the valley is covered.</summary>
        public double SnowLineM(double x, double y, double z)
        {
            int face; double u, v;
            HeightField.Face(x, y, z, out face, out u, out v);
            double lo = Band(face, 0, u, v, SweOf);
            double hi = Band(face, 1, u, v, SweOf);
            double g = BandGround(face, u, v);
            if (hi <= 0.01) return double.NaN;        // nowhere
            if (lo > 0.01) return g;                  // everywhere
            // lo is bare, hi is covered: the line is where SWE reaches zero.
            return g + BandSpacingM * (0.01 - lo) / (hi - lo);
        }

        /// <summary>Total water held as snow over the whole planet, kg - the
        /// number a mass balance is checked against.</summary>
        public double TotalWaterKg()
        {
            double mean = 0.0; int n = 0;
            for (int face = 0; face < 6; face++)
                for (int band = 0; band < 2; band++)
                {
                    var a = Packs[Slot(face, band)];
                    for (int i = 0; i < a.Length; i++) { mean += a[i].SweMm; n++; }
                }
            if (n == 0) return 0.0;
            mean /= n;                                 // mm, area mean
            double area = 4.0 * Math.PI * RadiusM * RadiusM;
            return mean * area;                        // 1 mm = 1 kg/m^2
        }

        // ---- the disk ------------------------------------------------------

        public byte[] ToBytes()
        {
            int n = Size * Size;
            // 4 for the size, 8 each for the radius and the hour count, then
            // four doubles of pack state and two floats per column.
            var b = new byte[20 + 12 * n * (4 * 8 + 4 + 4)];
            int p = 0;
            Store.PutInt(b, ref p, Size);
            Store.PutDouble(b, ref p, RadiusM);
            Store.PutDouble(b, ref p, HoursStepped);
            for (int slot = 0; slot < 12; slot++)
                for (int i = 0; i < n; i++)
                {
                    var s = Packs[slot][i];
                    Store.PutDouble(b, ref p, s.SweMm);
                    Store.PutDouble(b, ref p, s.DensityKgM3);
                    Store.PutDouble(b, ref p, s.AgeDays);
                    Store.PutDouble(b, ref p, s.ColdContentMJ);
                    Store.PutFloat(b, ref p, GroundM[slot][i]);
                    Store.PutFloat(b, ref p, OutflowMm[slot][i]);
                }
            if (p == b.Length) return b;
            var trimmed = new byte[p];
            Array.Copy(b, trimmed, p);
            return trimmed;
        }

        public static SnowField FromBytes(byte[] b)
        {
            if (b == null || b.Length < 20) return null;
            int p = 0;
            int size = Store.GetInt(b, ref p);
            double radius = Store.GetDouble(b, ref p);
            double hours = Store.GetDouble(b, ref p);
            if (size < 2 || size > 4096) return null;
            var f = new SnowField(size, radius);
            f.HoursStepped = hours;
            int n = size * size;
            for (int slot = 0; slot < 12; slot++)
                for (int i = 0; i < n; i++)
                {
                    var s = new SnowState();
                    s.SweMm = Store.GetDouble(b, ref p);
                    s.DensityKgM3 = Store.GetDouble(b, ref p);
                    s.AgeDays = Store.GetDouble(b, ref p);
                    s.ColdContentMJ = Store.GetDouble(b, ref p);
                    f.Packs[slot][i] = s;
                    f.GroundM[slot][i] = Store.GetFloat(b, ref p);
                    f.OutflowMm[slot][i] = Store.GetFloat(b, ref p);
                }
            return f;
        }

        public static long CacheKey(double radiusM, int size, double worldSeed)
        {
            return Store.Key("snow", radiusM, size, worldSeed);
        }
    }
}
