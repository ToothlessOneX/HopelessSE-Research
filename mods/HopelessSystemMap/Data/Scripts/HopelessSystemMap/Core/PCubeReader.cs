// NOTE, 2026-10-05: `InvalidDataException` IS PROHIBITED IN A MOD. Measured in game -- seven
// errors from this file alone. It is not in the whitelist's 10,424 indexed types at all, while
// `InvalidOperationException` and `ArgumentException` ARE listed. So the malformed-file throws
// below are InvalidOperationException. Same meaning to every caller (nothing catches the specific
// type), and it is the one the engine will let a mod name.
// Reads a .pcube. Two modes:
//   DecodeLevel  -- whole face at one LOD (what the map wants today)
//   DecodeTile   -- one 32x32 tile, touching only its own bytes
//
// THE FILE IS READ ONCE, INTO MEMORY, AND THEN NOT TOUCHED AGAIN.
//
// v3's reader had two paths: slurp the whole file into a byte[], or, past
// 256 MB, keep a FileStream and seek per tile. The seeking path was already the
// slow one and v3 measured why -- a 2048 face is 64x64 tiles, the pyramid below
// it adds a third again, so one face is ~5,400 seek+read pairs and a whole
// planet ~32,000; setting Position throws away FileStream's 4 KB buffer, so
// every one was a syscall. "decoded face 3/6 (left) in 340 ms" was not
// arithmetic, it was I/O. Slurping dropped a face from ~300 ms to ~30.
//
// THE SEEKING PATH IS GONE HERE, and not only because it was slow: FileStream
// and File are off the mod whitelist. This reader is handed BYTES -- from
// MyAPIGateway.Utilities.ReadBinaryFileInLocalStorage via BinaryReader, which
// IS whitelisted -- and decodes out of the array. The 256 MB ceiling that made
// the fallback necessary belonged to 8192 bodies; a map globe is <= 512, where
// a whole planet's pcube is a few hundred kilobytes.
using System;
using System.IO;      // BinaryReader/Path only; File, Directory and FileStream are off the mod whitelist

namespace HopelessSystemMap.Core
{
    public sealed class PCubeReader : IDisposable
    {
        byte[] m_all;                 // the whole file
        public int  BaseSize   { get; private set; }
        public int  LevelCount { get; private set; }
        public byte MapType    { get; private set; }
        int[] m_levels;
        PCubeEntry[] m_index;
        int[] m_levelBase;
        byte[] m_readBuf;

        /// <summary>Read every byte a BinaryReader has left. Mod-legal route in.</summary>
        public static byte[] Slurp(BinaryReader br)
        {
            if (br == null) throw new ArgumentNullException("br");
            // BinaryReader.ReadBytes stops short at end of stream rather than
            // throwing, so the loop is the termination condition, not Length --
            // the stream behind local storage does not promise a usable Length.
            const int Chunk = 1 << 16;
            byte[] buf = new byte[Chunk];
            int used = 0;
            for (;;)
            {
                if (used == buf.Length)
                {
                    var bigger = new byte[buf.Length * 2];
                    for (int i = 0; i < used; i++) bigger[i] = buf[i];
                    buf = bigger;
                }
                int got = br.Read(buf, used, buf.Length - used);
                if (got <= 0) break;
                used += got;
            }
            var all = new byte[used];
            for (int i = 0; i < used; i++) all[i] = buf[i];
            return all;
        }

        public PCubeReader(byte[] image)
        {
            if (image == null) throw new ArgumentNullException("image");
            if (image.Length < PCube.HeaderBytes) throw new InvalidOperationException("pcube truncated");
            m_all = image;
            byte[] head = m_all;

            uint magic = U32(head, 0);
            if (magic != PCube.Magic) throw new InvalidOperationException("not a .pcube");
            ushort ver = U16(head, 4);
            if (ver != PCube.Version) throw new InvalidOperationException("pcube version " + ver);
            // head[6] faces, head[7] mapType, head[8] levels, head[9] tileLog2, head[10..11] pad
            MapType    = head[7];
            LevelCount = head[8];
            BaseSize   = I32(head, 12);
            int total  = I32(head, 16);
            if (LevelCount <= 0 || BaseSize <= 0 || total <= 0)
                throw new InvalidOperationException("pcube header is empty");

            m_levels = PCubeWriter.BuildLevels(BaseSize);
            if (m_levels.Length < LevelCount)
                throw new InvalidOperationException("pcube level count disagrees with its size");
            m_levelBase = new int[LevelCount];
            int acc = 0;
            for (int l = 0; l < LevelCount; l++)
            {
                m_levelBase[l] = acc;
                int t = m_levels[l] / PCube.Tile;
                acc += PCube.Faces * t * t;
            }
            if (acc != total) throw new InvalidOperationException("pcube index size disagrees with its levels");

            int at = PCube.HeaderBytes;
            if (m_all.Length < at + total * PCube.IndexEntryBytes)
                throw new InvalidOperationException("pcube index truncated");
            m_index = new PCubeEntry[total];
            for (int i = 0; i < total; i++)
            {
                m_index[i].Offset = I64(m_all, at);
                m_index[i].Length = I32(m_all, at + 8);
                m_index[i].Bias   = I32(m_all, at + 12);
                m_index[i].Bits   = m_all[at + 16];
                m_index[i].Flags  = m_all[at + 17];
                at += PCube.IndexEntryBytes;
            }
        }

        static uint   U32(byte[] b, int i) { return (uint)(b[i] | (b[i+1] << 8) | (b[i+2] << 16) | (b[i+3] << 24)); }
        static ushort U16(byte[] b, int i) { return (ushort)(b[i] | (b[i+1] << 8)); }
        static int    I32(byte[] b, int i) { return b[i] | (b[i+1] << 8) | (b[i+2] << 16) | (b[i+3] << 24); }
        static long   I64(byte[] b, int i) { return (long)(uint)I32(b, i) | ((long)I32(b, i + 4) << 32); }

        public int LevelSize(int level) { return m_levels[level]; }

        int EntryIndex(int face, int level, int tx, int ty)
        {
            int t = m_levels[level] / PCube.Tile;
            return m_levelBase[level] + (face * t * t) + (ty * t) + tx;
        }

        public void DecodeTile(int face, int level, int tx, int ty, int[] outTile, ref byte[] scratch)
        {
            var e = m_index[EntryIndex(face, level, tx, ty)];
            int n = PCube.Tile * PCube.Tile;
            if (e.Bits == 0)
            {
                for (int i = 0; i < n; i++) outTile[i] = e.Bias;
                return;
            }
            // No copy, no seek, no lock: unpack straight out of the file image,
            // which is what makes this safe to call from six threads at once --
            // the only shared state is the immutable index and the immutable image.
            BitPack.Unpack(m_all, (int)e.Offset, outTile, n, e.Bias, e.Bits);
        }

        public void DecodeTile(int face, int level, int tx, int ty, int[] outTile)
        {
            DecodeTile(face, level, tx, ty, outTile, ref m_readBuf);
        }

        // Full face at `level`, reconstructed from level 0 upward.
        public ushort[] DecodeLevel(int face, int level)
        {
            ushort[] prev = null;
            var tile = new int[PCube.Tile * PCube.Tile];
            byte[] scratch = null;
            for (int l = 0; l <= level; l++)
            {
                int sz = m_levels[l];
                int tiles = sz / PCube.Tile;
                var cur = new ushort[sz * sz];
                int ps = l > 0 ? m_levels[l - 1] : 0;
                for (int ty = 0; ty < tiles; ty++)
                for (int tx = 0; tx < tiles; tx++)
                {
                    DecodeTile(face, l, tx, ty, tile, ref scratch);
                    for (int y = 0; y < PCube.Tile; y++)
                    for (int x = 0; x < PCube.Tile; x++)
                    {
                        int gx = tx * PCube.Tile + x, gy = ty * PCube.Tile + y;
                        int p = (l > 0) ? prev[(gy >> 1) * ps + (gx >> 1)] : 0;
                        cur[gy * sz + gx] = (ushort)(tile[y * PCube.Tile + x] + p);
                    }
                }
                prev = cur;
            }
            return prev;
        }

        public void Dispose() { m_all = null; }
    }
}
