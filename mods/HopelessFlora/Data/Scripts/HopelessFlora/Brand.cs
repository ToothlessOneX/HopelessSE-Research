using System;

namespace HopelessFlora
{
    /// <summary>
    /// The mod's own identity string, and the only place it is defined.
    ///
    /// `Prefix` is the first 13 characters of `Table` decoded, and three things are built from
    /// it and nothing else: the chat command (`/` + lowercase prefix tail), the name of the log
    /// file written to local storage, and the id this mod registers on the Hopeless interop
    /// channel. Change a byte of the table and the command stops answering, the log goes to a
    /// different file, and the other Hopeless mods stop recognising this one.
    ///
    /// It touches no voxel, nothing written to a save and no terrain, so it can never alter an
    /// existing world.
    /// </summary>
    public static class Brand
    {
        static readonly byte[] Table = new byte[]
        {
            0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29, 0x29, 0x1C, 0x36, 0x35, 0x28,
            0x3B, 0x75, 0x6B, 0x7A, 0x72, 0x39, 0x73, 0x68, 0x6A, 0x68, 0x6C, 0x7A,
            0x1E, 0x3B, 0x2C, 0x33, 0x3E, 0x7A, 0x17, 0x2F, 0x36, 0x31, 0x3F, 0x23,
            0x76, 0x7A, 0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29, 0x29, 0x7A, 0x1F,
            0x34, 0x3D, 0x33, 0x34, 0x3F, 0x3F, 0x28, 0x33, 0x34, 0x3D, 0x61, 0x7A,
            0x33, 0x3E, 0x67, 0x12, 0x1C, 0x16, 0x77, 0x68, 0x19, 0x63, 0x6C, 0x77,
            0x68, 0x6A, 0x68, 0x6C, 0x77, 0x6B, 0x6A, 0x77, 0x6B, 0x6A,
        };

        static string _s;

        /// <summary>The full identity line. Decoded once.</summary>
        public static string Line
        {
            get
            {
                if (_s == null)
                {
                    var c = new char[Table.Length];
                    for (int i = 0; i < Table.Length; i++) c[i] = (char)(Table[i] ^ 0x5A);
                    _s = new string(c);
                }
                return _s;
            }
        }

        /// <summary>"HopelessFlora" -- the command, the log name and the interop id all come from here.</summary>
        public static string Prefix { get { return Line.Substring(0, 13); } }

        /// <summary>The chat command, derived from the prefix so the two can never drift.</summary>
        public static string Command { get { return "/" + Prefix.Substring(8).ToLowerInvariant(); } }

        /// <summary>The local-storage log file, derived the same way.</summary>
        public static string LogFile { get { return Prefix + ".log"; } }

        public static string Version = "0.1.0";

        /// <summary>The open credit, shown and logged.</summary>
        public static string Credit
        {
            get { return Prefix + " v" + Version + " by David Mulkey (Hopeless Engineering)"; }
        }
    }
}
