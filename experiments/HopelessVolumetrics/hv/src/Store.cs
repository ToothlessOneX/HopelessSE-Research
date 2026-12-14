// A CACHE FILE THAT CANNOT BE USED FOR THE WRONG THING.
//
// Everything expensive in this plugin is worth computing once and keeping:
// the planet's heightfield costs hundreds of thousands of probes into the
// engine's shape provider, and the climatology costs 6.6 ms a cell across
// 21,312 of them. Both should be built on the first visit to a world and read
// back in milliseconds on every visit after.
//
// THE DANGER IN A CACHE IS NOT THAT IT IS SLOW. It is that it is WRONG and
// nothing says so: a heightfield built for one planet, read back on another,
// puts mountains in the sea with nothing throwing and nothing in the log. So
// every file written here carries
//
//   * a magic number, so a file that is not ours is not parsed at all
//   * a FORMAT version, bumped whenever the payload's meaning changes
//   * a KIND, so a heightfield is never read as a climatology
//   * a KEY - a hash of everything the payload was built FOR, which for a
//     heightfield is the planet's identity and size and for a climatology is
//     the planet's radius, day length and reference temperature
//   * a checksum over the whole thing, so a half-written file from a crash
//     during save is rejected rather than half-believed
//
// A mismatch on any of them is not an error. It is a cache miss, and the
// caller rebuilds. That is the whole point: the fast path is an optimisation
// and the slow path is the truth.
using System;
using System.Text;

namespace HopelessVolumetrics
{
    public static class Store
    {
        /// <summary>"HVC2". Bumped from HVC1 when the header gained the
        /// format field.</summary>
        public static readonly byte[] Magic = { (byte)'H', (byte)'V',
                                                (byte)'C', (byte)'2' };

        /// <summary>The container's own version. A payload's meaning is
        /// versioned by its KIND string, so this only moves when the header
        /// changes.</summary>
        public const int Format = 2;

        /// <summary>Longest payload this will read, bytes. A cache file is
        /// written by this plugin and read by this plugin, but it sits on a
        /// disk anyone can edit, and a length field that is believed without
        /// question is how a corrupt file becomes an allocation of four
        /// gigabytes.</summary>
        public const int MaxPayload = 64 * 1024 * 1024;

        public static byte[] Wrap(string kind, long key, byte[] payload)
        {
            if (payload == null) payload = new byte[0];
            var k = Encoding.ASCII.GetBytes(kind ?? "");
            int n = Magic.Length + 4 + 4 + k.Length + 8 + 4 + payload.Length + 4;
            var b = new byte[n];
            int p = 0;
            for (int i = 0; i < Magic.Length; i++) b[p++] = Magic[i];
            PutInt(b, ref p, Format);
            PutInt(b, ref p, k.Length);
            for (int i = 0; i < k.Length; i++) b[p++] = k[i];
            PutLong(b, ref p, key);
            PutInt(b, ref p, payload.Length);
            for (int i = 0; i < payload.Length; i++) b[p++] = payload[i];
            uint sum = Checksum(b, 0, p);
            PutInt(b, ref p, unchecked((int)sum));
            return b;
        }

        /// <summary>Read a file back. Returns false - a cache MISS, not an
        /// error - for anything that does not match, and says why in
        /// <paramref name="why"/> so a status line can report whether a cache
        /// is being rebuilt and what for.</summary>
        public static bool Unwrap(byte[] b, string kind, long key,
                                  out byte[] payload, out string why)
        {
            payload = null;
            why = "";
            if (b == null || b.Length < Magic.Length + 20)
            { why = "too short"; return false; }
            for (int i = 0; i < Magic.Length; i++)
                if (b[i] != Magic[i]) { why = "not a cache file"; return false; }
            int p = Magic.Length;
            int format = GetInt(b, ref p);
            if (format != Format)
            { why = "format " + format + ", this build writes " + Format;
              return false; }
            int klen = GetInt(b, ref p);
            if (klen < 0 || klen > 64 || p + klen > b.Length)
            { why = "bad kind length"; return false; }
            string k = Encoding.ASCII.GetString(b, p, klen);
            p += klen;
            if (k != (kind ?? ""))
            { why = "holds '" + k + "', wanted '" + kind + "'"; return false; }
            long gotKey = GetLong(b, ref p);
            if (gotKey != key)
            { why = "built for a different planet or settings"; return false; }
            int len = GetInt(b, ref p);
            if (len < 0 || len > MaxPayload || p + len + 4 > b.Length)
            { why = "bad payload length"; return false; }
            int sumAt = p + len;
            uint want = unchecked((uint)GetIntAt(b, sumAt));
            uint got = Checksum(b, 0, sumAt);
            if (want != got)
            { why = "checksum mismatch - a half-written file"; return false; }
            payload = new byte[len];
            Array.Copy(b, p, payload, 0, len);
            return true;
        }

        /// <summary>FNV-1a, 32 bit. Not a cryptographic hash and does not need
        /// to be: it is guarding against a truncated write and a stale file,
        /// not against an adversary.</summary>
        public static uint Checksum(byte[] b, int from, int count)
        {
            uint h = 2166136261u;
            for (int i = from; i < from + count; i++)
            {
                h ^= b[i];
                h *= 16777619u;
            }
            return h;
        }

        /// <summary>A key from the numbers a payload was built for. Rounded
        /// before hashing, because a radius that differs in the ninth decimal
        /// is the same planet and should not throw the cache away.</summary>
        public static long Key(params double[] parts)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < parts.Length; i++)
            {
                double v = parts[i];
                long q = double.IsNaN(v) ? long.MinValue
                       : (long)Math.Round(v * 1000.0);
                for (int s = 0; s < 8; s++)
                {
                    h ^= (ulong)((q >> (s * 8)) & 0xFF);
                    h *= 1099511628211UL;
                }
            }
            return unchecked((long)h);
        }

        /// <summary>And one that also takes a name, for a planet's identity.
        /// </summary>
        public static long Key(string name, params double[] parts)
        {
            long a = Key(parts);
            ulong h = unchecked((ulong)a);
            var s = name ?? "";
            for (int i = 0; i < s.Length; i++)
            {
                h ^= (byte)s[i];
                h *= 1099511628211UL;
            }
            return unchecked((long)h);
        }

        // ---- little-endian primitives --------------------------------------

        public static void PutInt(byte[] b, ref int p, int v)
        {
            b[p++] = (byte)(v & 0xFF);
            b[p++] = (byte)((v >> 8) & 0xFF);
            b[p++] = (byte)((v >> 16) & 0xFF);
            b[p++] = (byte)((v >> 24) & 0xFF);
        }

        public static int GetInt(byte[] b, ref int p)
        {
            int v = GetIntAt(b, p);
            p += 4;
            return v;
        }

        public static int GetIntAt(byte[] b, int p)
        {
            return b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24);
        }

        public static void PutLong(byte[] b, ref int p, long v)
        {
            for (int i = 0; i < 8; i++) b[p++] = (byte)((v >> (i * 8)) & 0xFF);
        }

        public static long GetLong(byte[] b, ref int p)
        {
            long v = 0;
            for (int i = 0; i < 8; i++) v |= ((long)b[p + i]) << (i * 8);
            p += 8;
            return v;
        }

        public static void PutUShort(byte[] b, ref int p, int v)
        {
            if (v < 0) v = 0; else if (v > 65535) v = 65535;
            b[p++] = (byte)(v & 0xFF);
            b[p++] = (byte)((v >> 8) & 0xFF);
        }

        public static int GetUShort(byte[] b, ref int p)
        {
            int v = b[p] | (b[p + 1] << 8);
            p += 2;
            return v;
        }

        public static void PutDouble(byte[] b, ref int p, double v)
        {
            long bits = BitConverter.DoubleToInt64Bits(v);
            PutLong(b, ref p, bits);
        }

        public static double GetDouble(byte[] b, ref int p)
        {
            return BitConverter.Int64BitsToDouble(GetLong(b, ref p));
        }

        /// <summary>Single precision, for fields where a millimetre of snow or
        /// a metre of ground is already more resolution than the physics
        /// has - half the file for no loss that matters.</summary>
        public static void PutFloat(byte[] b, ref int p, float v)
        {
            PutInt(b, ref p, BitConverter.ToInt32(BitConverter.GetBytes(v), 0));
        }

        public static float GetFloat(byte[] b, ref int p)
        {
            return BitConverter.ToSingle(BitConverter.GetBytes(GetInt(b, ref p)), 0);
        }
    }
}
