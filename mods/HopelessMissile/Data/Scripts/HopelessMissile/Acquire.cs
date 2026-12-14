// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using SpaceEngineers.Game.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace HopelessMissile
{
    /// Stage 2: read the host's target ONCE, at launch. Order of trust:
    /// 1 PB handoff entity, 2 player lock on a host cockpit / remote / its pilot, 3 a flying Hopeless
    /// controller on the host (parent missile -> submunition), 4 custom turret controllers,
    /// 5 AI Offensive blocks, 6 turrets (the target most turrets agree on).
    public static class HostCapture
    {
        static readonly List<IMyCubeGrid> s_grids = new List<IMyCubeGrid>();
        static readonly List<IMySlimBlock> s_blocks = new List<IMySlimBlock>();
        /// Probe (0.12.3): what the last capture saw, source by source. Logged when nothing is captured.
        public static string LastDetail = "";

        /// skip: blocks that belong to the missile itself (never read our own missile).
        public static IMyEntity Capture(IMyCubeGrid host, MissileController self, Func<IMySlimBlock, bool> skip, out string how)
        {
            how = "none";
            if (host == null) return null;
            s_grids.Clear();
            MyAPIGateway.GridGroups.GetGroup(host, GridLinkTypeEnum.Physical, s_grids);
            IMyEntity lockT = null, parentT = null, ctcT = null, aiT = null;
            var turretVotes = new Dictionary<IMyEntity, int>();
            int nCtl = 0, nCtc = 0, nAi = 0, nAiOn = 0, nTur = 0, nTurT = 0;
            foreach (var g in s_grids)
            {
                s_blocks.Clear(); g.GetBlocks(s_blocks, b => b.FatBlock != null && !skip(b));
                foreach (var s in s_blocks)
                {
                    var fb = s.FatBlock;
                    var sc = fb as IMyShipController;
                    if (sc != null) nCtl++;
                    if (sc != null && lockT == null)
                    {
                        lockT = LockOf(fb);
                        if (lockT == null && sc.Pilot != null) lockT = LockOf(sc.Pilot);
                        continue;
                    }
                    if (parentT == null && fb.GameLogic != null)
                    {
                        var other = fb.GameLogic.GetAs<MissileController>();
                        if (other != null && other != self && other.InFlight && other.TargetEntity != null) { parentT = other.TargetEntity; continue; }
                    }
                    var ctc = fb as IMyTurretControlBlock;
                    if (ctc != null) { nCtc++; if (ctcT == null && Valid(ctc.Target)) ctcT = ctc.Target; continue; }
                    var ai = fb as IMyOffensiveCombatBlock;
                    if (ai != null) { nAi++; if (ai.Enabled) nAiOn++; if (aiT == null && ai.SearchEnemyComponent != null && Valid(ai.SearchEnemyComponent.FoundEnemy)) aiT = ai.SearchEnemyComponent.FoundEnemy; continue; }
                    var tur = fb as IMyLargeTurretBase;
                    if (tur != null) nTur++;
                    if (tur != null && Valid(tur.Target))
                    {
                        nTurT++;
                        var t = Top(tur.Target); int n; turretVotes.TryGetValue(t, out n); turretVotes[t] = n + 1;
                    }
                }
            }
            LastDetail = s_grids.Count + " host grid(s); lock: " + (lockT != null ? "yes" : "none") + " (" + nCtl + " controller(s)); custom turret ctl " + nCtc + (ctcT != null ? " with target" : "")
                + "; AI offensive " + nAi + " (" + nAiOn + " on" + (aiT != null ? ", found one" : ", none found") + "); turrets " + nTur + " (" + nTurT + " with a target)";
            s_blocks.Clear(); s_grids.Clear();
            // 0.12.8: a source whose target is refused (not an enemy, the launch ship) is passed over, so the next
            // source can still give an enemy (a lock on a friendly no longer hides the turrets' enemy).
            Func<IMyEntity, bool> ok = x => Valid(x) && (self == null || self.RefuseTarget(Top(x)) == null);
            if (ok(lockT)) { how = "player lock"; return Top(lockT); }
            if (ok(parentT)) { how = "parent missile"; return Top(parentT); }
            if (ok(ctcT)) { how = "custom turret controller"; return Top(ctcT); }
            if (ok(aiT)) { how = "AI offensive block"; return Top(aiT); }
            IMyEntity best = null; int votes = 0;
            foreach (var kv in turretVotes) if (kv.Value > votes && ok(kv.Key)) { best = kv.Key; votes = kv.Value; }
            if (best != null) { how = "turrets (" + votes + " agree)"; return best; }
            return null;
        }

        /// The cockpit / character lock components implement IMyDistanceToLockedTarget (verified in the DLLs).
        static IMyEntity LockOf(VRage.Game.ModAPI.Ingame.IMyEntity owner)
        {
            if (owner == null || owner.Components == null) return null;
            foreach (var c in owner.Components)
            {
                var d = c as IMyDistanceToLockedTarget;
                if (d != null && Valid(d.Entity)) return d.Entity;
            }
            return null;
        }

        /// Turrets may report a block; we fly at the grid that carries it.
        static IMyEntity Top(IMyEntity e) { return e != null && e.GetTopMostParent() != null ? e.GetTopMostParent() : e; }
        public static bool Valid(IMyEntity e) { return EntitySource.Alive(e); }
    }

    /// Stage 3: search a sphere for a target by priority. Until something is found the aim is the
    /// GPS point (approach), then the fallback runs: strike the point, or fly a circular search
    /// pattern for SearchTime and then strike / self-destruct / disarm. Also used to re-acquire
    /// around the last known position when a target is lost.
    public class AreaSearch : ITargetSource
    {
        public enum St { Approach, Searching, Strike, SelfDestruct, Disarm }
        readonly MissileController m_c;
        readonly Vector3D m_center; readonly string m_name; readonly double m_radius, m_searchTime;
        readonly Priority m_prio; readonly Fallback m_fall;
        EntitySource m_found;
        double m_t, m_nextScan, m_searchStart = -1;
        public St State = St.Approach;
        public int Scans, Candidates;
        readonly double m_phase0;

        public AreaSearch(MissileController c, Vector3D center, string name, double radius, Priority prio, Fallback fall, double searchTime)
        {
            m_c = c; m_center = center; m_name = name; m_radius = radius; m_prio = prio; m_fall = fall; m_searchTime = searchTime;
            m_phase0 = (Credit.Seed % 3600) / 3600.0 * MathHelper.TwoPi;     // pattern start angle
        }

        public long EntityId { get { return m_found != null ? m_found.EntityId : 0; } }
        public bool IsPoint { get { return m_found == null; } }
        public IMyEntity Found { get { return m_found != null ? m_found.Entity : null; } }
        public Vector3D Center { get { return m_center; } }
        public bool FuseActive { get { return m_found != null || State == St.Strike || (State == St.Approach && m_fall == Fallback.StrikePoint); } }

        public bool Update(double dt, out AimPoint aim)
        {
            m_t += dt;
            aim = new AimPoint();
            if (m_found != null)
            {
                if (m_found.Update(dt, out aim)) return true;
                Credit.Log(m_c.LogId + " search target " + m_found.Describe() + " lost; scanning again");
                m_found = null;
            }
            if (m_t >= m_nextScan && State != St.SelfDestruct && State != St.Disarm)
            {
                m_nextScan = m_t + 0.5;                                     // 2 Hz scan
                var e = Scan();
                if (e != null)
                {
                    m_found = m_c.Track(e);
                    Credit.Log(m_c.LogId + " search found " + m_found.Describe() + " by " + m_prio + " after " + Scans + " scan(s)");
                    return m_found.Update(dt, out aim);
                }
            }
            var mpos = m_c.MissilePos;
            double dc = Vector3D.Distance(mpos, m_center);
            if (State == St.Approach && m_fall != Fallback.StrikePoint && dc < m_radius * 0.6)
            {
                State = St.Searching; m_searchStart = m_t;
                Credit.Log(m_c.LogId + " nothing found near " + m_name + "; search pattern for " + m_searchTime.ToString("0") + " s");
            }
            if (State == St.Searching && m_t - m_searchStart >= m_searchTime)
            {
                State = m_fall == Fallback.SearchThenStrike ? St.Strike : m_fall == Fallback.SearchThenSelfDestruct ? St.SelfDestruct : St.Disarm;
                Credit.Log(m_c.LogId + " search time over -> " + State);
            }
            aim.Pos = State == St.Searching ? PatternPoint(mpos) : m_center;
            return true;
        }

        /// A circle of half the search radius around the centre, in the plane across gravity
        /// (or across the approach direction in space), led a little ahead of the missile.
        Vector3D PatternPoint(Vector3D mpos)
        {
            Vector3D g = m_c.Gravity;
            Vector3D nrm = g.LengthSquared() > 0.01 ? Vector3D.Normalize(-g) : Vector3D.Normalize(m_center - m_c.LaunchPos + new Vector3D(1e-3));
            Vector3D a = Vector3D.CalculatePerpendicularVector(nrm); Vector3D b = Vector3D.Cross(nrm, a);
            double r = Math.Max(m_radius * 0.5, 50);
            double speed = Math.Max(m_c.MissileSpeed, 20);
            double ang = m_phase0 + (m_t - m_searchStart) * speed / r + 0.6;   // lead ~0.6 rad
            return m_center + r * (Math.Cos(ang) * a + Math.Sin(ang) * b);
        }

        static readonly List<IMyCubeGrid> s_own = new List<IMyCubeGrid>();
        IMyEntity Scan()
        {
            Scans++;
            var sph = new BoundingSphereD(m_center, m_radius);
            var ents = MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sph);
            s_own.Clear(); MyAPIGateway.GridGroups.GetGroup(m_c.Block.CubeGrid, GridLinkTypeEnum.Physical, s_own);
            IMyEntity best = null; double bestScore = double.MaxValue; int n = 0, sUnowned = 0, sFriendly = 0, sNeutral = 0, sLaunch = 0;
            var mpos = m_c.MissilePos;
            foreach (var e in ents)
            {
                var g = e as IMyCubeGrid;
                if (g == null || g.Physics == null || g.MarkedForClose || s_own.Contains(g)) continue;
                if (m_c.IsLaunchShip(g)) { sLaunch++; continue; }             // 0.12.1: never the launch ship
                if (g.BigOwners == null || g.BigOwners.Count == 0) { sUnowned++; continue; }
                var rel = m_c.Block.GetUserRelationToOwner(g.BigOwners[0]);
                if (rel != MyRelationsBetweenPlayerAndBlock.Enemies) { if (rel == MyRelationsBetweenPlayerAndBlock.Neutral || rel == MyRelationsBetweenPlayerAndBlock.NoOwnership) sNeutral++; else sFriendly++; continue; }
                n++;
                double score;
                switch (m_prio)
                {
                    case Priority.ClosestToMissile: score = Vector3D.DistanceSquared(g.WorldAABB.Center, mpos); break;
                    case Priority.Largest: score = -g.LocalAABB.Volume(); break;
                    case Priority.Fastest: score = -g.Physics.LinearVelocity.LengthSquared(); break;
                    default: score = Vector3D.DistanceSquared(g.WorldAABB.Center, m_center); break;
                }
                if (score < bestScore) { bestScore = score; best = g; }
            }
            ents.Clear(); s_own.Clear();
            Candidates = n;
            // probe (0.12.3): every 20th empty scan says what was skipped
            if (best == null && Scans % 20 == 1) Credit.Log(m_c.LogId + " search scan " + Scans + ": no enemy grid in " + m_radius.ToString("0") + " m of " + m_name + " (skipped: " + sUnowned + " unowned, " + sNeutral + " neutral, " + sFriendly + " friendly/own, " + sLaunch + " launch ship)");
            return best;
        }

        public string Describe()
        {
            if (m_found != null) return m_found.Describe() + " (found near " + m_name + ")";
            return m_name + " r=" + m_radius.ToString("0") + " m, " + State + (State == St.Searching ? " " + (m_t - m_searchStart).ToString("0") + "/" + m_searchTime.ToString("0") + " s" : "");
        }
    }
}
