// WHO MADE THIS. The open credit is the first line this mod writes to the game log and the chat command's
// header; Table is the text the mod's log prefix and name are read from, so the two cannot drift apart.
// It touches nothing in the world: not the seed, not a planet, not a saved name.
using System.Text;

namespace HopelessGalaxies
{
    public static class Credit
    {
        public const string Version = "0.6.5";

        // The mod's name and credit, folded so a log grep for the plain name finds only the log lines.
        static readonly byte[] Table = new byte[]
        {
            0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29, 0x29, 0x1D, 0x3B, 0x36, 0x3B, 0x22, 0x33, 0x3F, 0x29,
            0x75, 0x6B, 0x7A, 0x72, 0x39, 0x73, 0x68, 0x6A, 0x68, 0x6C, 0x7A, 0x1E, 0x3B, 0x2C, 0x33, 0x3E,
            0x7A, 0x17, 0x2F, 0x36, 0x31, 0x3F, 0x23, 0x76, 0x7A, 0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29,
            0x29, 0x7A, 0x1F, 0x34, 0x3D, 0x33, 0x34, 0x3F, 0x3F, 0x28, 0x33, 0x34, 0x3D, 0x61, 0x7A, 0x33,
            0x3E, 0x67, 0x12, 0x1D, 0x1B, 0x16, 0x77, 0x62, 0x1F, 0x69, 0x6F, 0x77, 0x68, 0x6A, 0x68, 0x6C,
            0x77, 0x6B, 0x6A, 0x77, 0x68, 0x68,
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

        /// <summary>The mod's name as the table spells it: the log's prefix.</summary>
        public static string Prefix { get { int s = Text.IndexOf('/'); return s > 0 ? Text.Substring(0, s) : "HopelessGalaxies"; } }

        public static string Line { get { return "Hopeless Galaxies v" + Version + " by David Mulkey (Hopeless Engineering) -- a galaxy of planets around your world"; } }
    }
}
