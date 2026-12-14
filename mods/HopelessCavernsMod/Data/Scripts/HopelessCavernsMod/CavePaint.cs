using System;
using Sandbox.Definitions;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** PAINTING THE ROCK WE CUT, WHICH IS WHAT STOPS IT LOOKING SUBTRACTED. ***
    ///
    /// RequestVoxelOperationElipsoid's third argument is a MATERIAL BYTE and OperationType has a
    /// Paint member, so the same call that carves a passage can repaint its surface. I had been
    /// passing 0 and ignoring both.
    ///
    /// *** THE GRASS CEILING. *** Caverns' own WallPaint header names this as "the single most
    /// obvious tell that a cave was subtracted rather than built": near the surface, Keen has
    /// already painted those voxels grass, soil or snow because it believed they were the
    /// ground. Cut a chamber under a hillside and the roof is GRASS. This mod subtracts, so it
    /// gets the bug in full, and it has to fix it the same way.
    ///
    /// The rule is Revale's, out of ColossusScale's ShellField.PaintWorld, which Caverns ported
    /// rather than reinvent so the two would not disagree about what a cliff is:
    ///   * a face with more rock skyward than groundward is a SOFFIT and paints stone;
    ///   * a face steeper than 28 degrees paints rock;
    ///   * only within about 22 m of the surface, because below that Keen already paints stone.
    /// Those thresholds are his and are kept.
    ///
    /// *** AND HERE THE MOD IS GENUINELY CHEAPER THAN THE PLUGIN. ***
    /// WallPaint has to DISCOVER which way a wall faces: two Density probes along the radial for
    /// the soffit test, four more tangential ones for the slope -- on the most expensive field
    /// in the plugin, which is why it is gated to lod 0-1, wall voxels only, shallow only. This
    /// mod never has to ask. Every ellipsoid it carves already carries its own outward normal,
    /// so "is this a ceiling" is a dot product with the local up. Exact, and free.
    ///
    /// *** STRATA AS MATERIAL, NOT ONLY AS SHAPE. ***
    /// Bedding in the plugin is a wall displacement -- hard beds stand proud, soft beds recede.
    /// A banded CHANGE OF ROCK is the other half of what makes a canyon wall read as layered,
    /// and it costs one Paint op rather than any geometry at all. The band is driven by the same
    /// strata noise over the radius that CaveWall.Detail uses, so the colour bands and the
    /// ledges are the same beds rather than two unrelated patterns.
    /// </summary>
    public static class CavePaint
    {
        /// <summary>Keen paints its layer stack down to about here. WallPaint.KeenLayerMetres.</summary>
        public const float KeenLayerMetres = 22f;

        /// <summary>What a soffit or steep face paints as. The plugin's WallMaterial default.</summary>
        public static string StoneName = "Stone";
        /// <summary>
        /// The bedding palette, alternating by radius band. These are real subtypes read out of
        /// Content/Data/VoxelMaterials_planetary.sbc, not invented: a name the game does not know
        /// resolves to 255 and is reported, never silently painted.
        /// </summary>
        public static string[] BandNames = { "Stone", "DustyRocks", "DustyRocks2", "DustyRocks3" };
        public static bool Enabled = true;
        /// <summary>Set from CaveParams so the vine material travels with the rest of the look.</summary>
        public static string VineName = "Rocks_grass";
        static string VineNameOf() { return VineName; }
        /// <summary>The growth material, or 255 if this game does not know the name.</summary>
        public static byte Vine { get { Ensure(); return _vine; } }
        /// <summary>Plain rock, for dripstone and breakdown.</summary>
        public static byte Stone { get { Ensure(); return _stone; } }

        static byte   _vine = 254;
        static byte   _stone = 254;              // 254 = not resolved yet, 255 = unknown to the game
        static byte[] _bands;
        public static string LastReport = "";

        /// <summary>
        /// Resolve a name to its material byte once, and SAY SO when the game does not know it --
        /// the plugin's Index pattern, because a typo in a material name is exactly the failure
        /// that otherwise paints nothing and looks like the feature is broken.
        /// </summary>
        static byte Resolve(string name)
        {
            try
            {
                var def = MyDefinitionManager.Static.GetVoxelMaterialDefinition(name ?? "");
                if (def == null) { LastReport += "unknown material '" + name + "'; "; return 255; }
                return def.Index;
            }
            catch (Exception e) { LastReport += "lookup failed for '" + name + "': " + e.Message + "; "; return 255; }
        }

        public static void Ensure()
        {
            if (_stone != 254) return;
            LastReport = "";
            _stone = Resolve(StoneName);
            _vine  = Resolve(VineNameOf());
            _bands = new byte[BandNames.Length];
            for (int i = 0; i < BandNames.Length; i++) _bands[i] = Resolve(BandNames[i]);
            if (LastReport.Length == 0) LastReport = "all materials resolved";
        }

        /// <summary>
        /// The material this face should be painted, or 255 for "leave it alone".
        ///
        /// `normal` is the outward wall normal, `rel` the planet-relative point, `surfaceR` the
        /// local surface radius so depth is real rather than assumed from an average radius.
        /// </summary>
        public static byte For(CaveParams c, int seed, ref Vector3 rel, ref Vector3 normal,
                               float surfaceR)
        {
            if (!Enabled) return 255;
            Ensure();

            float r = rel.Length();
            if (r < 1f) return 255;
            Vector3 up = rel / r;
            float depth = surfaceR - r;

            // --- the grass ceiling, and it only matters near the surface ---
            if (depth >= 0f && depth <= KeenLayerMetres)
            {
                // A face whose outward normal points UP is the roof of the passage: the soffit.
                // The plugin needs six density probes to learn this; the carve already knows it.
                float dot = Vector3.Dot(normal, up);
                if (dot > 0.05f) return _stone;                 // ceiling -> stone, never grass
                // Steeper than 28 degrees from vertical-ish: still rock, not turf.
                double ang = Math.Acos(MathHelper.Clamp(Math.Abs(dot), 0f, 1f)) * 180.0 / Math.PI;
                if (ang > (90.0 - 28.0)) return _stone;
            }

            // --- bedding bands: the same strata noise that shapes the ledges ---
            if (c.Strata > 0f && _bands != null && _bands.Length > 0)
            {
                float sN = CaveNoise.Noise3(CaveWall.StrataSeed(seed), r / c.StrataPeriod, 0.37f, 0.11f);
                int idx = (int)((sN * 0.5f + 0.5f) * _bands.Length);
                if (idx < 0) idx = 0; else if (idx >= _bands.Length) idx = _bands.Length - 1;
                return _bands[idx];
            }

            return 255;
        }
    }
}
