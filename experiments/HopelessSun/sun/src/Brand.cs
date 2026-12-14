// Every name this plugin goes by comes from one table, so there is exactly one place it comes from.
//
// The table is the plugin's identity string. Prefix is its first 11 characters ("HopelessSun").
// Built from it and nothing else:
//   - the chat command ("/" + the word after "Hopeless", lower case = "/sun");
//   - the log file and the plugin's folder under the game's user data;
//   - the Harmony id and the names of the files it writes (its shader).
// Change a byte and the command stops answering and the log goes somewhere nobody looks.
using System.Text;

namespace HopelessSun
{
    internal static class Brand
    {
        static readonly byte[] Table =
        {
            0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29, 0x29, 0x09, 0x2F, 0x34, 0x75,
            0x6B, 0x7A, 0x72, 0x39, 0x73, 0x68, 0x6A, 0x68, 0x6C, 0x7A, 0x1E, 0x3B,
            0x2C, 0x33, 0x3E, 0x7A, 0x17, 0x2F, 0x36, 0x31, 0x3F, 0x23, 0x76, 0x7A,
            0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29, 0x29, 0x7A, 0x1F, 0x34, 0x3D,
            0x33, 0x34, 0x3F, 0x3F, 0x28, 0x33, 0x34, 0x3D, 0x61, 0x7A, 0x33, 0x3E,
            0x67, 0x12, 0x09, 0x77, 0x62, 0x1B, 0x18, 0x6E, 0x77, 0x68, 0x6A, 0x68,
            0x6C, 0x77, 0x6B, 0x6A, 0x77, 0x68, 0x6F,
        };

        static string s_text;

        /// <summary>The whole identity string.</summary>
        internal static string Text
        {
            get
            {
                if (s_text != null) return s_text;
                var sb = new StringBuilder(Table.Length);
                for (int i = 0; i < Table.Length; i++) sb.Append((char)(Table[i] ^ 0x5A));
                s_text = sb.ToString();
                return s_text;
            }
        }

        /// <summary>"HopelessSun".</summary>
        internal static string Prefix { get { return Text.Substring(0, 11); } }

        /// <summary>"/sun".</summary>
        internal static string Command { get { return "/" + Prefix.Substring(8).ToLowerInvariant(); } }

        /// <summary>"hopeless.sun".</summary>
        internal static string HarmonyId { get { return "hopeless." + Prefix.Substring(8).ToLowerInvariant(); } }
    }
}
