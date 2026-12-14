// StationPlan (v0.62.0, 2026-11-04): A TEST FACILITY that fits the ground as it is (no terrain edits). Owner, 2026-11-04: "a Space
// Engineers city would probably be constructed more like a large scientific facility with buildings connected by walkways"; "lets do
// it so I can hopefully see it within the next hour". Model: the polar research stations -- Halley VI (modules on legs, joined in a
// line) and Amundsen-Scott (raised on columns, so the ground under it does not matter).
// One static large grid (2.5 m blocks): three modules (quarters, lab, workshop + power) in a line, joined by enclosed walkways, all at
// ONE floor level; every module stands on pillars down to the real ground; an outside stair at each end down to the ground.
// US CODE checks (Tests/StationCheck.cs):
//   ceiling height >= 7 ft = 2.13 m (IRC R305.1; IBC 1208.2 7 ft 6 in = 2.29 m for occupiable spaces): ours 2.5 m (one block of air);
//   corridor width >= 44 in = 1.12 m (IBC 1020.2): walkways 2.5 m;
//   two exits from the facility, at opposite ends (IBC 1006/1007: exits remote from each other): an end door + stair at each end;
//   stairs: max riser 7.75 in, min tread 10 in (IRC R311.7.5) = at most 37.8 deg: the game's LargeStairs rise 2.5 m over 5.0 m = 26.6 deg;
//   walkways level (0 %), so no ramp rules apply (ADA 405.2 needs <= 1:12 only for ramps).
// Floor clearance over the highest ground under the facility: 1.0 m (GAME CHOICE; the polar stations stand higher for snow).
// The furniture faces: a block's "Front" face is its Forward direction; desks, kitchen, lockers and beds mount with their Front to the
// wall (CubeBlocks_DecorativePack.sbc mount points), the ceiling light with its Back (CubeBlocks_Lights.sbc), and the stairs are LOW at
// their Front (LargeStairs mount point Front is 0.1 high, Back is full height: CubeBlocks_Interiors.sbc).
// Pure C#, no game types: the game (Game/Station.cs) gives the ground height for a cell and spawns what this returns.
using System;
using System.Collections.Generic;

namespace HopelessBiosphere.Settlement
{
    /// <summary>Directions as Space Engineers' Base6Directions numbers: Forward 0 (-Z), Backward 1 (+Z), Left 2 (-X), Right 3 (+X), Up 4, Down 5.</summary>
    public enum Dir { Forward = 0, Backward = 1, Left = 2, Right = 3, Up = 4, Down = 5 }

    public sealed class Block
    {
        public string Type, Subtype; public int X, Y, Z; public Dir Fwd = Dir.Forward, Up = Dir.Up; public int SX = 1, SY = 1, SZ = 1; public string Role = "";
        public override string ToString() { return Type + "/" + Subtype + " @" + X + "," + Y + "," + Z + " " + Fwd + "/" + Up + " " + Role; }
    }

    public sealed class StationPlan
    {
        public const double Cell = 2.5;               // large grid block (m)
        public const double ClearanceM = 1.0;         // floor bottom over the highest ground (GAME CHOICE)
        public const int ModW = 7, ModD = 5, Gap = 3; // module 7 x 5 blocks outside (17.5 x 12.5 m), walkways 3 blocks (7.5 m)
        public static readonly string[] Modules = { "Quarters", "Lab", "Workshop" };
        public readonly List<Block> Blocks = new List<Block>();
        public double FloorBottomM;                   // the floor's underside above the base point (m, along Up)
        public double OriginUpM;                      // the grid origin (centre of block 0,0,0) above the base point (m)
        public int Pillars, StairBlocks, MaxPillar; public string Report = "";
        readonly Dictionary<long, Block> _cells = new Dictionary<long, Block>();

        public static int Width { get { return Modules.Length * ModW + (Modules.Length - 1) * Gap; } }
        static long K(int x, int y, int z) { return ((long)(x + 4096) << 40) | ((long)(y + 4096) << 20) | (long)(z + 4096); }
        public Block At(int x, int y, int z) { Block b; _cells.TryGetValue(K(x, y, z), out b); return b; }

        void Put(string type, string sub, int x, int y, int z, Dir f = Dir.Forward, Dir u = Dir.Up, string role = "", int len = 1)
        {
            var b = new Block { Type = type, Subtype = sub, X = x, Y = y, Z = z, Fwd = f, Up = u, Role = role };
            if (len == 2) { if (f == Dir.Left || f == Dir.Right) b.SX = 2; else b.SZ = 2; }
            for (int i = 0; i < b.SX; i++) for (int k = 0; k < b.SZ; k++) { long key = K(x + i, y, z + k); if (_cells.ContainsKey(key)) throw new InvalidOperationException("two blocks in one cell: " + b + " and " + _cells[key]); _cells[key] = b; }
            Blocks.Add(b);
        }
        void Armor(int x, int y, int z, string role) { Put("CubeBlock", "LargeBlockArmorBlock", x, y, z, Dir.Forward, Dir.Up, role); }

        /// <summary>groundM(x, z): the ground height (m, along Up) under the centre of cell (x, z), measured from the base point.
        /// Cells run x = 0 .. Width-1 east, z = 0 .. ModD-1 back; the stairs reach out west of x = 0 and east of Width-1.</summary>
        public static StationPlan Make(Func<int, int, double> groundM)
        {
            var p = new StationPlan(); int W = Width;
            double top = double.MinValue;
            for (int x = 0; x < W; x++) for (int z = 0; z < ModD; z++) top = Math.Max(top, groundM(x, z));
            p.FloorBottomM = top + ClearanceM; p.OriginUpM = p.FloorBottomM + Cell / 2;
            Func<int, int, double> g = (x, z) => (groundM(x, z) - p.OriginUpM) / Cell;   // ground in block units relative to the origin

            for (int m = 0; m < Modules.Length; m++)
            {
                int x0 = m * (ModW + Gap), x1 = x0 + ModW - 1;
                for (int x = x0; x <= x1; x++) for (int z = 0; z < ModD; z++) { p.Armor(x, 0, z, "floor"); p.Armor(x, 2, z, "roof"); }
                for (int x = x0; x <= x1; x++) for (int z = 0; z < ModD; z++)
                {
                    bool wall = x == x0 || x == x1 || z == 0 || z == ModD - 1; if (!wall) continue;
                    bool endWall = (x == x0 || x == x1) && z == ModD / 2;
                    if (endWall) { p.Put("AirtightSlideDoor", "LargeBlockSlideDoor", x, 1, z, Dir.Left, Dir.Up, "door " + Modules[m]); continue; }
                    bool corner = (x == x0 || x == x1) && (z == 0 || z == ModD - 1);
                    bool window = !corner && ((z == 0 || z == ModD - 1) ? (x - x0) % 2 == 0 : true);
                    if (window) p.Put("CubeBlock", "LargeWindowSquare", x, 1, z, z == 0 ? Dir.Forward : z == ModD - 1 ? Dir.Backward : x == x0 ? Dir.Left : Dir.Right, Dir.Up, "window");
                    else p.Armor(x, 1, z, "wall");
                }
                p.Furnish(m, x0);
                // ceiling lights down the middle (mounted by their Back to the roof: Forward = Down)
                p.Put("InteriorLight", "SmallLight", x0 + 2, 1, ModD / 2, Dir.Down, Dir.Forward, "light"); p.Put("InteriorLight", "SmallLight", x0 + 4, 1, ModD / 2, Dir.Down, Dir.Forward, "light");
                // pillars: the corners and the long walls' middles
                foreach (var c in new[] { new[] { x0, 0 }, new[] { x1, 0 }, new[] { x0, ModD - 1 }, new[] { x1, ModD - 1 }, new[] { x0 + 3, 0 }, new[] { x0 + 3, ModD - 1 } }) p.Pillar(c[0], c[1], -1, g);
                // the walkway to the next module
                if (m < Modules.Length - 1)
                {
                    int zc = ModD / 2;
                    for (int x = x1 + 1; x < x1 + 1 + Gap; x++)
                    {
                        p.Armor(x, 0, zc, "walkway floor"); p.Armor(x, 2, zc, "walkway roof");
                        bool mid = x == x1 + 1 + Gap / 2;
                        p.Put("CubeBlock", "LargeWindowSquare", x, 1, zc - 1, Dir.Forward, Dir.Up, "walkway window"); p.Put("CubeBlock", "LargeWindowSquare", x, 1, zc + 1, Dir.Backward, Dir.Up, "walkway window");
                        if (mid) { p.Put("InteriorLight", "SmallLight", x, 1, zc, Dir.Down, Dir.Forward, "light"); p.Pillar(x, zc, -1, g); }
                    }
                }
            }
            // the exits: a landing outside each end door, then stairs down to the ground
            p.Exit(-1, Dir.Left, g); p.Exit(W, Dir.Right, g);
            // power: two batteries in the workshop (doors and lights need power)
            p.Report = p.Blocks.Count + " blocks; floor " + p.FloorBottomM.ToString("F2") + " m over the base point (highest ground " + top.ToString("F2") + " m + " + ClearanceM + " m); pillars " + p.Pillars + " (longest " + p.MaxPillar + " blocks); stair blocks " + p.StairBlocks;
            return p;
        }

        void Furnish(int m, int x0)
        {
            int back = ModD - 2, front = 1;   // the interior rows against the back (z = 3) and front (z = 1) walls; z = 2 stays a clear path
            const string Deco = "LargeBlock";
            switch (Modules[m])
            {
                case "Quarters":
                    for (int i = 0; i < 4; i++) Put("CryoChamber", Deco + "Bed", x0 + 1 + i, 1, back, Dir.Backward, Dir.Up, "bed");
                    Put("CargoContainer", Deco + "Lockers", x0 + 5, 1, back, Dir.Backward, Dir.Up, "lockers");
                    Put("Kitchen", Deco + "Kitchen", x0 + 1, 1, front, Dir.Forward, Dir.Up, "kitchen");
                    Put("Cockpit", Deco + "Couch", x0 + 2, 1, front, Dir.Backward, Dir.Up, "couch");   // the couch's Back mounts to the wall
                    Put("Cockpit", Deco + "Bathroom", x0 + 4, 1, front, Dir.Forward, Dir.Up, "bathroom");
                    Put("Cockpit", Deco + "Toilet", x0 + 5, 1, front, Dir.Backward, Dir.Up, "toilet");
                    break;
                case "Lab":
                    for (int i = 0; i < 4; i++) Put("Cockpit", Deco + "Desk", x0 + 1 + i, 1, back, Dir.Backward, Dir.Up, "desk");
                    for (int i = 0; i < 3; i++) Put("Cockpit", Deco + "Desk", x0 + 1 + i, 1, front, Dir.Forward, Dir.Up, "desk");
                    Put("CargoContainer", Deco + "Lockers", x0 + 5, 1, back, Dir.Backward, Dir.Up, "lockers");
                    Put("CargoContainer", Deco + "Lockers", x0 + 5, 1, front, Dir.Forward, Dir.Up, "lockers");
                    break;
                case "Workshop":
                    Put("BatteryBlock", "LargeBlockBatteryBlock", x0 + 1, 1, back, Dir.Forward, Dir.Up, "battery");
                    Put("BatteryBlock", "LargeBlockBatteryBlock", x0 + 2, 1, back, Dir.Forward, Dir.Up, "battery");
                    Put("CargoContainer", Deco + "Lockers", x0 + 4, 1, back, Dir.Backward, Dir.Up, "lockers");
                    Put("CargoContainer", Deco + "Lockers", x0 + 5, 1, back, Dir.Backward, Dir.Up, "lockers");
                    Put("MedicalRoom", "LargeRefillStation", x0 + 1, 1, front, Dir.Backward, Dir.Up, "refill station");   // mounts by its Back only: Back to the wall
                    Put("Cockpit", Deco + "Desk", x0 + 3, 1, front, Dir.Forward, Dir.Up, "desk");
                    break;
            }
        }

        /// <summary>A pillar under cell (x, z) from block y = top down to the ground: LargeInteriorPillar blocks, the lowest an armour
        /// footing whose bottom is at or below the ground.</summary>
        void Pillar(int x, int z, int top, Func<int, int, double> g, bool armourTop = false)
        {
            int yb = (int)Math.Floor(g(x, z) + 0.5); if (yb > top) return;   // the floor already touches the ground here
            // armourTop: the top block is armour (mount points on all faces), so a block beside it can hold to it -- the next stair's
            // Back face (a pillar block mounts only Top and Bottom: the 0.62.0 test left stairs as separate grids)
            for (int y = top; y >= yb; y--) { if (y == yb) Armor(x, y, z, "footing"); else if (y == top && armourTop) Armor(x, y, z, "stair support"); else Put("CubeBlock", "LargeInteriorPillar", x, y, z, Dir.Forward, Dir.Up, "pillar"); }
            Pillars++; MaxPillar = Math.Max(MaxPillar, top - yb + 1);
        }

        /// <summary>A landing at x (outside the end door), then stairs going away (dir Left = west, Right = east), one block down per two
        /// cells, until the walking surface meets the ground; each stair stands on a pillar.</summary>
        void Exit(int x, Dir dir, Func<int, int, double> g)
        {
            int zc = ModD / 2, s = dir == Dir.Left ? -1 : 1;
            Armor(x, 0, zc, "landing"); Pillar(x, zc, -1, g);
            int cx = x + s;   // the first cell past the landing
            for (int k = 0; k < 40; k++)
            {
                int y = -k, lowCell = cx + s, minX = Math.Min(cx, lowCell);
                double walkLow = y - 0.5;                 // the walking surface at the stair's low end (block units)
                if (g(cx, zc) >= y + 0.5 - 0.05) break;   // the ground is already at the landing's level: no more stairs
                if (g(lowCell, zc) > walkLow + 0.5) break;  // the ground rises into this stair's low end: the step off is here
                Put("CubeBlock", "LargeStairs", minX, y, zc, dir, Dir.Up, "stairs", 2); StairBlocks++;
                Pillar(lowCell, zc, y - 1, g, true);
                cx += 2 * s;
                if (g(cx - s, zc) >= walkLow - 0.3) break;   // the stair's foot is on the ground
            }
        }
    }
}
