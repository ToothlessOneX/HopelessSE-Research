// Seeded 3D gradient noise + the fBm stack. 3D on purpose: sampling by direction
// on the unit sphere is what makes cube seams free.
using System;

namespace HopelessGalaxies.Core
{
    public sealed class Noise
    {
        readonly ulong m_seed;
        public Noise(ulong seed) { m_seed = seed; }

        static ulong Mix(ulong v)
        {
            v += 0x9E3779B97F4A7C15UL;
            v = (v ^ (v >> 30)) * 0xBF58476D1CE4E5B9UL;
            v = (v ^ (v >> 27)) * 0x94D049BB133111EBUL;
            return v ^ (v >> 31);
        }

        // Gradient TABLE, not trig. The first cut called Cos/Sin/Sqrt for every
        // lattice corner of every octave -- 8 corners x ~8 octaves x 3 stacks per
        // texel -- and cost 19 us/texel, about 8 minutes for one 2048^2 planet.
        const int GradMask = 255;
        static readonly double[] GX = new double[GradMask + 1];
        static readonly double[] GY = new double[GradMask + 1];
        static readonly double[] GZ = new double[GradMask + 1];

        static Noise()
        {
            // Fixed table: part of the generator's identity, never seed-dependent.
            for (int i = 0; i <= GradMask; i++)
            {
                double a = i * (2.0 * Math.PI / (GradMask + 1)) * 7.0;
                double z = ((i * 2.0) / (GradMask + 1)) - 1.0;
                double r = Math.Sqrt(Math.Max(0.0, 1.0 - z * z));
                GX[i] = r * Math.Cos(a); GY[i] = r * Math.Sin(a); GZ[i] = z;
            }
        }

        int GradIndex(int ix, int iy, int iz)
        {
            ulong h = m_seed ^ ((ulong)(uint)ix * 0x9E3779B97F4A7C15UL)
                             ^ ((ulong)(uint)iy * 0xC2B2AE3D27D4EB4FUL)
                             ^ ((ulong)(uint)iz * 0x165667B19E3779F9UL);
            h ^= h >> 29; h *= 0xBF58476D1CE4E5B9UL; h ^= h >> 32;
            return (int)(h & GradMask);
        }

        static double Fade(double t) { return t * t * t * (t * (t * 6 - 15) + 10); }

        public double At(double x, double y, double z)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y), iz = (int)Math.Floor(z);
            double fx = x - ix, fy = y - iy, fz = z - iz;
            double u = Fade(fx), v = Fade(fy), w = Fade(fz);
            double acc = 0;
            for (int dz = 0; dz <= 1; dz++)
            for (int dy = 0; dy <= 1; dy++)
            for (int dx = 0; dx <= 1; dx++)
            {
                int gi = GradIndex(ix + dx, iy + dy, iz + dz);
                double rx = fx - dx, ry = fy - dy, rz = fz - dz;
                double dot = GX[gi] * rx + GY[gi] * ry + GZ[gi] * rz;
                double wx = dx == 1 ? u : 1 - u;
                double wy = dy == 1 ? v : 1 - v;
                double wz = dz == 1 ? w : 1 - w;
                acc += dot * wx * wy * wz;
            }
            return acc;
        }

        public double FBm(V3 d, double freq, int octaves, double lac, double gain)
        {
            double sum = 0, amp = 1, norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                sum  += At(d.X * freq, d.Y * freq, d.Z * freq) * amp;
                norm += amp;
                amp  *= gain;
                freq *= lac;
            }
            return sum / norm;
        }

        // Ridged: the fold that makes mountain chains instead of dunes.
        public double Ridged(V3 d, double freq, int octaves, double lac, double gain)
        {
            double sum = 0, amp = 1, norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                double n = 1.0 - Math.Abs(At(d.X * freq, d.Y * freq, d.Z * freq)) * 2.0;
                sum  += n * n * amp;
                norm += amp;
                amp  *= gain;
                freq *= lac;
            }
            return sum / norm;
        }
    }
}
