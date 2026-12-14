// WildCells (v0.56.0): the planet-space cells of the wild animal layer. Pure maths, no game types (tested offline: Tests/WildCellCheck.cs).
// A cube-sphere (gnomonic) lattice: a direction d belongs to the cube face of its largest component; on that face the plane coordinates are
// U = R d_b / |d_a|, V = R d_c / |d_a| (metres on the plane tangent at the face centre), cut into CellM squares. A cell is (face, iu, iv).
// Area on the sphere of radius R: dA = R^3 / (R^2 + U^2 + V^2)^(3/2) dU dV (gnomonic projection); the cell area is that at its centre
// times CellM^2 (cells are tiny against R). The test sums every cell of a face and compares with 4 pi R^2 / 6.
// Animals per cell: a Poisson draw of groups with mean density x area / mean group size, from a seed made of the cell and the species:
// the same cell shows the same animals every visit (until the ledger changes the density).
using System;

namespace HopelessBiosphere.Core
{
    internal static class WildCells
    {
        internal struct Cell { public int Face, U, V; public override string ToString() { return Face + ":" + U + ":" + V; } }

        internal static Cell Of(double dx, double dy, double dz, double radius, double cellM)
        {
            double ax = Math.Abs(dx), ay = Math.Abs(dy), az = Math.Abs(dz); int face; double a, b, c;
            if (ax >= ay && ax >= az) { face = dx > 0 ? 0 : 1; a = ax; b = dy; c = dz; }
            else if (ay >= az) { face = dy > 0 ? 2 : 3; a = ay; b = dx; c = dz; }
            else { face = dz > 0 ? 4 : 5; a = az; b = dx; c = dy; }
            return new Cell { Face = face, U = (int)Math.Floor(radius * b / a / cellM), V = (int)Math.Floor(radius * c / a / cellM) };
        }

        /// <summary>The unit direction of plane point (U, V) metres on a face.</summary>
        internal static void Dir(int face, double U, double V, double radius, out double dx, out double dy, out double dz)
        {
            double s = (face & 1) == 0 ? 1 : -1; double a = radius, x, y, z;
            switch (face >> 1) { case 0: x = s * a; y = U; z = V; break; case 1: x = U; y = s * a; z = V; break; default: x = U; y = V; z = s * a; break; }
            double l = Math.Sqrt(x * x + y * y + z * z); dx = x / l; dy = y / l; dz = z / l;
        }

        internal static double AreaM2(Cell c, double radius, double cellM)
        {
            double U = (c.U + 0.5) * cellM, V = (c.V + 0.5) * cellM, q = radius * radius + U * U + V * V;
            return radius * radius * radius / (q * Math.Sqrt(q)) * cellM * cellM;
        }

        internal static int Seed(Cell c, int species, int salt)
        {
            unchecked
            {
                ulong h = 1469598103934665603UL;
                foreach (int v in new[] { c.Face, c.U, c.V, species, salt }) { h ^= (uint)v; h *= 1099511628211UL; h ^= h >> 29; }
                return (int)(h ^ (h >> 32));
            }
        }

        /// <summary>Knuth's Poisson draw (mean below about 30; the wild layer's means are below 5).</summary>
        internal static int Poisson(Random r, double mean)
        {
            if (mean <= 0) return 0; double L = Math.Exp(-Math.Min(mean, 30)), p = 1; int k = 0;
            do { k++; p *= r.NextDouble(); } while (p > L); return k - 1;
        }
    }
}
