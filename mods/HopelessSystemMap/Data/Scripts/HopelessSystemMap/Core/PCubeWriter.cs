// Builds a .pcube from six square uint16 faces.
// Level 0 is the COARSEST. Each finer level stores the residual against a
// 2x nearest upsample of its parent, so the mip pyramid is not an extra cost --
// it is the compression. A reader that wants LOD 3 stops at LOD 3.
//
// DIFFERENCE FROM THE v3 WRITER, AND THE WHOLE REASON THIS FILE IS LEGAL IN A MOD:
// v3 opened its own FileStream, set `fs.Position` to skip past the header and
// index, streamed the tile payloads, then SEEKED BACK to 0 to fill the header
// in once the offsets were known. A mod has no FileStream -- System.IO.File,
// Directory and FileStream are all off the whitelist -- and what
// MyAPIGateway.Utilities.WriteBinaryFileInLocalStorage hands back is a
// BinaryWriter whose stream is not promised to be seekable.
//
// So this writer NEVER SEEKS. It encodes every tile into memory first, which
// means the offsets are all known before a single byte goes out, and then
// writes header, index and payloads once, in order. Same bytes on disk, same
// format version -- a file written by either writer reads in either reader.
// It costs one buffer the size of the compressed payload, which for the
// resolutions a map globe uses (<= 512) is well under a megabyte.
using System;
using System.IO;
using System.Collections.Generic;

namespace HopelessSystemMap.Core
{
    public static class PCubeWriter
    {
        public static int[] BuildLevels(int size)
        {
            int n = 0, s = size;
            while (s >= PCube.Tile) { n++; s >>= 1; }
            var levels = new int[n];
            s = size;
            for (int i = n - 1; i >= 0; i--) { levels[i] = s; s >>= 1; }
            return levels; // ascending: coarsest .. finest
        }

        static ushort[] Decimate(ushort[] src, int size)
        {
            int h = size >> 1;
            var dst = new ushort[h * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < h; x++)
                    dst[y * h + x] = src[(y * 2) * size + (x * 2)];
            return dst;
        }

        /// <summary>
        /// Encode to a byte[]. The file image is built whole so that nothing has
        /// to seek; Write(BinaryWriter...) is this plus one sequential blit.
        /// </summary>
        public static byte[] Encode(ushort[][] faces, int size, byte mapType)
        {
            if (faces == null || faces.Length != PCube.Faces)
                throw new ArgumentException("need 6 faces");
            int[] levels = BuildLevels(size);
            int nL = levels.Length;
            if (nL == 0) throw new ArgumentException("size below one tile");

            // pyramids[face][level]
            var pyr = new ushort[PCube.Faces][][];
            for (int f = 0; f < PCube.Faces; f++)
            {
                if (faces[f] == null || faces[f].Length != size * size)
                    throw new ArgumentException("face " + f + " is not " + size + "x" + size);
                pyr[f] = new ushort[nL][];
                pyr[f][nL - 1] = faces[f];
                for (int l = nL - 2; l >= 0; l--)
                    pyr[f][l] = Decimate(pyr[f][l + 1], levels[l + 1]);
            }

            int total = 0;
            for (int l = 0; l < nL; l++)
            {
                int t = levels[l] / PCube.Tile;
                total += PCube.Faces * t * t;
            }
            var index = new PCubeEntry[total];
            var blobs = new List<byte[]>(total);

            // PASS ONE: encode every tile, recording its length. Offsets cannot be
            // filled in yet because the payload region does not start until after
            // the index, whose size is known, so they CAN be -- see below.
            int e = 0;
            var resid = new int[PCube.Tile * PCube.Tile];
            var packBuf = new byte[PCube.Tile * PCube.Tile * 4 + 8];
            for (int l = 0; l < nL; l++)
            {
                int sz = levels[l];
                int tiles = sz / PCube.Tile;
                for (int f = 0; f < PCube.Faces; f++)
                {
                    ushort[] cur = pyr[f][l];
                    int[] pred = new int[sz * sz];
                    if (l > 0)
                    {
                        ushort[] par = pyr[f][l - 1];
                        int ps = levels[l - 1];
                        for (int y = 0; y < sz; y++)
                            for (int x = 0; x < sz; x++)
                                pred[y * sz + x] = par[(y >> 1) * ps + (x >> 1)];
                    }
                    for (int ty = 0; ty < tiles; ty++)
                    for (int tx = 0; tx < tiles; tx++)
                    {
                        int lo = int.MaxValue, hi = int.MinValue;
                        for (int y = 0; y < PCube.Tile; y++)
                        for (int x = 0; x < PCube.Tile; x++)
                        {
                            int gx = tx * PCube.Tile + x, gy = ty * PCube.Tile + y;
                            int v = cur[gy * sz + gx] - pred[gy * sz + gx];
                            if (v < lo) lo = v;
                            if (v > hi) hi = v;
                        }
                        int bits = PCube.BitsFor(hi - lo);
                        int n = 0;
                        for (int y = 0; y < PCube.Tile; y++)
                        for (int x = 0; x < PCube.Tile; x++)
                        {
                            int gx = tx * PCube.Tile + x, gy = ty * PCube.Tile + y;
                            resid[n++] = cur[gy * sz + gx] - pred[gy * sz + gx];
                        }
                        int len = BitPack.Pack(packBuf, resid, n, lo, bits);
                        var blob = new byte[len];
                        for (int i = 0; i < len; i++) blob[i] = packBuf[i];
                        blobs.Add(blob);
                        index[e].Length = len;
                        index[e].Bias   = lo;
                        index[e].Bits   = (byte)bits;
                        index[e].Flags  = 0;
                        e++;
                    }
                }
            }

            // The payload region begins immediately after the index, and the index
            // is a fixed size once `total` is known, so every offset is arithmetic.
            long dataStart = PCube.HeaderBytes + (long)total * PCube.IndexEntryBytes;
            long at = dataStart;
            for (int i = 0; i < total; i++) { index[i].Offset = at; at += index[i].Length; }

            var img = new byte[at];
            int p = 0;
            PutU32(img, ref p, PCube.Magic);
            PutU16(img, ref p, PCube.Version);
            img[p++] = (byte)PCube.Faces;
            img[p++] = mapType;
            img[p++] = (byte)nL;
            img[p++] = (byte)PCube.TileLog2;
            PutU16(img, ref p, 0);
            PutI32(img, ref p, size);
            PutI32(img, ref p, total);
            PutI64(img, ref p, PCube.HeaderBytes);
            PutI64(img, ref p, 0); PutI64(img, ref p, 0);
            PutI64(img, ref p, 0); PutI64(img, ref p, 0);
            PutI32(img, ref p, 0); PutI32(img, ref p, 0);
            // The header is a FIXED 64 bytes whatever the fields above add up to;
            // writing fewer and letting the index start where the cursor happens
            // to be is how a file becomes unreadable by the other reader.
            p = PCube.HeaderBytes;
            for (int i = 0; i < total; i++)
            {
                PutI64(img, ref p, index[i].Offset);
                PutI32(img, ref p, index[i].Length);
                PutI32(img, ref p, index[i].Bias);
                img[p++] = index[i].Bits;
                img[p++] = index[i].Flags;
                PutU16(img, ref p, 0);
            }
            for (int i = 0; i < total; i++)
            {
                var b = blobs[i];
                for (int k = 0; k < b.Length; k++) img[p++] = b[k];
            }
            return img;
        }

        /// <summary>Write to an already-open BinaryWriter. Sequential; never seeks.</summary>
        public static void Write(BinaryWriter bw, ushort[][] faces, int size, byte mapType)
        {
            if (bw == null) throw new ArgumentNullException("bw");
            byte[] img = Encode(faces, size, mapType);
            bw.Write(img, 0, img.Length);
            bw.Flush();
        }

        static void PutU16(byte[] b, ref int p, ushort v) { b[p++] = (byte)v; b[p++] = (byte)(v >> 8); }
        static void PutU32(byte[] b, ref int p, uint v)
        { b[p++] = (byte)v; b[p++] = (byte)(v >> 8); b[p++] = (byte)(v >> 16); b[p++] = (byte)(v >> 24); }
        static void PutI32(byte[] b, ref int p, int v) { PutU32(b, ref p, (uint)v); }
        static void PutI64(byte[] b, ref int p, long v)
        { PutU32(b, ref p, (uint)v); PutU32(b, ref p, (uint)(v >> 32)); }
    }
}
