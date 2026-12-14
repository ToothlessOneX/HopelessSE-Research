// GodsEyeCamera - the satellite. PURE.
//
// A perspective camera on an orbit around the target: it sits Distance
// metres away, TiltDeg below the local horizon, and turns about the local
// Up at the orbit speed. That slow circling oblique shot is the God's Eye
// View look; looking straight down (tilt 90) is the "boneyard" look.

using System;

namespace HopelessGodsEye
{
    public struct OrbitCamera
    {
        public V3 Position, Look, Right, Up;
        /// <summary>Focal length in pixels.</summary>
        public double F;
        public float Cx, Cy;
        public double Distance;
        public double YawRad;

        /// <summary>
        /// Place the camera. 'up' is the local vertical (against gravity, or
        /// the target's own Up in space); 'north' is any direction not
        /// parallel to it, used as yaw zero.
        /// </summary>
        public static OrbitCamera Make(V3 target, V3 up, V3 north, double yawRad, double tiltDeg,
                                       double distance, double fovDeg, float cx, float cy, float halfHeightPx)
        {
            var c = new OrbitCamera { Cx = cx, Cy = cy, Distance = distance, YawRad = yawRad };
            up = up.Normalized();
            if (up.LengthSq() < 0.5) up = new V3(0, 1, 0);
            V3 n = (north - up * V3.Dot(north, up)).Normalized();
            if (n.LengthSq() < 0.5)
            {
                V3 alt = Math.Abs(up.Y) < 0.9 ? new V3(0, 1, 0) : new V3(1, 0, 0);
                n = (alt - up * V3.Dot(alt, up)).Normalized();
            }
            V3 e = V3.Cross(n, up).Normalized();          // east = north x up (right-handed)

            // Horizontal direction FROM the camera TOWARD the target.
            V3 h = n * Math.Cos(yawRad) + e * Math.Sin(yawRad);
            double tilt = Math.Max(5, Math.Min(90, tiltDeg)) * Math.PI / 180.0;
            c.Position = target - h * (distance * Math.Cos(tilt)) + up * (distance * Math.Sin(tilt));
            c.Look = (target - c.Position).Normalized();

            // Straight down leaves Look parallel to Up: use the orbit
            // direction for screen-up so the picture still turns with yaw.
            V3 right = V3.Cross(c.Look, up);
            if (right.LengthSq() < 1e-6) right = V3.Cross(h, up);
            c.Right = right.Normalized();
            c.Up = V3.Cross(c.Right, c.Look).Normalized();

            double fov = Math.Max(5, Math.Min(120, fovDeg)) * Math.PI / 180.0;
            c.F = halfHeightPx / Math.Tan(fov / 2);
            return c;
        }

        /// <summary>World point to screen. False when it is behind the camera.</summary>
        public bool Project(V3 p, out float sx, out float sy, out double depth)
        {
            V3 v = p - Position;
            depth = V3.Dot(v, Look);
            if (depth < 0.5) { sx = sy = 0; return false; }
            double x = V3.Dot(v, Right), y = V3.Dot(v, Up);
            sx = (float)(Cx + F * x / depth);
            sy = (float)(Cy - F * y / depth);
            return !(float.IsNaN(sx) || float.IsNaN(sy) || float.IsInfinity(sx) || float.IsInfinity(sy));
        }

        /// <summary>Unit ray from the camera through a screen point.</summary>
        public V3 Ray(float sx, float sy)
        {
            return (Look + Right * ((sx - Cx) / F) - Up * ((sy - Cy) / F)).Normalized();
        }

        /// <summary>Metres per pixel at the target: the "GSD" on the HUD.</summary>
        public double MetresPerPixelAtTarget { get { return Distance / F; } }
    }
}
