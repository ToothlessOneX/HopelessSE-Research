// .pcube planet cubemap container -- HopelessSystemMap's copy.
//
// CARRIED OVER UNCHANGED FROM v3, AND IT NEEDED NO CHANGE: this file is pure
// arithmetic. No System.IO, no engine type, nothing off the mod whitelist. It
// was dropped on 2026-10-04 along with the reader and writer on the grounds
// that the whole pcube path was plugin-only, and that was wrong twice over:
//   1. the format is legal in a mod as written, and
//   2. the two things in here that cost real money to learn -- KEEN'S
//      RESOLUTION RULE and THE FACE ORDER -- would have gone with it.
// Both are recorded below. Neither is recoverable by reasoning; both were
// learned from a planet that loaded and looked fine while being wrong.
using System;

namespace HopelessSystemMap.Core
{
    public static class PCube
    {
        public const uint Magic   = 0x45425543; // "CUBE"
        public const ushort Version = 1;
        public const int Faces    = 6;
        public const int TileLog2 = 5;          // 32x32 -- measured best on real maps
        public const int Tile     = 1 << TileLog2;
        public const int HeaderBytes = 64;
        public const int IndexEntryBytes = 20;

        public const byte MapHeight16  = 0;
        public const byte MapMaterial8 = 1;
        public const byte MapBiome8    = 2;
        public const byte MapOre8      = 3;

        // ORDER MATTERS AND IT IS NOT THE FOLDER ORDER.
        // Sandbox.Engine.Voxels.Planet.MyCubemapHelpers.Faces is
        //   Front=0, Back=1, Left=2, Right=3, Up=4, Down=5
        // and MyHeightCubemap indexes its face array by exactly that. Writing
        // the six faces in "up,down,left,right,front,back" folder order builds
        // a planet that is rotated and seam-broken with no error anywhere.
        public static readonly string[] FaceNames =
            { "front", "back", "left", "right", "up", "down" };

        // KEEN'S RULE, learned the hard way in game:
        //   "Heightmap resolution must be divisible by 8, and after that a power of 4."
        // so only 8, 32, 128, 512, 2048, 8192 are legal. 1024 is NOT (1024/8 = 128,
        // which is not a power of 4) and CreatePruningTree silently refuses every
        // face, disabling the quadtree and every optimisation riding on it. It logs
        // an error and carries on, so nothing throws and the planet looks fine.
        public static bool IsValidResolution(int res)
        {
            if (res < 8 || (res % 8) != 0) return false;
            int q = res / 8;
            while (q > 1) { if ((q & 3) != 0) return false; q >>= 2; }
            return q == 1;
        }

        public static int SnapResolution(int res)
        {
            if (IsValidResolution(res)) return res;
            int best = 8;
            for (int r = 8; r <= 8192; r *= 4) if (r <= res) best = r;
            return best;
        }

        /// <summary>
        /// Resolution from PHYSICAL SIZE, so detail per metre stays constant.
        ///
        /// Heightmap cost is 6*(res+2)^2*2 bytes -- a function of RESOLUTION
        /// ONLY. A 19 km moon and a 120 km planet at 2048 both cost 48.1 MB.
        /// Holding metres-per-texel constant instead gives a 19 km moon FINER
        /// ground detail than a 120 km planet (29 m/texel vs 46) for 3.0 MB
        /// instead of 48.1 -- sixteen times cheaper, by changing one integer.
        ///
        ///     m/texel = (pi * D / 4) / res
        ///
        /// Picks the legal resolution closest in log space, capped, because
        /// snapping down sends a 19 km moon to 128 (117 m/texel, mush) and
        /// snapping up sends a 120 km planet to 8192 (806 MB).
        /// </summary>
        public static int AutoResolution(double radiusMetres, double targetMetresPerTexel, int maxRes)
        {
            if (radiusMetres <= 0) return 2048;
            if (targetMetresPerTexel <= 0) targetMetresPerTexel = 35.0;
            double faceEdge = Math.PI * (radiusMetres * 2.0) / 4.0;
            int best = 8; double bestErr = double.MaxValue;
            for (int r = 8; r <= 8192; r *= 4)
            {
                if (r > maxRes) break;
                double mpt = faceEdge / r;
                double err = Math.Abs(Math.Log(mpt / targetMetresPerTexel));
                if (err < bestErr) { bestErr = err; best = r; }
            }
            return best;
        }

        public static int BitsFor(int range)
        {
            if (range <= 0) return 0;
            int b = 0;
            while (range > 0) { b++; range >>= 1; }
            return b;
        }
    }

    // Per-tile directory entry. Offsets are explicit so the file is seekable:
    // a reader may take one tile at one level and touch nothing else.
    public struct PCubeEntry
    {
        public long Offset;
        public int  Length;
        public int  Bias;      // value subtracted before packing (signed: residuals go negative)
        public byte Bits;
        public byte Flags;
    }

    // WORD-AT-A-TIME. The first cut walked one bit at a time with a branch per bit;
    // every value in a tile shares the same width, so a rolling 64-bit accumulator
    // amortises the shifting across the whole tile instead of paying per bit.
    public static class BitPack
    {
        public static int Pack(byte[] dst, int[] src, int count, int bias, int bits)
        {
            if (bits == 0) return 0;
            ulong mask = bits == 64 ? ulong.MaxValue : ((1UL << bits) - 1UL);
            ulong acc = 0; int have = 0, p = 0;
            for (int i = 0; i < count; i++)
            {
                acc |= ((ulong)(uint)(src[i] - bias) & mask) << have;
                have += bits;
                while (have >= 8) { dst[p++] = (byte)acc; acc >>= 8; have -= 8; }
            }
            if (have > 0) dst[p++] = (byte)acc;
            return p;
        }

        public static void Unpack(byte[] src, int[] dst, int count, int bias, int bits)
        {
            Unpack(src, 0, dst, count, bias, bits);
        }

        /// <summary>
        /// Unpack starting at a byte offset, so a tile can be read straight out
        /// of a whole-file image without copying it into a scratch buffer first.
        /// The old signature is this one at offset 0.
        /// </summary>
        public static void Unpack(byte[] src, int srcOffset, int[] dst, int count, int bias, int bits)
        {
            if (bits == 0)
            {
                for (int i = 0; i < count; i++) dst[i] = bias;
                return;
            }
            uint mask = bits >= 32 ? uint.MaxValue : ((1u << bits) - 1u);
            ulong acc = 0; int have = 0, p = srcOffset, n = src.Length;
            for (int i = 0; i < count; i++)
            {
                while (have < bits)
                {
                    ulong b = p < n ? src[p] : 0UL; p++;
                    acc |= b << have; have += 8;
                }
                dst[i] = (int)((uint)acc & mask) + bias;
                acc >>= bits; have -= bits;
            }
        }
    }
}
