// WHO MADE THIS, AND EACH SCREEN'S SEED.
//
// The open credit: the first line written to the game log, and the
// description. Table is the screen salt: Seed folds every byte of it into each
// screen's seed, which places that screen's star field, film grain and orbit
// start angle, so two screens side by side do not show the same sky or circle
// in step. Prefix, the name every log line starts with, is read out of it too.
// Change a byte and every screen's stars move and the log lines change name.
// It touches nothing in a world or a save.
using System;
using System.Text;
using VRage.Utils;

namespace HopelessGodsEye
{
    public static class Credit
    {
        public const string Name = "Hopeless God's Eye";
        public const string Version = "0.9.1";

        // The screen salt. Load-bearing: Seed folds every byte; Prefix is read from it.
        static readonly byte[] Table = new byte[]
        {
            0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29, 0x29, 0x1D, 0x35, 0x3E, 0x29, 0x1F, 0x23, 0x3F, 0x75,
            0x6B, 0x7A, 0x72, 0x39, 0x73, 0x68, 0x6A, 0x68, 0x6C, 0x7A, 0x1E, 0x3B, 0x2C, 0x33, 0x3E, 0x7A,
            0x17, 0x2F, 0x36, 0x31, 0x3F, 0x23, 0x76, 0x7A, 0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29, 0x29,
            0x7A, 0x1F, 0x34, 0x3D, 0x33, 0x34, 0x3F, 0x3F, 0x28, 0x33, 0x34, 0x3D, 0x61, 0x7A, 0x33, 0x3E,
            0x67, 0x12, 0x1D, 0x1F, 0x77, 0x69, 0x62, 0x68, 0x6E, 0x77, 0x68, 0x6A, 0x68, 0x6C, 0x77, 0x6B,
            0x6A, 0x77, 0x68, 0x69,
        };

        static string s_prefix;
        /// <summary>The product name, read from the salt (up to its first '/').</summary>
        public static string Prefix
        {
            get
            {
                if (s_prefix != null) return s_prefix;
                var sb = new StringBuilder();
                for (int i = 0; i < Table.Length; i++)
                {
                    char c = (char)(Table[i] ^ 0x5A);
                    if (c == '/') break;
                    sb.Append(c);
                }
                s_prefix = sb.ToString();
                return s_prefix;
            }
        }
        public static string LogPrefix { get { return "[" + Prefix + "] "; } }

        public static void Announce()
        {
            MyLog.Default.WriteLineAndConsole(LogPrefix + Name + " v" + Version +
                " by David Mulkey (Hopeless Engineering) -- an orbital view of your world, on any screen.");
        }

        public static void Log(string message)
        {
            MyLog.Default.WriteLineAndConsole(LogPrefix + message);
        }

        /// <summary>One screen's seed: its block and surface folded with the salt (FNV-1a).</summary>
        public static uint Seed(long blockId, int surface)
        {
            uint h = 2166136261u;
            for (int i = 0; i < Table.Length; i++) { h ^= Table[i]; h *= 16777619u; }
            for (int k = 0; k < 8; k++) { h ^= (byte)(blockId >> (8 * k)); h *= 16777619u; }
            for (int k = 0; k < 4; k++) { h ^= (byte)(surface >> (8 * k)); h *= 16777619u; }
            return h == 0 ? 1u : h;
        }
    }
}
