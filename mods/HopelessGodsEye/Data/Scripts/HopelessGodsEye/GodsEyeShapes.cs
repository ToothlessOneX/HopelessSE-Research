// GodsEyeShapes - what each grid looks like, from its real blocks.
//
// A ship on the screen is drawn from its blocks, so it is recognisable: the
// cockpit glass at the front, thrusters at the back, turrets where they are.
// Reading every block is not free, so a grid's shape is built once and kept
// for 30 seconds, at most a few grids per frame across all screens, and a
// big grid is merged into larger cubes until it fits the sprite budget.
//
// Block calls copied from HopelessEncounters' GameBridge, where they compile
// and run: IMyCubeGrid.GetBlocks(list, null), FatBlock.BlockDefinition.TypeId.
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRageMath;

namespace HopelessGodsEye
{
    public static class Shapes
    {
        class Entry
        {
            public GridShape Shape;
            public double BuiltAt;
            public int Merge;       // grid cells per shape cell along each axis
            public double GridSize;
        }

        static readonly Dictionary<long, Entry> s_cache = new Dictionary<long, Entry>();
        static readonly List<IMySlimBlock> s_blocks = new List<IMySlimBlock>();
        static int s_builtThisTick;
        static int s_tick = -1;

        public const int CellBudget = 900;
        public const double MaxAgeSeconds = 30;
        public const int BuildsPerTick = 2;
        public static int Built, Failed;
        public static double LastBuildMs;

        /// <summary>The grid's shape and where its cell (0,0,0) sits, or null
        /// when not built yet (it will be on a later frame).</summary>
        public static GridShape Get(IMyCubeGrid grid, double now, int tick, out Vector3D origin)
        {
            origin = Vector3D.Zero;
            if (grid == null) return null;
            if (tick != s_tick) { s_tick = tick; s_builtThisTick = 0; }

            Entry e;
            bool have = s_cache.TryGetValue(grid.EntityId, out e);
            if ((!have || now - e.BuiltAt > MaxAgeSeconds) && s_builtThisTick < BuildsPerTick)
            {
                s_builtThisTick++;
                var fresh = Build(grid, now);
                if (fresh != null) { e = fresh; have = true; s_cache[grid.EntityId] = e; }
            }
            if (!have || e.Shape == null) return null;

            // Cell (0,0,0) covers grid cells 0..Merge-1 on each axis; its centre
            // is half a merged cell in from block (0,0,0)'s centre.
            MatrixD m = grid.WorldMatrix;
            double off = (e.Merge - 1) * 0.5 * e.GridSize;
            origin = grid.GridIntegerToWorld(Vector3I.Zero) + (m.Right + m.Up + m.Backward) * off;
            return e.Shape;
        }

        static Entry Build(IMyCubeGrid grid, double now)
        {
            DateTime t0 = DateTime.UtcNow;
            try
            {
                s_blocks.Clear();
                grid.GetBlocks(s_blocks, null);
                double size = grid.GridSize;

                // Every occupied grid cell and what occupies it.
                var cells = new Dictionary<Vector3I, CellKind>();
                for (int i = 0; i < s_blocks.Count; i++)
                {
                    var slim = s_blocks[i];
                    if (slim == null) continue;
                    CellKind k = KindOf(slim);
                    var fat = slim.FatBlock;
                    if (fat != null)
                    {
                        Vector3I a = fat.Min, b = fat.Max;
                        for (int x = a.X; x <= b.X; x++)
                            for (int y = a.Y; y <= b.Y; y++)
                                for (int z = a.Z; z <= b.Z; z++)
                                    Put(cells, new Vector3I(x, y, z), k);
                    }
                    else Put(cells, slim.Position, k);
                }
                s_blocks.Clear();

                // Merge until it fits the budget.
                int merge = 1;
                Dictionary<Vector3I, CellKind> merged = cells;
                while (merged.Count > CellBudget && merge < 64)
                {
                    merge *= 2;
                    merged = new Dictionary<Vector3I, CellKind>();
                    foreach (var kv in cells)
                    {
                        var key = new Vector3I(FloorDiv(kv.Key.X, merge), FloorDiv(kv.Key.Y, merge), FloorDiv(kv.Key.Z, merge));
                        Put(merged, key, kv.Value);
                    }
                }

                var shape = new GridShape { CellM = size * merge };
                foreach (var kv in merged)
                    shape.Cells.Add(new ShapeCell { X = (short)kv.Key.X, Y = (short)kv.Key.Y, Z = (short)kv.Key.Z, Kind = kv.Value });

                Built++;
                LastBuildMs = (DateTime.UtcNow - t0).TotalMilliseconds;
                return new Entry { Shape = shape, BuiltAt = now, Merge = merge, GridSize = size };
            }
            catch (Exception ex)
            {
                Failed++;
                if (Failed <= 3) Credit.Log("reading a grid's blocks failed (logged 3 times at most): " + ex.Message);
                return new Entry { Shape = null, BuiltAt = now, Merge = 1, GridSize = 2.5 };
            }
        }

        static int FloorDiv(int a, int b) { return a >= 0 ? a / b : -((-a + b - 1) / b); }

        /// <summary>Keep the most telling kind when blocks share a cell.</summary>
        static void Put(Dictionary<Vector3I, CellKind> d, Vector3I key, CellKind k)
        {
            CellKind old;
            if (!d.TryGetValue(key, out old) || Rank(k) > Rank(old)) d[key] = k;
        }

        static int Rank(CellKind k)
        {
            switch (k)
            {
                case CellKind.Glass: return 6;
                case CellKind.Thrust: return 5;
                case CellKind.Weapon: return 4;
                case CellKind.Power: return 3;
                case CellKind.Light: return 2;
                case CellKind.Machine: return 1;
            }
            return 0;
        }

        static CellKind KindOf(IMySlimBlock slim)
        {
            string type = "", sub = "";
            try
            {
                if (slim.FatBlock != null)
                {
                    var def = slim.FatBlock.BlockDefinition;
                    type = def.TypeId.ToString();
                    sub = def.SubtypeName ?? "";
                }
                else
                {
                    var d = slim.BlockDefinition;
                    if (d != null) sub = d.Id.SubtypeName ?? "";
                }
            }
            catch (Exception) { }

            if (sub.IndexOf("Window", StringComparison.OrdinalIgnoreCase) >= 0) return CellKind.Glass;
            if (type.Length == 0) return CellKind.Armor;
            if (Has(type, "Thrust")) return CellKind.Thrust;
            if (Has(type, "Cockpit")) return CellKind.Glass;
            if (Has(type, "Reactor") || Has(type, "Battery") || Has(type, "SolarPanel") ||
                Has(type, "HydrogenEngine") || Has(type, "WindTurbine")) return CellKind.Power;
            if (Has(type, "Turret") || Has(type, "Gun") || Has(type, "Missile") || Has(type, "Weapon")) return CellKind.Weapon;
            if (Has(type, "Light")) return CellKind.Light;
            return CellKind.Machine;
        }

        static bool Has(string s, string part) { return s.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0; }

        public static void Forget()
        {
            s_cache.Clear();
            s_blocks.Clear();
            Built = Failed = 0;
        }
    }
}
