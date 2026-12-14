// Hopeless Battleship -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
//
// THE PLAY AREA. One board cell = 100 m. Station at the world origin; BLUE fleet zone x -1300..-300,
// RED fleet zone x 300..1300, both z -500..500, grid plane y = -50 (the zones and the station are in the
// scenario world; /bs arena builds nothing yet). The same mapping is in tools/arena.py; ArenaTest compares them.
// Ships: prefabs HB_<Type>_<Blue|Red> (tools/ships.py), bow at the grid origin, spawned with
// SpawningOptions.UseGridOrigin so the grid origin lands on the given position (measured in MyPrefabManager IL).
using System;
using System.Collections.Generic;
using VRageMath;

namespace HopelessBattleship
{
    public static class ArenaMap
    {
        public const double Cell = 100, PlaneY = -50, Near = 300, Far = 1300, Keel = 10, Block = 2.5;
        public static readonly int[] ShipBlocks = { 196, 156, 116, 116, 76 };   // hull length in blocks (bow at local z 0)
        public static readonly string[] Prefab = { "Carrier", "Battleship", "Cruiser", "Submarine", "Destroyer" };

        /// side 0 = BLUE zone (west), 1 = RED zone (east). Seen from the station: columns left to right, row 1 nearest. PURE.
        public static Vector3D CellCentre(int side, int col, int row)
        {
            if (side == 0) return new Vector3D(-Near - (row + 0.5) * Cell, PlaneY, 500 - (col + 0.5) * Cell);
            return new Vector3D(Near + (row + 0.5) * Cell, PlaneY, -500 + (col + 0.5) * Cell);
        }

        /// Bow toward the ship's first cell. PURE.
        public static Vector3D Forward(int side, bool down)
        {
            if (down) return side == 0 ? new Vector3D(1, 0, 0) : new Vector3D(-1, 0, 0);
            return side == 0 ? new Vector3D(0, 0, 1) : new Vector3D(0, 0, -1);
        }

        /// Grid origin (bow tip) for ship type t with its bow on (x, y). PURE.
        public static Vector3D Origin(int side, int t, int x, int y, bool down)
        {
            int n = Fleet.Types[t].Len;
            var p = Vector3D.Zero;
            for (int i = 0; i < n; i++) p += CellCentre(side, down ? x : x + i, down ? y + i : y);
            p /= n;
            double half = (ShipBlocks[t] - 1) / 2.0 * Block;
            var f = Forward(side, down);
            return new Vector3D(p.X + f.X * half, p.Y + Keel, p.Z + f.Z * half);
        }

        /// Is fleet slot i (side * 5 + type) hidden on this player's machine? The enemy's afloat ships are, during a
        /// battle; own ships, sunk ships and everything after the end are drawn. Spectators see all. PURE.
        public static bool Hide(ViewState v, int i)
        {
            int side = i / 5, t = i % 5;
            bool enemy = v.MySide >= 0 && side != v.MySide;
            return v.Phase == Phase.Battle && enemy && v.Enemy.Ships[t] == null;
        }

        public static string PrefabName(int t, int side) { return "HB_" + Prefab[t] + "_" + (side == 0 ? "Blue" : "Red"); }

        /// Marker position: above the cell, high enough to clear the tallest ship (carrier island 82 m). PURE.
        public static Vector3D MarkerPos(int side, int col, int row) { return CellCentre(side, col, row) + new Vector3D(0, 100, 0); }
    }

    /// A shot the session must show in space (marker, effect, a sunk ship going dark).
    public struct ShotEvent { public int Side, X, Y, SunkType; public Result R; }
}
