// GodsEyeTerrain - the ground under the camera. PURE.
//
// A square grid of surface samples in the target's local tangent plane:
// height above the plane (metres, along Up) and a ground material class.
// The adapter fills it from the real planet a few hundred samples per
// frame; the order is coarse to fine (every 8th cell, then every 4th, 2nd,
// 1st), so a new view appears blurred at once and sharpens over a second or
// two - the way satellite tiles settle in God's Eye View. Until a cell is
// sampled, Height() reads the finest complete level around it.

using System;

namespace HopelessGodsEye
{
    public class HeightField
    {
        public readonly int N;
        public readonly V3 Center, East, North, Up;
        public readonly double Half;
        public readonly float[] H;
        public readonly Mat[] M;
        public readonly bool[] Known;
        public int KnownCount { get; private set; }
        /// <summary>Lowest and highest sampled heights: the band a ray must cross.</summary>
        public float MinH = float.MaxValue, MaxH = float.MinValue;
        public long TargetId;

        readonly int[] _order;
        int _next;

        public double Cell { get { return 2 * Half / (N - 1); } }
        public bool Complete { get { return KnownCount >= N * N; } }

        public HeightField(int n, V3 center, V3 east, V3 north, V3 up, double half)
        {
            if (n < 9) n = 9;
            // N-1 must be divisible by 8 so the coarse lattices line up.
            n = ((n - 1 + 7) / 8) * 8 + 1;
            N = n;
            Center = center; East = east.Normalized(); North = north.Normalized(); Up = up.Normalized();
            Half = Math.Max(1, half);
            H = new float[N * N];
            M = new Mat[N * N];
            Known = new bool[N * N];
            _order = BuildOrder(N);
        }

        static int[] BuildOrder(int n)
        {
            var order = new int[n * n];
            var used = new bool[n * n];
            int k = 0;
            for (int stride = 8; stride >= 1; stride /= 2)
                for (int j = 0; j < n; j += stride)
                    for (int i = 0; i < n; i += stride)
                    {
                        int idx = j * n + i;
                        if (used[idx]) continue;
                        used[idx] = true;
                        order[k++] = idx;
                    }
            return order;
        }

        /// <summary>The next cell to sample, coarse to fine. False when all are known.</summary>
        public bool NextToSample(out int i, out int j)
        {
            while (_next < _order.Length && Known[_order[_next]]) _next++;
            if (_next >= _order.Length) { i = j = 0; return false; }
            int idx = _order[_next];
            i = idx % N; j = idx / N;
            return true;
        }

        public V3 CellWorld(int i, int j)
        {
            return Center + East * (-Half + i * Cell) + North * (-Half + j * Cell);
        }

        public void Set(int i, int j, float height, Mat mat)
        {
            int idx = j * N + i;
            if (!Known[idx]) KnownCount++;
            Known[idx] = true;
            H[idx] = height;
            M[idx] = mat;
            if (height < MinH) MinH = height;
            if (height > MaxH) MaxH = height;
        }

        /// <summary>The finest stride whose whole lattice is known (8 when nothing is).</summary>
        public int Stride
        {
            get
            {
                int known = KnownCount;
                for (int s = 1; s <= 8; s *= 2)
                {
                    int per = (N - 1) / s + 1;
                    if (known >= Need(s)) return s;
                }
                return 8;
            }
        }

        int Need(int s)
        {
            // Cells in lattices 8, 4, ..., s: the order fills them in that sequence.
            int per = (N - 1) / s + 1;
            return per * per;
        }

        /// <summary>Height in metres at plane coordinates (x east, y north),
        /// bilinear on the finest complete lattice. Clamped at the edges.</summary>
        public double Height(double x, double y)
        {
            int s = Stride;
            double fx = (x + Half) / Cell, fy = (y + Half) / Cell;
            if (fx < 0) fx = 0; if (fy < 0) fy = 0;
            double max = N - 1;
            if (fx > max) fx = max; if (fy > max) fy = max;
            int i0 = (int)(fx / s) * s, j0 = (int)(fy / s) * s;
            if (i0 >= N - 1) i0 = N - 1 - s;
            if (j0 >= N - 1) j0 = N - 1 - s;
            if (i0 < 0) i0 = 0; if (j0 < 0) j0 = 0;
            int i1 = Math.Min(N - 1, i0 + s), j1 = Math.Min(N - 1, j0 + s);
            double tx = s > 0 ? (fx - i0) / s : 0, ty = s > 0 ? (fy - j0) / s : 0;
            double a = H[j0 * N + i0], b = H[j0 * N + i1], c = H[j1 * N + i0], d = H[j1 * N + i1];
            return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty;
        }

        /// <summary>Material of the nearest sampled lattice cell.</summary>
        public Mat MatAt(double x, double y)
        {
            int s = Stride;
            int i = (int)Math.Round((x + Half) / Cell / s) * s, j = (int)Math.Round((y + Half) / Cell / s) * s;
            if (i < 0) i = 0; if (j < 0) j = 0;
            if (i > N - 1) i = N - 1; if (j > N - 1) j = N - 1;
            return M[j * N + i];
        }

        public bool Inside(double x, double y) { return Math.Abs(x) <= Half && Math.Abs(y) <= Half; }

        /// <summary>Surface normal from central differences, in world axes.</summary>
        public V3 Normal(double x, double y)
        {
            double d = Cell * Stride;
            double hx = Height(x + d, y) - Height(x - d, y);
            double hy = Height(x, y + d) - Height(x, y - d);
            V3 n = Up * (2 * d) - East * hx - North * hy;
            return n.Normalized();
        }
    }
}
