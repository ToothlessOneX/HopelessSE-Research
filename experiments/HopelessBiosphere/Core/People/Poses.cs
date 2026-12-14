// Poses (v0.67.0, 2026-11-04): where a resident is drawn and with which clip -- the step between the simulation (Residents.cs) and the GPU
// stand-ins / bodies (Game/People.cs). Pure C#: Tests/PeopleCheck.cs (P1-P3) checks it.
// FRAME: the city's grid frame in metres, origin = the centre of grid cell (0,0,0); +x right, +y up, +z back (Space Engineers' grid
// axes). A person's position is the point between the feet; facing is a unit vector in the x-z plane.
// CLIPS (tools/people_export.py; VAT codes 28 + 4 x clip): 0 walk, 1 idle, 2 sit (Keen's Table_Sitting_Pose), 3 lie (Bed_Laying_Pose),
// 4 seat (passengerseat_small: toilet), 5 crouch (crouchidle).
// SEATS: the furniture's own "character" dummy, read from Keen's models with research/tools/mwm_dummies.py (model space, metres from the
// block centre; the character's back is the dummy's +Z):
//   Desk.mwm     (LargeBlockDesk)   pos (0, -0.25, -0.73)    back +Z  -> faces model -Z (the block's Forward)
//   Bed.mwm      (LargeBlockBed)    pos (-0.14, -0.86, 0.60) back -Z  -> faces model +Z
//   Toilet.mwm   (LargeBlockToilet) pos (0.58, -0.10, -0.01) back +X  -> faces model -X
// The clips are made in the character's own frame (feet at 0 for standing), the frame Keen's cockpits put at that dummy.
// WALK: Keen's walk clip does not slide at 1.50 m/s (tools/clip_speed.py, STANCE=0.05: all four foot points 1.49-1.51 m/s); our
// 1.36 m/s (Nav.WalkMs) plays it at 2^-0.14 of its own cadence. Stairs and ramps: the half speed of Nav.StairFactor.
using System;
using HopelessBiosphere.Settlement;

namespace HopelessBiosphere.People
{
    public struct Pose { public float X, Y, Z, Fx, Fz, Speed; public byte Clip; public bool Moving; }

    public static class Poses
    {
        public const byte Walk = 0, Idle = 1, Sit = 2, Lie = 3, Seat = 4, Crouch = 5, Clips = 6;
        public static readonly string[] ClipName = { "PersonWalk", "PersonIdle", "PersonSit", "PersonLie", "PersonSeat", "PersonCrouch" };
        public const double ClipWalkMs = 1.50;                                              // measured (above)
        public static readonly double WalkRate = Math.Log(Nav.WalkMs / ClipWalkMs) / Math.Log(2);   // -0.14
        const double C = Nav.Cell;

        /// <summary>The pose of a resident now (call on the simulation's thread). groundUp(x, z): the ground at a cell, metres above the
        /// city origin (the same function Nav was built with, less OriginUpM).</summary>
        public static Pose Of(Residents r, Resident p, Func<int, int, double> groundUp)
        {
            var nav = r.Nav; var pose = new Pose();
            if (p.Doing == Act.Walk && p.Path != null && p.PathI < p.Path.Count - 1)
            {
                int a = p.Path[p.PathI], b = p.Path[p.PathI + 1]; int e = Array.IndexOf(nav.Adj[a], b); double cost = e >= 0 ? nav.Cost[a][e] : 2;
                double t = p.SegLeft <= 0 ? 0 : 1 - p.SegLeft / cost; if (t < 0) t = 0; if (t > 1) t = 1;
                double ax, ay, az, bx, by, bz; Feet(nav, a, groundUp, out ax, out ay, out az); Feet(nav, b, groundUp, out bx, out by, out bz);
                pose.X = (float)(ax + (bx - ax) * t); pose.Y = (float)(ay + (by - ay) * t); pose.Z = (float)(az + (bz - az) * t);
                double fx = bx - ax, fz = bz - az, l = Math.Sqrt(fx * fx + fz * fz); if (l < 1e-6) { fx = p.Dir[0]; fz = p.Dir[2]; l = Math.Max(1e-6, Math.Sqrt(fx * fx + fz * fz)); }
                pose.Fx = (float)(fx / l); pose.Fz = (float)(fz / l); pose.Clip = Walk; pose.Moving = true;
                pose.Speed = (float)(C / cost);                                              // m/s along this step (stairs: slower)
                return pose;
            }
            // not walking: at the thing being used, else standing in the cell
            var s = p.Doing == Act.Sleep ? p.Bed : p.Doing == Act.Work ? p.Station : p.Using;
            string sub = s != null && s.Obj != null ? s.Obj.Subtype : "";
            if (p.Doing == Act.Sleep && sub == "LargeBlockBed") return AtSeat(s.Obj, -0.14, -0.86, 0.60, 0, 1, Lie);
            if ((p.Doing == Act.Eat || p.Doing == Act.Work) && sub == "LargeBlockDesk") return AtSeat(s.Obj, 0, -0.25, -0.73, 0, -1, Sit);
            if (p.Doing == Act.Toilet && sub == "LargeBlockToilet") return AtSeat(s.Obj, 0.58, -0.10, -0.01, -1, 0, Seat);
            double x, y, z; Feet(nav, p.Node, groundUp, out x, out y, out z); pose.X = (float)x; pose.Y = (float)y; pose.Z = (float)z;
            // facing: toward the thing in use (its nearest cell), else the last walking direction
            double gx = p.Dir[0], gz = p.Dir[2];
            if (s != null && s.Obj != null) { var c = s.Obj.Cells[0]; gx = c[0] * C - x; gz = c[2] * C - z; }
            double gl = Math.Sqrt(gx * gx + gz * gz); if (gl < 1e-6) { gx = 0; gz = -1; gl = 1; }
            pose.Fx = (float)(gx / gl); pose.Fz = (float)(gz / gl);
            pose.Clip = (byte)(p.Doing == Act.Chores ? Crouch : Idle);   // GAME CHOICE: household work shown crouched (cleaning, fixing); the rest stand
            return pose;
        }

        /// <summary>A seat from a block's character dummy (model-space metres, facing in model x-z).</summary>
        static Pose AtSeat(Placed b, double mx, double my, double mz, double fx, double fz, byte clip)
        {
            int[] F = Orient.V(b.Fwd), U = Orient.V(b.Up); var R = new[] { F[1] * U[2] - F[2] * U[1], F[2] * U[0] - F[0] * U[2], F[0] * U[1] - F[1] * U[0] };
            double cx = 0, cy = 0, cz = 0; foreach (var q in b.Cells) { cx += q[0]; cy += q[1]; cz += q[2]; } int n = b.Cells.Count; cx = cx / n * C; cy = cy / n * C; cz = cz / n * C;
            // model x -> R, model y -> U, model z -> -F (model forward is -Z)
            Func<double, double, double, int, double> w = (x, y, z, i) => x * R[i] + y * U[i] - z * F[i];
            var p = new Pose { X = (float)(cx + w(mx, my, mz, 0)), Y = (float)(cy + w(mx, my, mz, 1)), Z = (float)(cz + w(mx, my, mz, 2)), Clip = clip };
            double ox = w(fx, 0, fz, 0), oz = w(fx, 0, fz, 2), l = Math.Sqrt(ox * ox + oz * oz); p.Fx = (float)(ox / l); p.Fz = (float)(oz / l);
            return p;
        }

        /// <summary>The feet in a walk-graph cell: floor and door cells at the cell's bottom, stair/ramp cells half way up (the surface
        /// rises across the cell), ground cells on the ground itself.</summary>
        public static void Feet(Nav nav, int node, Func<int, int, double> groundUp, out double x, out double y, out double z)
        {
            var q = nav.Node[node]; x = q[0] * C; z = q[2] * C;
            y = q[3] == 2 ? groundUp(q[0], q[2]) : q[3] == 1 ? q[1] * C : (q[1] - 0.5) * C;
        }
    }
}
