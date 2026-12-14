// Hopeless Missile Controller -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// MISSILE NESTING. The construct (host + missiles + sub-missiles) is cut into REGIONS at link blocks:
// every merge block and every block tagged [Launch] or [Cluster]. Links that touch each other form one
// JOINT; a joint with a [Cluster] block is a cluster joint. The regions form a tree:
//   root  = the region of a missile in flight, else the biggest region that is not on the child side of
//           a [Cluster] link (the [Cluster] tag goes on the parent's block), i.e. the host ship or launcher
//   a controller RIDES when a region nearer the root holds another controller (its parent)
//   a controller's PART = its region plus the regions below it, without crossing a cluster joint and
//         without entering a region that holds another controller. It flies with these blocks only.
//   a controller's CLUSTER LINKS = the [Cluster] blocks of the cluster joints that lead down out of its part.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;

namespace HopelessMissile
{
    /// PURE: graph of block indices; also built offline by the nesting test.
    public class NestGraph
    {
        public int N;
        public List<int>[] Adj;
        public bool[] IsLink, IsCluster;
        public long[] Ctrl;                       // controller entity id on this block, 0 = none
        public long[] Grid;                       // grid of each block (a tagged rotor base and its top are on two grids)

        public int[] Region;                      // -1 for link blocks
        public int Regions;
        public List<int> RegionSize = new List<int>();
        public List<List<long>> RegionCtrls = new List<List<long>>();
        // joints: connected link blocks, the regions they touch
        public List<List<int>> JointLinks = new List<List<int>>();
        public List<List<int>> JointRegions = new List<List<int>>();
        public List<bool> JointCluster = new List<bool>();
        public List<List<int>> RegionJoints = new List<List<int>>();
        public int Root = -1;
        public int[] ParentRegion, ParentJoint;
        readonly Dictionary<long, int> m_ctrlRegion = new Dictionary<long, int>();

        public NestGraph(int n)
        {
            N = n; Adj = new List<int>[n]; IsLink = new bool[n]; IsCluster = new bool[n]; Ctrl = new long[n]; Grid = new long[n];
            for (int i = 0; i < n; i++) Adj[i] = new List<int>(6);
        }

        public void Link(int a, int b) { if (a == b || a < 0 || b < 0) return; if (!Adj[a].Contains(b)) Adj[a].Add(b); if (!Adj[b].Contains(a)) Adj[b].Add(a); }

        public void Build(ICollection<long> inFlight)
        {
            Region = new int[N];
            for (int i = 0; i < N; i++) Region[i] = -1;
            var q = new Queue<int>();
            // regions: flood over non-link blocks
            for (int s = 0; s < N; s++)
            {
                if (IsLink[s] || Region[s] >= 0) continue;
                int r = Regions++; RegionSize.Add(0); RegionCtrls.Add(new List<long>()); RegionJoints.Add(new List<int>());
                Region[s] = r; q.Enqueue(s);
                while (q.Count > 0)
                {
                    int b = q.Dequeue(); RegionSize[r]++;
                    if (Ctrl[b] != 0) { RegionCtrls[r].Add(Ctrl[b]); m_ctrlRegion[Ctrl[b]] = r; }
                    foreach (int x in Adj[b]) if (!IsLink[x] && Region[x] < 0) { Region[x] = r; q.Enqueue(x); }
                }
            }
            // a controller block that is itself a link (never in practice) gets no region
            // joints: flood over link blocks
            var joint = new int[N];
            for (int i = 0; i < N; i++) joint[i] = -1;
            var lower = new bool[Regions];
            for (int s = 0; s < N; s++)
            {
                if (!IsLink[s] || joint[s] >= 0) continue;
                int j = JointLinks.Count; var links = new List<int>(); var regs = new List<int>(); bool cl = false;
                var tagSide = new List<int>(); var plainSide = new List<int>();
                joint[s] = j; q.Enqueue(s);
                while (q.Count > 0)
                {
                    int b = q.Dequeue(); links.Add(b); cl |= IsCluster[b];
                    foreach (int x in Adj[b])
                    {
                        if (IsLink[x]) { if (joint[x] < 0) { joint[x] = j; q.Enqueue(x); } }
                        else
                        {
                            if (!regs.Contains(Region[x])) regs.Add(Region[x]);
                            var side = IsCluster[b] && Grid[x] == Grid[b] ? tagSide : plainSide;   // the tagged block's own grid side
                            if (!side.Contains(Region[x])) side.Add(Region[x]);
                        }
                    }
                }
                // direction hint: the [Cluster] tag sits on the parent's side of the link
                if (cl && tagSide.Count > 0) foreach (int r in plainSide) if (!tagSide.Contains(r)) lower[r] = true;
                JointLinks.Add(links); JointRegions.Add(regs); JointCluster.Add(cl);
                foreach (int r in regs) RegionJoints[r].Add(j);
            }
            // root
            Root = -1;
            if (inFlight != null) foreach (var id in inFlight) { int r; if (m_ctrlRegion.TryGetValue(id, out r)) { Root = r; break; } }
            // else the biggest region that is not on the child side of a [Cluster] link (the host ship)
            if (Root < 0) for (int r = 0; r < Regions; r++) if (!lower[r] && (Root < 0 || RegionSize[r] > RegionSize[Root])) Root = r;
            if (Root < 0) for (int r = 0; r < Regions; r++) if (Root < 0 || RegionSize[r] > RegionSize[Root]) Root = r;
            // tree
            ParentRegion = new int[Regions]; ParentJoint = new int[Regions];
            for (int r = 0; r < Regions; r++) { ParentRegion[r] = -2; ParentJoint[r] = -1; }
            if (Root < 0) return;
            ParentRegion[Root] = -1; q.Enqueue(Root);
            while (q.Count > 0)
            {
                int r = q.Dequeue();
                foreach (int j in RegionJoints[r])
                    foreach (int c in JointRegions[j])
                        if (ParentRegion[c] == -2) { ParentRegion[c] = r; ParentJoint[c] = j; q.Enqueue(c); }
            }
        }

        public int RegionOf(long ctrl) { int r; return m_ctrlRegion.TryGetValue(ctrl, out r) ? r : -1; }

        /// The controller this one rides on (nearest region toward the root that holds a controller), or 0.
        /// viaCluster: a [Cluster] joint lies between them, so the parent can release it.
        public long ParentController(long ctrl, out bool viaCluster)
        {
            viaCluster = false;
            int r = RegionOf(ctrl);
            if (r < 0) return 0;
            while (ParentRegion[r] >= 0)
            {
                if (JointCluster[ParentJoint[r]]) viaCluster = true;
                r = ParentRegion[r];
                if (RegionCtrls[r].Count > 0) { long best = 0; foreach (var c in RegionCtrls[r]) if (best == 0 || c < best) best = c; return best; }
            }
            return 0;
        }

        /// Regions this controller flies with.
        public List<int> Part(long ctrl)
        {
            var part = new List<int>();
            int r0 = RegionOf(ctrl);
            if (r0 < 0) return part;
            part.Add(r0);
            for (int i = 0; i < part.Count; i++)
            {
                int r = part[i];
                foreach (int j in RegionJoints[r])
                {
                    if (JointCluster[j]) continue;
                    foreach (int c in JointRegions[j])
                        if (c != r && ParentRegion[c] == r && ParentJoint[c] == j && RegionCtrls[c].Count == 0 && !part.Contains(c)) part.Add(c);
                }
            }
            return part;
        }

        /// [Cluster] link blocks this controller releases: on cluster joints leading down out of its part.
        public List<int> ClusterLinks(long ctrl)
        {
            var res = new List<int>();
            var part = Part(ctrl);
            foreach (int r in part)
                foreach (int j in RegionJoints[r])
                {
                    if (!JointCluster[j]) continue;
                    bool down = false;
                    foreach (int c in JointRegions[j]) if (c != r && ParentRegion[c] == r && ParentJoint[c] == j) down = true;
                    if (!down) continue;
                    foreach (int b in JointLinks[j]) if (IsCluster[b] && !res.Contains(b)) res.Add(b);
                }
            return res;
        }

        /// Controllers riding directly on this one.
        public int Riders(long ctrl, IEnumerable<long> all)
        {
            int n = 0; bool v;
            foreach (var c in all) if (c != ctrl && ParentController(c, out v) == ctrl) n++;
            return n;
        }
    }

    /// Game side: builds the graph for a physical group, cached for 3 s (fresh on launch and release).
    public class NestMap
    {
        public NestGraph G;
        public readonly Dictionary<IMySlimBlock, int> Index = new Dictionary<IMySlimBlock, int>();
        public readonly List<IMySlimBlock> Blocks = new List<IMySlimBlock>();
        public readonly List<long> Controllers = new List<long>();
        public int Tick;
        public long Key;
        public int Grids;

        static readonly Dictionary<long, NestMap> s_cache = new Dictionary<long, NestMap>();
        static readonly List<IMyCubeGrid> s_grids = new List<IMyCubeGrid>();
        static readonly List<IMySlimBlock> s_nb = new List<IMySlimBlock>();
        public static int Builds;

        public static void Clear() { s_cache.Clear(); }

        public static NestMap For(IMyCubeGrid grid, bool fresh)
        {
            s_grids.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Physical, s_grids);
            long key = long.MaxValue; foreach (var g in s_grids) if (g.EntityId < key) key = g.EntityId;
            int tick = MissileSession.Tick;
            NestMap m;
            if (!fresh && s_cache.TryGetValue(key, out m) && tick - m.Tick < 180 && m.Grids == s_grids.Count && m.Blocks.Count > 0) return m;   // shared by every controller of the construct for 3 s
            m = Build(s_grids, key, tick);
            s_cache[key] = m;
            if (s_cache.Count > 64) { var old = new List<long>(); foreach (var kv in s_cache) if (tick - kv.Value.Tick > 600) old.Add(kv.Key); foreach (var k in old) s_cache.Remove(k); }
            return m;
        }

        static NestMap Build(List<IMyCubeGrid> grids, long key, int tick)
        {
            long t0 = Perf.Start();
            try { return BuildInner(grids, key, tick); } finally { Perf.Stop(Perf.Nest, t0); }
        }

        static NestMap BuildInner(List<IMyCubeGrid> grids, long key, int tick)
        {
            Builds++;
            var m = new NestMap { Key = key, Tick = tick, Grids = grids.Count };
            var tmp = new List<IMySlimBlock>();
            foreach (var g in grids) { tmp.Clear(); g.GetBlocks(tmp); m.Blocks.AddRange(tmp); }
            for (int i = 0; i < m.Blocks.Count; i++) m.Index[m.Blocks[i]] = i;
            var G = new NestGraph(m.Blocks.Count);
            var flying = new List<long>();
            for (int i = 0; i < m.Blocks.Count; i++)
            {
                var s = m.Blocks[i];
                var fb = s.FatBlock;
                G.Grid[i] = s.CubeGrid != null ? s.CubeGrid.EntityId : 0;
                if (fb != null)
                {
                    var tb = fb as IMyTerminalBlock;
                    string n = tb != null ? tb.CustomName : "";
                    bool cl = n.Contains("[Cluster]");
                    G.IsCluster[i] = cl;
                    G.IsLink[i] = cl || n.Contains("[Launch]") || fb is SpaceEngineers.Game.ModAPI.IMyShipMergeBlock;
                    var c = fb.GameLogic != null ? fb.GameLogic.GetAs<MissileController>() : null;
                    if (c != null) { G.Ctrl[i] = fb.EntityId; m.Controllers.Add(fb.EntityId); if (c.InFlight) flying.Add(fb.EntityId); }
                    // mechanical and connector partners (other grids)
                    var mech = fb as IMyMechanicalConnectionBlock;
                    if (mech != null && mech.Top != null) Partner(m, G, i, mech.Top.SlimBlock);
                    var top = fb as IMyAttachableTopBlock;
                    if (top != null && top.Base != null) Partner(m, G, i, top.Base.SlimBlock);
                    var con = fb as IMyShipConnector;
                    if (con != null && con.Status == Sandbox.ModAPI.Ingame.MyShipConnectorStatus.Connected && con.OtherConnector != null) Partner(m, G, i, con.OtherConnector.SlimBlock);
                }
                s_nb.Clear(); s.GetNeighbours(s_nb);
                foreach (var x in s_nb) { int j; if (m.Index.TryGetValue(x, out j)) G.Link(i, j); }
            }
            G.Build(flying);
            m.G = G;
            return m;
        }

        static void Partner(NestMap m, NestGraph G, int i, IMySlimBlock other)
        {
            int j; if (other != null && m.Index.TryGetValue(other, out j)) G.Link(i, j);
        }

        public bool InPart(List<int> part, IMySlimBlock s)
        {
            int i; if (!Index.TryGetValue(s, out i)) return false;
            int r = G.Region[i];
            return r >= 0 && part.Contains(r);
        }

        public MissileController ControllerById(long id)
        {
            var e = MyAPIGateway.Entities.GetEntityById(id) as IMyCubeBlock;
            return e != null && e.GameLogic != null ? e.GameLogic.GetAs<MissileController>() : null;
        }
    }
}
