// HopelessBlocks - World.cs
//
// THE WORLD'S SHAPE AND ITS PHYSICS. PURE: no engine references, so every
// number below is testable without the game running.
//
// WHY THERE IS NO PLANET
// Measured in Sandbox.Game.dll: MyPlanet.set_Storage does a castclass (not an
// isinst) to MyPlanetStorageProvider, and every IMyStorageDataProvider member on
// that class is final virtual. A planet cannot be given a foreign provider at
// any privilege level. So this game does not borrow a planet. It is one voxel
// map with gravity and air of our own, and it is flat, which a planet can never be.
//
// COORDINATES
// Minecraft's Y is the player-facing number, so world Y IS Minecraft Y: stand on
// the plain and the readout says 64. The voxel map's min corner is therefore
// placed at (-HalfSpan, MinY, -HalfSpan) in world metres, and
//
//     voxelX = worldX + HalfSpan      voxelY = worldY - MinY      voxelZ = worldZ + HalfSpan
//
// One voxel is one metre: VOXEL_SIZE_IN_METRES = 1, read out of VRage.dll.
//
// STORAGE SIZE
// Measured: MyOctreeStorage(provider, size) takes max(X,Y,Z), rounds it up with
// GetNearestBiggerPowerOfTwo and makes a CUBE. There is no slab. So the storage
// is a 2^14 cube and the world is a thin band inside it.
//
// AND THE REST OF THE CUBE COSTS NOTHING, WHICH I HAD WRONG ONCE
// Measured in MyOctreeStorage.ResetInternal, the m_dataProvider == null branch:
//     content  root node = initobj MyOctreeNode   -> all data bytes 0x00 -> AIR
//     material root node = MyOctreeNode(0xFF)     -> material 255 = NULL_MATERIAL
// A mod-created storage is EMPTY, not solid. I first read the 0xFF and recorded
// that a fresh storage was solid rock; the 0xFF is the MATERIAL node and the
// CONTENT node beside it is zeroed. So the sky needs no writing at all and the
// generator only ever writes the ground band. The earlier claim is withdrawn here
// rather than deleted, because it changed the design once already.

namespace HopelessBlocks
{
    public static class World
    {
        // ---- vertical extent, Minecraft's own ----
        // Minecraft 1.18 and later: build range y -64 .. 319 inclusive, 384 levels.
        public const int MinY = -64;
        public const int MaxY = 319;
        public const int Height = MaxY - MinY + 1;      // 384

        // The layer boundaries are Minecraft's: bedrock floor at the bottom,
        // deepslate up to y 0, stone above it, soil under a grass top.
        public const int BedrockY   = MinY;             // -64
        public const int DeepslateTopY = -1;            // deepslate -63 .. -1
        public const int StoneTopY  = 57;               // stone 0 .. 57
        public const int DirtTopY   = 62;               // dirt 58 .. 62
        public const int SurfaceY   = 63;               // grass block at 63
        public const int SeaLevelY  = 62;               // Minecraft's sea level
        public const int StandY     = SurfaceY + 1;     // feet rest here: 64

        // The highest voxel the generator ever writes. Everything above is the
        // storage's own default, which is air.
        public const int TopWrittenY = SurfaceY;

        // ---- horizontal extent ----
        // 2^14 voxels across. Top octree lod is log2(size) - 4 = 10, comfortably
        // inside the 4-bit lod field (MyCellCoord.PackId64Static is lod << 60, so
        // lod >= 16 aliases). 8192 m in every direction from spawn.
        public const int StorageLog2 = 14;
        public const int StorageSize = 1 << StorageLog2;   // 16384
        public const int HalfSpan    = StorageSize / 2;    // 8192

        // STATED LIMIT: Minecraft's default world border is +/- 29,999,984 blocks.
        // This is +/- 8,192. The ceiling before the lod field aliases is 2^19,
        // which would be +/- 262,144, so the span can grow by a factor of 32 if it
        // ever needs to. It is not an engine wall, it is a chosen number.

        // ---- physics ----
        // MyGravityProviderSystem.G = 9.81 is the engine's own figure, measured.
        // Minecraft's gravity is about 32 m/s^2 and its blocks are 1 m, which is
        // one of the places "faithful" and "playable in this engine" disagree:
        // a Space Engineers character jumps and walks against 9.81. Using the
        // engine's g keeps the character animation and jetpack honest, and the
        // difference is recorded rather than silently split.
        public const float GravityY = -9.81f;

        // Oxygen 1.0 reads as full atmosphere, so no helmet and no suit drain.
        public const float Oxygen = 1.0f;

        // Air and gravity stop at the storage walls plus a margin, so stepping
        // off the edge is a fall into vacuum rather than an invisible floor.
        public const double FieldMarginM = 64.0;

        // ---- conversions ----
        public static int VoxelYFromWorldY(int worldY) { return worldY - MinY; }
        public static int WorldYFromVoxelY(int voxelY) { return voxelY + MinY; }
        public static int VoxelXFromWorldX(int worldX) { return worldX + HalfSpan; }
        public static int WorldXFromVoxelX(int voxelX) { return voxelX - HalfSpan; }
        // Z is the same arithmetic as X. Named separately anyway, because code
        // that converts a Z with a function called VoxelXFromWorldX reads like a
        // bug even when it is not.
        public static int VoxelZFromWorldZ(int worldZ) { return worldZ + HalfSpan; }
        public static int WorldZFromVoxelZ(int voxelZ) { return voxelZ - HalfSpan; }

        public static bool InsideBuildRange(int worldY)
        {
            return worldY >= MinY && worldY <= MaxY;
        }

        public static bool InsideHorizontal(int worldX, int worldZ)
        {
            return worldX >= -HalfSpan && worldX < HalfSpan
                && worldZ >= -HalfSpan && worldZ < HalfSpan;
        }

        public static bool InsideWorld(int worldX, int worldY, int worldZ)
        {
            return InsideHorizontal(worldX, worldZ) && InsideBuildRange(worldY);
        }

        // The field volume, in world metres, for gravity and air. Taller than the
        // build range so a jetpack above the build limit still falls back down.
        public static void FieldBounds(out double minX, out double minY, out double minZ,
                                      out double maxX, out double maxY, out double maxZ)
        {
            minX = -HalfSpan - FieldMarginM;
            maxX =  HalfSpan + FieldMarginM;
            minZ = -HalfSpan - FieldMarginM;
            maxZ =  HalfSpan + FieldMarginM;
            minY = MinY - FieldMarginM;
            maxY = MaxY + FieldMarginM * 16.0;   // 1024 m of sky with gravity in it
        }

        public static bool InField(double x, double y, double z)
        {
            double a, b, c, d, e, f;
            FieldBounds(out a, out b, out c, out d, out e, out f);
            return x >= a && x <= d && y >= b && y <= e && z >= c && z <= f;
        }

        // The gravity vector at a point. Flat and constant, which is the whole
        // reason this is not a planet.
        public static void GravityAt(double x, double y, double z,
                                     out float gx, out float gy, out float gz)
        {
            gx = 0f; gz = 0f;
            gy = InField(x, y, z) ? GravityY : 0f;
        }

        public static float OxygenAt(double x, double y, double z)
        {
            return InField(x, y, z) ? Oxygen : 0f;
        }

        // Where a new player stands. Centre of the world, on top of the grass.
        public static void SpawnPoint(out double x, out double y, out double z)
        {
            x = 0.5; y = StandY; z = 0.5;
        }
    }
}
