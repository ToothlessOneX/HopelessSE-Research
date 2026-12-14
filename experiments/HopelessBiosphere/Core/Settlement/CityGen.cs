// CityGen (v0.65.0, 2026-11-04): A GENERATED CITY OF INDEPENDENT, LINKED, MULTI-STORY FACILITIES -- 10 to 100 buildings, a new one
// on every seed. Owner, 2026-11-04: "extend the city generator to create those rooms to be more like independent linked multi story
// facilities with varying floor counts like a real city and to have a configurable size like 10-100 buildings".
//
// INDEPENDENT: every building is its OWN static grid with its own life support (an oxygen generator holding its own ice: 4 m3
//   inventory, CubeBlocks_Production.sbc; ice 0.37 L/kg, PhysicalItems.sbc), its own conveyor riser, air vents on every floor,
//   batteries for >= 12 h of its own average load, solar on its own roof (and a wind turbine where the roof is >= 25 m over the
//   ground), its own ground-floor exits with stairs to its own ground. Each building stands on ITS OWN ground: its ground floor is
//   1 m over the highest ground under it (no single town floor level any more).
// LINKED: enclosed walkways (each its own grid) join neighbouring buildings along the relative neighbourhood graph of the building
//   centres (Toussaint 1980), at the lowest floor both buildings have, routed round the other buildings, on pillars. All floors sit on
//   one shared lattice (2 cells a story), so any two buildings have floors at the same heights. A walkway is not a pressurised room
//   (its grid does not include the doors, which belong to the buildings: SE seals rooms per grid).
// MULTI-STORY, VARYING FLOOR COUNTS: floors are drawn per building type from the measured US distribution (EIA CBECS 2018, Table B10,
//   number of buildings by number of floors; thousands): Lodging 62/85/29/28/4 (1/2/3/4-9/10+), Office 544/273/105/38/9, Health care
//   80/36/13/8/1, Food service 217/47/Q/Q/N, Education 278/111/26/23/Q, Warehouse 846/137/19/Q/N (Q, N: withheld or none -> 0).
//   Inside the 4-9 and 10+ bins: weight 1/k^2 (GAME CHOICE; Schlapfer et al. 2015, arXiv 1512.00946: heights are heavy-tailed).
//   Taller buildings stand nearer the centre (same paper: average height falls with distance from the centre); plant buildings
//   (greenhouse, workshop, storage) on the edge (GAME CHOICE zoning).
// A STORY: floor slab (1 cell) + room (1 cell, 2.5 m: IBC 1208.2 >= 7 ft 6 in) = 2 cells; the workshop is one high bay (4 cells: the
//   refinery is 4 tall). STAIRS: an enclosed switchback stair core (IBC 1023) at the west end, a second one at the east end when the
//   building has >= 4 floors or is >= 22 cells long (GAME CHOICE reading of IBC 1006.3.4 single-exit limits); two LargeStairs per
//   flight: rise 1 over run 2 = 26.6 deg (IRC R311.7.5 range). A door into the core on every floor.
// POPULATION = BEDS. Residential floors hold one bed per 200 gross ft2 (18.58 m2: IBC Table 1004.5 residential occupant load), with
//   toilets 1 per 10 and showers 1 per 8 on every floor (IPC Table 2902.1, dormitories). Services are sized from the population:
//   mess seats for half the people at a time (GAME CHOICE, two sittings; a table seats 2), medical rooms 2.75 per 1000 people and at
//   least 1 (OECD 2022 US hospital beds per 1000; the medical room is also the respawn point), farm plots for FoodGrownShare of the
//   people's food at 1.91 plots per person fed (v0.66.0: measured from the game's hunger, meal and growth code; see PlotsPerPersonFed).
// Pure C#: Tests/CityGenCheck.cs checks every rule.
using System;
using System.Collections.Generic;
using System.Linq;

namespace HopelessBiosphere.Settlement
{
    public sealed class CityGen
    {
        public const double Cell = 2.5, ClearanceM = 1.0, MaxTravelM = 61.0, OccupantM2 = 18.58, BedsPer1000 = 2.75, IcePerGeneratorKg = 10000;
        public const int MinBuildings = 10, MaxBuildings = 100, Depth = 8, WalkGrid = 1000, GapX = 12, GapZ = 11;
        // v0.66.0 VEHICLES, measured from Keen's own vehicles (research/tools/vehicle_sizes.py -> research/vehicle_sizes.tsv; 88 prefabs:
        // trade-station sale ships and rovers, respawn and encounter vehicles; length x width x height, m). Small-grid ships (38): median
        // 8.0 x 6.5 x 3.5, max 12.0 x 13.0 x 5.5. Small-grid rovers (11; the legacy "Lunar Scout mk.2" record is the Eco Mk2 measured with its
        // main grid on its side and is left out): median 6.8 x 4.4 x 3.8, max 11.0 x 5.5 x 5.6. Large-grid ships (28, median 42.5 m long)
        // do not fit a city hangar and are not served.
        public static readonly double[] ShipMaxM = { 12.0, 13.0, 5.5 }, RoverMaxM = { 11.0, 5.5, 5.6 };
        public const double BayClearM = 1.0;   // GAME CHOICE: >= 1 m clear on each side and above (UFC 4-211-01 Table 2-1 governs real hangars; its values could not be read)
        public const int ShipSegs = 6, RoverSegs = 3;   // hangar door segments (2.5 m each, 7.5 m tall): 15 m >= 13 + 2; 7.5 m >= 5.5 + 2
        public const int PeoplePerRoverBay = 50, PeoplePerShipBay = 100;   // GAME CHOICE
        // FOOD (v0.66.0, measured from the game): hunger 0.062 points per 100 frames (MyFoodStat.Update100, FoodConsumptionRate 1) on a
        // 0-100 bar = 134 points per person-hour; a meal adds MaxValue x Value per second for Time s (MyEntityStatRegenEffect.Update);
        // the best plant-only meal, Spaghetti (3 grain, 1 vegetable, 1 mushroom), gives 71 points; a plot grows a crop in 20 min x
        // the seed's GrowthTimeMultiplier (grain 1.5, vegetables 1.0, mushrooms 0.6) and gives 2-4 items, one kept as seed
        // (EntityComponents.sbc, PhysicalItems_Food.sbc, Blueprints_Food.sbc) -> 1.91 farm plots feed one person fully.
        public const double PlotsPerPersonFed = 1.91;
        public static double FoodGrownShare = 0.10;   // GAME CHOICE: the share of the city's food grown in it (real cities bring most food in)
        public static int PlotsFor(int people) { return (int)Math.Ceiling(people * PlotsPerPersonFed * FoodGrownShare); }
        public const double WarehouseShare = 1004.0 / 5918;   // CBECS 2018 Table B10: warehouse and storage buildings / all commercial buildings

        public sealed class Bldg
        {
            public List<string> Items = new List<string>(); public int Id, X0, Z0, W, D = Depth, Bays, Floors = 1, Base, RoomH = 1, Beds; public string Kind; public bool CoreW, CoreE;
            public bool Vehicle { get { return Kind == "Hangar" || Kind == "Garage"; } }
            public bool HighBay { get { return Vehicle || Kind == "Warehouse"; } }
            public int Segs { get { return Kind == "Hangar" ? ShipSegs : RoverSegs; } }
            public int Out = -1;   // the door wall of a hangar or garage: -1 = the Z0 wall (doors face -z), +1 = the Z1 wall
            public int DoorZ { get { return Out < 0 ? Z0 : Z1; } }
            public int BayX(int k) { return X0 + 3 + (Segs + 1) * k; }   // first door segment of bay k (a 2-cell utility strip at the west end)
            public double MaxGroundU, LoadMW, AverageMW, BatteryMWh; public List<int> FloorBeds = new List<int>();
            public int X1 { get { return X0 + W - 1; } }
            public int Z1 { get { return Z0 + D - 1; } }
            public int Slab(int f) { return Base + 2 * f; }
            public int Room(int f) { return Slab(f) + 1; }
            public int RoofY { get { return Slab(Floors - 1) + RoomH + 1; } }
            public int Rx0 { get { return CoreW ? X0 + 4 : X0 + 1; } }
            public int Rx1 { get { return CoreE ? X1 - 4 : X1 - 1; } }
            public int RiserX { get { return CoreW ? X0 + 3 : X0 + 1; } }
            public int RiserZ { get { return Z0 + 3; } }
            public bool Plant { get { return Kind == "Greenhouse" || Kind == "Workshop" || Kind == "Storage" || Kind == "Warehouse" || Kind == "Hangar" || Kind == "Garage"; } }
            public bool InFoot(int x, int z, int pad) { return x >= X0 - pad && x <= X1 + pad && z >= Z0 - pad && z <= Z1 + pad; }
        }
        public sealed class Walk { public int Id, A, B, Y; public List<int[]> Path = new List<int[]>(); public int Grid { get { return WalkGrid + Id; } } }

        public readonly List<Placed> Blocks = new List<Placed>(); public readonly List<Bldg> Buildings = new List<Bldg>();
        public readonly List<Walk> Walks = new List<Walk>(); public readonly List<int[]> Links = new List<int[]>();
        public readonly List<int[]> Exits = new List<int[]>(); public readonly List<string> Missing = new List<string>();
        public int ShrunkFloors, Seed, Size, Population, Tables, MedicalNeed, PlotNeed, Pillars, MaxPillar, FailedLinks; public double OriginUpM;
        public int X0, X1, Z0, Z1; public string Report = "", Program = "";
        readonly Dictionary<long, Placed> _cells = new Dictionary<long, Placed>(); readonly HashSet<long> _cols = new HashSet<long>();
        Random _r; Func<int, int, double> _g;

        static long K(int x, int y, int z) { return ((long)(x + 8192) << 40) | ((long)(y + 8192) << 20) | (long)(z + 8192); }
        static long C2(int x, int z) { return K(x, 0, z); }
        public Placed At(int x, int y, int z) { Placed b; _cells.TryGetValue(K(x, y, z), out b); return b; }
        public bool Free(int x, int y, int z) { return !_cells.ContainsKey(K(x, y, z)); }
        bool Fits(BlockDef d, Dir f, Dir u, int x, int y, int z) { int[] lo; foreach (var c in TownGen.CellsOf(d, f, u, x, y, z, out lo)) if (!Free(c[0], c[1], c[2])) return false; return true; }
        Placed Put(string key, int x, int y, int z, Dir f, Dir u, string role, int grid, int bld = -1)
        {
            var d = Catalog.Get(key); if (d == null) throw new InvalidOperationException("no catalog entry " + key);
            int[] lo; var cells = TownGen.CellsOf(d, f, u, x, y, z, out lo);
            foreach (var c in cells) if (!Free(c[0], c[1], c[2])) throw new InvalidOperationException("two blocks in one cell at " + c[0] + "," + c[1] + "," + c[2] + ": " + key + " (" + role + ") and " + At(c[0], c[1], c[2]).Subtype + " (" + At(c[0], c[1], c[2]).Role + ")");
            var p = new Placed { Def = d, X = x, Y = y, Z = z, Fwd = f, Up = u, Role = role, Building = bld, Grid = grid, Cells = cells };
            foreach (var c in cells) _cells[K(c[0], c[1], c[2])] = p; Blocks.Add(p); return p;
        }
        void Remove(Placed p) { foreach (var c in p.Cells) _cells.Remove(K(c[0], c[1], c[2])); Blocks.Remove(p); }
        Placed Arm(int x, int y, int z, string role, Bldg b) { return Put("LargeBlockArmorBlock", x, y, z, Dir.Forward, Dir.Up, role, b.Id, b.Id); }

        // ================================================================ the program
        /// <summary>Progress hook (tests and the game log).</summary>
        public static Action<string> OnStage;
        static void Stage(string s) { var h = OnStage; if (h != null) h(s); }

        /// <summary>A well-mixed seed (splitmix64): System.Random's first draws are correlated for nearby seeds.</summary>
        static int Mix(int seed, int n) { ulong z = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL + (ulong)(uint)n * 0xBF58476D1CE4E5B9UL; z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL; z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL; z ^= z >> 31; return (int)(z & 0x7FFFFFFF); }
        public static CityGen Make(int seed, int buildings, Func<int, int, double> groundM)
        {
            var t = new CityGen { Seed = seed, Size = Math.Max(MinBuildings, Math.Min(MaxBuildings, buildings)), _r = new Random(Mix(seed, buildings)) };
            t.MakeProgram(); Stage("program"); t.Layout(); Stage("layout"); t.Build(groundM); t.Power(); t.Tubes(); return t;
        }

        /// <summary>2026-11-05: the program stage only (building kinds, floors, sizes), the same random draws as Make: for statistics
        /// over many seeds (Tests/CityGenCheck C9 drew 200 whole cities, 48 s, to read the floors).</summary>
        public static CityGen ProgramOnly(int seed, int buildings)
        {
            var t = new CityGen { Seed = seed, Size = Math.Max(MinBuildings, Math.Min(MaxBuildings, buildings)), _r = new Random(Mix(seed, buildings)) };
            t.MakeProgram(); return t;
        }

        // CBECS 2018 Table B10 (thousands of buildings with 1, 2, 3, 4-9, 10+ floors)
        static readonly Dictionary<string, double[]> FloorDist = new Dictionary<string, double[]>
        {
            { "Residential", new double[] { 62, 85, 29, 28, 4 } },      // Lodging
            { "Operations", new double[] { 544, 273, 105, 38, 9 } },    // Office
            { "Clinic", new double[] { 80, 36, 13, 8, 1 } },            // Health care
            { "Mess", new double[] { 217, 47, 0, 0, 0 } },              // Food service
            { "Lab", new double[] { 278, 111, 26, 23, 0 } },            // Education
            { "Greenhouse", new double[] { 846, 137, 19, 0, 0 } },      // Warehouse and storage
            { "Storage", new double[] { 846, 137, 19, 0, 0 } },
            { "Workshop", new double[] { 1, 0, 0, 0, 0 } },             // one high bay (the refinery is 4 cells tall)
            { "Warehouse", new double[] { 1, 0, 0, 0, 0 } },            // one high bay: large cargo containers are 3 cells tall (CBECS warehouses: 84 % one floor)
            { "Hangar", new double[] { 1, 0, 0, 0, 0 } },               // one high bay: 7.5 m doors
            { "Garage", new double[] { 1, 0, 0, 0, 0 } },
        };
        public static double[] Dist(string kind) { return FloorDist[kind]; }
        // footprint length in cells (GAME CHOICE ranges; depth is always 8: 6 inside)
        static readonly Dictionary<string, int[]> LenRange = new Dictionary<string, int[]>
        { { "Residential", new[] { 14, 22 } }, { "Operations", new[] { 12, 20 } }, { "Clinic", new[] { 12, 16 } }, { "Mess", new[] { 14, 20 } },
          { "Lab", new[] { 12, 16 } }, { "Greenhouse", new[] { 14, 22 } }, { "Storage", new[] { 10, 14 } }, { "Workshop", new[] { 12, 16 } } };

        int DrawFloors(string kind)
        {
            var w = FloorDist[kind]; double sum = w.Sum(), r = _r.NextDouble() * sum; int bin = 0; while (bin < 4 && r >= w[bin]) { r -= w[bin]; bin++; }
            if (bin < 3) return bin + 1;
            int lo = bin == 3 ? 4 : 10, hi = bin == 3 ? 9 : 15; double s = 0; for (int k = lo; k <= hi; k++) s += 1.0 / (k * k);
            double q = _r.NextDouble() * s; for (int k = lo; k <= hi; k++) { q -= 1.0 / (k * k); if (q <= 0) return k; } return hi;
        }
        Bldg NewB(string kind) { var b = new Bldg { Id = Buildings.Count, Kind = kind }; Buildings.Add(b); Shape(b); return b; }
        void Shape(Bldg b)
        {
            b.Floors = DrawFloors(b.Kind); b.RoomH = b.Kind == "Workshop" || b.HighBay ? 4 : 1; b.D = Depth;
            if (b.Kind == "Hangar") { b.Bays = 2 + _r.Next(3); b.W = (ShipSegs + 1) * b.Bays + 3; }          // 2-4 ship bays (GAME CHOICE)
            else if (b.Kind == "Garage") { b.Bays = 3 + _r.Next(4); b.W = (RoverSegs + 1) * b.Bays + 3; }   // 3-6 rover bays (GAME CHOICE)
            else if (b.Kind == "Warehouse") { b.Bays = 3 + _r.Next(4); b.W = 3 * b.Bays + 4; b.D = 9; }        // 3-6 containers a row, two rows and an aisle
            else { var lr = LenRange[b.Kind]; b.W = lr[0] + _r.Next(lr[1] - lr[0] + 1); }
            b.CoreW = b.Floors > 1; b.CoreE = b.Floors >= 4 || (b.Floors > 1 && b.W >= 22);
            if (b.CoreE && b.W < 18) b.W = 18;   // two cores leave >= 8 cells of room
        }
        // bays per floor: rows 1 and 6 along the long walls, rows 3 and 4 back to back with a cross aisle every 6th cell
        static int BaysUB(Bldg b) { int L = b.Rx1 - b.Rx0 + 1; return 2 * L + 2 * (L - 2 - (L - 2) / 6); }
        static int BedsUB(Bldg b, int f)
        {
            int L = b.Rx1 - b.Rx0 + 1; int occ = (int)Math.Floor(L * 6 * Cell * Cell / OccupantM2); int bays = BaysUB(b) - (f == 0 ? 2 : 0);
            int n = occ; while (n > 0 && n + (n + 9) / 10 + (n + 7) / 8 > bays) n--; return n;
        }
        // conservative capacity of a service building (fewer than the furnishing will reach): doors, vent, riser, utility, batteries
        static int CapLB(Bldg b, int per) { int s = 0; for (int f = 0; f < b.Floors; f++) s += Math.Max(0, BaysUB(b) - 8 - (f == 0 ? 10 : 0)) / per; return s; }

        /// <summary>Medical rooms (2 x 2 cells) a clinic holds: they fit only on the island rows 3-4, between the cross aisles, off the
        /// room's end cells, one fewer on the ground floor (the oxygen generator and batteries).</summary>
        static int MedCap(Bldg b)
        {
            int run = 0, n = 0; for (int x = b.Rx0 + 1; x <= b.Rx1 - 1; x++) { if ((x - b.Rx0) % 6 == 5) { n += run / 2; run = 0; } else run++; } n += run / 2;
            return Math.Max(0, (n - 1) * b.Floors - 2);   // cautious: doors, batteries and the vent take island cells too
        }
        /// <summary>The program: the fixed civic set, then the LARGEST number of residential buildings whose people the services can
        /// still serve within the city's size: for r = all spare lots down to 1, r residential (drawn once, in order) give the people
        /// (upper bound of beds); service buildings are added kind by kind until each need is met; the first r that fits wins. Lots
        /// left over become offices, labs and warehouses (GAME CHOICE fillers). Every building's floors are drawn from CBECS for its
        /// own type, so the shares stay unbiased.</summary>
        void MakeProgram()
        {
            foreach (var k in new[] { "Operations", "Clinic", "Mess", "Greenhouse", "Workshop", "Warehouse", "Garage", "Hangar" }) NewB(k);
            if (Size >= 12 && _r.NextDouble() < 0.6) NewB("Lab");
            int fixedN = Buildings.Count, slots = Size - fixedN;
            var pool = new List<Bldg>(); for (int i = 0; i < slots; i++) { var b = new Bldg { Kind = "Residential" }; Shape(b); pool.Add(b); }
            var extraPool = new Dictionary<string, List<Bldg>>();   // service buildings drawn once per kind, reused by every r
            Func<string, int, Bldg> extra = (k, i) => { List<Bldg> l; if (!extraPool.TryGetValue(k, out l)) extraPool[k] = l = new List<Bldg>(); while (l.Count <= i) { var b = new Bldg { Kind = k }; Shape(b); l.Add(b); } return l[i]; };
            List<Bldg> chosenExtras = null; int chosenR = -1;
            for (int r = slots; r >= 1 && chosenExtras == null; r--)
            {
                int P = pool.Take(r).Sum(b => Enumerable.Range(0, b.Floors).Sum(f => BedsUB(b, f)));
                var extras = new List<Bldg>(); var have = Buildings.Concat(extras);
                Func<string, IEnumerable<Bldg>> of = k => Buildings.Where(b => b.Kind == k).Concat(extras.Where(b => b.Kind == k));
                var needs = new[] {
                    Tuple.Create("Greenhouse", (Func<bool>)(() => of("Greenhouse").Sum(b => CapLB(b, 1)) >= PlotsFor(P))),
                    Tuple.Create("Mess", (Func<bool>)(() => of("Mess").Sum(b => CapLB(b, 1)) >= (P + 1) / 2)),
                    Tuple.Create("Clinic", (Func<bool>)(() => of("Clinic").Sum(b => MedCap(b)) >= Math.Max(1, (int)Math.Ceiling(P * BedsPer1000 / 1000)))),
                    Tuple.Create("Garage", (Func<bool>)(() => of("Garage").Sum(b => b.Bays) >= (P + PeoplePerRoverBay - 1) / PeoplePerRoverBay)),
                    Tuple.Create("Hangar", (Func<bool>)(() => of("Hangar").Sum(b => b.Bays) >= (P + PeoplePerShipBay - 1) / PeoplePerShipBay)),
                    Tuple.Create("Warehouse", (Func<bool>)(() => of("Warehouse").Count() >= Math.Round(WarehouseShare * (Size - r)))) };
                bool over = false;
                foreach (var nd in needs) { int i = 0; while (!nd.Item2() && !over) { extras.Add(extra(nd.Item1, i++)); if (r + extras.Count > slots) over = true; } if (over) break; }
                if (!over) { chosenExtras = extras; chosenR = r; }
            }
            if (chosenExtras == null)
            {   // too few lots for even one residential's people: one residential, cut floors until its services fit (or say so)
                chosenR = 1; chosenExtras = new List<Bldg>(); var last = pool[0];
                while (last.Floors > 1) { last.Floors--; last.CoreW = last.Floors > 1; last.CoreE = last.Floors >= 4 || (last.Floors > 1 && last.W >= 22); ShrunkFloors++; if (Enumerable.Range(0, last.Floors).Sum(f => BedsUB(last, f)) <= 40) break; }
            }
            foreach (var b in pool.Take(chosenR).Concat(chosenExtras)) { b.Id = Buildings.Count; Buildings.Add(b); }
            var fill = new[] { "Operations", "Lab", "Warehouse" }; int fi = 0;
            while (Buildings.Count < Size) NewB(fill[fi++ % fill.Length]);
            Program = Buildings.Count + " buildings: " + string.Join(", ", Buildings.GroupBy(b => b.Kind).Select(g => g.Count() + " " + g.Key)) + "; floors " + string.Join(" ", Buildings.GroupBy(b => b.Floors).OrderBy(g => g.Key).Select(g => g.Key + "x" + g.Count()));
        }

        // ================================================================ layout: lots by height (tall in the centre), the relative neighbourhood graph
        void Layout()
        {
            int lotW = Buildings.Max(b => b.W) + GapX, lotD = Buildings.Max(b => b.D) + GapZ;
            int n = Buildings.Count; int cols = Math.Max(1, (int)Math.Round(Math.Sqrt(n * lotD / (double)lotW))); int rows = (n + cols - 1) / cols;
            var lots = new List<int[]>(); for (int i = 0; i < cols; i++) for (int j = 0; j < rows; j++) lots.Add(new[] { i * lotW, j * lotD });
            double cx = (cols - 1) * lotW / 2.0, cz = (rows - 1) * lotD / 2.0;
            lots = lots.OrderBy(l => Math.Sqrt(Math.Pow(l[0] - cx, 2) + Math.Pow(l[1] - cz, 2)) + _r.NextDouble() * 0.5).ToList();
            var order = Buildings.OrderByDescending(b => b.Floors + (b.Plant ? -100 : 0) + _r.NextDouble() * 0.9).ToList();
            for (int i = 0; i < order.Count; i++)
            {
                var b = order[i]; var l = lots[i];
                b.X0 = l[0] + (lotW - b.W) / 2 + _r.Next(3) - 1; b.Z0 = l[1] + (lotD - b.D) / 2 + _r.Next(3) - 1;
            }
            var c = Buildings.Select(b => new[] { b.X0 + b.W / 2.0, b.Z0 + b.D / 2.0 }).ToList();
            Func<int, int, double> d = (a, q) => Math.Sqrt(Math.Pow(c[a][0] - c[q][0], 2) + Math.Pow(c[a][1] - c[q][1], 2));
            for (int a = 0; a < c.Count; a++) for (int q = a + 1; q < c.Count; q++)
            {
                double dq = d(a, q); if (dq > 3.5 * Math.Max(lotW, lotD)) continue;
                bool keep = true; for (int k = 0; k < c.Count && keep; k++) if (k != a && k != q && Math.Max(d(a, k), d(q, k)) < dq) keep = false;
                if (keep) Links.Add(new[] { a, q });
            }
            X0 = Buildings.Min(b => b.X0) - 16; X1 = Buildings.Max(b => b.X1) + 16; Z0 = Buildings.Min(b => b.Z0) - 16; Z1 = Buildings.Max(b => b.Z1) + 16;
        }

        // ================================================================ build
        void Build(Func<int, int, double> groundM)
        {
            double minG = double.MaxValue; var maxG = new double[Buildings.Count];
            foreach (var b in Buildings) for (int x = b.X0 - 1; x <= b.X1 + 1; x++) for (int z = b.Z0 - 1; z <= b.Z1 + 1; z++) minG = Math.Min(minG, groundM(x, z));
            double org = minG + ClearanceM + Cell / 2;
            Func<Bldg, int, double> maxOf = (b, side) =>
            {   // the ground under the building and a 1-cell ring (the ramp stops at the first cell where it meets the ground, so it never
                // runs under the ground and needs no more)
                double m = double.MinValue; int z0 = b.Z0 - 1, z1 = b.Z1 + 1;
                for (int x = b.X0 - 1; x <= b.X1 + 1; x++) for (int z = z0; z <= z1; z++) m = Math.Max(m, groundM(x, z));
                return m;
            };
            // slabs sit on the even lattice so any two buildings' floors line up for walkways; a hangar or garage keeps its lowest floor
            // (one high bay; up to 2.5 m less drop = two fewer ramp cells; walkways reach it only where a floor lines up)
            Func<double, bool, int> baseOf = (m, exact) => { int y = (int)Math.Ceiling((m + ClearanceM - org) / Cell + 0.5 - 1e-9); if (!exact && (y & 1) != 0) y++; return y; };
            var rampLen = new Dictionary<int, int>(); var fitsOf = new Dictionary<int, bool>();
            // up to 3 passes: in pass 2+ every garage's planned ramp is known, so an earlier garage can turn away from a later one's ramp
            // (seed 2, 100 buildings, hilly: Garage 6 and Garage 76 faced each other 11 cells apart and neither ramp fitted)
            for (int pass = 0; pass < 3 && (pass == 0 || fitsOf.Values.Any(v => !v)); pass++)
            foreach (var b in Buildings)
            {
                if (!b.Vehicle) { maxG[b.Id] = maxOf(b, 0); continue; }
                if (pass > 0 && fitsOf.ContainsKey(b.Id) && fitsOf[b.Id] && !Buildings.Any(o2 => o2.Kind == "Garage" && fitsOf.ContainsKey(o2.Id) && !fitsOf[o2.Id] && o2.X0 <= b.X1 + 1 && o2.X1 >= b.X0 - 1)) continue;
                // the door side: simulate the ramp from each side (the Ramp rule: a 0.5-cell drop a cell until within 0.5 m of the ground) and
                // take the side whose longest ramp fits before the next building; the shorter one when both or neither fit
                int bestSide = -1; double bestLen = double.MaxValue; bool bestFits = false;
                foreach (int side in new[] { -1, 1 })
                {
                    double m = maxOf(b, side); int bs = baseOf(m, true); int len = 0, room = 0; int dz = side < 0 ? b.Z0 : b.Z1;
                    // the space in front: up to the next building, whose own planned ramp (a garage already decided) counts as part of it
                    Func<int, int, bool> taken = (x, z) => Buildings.Any(o2 => o2 != b && (o2.InFoot(x, z, 1) || (o2.Kind == "Garage" && rampLen.ContainsKey(o2.Id) && x >= o2.X0 - 1 && x <= o2.X1 + 1 && (o2.Out < 0 ? z < o2.Z0 && z >= o2.Z0 - rampLen[o2.Id] - 1 : z > o2.Z1 && z <= o2.Z1 + rampLen[o2.Id] + 1))));
                    while (room < 40 && !Enumerable.Range(b.X0, b.W).Any(x => taken(x, dz + side * (room + 1)))) room++;
                    if (b.Kind == "Garage")
                        for (int k = 0; k < b.Bays; k++) for (int sx = 0; sx < b.Segs; sx++)
                        {
                            int x = b.BayX(k) + sx; double edge = bs + 0.5; int i2 = 1;
                            for (; i2 <= 120; i2++) { double gz = (groundM(x, dz + side * (1 + i2)) - org) / Cell; if (edge <= gz + 0.2) break; edge -= 0.5; }
                            len = Math.Max(len, i2 + 1);
                        }
                    bool fits = len + 1 < room;
                    if ((fits && !bestFits) || (fits == bestFits && len < bestLen)) { bestSide = side; bestLen = len; bestFits = fits; }
                }
                b.Out = bestSide; maxG[b.Id] = maxOf(b, b.Out); if (b.Kind == "Garage") { rampLen[b.Id] = (int)bestLen; fitsOf[b.Id] = bestFits; }
            }
            OriginUpM = minG + ClearanceM + Cell / 2; double o = OriginUpM;
            var cache = new Dictionary<long, double>();
            _g = (x, z) => { long k = C2(x, z); double h; if (!cache.TryGetValue(k, out h)) { h = (groundM(x, z) - o) / Cell; cache[k] = h; } return h; };
            foreach (var b in Buildings)
            {   // ground floor slab bottom >= 1 m over the highest ground under it; slabs on the even lattice
                b.Base = baseOf(maxG[b.Id], b.Vehicle); b.MaxGroundU = (maxG[b.Id] - OriginUpM) / Cell;
            }
            foreach (var b in Buildings) { Shell(b); Core(b, true); if (b.CoreE) Core(b, false); } Stage("shells and cores");
            foreach (var b in Buildings.Where(x => x.Vehicle)) VehicleDoors(b); Stage("hangar doors and ramps");
            foreach (var b in Buildings) { bool w = Exit(b, -1), e = Exit(b, 1); if (!(w && e)) w |= Exit(b, 0); if (!w && !e) Missing.Add("exit of " + b.Kind + " " + b.Id); } Stage("exits");
            foreach (var l in Links) Walkway(Buildings[l[0]], Buildings[l[1]]); Stage("walkways");
            // residential first: the population (= beds) sizes the medical rooms and farm plots
            foreach (var b in Buildings.Where(x => x.Kind == "Residential")) Furnish(b);
            Population = Buildings.Sum(x => x.Beds); MedicalNeed = Math.Max(1, (int)Math.Ceiling(Population * BedsPer1000 / 1000)); PlotNeed = PlotsFor(Population);
            foreach (var b in Buildings.Where(x => x.Kind != "Residential")) { if (b.HighBay) FurnishBays(b); else Furnish(b); } Stage("furniture");
            foreach (var b in Buildings) Turbine(b); foreach (var b in Buildings) Roof(b); Stage("roofs");
            foreach (var b in Buildings)
                for (int x = b.X0; x <= b.X1; x++) for (int z = b.Z0; z <= b.Z1; z++)
                {
                    bool edge = x == b.X0 || x == b.X1 || z == b.Z0 || z == b.Z1; if (!edge) continue;
                    bool corner = (x == b.X0 || x == b.X1) && (z == b.Z0 || z == b.Z1);
                    if (corner || (x - b.X0 + z - b.Z0) % 3 == 0) Pillar(x, z, b.Base - 1, b.Id, b.Id);
                }
            foreach (var w in Walks) for (int i = 0; i < w.Path.Count; i++) if (i % 3 == 1 || i == w.Path.Count - 1) Pillar(w.Path[i][0], w.Path[i][1], w.Y - 1, w.Grid, -1);
            Stage("pillars");
        }

        /// <summary>The shell: perimeter walls on every room level (flat windows, sealed by their pane face), slab edges, the roof.</summary>
        void Shell(Bldg b)
        {
            var slabs = new HashSet<int>(); for (int f = 0; f < b.Floors; f++) slabs.Add(b.Slab(f));
            var doors = new HashSet<long>();   // hangar door openings: the front wall (Z0) of each bay, 3 cells tall
            if (b.Vehicle) for (int k = 0; k < b.Bays; k++) for (int sx = 0; sx < b.Segs; sx++) for (int dy = 0; dy < 3; dy++) doors.Add(K(b.BayX(k) + sx, b.Room(0) + dy, b.DoorZ));
            for (int y = b.Base; y <= b.RoofY; y++)
                for (int x = b.X0; x <= b.X1; x++) for (int z = b.Z0; z <= b.Z1; z++)
                {
                    bool edge = x == b.X0 || x == b.X1 || z == b.Z0 || z == b.Z1;
                    if (y == b.RoofY) { Arm(x, y, z, edge ? b.Kind + " wall" : b.Kind + " roof", b); continue; }
                    if (!edge) continue;
                    if (slabs.Contains(y)) { Arm(x, y, z, b.Kind + " wall", b); continue; }
                    if (!Free(x, y, z) || doors.Contains(K(x, y, z))) continue;   // covered by a 2-cell window / a hangar door opening
                    bool corner = (x == b.X0 || x == b.X1) && (z == b.Z0 || z == b.Z1); int lvl = b.RoomH > 1 ? y - b.Base : 1;
                    // flat windows (owner 2026-11-04: the round ones "look horrible"): pairs of panes, a solid pier every third cell
                    bool zWall = z == b.Z0 || z == b.Z1; int i = zWall ? x - b.X0 : z - b.Z0, len = zWall ? b.W : b.D;
                    if (corner || lvl > 2 || i % 3 == 0) { Arm(x, y, z, b.Kind + " wall", b); continue; }
                    var n = zWall ? new[] { 0, 0, z == b.Z0 ? -1 : 1 } : new[] { x == b.X0 ? -1 : 1, 0, 0 }; var o = Orient.PaneOut(n);
                    int nx = zWall ? x + 1 : x, nz = zWall ? z : z + 1;
                    if (i % 3 == 1 && i + 1 <= len - 2 && Free(nx, y, nz) && !doors.Contains(K(nx, y, nz))) Put("Window1x2Flat", x, y, z, o[0], o[1], "window", b.Id, b.Id);
                    else Put("Window1x1Flat", x, y, z, o[0], o[1], "window", b.Id, b.Id);
                }
            // the conveyor riser: the slab cell and room cells of every floor (in the west core's wall line, or inside a one-floor building)
            for (int f = 0; f < b.Floors; f++) for (int y = b.Slab(f); y <= b.Room(f); y++) Put("LargeBlockConveyor", b.RiserX, y, b.RiserZ, Dir.Forward, Dir.Up, "riser", b.Id, b.Id);
        }

        /// <summary>A switchback stair core: two lanes (x = outer, inner) across the depth, enclosure wall beside them with a door on every
        /// floor (rows 1 / 6 alternate), flights of two LargeStairs (rise 1, run 2 each). west: at the X0 end, else at the X1 end.</summary>
        void Core(Bldg b, bool west)
        {
            if (!(west ? b.CoreW : b.CoreE)) return;
            int s = west ? 1 : -1, ex = west ? b.X0 : b.X1, LA = ex + s, LB = ex + 2 * s, WL = ex + 3 * s, F = b.Floors;
            Func<int, int> lane = f => (f % 2 == 0) ? LA : LB;
            // flights
            for (int f = 0; f < F - 1; f++)
            {
                bool up = f % 2 == 0; int x = lane(f); Dir fw = up ? Dir.Forward : Dir.Backward;   // Front faces down the slope
                Put("LargeStairs", x, b.Slab(f) + 1, b.Z0 + (up ? 2 : 4), fw, Dir.Up, "core stairs", b.Id, b.Id);
                Put("LargeStairs", x, b.Slab(f) + 2, b.Z0 + (up ? 4 : 2), fw, Dir.Up, "core stairs", b.Id, b.Id);
            }
            for (int f = 0; f < F; f++)
            {
                int sl = b.Slab(f), rm = b.Room(f), row = f % 2 == 0 ? 1 : 6;
                // slab cells of both lanes; holes over the first pair of the flight that arrives here
                for (int r = 1; r <= 6; r++)
                    foreach (int x in new[] { LA, LB })
                    {
                        if (!Free(x, sl, b.Z0 + r)) continue;
                        if (f >= 1 && x == lane(f - 1)) { bool upPrev = (f - 1) % 2 == 0; bool hole = upPrev ? (r == 2 || r == 3) : (r == 4 || r == 5); if (hole) continue; }
                        Arm(x, sl, b.Z0 + r, "core floor", b);
                    }
                for (int r = 1; r <= 6; r++)
                {
                    int z = b.Z0 + r;
                    if (Free(WL, sl, z)) Arm(WL, sl, z, "core wall", b);
                    if (!Free(WL, rm, z)) continue;
                    if (r == row) Put("LargeBlockSlideDoor", WL, rm, z, west ? Dir.Right : Dir.Left, Dir.Up, "door core", b.Id, b.Id);
                    else Arm(WL, rm, z, "core wall", b);
                }
            }
        }

        bool DoorNear(int x, int y, int z) { foreach (var d in new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } }) { var p = At(x + d[0], y, z + d[1]); if (p != null && p.Def.Air == Air.Door) return true; } return false; }

        /// <summary>A ground-floor exit (end -1 west, +1 east first): inner door in an outside wall, an airlock cell, the outer door, a
        /// landing and stairs to the ground. Every cell of its run is kept clear of walkways (reserved columns).</summary>
        bool Exit(Bldg b, int end)
        {
            int y1 = b.Room(0); var cand = new List<int[]>();
            for (int x = b.X0 + 1; x < b.X1; x++) { cand.Add(new[] { x, b.Z0, 0, -1 }); cand.Add(new[] { x, b.Z1, 0, 1 }); }
            for (int z = b.Z0 + 1; z < b.Z1; z++) { cand.Add(new[] { b.X0, z, -1, 0 }); cand.Add(new[] { b.X1, z, 1, 0 }); }
            double ex = end < 0 ? b.X0 : end > 0 ? b.X1 : b.X0 + b.W / 2.0, ez = b.Z0 + b.D / 2.0;
            foreach (var c in cand.OrderBy(q => Math.Abs(q[0] - ex) + Math.Abs(q[1] - ez) + _r.NextDouble() * 0.1))
            {
                if (end != 0 && Math.Abs(c[0] - ex) > b.W / 3.0) break;   // this end's third only (IBC 1007.1.1: exits >= 1/3 of the diagonal apart)
                int dx = c[2], dz = c[3]; var w = At(c[0], y1, c[1]); if (w == null || !(w.Role.EndsWith(" wall") || w.Role == "window")) continue;
                if (!Free(c[0] - dx, y1, c[1] - dz)) continue; if (DoorNear(c[0], y1, c[1])) continue;
                if (!Free(c[0] - dx, y1 + 1, c[1] - dz) && b.RoomH == 1 && At(c[0] - dx, y1 + 1, c[1] - dz).Role == "core stairs") continue;   // no head room
                double drop = b.Base - 0.5 - _g(c[0] + dx * 3, c[1] + dz * 3); int run = 3 + 2 * Math.Max(0, (int)Math.Ceiling(drop)) + 1;
                bool clear = true;
                for (int k = 1; k <= run && clear; k++) for (int s2 = -1; s2 <= 1 && clear; s2++)
                {
                    int x = c[0] + dx * k + (dz != 0 ? s2 : 0), z = c[1] + dz * k + (dx != 0 ? s2 : 0);
                    if (Buildings.Any(o => o.InFoot(x, z, o == b ? 0 : 1)) || _cols.Contains(C2(x, z))) clear = false;
                }
                if (!clear) continue;
                for (int k = 1; k <= run; k++) for (int s2 = -1; s2 <= 1; s2++) _cols.Add(C2(c[0] + dx * k + (dz != 0 ? s2 : 0), c[1] + dz * k + (dx != 0 ? s2 : 0)));
                Opening(w, c[0], y1, c[1]); Dir outD = Orient.Of(new[] { dx, 0, dz });
                Put("LargeBlockSlideDoor", c[0], y1, c[1], outD, Dir.Up, "door airlock inner", b.Id, b.Id);
                int ax = c[0] + dx, az = c[1] + dz;
                Arm(ax, b.Base, az, "airlock floor", b); Arm(ax, y1 + 1, az, "airlock roof", b);
                foreach (int s in new[] { -1, 1 }) { int sx = ax + (dz != 0 ? s : 0), sz = az + (dx != 0 ? s : 0); for (int y = b.Base; y <= y1 + 1; y++) Arm(sx, y, sz, "airlock wall", b); }
                int ox = ax + dx, oz = az + dz; Arm(ox, b.Base, oz, "airlock floor", b); Arm(ox, y1 + 1, oz, "airlock roof", b);
                Put("LargeBlockSlideDoor", ox, y1, oz, outD, Dir.Up, "exit door", b.Id, b.Id); Exits.Add(new[] { ox, y1, oz, b.Id });
                Stairs(b, ox + dx, oz + dz, dx, dz);
                return true;
            }
            return false;
        }
        void Stairs(Bldg b, int x, int z, int dx, int dz)
        {
            Arm(x, b.Base, z, "landing", b); Pillar(x, z, b.Base - 1, b.Id, b.Id, true);
            Dir dir = Orient.Of(new[] { dx, 0, dz }); int cx = x + dx, cz = z + dz;
            for (int k = 0; k < 60; k++)
            {
                int y = b.Base - k, lx = cx + dx, lz = cz + dz; double walkLow = y - 0.5;
                if (_g(cx, cz) >= y + 0.5 - 0.05) break; if (_g(lx, lz) > walkLow + 0.5) break;
                if (!Free(cx, y, cz) || !Free(lx, y, lz)) break;
                Put("LargeStairs", Math.Min(cx, lx), y, Math.Min(cz, lz), dir, Dir.Up, "stairs", b.Id, b.Id);
                for (int s3 = -1; s3 <= 1; s3++) { _cols.Add(C2(cx + (dz != 0 ? s3 : 0), cz + (dx != 0 ? s3 : 0))); _cols.Add(C2(lx + (dz != 0 ? s3 : 0), lz + (dx != 0 ? s3 : 0))); }
                Pillar(lx, lz, y - 1, b.Id, b.Id, true); cx += 2 * dx; cz += 2 * dz;
                if (_g(cx - dx, cz - dz) >= walkLow - 0.3) break;
            }
        }
        void Pillar(int x, int z, int top, int grid, int bld, bool armourTop = false)
        {
            if (!Free(x, top, z)) return; double gv = _g(x, z); int yb = (int)Math.Floor(gv + 0.5); if (yb > top) return;
            if (double.IsNaN(gv) || top - yb > 160) throw new InvalidOperationException("pillar at " + x + "," + z + " from " + top + " to " + yb + " (ground " + gv + ")");
            for (int y = top; y >= yb; y--)
            {
                if (!Free(x, y, z)) return;
                if (y == yb) Put("LargeBlockArmorBlock", x, y, z, Dir.Forward, Dir.Up, "footing", grid, bld);
                else if (y == top && armourTop) Put("LargeBlockArmorBlock", x, y, z, Dir.Forward, Dir.Up, "stair support", grid, bld);
                else Put("LargeInteriorPillar", x, y, z, Dir.Forward, Dir.Up, "pillar", grid, bld);
            }
            Pillars++; MaxPillar = Math.Max(MaxPillar, top - yb + 1);
        }

        // ================================================================ walkways
        /// <summary>A walkway between a and b at the lowest floor both have whose route stays over the ground: breadth-first over cells
        /// >= 2 from every other building and clear of exits and other walkways (no crossings), inside the pair's box + 12.</summary>
        void Walkway(Bldg a, Bldg b)
        {
            Func<Bldg, IEnumerable<int>> slabs = x => x.RoomH == 1 ? Enumerable.Range(0, x.Floors).Select(f => x.Slab(f)) : new[] { x.Base };
            var levels = slabs(a).Intersect(slabs(b)).OrderBy(y => y).ToList();
            foreach (int y in levels)
            {
                int[] da, db; var path = Route(a, b, y, out da, out db); if (path == null) continue;
                var w = new Walk { Id = Walks.Count, A = a.Id, B = b.Id, Y = y, Path = path }; Walks.Add(w);
                DoorAt(a, da, y + 1); DoorAt(b, db, y + 1);
                var ps = new HashSet<long>(path.Select(p => C2(p[0], p[1]))); var walls = new HashSet<long>();
                foreach (var p in path)
                {
                    Put("LargeBlockArmorBlock", p[0], y, p[1], Dir.Forward, Dir.Up, "walkway floor", w.Grid); Put("LargeBlockArmorBlock", p[0], y + 2, p[1], Dir.Forward, Dir.Up, "walkway roof", w.Grid);
                    for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++) { int nx = p[0] + dx, nz = p[1] + dz; if (ps.Contains(C2(nx, nz)) || Buildings.Any(o => o.InFoot(nx, nz, 0))) continue; walls.Add(C2(nx, nz)); }
                }
                foreach (long k in walls)
                {
                    int x = (int)((k >> 40) - 8192), z = (int)((k & 0xFFFFF) - 8192);
                    Put("LargeBlockArmorBlock", x, y, z, Dir.Forward, Dir.Up, "walkway floor", w.Grid); Put("LargeBlockArmorBlock", x, y + 2, z, Dir.Forward, Dir.Up, "walkway roof", w.Grid);
                    int[] pn = null; foreach (var d4 in new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } }) if (ps.Contains(C2(x - d4[0], z - d4[1]))) pn = new[] { d4[0], 0, d4[1] };   // outward: away from the path
                    if (pn != null && ((x + z) & 1) == 0) { var o = Orient.PaneOut(pn); Put("Window1x1Flat", x, y + 1, z, o[0], o[1], "walkway window", w.Grid); }
                    else Put("LargeBlockArmorBlock", x, y + 1, z, Dir.Forward, Dir.Up, "walkway wall", w.Grid);
                }
                foreach (long k in ps) _cols.Add(k); foreach (long k in walls) _cols.Add(k);
                return;
            }
            FailedLinks++;
        }
        /// <summary>Takes the wall block out of one cell for a door; a 2-cell flat window leaves a 1-cell pane in its other cell.</summary>
        void Opening(Placed w, int x, int y, int z)
        {
            Remove(w);
            if (w.Role == "window" && w.Cells.Count > 1) foreach (var c in w.Cells) if (!(c[0] == x && c[1] == y && c[2] == z)) Put("Window1x1Flat", c[0], c[1], c[2], w.Fwd, w.Up, "window", w.Grid, w.Building);
        }
        void DoorAt(Bldg b, int[] d, int y) { var w = At(d[0], y, d[1]); Opening(w, d[0], y, d[1]); Put("LargeBlockSlideDoor", d[0], y, d[1], Orient.Of(new[] { d[2], 0, d[3] }), Dir.Up, "door walkway", b.Id, b.Id); }

        List<int[]> Route(Bldg a, Bldg b, int y, out int[] da, out int[] db)
        {
            da = db = null; int ry = y + 1;
            Func<Bldg, List<int[]>> starts = bb =>
            {
                var l = new List<int[]>(); if (ry > bb.RoofY - 1) return l;   // (x, z outside; wall x, z; out dx, dz)
                for (int x = bb.Rx0 + 1; x <= bb.Rx1 - 1; x++) { l.Add(new[] { x, bb.Z0 - 1, x, bb.Z0, 0, -1 }); l.Add(new[] { x, bb.Z1 + 1, x, bb.Z1, 0, 1 }); }
                if (!bb.CoreW) for (int z = bb.Z0 + 2; z <= bb.Z1 - 2; z++) l.Add(new[] { bb.X0 - 1, z, bb.X0, z, -1, 0 });
                if (!bb.CoreE) for (int z = bb.Z0 + 2; z <= bb.Z1 - 2; z++) l.Add(new[] { bb.X1 + 1, z, bb.X1, z, 1, 0 });
                return l.Where(s => { var w = At(s[2], ry, s[3]); return w != null && (w.Role.EndsWith(" wall") || w.Role == "window") && !DoorNear(s[2], ry, s[3]) && Free(s[2] - s[4], ry, s[3] - s[5]) && !DoorNear(s[2] - s[4], ry, s[3] - s[5]); }).ToList();
            };
            int bx0 = Math.Min(a.X0, b.X0) - 12, bx1 = Math.Max(a.X1, b.X1) + 12, bz0 = Math.Min(a.Z0, b.Z0) - 12, bz1 = Math.Max(a.Z1, b.Z1) + 12;
            Func<int, int, bool> ok = (x, z) =>
            {
                if (x < bx0 || x > bx1 || z < bz0 || z > bz1) return false;
                foreach (var o in Buildings) if (o.InFoot(x, z, o == a || o == b ? 1 : 2)) return false;
                for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++) { if (_cols.Contains(C2(x + dx, z + dz))) return false; if (_g(x + dx, z + dz) > y - 0.6) return false; }
                return true;
            };
            Func<int, int, bool> okEnd = (x, z) =>
            {
                for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++) { int nx = x + dx, nz = z + dz; if (Buildings.Any(o => o.InFoot(nx, nz, 0))) continue; if (_cols.Contains(C2(nx, nz)) || _g(nx, nz) > y - 0.6) return false; foreach (var o in Buildings) if (o != a && o != b && o.InFoot(nx, nz, 1)) return false; }
                return true;
            };
            var sa = starts(a).Where(s => okEnd(s[0], s[1])).ToList(); var sb = starts(b).Where(s => okEnd(s[0], s[1])).ToList(); if (sa.Count == 0 || sb.Count == 0) return null;
            var goal = new Dictionary<long, int[]>(); foreach (var s in sb) goal[C2(s[0], s[1])] = s;
            var prev = new Dictionary<long, long>(); var startOf = new Dictionary<long, int[]>(); var q = new Queue<int[]>();
            foreach (var s in sa) { long k = C2(s[0], s[1]); if (prev.ContainsKey(k)) continue; prev[k] = -1; startOf[k] = s; q.Enqueue(new[] { s[0], s[1] }); }
            while (q.Count > 0)
            {
                var c = q.Dequeue(); long ck = C2(c[0], c[1]);
                if (goal.ContainsKey(ck))
                {
                    var path = new List<int[]>(); long k = ck; while (k != -1) { path.Add(new[] { (int)((k >> 40) - 8192), (int)((k & 0xFFFFF) - 8192) }); k = prev[k]; }
                    path.Reverse(); var s0 = startOf[C2(path[0][0], path[0][1])]; var g0 = goal[ck];
                    if (path.Count > 160) return null;
                    da = new[] { s0[2], s0[3], s0[4], s0[5] }; db = new[] { g0[2], g0[3], g0[4], g0[5] }; return path;
                }
                foreach (var dd in new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } })
                {
                    int nx = c[0] + dd[0], nz = c[1] + dd[1]; long nk = C2(nx, nz); if (prev.ContainsKey(nk)) continue;
                    if (!goal.ContainsKey(nk) && !ok(nx, nz)) continue;
                    prev[nk] = ck; q.Enqueue(new[] { nx, nz });
                }
            }
            return null;
        }

        // ================================================================ the functional floors
        int CountRole(string r) { int n = 0; foreach (var p in Blocks) if (p.Role == r) n++; return n; }

        /// <summary>Furniture and machines floor by floor; the slab under each floor gets conveyors from every machine port to the riser
        /// (breadth-first through the slab), the rest of the slab is armour.</summary>
        void Furnish(Bldg b)
        {
            int clinics = Math.Max(1, Buildings.Count(x => x.Kind == "Clinic")), clinicIdx = Buildings.Where(x => x.Kind == "Clinic").ToList().IndexOf(b);
            var needs = new List<int[]>[b.Floors]; var bays = new List<int[]>[b.Floors];
            for (int f = 0; f < b.Floors; f++)
            {
                needs[f] = new List<int[]>(); int ry = b.Room(f);
                Put("AirVent", b.RiserX + 1, ry, b.RiserZ, Dir.Right, Dir.Up, "air vent", b.Id, b.Id);   // Back (port) to the riser
                var l = new List<int[]>();
                for (int x = b.Rx0; x <= b.Rx1; x++)
                {
                    l.Add(new[] { x, b.Z0 + 1, 1 }); l.Add(new[] { x, b.Z1 - 1, -1 });
                    bool island = x > b.Rx0 && x < b.Rx1 && (x - b.Rx0) % 6 != 5;
                    if (island) { l.Add(new[] { x, b.Z0 + 3, 2 }); l.Add(new[] { x, b.Z0 + 4, -2 }); }
                }
                bays[f] = l.Where(c => Free(c[0], ry, c[1]) && !DoorNear(c[0], ry, c[1])).ToList();
            }
            int[] bi = new int[b.Floors];
            Func<int, int[]> next = f => { while (bi[f] < bays[f].Count) { var c = bays[f][bi[f]++]; if (Free(c[0], b.Room(f), c[1])) return c; } return null; };
            Func<int, int[]> nextAny = f0 => { for (int f = f0; f < b.Floors; f++) { var c = next(f); if (c != null) return new[] { c[0], c[1], c[2], f }; } return null; };
            Func<int[], Dir> face = c => c[2] == 1 ? Dir.Forward : c[2] == -1 ? Dir.Backward : c[2] == 2 ? Dir.Backward : Dir.Forward;   // Front to the wall / the island's other half
            Func<int[], Dir> back = c => c[2] == 1 || c[2] == 2 ? Dir.Backward : Dir.Forward;
            // ---- essentials (a clinic places its medical rooms first: they fit only on the island rows)
            if (b.Kind != "Clinic") PutMachine(b, 0, "OxygenGenerator", next(0), "oxygen generator", needs);
            switch (b.Kind)
            {
                case "Mess": PutMachine(b, 0, "FoodProcessor", next(0), "food processor", needs); { var c = next(0); if (c != null) Put("LargeBlockKitchen", c[0], b.Room(0), c[1], face(c), Dir.Up, "kitchen", b.Id, b.Id); } break;
                case "Greenhouse": PutMachine(b, 0, "IrrigationSystem", next(0), "irrigation", needs); break;
                case "Workshop":
                    PutMachine(b, 0, "LargeRefinery", next(0), "refinery", needs); PutMachine(b, 0, "LargeAssembler", next(0), "assembler", needs);
                    PutMachine(b, 0, "LargeBlockLargeContainer", next(0), "parts store", needs); break;
                case "Clinic":
                    {   // this clinic's share of the medical rooms, ground floor first (the respawn point is nearest the door)
                        // as many of the rooms still needed as fit here (at least one a clinic); the last clinic reports any shortfall
                        int share = Math.Max(1, MedicalNeed - CountRole("medical room")), placed = 0;
                        for (int f = 0; f < b.Floors && placed < share; f++) while (placed < share && TryPut(b, f, "LargeMedicalRoom", "medical room")) placed++;
                        if (placed < share && clinicIdx == clinics - 1) Missing.Add((share - placed) + " medical rooms in Clinic " + b.Id);
                        PutMachine(b, 0, "OxygenGenerator", next(0), "oxygen generator", needs);
                    }
                    break;
            }
            // ---- batteries: 12 h of the average load, counted with every filler bay at its working power (an upper bound)
            double machines = Blocks.Where(p => p.Building == b.Id && p.Def.PowerIn >= 0.01).Sum(p => p.Def.PowerIn);
            int freeBays = 0; for (int f = 0; f < b.Floors; f++) freeBays += bays[f].Count(c => Free(c[0], b.Room(f), c[1]));
            if (b.Kind == "Greenhouse") machines += 0.02 * freeBays;
            double avg = 0.25 * machines + 0.002 * b.Floors + 0.0005 * freeBays; int bats = Math.Max(1, (int)Math.Ceiling(12 * avg / 3.0 + 1e-9));
            for (int i = 0; i < bats; i++) { var c = nextAny(0); if (c == null) { Missing.Add("battery in " + b.Kind + " " + b.Id); break; } Put("LargeBlockBatteryBlock", c[0], b.Room(c[3]), c[1], face(c), Dir.Up, "battery", b.Id, b.Id); }
            // ---- fillers, floor by floor
            for (int f = 0; f < b.Floors; f++)
            {
                int ry = b.Room(f);
                switch (b.Kind)
                {
                    case "Residential":
                        {
                            int avail = bays[f].Skip(bi[f]).Count(c => Free(c[0], ry, c[1])); int L = b.Rx1 - b.Rx0 + 1; int n = (int)Math.Floor(L * 6 * Cell * Cell / OccupantM2);
                            while (n > 0 && n + (n + 9) / 10 + (n + 7) / 8 > avail) n--;
                            int beds = 0; for (int i = 0; i < n; i++) { var c = next(f); if (c == null) break; Put("LargeBlockBed", c[0], ry, c[1], face(c), Dir.Up, "bed", b.Id, b.Id); beds++; }
                            for (int i = 0; i < (beds + 9) / 10; i++) { var c = next(f); if (c == null) { Missing.Add("toilet"); break; } Put("LargeBlockToilet", c[0], ry, c[1], back(c), Dir.Up, "toilet", b.Id, b.Id); }
                            for (int i = 0; i < (beds + 7) / 8; i++) { var c = next(f); if (c == null) { Missing.Add("shower"); break; } Put("LargeBlockBathroom", c[0], ry, c[1], face(c), Dir.Up, "shower", b.Id, b.Id); }
                            b.FloorBeds.Add(beds); b.Beds += beds;
                            // the rest is living space; one locker per bed row end (GAME CHOICE: none)
                        }
                        break;
                    case "Mess": while (true) { var c = next(f); if (c == null) break; Put("LargeBlockDesk", c[0], ry, c[1], face(c), Dir.Up, "table", b.Id, b.Id); } break;   // v0.67.0: LargeBlockDesk, one seat each (Keen's Table_Sitting_Pose: the residents sit at it)
                    case "Greenhouse": while (true) { var c = next(f); if (c == null) break; PutMachine(b, f, "LargeBlockFarmPlot", c, "farm plot", needs); } break;   // full: more than the need is fine
                    case "Operations": case "Lab": case "Clinic":
                        while (true) { var c = next(f); if (c == null) break; if (bi[f] % 4 == 0) Put("LargeLCDPanel", c[0], ry, c[1], face(c), Dir.Up, "status screen", b.Id, b.Id); else Put("LargeBlockDesk", c[0], ry, c[1], face(c), Dir.Up, b.Kind == "Lab" ? "lab desk" : "desk", b.Id, b.Id); }
                        break;
                    case "Storage": case "Workshop": while (true) { var c = next(f); if (c == null) break; Put("LargeBlockLockers", c[0], ry, c[1], face(c), Dir.Up, "lockers", b.Id, b.Id); } break;
                }
                // lights on the aisles (row 2 and 5), hung from the slab above
                int ly = b.Room(f) + b.RoomH - 1;
                for (int x = b.Rx0 + 1; x <= b.Rx1; x += 4) foreach (int z in new[] { b.Z0 + 2, b.Z1 - 2 }) if (Free(x, ly, z) && !DoorNear(x, ly, z)) Put("SmallLight", x, ly, z, Dir.Down, Dir.Forward, "light", b.Id, b.Id);
                SlabConveyors(b, f, needs[f]);
            }
            // top-up: the real load is now known; add batteries in free bays, else in place of fillers, until >= 12 h
            for (int guard = 0; guard < 200; guard++)
            {
                double mach = 0, sm = 0; int nb = 0; foreach (var p in Blocks) { if (p.Building != b.Id) continue; if (p.Def.PowerIn >= 0.01) mach += p.Def.PowerIn; else sm += p.Def.PowerIn; if (p.Subtype == "LargeBlockBatteryBlock") nb++; }
                if (nb * 3.0 >= 12 * (0.25 * mach + sm)) break;
                var c = nextAny(0);
                if (c != null) { Put("LargeBlockBatteryBlock", c[0], b.Room(c[3]), c[1], face(c), Dir.Up, "battery", b.Id, b.Id); continue; }
                var fl = Blocks.LastOrDefault(p => p.Building == b.Id && p.Cells.Count == 1 && (p.Role == "table" || p.Role == "farm plot" || p.Role == "desk" || p.Role == "lab desk" || p.Role == "status screen" || p.Role == "lockers"));
                if (fl == null) { Missing.Add("battery in " + b.Kind + " " + b.Id); break; }
                if (fl.Role == "farm plot" && CountRole("farm plot") <= PlotNeed) { Missing.Add("battery room in " + b.Kind + " " + b.Id); break; }
                if (fl.Role == "table" && CountRole("table") - 1 < Population / 2.0) { Missing.Add("battery room in " + b.Kind + " " + b.Id); break; }
                int fx = fl.X, fy = fl.Y, fz = fl.Z; Dir ff = fl.Fwd; Remove(fl); Put("LargeBlockBatteryBlock", fx, fy, fz, ff, Dir.Up, "battery", b.Id, b.Id);
            }
        }

        /// <summary>A machine with a conveyor port: an orientation with a port pointing down from a bottom cell onto the slab; the slab
        /// cell under it becomes a conveyor (joined to the riser later). Cells stay out of the aisles (rows 2 and 5; the workshop keeps
        /// row 5), and off cells next to doors.</summary>
        void PutMachine(Bldg b, int f, string key, int[] c, string role, List<int[]>[] needs, int xMax = int.MaxValue)
        {
            if (c == null) { Missing.Add(role + " in " + b.Kind + " " + b.Id); return; }
            var d = Catalog.Get(key); int ry = b.Room(f), sl = b.Slab(f);
            var spots = new List<int[]>(); for (int x = b.Rx0; x <= b.Rx1; x++) for (int z = b.Z0 + 1; z <= b.Z1 - 1; z++) spots.Add(new[] { x, z });
            foreach (var sp in spots.OrderBy(q => Math.Abs(q[0] - c[0]) + Math.Abs(q[1] - c[1])))
                foreach (var o in new[] { new[] { Dir.Forward, Dir.Up }, new[] { Dir.Backward, Dir.Up } }.Concat(Orient.All()))
                {
                    if (!Fits(d, o[0], o[1], sp[0], ry, sp[1])) continue;
                    var tmp = new Placed { Def = d, X = sp[0], Y = ry, Z = sp[1], Fwd = o[0], Up = o[1] };
                    if (!TownGen.PortsOf(tmp).Any(q => q[1][1] == -1 && q[0][1] == ry)) continue;
                    int[] lo; var cells = TownGen.CellsOf(d, o[0], o[1], sp[0], ry, sp[1], out lo);
                    if (cells.Any(q => q[1] > ry + b.RoomH - 1 || q[0] < b.Rx0 || q[0] > Math.Min(b.Rx1, xMax) || q[2] < b.Z0 + 1 || q[2] > b.Z1 - 1)) continue;
                    if (cells.Any(q => (q[2] == b.Z1 - 2) || (b.Kind != "Workshop" && q[2] == b.Z0 + 2))) continue;
                    if (cells.Any(q => DoorNear(q[0], q[1], q[2]) || (q[0] == b.RiserX + 1 && q[2] == b.RiserZ))) continue;
                    var p = Put(key, sp[0], ry, sp[1], o[0], o[1], role, b.Id, b.Id);
                    foreach (var pt in TownGen.PortsOf(p)) if (pt[1][1] == -1 && pt[0][1] == ry && Free(pt[0][0], sl, pt[0][2])) { Put("LargeBlockConveyor", pt[0][0], sl, pt[0][2], Dir.Forward, Dir.Up, "conveyor floor", b.Id, b.Id); needs[f].Add(new[] { pt[0][0], pt[0][2] }); }
                    return;
                }
            Missing.Add(role + " in " + b.Kind + " " + b.Id);
        }
        bool TryPut(Bldg b, int f, string key, string role)
        {
            var d = Catalog.Get(key); int ry = b.Room(f);
            for (int x = b.Rx0; x <= b.Rx1; x++) for (int z = b.Z0 + 1; z <= b.Z1 - 1; z++)
                foreach (var o in Orient.All())
                {
                    if (o[1] != Dir.Up) continue; int[] lo; var cells = TownGen.CellsOf(d, o[0], o[1], x, ry, z, out lo);
                    if (cells.Any(q => !Free(q[0], q[1], q[2]) || q[1] != ry || q[0] < b.Rx0 || q[0] > b.Rx1 || q[2] < b.Z0 + 1 || q[2] > b.Z1 - 1 || q[2] == b.Z0 + 2 || q[2] == b.Z1 - 2 || DoorNear(q[0], q[1], q[2]) || (q[0] == b.RiserX + 1 && q[2] == b.RiserZ) || q[0] == b.Rx0 || q[0] == b.Rx1 || (q[0] - b.Rx0) % 6 == 5)) continue;   // keep the cross aisles
                    Put(key, x, ry, z, o[0], o[1], role, b.Id, b.Id); return true;
                }
            return false;
        }
        void SlabConveyors(Bldg b, int f, List<int[]> needs)
        {
            int sl = b.Slab(f); var start = new[] { b.RiserX, b.RiserZ }; var prev = new Dictionary<long, long> { { C2(start[0], start[1]), -1 } }; var q = new Queue<int[]>(); q.Enqueue(start);
            Func<int, int, bool> inRoom = (x, z) => x >= b.Rx0 && x <= b.Rx1 && z >= b.Z0 + 1 && z <= b.Z1 - 1;
            while (q.Count > 0)
            {
                var c = q.Dequeue();
                foreach (var dd in new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } })
                {
                    int nx = c[0] + dd[0], nz = c[1] + dd[1]; long nk = C2(nx, nz); if (prev.ContainsKey(nk) || !inRoom(nx, nz)) continue;
                    var at = At(nx, sl, nz); if (at != null && at.Subtype != "LargeBlockConveyor") continue;
                    prev[nk] = C2(c[0], c[1]); q.Enqueue(new[] { nx, nz });
                }
            }
            foreach (var n in needs)
            {
                long k = C2(n[0], n[1]); if (!prev.ContainsKey(k)) { Missing.Add("conveyor path in " + b.Kind + " " + b.Id + " floor " + f); continue; }
                while (k != -1) { int x = (int)((k >> 40) - 8192), z = (int)((k & 0xFFFFF) - 8192); if (Free(x, sl, z)) Put("LargeBlockConveyor", x, sl, z, Dir.Forward, Dir.Up, "conveyor floor", b.Id, b.Id); k = prev[k]; }
            }
            for (int x = b.Rx0; x <= b.Rx1; x++) for (int z = b.Z0 + 1; z <= b.Z1 - 1; z++) if (Free(x, sl, z)) Arm(x, sl, z, b.Kind + " floor", b);
            // a one-floor building with no core: its slab outside the room region (none) -- a building with cores: the core slabs are laid
        }

        // ================================================================ hangars, garages, warehouses (v0.66.0)
        /// <summary>Vehicle doors: each bay's opening in the front wall (Z0) is a row of AirtightHangarDoor segments (1 x 3 x 1, Front out,
        /// held by the lintel above through their Top mount point). Hangar: a clear apron in front (ships fly in). Garage: a 2:1 ramp from
        /// the floor down to the ground for every door segment (rovers drive in). The apron and ramp columns are kept clear of exits and
        /// walkways.</summary>
        void VehicleDoors(Bldg b)
        {
            for (int k = 0; k < b.Bays; k++)
            {
                int bx = b.BayX(k);
                for (int sx = 0; sx < b.Segs; sx++) Put("AirtightHangarDoor", bx + sx, b.Room(0), b.DoorZ, b.Out < 0 ? Dir.Forward : Dir.Backward, Dir.Up, "hangar door", b.Id, b.Id);
                if (b.Kind == "Garage") for (int sx = 0; sx < b.Segs; sx++) Ramp(b, bx + sx);
                int depth = b.Kind == "Hangar" ? 6 : 0;   // GAME CHOICE apron: 15 m in front of a ship bay
                for (int x = bx - 1; x <= bx + b.Segs; x++) for (int i = 1; i <= 1 + depth; i++) _cols.Add(C2(x, b.DoorZ + b.Out * i));
            }
        }
        /// <summary>A rover ramp from the garage floor (top of the slab at Base) down to the ground: an armour apron, then pairs of
        /// LargeBlockArmorSlope2Base + Tip (Front, the high side, toward the garage) one cell lower every two cells (26.6 deg), each
        /// cell on an armour-topped pillar. Stops where the ramp meets the ground.</summary>
        void Ramp(Bldg b, int x)
        {
            int z0 = b.DoorZ + b.Out; Arm(x, b.Base, z0, "ramp", b); Pillar(x, z0, b.Base - 1, b.Id, b.Id, true); _cols.Add(C2(x, z0));
            Dir front = b.Out < 0 ? Dir.Backward : Dir.Forward;   // the high side faces the garage
            double edge = b.Base + 0.5;   // ramp surface height (cells) at the outer edge of the last cell built
            for (int i = 1; i <= 120; i++)
            {
                int z = z0 + b.Out * i, k = (i - 1) / 2, y = b.Base - k; bool basePiece = (i & 1) == 1;
                if (edge <= _g(x, z) + 0.2) { RampEnds.Add(new double[] { x, z, edge, b.Id }); return; }   // within 0.5 m of the ground: the foot
                var hitB = Buildings.FirstOrDefault(o => o != b && o.InFoot(x, z, 1));
                if (!Free(x, y, z) || hitB != null) { var hp = At(x, y, z); Missing.Add("ramp of Garage " + b.Id + " (cell " + i + " blocked by " + (hitB != null ? hitB.Kind + " " + hitB.Id : hp != null ? hp.Role + " " + hp.Subtype : "?") + "; side " + b.Out + ")"); return; }
                Put(basePiece ? "LargeBlockArmorSlope2Base" : "LargeBlockArmorSlope2Tip", x, y, z, front, Dir.Up, "ramp", b.Id, b.Id);
                Pillar(x, z, y - 1, b.Id, b.Id, true); _cols.Add(C2(x, z)); edge -= 0.5;
            }
            Missing.Add("ramp of Garage " + b.Id + " (too long)");
        }
        // ---------------------------------------------------------------- v0.67.1: tubes instead of junctions
        /// <summary>Each 6-port junction is replaced by the piece its real connections need (Catalog: straight, 90, T; the duct versions
        /// in floor slabs, where the cell must keep the floor sealed), in the orientation whose ports are EXACTLY those connections. A slab
        /// cell must seal its "danger" face: Down in a building's lowest slab (outside below), Up in the others (the duct chain may join the
        /// room below, never the room above); a neighbour across that face that seals its own face counts. Where no piece fits (4+ ways,
        /// or a slab cell joined up or down) the junction stays. Counts: Report "conveyors".</summary>
        public int JunctionsBefore, JunctionsAfter, TubesPlaced, Pruned; public readonly Dictionary<string, int> KeptWhy = new Dictionary<string, int>();
        void Tubes()
        {
            var conv = Blocks.Where(p => p.Subtype == "LargeBlockConveyor").ToList(); JunctionsBefore = conv.Count;
            var d6 = new[] { new[] { 1, 0, 0 }, new[] { -1, 0, 0 }, new[] { 0, 1, 0 }, new[] { 0, -1, 0 }, new[] { 0, 0, 1 }, new[] { 0, 0, -1 } };
            var at = new Dictionary<long, Placed>(); foreach (var p in conv) at[K(p.Cells[0][0], p.Cells[0][1], p.Cells[0][2])] = p;
            Func<Placed, int, Placed> nbr = (p, i) => { Placed q; var c = p.Cells[0]; return at.TryGetValue(K(c[0] + d6[i][0], c[1] + d6[i][1], c[2] + d6[i][2]), out q) && q.Grid == p.Grid ? q : null; };
            // the fixed links: a machine (or vent, tank...) port facing the cell
            var fixedL = new Dictionary<Placed, HashSet<int>>(); var tree = new Dictionary<Placed, HashSet<int>>();
            foreach (var p in conv)
            {
                var c = p.Cells[0]; fixedL[p] = new HashSet<int>(); tree[p] = new HashSet<int>();
                for (int i = 0; i < 6; i++)
                {
                    var d = d6[i]; var q = At(c[0] + d[0], c[1] + d[1], c[2] + d[2]); if (q == null || q.Grid != p.Grid || q.Subtype == "LargeBlockConveyor") continue;
                    if (TownGen.PortsOf(q).Any(r => r[0][0] == c[0] + d[0] && r[0][1] == c[1] + d[1] && r[0][2] == c[2] + d[2] && r[1][0] == -d[0] && r[1][1] == -d[1] && r[1][2] == -d[2])) fixedL[p].Add(i);
                }
            }
            // the conveyor cells as a TREE (touching conveyor cells are not all meant to be joined: joining them all made a mesh of 4-way
            // crossings). Grown like Prim's from a riser cell (else the lowest cell), within what the pieces allow: a cell takes at most
            // 3 ports (T), less its machine ports; a step that runs straight on is taken first (a field becomes a spine with ribs: tubes
            // and Ts, not junctions). Only a cell no piece can reach any other way gets more (it stays a junction).
            var inTree = new HashSet<Placed>(); var parentDir = new Dictionary<Placed, int>();
            foreach (var root in conv.OrderBy(p => p.Role == "riser" ? 0 : 1).ThenBy(p => p.Cells[0][1]))
            {
                if (inTree.Contains(root)) continue; inTree.Add(root); parentDir[root] = -1; var front = new List<Placed> { root };
                while (true)
                {
                    Placed bu = null; int bi = -1, bs = int.MaxValue;
                    for (int pass = 0; pass < 2 && bu == null; pass++)
                        foreach (var u in front)
                        {
                            int cap = 3 - fixedL[u].Count - tree[u].Count; if (pass == 0 && cap <= 0) continue;
                            for (int i = 0; i < 6; i++)
                            {
                                var v = nbr(u, i); if (v == null || inTree.Contains(v)) continue;
                                if (pass == 0 && 3 - fixedL[v].Count <= 0) continue;
                                int score = (parentDir[u] == i ? 0 : 2) + (i == 2 || i == 3 ? 1 : 0);   // straight on first; across a floor before up or down
                                if (score < bs) { bs = score; bu = u; bi = i; }
                            }
                        }
                    if (bu == null) break;
                    var w = nbr(bu, bi); inTree.Add(w); parentDir[w] = bi; tree[bu].Add(bi); tree[w].Add(bi ^ 1); front.Add(w);
                    front.RemoveAll(f => Enumerable.Range(0, 6).All(i => { var q = nbr(f, i); return q == null || inTree.Contains(q); }));
                }
            }
            // prune: a tree leaf that serves no port is not needed (back to a floor block)
            for (bool again = true; again; )
            {
                again = false;
                foreach (var p in conv.ToList())
                {
                    if (fixedL[p].Count > 0 || tree[p].Count > 1) continue;
                    foreach (int i in tree[p]) { var q = nbr(p, i); if (q != null) tree[q].Remove(i ^ 1); }
                    var c = p.Cells[0]; string role = p.Role; var bl = p.Building >= 0 && p.Building < Buildings.Count ? Buildings[p.Building] : null;
                    conv.Remove(p); at.Remove(K(c[0], c[1], c[2])); Remove(p); Pruned++; again = true;
                    if (role == "conveyor floor" && bl != null) Arm(c[0], c[1], c[2], bl.Kind + " floor", bl);
                }
            }
            var plan = conv.Select(p => new KeyValuePair<Placed, List<int[]>>(p, tree[p].Concat(fixedL[p]).Distinct().Select(i => d6[i]).ToList())).ToList();
            string[] pieces = { "ConveyorTube", "ConveyorTubeCurved", "ConveyorTubeT", "ConveyorTubeDuct", "ConveyorTubeDuctCurved", "ConveyorTubeDuctT" };   // segments (tube, 90) before endpoints (T)
            foreach (var kv in plan)
            {
                var p = kv.Key; var links = kv.Value; var c = p.Cells[0]; var b = p.Building >= 0 && p.Building < Buildings.Count ? Buildings[p.Building] : null;
                bool slab = p.Role == "conveyor floor" || (p.Role == "riser" && b != null && Enumerable.Range(0, b.Floors).Any(f => b.Slab(f) == c[1]));
                if (links.Count < 2) continue;
                int[] danger = b != null && c[1] <= b.Slab(0) ? new[] { 0, -1, 0 } : new[] { 0, 1, 0 };
                string pick = null; Dir[] po = null;
                foreach (var key in pieces)
                {
                    var def = Catalog.Get(key); if (def.Ports.Count != links.Count) continue;
                    if (slab != (def.Air == Air.Faces)) continue;                          // ducts in slabs, plain tubes elsewhere
                    foreach (var o in Orient.All())
                    {
                        var dirs = def.Ports.Select(pt => Orient.FaceIn(o[0], o[1], pt.Value)).ToList();
                        if (!links.All(l => dirs.Any(v => v[0] == l[0] && v[1] == l[1] && v[2] == l[2]))) continue;
                        if (slab)
                        {
                            bool own = def.SealFaces.Any(f => { var v = Orient.FaceIn(o[0], o[1], f); return v[0] == danger[0] && v[1] == danger[1] && v[2] == danger[2]; });
                            var nb = At(c[0] + danger[0], c[1] + danger[1], c[2] + danger[2]);
                            var nc = new[] { c[0] + danger[0], c[1] + danger[1], c[2] + danger[2] };
                            bool theirs = nb != null && nb.Grid == p.Grid && (nb.Def.Air == Air.All || TownGen.SealsCell(nb, nc, new[] { -danger[0], -danger[1], -danger[2] }) || (nb.Def.Air == Air.Faces && nb.Def.SealFaces.Any(f => { var v = Orient.FaceIn(nb.Fwd, nb.Up, f); return v[0] == -danger[0] && v[1] == -danger[1] && v[2] == -danger[2]; })));
                            if (!own && !theirs) continue;
                        }
                        pick = key; po = o; break;
                    }
                    if (pick != null) break;
                }
                if (pick == null) { string why = (slab ? "slab " : "room ") + links.Count + " links" + (links.Any(l => l[1] != 0) ? " +vertical" : ""); KeptWhy[why] = (KeptWhy.ContainsKey(why) ? KeptWhy[why] : 0) + 1; continue; }
                string role = p.Role; int grid = p.Grid, bld = p.Building; Remove(p); Put(pick, c[0], c[1], c[2], po[0], po[1], role, grid, bld); TubesPlaced++;
            }
            JunctionsAfter = Blocks.Count(p => p.Subtype == "LargeBlockConveyor");
            Report += "; conveyors: " + JunctionsBefore + " junctions -> " + JunctionsAfter + " (" + TubesPlaced + " tubes/ducts, " + Pruned + " unneeded cells back to floor)";
        }
        public readonly List<double[]> RampEnds = new List<double[]>();   // x, z (first ground cell), ramp surface at its foot (cells), building

        /// <summary>A high-bay building's interior: a 2-cell utility strip at the west end (riser, vent, oxygen generator, batteries);
        /// hangar and garage bays left clear (nothing under 7.5 m in a bay, lights in the top cell); a warehouse gets two rows of large
        /// cargo containers (3 x 3 x 3) along the long walls with an aisle between, each row a conveyor chain (their Left/Right centre
        /// ports meet) and every container's bottom port on the slab conveyors to the riser.</summary>
        void FurnishBays(Bldg b)
        {
            int ry = b.Room(0); var needs = new[] { new List<int[]>() };
            Put("AirVent", b.RiserX + 1, ry, b.RiserZ, Dir.Right, Dir.Up, "air vent", b.Id, b.Id);
            PutMachine(b, 0, "OxygenGenerator", new[] { b.X0 + 1, b.Z0 + 1, 1 }, "oxygen generator", needs, b.X0 + 1);   // column X0+1; X0+2 stays an aisle
            if (b.Kind == "Warehouse")
                foreach (int z0 in new[] { b.Z0 + 1, b.Z1 - 3 })
                    for (int i = 0; i < b.Bays; i++)
                    {
                        int x = b.X0 + 3 + 3 * i; if (!Fits(Catalog.Get("LargeBlockLargeContainer"), Dir.Forward, Dir.Up, x, ry, z0)) { Missing.Add("container in Warehouse " + b.Id); continue; }
                        Put("LargeBlockLargeContainer", x, ry, z0, Dir.Forward, Dir.Up, "container", b.Id, b.Id);
                        Put("LargeBlockConveyor", x + 1, b.Base, z0 + 1, Dir.Forward, Dir.Up, "conveyor floor", b.Id, b.Id); needs[0].Add(new[] { x + 1, z0 + 1 });
                    }
            // batteries in the strip until >= 12 h of the average load
            var strip = new List<int[]>(); for (int z = b.Z0 + 1; z <= b.Z1 - 1; z++) strip.Add(new[] { b.X0 + 1, z });
            for (int guard = 0; guard < 40; guard++)
            {
                double mach = 0, sm = 0; int nb = 0; foreach (var p in Blocks) { if (p.Building != b.Id) continue; if (p.Def.PowerIn >= 0.01) mach += p.Def.PowerIn; else sm += p.Def.PowerIn; if (p.Subtype == "LargeBlockBatteryBlock") nb++; }
                if (nb * 3.0 >= 12 * (0.25 * mach + sm)) break;
                var c = strip.FirstOrDefault(q => Free(q[0], ry, q[1]) && !DoorNear(q[0], ry, q[1]));
                if (c == null) { Missing.Add("battery in " + b.Kind + " " + b.Id); break; }
                Put("LargeBlockBatteryBlock", c[0], ry, c[1], Dir.Forward, Dir.Up, "battery", b.Id, b.Id);
            }
            int ly = ry + b.RoomH - 1;   // lights in the top cell (bays stay clear below it)
            for (int x = b.X0 + 3; x <= b.X1 - 1; x += 3) foreach (int z in b.Kind == "Warehouse" ? new[] { b.Z0 + 4 } : new[] { b.Z0 + 2, b.Z1 - 2 }) if (Free(x, ly, z)) Put("SmallLight", x, ly, z, Dir.Down, Dir.Forward, "light", b.Id, b.Id);
            SlabConveyors(b, 0, needs[0]);
            b.Items = Blocks.Where(p => p.Building == b.Id && p.Y >= ry).Select(p => p.Role).Distinct().ToList();
        }

        // ================================================================ roofs and wind
        /// <summary>A wind turbine on a roof >= 25 m over the ground (OptimalGroundClearance 25) whose centre has >= 7 of 8 horizontal
        /// 20 m rays clear of other blocks (RaycasterSize 20).</summary>
        void Turbine(Bldg b)
        {
            int ty = b.RoofY + 1, cx = b.X0 + b.W / 2, cz = b.Z0 + b.D / 2;
            if ((ty - 0.5 - _g(cx, cz)) * Cell < 25) return;
            int clear = 0; foreach (var d in new[] { new[] { 1, 0 }, new[] { 1, 1 }, new[] { 0, 1 }, new[] { -1, 1 }, new[] { -1, 0 }, new[] { -1, -1 }, new[] { 0, -1 }, new[] { 1, -1 } })
            { bool hit = false; for (int s = 2; s <= 8 && !hit; s++) for (int y = ty; y <= ty + 2 && !hit; y++) if (!Free(cx + d[0] * s, y, cz + d[1] * s)) hit = true; if (!hit) clear++; }
            if (clear < 7) return;
            if (!Fits(Catalog.Get("LargeBlockWindTurbine"), Dir.Forward, Dir.Up, cx - 1, ty, cz - 1)) return;
            Put("LargeBlockWindTurbine", cx - 1, ty, cz - 1, Dir.Forward, Dir.Up, "wind turbine", b.Id, b.Id);
        }
        /// <summary>The roof: algae farms on greenhouse and mess roofs (sun), antenna and beacon on the tallest Operations building, solar
        /// panels (two-sided, lying flat) on the rest. Nothing outdoors stands under anything (100 m sun line).</summary>
        void Roof(Bldg b)
        {
            int y = b.RoofY + 1;
            if (b.Kind == "Operations" && b == Buildings.Where(x => x.Kind == "Operations").OrderByDescending(x => x.RoofY).First())
            { TryRoof(b, "LargeBlockRadioAntenna", y, Dir.Forward, Dir.Up, "antenna"); TryRoof(b, "LargeBlockBeacon", y, Dir.Forward, Dir.Up, "beacon"); }
            if (b.Kind == "Greenhouse" || b.Kind == "Mess") for (int i = 0; i < b.W / 4; i++) if (!TryRoof(b, "LargeBlockAlgaeFarm", y, Dir.Up, Dir.Forward, "algae farm")) break;   // a quarter of the roof; solar on the rest
            while (TryRoof(b, "LargeBlockSolarPanel", y, Dir.Down, Dir.Forward, "solar panel")) { }
        }
        bool TryRoof(Bldg b, string key, int y, Dir f, Dir u, string role)
        {
            var d = Catalog.Get(key);
            for (int x = b.X0; x <= b.X1; x++) for (int z = b.Z0; z <= b.Z1; z++)
            {
                int[] lo; var cells = TownGen.CellsOf(d, f, u, x, y, z, out lo);
                if (cells.Any(q => !Free(q[0], q[1], q[2]) || q[0] < b.X0 || q[0] > b.X1 || q[2] < b.Z0 || q[2] > b.Z1)) continue;
                if ((role == "solar panel" || role == "algae farm") && cells.Any(q => { for (int yy = q[1] + 1; yy <= q[1] + 40; yy++) if (!Free(q[0], yy, q[2])) return true; return false; })) continue;   // shaded
                Put(key, x, y, z, f, u, role, b.Id, b.Id); return true;
            }
            return false;
        }

        // ================================================================ power and the report
        void Power()
        {
            foreach (var b in Buildings)
            {
                double machines = 0, small = 0; foreach (var p in Blocks) { if (p.Building != b.Id) continue; if (p.Def.PowerIn >= 0.01) machines += p.Def.PowerIn; else small += p.Def.PowerIn; }
                b.LoadMW = machines + small; b.AverageMW = 0.25 * machines + small; b.BatteryMWh = Blocks.Count(p => p.Building == b.Id && p.Subtype == "LargeBlockBatteryBlock") * 3;
            }
            Population = Buildings.Sum(b => b.Beds); Tables = CountRole("table");
            int beds = Population;
            Report = "seed " + Seed + ", " + Size + " buildings: " + Program + "; population " + Population + " (= beds); " + Tables + " seats at mess desks, " + CountRole("medical room") + " medical rooms (need " + MedicalNeed + "), "
                + CountRole("farm plot") + " farm plots (need " + PlotNeed + "); " + Blocks.Count + " blocks on " + (Buildings.Count + Walks.Count) + " grids; " + Walks.Count + " walkways (" + FailedLinks + " links with no route); "
                + Exits.Count + " exits; " + Buildings.Where(b => b.Kind == "Hangar").Sum(b => b.Bays) + " ship bays, " + Buildings.Where(b => b.Kind == "Garage").Sum(b => b.Bays) + " rover bays, " + CountRole("container") + " large containers; " + CountRole("wind turbine") + " roof turbines; pillars " + Pillars + " (longest " + MaxPillar + ")" + (Missing.Count > 0 ? "; NOT PLACED: " + string.Join(", ", Missing.Distinct().Take(12)) : "");
        }
    }
}
