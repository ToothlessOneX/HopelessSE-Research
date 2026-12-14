// Nav (v0.67.0, 2026-11-04): where a person can walk in a generated city (Core/Settlement/CityGen.cs), read from the blocks
// themselves -- floors, landings, stair flights, doors, walkways, airlocks, exit stairs, garage ramps -- and from the ground between the
// buildings. Owner, 2026-11-04: the city's NPCs are GPU stand-ins until a player is within interaction distance, then bodies; GOAP plans
// what they do. This graph is where they go.
// RULES (one cell = 2.5 m; a person 1.8 m tall stands in one cell):
//   * a STANDING cell holds nothing solid and has a solid block under it, or holds a stair / ramp block (the walk surface is in it),
//     or is ground (outside every building, at the ground's height);
//   * a step goes to one of the 4 neighbours, level, or one cell up/down where either end is a stair, ramp or ground cell (stairs and
//     ramps are the only way between levels inside; the terrain is walkable at any slope a cell allows);
//   * passable blocks: doors (slide, hangar), lights (hung from the ceiling);
//   * time: 2.5 m at the walking speed, longer on stairs and ramps.
// WALKING SPEED 1.36 m/s: comfortable gait speed, men and women 20-59 (Bohannon 1997, Age and Ageing 26:15-19: 1.27-1.46 m/s by
// decade and sex; the mean of the 20s-50s values). Stairs and ramps: half that along the run (GAME CHOICE until measured).
// Pure C#: Tests/PeopleCheck.cs checks it.
using System;
using System.Collections.Generic;
using System.Linq;
using HopelessBiosphere.Settlement;

namespace HopelessBiosphere.People
{
    public sealed class Nav
    {
        public const double WalkMs = 1.36, StairFactor = 2.0, Cell = 2.5;
        public readonly List<int[]> Node = new List<int[]>();          // x, y, z, kind (0 floor, 1 stair/ramp, 2 ground, 3 door)
        public readonly List<int> Grid = new List<int>();              // the grid it stands on (building id, walkway grid, -1 ground)
        readonly Dictionary<long, int> _id = new Dictionary<long, int>();
        public int[][] Adj; public float[][] Cost;
        public int Ground, Floors, Stairs, Doors, Parts, Main; public int[] Part;
        /// <summary>A cell of the city's main walkable whole (stairs and doors included; the edges are two-way except at ramps' feet).</summary>
        public bool InMain(int node) { return node >= 0 && Part[node] == Main; }
        static long K(int x, int y, int z) { return ((long)(x + 8192) << 40) | ((long)(y + 8192) << 20) | (long)(z + 8192); }
        public int Id(int x, int y, int z) { int i; return _id.TryGetValue(K(x, y, z), out i) ? i : -1; }

        static bool Passable(Placed p) { return p == null || p.Def.Air == Air.Door || p.Def.Air == Air.DoorFB || p.Role == "light"; }
        static bool Walkable(Placed p) { return p != null && (p.Subtype == "LargeStairs" || p.Subtype.StartsWith("LargeBlockArmorSlope2")); }

        public static Nav Build(CityGen c, Func<int, int, double> groundM)
        {
            var n = new Nav(); Func<int, int, double> g = (x, z) => (groundM(x, z) - c.OriginUpM) / Cell;
            var cand = new HashSet<long>();
            foreach (var p in c.Blocks)
                foreach (var q in p.Cells)
                {
                    if (Walkable(p)) cand.Add(K(q[0], q[1], q[2]));
                    else if (!Passable(p)) cand.Add(K(q[0], q[1] + 1, q[2]));   // a solid block: the cell above may be stood in
                }
            Func<int, int, int, Placed> at = c.At;
            foreach (long k in cand)
            {
                int x = (int)((k >> 40) - 8192), y = (int)(((k >> 20) & 0xFFFFF) - 8192), z = (int)((k & 0xFFFFF) - 8192);
                var here = at(x, y, z); int kind;
                if (Walkable(here)) kind = 1;
                else if (!Passable(here)) continue;
                else { var below = at(x, y - 1, z); if (below == null || Passable(below)) continue; kind = here != null && (here.Def.Air == Air.Door || here.Def.Air == Air.DoorFB) ? 3 : 0; if (below.Role == "pillar" || below.Role == "footing" || below.Role == "stair support" || below.Role.EndsWith(" roof") || below.Role == "solar panel") continue; }
                if (!Passable(at(x, y + 1, z)) && !Walkable(at(x, y + 1, z)) && kind != 1) { /* a 1-cell room: 2.5 m clear, enough for 1.8 m */ }
                var gp = here ?? at(x, y - 1, z); n.Add(x, y, z, kind, gp == null ? -1 : gp.Grid);
            }
            // the ground between the buildings: every cell of the city's box not under a building's footprint or a block
            for (int x = c.X0; x <= c.X1; x++) for (int z = c.Z0; z <= c.Z1; z++)
            {
                if (c.Buildings.Any(b => b.InFoot(x, z, 0))) continue;
                int y = (int)Math.Round(g(x, z)); if (!Passable(at(x, y, z)) || !Passable(at(x, y + 1, z))) continue;
                if (n.Id(x, y, z) >= 0) continue; n.Add(x, y, z, 2, -1);
            }
            // edges
            var adj = new List<int>[n.Node.Count]; var cost = new List<float>[n.Node.Count];
            for (int i = 0; i < n.Node.Count; i++) { adj[i] = new List<int>(); cost[i] = new List<float>(); }
            var d4 = new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } };
            for (int i = 0; i < n.Node.Count; i++)
            {
                var a = n.Node[i];
                foreach (var d in d4)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int j = n.Id(a[0] + d[0], a[1] + dy, a[2] + d[1]); if (j < 0) continue; var b = n.Node[j];
                        bool slope = a[3] == 1 || b[3] == 1, ground = a[3] == 2 || b[3] == 2;
                        if (dy != 0 && !slope && !(a[3] == 2 && b[3] == 2)) continue;   // between levels: only stairs, ramps, or ground to ground
                        if (dy != 0 && ground && !(a[3] == 2 && b[3] == 2) && !slope) continue;
                        if (dy > 0 && !Passable(at(a[0], a[1] + 1, a[2])) && a[3] != 1) continue;   // no climbing into a ceiling
                        if (dy < 0 && !Passable(at(b[0], b[1] + 1, b[2])) && b[3] != 1) continue;
                        adj[i].Add(j); cost[i].Add((float)(Cell / WalkMs * (slope ? StairFactor : 1.0) * (dy != 0 ? 1.12 : 1.0)));
                    }
            }
            n.Adj = adj.Select(l => l.ToArray()).ToArray(); n.Cost = cost.Select(l => l.ToArray()).ToArray();
            // connected parts (one flood each); Main = the part with the most cells (the city's walkable whole)
            n.Part = new int[n.Node.Count]; for (int i = 0; i < n.Part.Length; i++) n.Part[i] = -1; int parts = 0; var size = new List<int>();
            for (int i = 0; i < n.Part.Length; i++)
            {
                if (n.Part[i] >= 0) continue; var st = new Stack<int>(); st.Push(i); n.Part[i] = parts; int cnt = 0;
                while (st.Count > 0) { int u = st.Pop(); cnt++; foreach (int v in n.Adj[u]) if (n.Part[v] < 0) { n.Part[v] = parts; st.Push(v); } }
                size.Add(cnt); parts++;
            }
            n.Main = size.Count == 0 ? -1 : size.IndexOf(size.Max()); n.Parts = parts;
            n.Ground = n.Node.Count(q => q[3] == 2); n.Floors = n.Node.Count(q => q[3] == 0); n.Stairs = n.Node.Count(q => q[3] == 1); n.Doors = n.Node.Count(q => q[3] == 3);
            return n;
        }
        void Add(int x, int y, int z, int kind, int grid) { _id[K(x, y, z)] = Node.Count; Node.Add(new[] { x, y, z, kind }); Grid.Add(grid); }

        /// <summary>The standing cells next to a block (where a person stands to use it): 4-neighbours of its cells at its own level.</summary>
        public List<int> UseCells(Placed p)
        {
            var l = new List<int>();
            foreach (var q in p.Cells) foreach (var d in new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } })
            { int j = Id(q[0] + d[0], q[1], q[2] + d[1]); if (j >= 0 && !l.Contains(j)) l.Add(j); }
            return l;
        }

        /// <summary>Seconds from one node to every node (Dijkstra), or to the nearest of a target set when one is given.</summary>
        public float[] From(int src)
        {
            var dist = new float[Node.Count]; for (int i = 0; i < dist.Length; i++) dist[i] = float.PositiveInfinity; dist[src] = 0;
            var heap = new SortedSet<long>(); heap.Add(Pack(0, src));
            while (heap.Count > 0)
            {
                long top = heap.Min; heap.Remove(top); int u = (int)(top & 0xFFFFFF); float du = dist[u];
                for (int e = 0; e < Adj[u].Length; e++) { int v = Adj[u][e]; float nd = du + Cost[u][e]; if (nd < dist[v]) { if (!float.IsPositiveInfinity(dist[v])) heap.Remove(Pack(dist[v], v)); dist[v] = nd; heap.Add(Pack(nd, v)); } }
            }
            return dist;
        }
        static long Pack(float d, int v) { return ((long)(d * 1000) << 24) | (uint)v; }

        /// <summary>A shortest path (node ids), or null.</summary>
        public List<int> Path(int a, int b)
        {
            var dist = new Dictionary<int, float> { { a, 0 } }; var prev = new Dictionary<int, int>(); var heap = new SortedSet<long> { Pack(0, a) }; var done = new HashSet<int>();
            var tb = Node[b];
            Func<int, float> h = v => (float)((Math.Abs(Node[v][0] - tb[0]) + Math.Abs(Node[v][2] - tb[2])) * Cell / WalkMs);
            while (heap.Count > 0)
            {
                long top = heap.Min; heap.Remove(top); int u = (int)(top & 0xFFFFFF); if (!done.Add(u)) continue;
                if (u == b) { var path = new List<int> { b }; while (prev.ContainsKey(path[path.Count - 1])) path.Add(prev[path[path.Count - 1]]); path.Reverse(); return path; }
                for (int e = 0; e < Adj[u].Length; e++)
                {
                    int v = Adj[u][e]; float nd = dist[u] + Cost[u][e]; float old;
                    if (!dist.TryGetValue(v, out old) || nd < old) { dist[v] = nd; prev[v] = u; heap.Add(Pack(nd + h(v), v)); }
                }
            }
            return null;
        }
    }
}
