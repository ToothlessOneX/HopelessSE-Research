// Cube-sphere geometry. The whole point of this file is that a texel on face A
// and the texel it touches on face B must resolve to the SAME 3D direction --
// otherwise every face boundary is a cliff and no amount of noise tuning fixes it.
//
// THE FRAME HAS TO BE KEEN'S, AND UNTIL NOW IT WAS NOT.
//
// This file claimed its axis pairings came out of MyCubemapHelpers and they did
// not: every face had at least one sign wrong, and left and right were swapped.
// Self-consistently wrong, which is why it survived. GenTest walks the six faces
// and proves they agree WITH EACH OTHER, and they did -- in this file's own
// frame. The game does not use this file's frame. It takes a direction, runs
// MyCubemapHelpers.CalculateSamplePosition to pick a face and a texcoord, and
// reads that texel; so a map built in a different frame hands back the height
// belonging to some other point on the sphere.
//
// That is harmless if the two frames differ by one uniform rotation, because
// then the planet is merely turned around. They did not: four faces were
// related by a 180-degree turn about Z and the poles were not, so the composed
// map was DISCONTINUOUS. Measured by reading across every cube edge the way the
// game reads: a step of 0.073 of the height range, against 0.0006 for this
// frame. On a 60 km world with a 0.2 hill span that is about 876 metres of
// cliff, at every face boundary, on every planet.
//
// Decoded from the shipped IL (tex is then (t+1)*0.5), and the same mapping
// PlanetLab has always used:
//     |X| dominant:  ty = -Y;  X>0 -> left  (2), tx = -Z
//                              X<0 -> right (3), tx =  Z
//     |Y| dominant:  ty = -Z;  Y>0 -> up    (4), tx = -X
//                              Y<0 -> down  (5), tx =  X
//     |Z| dominant:  ty = -Y;  Z>0 -> back  (1), tx =  X
//                              Z<0 -> front (0), tx = -X
// Face index order is MyCubemapHelpers.GetNameForFace: Front,Back,Left,Right,Up,Down.
using System;

namespace HopelessSystemMap.Core
{
    public struct V3
    {
        public double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public V3 Unit()
        {
            double l = Math.Sqrt(X * X + Y * Y + Z * Z);
            return new V3(X / l, Y / l, Z / l);
        }
    }

    public static class Cube
    {
        public const int Front = 0, Back = 1, Left = 2, Right = 3, Up = 4, Down = 5;

        // u,v in [0,1] across the face. Returns a unit direction.
        public static V3 Direction(int face, double u, double v)
        {
            double s = u * 2.0 - 1.0;
            double t = v * 2.0 - 1.0;
            switch (face)
            {
                case Front: return new V3(-s, -t, -1).Unit();
                case Back:  return new V3( s, -t,  1).Unit();
                case Left:  return new V3( 1, -t, -s).Unit();
                case Right: return new V3(-1, -t,  s).Unit();
                case Up:    return new V3(-s,  1, -t).Unit();
                default:    return new V3( s, -1, -t).Unit();
            }
        }

        /// <summary>
        /// The inverse of Direction: which face a direction lands on, and where.
        /// u,v come back in [0,1] so that Direction(face,u,v) returns the same
        /// direction it was given, which is the ONLY property that matters here
        /// and the one Heightmaps round-trips in its selftest.
        ///
        /// Derived term by term from the switch above rather than written from the
        /// usual cubemap convention, because the switch above is NOT the usual
        /// convention -- its face order is Keen's (Front, Back, Left, Right, Up,
        /// Down, see PCube.FaceNames) and several of its axes are negated. An
        /// inverse copied from anywhere else lines up on four faces out of six
        /// and mirrors the other two, which looks like a terrain seam, not like
        /// a bug in a projection.
        /// </summary>
        public static void Project(V3 d, out int face, out double u, out double v)
        {
            double ax = d.X < 0 ? -d.X : d.X;
            double ay = d.Y < 0 ? -d.Y : d.Y;
            double az = d.Z < 0 ? -d.Z : d.Z;
            double s, t;
            if (ax >= ay && ax >= az)
            {
                if (ax <= 0.0) { face = Front; u = 0.5; v = 0.5; return; }
                if (d.X > 0) { face = Left;  s = -d.Z / ax; t = -d.Y / ax; }
                else         { face = Right; s =  d.Z / ax; t = -d.Y / ax; }
            }
            else if (ay >= az)
            {
                if (d.Y > 0) { face = Up;   s = -d.X / ay; t = -d.Z / ay; }
                else         { face = Down; s =  d.X / ay; t = -d.Z / ay; }
            }
            else
            {
                if (d.Z > 0) { face = Back;  s =  d.X / az; t = -d.Y / az; }
                else         { face = Front; s = -d.X / az; t = -d.Y / az; }
            }
            u = (s + 1.0) * 0.5;
            v = (t + 1.0) * 0.5;
            if (u < 0.0) u = 0.0; else if (u > 1.0) u = 1.0;
            if (v < 0.0) v = 0.0; else if (v > 1.0) v = 1.0;
        }
    }
}
