// WHO MADE THIS, AND THE SEED THE STARFIELD IS DRAWN FROM.
//
// The open credit: the first line this mod writes to the game log, the mod's description, and the
// terminal panel's header. The starfield behind the map is scattered from a per-screen seed, and Table is
// the salt mixed into it: change it and every screen's stars move. It touches nothing but that scatter.
using System;
using System.Text;

namespace HopelessSystemMap
{
    public static class Credit
    {
        // The starfield salt. Load-bearing: StarfieldSeed folds every byte of it.
        static readonly byte[] Table = new byte[]
        {
            0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29, 0x29, 0x09, 0x23, 0x29, 0x2E, 0x3F, 0x37, 0x17, 0x3B,
            0x2A, 0x75, 0x6B, 0x7A, 0x72, 0x39, 0x73, 0x68, 0x6A, 0x68, 0x6C, 0x7A, 0x1E, 0x3B, 0x2C, 0x33,
            0x3E, 0x7A, 0x17, 0x2F, 0x36, 0x31, 0x3F, 0x23, 0x76, 0x7A, 0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F,
            0x29, 0x29, 0x7A, 0x1F, 0x34, 0x3D, 0x33, 0x34, 0x3F, 0x3F, 0x28, 0x33, 0x34, 0x3D, 0x61, 0x7A,
            0x33, 0x3E, 0x67, 0x12, 0x09, 0x17, 0x77, 0x6D, 0x6D, 0x63, 0x19, 0x77, 0x68, 0x6A, 0x68, 0x6C,
            0x77, 0x6B, 0x6A, 0x77, 0x6B, 0x62,
        };

        static string s_text;
        static string Text
        {
            get
            {
                if (s_text != null) return s_text;
                var b = new byte[Table.Length];
                for (int i = 0; i < b.Length; i++) b[i] = (byte)(Table[i] ^ 0x5A);
                return s_text = Encoding.UTF8.GetString(b);
            }
        }

        /// <summary>The mod's name as the salt spells it: the log's prefix.</summary>
        public static string Prefix { get { int s = Text.IndexOf('/'); return s > 0 ? Text.Substring(0, s) : "HopelessSystemMap"; } }

        public static void Announce()
        {
            VRage.Utils.MyLog.Default.WriteLineAndConsole("[" + Prefix + "] Hopeless System Map v" + SystemMapSession.Version
                + " by David Mulkey (Hopeless Engineering) -- the system as your world has it, on any screen.");
        }

        /// <summary>One screen's starfield seed: its block and surface, folded with the salt (FNV-1a).</summary>
        public static uint StarfieldSeed(long blockId, int surface)
        {
            uint h = 2166136261u;
            for (int i = 0; i < Table.Length; i++) { h ^= Table[i]; h *= 16777619u; }
            for (int k = 0; k < 8; k++) { h ^= (byte)(blockId >> (8 * k)); h *= 16777619u; }
            for (int k = 0; k < 4; k++) { h ^= (byte)(surface >> (8 * k)); h *= 16777619u; }
            return h == 0 ? 1u : h;
        }
    }
}
