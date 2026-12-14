// TownPlan (v0.63.0, 2026-11-04): A SMALL TOWN, built like a polar research station, about ten times the 0.62.0 test facility.
// Owner, 2026-11-04: "I would like you to create a real small town this time. what you created was a normal sized base structure. a
// town would be 10 times that size"; earlier: no roads ("most people use rovers"), "constructed more like a large scientific facility
// with buildings connected by walkways"; no terrain edits ("we cant edit terrain").
// LAYOUT (McMurdo / Amundsen-Scott style): one enclosed main walkway (the spine) runs east-west; sixteen buildings stand along it, eight
// on each side, each joined to the spine by a short enclosed branch at its door. Everything is at ONE floor level, 1 m over the highest
// ground under the town, on pillars down to the real ground (GAME CHOICE clearance, as the facility). Exits: a door and stairs at both
// ends of the spine, and side exits with stairs in the gaps between the north buildings.
// US CODE (Tests/TownCheck.cs): ceiling 2.5 m (IBC 1208.2 >= 7 ft 6 in); corridors 2.5 m clear (IBC 1020.2 >= 44 in); stairs 26.6 deg
// (IRC R311.7.5 <= 37.8 deg); EXIT ACCESS TRAVEL DISTANCE <= 200 ft = 61 m from every point inside (IBC Table 1017.2, occupancy B
// without sprinklers) -- this sets how many side exits the spine needs.
// Every block is held to the grid by mount points (tools/station_mounts.py; 0.62.0 lesson: a pillar block mounts only Top and Bottom).
// Pure C#: the game (Game/Station.cs) finds a site, gives the ground heights and spawns the blocks.
using System;
using System.Collections.Generic;

namespace HopelessBiosphere.Settlement
{
    public sealed class TownPlan
    {
        public const double Cell = 2.5, ClearanceM = 1.0, MaxTravelM = 61.0;   // IBC Table 1017.2, B, no sprinklers: 200 ft
        public sealed class Building { public string Name; public int W, D; public int X0, Z0; public bool South; public int DoorX; }
        /// <summary>The town's buildings, west to east. Widths and depths in blocks (odd widths: the door is in the middle).</summary>
        public static readonly string[][] Rows = {
            new[] { "Dorm", "Mess hall", "Dorm", "Lab", "Workshop", "Greenhouse", "Storage", "Power" },          // south of the spine
            new[] { "Dorm", "Lab", "Medical", "Recreation", "Office", "Greenhouse", "Workshop", "Dorm" },         // north of the spine
        };
        static int[] Size(string name)
        {
            switch (name) { case "Mess hall": case "Workshop": return new[] { 13, 9 }; case "Medical": case "Recreation": case "Office": case "Power": return new[] { 9, 7 }; default: return new[] { 11, 7 }; }
        }
        public const int Gap = 3;

        public readonly List<Block> Blocks = new List<Block>(); public readonly List<Building> Buildings = new List<Building>();
        public readonly List<int[]> Exits = new List<int[]>();   // (x, z) of each exit door
        public double FloorBottomM, OriginUpM; public int X0, X1, ZMin, ZMax, Pillars, StairBlocks, MaxPillar; public string Report = "";
        readonly Dictionary<long, Block> _cells = new Dictionary<long, Block>();
        static long K(int x, int y, int z) { return ((long)(x + 8192) << 40) | ((long)(y + 8192) << 20) | (long)(z + 8192); }
        public Block At(int x, int y, int z) { Block b; _cells.TryGetValue(K(x, y, z), out b); return b; }
        bool Free(int x, int y, int z) { return !_cells.ContainsKey(K(x, y, z)); }
        void Put(string type, string sub, int x, int y, int z, Dir f, Dir u, string role, int len = 1)
        {
            var b = new Block { Type = type, Subtype = sub, X = x, Y = y, Z = z, Fwd = f, Up = u, Role = role };
            if (len == 2) { if (f == Dir.Left || f == Dir.Right) b.SX = 2; else b.SZ = 2; }
            for (int i = 0; i < b.SX; i++) for (int k = 0; k < b.SZ; k++) { long key = K(x + i, y, z + k); if (_cells.ContainsKey(key)) throw new InvalidOperationException("two blocks in one cell: " + b + " and " + _cells[key]); _cells[key] = b; }
            Blocks.Add(b);
        }
        void Armor(int x, int y, int z, string role) { Put("CubeBlock", "LargeBlockArmorBlock", x, y, z, Dir.Forward, Dir.Up, role); }
        void Window(int x, int y, int z, Dir outward, string role) { Put("CubeBlock", "LargeWindowSquare", x, y, z, outward, Dir.Up, role); }
        void Light(int x, int z) { Put("InteriorLight", "SmallLight", x, 1, z, Dir.Down, Dir.Forward, "light"); }

        /// <summary>The town's extent in cells (for the site search and the ground samples): x from X0 to X1, z from ZMin to ZMax.</summary>
        public static int[] Extent()
        {
            int len = 0; foreach (var row in Rows) { int l = -Gap; foreach (var n in row) l += Size(n)[0] + Gap; len = Math.Max(len, l); }
            int dS = 0, dN = 0; foreach (var n in Rows[0]) dS = Math.Max(dS, Size(n)[1]); foreach (var n in Rows[1]) dN = Math.Max(dN, Size(n)[1]);
            return new[] { -3, len + 2, -3 - dN + 1, 3 + dS - 1 };
        }

        /// <summary>groundM(x, z): ground height (m, along Up) under cell (x, z) from the base point. The spine is z = 0.</summary>
        public static TownPlan Make(Func<int, int, double> groundM)
        {
            var p = new TownPlan(); var ext = Extent(); p.X0 = ext[0]; p.X1 = ext[1]; p.ZMin = ext[2]; p.ZMax = ext[3];
            // place the buildings
            for (int r = 0; r < 2; r++)
            {
                int x = 0;
                foreach (var n in Rows[r])
                {
                    var s = Size(n); var b = new Building { Name = n, W = s[0], D = s[1], X0 = x, South = r == 0, DoorX = x + s[0] / 2 };
                    b.Z0 = b.South ? 3 : -3 - (s[1] - 1); p.Buildings.Add(b); x += s[0] + Gap;
                }
            }
            double top = double.MinValue;
            foreach (var b in p.Buildings) for (int x = b.X0; x < b.X0 + b.W; x++) for (int z = b.Z0; z < b.Z0 + b.D; z++) top = Math.Max(top, groundM(x, z));
            for (int x = p.X0 + 1; x <= p.X1 - 1; x++) for (int z = -1; z <= 1; z++) top = Math.Max(top, groundM(x, z));
            p.FloorBottomM = top + ClearanceM; p.OriginUpM = p.FloorBottomM + Cell / 2;
            Func<int, int, double> g = (x, z) => (groundM(x, z) - p.OriginUpM) / Cell;

            // the north side exits: in every gap between the north buildings (every second gap gave 70 m travel, over the 61 m of IBC 1017.2)
            var north = p.Buildings.FindAll(b => !b.South); var sideExits = new HashSet<int>();
            for (int i = 0; i + 1 < north.Count; i++) sideExits.Add(north[i].X0 + north[i].W + Gap / 2);
            var branches = new HashSet<long>(); foreach (var b in p.Buildings) branches.Add(((long)b.DoorX << 1) | (b.South ? 1L : 0L));

            // the spine: x from X0+1 to X1-1, z -1..1; end walls with doors at X0+1 and X1-1
            int sx0 = p.X0 + 1, sx1 = p.X1 - 1;
            for (int x = sx0; x <= sx1; x++)
            {
                for (int z = -1; z <= 1; z++) { p.Armor(x, 0, z, "spine floor"); p.Armor(x, 2, z, "spine roof"); }
                if (x == sx0 || x == sx1) { p.Armor(x, 1, -1, "spine wall"); p.Armor(x, 1, 1, "spine wall"); p.Put("AirtightSlideDoor", "LargeBlockSlideDoor", x, 1, 0, x == sx0 ? Dir.Left : Dir.Right, Dir.Up, "exit door"); p.Exits.Add(new[] { x, 0 }); continue; }
                foreach (int side in new[] { -1, 1 })
                {
                    bool branch = branches.Contains(((long)x << 1) | (side > 0 ? 1L : 0L));
                    if (branch) continue;   // open into the branch walkway
                    if (side < 0 && sideExits.Contains(x)) { p.Put("AirtightSlideDoor", "LargeBlockSlideDoor", x, 1, -1, Dir.Forward, Dir.Up, "exit door"); p.Exits.Add(new[] { x, -1 }); continue; }
                    if ((x - sx0) % 2 == 0) p.Window(x, 1, side, side < 0 ? Dir.Forward : Dir.Backward, "spine window"); else p.Armor(x, 1, side, "spine wall");
                }
                if ((x - sx0) % 4 == 2) p.Light(x, 0);
                if ((x - sx0) % 4 == 0) { p.Pillar(x, -1, -1, g); p.Pillar(x, 1, -1, g); }
            }
            p.Pillar(sx1, -1, -1, g); p.Pillar(sx1, 1, -1, g);
            // the buildings and their branches
            foreach (var b in p.Buildings) p.Make(b, g);
            // the stairs: both ends (along X) and every side exit (north, along -Z)
            p.Stairs(sx0 - 1, 0, -1, 0, g); p.Stairs(sx1 + 1, 0, 1, 0, g);
            foreach (int x in sideExits) p.Stairs(x, -2, 0, -1, g);
            p.Report = p.Buildings.Count + " buildings, " + p.Blocks.Count + " blocks, " + ((p.X1 - p.X0 + 1) * Cell).ToString("F0") + " x " + ((p.ZMax - p.ZMin + 1) * Cell).ToString("F0") + " m; floor "
                + p.FloorBottomM.ToString("F1") + " m over the base point (highest ground " + top.ToString("F1") + " m + 1 m); pillars " + p.Pillars + " (longest " + p.MaxPillar + " blocks); " + p.Exits.Count + " exits, " + p.StairBlocks + " stair blocks";
            return p;
        }

        void Make(Building b, Func<int, int, double> g)
        {
            int x0 = b.X0, x1 = b.X0 + b.W - 1, z0 = b.Z0, z1 = b.Z0 + b.D - 1;
            int front = b.South ? z0 : z1, back = b.South ? z1 : z0, inward = b.South ? 1 : -1;
            Dir toBack = b.South ? Dir.Backward : Dir.Forward, toFront = b.South ? Dir.Forward : Dir.Backward;
            bool glassRoof = b.Name == "Greenhouse";
            for (int x = x0; x <= x1; x++) for (int z = z0; z <= z1; z++)
            {
                Armor(x, 0, z, b.Name + " floor");
                bool edge = x == x0 || x == x1 || z == z0 || z == z1;
                if (glassRoof && !edge) Window(x, 2, z, Dir.Forward, "greenhouse roof"); else Armor(x, 2, z, b.Name + " roof");
                if (!edge) continue;
                if (z == front && x == b.DoorX) { Put("AirtightSlideDoor", "LargeBlockSlideDoor", x, 1, z, toFront, Dir.Up, "door " + b.Name); continue; }
                bool corner = (x == x0 || x == x1) && (z == z0 || z == z1);
                Dir outward = z == z0 ? Dir.Forward : z == z1 ? Dir.Backward : x == x0 ? Dir.Left : Dir.Right;
                bool window = !corner && ((z == z0 || z == z1) ? (x - x0) % 2 == 0 : (z - z0) % 2 == 0);
                if (window) Window(x, 1, z, outward, "window"); else Armor(x, 1, z, "wall");
            }
            // the branch walkway: the cell between the spine wall line and the front wall (z = +-2), and the opening (z = +-1)
            int bz = b.South ? 2 : -2;
            Armor(b.DoorX, 0, bz, "branch floor"); Armor(b.DoorX, 2, bz, "branch roof");
            Window(b.DoorX - 1, 1, bz, Dir.Left, "branch window"); Window(b.DoorX + 1, 1, bz, Dir.Right, "branch window");
            if (Free(b.DoorX - 1, 0, bz)) Armor(b.DoorX - 1, 0, bz, "branch floor"); if (Free(b.DoorX + 1, 0, bz)) Armor(b.DoorX + 1, 0, bz, "branch floor");
            if (Free(b.DoorX - 1, 2, bz)) Armor(b.DoorX - 1, 2, bz, "branch roof"); if (Free(b.DoorX + 1, 2, bz)) Armor(b.DoorX + 1, 2, bz, "branch roof");
            // pillars: every 4 cells round the building's edge, and the corners
            for (int x = x0; x <= x1; x++) foreach (int z in new[] { z0, z1 }) if ((x - x0) % 4 == 0 || x == x1) Pillar(x, z, -1, g);
            for (int z = z0 + 1; z < z1; z++) foreach (int x in new[] { x0, x1 }) if ((z - z0) % 4 == 0) Pillar(x, z, -1, g);
            // lights down the door column
            for (int z = front + inward; z != back; z += inward) if (Math.Abs(z - front) % 3 == 1) Light(b.DoorX, z);
            Furnish(b, front, back, inward, toBack, toFront);
        }

        /// <summary>Furniture: along the back wall (facing it) and along both side walls, never in the door column (the aisle) or the row
        /// inside the front wall (the cross aisle). Desks and lockers mount with their Front to a wall; the refill station by its Back.</summary>
        void Furnish(Building b, int front, int back, int inward, Dir toBack, Dir toFront)
        {
            int x0 = b.X0 + 1, x1 = b.X0 + b.W - 2, zb = back - inward, zf2 = front + 2 * inward;   // interior x range, the back row, the first row past the cross aisle
            const string D = "LargeBlock";
            Action<string, string, int, int, Dir, string> put = (t, s, x, z, f, r) => { if (x == b.DoorX || !Free(x, 1, z)) return; Put(t, s, x, 1, z, f, Dir.Up, r); };
            Func<int, IEnumerable<int>> backRow = n => { var l = new List<int>(); for (int x = x0; x <= x1; x++) if (x != b.DoorX) l.Add(x); return l.GetRange(0, Math.Min(n, l.Count)); };
            switch (b.Name)
            {
                case "Dorm":
                    foreach (int x in backRow(99)) put("CryoChamber", D + "Bed", x, zb, toBack, "bed");
                    for (int z = zf2; z != zb; z += inward) { put("CryoChamber", D + "Bed", x0, z, Dir.Left, "bed"); put("CargoContainer", D + "Lockers", x1, z, Dir.Right, "lockers"); }
                    put("Cockpit", D + "Bathroom", x0, front + inward, Dir.Left, "bathroom"); put("Cockpit", D + "Toilet", x1, front + inward, Dir.Right, "toilet");
                    break;
                case "Mess hall":
                    foreach (int x in backRow(99)) put("Kitchen", D + "Kitchen", x, zb, toBack, "kitchen");
                    for (int z = zf2; z != zb - inward; z += 2 * inward) for (int x = x0 + 1; x < x1; x++) put("CubeBlock", D + "DeskChairless", x, z, toBack, "table");
                    for (int z = zf2; z != zb; z += inward) { put("Cockpit", D + "Couch", x0, z, Dir.Right, "couch"); put("Cockpit", D + "Couch", x1, z, Dir.Left, "couch"); }
                    break;
                case "Lab": case "Office":
                    foreach (int x in backRow(99)) put("Cockpit", D + "Desk", x, zb, toBack, "desk");
                    for (int z = zf2; z != zb; z += inward) { put("Cockpit", D + "Desk", x0, z, Dir.Left, "desk"); put("CargoContainer", D + "Lockers", x1, z, Dir.Right, "lockers"); }
                    break;
                case "Medical":
                    foreach (int x in backRow(99)) put("CryoChamber", D + "Bed", x, zb, toBack, "bed");
                    put("MedicalRoom", "LargeRefillStation", x0, front + inward, Dir.Right, "refill station");   // Back to the west wall
                    for (int z = zf2; z != zb; z += inward) put("CargoContainer", D + "Lockers", x1, z, Dir.Right, "lockers");
                    break;
                case "Recreation":
                    foreach (int x in backRow(99)) put("Cockpit", D + "Couch", x, zb, toFront, "couch");   // the couch's Back to the wall
                    for (int z = zf2; z != zb; z += inward) { put("Cockpit", D + "Desk", x0, z, Dir.Left, "desk"); put("Cockpit", D + "Desk", x1, z, Dir.Right, "desk"); }
                    break;
                case "Workshop": case "Storage":
                    foreach (int x in backRow(99)) put("CargoContainer", D + "Lockers", x, zb, toBack, "lockers");
                    for (int z = zf2; z != zb; z += inward) { put("CargoContainer", D + "Lockers", x0, z, Dir.Left, "lockers"); put(b.Name == "Workshop" ? "Cockpit" : "CargoContainer", b.Name == "Workshop" ? D + "Desk" : D + "Lockers", x1, z, Dir.Right, b.Name == "Workshop" ? "desk" : "lockers"); }
                    if (b.Name == "Workshop") put("MedicalRoom", "LargeRefillStation", x0, front + inward, Dir.Right, "refill station");
                    break;
                case "Power":
                    foreach (int x in backRow(99)) put("BatteryBlock", "LargeBlockBatteryBlock", x, zb, toBack, "battery");
                    for (int z = zf2; z != zb; z += inward) { put("BatteryBlock", "LargeBlockBatteryBlock", x0, z, Dir.Left, "battery"); put("BatteryBlock", "LargeBlockBatteryBlock", x1, z, Dir.Right, "battery"); }
                    break;
                case "Greenhouse":
                    for (int z = zf2; z != zb + inward; z += 2 * inward) for (int x = x0; x <= x1; x++) put("Planter", D + "Planters", x, z, toBack, "planter");
                    break;
            }
        }

        void Pillar(int x, int z, int top, Func<int, int, double> g, bool armourTop = false)
        {
            if (!Free(x, top, z)) return;
            int yb = (int)Math.Floor(g(x, z) + 0.5); if (yb > top) return;
            for (int y = top; y >= yb; y--) { if (y == yb) Armor(x, y, z, "footing"); else if (y == top && armourTop) Armor(x, y, z, "stair support"); else Put("CubeBlock", "LargeInteriorPillar", x, y, z, Dir.Forward, Dir.Up, "pillar"); }
            Pillars++; MaxPillar = Math.Max(MaxPillar, top - yb + 1);
        }

        /// <summary>A landing at (x, z) outside an exit door, then stairs going (dx, dz), one block down per two cells, to the ground.
        /// The stairs are low at their Front (LargeStairs mount points); each stands on a support whose top is armour, which also
        /// holds the next stair's Back.</summary>
        void Stairs(int x, int z, int dx, int dz, Func<int, int, double> g)
        {
            Armor(x, 0, z, "landing"); Pillar(x, z, -1, g, true);
            Dir dir = dx < 0 ? Dir.Left : dx > 0 ? Dir.Right : dz < 0 ? Dir.Forward : Dir.Backward;
            int cx = x + dx, cz = z + dz;
            for (int k = 0; k < 60; k++)
            {
                int y = -k, lx = cx + dx, lz = cz + dz; double walkLow = y - 0.5;
                if (g(cx, cz) >= y + 0.5 - 0.05) break;
                if (g(lx, lz) > walkLow + 0.5) break;
                Put("CubeBlock", "LargeStairs", Math.Min(cx, lx), y, Math.Min(cz, lz), dir, Dir.Up, "stairs", 2); StairBlocks++;
                Pillar(lx, lz, y - 1, g, true);
                cx += 2 * dx; cz += 2 * dz;
                if (g(cx - dx, cz - dz) >= walkLow - 0.3) break;
            }
        }
    }
}
