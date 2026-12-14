// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessMissile
{
    /// What the guidance law sees about the missile.
    public struct Kinematics
    {
        public Vector3D Pos, Vel, Grav;
        public double MaxAccel;     // m/s^2 available along the main thrust axis
    }

    /// What the guidance law sees about the aim point.
    public struct AimPoint
    {
        public Vector3D Pos, Vel, Acc;
        public bool Moving;
    }

    /// One shared guidance interface. Every mode feeds it an AimPoint; only the
    /// acquisition strategy differs between modes.
    public interface IGuidanceLaw
    {
        /// Returns the desired world acceleration (gravity already compensated) and time-to-go.
        Vector3D Command(ref Kinematics k, ref AimPoint a, double navN, out double tgo, out double closing);
    }

    /// Augmented proportional navigation in zero-effort-miss form, plus gravity compensation.
    /// a_cmd = N * ZEM_perp / tgo^2 + (N/2) * aT_perp - g ; the rest of the thrust budget goes along the line of sight.
    public class ApnGuidance : IGuidanceLaw
    {
        public Vector3D Command(ref Kinematics k, ref AimPoint a, double navN, out double tgo, out double closing)
        {
            Vector3D r = a.Pos - k.Pos;
            Vector3D v = a.Vel - k.Vel;
            double dist = r.Length();
            if (dist < 1e-3) { tgo = 0; closing = 0; return Vector3D.Zero; }
            Vector3D los = r / dist;
            closing = -Vector3D.Dot(v, los);

            // time-to-go: with low closing speed use the time to cover the distance at full accel
            double vc = Math.Max(closing, 1.0);
            double tAccel = Math.Sqrt(2.0 * dist / Math.Max(k.MaxAccel, 0.1));
            tgo = closing > 5 ? dist / vc : Math.Min(dist / vc, tAccel);
            tgo = Math.Max(tgo, 0.05);

            Vector3D zem = r + v * tgo + 0.5 * a.Acc * tgo * tgo;
            Vector3D zemPerp = zem - Vector3D.Dot(zem, los) * los;
            Vector3D lat = navN * zemPerp / (tgo * tgo);

            // cancel gravity: we must also supply -g
            Vector3D need = lat - k.Grav;
            double needLen = need.Length();
            double A = k.MaxAccel;
            if (needLen >= A) return need;                          // saturated: lateral first
            double along = Math.Sqrt(Math.Max(A * A - needLen * needLen, 0));
            return need + los * along;                              // rest of the budget along the LOS
        }
    }

    /// Acquisition strategy: produces an AimPoint each tick, or reports it lost.
    public interface ITargetSource
    {
        bool Update(double dt, out AimPoint aim);
        string Describe();
        long EntityId { get; }
        bool IsPoint { get; }
    }

    /// A tracked entity (grid, character, any physical entity).
    public class EntitySource : ITargetSource
    {
        readonly IMyEntity m_ent;
        Vector3D m_lastVel; bool m_haveVel; Vector3D m_acc;
        public EntitySource(IMyEntity e) { m_ent = e; }
        public long EntityId { get { return m_ent.EntityId; } }
        public bool IsPoint { get { return false; } }
        public IMyEntity Entity { get { return m_ent; } }

        public static bool Alive(IMyEntity e)
        {
            if (e == null || e.MarkedForClose || e.Closed) return false;
            var g = e as IMyCubeGrid;
            if (g != null && g.Physics == null) return false;
            return true;
        }

        public bool Update(double dt, out AimPoint aim)
        {
            aim = new AimPoint();
            if (!Alive(m_ent)) return false;
            var g = m_ent as IMyCubeGrid;
            aim.Pos = (g != null && g.Physics != null) ? g.Physics.CenterOfMassWorld : m_ent.WorldAABB.Center;
            Vector3D vel = m_ent.Physics != null ? (Vector3D)m_ent.Physics.LinearVelocity : Vector3D.Zero;
            if (m_haveVel && dt > 0) m_acc = Vector3D.Lerp(m_acc, (vel - m_lastVel) / dt, 0.2);   // smoothed target accel
            m_lastVel = vel; m_haveVel = true;
            aim.Vel = vel; aim.Acc = m_acc; aim.Moving = vel.LengthSquared() > 0.25;
            return true;
        }

        public string Describe()
        {
            var g = m_ent as IMyCubeGrid;
            return g != null ? ("grid '" + g.DisplayName + "'") : ("entity " + m_ent.EntityId);
        }
    }

    /// A fixed world point (GPS strike, last known position).
    public class PointSource : ITargetSource
    {
        readonly Vector3D m_p; readonly string m_name;
        public PointSource(Vector3D p, string name) { m_p = p; m_name = name; }
        public long EntityId { get { return 0; } }
        public bool IsPoint { get { return true; } }
        public Vector3D Point { get { return m_p; } }
        public bool Update(double dt, out AimPoint aim)
        {
            aim = new AimPoint(); aim.Pos = m_p; return true;
        }
        public string Describe() { return "point '" + m_name + "'"; }
    }
}
