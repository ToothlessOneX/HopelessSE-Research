using System;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** WHAT CAN GROW HERE AT ALL. THE AXIS THE CAVE PALETTE WAS MISSING. ***
    ///
    /// Owner, 2026-10-10: *"the texturing needs to be more area aware. painting grass isnt
    /// realistic in a snowy area."*
    ///
    /// He is right and the source said so out loud. `CaveBiome` zones a cave by DAYLIGHT, which
    /// is the correct insight and is what real cave ecology obeys -- entrance, twilight, dark.
    /// But the PALETTE inside each zone was a fixed set of temperate names: `Grass`,
    /// `Woods_grass`, `Rocks_grass`. So a cave mouth on an ice cap grew grass, and the only
    /// reason it was not obvious is that nothing has looked at a polar cave yet.
    ///
    /// `CaveBiome`'s own header argues that latitude "does not mean anything underground", and
    /// for the ZONING that is true -- every point in a cave is at the hill's latitude, and
    /// daylight is what varies. It is NOT true of the palette. Latitude decides whether grass
    /// can exist at the mouth at all. Those are two different questions and the file answered
    /// the second with the first one's reasoning.
    ///
    /// *** THE CLASS IS READ FROM THE GROUND, NOT RE-DERIVED. ***
    ///
    /// Keen's planet rules pick a surface material from HEIGHT, LATITUDE and SLOPE -- EarthLike
    /// has 217 of them, with `Snow` at latitude 80..90 and the grasses between 5 and 80. The
    /// obvious move is to re-implement that table. `CavePaint`'s header already rejects exactly
    /// that, and rightly: it would be a second copy of somebody else's rules that drifts from
    /// theirs, and it would be WRONG for every planet that is not vanilla -- the owner's own
    /// ProceduralSystems generators, and a friend's hand-tuned planets that shipped and must not
    /// be disturbed.
    ///
    /// So the class comes from the material the game has ALREADY PAINTED on the ground overhead.
    /// That is observable fact rather than a model of a model, it is automatically right for any
    /// planet definition, and `SurfaceGrid` was already caching the surface RADIUS on a lattice
    /// of directions -- the material rides the same lattice for one voxel read per cell.
    ///
    /// The latitude fallback below exists only for when that read cannot answer. It is the
    /// measured EarthLike band, not an invention.
    ///
    /// *** EVERY NAME HERE WAS CHECKED AGAINST THE REGISTRATION. ***
    /// All 43 subtypes in `VoxelMaterials_planetary.sbc` are classified, and every name this
    /// file emits was confirmed present in that file. `Ice_02` is NOT: EarthLike's own polar
    /// rule references it and it is not in the planetary material list, which is precisely the
    /// kind of name that comes back as the 255 unknown sentinel at runtime. It is not used.
    /// </summary>
    public static class CaveClimate
    {
        public enum Zone
        {
            /// <summary>The read could not answer. Behave exactly as the mod did before.</summary>
            Unknown = 0,
            /// <summary>Grass, woods, soil. Vascular plants at the mouth.</summary>
            Temperate = 1,
            /// <summary>Snow and ice. Nothing photosynthesises at the lip; snow blows in.</summary>
            Frozen = 2,
            /// <summary>Sand, desert and dusty rock. Sparse, no turf.</summary>
            Arid = 3,
            /// <summary>Bare rock and regolith -- Stone, Mars, Moon, Triton, alien rocky.</summary>
            Bare = 4,
            /// <summary>Alien vegetation. Growth, but not Earth's green.</summary>
            Alien = 5,
        }

        /// <summary>
        /// Classify a surface material by its own subtype name. A material's name is its
        /// declaration of what it looks like, and these are the 43 that exist.
        ///
        /// "X bare" variants are the same ground with the environment items stripped, so they
        /// classify with their parent. `TritonBlend` is a blend of Triton's ice and stone and is
        /// read as frozen, which is what Triton is.
        /// </summary>
        public static Zone Classify(string material)
        {
            if (string.IsNullOrEmpty(material)) return Zone.Unknown;
            switch (material)
            {
                // ---- frozen ----
                case "Snow":
                case "Ice":
                case "IceEuropa2":
                case "TritonIce":
                case "TritonBlend":
                case "AlienSnow":
                case "AlienIce":
                case "AlienIce_03":
                    return Zone.Frozen;

                // ---- temperate: Earth's green and the soils under it ----
                case "Grass":
                case "Grass bare":
                case "Grass_02":
                case "Grass_old":
                case "Grass_old bare":
                case "Woods_grass":
                case "Woods_grass bare":
                case "Rocks_grass":
                case "Soil":
                    return Zone.Temperate;

                // ---- alien growth: green, but not THIS planet's green ----
                case "AlienGreenGrass":
                case "AlienGreenGrass bare":
                case "AlienOrangeGrass":
                case "AlienOrangeGrass bare":
                case "AlienYellowGrass":
                case "AlienYellowGrass bare":
                case "AlienRockGrass":
                case "AlienRockGrass bare":
                case "AlienSoil":
                    return Zone.Alien;

                // ---- arid ----
                case "Sand_02":
                case "AlienSand":
                case "PertamSand":
                case "DesertRocks":
                case "DustyRocks":
                case "DustyRocks2":
                case "DustyRocks3":
                case "CrackedSoil":
                case "MarsSoil":
                    return Zone.Arid;

                // ---- bare rock and regolith ----
                case "Stone":
                case "MarsRocks":
                case "MoonRocks":
                case "MoonSoil":
                case "TritonStone":
                case "AlienRockyTerrain":
                case "AlienRockyMountain":
                    return Zone.Bare;

                case "DebugMaterial":
                    return Zone.Unknown;
            }
            return Zone.Unknown;
        }

        /// <summary>
        /// The fallback, for when the ground cannot be read. The band is the MEASURED EarthLike
        /// rule set, not a guess: `Snow` and the ice layers are its latitude 80..90 rules, the
        /// grasses run 5..80, and `Grass`/`AlienGreenGrass` stop at 45.
        ///
        /// Latitude from the world Y axis, because that is the axis Keen's own rules use.
        /// Height matters too -- an alpine cave mouth is above the treeline whatever its
        /// latitude -- so a point well above the planet's mean radius reads as bare.
        /// </summary>
        public static Zone FromLatitude(ref Vector3 rel, float surfaceR, float meanR)
        {
            float r = rel.Length();
            if (r < 1f) return Zone.Unknown;
            float sinLat = Math.Abs(rel.Y) / r;
            if (sinLat > 1f) sinLat = 1f;
            double lat = Math.Asin(sinLat) * 180.0 / Math.PI;

            // Above the treeline: EarthLike puts Stone and the rocky mountain materials on the
            // high ground at every latitude it covers.
            if (meanR > 1f && surfaceR > meanR * 1.004f) return Zone.Bare;

            if (lat >= 80.0) return Zone.Frozen;
            if (lat >= 70.0) return Zone.Bare;        // tundra and rock, between ice and forest
            if (lat >= 5.0)  return Zone.Temperate;
            return Zone.Arid;                          // the equatorial desert band
        }

        // ================= THE PALETTES =================
        //
        // One per zone, for the three questions `CaveBiome` asks. Every name is in
        // `VoxelMaterials_planetary.sbc`.

        /// <summary>Full daylight, floor: what grows on the ground at the mouth.</summary>
        public static string EntranceFloor(Zone z)
        {
            switch (z)
            {
                case Zone.Frozen:    return "Snow";          // blown in over the lip
                case Zone.Arid:      return "Sand_02";       // sand ramps into a desert mouth
                case Zone.Bare:      return "Stone";
                case Zone.Alien:     return "AlienGreenGrass";
                case Zone.Temperate: return "Grass";
            }
            return "Grass";                                   // Unknown: as before
        }

        /// <summary>Full daylight, wall and lip: what hangs over the edge.</summary>
        public static string EntranceWall(Zone z)
        {
            switch (z)
            {
                case Zone.Frozen:    return "Ice";           // rime and icing on the lip
                case Zone.Arid:      return "DesertRocks";
                case Zone.Bare:      return "Stone";
                case Zone.Alien:     return "AlienRockGrass";
                case Zone.Temperate: return "Woods_grass";
            }
            return "Woods_grass";
        }

        /// <summary>
        /// Twilight: algae and moss on rock. THE ZONE THAT MOST NEEDS THIS.
        /// Moss needs light AND liquid water. In a frozen entrance it has neither, so the
        /// twilight band is bare rock there rather than a green fringe a hundred metres inside
        /// an ice cap.
        /// </summary>
        public static string Twilight(Zone z)
        {
            switch (z)
            {
                case Zone.Frozen:    return "Stone";
                case Zone.Arid:      return "Stone";
                case Zone.Bare:      return "Stone";
                case Zone.Alien:     return "AlienRockGrass";
                case Zone.Temperate: return "Rocks_grass";
            }
            return "Rocks_grass";
        }

        /// <summary>
        /// Dark zone, wet floor. No light anywhere here, so climate reaches it only through the
        /// state of the water: in permanently frozen ground the drip freezes, which is the
        /// spec's own "Ice caves: caves within glaciers or permanently frozen rock".
        /// </summary>
        public static string WetFloor(Zone z)
        {
            if (z == Zone.Frozen) return "Ice";
            return "Soil";
        }

        /// <summary>Dark zone, dry floor. Desiccated fill everywhere; sand where there is sand.</summary>
        public static string DryFloor(Zone z)
        {
            if (z == Zone.Arid) return "Sand_02";
            return "CrackedSoil";
        }

        /// <summary>
        /// *** EVERY SUBTYPE DECLARED IN `VoxelMaterials_planetary.sbc`, VERBATIM. ***
        ///
        /// Used for ONE job: building a byte -> zone table at load. The byte is what a voxel
        /// read returns, and the only safe way to get from a byte to a name is... not to.
        /// `MyDefinitionManager.GetVoxelMaterialDefinition` has a by-index overload, and whether
        /// the IL checker admits that particular member is a PREDICTION until it is read out of
        /// the registration. The by-NAME overload is proven -- `CavePaint.Resolve` is calling it
        /// in the shipped build right now -- so the table is built by resolving these names to
        /// their own indices and inverting that. No new API, no new risk.
        ///
        /// A material NOT in this list (a modded planet's own) resolves to nothing and stays
        /// `Unknown`, which falls through to the latitude rule rather than to grass.
        /// </summary>
        public static readonly string[] KnownMaterials = {
            "AlienGreenGrass", "AlienGreenGrass bare", "AlienIce", "AlienIce_03",
            "AlienOrangeGrass", "AlienOrangeGrass bare", "AlienRockGrass", "AlienRockGrass bare",
            "AlienRockyMountain", "AlienRockyTerrain", "AlienSand", "AlienSnow", "AlienSoil",
            "AlienYellowGrass", "AlienYellowGrass bare", "CrackedSoil", "DebugMaterial",
            "DesertRocks", "DustyRocks", "DustyRocks2", "DustyRocks3", "Grass", "Grass bare",
            "Grass_02", "Grass_old", "Grass_old bare", "Ice", "IceEuropa2", "MarsRocks",
            "MarsSoil", "MoonRocks", "MoonSoil", "PertamSand", "Rocks_grass", "Sand_02",
            "Snow", "Soil", "Stone", "TritonBlend", "TritonIce", "TritonStone",
            "Woods_grass", "Woods_grass bare",
        };

        static byte[] _zoneOfByte;

        /// <summary>
        /// Build the byte -> zone table. `resolve` is the caller's name -> index lookup, so this
        /// file needs no definition-manager reference of its own and the probe can drive it
        /// offline. Returns how many of the known names the game actually had.
        /// </summary>
        public static int BuildTable(Func<string, byte> resolve)
        {
            var t = new byte[256];
            int found = 0;
            if (resolve != null)
            {
                for (int i = 0; i < KnownMaterials.Length; i++)
                {
                    byte b;
                    try { b = resolve(KnownMaterials[i]); } catch { continue; }
                    if (b == 255) continue;                 // this game does not have it
                    t[b] = (byte)Classify(KnownMaterials[i]);
                    found++;
                }
            }
            _zoneOfByte = t;
            return found;
        }

        /// <summary>The zone of a voxel material index. `Unknown` until `BuildTable` has run.</summary>
        public static Zone ZoneOfByte(byte material)
        {
            var t = _zoneOfByte;
            if (t == null) return Zone.Unknown;
            return (Zone)t[material];
        }

        public static bool TableReady { get { return _zoneOfByte != null; } }

        /// <summary>
        /// *** WHERE THE PAINT ASKS "WHAT KIND OF AREA IS THIS". ***
        ///
        /// Set by `Caverns` to the current planet's `SurfaceGrid.ZoneAt` when that lattice is
        /// created, and replaced when the planet changes. A static hook rather than a parameter
        /// threaded through `VoxelCarve.Begin`, `FieldCarver.Begin` and `CaveSegments.Build`,
        /// for the same reason `CaveBiome.Conduits` is one: the alternative is five signature
        /// changes to carry one value that is constant for a whole planet.
        ///
        /// Null -- no planet, or an unloaded lattice -- is `Unknown`, which paints exactly as
        /// the mod did before.
        /// </summary>
        public static Func<Vector3, Zone> Ground;

        public static Zone At(ref Vector3 rel)
        {
            var g = Ground;
            if (g == null) return Zone.Unknown;
            try { return g(rel); } catch { return Zone.Unknown; }
        }

        public static string Name(Zone z)
        {
            switch (z)
            {
                case Zone.Temperate: return "temperate";
                case Zone.Frozen:    return "frozen";
                case Zone.Arid:      return "arid";
                case Zone.Bare:      return "bare";
                case Zone.Alien:     return "alien";
            }
            return "unknown";
        }
    }
}
