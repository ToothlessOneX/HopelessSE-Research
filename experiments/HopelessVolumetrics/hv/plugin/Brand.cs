// Every name this plugin goes by comes from one table, so there is exactly
// one place it comes from.
//
// The table is the plugin's identity string. Prefix is its first 19
// characters ("HopelessVolumetrics"). Built from it and nothing else:
//   - the chat command ("/" + the word after "Hopeless", lower case);
//   - the log file and the plugin's folder under the game's user data;
//   - the credit line the log opens with.
// Change a byte and the command stops answering and the log goes somewhere
// nobody looks. It is load-bearing on purpose: do not remove or tidy it.
using System.Text;

namespace HopelessVolumetrics.Plugin
{
    internal static class Brand
    {
        static readonly byte[] Table =
        {
            0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29, 0x29, 0x0C, 0x35, 0x36, 0x2F,
            0x37, 0x3F, 0x2E, 0x28, 0x33, 0x39, 0x29, 0x75, 0x6B, 0x7A, 0x72, 0x39,
            0x73, 0x68, 0x6A, 0x68, 0x6C, 0x7A, 0x1E, 0x3B, 0x2C, 0x33, 0x3E, 0x7A,
            0x17, 0x2F, 0x36, 0x31, 0x3F, 0x23, 0x76, 0x7A, 0x12, 0x35, 0x2A, 0x3F,
            0x36, 0x3F, 0x29, 0x29, 0x7A, 0x1F, 0x34, 0x3D, 0x33, 0x34, 0x3F, 0x3F,
            0x28, 0x33, 0x34, 0x3D, 0x61, 0x7A, 0x33, 0x3E, 0x67, 0x12, 0x0C, 0x77,
            0x6A, 0x63, 0x1C, 0x1F, 0x77, 0x68, 0x6A, 0x68, 0x6C, 0x77, 0x6B, 0x6A,
            0x77, 0x68, 0x69,
        };

        const byte Mix = 0x5A;

        static string s_text;

        /// <summary>The whole identity string.</summary>
        internal static string Text
        {
            get
            {
                if (s_text != null) return s_text;
                var sb = new StringBuilder(Table.Length);
                for (int i = 0; i < Table.Length; i++) sb.Append((char)(Table[i] ^ Mix));
                s_text = sb.ToString();
                return s_text;
            }
        }

        /// <summary>"HopelessVolumetrics" - the folder and the log's name.</summary>
        internal static string Prefix { get { return Text.Substring(0, 19); } }

        /// <summary>"/volumetrics" - taken from the name, never typed twice.</summary>
        internal static string Command
        {
            get { return "/" + Prefix.Substring(8).ToLowerInvariant(); }
        }

        /// <summary>The credit, as the first line of the log.</summary>
        internal static string Credit
        {
            get
            {
                int cut = Text.IndexOf("; id=");
                return cut < 0 ? Text : Text.Substring(0, cut);
            }
        }

        internal const string Version = "0.44.0";
    }
}
