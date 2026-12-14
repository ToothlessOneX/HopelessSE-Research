// CosmosCommon.cs (2026-11-07): small shared pieces of the Hopeless Cosmos generator (compiled into AsteroidLab and the plugin).
using System; using VRageMath;

class Noise3
{
    readonly int[] perm = new int[512];
    public Noise3(int seed) { var r = new Random(seed); var p = new int[256]; for (int i = 0; i < 256; i++) p[i] = i; for (int i = 255; i > 0; i--) { int j = r.Next(i + 1); int t = p[i]; p[i] = p[j]; p[j] = t; } for (int i = 0; i < 512; i++) perm[i] = p[i & 255]; }
    static double Fade(double t) { return t * t * t * (t * (t * 6 - 15) + 10); }
    static double Grad(int h, double x, double y, double z) { h &= 15; double u = h < 8 ? x : y, v = h < 4 ? y : (h == 12 || h == 14 ? x : z); return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v); }
    public double At(double x, double y, double z)       // Perlin's improved noise (2002), -1..1
    {
        int X = (int)Math.Floor(x) & 255, Y = (int)Math.Floor(y) & 255, Z = (int)Math.Floor(z) & 255;
        x -= Math.Floor(x); y -= Math.Floor(y); z -= Math.Floor(z);
        double u = Fade(x), v = Fade(y), w = Fade(z);
        int A = perm[X] + Y, AA = perm[A] + Z, AB = perm[A + 1] + Z, B = perm[X + 1] + Y, BA = perm[B] + Z, BB = perm[B + 1] + Z;
        return Lerp(w, Lerp(v, Lerp(u, Grad(perm[AA], x, y, z), Grad(perm[BA], x - 1, y, z)), Lerp(u, Grad(perm[AB], x, y - 1, z), Grad(perm[BB], x - 1, y - 1, z))),
                       Lerp(v, Lerp(u, Grad(perm[AA + 1], x, y, z - 1), Grad(perm[BA + 1], x - 1, y, z - 1)), Lerp(u, Grad(perm[AB + 1], x, y - 1, z - 1), Grad(perm[BB + 1], x - 1, y - 1, z - 1))));
    }
    static double Lerp(double t, double a, double b) { return a + t * (b - a); }
}


static class CosmosRand
{
    /// <summary>A uniformly random unit direction.</summary>
    public static Vector3D Dir(Random r) { double z = 2 * r.NextDouble() - 1, t = 2 * Math.PI * r.NextDouble(), s = Math.Sqrt(1 - z * z); return new Vector3D(s * Math.Cos(t), s * Math.Sin(t), z); }
}
