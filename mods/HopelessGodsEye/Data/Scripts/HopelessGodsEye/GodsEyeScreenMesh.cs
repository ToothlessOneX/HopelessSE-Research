// GodsEyeScreenMesh - touch on any screen, from the block's own model. PURE.
//
// Every screen block's model has a mesh drawn with the screen's material (the
// ScreenArea name in the block definition), and that mesh's texture
// coordinates say exactly which pixel of the screen texture sits at each point
// of the glass. So the aim ray is hit against those triangles, the hit's
// texture coordinate is interpolated, and that IS the pixel: no calibration,
// curved or odd-shaped screens included.
//
// Two things are measured, not assumed:
//   - the texture's V direction (DirectX puts v = 0 at the top; some exporters
//     flip it) and U direction: decided once from a plain LCD panel, whose box
//     face gives a known right and down (Orientation)
//   - that the coordinates cover the texture (Sane): else the block keeps
//     the old fallback and its calibration

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public class ScreenMesh
    {
        readonly List<V3> _p = new List<V3>();
        readonly List<double> _u = new List<double>(), _v = new List<double>();
        /// <summary>Texture direction corrections, from the measured convention.</summary>
        public bool FlipU, FlipV;

        public int Triangles { get { return _p.Count / 3; } }

        public void Add(V3 a, double ua, double va, V3 b, double ub, double vb, V3 c, double uc, double vc)
        {
            _p.Add(a); _p.Add(b); _p.Add(c);
            _u.Add(ua); _u.Add(ub); _u.Add(uc);
            _v.Add(va); _v.Add(vb); _v.Add(vc);
        }

        public void UvBounds(out double u0, out double v0, out double u1, out double v1)
        {
            u0 = v0 = double.MaxValue; u1 = v1 = double.MinValue;
            for (int i = 0; i < _u.Count; i++)
            {
                u0 = Math.Min(u0, _u[i]); u1 = Math.Max(u1, _u[i]);
                v0 = Math.Min(v0, _v[i]); v1 = Math.Max(v1, _v[i]);
            }
        }

        /// <summary>Coordinates inside the texture and spanning most of it.</summary>
        public bool Sane()
        {
            if (Triangles == 0) return false;
            double u0, v0, u1, v1;
            UvBounds(out u0, out v0, out u1, out v1);
            return u0 > -0.02 && v0 > -0.02 && u1 < 1.02 && v1 < 1.02 && u1 - u0 > 0.5 && v1 - v0 > 0.5;
        }

        /// <summary>The nearest hit within maxDist, as texture (u, v) 0..1 with the
        /// flips applied, and the distance along the ray.</summary>
        public bool Ray(V3 from, V3 dir, double maxDist, out double u, out double v, out double t)
        {
            u = v = 0; t = double.MaxValue;
            bool hit = false;
            for (int k = 0; k + 2 < _p.Count; k += 3)
            {
                double tt, b1, b2;
                if (!Tri(from, dir, _p[k], _p[k + 1], _p[k + 2], out tt, out b1, out b2)) continue;
                if (tt < 0 || tt > maxDist || tt >= t) continue;
                double b0 = 1 - b1 - b2;
                t = tt;
                u = _u[k] * b0 + _u[k + 1] * b1 + _u[k + 2] * b2;
                v = _v[k] * b0 + _v[k + 1] * b1 + _v[k + 2] * b2;
                hit = true;
            }
            if (!hit) { t = 0; return false; }
            if (FlipU) u = 1 - u;
            if (FlipV) v = 1 - v;
            return true;
        }

        /// <summary>Moller-Trumbore, both faces.</summary>
        static bool Tri(V3 o, V3 d, V3 a, V3 b, V3 c, out double t, out double u, out double v)
        {
            t = u = v = 0;
            V3 e1 = b - a, e2 = c - a;
            V3 p = V3.Cross(d, e2);
            double det = V3.Dot(e1, p);
            if (Math.Abs(det) < 1e-12) return false;
            double inv = 1 / det;
            V3 s = o - a;
            u = V3.Dot(s, p) * inv;
            if (u < -1e-9 || u > 1 + 1e-9) return false;
            V3 q = V3.Cross(s, e1);
            v = V3.Dot(d, q) * inv;
            if (v < -1e-9 || u + v > 1 + 1e-9) return false;
            t = V3.Dot(e2, q) * inv;
            return true;
        }

        /// <summary>
        /// Measure the texture's directions against a rectangle whose right (U)
        /// and down (V) are known - a plain panel's box face. Rays are cast from
        /// in front of four points on it. Returns false if the mesh is not hit
        /// at all four; else whether u grows to the right and v grows downward.
        /// </summary>
        public bool Orientation(ScreenRect face, out bool uRight, out bool vDown)
        {
            uRight = vDown = true;
            if (!face.Valid) return false;
            V3 n = V3.Cross(face.U, face.V).Normalized();
            double[] su = { 0.3, 0.7, 0.5, 0.5 }, sv = { 0.5, 0.5, 0.3, 0.7 };
            double[] hu = new double[4], hv = new double[4];
            bool fu = FlipU, fv = FlipV;
            FlipU = FlipV = false;
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    V3 at = face.O + face.U * su[i] + face.V * sv[i];
                    double t;
                    // From either side: whichever way the face normal points.
                    if (!Ray(at + n * 0.5, n * -1, 1.0, out hu[i], out hv[i], out t) && !Ray(at - n * 0.5, n, 1.0, out hu[i], out hv[i], out t)) return false;
                }
            }
            finally { FlipU = fu; FlipV = fv; }
            uRight = hu[1] > hu[0];
            vDown = hv[3] > hv[2];
            return Math.Abs(hu[1] - hu[0]) > 0.05 && Math.Abs(hv[3] - hv[2]) > 0.05;
        }

        /// <summary>Texture (u, v) to surface pixels: the surface sits centred in the texture.</summary>
        public static bool ToSurface(double u, double v, double texW, double texH, double surfW, double surfH, out float x, out float y)
        {
            x = (float)(u * texW - (texW - surfW) / 2);
            y = (float)(v * texH - (texH - surfH) / 2);
            return x >= 0 && y >= 0 && x <= surfW && y <= surfH;
        }
    }
}
