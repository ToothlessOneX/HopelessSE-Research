// Bilinear height 0..1 from finished cubemap faces -- moved out of Heightmaps.cs so the globe arithmetic is
// game-free (Globe.BuildFromHeightmap needs it, and the offline checks compile Core alone).
namespace HopelessSystemMap.Core
{
    public static class CubeHeight
    {
        /// <summary>
        /// Bilinear height, 0..1, from finished cubemap faces -- the same number
        /// Terrain.ShapedHeightAt returns for a generated body, so Globe.Build can
        /// take either source and not know which it got.
        /// </summary>
        public static double At(ushort[][] faces, int size, V3 dir)
        {
            if (faces == null || size <= 0) return 0.0;
            int face; double u, v;
            Cube.Project(dir, out face, out u, out v);
            if (face < 0 || face >= PCube.Faces) return 0.0;
            ushort[] f = faces[face];
            if (f == null) return 0.0;
            double fx = u * (size - 1), fy = v * (size - 1);
            int x0 = (int)fx, y0 = (int)fy;
            if (x0 < 0) x0 = 0; else if (x0 > size - 2) x0 = size - 2;
            if (y0 < 0) y0 = 0; else if (y0 > size - 2) y0 = size - 2;
            double tx = fx - x0, ty = fy - y0;
            double a = f[y0 * size + x0], b = f[y0 * size + x0 + 1];
            double c = f[(y0 + 1) * size + x0], d = f[(y0 + 1) * size + x0 + 1];
            double top = a + (b - a) * tx, bot = c + (d - c) * tx;
            return (top + (bot - top) * ty) / 65535.0;
        }

    }
}
