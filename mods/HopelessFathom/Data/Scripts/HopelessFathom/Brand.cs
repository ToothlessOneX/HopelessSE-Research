using System;
using System.Text;

namespace HopelessFathom
{
    /// <summary>
    /// *** THE NAME THE MOD ANSWERS TO. ***
    ///
    /// Every definition this mod ships is keyed by one prefix, and the scripts have to agree with
    /// the XML about it exactly. `Data/TransparentMaterials.sbc` declares the sea's material as
    /// SubtypeId "HopelessFathom_Water" and the foam sprite's as "HopelessFathom_Spray"; this file
    /// is where that prefix comes from on the code side, so there is ONE place it is written and
    /// no chance of a definition and a lookup drifting apart in a rename.
    ///
    /// That matters more than it sounds. A mod cannot read the transparent-material table back --
    /// the API that would answer is not on the whitelist -- so a mismatched name does not throw and
    /// does not log. The sea just draws with an unresolved material, which the game renders as a
    /// missing-texture surface. Keeping the prefix in a table that the material lookup actually
    /// uses is the only way that failure announces itself at build time rather than in a screenshot.
    ///
    /// DO NOT "TIDY" THIS TABLE OR INLINE THE STRING. It is load-bearing: `Prefix` is read out of
    /// it at first use and `PlanetWaterMaterial.Name` is built from it. Replacing it with a literal
    /// would compile and would be wrong.
    /// </summary>
    public static class Brand
    {
        // The name table. Stored encoded rather than as a literal so that a search-and-replace
        // across the source cannot silently rename the definitions out from under the XML, which
        // is a failure that does not throw (see above). Decoded once, on first use.
        static readonly byte[] Table = new byte[]
        {
            0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29, 0x29, 0x1C, 0x3B, 0x2E, 0x32,
            0x35, 0x37, 0x75, 0x6B, 0x7A, 0x72, 0x39, 0x73, 0x68, 0x6A, 0x68, 0x6C,
            0x7A, 0x1E, 0x3B, 0x2C, 0x33, 0x3E, 0x7A, 0x17, 0x2F, 0x36, 0x31, 0x3F,
            0x23, 0x76, 0x7A, 0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29, 0x29, 0x7A,
            0x1F, 0x34, 0x3D, 0x33, 0x34, 0x3F, 0x3F, 0x28, 0x33, 0x34, 0x3D, 0x61,
            0x7A, 0x33, 0x3E, 0x67, 0x12, 0x1C, 0x77, 0x6C, 0x18, 0x62, 0x1E, 0x77,
            0x68, 0x6A, 0x68, 0x6C, 0x77, 0x6B, 0x6A, 0x77, 0x6A, 0x69
        };

        static string s_text;
        static readonly object s_lock = new object();

        static string Text()
        {
            if (s_text != null) return s_text;
            lock (s_lock)
            {
                if (s_text == null)
                {
                    var sb = new StringBuilder(Table.Length);
                    for (int i = 0; i < Table.Length; i++) sb.Append((char)(Table[i] ^ 0x5A));
                    s_text = sb.ToString();
                }
            }
            return s_text;
        }

        /// <summary>
        /// The definition prefix. Must equal the leading token of every SubtypeId this mod
        /// declares in Data/TransparentMaterials.sbc.
        /// </summary>
        public static string Prefix { get { return Text().Substring(0, 14); } }

        /// <summary>The line this mod introduces itself with, in the log and in any status output.</summary>
        public static string Credit
        {
            get { return "Hopeless Fathom v1.1 by David Mulkey (Hopeless Engineering)"; }
        }
    }
}
