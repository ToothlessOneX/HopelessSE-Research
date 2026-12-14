// HopelessBlocks - Blocks.cs
//
// THE BLOCK PALETTE. PURE: this file references nothing from the engine and is
// compiled and tested on its own.
//
// A block type in this game is a VOXEL MATERIAL in the engine, so the palette
// is bounded by what a voxel material byte can hold. Measured in VRage.dll:
//
//     MyVoxelConstants.VOXEL_CONTENT_EMPTY = 0x00
//     MyVoxelConstants.VOXEL_CONTENT_FULL  = 0xFF
//     MyVoxelConstants.VOXEL_ISO_LEVEL     = 0x7F
//     MyVoxelConstants.NULL_MATERIAL       = 0xFF
//
// So material bytes 0..254 are real and 255 means "no material". That is a hard
// ceiling of 255 BLOCK TYPES THAT CAN BE TERRAIN, and it is stated here rather
// than discovered later: Minecraft has far more blocks than that, so blocks past
// the ceiling have to be something other than a voxel material. Nothing in this
// milestone is near it.
//
// Ids are OURS and are not material bytes. The engine assigns material bytes at
// definition load time in load order, so a hardcoded byte is a bug waiting for
// somebody to install a second mod. Bridge resolves SubtypeName -> byte once at
// load and a probe asserts every name in this table resolved.

namespace HopelessBlocks
{
    // Air is 0 so that a default(ushort) reads as air rather than as stone.
    public enum BlockId : ushort
    {
        Air         = 0,
        Bedrock     = 1,
        Deepslate   = 2,
        Stone       = 3,
        Dirt        = 4,
        GrassBlock  = 5,
    }

    public struct BlockDef
    {
        public BlockId Id;
        public string Name;          // the Minecraft name, as the player knows it
        public string SubtypeName;   // our voxel material subtype in Data/
        public bool IsAir;
        public bool Breakable;       // bedrock is not, in survival

        public BlockDef(BlockId id, string name, string subtype, bool isAir, bool breakable)
        {
            Id = id; Name = name; SubtypeName = subtype;
            IsAir = isAir; Breakable = breakable;
        }
    }

    public static class Blocks
    {
        public const byte ContentEmpty = 0x00;
        public const byte ContentFull  = 0xFF;
        public const byte NullMaterial = 0xFF;
        public const int  MaxBlockTypes = 255;   // bytes 0..254

        // Order here is not load order and carries no meaning. Keep it stable
        // anyway: a saved world stores material BYTES, and if the Data/ file's
        // definition order changes, old saves read the wrong blocks. The
        // definition file is the contract, not this list.
        private static readonly BlockDef[] s_table = new BlockDef[]
        {
            new BlockDef(BlockId.Air,        "Air",         null,                      true,  false),
            new BlockDef(BlockId.Bedrock,    "Bedrock",     "HB_Bedrock",              false, false),
            new BlockDef(BlockId.Deepslate,  "Deepslate",   "HB_Deepslate",            false, true),
            new BlockDef(BlockId.Stone,      "Stone",       "HB_Stone",                false, true),
            new BlockDef(BlockId.Dirt,       "Dirt",        "HB_Dirt",                 false, true),
            new BlockDef(BlockId.GrassBlock, "Grass Block", "HB_GrassBlock",           false, true),
        };

        public static int Count { get { return s_table.Length; } }

        public static bool TryGet(BlockId id, out BlockDef def)
        {
            for (int i = 0; i < s_table.Length; i++)
            {
                if (s_table[i].Id == id) { def = s_table[i]; return true; }
            }
            def = default(BlockDef);
            return false;
        }

        public static BlockDef Get(BlockId id)
        {
            BlockDef d;
            if (!TryGet(id, out d))
                throw new System.ArgumentException("no block definition for id " + (ushort)id);
            return d;
        }

        public static bool IsAir(BlockId id) { return id == BlockId.Air; }

        public static bool Breakable(BlockId id)
        {
            BlockDef d;
            return TryGet(id, out d) && d.Breakable;
        }

        public static string NameOf(BlockId id)
        {
            BlockDef d;
            return TryGet(id, out d) ? d.Name : "Unknown";
        }

        public static string SubtypeOf(BlockId id)
        {
            BlockDef d;
            return TryGet(id, out d) ? d.SubtypeName : null;
        }

        // Every non-air subtype, for Bridge to resolve and for the probe to check.
        public static string[] Subtypes()
        {
            int n = 0;
            for (int i = 0; i < s_table.Length; i++)
                if (s_table[i].SubtypeName != null) n++;
            string[] outp = new string[n];
            int k = 0;
            for (int i = 0; i < s_table.Length; i++)
                if (s_table[i].SubtypeName != null) outp[k++] = s_table[i].SubtypeName;
            return outp;
        }

        // Content byte for a block. Binary on purpose: 0 or 255 and nothing
        // between is what makes the Dual Contouring mesher draw a flat face and
        // a sharp corner instead of a rounded blob. Hopeless Caverns had to ramp
        // its wall to get the opposite result; this is the same dial the other way.
        public static byte ContentOf(BlockId id)
        {
            return IsAir(id) ? ContentEmpty : ContentFull;
        }

        public static bool IdsAreUnique()
        {
            for (int i = 0; i < s_table.Length; i++)
                for (int j = i + 1; j < s_table.Length; j++)
                    if (s_table[i].Id == s_table[j].Id) return false;
            return true;
        }

        public static bool SubtypesAreUnique()
        {
            for (int i = 0; i < s_table.Length; i++)
            {
                if (s_table[i].SubtypeName == null) continue;
                for (int j = i + 1; j < s_table.Length; j++)
                    if (s_table[i].SubtypeName == s_table[j].SubtypeName) return false;
            }
            return true;
        }
    }
}
