// TownGen (v0.64.0, 2026-11-04): A GENERATED, FUNCTIONAL SETTLEMENT -- a different one on every spawn (a seed).
// Owner, 2026-11-04: "every room needs a function. You should be able to build a generator to allow this facility to randomize the
// functional rooms on every spawn"; "I dont like the spine idea ... you will need a better way to connect the buildings"; "farm plots
// and algae farms do not function inside" -> checked in the game's code (research/block_mechanics.md): the FARM PLOT does not read the
// sun (it needs power, water by conveyor, a sealed room with oxygen on airless worlds), the ALGAE FARM, OXYGEN FARM and SOLAR PANEL
// need a clear 100 m line to the sun (any block, glass too, shades them); "the town should have a population proportionate to the
// amount of beds"; "unpowered farm plots do not continue to produce"; DLC blocks allowed.
//
// PROGRAM (from the seed): population P = 16-40 (GAME CHOICE range); P beds. Plumbing per IPC Table 2902.1 (dormitories): 1 water
// closet per 10, 1 shower per 8. Seats in the mess for half the people at a time (GAME CHOICE: two sittings). Farm plots: 1 per person
// (GAME CHOICE until the food model is measured). One medical room per 20 people (the only respawn point: research 5). Optional rooms by
// chance: lab, storage. Power: batteries for 12 hours of the average load (GAME CHOICE), wind turbines and roof solar for the rest.
// HOW IT WORKS AS A MACHINE (all on ONE grid, research 4/6):
//   * UNDER-FLOOR SERVICE LAYER (y = -1): conveyor junctions under every building and every corridor -- the town's utilidor. Every
//     block that needs a conveyor stands on a floor cell that is itself a conveyor junction (its port faces down, the junction's faces
//     up and down), so ice, water, oxygen, algae and parts reach every machine.
//   * LIFE SUPPORT: ice in a large container -> oxygen generator -> the air vent in every building (each building is a sealed room:
//     armour, round airtight windows, conveyor floor, slide doors). Ice -> irrigation system -> water to the farm plots.
//   * FOOD: farm plots (indoor, watered) and algae farms on the roofs (outdoors, sun) -> food processor in the mess.
//   * RESPAWN: medical rooms (powered, owned by the player's faction: Game/Station.cs sets the owner).
//   * POWER: batteries inside; solar panels flat on every roof (outdoors, two-sided); wind turbines on masts with their centre >= 25 m
//     over the ground and 20 m clear around (WindTurbine: OptimalGroundClearance 25, RaycasterSize 20).
// LAYOUT: buildings on a lot grid, living ones on one side, plant ones on the other (GAME CHOICE zoning); corridors run between
// neighbouring buildings along the RELATIVE NEIGHBOURHOOD GRAPH of the building centres (Toussaint 1980: the short links with no
// shorter way round -- no long spine), routed round the buildings. Every building also has its own airlock exit (two doors) and stairs.
// One floor level (the floor 1 m over the highest ground under the town), pillars to the real ground.
// Pure C#: Tests/TownGenCheck.cs checks mounts, sealed rooms, the conveyor network, power, code and that seeds differ.
using System;
using System.Collections.Generic;
using System.Linq;

namespace HopelessBiosphere.Settlement
{
    public sealed class Placed
    {
        public BlockDef Def; public int X, Y, Z; public Dir Fwd = Dir.Forward, Up = Dir.Up; public string Role = ""; public int Building = -1; public int Grid = -1;   // Grid: CityGen (v0.65.0) puts each building and each walkway on its own grid
        public List<int[]> Cells = new List<int[]>();
        public string Type { get { return Def.Type; } } public string Subtype { get { return Def.Subtype; } }
    }

    public sealed class TownGen
    {
        public const double Cell = 2.5, ClearanceM = 1.0, MaxTravelM = 61.0;
        public sealed class Bldg { public string Kind; public int X0, Z0, W, D, H; public int Id; public List<string> Items = new List<string>(); public int Beds; }
        public readonly List<Placed> Blocks = new List<Placed>(); public readonly List<Bldg> Buildings = new List<Bldg>();
        public readonly List<int[]> Exits = new List<int[]>(); public readonly List<int[]> Links = new List<int[]>();
        public int Seed, Population, Beds, Toilets, Showers, Seats, FarmPlots, MedicalRooms, Pillars, MaxPillar; public double FloorBottomM, OriginUpM;
        public double LoadMW, AverageMW, BatteryMWh, SolarMW, WindMW; public string Report = "", Program = "";
        public int X0, X1, Z0, Z1;
        readonly Dictionary<long, Placed> _cells = new Dictionary<long, Placed>();
        Random _r;

        static long K(int x, int y, int z) { return ((long)(x + 8192) << 40) | ((long)(y + 8192) << 20) | (long)(z + 8192); }
        public Placed At(int x, int y, int z) { Placed b; _cells.TryGetValue(K(x, y, z), out b); return b; }
        public bool Free(int x, int y, int z) { return !_cells.ContainsKey(K(x, y, z)); }

        /// <summary>The cells a block of this definition and orientation fills when its min corner is at (x, y, z), and the shift that
        /// maps a local cell to it (cell = min + T(local) - lo).</summary>
        public static List<int[]> CellsOf(BlockDef d, Dir f, Dir u, int x, int y, int z, out int[] lo)
        {
            var raw = new List<int[]>(); lo = new[] { int.MaxValue, int.MaxValue, int.MaxValue };
            for (int i = 0; i < d.SX; i++) for (int j = 0; j < d.SY; j++) for (int k = 0; k < d.SZ; k++) { var t = Orient.T(f, u, i, j, k); raw.Add(t); for (int a = 0; a < 3; a++) lo[a] = Math.Min(lo[a], t[a]); }
            var l = lo; return raw.Select(t => new[] { x + t[0] - l[0], y + t[1] - l[1], z + t[2] - l[2] }).ToList();
        }
        public bool Fits(BlockDef d, Dir f, Dir u, int x, int y, int z) { int[] lo; return CellsOf(d, f, u, x, y, z, out lo).All(c => Free(c[0], c[1], c[2])); }
        public Placed Put(string key, int x, int y, int z, Dir f, Dir u, string role, int bld = -1)
        {
            var d = Catalog.Get(key); if (d == null) throw new InvalidOperationException("no catalog entry " + key);
            int[] lo; var cells = CellsOf(d, f, u, x, y, z, out lo);
            foreach (var c in cells) if (!Free(c[0], c[1], c[2])) throw new InvalidOperationException("two blocks in one cell at " + c[0] + "," + c[1] + "," + c[2] + ": " + key + " (" + role + ") and " + At(c[0], c[1], c[2]).Subtype + " (" + At(c[0], c[1], c[2]).Role + ")");
            var p = new Placed { Def = d, X = x, Y = y, Z = z, Fwd = f, Up = u, Role = role, Building = bld, Cells = cells };
            foreach (var c in cells) _cells[K(c[0], c[1], c[2])] = p; Blocks.Add(p); return p;
        }
        /// <summary>The conveyor ports of a placed block: (cell, outward direction).</summary>
        /// <summary>v0.67.1: does this block seal the face of its cell 'cell' that points along dir, by a single-cell seal (BlockDef.SealCells)?</summary>
        public static bool SealsCell(Placed p, int[] cell, int[] dir)
        {
            if (p == null || p.Def.SealCells.Count == 0) return false; int[] lo; CellsOf(p.Def, p.Fwd, p.Up, p.X, p.Y, p.Z, out lo);
            foreach (var kv in p.Def.SealCells)
            {
                var t = Orient.T(p.Fwd, p.Up, kv.Key[0], kv.Key[1], kv.Key[2]); var v = Orient.FaceIn(p.Fwd, p.Up, kv.Value);
                if (p.X + t[0] - lo[0] == cell[0] && p.Y + t[1] - lo[1] == cell[1] && p.Z + t[2] - lo[2] == cell[2] && v[0] == dir[0] && v[1] == dir[1] && v[2] == dir[2]) return true;
            }
            return false;
        }
        public static IEnumerable<int[][]> PortsOf(Placed p)
        {
            int[] lo; CellsOf(p.Def, p.Fwd, p.Up, p.X, p.Y, p.Z, out lo);
            foreach (var kv in p.Def.Ports)
            { var t = Orient.T(p.Fwd, p.Up, kv.Key[0], kv.Key[1], kv.Key[2]); var c = new[] { p.X + t[0] - lo[0], p.Y + t[1] - lo[1], p.Z + t[2] - lo[2] }; yield return new[] { c, Orient.FaceIn(p.Fwd, p.Up, kv.Value) }; }
        }
        /// <summary>The first orientation (preferring the given ones) in which the block fits at (x, y, z) and has a port at a bottom cell
        /// pointing Down (onto the conveyor floor), or null.</summary>
        Dir[] PortDown(string key, int x, int y, int z, params Dir[][] prefer)
        {
            var d = Catalog.Get(key);
            foreach (var o in prefer.Concat(Orient.All()))
            {
                if (!Fits(d, o[0], o[1], x, y, z)) continue;
                var p = new Placed { Def = d, X = x, Y = y, Z = z, Fwd = o[0], Up = o[1] };
                if (PortsOf(p).Any(q => q[1][1] == -1 && q[0][1] == y)) return o;
            }
            return null;
        }

        // ---------------------------------------------------------------- the program
        public static TownGen Make(int seed, Func<int, int, double> groundM)
        {
            var t = new TownGen { Seed = seed, _r = new Random(seed) };
            t.MakeProgram(); Stage("program"); t.Layout(); Stage("layout"); t.Build(groundM); Stage("build"); t.Power(); return t;
        }

        /// <summary>Progress hook (tests and the game log): called after each stage with the stage name.</summary>
        public static Action<string> OnStage;
        static void Stage(string s) { var h = OnStage; if (h != null) h(s); }
        void MakeProgram()
        {
            Population = 16 + _r.Next(25); Beds = Population;
            Toilets = (Population + 9) / 10; Showers = (Population + 7) / 8;               // IPC Table 2902.1, dormitories
            Seats = (Population + 1) / 2; FarmPlots = Population; MedicalRooms = (Population + 19) / 20;
            int perDorm = 8 + _r.Next(5); int left = Population;
            while (left > 0) { int n = Math.Min(left, perDorm); var b = NewB("Quarters"); b.Beds = n; left -= n; }
            NewB("Mess"); NewB("Medical"); NewB("Life support"); NewB("Power");
            int gh = FarmPlots <= 20 ? 1 : 2; for (int i = 0; i < gh; i++) NewB("Greenhouse");
            NewB("Workshop"); NewB("Operations");
            if (_r.NextDouble() < 0.6) NewB("Lab"); if (_r.NextDouble() < 0.5) NewB("Storage");
            Program = "population " + Population + " (" + Beds + " beds in " + Buildings.Count(b => b.Kind == "Quarters") + " quarters), " + Buildings.Count + " buildings: " + string.Join(", ", Buildings.Select(b => b.Kind));
        }
        Bldg NewB(string kind) { var b = new Bldg { Kind = kind, Id = Buildings.Count }; Buildings.Add(b); return b; }

        /// <summary>Interior size (x along the long walls, z across, height) per building kind: enough wall bays for its items with a
        /// clear middle aisle (two rows of items, one aisle row between: depth 3 inside, 5 outside; GAME CHOICE proportions).</summary>
        void Size(Bldg b)
        {
            int bays;
            switch (b.Kind)
            {
                case "Quarters": bays = b.Beds + (b.Beds + 9) / 10 + (b.Beds + 7) / 8 + 1; b.H = 1; break;   // beds + toilets + showers + vent
                case "Mess": bays = (Seats + 1) / 2 + 3; b.H = 1; break;                                       // tables (2 seats) + kitchen + processor + vent
                case "Greenhouse": bays = (FarmPlots / Buildings.Count(x => x.Kind == "Greenhouse")) + 2; b.H = 2; break;  // plots + irrigation + vent
                case "Medical": bays = MedicalRooms * 6 + 2; b.H = 1; break;   // a medical room is 2 x 2 cells
                case "Life support": bays = 8; b.H = 3; break;   // ice container (3x3x3), generator, vent
                case "Power": bays = 8; b.H = 1; break;
                case "Workshop": bays = 9; b.H = 4; break;       // refinery (2x4x2), assembler, container
                default: bays = 8; b.H = 1; break;
            }
            // + 3: door and exit cells keep their bays clear
            int inner = Math.Max(5, (bays + 1) / 2 + 3); b.W = inner + 2; b.D = b.Kind == "Life support" || b.Kind == "Workshop" ? 9 : 5;
        }

        // ---------------------------------------------------------------- layout: lots, zones, the relative neighbourhood graph
        void Layout()
        {
            foreach (var b in Buildings) Size(b);
            var living = Buildings.Where(b => b.Kind == "Quarters" || b.Kind == "Mess" || b.Kind == "Medical" || b.Kind == "Lab" || b.Kind == "Operations").ToList();
            var plant = Buildings.Except(living).ToList();
            Shuffle(living); Shuffle(plant);
            int lotW = Buildings.Max(b => b.W) + 10, lotD = Buildings.Max(b => b.D) + 10;   // gap 10 cells (25 m): corridor + airlock + stairs
            int cols = (int)Math.Ceiling(Math.Sqrt(Buildings.Count * 1.5));
            int i = 0;
            foreach (var b in living.Concat(plant))
            {
                int cx = i % cols, cz = i / cols; i++;
                int jx = _r.Next(3) - 1, jz = _r.Next(3) - 1;                                  // a little irregular (GAME CHOICE)
                b.X0 = cx * lotW + (lotW - b.W) / 2 + jx; b.Z0 = cz * lotD + (lotD - b.D) / 2 + jz;
            }
            // relative neighbourhood graph on the centres: i-j is a link unless some k is nearer to both
            var c = Buildings.Select(b => new[] { b.X0 + b.W / 2.0, b.Z0 + b.D / 2.0 }).ToList();
            Func<int, int, double> d = (a, q) => Math.Sqrt(Math.Pow(c[a][0] - c[q][0], 2) + Math.Pow(c[a][1] - c[q][1], 2));
            for (int a = 0; a < c.Count; a++) for (int q = a + 1; q < c.Count; q++)
            {
                bool keep = true; for (int k = 0; k < c.Count && keep; k++) if (k != a && k != q && Math.Max(d(a, k), d(q, k)) < d(a, q)) keep = false;
                if (keep) Links.Add(new[] { a, q });
            }
            X0 = Buildings.Min(b => b.X0) - 14; X1 = Buildings.Max(b => b.X0 + b.W) + 14; Z0 = Buildings.Min(b => b.Z0) - 14; Z1 = Buildings.Max(b => b.Z0 + b.D) + 14;
        }
        void Shuffle<T>(List<T> l) { for (int i = l.Count - 1; i > 0; i--) { int j = _r.Next(i + 1); var x = l[i]; l[i] = l[j]; l[j] = x; } }

        bool InBuilding(int x, int z, int pad) { foreach (var b in Buildings) if (x >= b.X0 - pad && x < b.X0 + b.W + pad && z >= b.Z0 - pad && z < b.Z0 + b.D + pad) return true; return false; }
        Bldg BuildingAt(int x, int z) { foreach (var b in Buildings) if (x >= b.X0 && x < b.X0 + b.W && z >= b.Z0 && z < b.Z0 + b.D) return b; return null; }

        // ---------------------------------------------------------------- build
        void Build(Func<int, int, double> groundM)
        {
            // the floor level: 1 m over the highest ground under any building
            double top = double.MinValue; foreach (var b in Buildings) for (int x = b.X0; x < b.X0 + b.W; x++) for (int z = b.Z0; z < b.Z0 + b.D; z++) top = Math.Max(top, groundM(x, z));
            FloorBottomM = top + ClearanceM; OriginUpM = FloorBottomM + Cell / 2;
            Func<int, int, double> g = (x, z) => (groundM(x, z) - OriginUpM) / Cell;
            // corridors first (paths), so building doors know where they are
            var paths = new List<List<int[]>>(); var doors = new List<int[]>();   // door: x, z, building, out-dir x, out-dir z
            foreach (var l in Links) { var p = Route(Buildings[l[0]], Buildings[l[1]], doors); if (p != null) paths.Add(p); } Stage("routes");
            var pathSet = new HashSet<long>(); foreach (var p in paths) foreach (var c in p) pathSet.Add(K(c[0], 0, c[1]));
            foreach (var b in Buildings) Shell(b, doors); Stage("shells");
            Corridors(pathSet); Stage("corridors");
            // exits before the furniture, so their inner cells stay clear (furniture keeps off cells next to doors)
            foreach (var b in Buildings) { bool w = Exit(b, g, pathSet, -1), e = Exit(b, g, pathSet, 1); if (!w && !e) Missing.Add("exit of " + b.Kind); } Stage("exits");
            foreach (var b in Buildings) Furnish(b); Stage("furniture");
            Roofs(); Turbines(g); Stage("roofs and turbines");
            // pillars: building perimeters every 3 cells, corridor cells every 3 (top at y = -2 under the service layer of corridors;
            // y = -1 under building walls, where there is no service layer)
            foreach (var b in Buildings)
                for (int x = b.X0; x < b.X0 + b.W; x++) for (int z = b.Z0; z < b.Z0 + b.D; z++)
                {
                    bool edge = x == b.X0 || x == b.X0 + b.W - 1 || z == b.Z0 || z == b.Z0 + b.D - 1; if (!edge) continue;
                    bool corner = (x == b.X0 || x == b.X0 + b.W - 1) && (z == b.Z0 || z == b.Z0 + b.D - 1);
                    if (corner || (x - b.X0 + z - b.Z0) % 3 == 0) Pillar(x, z, Free(x, -1, z) ? -1 : -2, g);
                }
            Stage("building pillars"); int n = 0; foreach (long key in pathSet) { int x = (int)((key >> 40) - 8192), z = (int)((key & 0xFFFFF) - 8192); if (n++ % 3 == 0) Pillar(x, z, -2, g); }
        }

        /// <summary>A corridor between two buildings: from a cell outside a's wall to a cell outside b's wall, on the cells at least 2 away
        /// from every other building (room for the corridor's own walls), breadth-first (shortest). Records a door at each end.</summary>
        List<int[]> Route(Bldg a, Bldg b, List<int[]> doors)
        {
            Func<Bldg, List<int[]>> starts = bb =>
            {
                var l = new List<int[]>();
                for (int x = bb.X0 + 1; x < bb.X0 + bb.W - 1; x++) { l.Add(new[] { x, bb.Z0 - 1, x, bb.Z0, 0, -1 }); l.Add(new[] { x, bb.Z0 + bb.D, x, bb.Z0 + bb.D - 1, 0, 1 }); }
                for (int z = bb.Z0 + 1; z < bb.Z0 + bb.D - 1; z++) { l.Add(new[] { bb.X0 - 1, z, bb.X0, z, -1, 0 }); l.Add(new[] { bb.X0 + bb.W, z, bb.X0 + bb.W - 1, z, 1, 0 }); }
                return l;
            };
            var goal = new Dictionary<long, int[]>(); foreach (var s in starts(b)) goal[K(s[0], 0, s[1])] = s;
            var prev = new Dictionary<long, long>(); var q = new Queue<int[]>(); var startOf = new Dictionary<long, int[]>();
            foreach (var s in starts(a)) { long k = K(s[0], 0, s[1]); if (!prev.ContainsKey(k)) { prev[k] = -1; startOf[k] = s; q.Enqueue(new[] { s[0], s[1] }); } }
            while (q.Count > 0)
            {
                var c = q.Dequeue(); long ck = K(c[0], 0, c[1]);
                if (goal.ContainsKey(ck))
                {
                    var path = new List<int[]>(); long k = ck; while (k != -1) { int x = (int)((k >> 40) - 8192), z = (int)((k & 0xFFFFF) - 8192); path.Add(new[] { x, z }); k = prev[k]; }
                    path.Reverse(); var s0 = startOf[K(path[0][0], 0, path[0][1])]; var g0 = goal[ck];
                    doors.Add(new[] { s0[2], s0[3], a.Id, s0[4], s0[5] }); doors.Add(new[] { g0[2], g0[3], b.Id, g0[4], g0[5] });
                    return path;
                }
                foreach (var dd in new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } })
                {
                    int nx = c[0] + dd[0], nz = c[1] + dd[1]; long nk = K(nx, 0, nz); if (prev.ContainsKey(nk)) continue;
                    if (nx < X0 || nx > X1 || nz < Z0 || nz > Z1) continue;
                    bool nearOther = false; foreach (var o in Buildings) if (o != a && o != b && nx >= o.X0 - 2 && nx < o.X0 + o.W + 2 && nz >= o.Z0 - 2 && nz < o.Z0 + o.D + 2) nearOther = true;
                    if (nearOther || InBuilding(nx, nz, 0)) continue;
                    if (!goal.ContainsKey(nk) && (InBuilding(nx, nz, 1) && !(starts(a).Any(s => s[0] == nx && s[1] == nz)))) continue;   // keep off the walls except at the ends
                    prev[nk] = ck; q.Enqueue(new[] { nx, nz });
                }
            }
            return null;
        }

        /// <summary>A building's shell: conveyor service layer (y = -1) under the inside, floor (y = 0; conveyor where a machine will
        /// stand, armour elsewhere), walls with round airtight windows, doors where corridors meet it, roof at y = H + 1.</summary>
        void Shell(Bldg b, List<int[]> doors)
        {
            int x1 = b.X0 + b.W - 1, z1 = b.Z0 + b.D - 1;
            for (int x = b.X0; x <= x1; x++) for (int z = b.Z0; z <= z1; z++)
            {
                bool edge = x == b.X0 || x == x1 || z == b.Z0 || z == z1;
                if (!edge) Put("LargeBlockConveyor", x, -1, z, Dir.Forward, Dir.Up, "service layer", b.Id);
                Put("LargeBlockArmorBlock", x, b.H + 1, z, Dir.Forward, Dir.Up, b.Kind + " roof", b.Id);
                if (edge)
                {
                    Put("LargeBlockArmorBlock", x, 0, z, Dir.Forward, Dir.Up, b.Kind + " floor", b.Id);
                    var dr = doors.FirstOrDefault(d => d[0] == x && d[1] == z && d[2] == b.Id);
                    for (int y = 1; y <= b.H; y++)
                    {
                        if (y == 1 && dr != null) { Put("LargeBlockSlideDoor", x, 1, z, Orient.Of(new[] { dr[3], 0, dr[4] }), Dir.Up, "door " + b.Kind, b.Id); continue; }
                        bool corner = (x == b.X0 || x == x1) && (z == b.Z0 || z == z1);
                        bool win = !corner && y == 1 && ((z == b.Z0 || z == z1) ? (x - b.X0) % 2 == 0 : (z - b.Z0) % 2 == 0);
                        if (win) { var o = Orient.PaneOut(z == b.Z0 ? new[] { 0, 0, -1 } : z == z1 ? new[] { 0, 0, 1 } : x == b.X0 ? new[] { -1, 0, 0 } : new[] { 1, 0, 0 }); Put("Window1x1Flat", x, y, z, o[0], o[1], "window", b.Id); }   // v0.66.0: flat panes (owner: the round ones "look horrible")
                        else Put("LargeBlockArmorBlock", x, y, z, Dir.Forward, Dir.Up, b.Kind + " wall", b.Id);
                    }
                    if (dr != null && Free(x, -1, z)) Put("LargeBlockConveyor", x, -1, z, Dir.Forward, Dir.Up, "service layer", b.Id);   // the utilidor passes under the door
                }
            }
        }

        /// <summary>The corridors: conveyor service layer and floor under the path, walls (round airtight windows every second cell) on the
        /// path's sides, roof. Floor and roof also run under and over the walls.</summary>
        void Corridors(HashSet<long> path)
        {
            var wallSet = new HashSet<long>();
            foreach (long k in path)
            {
                int x = (int)((k >> 40) - 8192), z = (int)((k & 0xFFFFF) - 8192);
                if (Free(x, -1, z)) Put("LargeBlockConveyor", x, -1, z, Dir.Forward, Dir.Up, "service layer");
                if (Free(x, 0, z)) Put("LargeBlockArmorBlock", x, 0, z, Dir.Forward, Dir.Up, "corridor floor");
                if (Free(x, 2, z)) Put("LargeBlockArmorBlock", x, 2, z, Dir.Forward, Dir.Up, "corridor roof");
                foreach (var d in new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 }, new[] { 1, 1 }, new[] { 1, -1 }, new[] { -1, 1 }, new[] { -1, -1 } })
                { int nx = x + d[0], nz = z + d[1]; if (path.Contains(K(nx, 0, nz)) || BuildingAt(nx, nz) != null) continue; wallSet.Add(K(nx, 0, nz)); }
            }
            foreach (long k in wallSet)
            {
                int x = (int)((k >> 40) - 8192), z = (int)((k & 0xFFFFF) - 8192);
                if (Free(x, 0, z)) Put("LargeBlockArmorBlock", x, 0, z, Dir.Forward, Dir.Up, "corridor floor");
                if (Free(x, 2, z)) Put("LargeBlockArmorBlock", x, 2, z, Dir.Forward, Dir.Up, "corridor roof");
                if (!Free(x, 1, z)) continue;
                int[] pn = null; foreach (var d4 in new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } }) if (path.Contains(K(x - d4[0], 0, z - d4[1]))) pn = new[] { d4[0], 0, d4[1] };   // outward: away from the corridor
                bool win = ((x + z) & 1) == 0 && pn != null;
                if (win) { var o = Orient.PaneOut(pn); Put("Window1x1Flat", x, 1, z, o[0], o[1], "corridor window"); } else Put("LargeBlockArmorBlock", x, 1, z, Dir.Forward, Dir.Up, "corridor wall");
            }
        }

        // ---------------------------------------------------------------- the functional interiors
        /// <summary>Wall bays: the cells inside along the two long walls (z = Z0+1 and z = Z0+D-2), x from X0+1 to X0+W-2, skipping
        /// cells in front of a door. Machines that need the conveyor turn their port down onto a conveyor floor cell.</summary>
        void Furnish(Bldg b)
        {
            int xa = b.X0 + 1, xb = b.X0 + b.W - 2, zf = b.Z0 + 1, zk = b.Z0 + b.D - 2;
            var bays = new List<int[]>();   // x, z, inward dir z (toward the aisle)
            for (int x = xa; x <= xb; x++) { bays.Add(new[] { x, zf, 1 }); bays.Add(new[] { x, zk, -1 }); }
            bays = bays.Where(c => !DoorNear(c[0], c[1])).ToList();
            Func<int[], Dir> toWall = c => c[2] > 0 ? Dir.Forward : Dir.Backward;     // Front of the block to the wall behind it
            Func<int[], Dir> toAisle = c => c[2] > 0 ? Dir.Backward : Dir.Forward;
            int bi = 0;
            Func<int[]> next = () => { while (bi < bays.Count) { var c = bays[bi++]; if (Free(c[0], 1, c[1])) return c; } return null; };
            // every building is a sealed room: one air vent on the conveyor floor
            PutMachine(b, "", "AirVent", next(), "air vent");
            switch (b.Kind)
            {
                case "Quarters":
                    for (int i = 0; i < b.Beds; i++) { var c = next(); if (c == null) break; Put("LargeBlockBed", c[0], 1, c[1], toWall(c), Dir.Up, "bed", b.Id); }
                    for (int i = 0; i < (b.Beds + 9) / 10; i++) { var c = next(); if (c == null) break; Put("LargeBlockToilet", c[0], 1, c[1], toAisle(c), Dir.Up, "toilet", b.Id); }
                    for (int i = 0; i < (b.Beds + 7) / 8; i++) { var c = next(); if (c == null) break; Put("LargeBlockBathroom", c[0], 1, c[1], toWall(c), Dir.Up, "shower", b.Id); }
                    break;
                case "Mess":
                    PutMachine(b, "FoodProcessor", "FoodProcessor", next(), "food processor");
                    { var c = next(); if (c != null) Put("LargeBlockKitchen", c[0], 1, c[1], toWall(c), Dir.Up, "kitchen", b.Id); }
                    for (int i = 0; i < (Seats + 1) / 2; i++) { var c = next(); if (c == null) break; Put("LargeBlockDeskChairless", c[0], 1, c[1], toWall(c), Dir.Up, "table", b.Id); }
                    break;
                case "Greenhouse":
                    PutMachine(b, "IrrigationSystem", "IrrigationSystem", next(), "irrigation");
                    while (true) { var c = next(); if (c == null) break; if (CountRole("farm plot") >= FarmPlots) break; PutMachine(b, "LargeBlockFarmPlot", "LargeBlockFarmPlot", c, "farm plot"); }
                    break;
                case "Medical":
                    for (int i = 0; i < MedicalRooms; i++) { var c = next(); if (c == null) break; TryPut(b, "LargeMedicalRoom", c, "medical room"); }
                    break;
                case "Life support":
                    PutMachine(b, "", "OxygenGenerator", next(), "oxygen generator");
                    PutMachine(b, "", "OxygenGenerator", next(), "oxygen generator");
                    { var c = next(); if (c != null) PutMachine(b, "LargeBlockLargeContainer", "LargeBlockLargeContainer", c, "ice store"); }
                    break;
                case "Power":
                    while (true) { var c = next(); if (c == null) break; Put("LargeBlockBatteryBlock", c[0], 1, c[1], toWall(c), Dir.Up, "battery", b.Id); }
                    break;
                case "Workshop":
                    { var c = next(); if (c != null) PutMachine(b, "LargeRefinery", "LargeRefinery", c, "refinery"); }
                    { var c = next(); if (c != null) PutMachine(b, "LargeAssembler", "LargeAssembler", c, "assembler"); }
                    { var c = next(); if (c != null) PutMachine(b, "LargeBlockLargeContainer", "LargeBlockLargeContainer", c, "parts store"); }
                    break;
                case "Operations": case "Lab":
                    while (true) { var c = next(); if (c == null) break; if (bi % 3 == 0) Put("LargeLCDPanel", c[0], 1, c[1], toWall(c), Dir.Up, "status screen", b.Id); else Put("LargeBlockDesk", c[0], 1, c[1], toWall(c), Dir.Up, b.Kind == "Lab" ? "lab desk" : "desk", b.Id); }
                    break;
                case "Storage":
                    while (true) { var c = next(); if (c == null) break; Put("LargeBlockLockers", c[0], 1, c[1], toWall(c), Dir.Up, "lockers", b.Id); }
                    break;
            }
            Light(b);
            for (int x = xa; x <= xb; x++) for (int z = zf; z <= zk; z++) if (Free(x, 0, z)) Put("LargeBlockArmorBlock", x, 0, z, Dir.Forward, Dir.Up, b.Kind + " floor", b.Id);
            b.Items = Blocks.Where(p => p.Building == b.Id && p.Y >= 1 && p.Y <= b.H).Select(p => p.Role).Distinct().ToList();
        }
        int CountRole(string r) { int n = 0; foreach (var p in Blocks) if (p.Role == r) n++; return n; }
        bool DoorNear(int x, int z) { foreach (var d in new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } }) { var p = At(x + d[0], 1, z + d[1]); if (p != null && p.Role.StartsWith("door")) return true; } return false; }
        void Light(Bldg b) { int z = b.Z0 + b.D / 2; for (int x = b.X0 + 2; x < b.X0 + b.W - 1; x += 3) if (Free(x, b.H, z)) Put("SmallLight", x, b.H, z, Dir.Down, Dir.Forward, "light", b.Id); }

        /// <summary>A machine that needs the conveyor: an orientation with a port pointing down at its bottom cell; the floor cell under
        /// that port becomes a conveyor junction (it joins the service layer below).</summary>
        void PutMachine(Bldg b, string sub, string key, int[] c, string role)
        {
            if (c == null) return; key = sub != "" ? sub : key; var d = Catalog.Get(key);
            var spots = new List<int[]>();
            for (int x = b.X0 + 1; x <= b.X0 + b.W - 2; x++) for (int z = b.Z0 + 1; z <= b.Z0 + b.D - 2; z++) spots.Add(new[] { x, z });
            foreach (var sp in spots.OrderBy(q => Math.Abs(q[0] - c[0]) + Math.Abs(q[1] - c[1])))
            {
                var o = PortDown(key, sp[0], 1, sp[1], new[] { Dir.Forward, Dir.Up }, new[] { Dir.Backward, Dir.Up });
                if (o == null) continue;
                int[] lo; var cells = CellsOf(d, o[0], o[1], sp[0], 1, sp[1], out lo);
                if (cells.Any(q => q[1] > b.H || q[0] < b.X0 + 1 || q[0] > b.X0 + b.W - 2 || q[2] < b.Z0 + 1 || q[2] > b.Z0 + b.D - 2)) continue;
                if (b.D <= 5 && cells.Any(q => q[2] == b.Z0 + b.D / 2)) continue;                           // keep the aisle clear in narrow buildings
                if (b.D > 5 && cells.Any(q => q[2] == b.Z0 + b.D / 2 && q[1] == 1 && (q[0] == b.X0 + 1 || q[0] == b.X0 + b.W - 2))) continue;   // and the aisle ends
                if (cells.Any(q => DoorNear(q[0], q[2]))) continue;
                var p = Put(key, sp[0], 1, sp[1], o[0], o[1], role, b.Id);
                foreach (var pt in PortsOf(p)) if (pt[1][1] == -1 && pt[0][1] == 1 && Free(pt[0][0], 0, pt[0][2])) Put("LargeBlockConveyor", pt[0][0], 0, pt[0][2], Dir.Forward, Dir.Up, "conveyor floor", b.Id);
                return;
            }
            Missing.Add(role + " in " + b.Kind);
        }
        public readonly List<string> Missing = new List<string>();
        void TryPut(Bldg b, string key, int[] c, string role)
        {
            var d = Catalog.Get(key);
            var spots = new List<int[]>(); for (int x = b.X0 + 1; x <= b.X0 + b.W - 2; x++) for (int z = b.Z0 + 1; z <= b.Z0 + b.D - 2; z++) spots.Add(new[] { x, z });
            foreach (var sp in spots.OrderBy(q => Math.Abs(q[0] - c[0]) + Math.Abs(q[1] - c[1])))
                foreach (var o in Orient.All())
                {
                    if (o[1] != Dir.Up) continue; int[] lo; var cells = CellsOf(d, o[0], o[1], sp[0], 1, sp[1], out lo);
                    if (cells.Any(q => !Free(q[0], q[1], q[2]) || q[1] != 1 || q[0] < b.X0 + 1 || q[0] > b.X0 + b.W - 2 || q[2] < b.Z0 + 1 || q[2] > b.Z0 + b.D - 2 || DoorNear(q[0], q[2]))) continue;
                    // the entrance side is UNKNOWN (research 5): keep a free floor cell on at least two sides
                    Put(key, sp[0], 1, sp[1], o[0], o[1], role, b.Id); return;
                }
            Missing.Add(role + " in " + b.Kind);
        }

        /// <summary>Each building's own exit: a door in an outside wall cell that faces open ground, an airlock cell (floor, side walls,
        /// roof), an outer door, a landing, then stairs to the ground.</summary>
        /// <summary>end = -1 (west) or +1 (east): exits are tried nearest that end first. Every building gets one at each end where the
        /// ground allows (IBC 1017.2 travel distance; a long building with one exit gave 80 m).</summary>
        bool Exit(Bldg b, Func<int, int, double> g, HashSet<long> path, int end)
        {
            var cand = new List<int[]>();
            for (int x = b.X0 + 1; x < b.X0 + b.W - 1; x++) { cand.Add(new[] { x, b.Z0, 0, -1 }); cand.Add(new[] { x, b.Z0 + b.D - 1, 0, 1 }); }
            for (int z = b.Z0 + 1; z < b.Z0 + b.D - 1; z++) { cand.Add(new[] { b.X0, z, -1, 0 }); cand.Add(new[] { b.X0 + b.W - 1, z, 1, 0 }); }
            double ex = end < 0 ? b.X0 : b.X0 + b.W - 1, ez = b.Z0 + b.D / 2.0;
            foreach (var c in cand.OrderBy(q => Math.Abs(q[0] - ex) + Math.Abs(q[1] - ez) + _r.NextDouble() * 0.1))
            {
                int dx = c[2], dz = c[3]; var w = At(c[0], 1, c[1]); if (w == null || !(w.Role.EndsWith(" wall") || w.Role == "window")) continue;
                var inside = At(c[0] - dx, 1, c[1] - dz); if (inside != null && inside.Role != "light") continue;   // the cell inside must be clear
                if (DoorNear(c[0], c[1])) continue;
                double drop = 0 - 0.5 - g(c[0] + dx * 3, c[1] + dz * 3); int run = 3 + 2 * Math.Max(0, (int)Math.Ceiling(drop)) + 1;   // airlock 2 + landing 1 + 2 cells per stair
                bool clear = true;
                for (int k = 1; k <= run && clear; k++) for (int s2 = -1; s2 <= 1 && clear; s2++) { int x = c[0] + dx * k + (dz != 0 ? s2 : 0), z = c[1] + dz * k + (dx != 0 ? s2 : 0); if (BuildingAt(x, z) != null || path.Contains(K(x, 0, z)) || !Free(x, 0, z) || !Free(x, 1, z) || !Free(x, 2, z)) clear = false; }
                if (!clear) continue;
                // replace the wall cell with the inner door
                _cells.Remove(K(c[0], 1, c[1])); Blocks.Remove(w);
                Dir outD = Orient.Of(new[] { dx, 0, dz }); Dir side = Orient.Of(new[] { dz, 0, dx });
                Put("LargeBlockSlideDoor", c[0], 1, c[1], outD, Dir.Up, "door " + b.Kind + " (airlock inner)", b.Id);
                int ax = c[0] + dx, az = c[1] + dz;                                                // the airlock cell
                Put("LargeBlockArmorBlock", ax, 0, az, Dir.Forward, Dir.Up, "airlock floor", b.Id); Put("LargeBlockArmorBlock", ax, 2, az, Dir.Forward, Dir.Up, "airlock roof", b.Id);
                foreach (int s in new[] { -1, 1 }) { int sx = ax + (dz != 0 ? s : 0), sz = az + (dx != 0 ? s : 0); for (int y = 0; y <= 2; y++) Put("LargeBlockArmorBlock", sx, y, sz, Dir.Forward, Dir.Up, "airlock wall", b.Id); }
                int ox = ax + dx, oz = az + dz;
                Put("LargeBlockArmorBlock", ox, 0, oz, Dir.Forward, Dir.Up, "airlock floor", b.Id); Put("LargeBlockArmorBlock", ox, 2, oz, Dir.Forward, Dir.Up, "airlock roof", b.Id);
                Put("LargeBlockSlideDoor", ox, 1, oz, outD, Dir.Up, "exit door", b.Id); Exits.Add(new[] { ox, oz });
                Stairs(ox + dx, oz + dz, dx, dz, g);
                return true;
            }
            return false;
        }

        void Stairs(int x, int z, int dx, int dz, Func<int, int, double> g)
        {
            Put("LargeBlockArmorBlock", x, 0, z, Dir.Forward, Dir.Up, "landing"); Pillar(x, z, -1, g, true);
            Dir dir = Orient.Of(new[] { dx, 0, dz }); int cx = x + dx, cz = z + dz;
            for (int k = 0; k < 60; k++)
            {
                int y = -k, lx = cx + dx, lz = cz + dz; double walkLow = y - 0.5;
                if (g(cx, cz) >= y + 0.5 - 0.05) break; if (g(lx, lz) > walkLow + 0.5) break;
                if (!Free(cx, y, cz) || !Free(lx, y, lz)) break;
                Put("LargeStairs", Math.Min(cx, lx), y, Math.Min(cz, lz), dir, Dir.Up, "stairs");
                Pillar(lx, lz, y - 1, g, true); cx += 2 * dx; cz += 2 * dz;
                if (g(cx - dx, cz - dz) >= walkLow - 0.3) break;
            }
        }

        void Pillar(int x, int z, int top, Func<int, int, double> g, bool armourTop = false)
        {
            if (!Free(x, top, z)) return; double gv = g(x, z); int yb = (int)Math.Floor(gv + 0.5); if (yb > top) return;
            if (double.IsNaN(gv) || top - yb > 120) throw new InvalidOperationException("pillar at " + x + "," + z + " from " + top + " to " + yb + " (ground " + gv + ", origin " + OriginUpM + ", floor " + FloorBottomM + ", buildings " + Buildings.Count + ")");   // 300 m: something is wrong
            for (int y = top; y >= yb; y--) { if (!Free(x, y, z)) return; if (y == yb) Put("LargeBlockArmorBlock", x, y, z, Dir.Forward, Dir.Up, "footing"); else if (y == top && armourTop) Put("LargeBlockArmorBlock", x, y, z, Dir.Forward, Dir.Up, "stair support"); else Put("LargeInteriorPillar", x, y, z, Dir.Forward, Dir.Up, "pillar"); }
            Pillars++; MaxPillar = Math.Max(MaxPillar, top - yb + 1);
        }

        // ---------------------------------------------------------------- outdoors: roofs (sun) and wind
        /// <summary>Roofs: algae farms (sun) on the greenhouse and mess roofs, solar panels (two-sided, lying flat, Front down) on the
        /// others, antenna and beacon on Operations. Nothing outdoors stands under anything (100 m sun line).</summary>
        void Roofs()
        {
            foreach (var b in Buildings)
            {
                int y = b.H + 2;
                if (b.Kind == "Operations") { TryRoof(b, "LargeBlockRadioAntenna", y, Dir.Forward, Dir.Up, "antenna"); TryRoof(b, "LargeBlockBeacon", y, Dir.Forward, Dir.Up, "beacon"); }
                if (b.Kind == "Greenhouse" || b.Kind == "Mess") { while (TryRoof(b, "LargeBlockAlgaeFarm", y, Dir.Up, Dir.Forward, "algae farm")) { } continue; }
                while (TryRoof(b, "LargeBlockSolarPanel", y, Dir.Down, Dir.Forward, "solar panel")) { }
            }
        }
        bool TryRoof(Bldg b, string key, int y, Dir f, Dir u, string role)
        {
            var d = Catalog.Get(key);
            for (int x = b.X0; x < b.X0 + b.W; x++) for (int z = b.Z0; z < b.Z0 + b.D; z++)
            {
                int[] lo; var cells = CellsOf(d, f, u, x, y, z, out lo);
                if (cells.Any(q => !Free(q[0], q[1], q[2]) || q[0] < b.X0 || q[0] >= b.X0 + b.W || q[2] < b.Z0 || q[2] >= b.Z0 + b.D)) continue;
                Put(key, x, y, z, f, u, role, b.Id); return true;
            }
            return false;
        }

        /// <summary>Wind turbines: a mast of armour beside the Power building, the turbine's bottom layer at >= 25 m (+ one block, GAME
        /// CHOICE margin) over the ground there and above every roof within 20 m; 2 or 3 turbines (GAME CHOICE, sized in Power()).</summary>
        void Turbines(Func<int, int, double> g)
        {
            var pw = Buildings.First(b => b.Kind == "Power"); int count = 2; int made = 0;   // two, opposite sides: > 8 cells apart
            int maxRoof = Buildings.Max(b => b.H + 1);
            var spots = new List<int[]> { new[] { pw.X0 - 3, pw.Z0 + pw.D / 2 }, new[] { pw.X0 + pw.W + 1, pw.Z0 + pw.D / 2 }, new[] { pw.X0 + pw.W / 2 - 1, pw.Z0 - 3 }, new[] { pw.X0 + pw.W / 2 - 1, pw.Z0 + pw.D + 1 } };
            foreach (var s in spots)
            {
                if (made >= count) break;
                int mx = s[0] + 1, mz = s[1];   // the mast under the turbine's centre column
                double groundU = g(mx, mz); int needY = (int)Math.Ceiling(groundU + 25.0 / Cell + 1); int ty = Math.Max(needY, maxRoof + 2);
                int[] lo; var cells = CellsOf(Catalog.Get("LargeBlockWindTurbine"), Dir.Forward, Dir.Up, s[0], ty, s[1] - 1, out lo);
                if (cells.Any(q => !Free(q[0], q[1], q[2]))) continue;
                bool ok = true; for (int y = ty - 1; y >= 0 && ok; y--) if (!Free(mx, y, mz)) ok = false; if (!ok) continue;
                // the mast is held to the building by an armour arm at y = 1 (power runs through the grid)
                int ax = mx, az = mz; int bx = mx < pw.X0 ? pw.X0 : mx >= pw.X0 + pw.W ? pw.X0 + pw.W - 1 : mx, bz = mz < pw.Z0 ? pw.Z0 : mz >= pw.Z0 + pw.D ? pw.Z0 + pw.D - 1 : mz;
                var arm = new List<int[]>(); int cx2 = ax, cz2 = az; while (Math.Abs(cx2 - bx) + Math.Abs(cz2 - bz) > 1) { if (cx2 != bx) cx2 += Math.Sign(bx - cx2); else cz2 += Math.Sign(bz - cz2); arm.Add(new[] { cx2, cz2 }); }
                if (arm.Any(a => !Free(a[0], 1, a[1]))) continue;
                for (int y = ty - 1; y >= 0; y--) Put("LargeBlockArmorBlock", mx, y, mz, Dir.Forward, Dir.Up, "mast");
                foreach (var a in arm) Put("LargeBlockArmorBlock", a[0], 1, a[1], Dir.Forward, Dir.Up, "mast arm");
                Pillar(mx, mz, -1, g);
                Put("LargeBlockWindTurbine", s[0], ty, s[1] - 1, Dir.Forward, Dir.Up, "wind turbine"); made++;
            }
        }

        // ---------------------------------------------------------------- power budget
        /// <summary>Peak load = every consumer working (sbc / code values in Catalog). Average load: 25 % of the machines' working load
        /// plus everything small (GAME CHOICE duty). Batteries: 12 h of the average (GAME CHOICE). Supply: turbines 0.4 MW each, solar
        /// 0.16 MW each at full sun (both depend on wind and sun in game).</summary>
        void Power()
        {
            double machines = 0, small = 0; foreach (var p in Blocks) { if (p.Def.PowerIn >= 0.01) machines += p.Def.PowerIn; else small += p.Def.PowerIn; }
            LoadMW = machines + small; AverageMW = 0.25 * machines + small;
            int bats = Blocks.Count(p => p.Subtype == "LargeBlockBatteryBlock"); BatteryMWh = bats * 3;
            SolarMW = Blocks.Count(p => p.Subtype == "LargeBlockSolarPanel") * 0.16; WindMW = Blocks.Count(p => p.Subtype == "LargeBlockWindTurbine") * 0.4;
            Stage("power counted");
            Report = "seed " + Seed + ": " + Program + "; " + Blocks.Count + " blocks; " + Links.Count + " corridors; " + Exits.Count + " exits; peak load " + LoadMW.ToString("F2") + " MW, average " + AverageMW.ToString("F2")
                + " MW; batteries " + BatteryMWh + " MWh (" + (BatteryMWh / Math.Max(1e-6, AverageMW)).ToString("F0") + " h); wind " + WindMW.ToString("F1") + " MW, solar " + SolarMW.ToString("F1") + " MW; floor " + FloorBottomM.ToString("F1") + " m, pillars " + Pillars + " (longest " + MaxPillar + ")"
                + (Missing.Count > 0 ? "; NOT PLACED: " + string.Join(", ", Missing) : "");
        }
    }
}
