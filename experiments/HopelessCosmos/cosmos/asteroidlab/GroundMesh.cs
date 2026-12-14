// GroundMesh.cs (2026-11-10, the Overlord: "Would also need to implement a sampled height field adapter"; the cm ground). Game-free.
// A TRIANGLE MESH OF THE GROUND FUNCTION (GroundSdf: generator, caves, edits) for one box at any spacing: SURFACE NETS (Gibson 1998) --
// one vertex in each grid cell the surface crosses, at the mean of the cell's edge crossings (each crossing found by bisection on the
// function, so the vertex sits on the surface, not on a linear guess), and two triangles for every grid edge the surface crosses.
// The game builds its collision from the same kind of thing (MyVoxelPhysicsBody.CreateShape: a triangle list per 8 m cell, its own 1 m
// mesher); this one is the function's own surface at the spacing asked. Triangles wind so their normal points into the air.
using System; using System.Collections.Generic; using VRageMath;

sealed class GroundMesh
{
    public readonly List<Vector3D> V = new List<Vector3D>(); public readonly List<int> T = new List<int>();
    public long Evals;

    /// <summary>Meshes the box [min, min + n * step] (planet metres). Cells on the box's faces are meshed too, so neighbouring boxes meet.</summary>
    public static GroundMesh Build(GroundSdf G, Vector3D min, int n, double step, int refine = 4)
    {
        var M = new GroundMesh(); int N = n + 1; var g = new double[N * N * N];
        Func<int, int, int, int> I = (x, y, z) => x + N * (y + N * z);
        for (int z = 0; z < N; z++) for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) { g[I(x, y, z)] = G.At(min + new Vector3D(x, y, z) * step, 1); M.Evals++; }   // > 0 rock
        var vid = new int[n * n * n]; for (int i = 0; i < vid.Length; i++) vid[i] = -1;
        Func<Vector3D, double, Vector3D, double, Vector3D> cross = (a, ga, b, gb) =>
        {
            for (int k = 0; k < refine; k++) { var m = (a + b) * 0.5; double gm = G.At(m, 1); M.Evals++; if ((gm > 0) == (ga > 0)) { a = m; ga = gm; } else { b = m; gb = gm; } }
            double t = Math.Abs(ga - gb) > 1e-12 ? ga / (ga - gb) : 0.5; return a + (b - a) * MathHelper.Clamp(t, 0, 1);
        };
        for (int z = 0; z < n; z++) for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
        {
            var sum = Vector3D.Zero; int cnt = 0;
            for (int e = 0; e < 12; e++)
            {
                int a = EdgeA[e], b = EdgeB[e];
                int ax = x + (a & 1), ay = y + ((a >> 1) & 1), az = z + ((a >> 2) & 1), bx = x + (b & 1), by = y + ((b >> 1) & 1), bz = z + ((b >> 2) & 1);
                double ga = g[I(ax, ay, az)], gb = g[I(bx, by, bz)]; if ((ga > 0) == (gb > 0)) continue;
                sum += cross(min + new Vector3D(ax, ay, az) * step, ga, min + new Vector3D(bx, by, bz) * step, gb); cnt++;
            }
            if (cnt == 0) continue; vid[x + n * (y + n * z)] = M.V.Count; M.V.Add(sum / cnt);
        }
        // a quad for each grid edge with a sign change, between the 4 cells around it
        for (int z = 1; z < n; z++) for (int y = 1; y < n; y++) for (int x = 1; x < n; x++)
            for (int ax = 0; ax < 3; ax++)
            {
                int bx = x + (ax == 0 ? 1 : 0), by = y + (ax == 1 ? 1 : 0), bz = z + (ax == 2 ? 1 : 0); if (bx > n || by > n || bz > n) continue;
                double ga = g[I(x, y, z)], gb = g[I(bx, by, bz)]; if ((ga > 0) == (gb > 0)) continue;
                // the 4 cells sharing this edge: offsets in the two other axes
                int u = (ax + 1) % 3, w = (ax + 2) % 3; var c = new int[4];
                for (int k = 0; k < 4; k++)
                {
                    int[] p = { x, y, z }; if ((k & 1) != 0) p[u] -= 1; if ((k & 2) != 0) p[w] -= 1;
                    if (p[0] < 0 || p[1] < 0 || p[2] < 0 || p[0] >= n || p[1] >= n || p[2] >= n) { c = null; break; }
                    c[k] = vid[p[0] + n * (p[1] + n * p[2])]; if (c[k] < 0) { c = null; break; }
                }
                if (c == null) continue;
                // rock at the edge's start (ga > 0) -> the air is toward +axis: wind so the normal points that way
                bool flip = ga <= 0;   // (measured: MeshCheck, the first winding had every normal into the rock)
                if (!flip) { M.T.Add(c[0]); M.T.Add(c[1]); M.T.Add(c[3]); M.T.Add(c[0]); M.T.Add(c[3]); M.T.Add(c[2]); }
                else { M.T.Add(c[0]); M.T.Add(c[3]); M.T.Add(c[1]); M.T.Add(c[0]); M.T.Add(c[2]); M.T.Add(c[3]); }
            }
        return M;
    }
    // the cube's 12 edges by corner index (bit 0 x, bit 1 y, bit 2 z)
    static readonly int[] EdgeA = { 0, 2, 4, 6, 0, 1, 4, 5, 0, 1, 2, 3 }, EdgeB = { 1, 3, 5, 7, 2, 3, 6, 7, 4, 5, 6, 7 };
}
