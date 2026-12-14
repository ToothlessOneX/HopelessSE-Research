// THE PLANET'S SHAPE, SAMPLED ONCE AND KEPT.
//
// Orographic rain needs one thing from the ground: how steeply it rises in the
// direction the wind is blowing. Getting that from the engine means probing
// its shape provider, and a probe is not free - the System Map budgets 1,500
// of them a frame and takes seconds to chart a planet. Asking for four of them
// every time the weather is evaluated, at every forecast hour, for five days,
// on every screen, is not a thing to do.
//
// So the planet is sampled ONCE into this table, the table is written to disk,
// and every visit after that reads it back in milliseconds. After that the
// gradient is four array lookups and the engine is never touched again.
//
// A CUBE, NOT A LATITUDE GRID. A latitude-longitude table wastes almost all of
// its texels at the poles and has a singularity at each of them, and a
// singularity is exactly where a gradient would be asked for and come back
// wrong. Six square faces of a cube projected onto the sphere are within about
// 1.5 to 1 of uniform everywhere and have no special points at all.
//
// EVERY LOOKUP GOES THROUGH A DIRECTION, never through a face index. That is
// what makes the seams work: a gradient taken near the edge of a face asks for
// four directions, each finds its own face, and nothing has to know that a
// boundary was crossed. The only thing lost is that bilinear interpolation
// clamps at the very edge texel of a face rather than reaching into its
// neighbour, which puts a texel-wide crease on each of the twelve cube edges -
// a few hundred metres of a planet, in a quantity that is already a finite
// difference.
using System;

namespace HopelessVolumetrics
{
    public sealed class HeightField
    {
        public const string Kind = "heightfield.v1";
        public const int Faces = 6;

        /// <summary>Texels along each edge of each face.</summary>
        public int Size;

        /// <summary>The planet's average radius, metres. Heights are measured
        /// from this.</summary>
        public double RadiusM;

        /// <summary>The lowest and highest the surface gets, metres from the
        /// centre. The table stores a 16-bit fraction between them, which at a
        /// typical few kilometres of relief is a resolution of a few
        /// centimetres - far finer than the terrain is known to.</summary>
        public double MinRadiusM, MaxRadiusM;

        /// <summary>Six faces of Size*Size, each a fraction of the envelope.
        /// </summary>
        public ushort[][] Data;

        /// <summary>How many texels have been written. The table is filled a
        /// budget at a time so a world load does not stall.</summary>
        public long Written;

        public long Total { get { return (long)Faces * Size * Size; } }
        public bool Complete { get { return Written >= Total; } }

        public double SpanM { get { return MaxRadiusM - MinRadiusM; } }

        public HeightField(int size, double radiusM, double minRadiusM,
                           double maxRadiusM)
        {
            Size = Math.Max(size, 4);
            RadiusM = radiusM;
            MinRadiusM = minRadiusM;
            MaxRadiusM = Math.Max(maxRadiusM, minRadiusM + 1.0);
            Data = new ushort[Faces][];
            for (int f = 0; f < Faces; f++) Data[f] = new ushort[Size * Size];
        }

        /// <summary>Texels for a planet, aiming at a given ground resolution.
        ///
        /// A cube face spans a quarter of the circumference, so the metres per
        /// texel is (pi/2)*R/size. The cap is what keeps a big planet from
        /// asking for a table nobody wants to build or hold: six faces at 256
        /// is 393,216 samples and 786 KB.</summary>
        public static int SizeFor(double radiusM, double metresPerTexel,
                                  int cap = 256)
        {
            if (radiusM <= 0.0 || metresPerTexel <= 0.0) return 32;
            double want = Math.PI * 0.5 * radiusM / metresPerTexel;
            int n = 16;
            while (n < want && n < cap) n *= 2;
            return Math.Min(n, cap);
        }

        public double MetresPerTexel
        {
            get { return Math.PI * 0.5 * RadiusM / Math.Max(Size, 1); }
        }

        // ---- the cube ------------------------------------------------------

        /// <summary>Face f, texel coordinates u and v in 0..1, as a direction.
        /// Not normalised; the caller normalises if it cares.
        ///
        /// The six cases are an arbitrary but SELF-CONSISTENT choice: Face()
        /// below is their exact inverse and a test walks every face and every
        /// corner through both. A convention that matched somebody else's
        /// would be no more correct and no easier to check.</summary>
        public static void Direction(int face, double u, double v,
                                     out double x, out double y, out double z)
        {
            double s = 2.0 * u - 1.0, t = 2.0 * v - 1.0;
            switch (face)
            {
                case 0: x = 1.0; y = t; z = s; return;
                case 1: x = -1.0; y = t; z = s; return;
                case 2: x = s; y = 1.0; z = t; return;
                case 3: x = s; y = -1.0; z = t; return;
                case 4: x = s; y = t; z = 1.0; return;
                default: x = s; y = t; z = -1.0; return;
            }
        }

        /// <summary>And back: which face a direction lands on, and where.
        /// </summary>
        public static void Face(double x, double y, double z,
                                out int face, out double u, out double v)
        {
            double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
            double s, t, m;
            if (ax >= ay && ax >= az)
            {
                face = x >= 0.0 ? 0 : 1;
                m = ax; s = z / m; t = y / m;
            }
            else if (ay >= az)
            {
                face = y >= 0.0 ? 2 : 3;
                m = ay; s = x / m; t = z / m;
            }
            else
            {
                face = z >= 0.0 ? 4 : 5;
                m = az; s = x / m; t = y / m;
            }
            u = 0.5 * (s + 1.0);
            v = 0.5 * (t + 1.0);
        }

        // ---- reading -------------------------------------------------------

        /// <summary>Surface radius under a direction, metres from the centre,
        /// bilinear.</summary>
        public double RadiusAt(double x, double y, double z)
        {
            int f; double u, v;
            Face(x, y, z, out f, out u, out v);
            double fx = u * (Size - 1), fy = v * (Size - 1);
            int x0 = Clamp((int)fx), y0 = Clamp((int)fy);
            int x1 = Clamp(x0 + 1), y1 = Clamp(y0 + 1);
            double tx = fx - x0, ty = fy - y0;
            if (tx < 0.0) tx = 0.0; else if (tx > 1.0) tx = 1.0;
            if (ty < 0.0) ty = 0.0; else if (ty > 1.0) ty = 1.0;
            var d = Data[f];
            double a = d[y0 * Size + x0], b = d[y0 * Size + x1];
            double c = d[y1 * Size + x0], e = d[y1 * Size + x1];
            double q = (a * (1 - tx) + b * tx) * (1 - ty)
                     + (c * (1 - tx) + e * tx) * ty;
            return MinRadiusM + q / 65535.0 * SpanM;
        }

        /// <summary>Height above the average radius, metres - a sea-level
        /// elevation, give or take where the sea is.</summary>
        public double HeightAt(double x, double y, double z)
        {
            return RadiusAt(x, y, z) - RadiusM;
        }

        /// <summary>The slope under a point, as rise over run in the east and
        /// north directions.
        ///
        /// Taken as a CENTRED difference between four directions a step apart
        /// along the sphere, so it is a real gradient of the real surface and
        /// not a difference of table indices. The step is an argument because
        /// the right one is not a property of the table: it is how far the air
        /// travels while its condensate forms and falls, and a gradient taken
        /// over a shorter distance than that describes a bump the weather
        /// never notices.</summary>
        public void Slope(double x, double y, double z,
                          double ex, double ey, double ez,
                          double nx, double ny, double nz,
                          double stepM,
                          out double dhdEast, out double dhdNorth)
        {
            double r = Math.Sqrt(x * x + y * y + z * z);
            if (r < 1e-9 || Size < 2)
            { dhdEast = 0.0; dhdNorth = 0.0; return; }
            // A step of stepM along the surface is an angle of stepM/R.
            double a = stepM / Math.Max(RadiusM, 1.0);
            double ux = x / r, uy = y / r, uz = z / r;
            double hE1 = HeightAt(ux + ex * a, uy + ey * a, uz + ez * a);
            double hE0 = HeightAt(ux - ex * a, uy - ey * a, uz - ez * a);
            double hN1 = HeightAt(ux + nx * a, uy + ny * a, uz + nz * a);
            double hN0 = HeightAt(ux - nx * a, uy - ny * a, uz - nz * a);
            dhdEast = (hE1 - hE0) / (2.0 * stepM);
            dhdNorth = (hN1 - hN0) / (2.0 * stepM);
        }

        /// <summary>The highest ground within a radius, metres above the
        /// average - the BARRIER the wind has to get over, which is what
        /// decides whether it goes over or around.</summary>
        public double BarrierHeightM(double x, double y, double z,
                                     double ex, double ey, double ez,
                                     double nx, double ny, double nz,
                                     double reachM, int samples = 12)
        {
            double r = Math.Sqrt(x * x + y * y + z * z);
            if (r < 1e-9) return 0.0;
            double ux = x / r, uy = y / r, uz = z / r;
            double best = HeightAt(ux, uy, uz);
            double a = reachM / Math.Max(RadiusM, 1.0);
            for (int i = 0; i < samples; i++)
            {
                double ang = 2.0 * Math.PI * i / samples;
                double c = Math.Cos(ang) * a, s = Math.Sin(ang) * a;
                double h = HeightAt(ux + ex * c + nx * s,
                                    uy + ey * c + ny * s,
                                    uz + ez * c + nz * s);
                if (h > best) best = h;
            }
            return best;
        }

        int Clamp(int i)
        {
            return i < 0 ? 0 : (i > Size - 1 ? Size - 1 : i);
        }

        // ---- filling -------------------------------------------------------

        /// <summary>Fill up to <paramref name="budget"/> texels, continuing
        /// from wherever the last call stopped. The sampler is handed a
        /// direction and returns the surface radius in metres; returning a
        /// non-positive number means "no reading", which is held at the
        /// minimum rather than being drawn as a trench.</summary>
        public void Fill(Func<double, double, double, double> sampler,
                         int budget)
        {
            long total = Total;
            long at = Written;
            int done = 0;
            while (at < total && done < budget)
            {
                int f = (int)(at / ((long)Size * Size));
                int rem = (int)(at - (long)f * Size * Size);
                int ty = rem / Size, tx = rem % Size;
                double u = Size > 1 ? (double)tx / (Size - 1) : 0.5;
                double v = Size > 1 ? (double)ty / (Size - 1) : 0.5;
                double x, y, z;
                Direction(f, u, v, out x, out y, out z);
                double len = Math.Sqrt(x * x + y * y + z * z);
                double rad = sampler(x / len, y / len, z / len);
                double q = rad > 1.0
                    ? (rad - MinRadiusM) / Math.Max(SpanM, 1e-9) : 0.0;
                if (q < 0.0) q = 0.0; else if (q > 1.0) q = 1.0;
                Data[f][rem] = (ushort)(q * 65535.0);
                at++; done++;
            }
            Written = at;
        }

        // ---- the disk ------------------------------------------------------

        public byte[] ToBytes()
        {
            int n = 4 + 8 * 3 + 8 + Faces * Size * Size * 2;
            var b = new byte[n];
            int p = 0;
            Store.PutInt(b, ref p, Size);
            Store.PutDouble(b, ref p, RadiusM);
            Store.PutDouble(b, ref p, MinRadiusM);
            Store.PutDouble(b, ref p, MaxRadiusM);
            Store.PutLong(b, ref p, Written);
            for (int f = 0; f < Faces; f++)
            {
                var d = Data[f];
                for (int i = 0; i < d.Length; i++) Store.PutUShort(b, ref p, d[i]);
            }
            return b;
        }

        public static HeightField FromBytes(byte[] b)
        {
            if (b == null || b.Length < 36) return null;
            int p = 0;
            int size = Store.GetInt(b, ref p);
            if (size < 4 || size > 4096) return null;
            double radius = Store.GetDouble(b, ref p);
            double lo = Store.GetDouble(b, ref p);
            double hi = Store.GetDouble(b, ref p);
            long written = Store.GetLong(b, ref p);
            long need = (long)p + (long)Faces * size * size * 2;
            if (need > b.Length) return null;
            var h = new HeightField(size, radius, lo, hi);
            for (int f = 0; f < Faces; f++)
            {
                var d = h.Data[f];
                for (int i = 0; i < d.Length; i++)
                    d[i] = (ushort)Store.GetUShort(b, ref p);
            }
            h.Written = written;
            return h;
        }
    }
}
