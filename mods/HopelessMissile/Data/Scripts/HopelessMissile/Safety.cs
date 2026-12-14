// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// 0.12.1 LAUNCH-SHIP SAFETY. Reported: a launched missile flew into the ship it was launched from.
// 0.12.2 targeting fixes (reported: targeting problems after 0.12.1):
//  - the launch ship is its MECHANICAL construct (rotors, pistons, hinges). 0.12.1 used the Physical group, and
//    the game puts grids held by a landing gear or a locked connector into that group too (measured in
//    MyLandingGear.Attach and MyShipConnector.WeldInternal: link type 1 = Physical), so a parked or docked
//    target was refused as "the launch ship".
//  - own and faction grids are targets again (0.12.0 behaviour). FRIENDLY GUARD keeps its own job: it
//    refuses a launch command when a friendly is on the way out or on the line to the target.
//  - the path guard uses the ship's real (oriented) hull box. 0.12.1 used a sphere round the world AABB, and
//    a missile inside that sphere was "blocked" whatever its way was, so it steered away from a clear target.
// Guards, all on by default:
//  1 TARGET: the launch ship (its mechanical construct) and this missile are never a target.
//  2 PATH: while the straight line to the aim point goes through the hull box (+Inner), the missile steers to a
//    waypoint beside the box (+Outer) instead (no fuse on the waypoint).
//  3 WARHEADS: never armed while inside ArmDist of the launch ship or while avoiding it; disarmed again if the
//    missile comes back that close; a detonation that close is refused.
using System;
using VRageMath;

namespace HopelessMissile
{
    public static class LaunchSafety
    {
        public const double Inner = 15;         // metres round the hull box: a path closer than this is blocked
        public const double Outer = 30;         // metres round the hull box: the waypoint is outside this, + Clear
        public const double Clear = 10;

        /// Does the segment p -> a pass through the host's hull box (local box, +Inner)? If so, w = a waypoint
        /// beside the box (+Outer +Clear), on the side the path already is. All positions in world. PURE.
        public static bool PathBlocked(MatrixD hostWorld, BoundingBoxD localBox, Vector3D p, Vector3D a, out Vector3D w)
        {
            w = a;
            MatrixD inv = MatrixD.Invert(hostWorld);
            Vector3D lp = Vector3D.Transform(p, inv), la = Vector3D.Transform(a, inv);
            var inner = localBox; inner.Inflate(Inner);
            var outer = localBox; outer.Inflate(Outer);
            if (outer.Contains(la) != ContainmentType.Disjoint) return false;     // the aim point is at the ship: guard 1 handles that
            Vector3D c = localBox.Center, d = la - lp;
            if (d.LengthSquared() < 1e-6) return false;
            Vector3D dir;
            if (inner.Contains(lp) != ContainmentType.Disjoint)
            {
                // still close to the hull (just launched): blocked only if the way goes in toward the centre
                if (Vector3D.Dot(d, lp - c) >= 0) return false;
                dir = lp - c;
            }
            else
            {
                if (!SegmentHitsBox(inner, lp, la)) return false;
                double s = MathHelper.Clamp(Vector3D.Dot(c - lp, d) / d.LengthSquared(), 0, 1);
                dir = lp + d * s - c;                                          // centre -> closest point of the path
            }
            dir -= Vector3D.Dot(dir, d) / d.LengthSquared() * d;              // sideways to the path only
            if (dir.LengthSquared() < 1e-6) dir = Vector3D.CalculatePerpendicularVector(d);   // aimed straight at the centre
            dir.Normalize();
            double t = double.MaxValue; var h = outer.HalfExtents;
            if (Math.Abs(dir.X) > 1e-9) t = Math.Min(t, h.X / Math.Abs(dir.X));
            if (Math.Abs(dir.Y) > 1e-9) t = Math.Min(t, h.Y / Math.Abs(dir.Y));
            if (Math.Abs(dir.Z) > 1e-9) t = Math.Min(t, h.Z / Math.Abs(dir.Z));
            w = Vector3D.Transform(c + dir * (t + Clear), hostWorld);
            return true;
        }

        /// Segment a -> b against an axis-aligned box (slab test). PURE.
        public static bool SegmentHitsBox(BoundingBoxD b, Vector3D a, Vector3D e)
        {
            Vector3D d = e - a; double t0 = 0, t1 = 1;
            for (int i = 0; i < 3; i++)
            {
                double o = i == 0 ? a.X : i == 1 ? a.Y : a.Z, v = i == 0 ? d.X : i == 1 ? d.Y : d.Z;
                double mn = i == 0 ? b.Min.X : i == 1 ? b.Min.Y : b.Min.Z, mx = i == 0 ? b.Max.X : i == 1 ? b.Max.Y : b.Max.Z;
                if (Math.Abs(v) < 1e-12) { if (o < mn || o > mx) return false; continue; }
                double ta = (mn - o) / v, tb = (mx - o) / v;
                if (ta > tb) { var x = ta; ta = tb; tb = x; }
                t0 = Math.Max(t0, ta); t1 = Math.Min(t1, tb);
                if (t0 > t1) return false;
            }
            return true;
        }
    }
}
