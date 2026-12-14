using System;
using Sandbox.Definitions;
using VRageMath;

namespace HopelessCavernsMod
{
    /// <summary>
    /// *** OUR PAINTING SYSTEM. NOT KEEN'S RULE TABLE. ***
    ///
    /// Owner, 2026-10-08: "keens system sucks. I intend to replace their system with a more
    /// detailed approach to painting. We will need to anyway for vines and other flora within
    /// caves to paint right."
    ///
    /// Keen's planet rules select material layers by HEIGHT, LATITUDE and SLOPE. All three are
    /// surface concepts and none of them means anything underground: every point in a cave is at
    /// the same latitude as the hill above it, "height" is the hill's, and slope describes a
    /// terrain facet rather than a passage wall. Their layers also stack DOWNWARD from the
    /// heightmap -- right for ground, wrong for a face you are standing next to -- and their
    /// EnvironmentItems are placed off the surface, so they would never reach a cave at all.
    ///
    /// *** AND THEY HAVE NO CONCEPT OF LIGHT, WHICH IS WHAT CAVE LIFE ACTUALLY OBEYS. ***
    ///
    /// Real cave ecology is zoned by daylight, not by altitude:
    ///   ENTRANCE  full daylight. Vascular plants -- grasses, ferns, vines over the lip.
    ///   TWILIGHT  enough light for algae and mosses, not for plants. Pale, sparse, patchy.
    ///   DARK      no photosynthesis AT ALL. Nothing grows for light. What lives there lives on
    ///             what washes or falls in, so it follows WATER and organic input, not sunlight.
    /// A system that paints by slope cannot express any of that, which is why moss would end up
    /// a kilometre underground and the entrance would look like the dark zone.
    ///
    /// So the axes here are the ones a cave has:
    ///   LIGHT       daylight reaching this point
    ///   MOISTURE    distance to the water table -- dripping walls, wet floors, dry upper levels
    ///   ORIENTATION floor / wall / soffit, which the carver knows EXACTLY from each shape's
    ///               own normal rather than having to infer a slope
    ///   SUBSTRATE   the bedding band the point sits in
    ///
    /// *** AND THE BOUNDARIES ARE DITHERED, NOT SNAPPED. ***
    /// Keen's rules cut at a threshold, so two materials meet along a hard line. The governing
    /// spec calls that out directly -- "hard edges between biomes are a failure". Near a zone
    /// boundary this picks between the two neighbouring palettes with a stable per-point hash,
    /// so the change is GRAINY: the two interleave over a few metres the way real growth thins
    /// out. Stable, because a region re-carved at a finer LOD must repaint identically.
    /// </summary>
    public static class CaveBiome
    {
        const int SDither = 0x6bf1a73d;

        // ---- the palette, by zone. Names are real subtypes from VoxelMaterials_planetary.sbc.
        public static string RockName       = "Stone";
        public static string WetFloorName   = "Soil";          // dark zone, wet: silt and mud
        public static string DryFloorName   = "CrackedSoil";   // dark zone, dry: desiccated fill
        public static string TwilightName   = "Rocks_grass";   // algae and moss on rock
        public static string EntranceName   = "Grass";         // full daylight growth
        public static string EntranceWallName = "Woods_grass"; // the lip and the walls under it

        public static bool Enabled = true;

        /// <summary>
        /// *** THE CONDUIT NETWORK, WHICH REPLACES `MouthCountry` AS THE SOURCE OF LIGHT. ***
        ///
        /// `LightNear` below asks `CaveWall.MouthCountry(...)` whether "the crust is open above" --
        /// a 2.2 km noise patch thresholded through a quantile table. It is a stand-in for an
        /// entrance and it knows nothing about where entrances are, how far away they are, or
        /// which way they lie. So every light-driven decision in this file, and every flora
        /// window in `CaveFlora`, was keyed to noise.
        ///
        /// The network knows all three. It is a tree rooted at real sinks, so each segment
        /// carries its own path distance from daylight, the light lost at the bends on the way,
        /// and the direction back out. `Conduit.LuxAt` turns the first two into real illuminance
        /// through a law solved against a measured anchor, and the third IS the `toExit` that
        /// `CaveFlora.Pick` has taken as an argument since it was written and never once been
        /// given.
        ///
        /// Null until a planet's geology is built, and when it is null everything falls back to
        /// the old path -- the standing rule that a new route sits beside the working one.
        /// </summary>
        public static ConduitIndex Conduits;

        /// <summary>
        /// Real illuminance at a point, lux. Falls back to the old depth-and-mouth proxy, scaled
        /// to a plausible lux range, when there is no network.
        /// </summary>
        public static float LuxFor(CaveParams c, int seed, ref Vector3 rel, float surfaceR,
                                  Func<Vector3, float> surfaceAt)
        {
            if (Conduits != null)
            {
                Conduit.Seg seg; float d, t;
                if (Conduits.NearestSeg(rel, out seg, out d, out t))
                {
                    // Outside the passage the light has to get through rock: nothing does.
                    if (d > 1.5f) return 0f;

                    // *** INTERPOLATE ALONG THE SEGMENT. ***
                    // This used `seg.PathFromEntranceM` for every point on the segment, which is
                    // the path at its A end. The mouth is ONE segment from above ground to ~80 m
                    // down, so its whole length read a path of zero and the foot of an entrance
                    // shaft was as bright as its lip -- all 1,068 measured fern sites sat at
                    // exactly EntranceLux. Light falls off along a passage; now it does.
                    float path = seg.PathFromEntranceM
                               + (seg.PathAtBM - seg.PathFromEntranceM) * t;
                    if (path < 0f) path = 0f;
                    return Conduit.LuxAt(path, 0.5f * (seg.RadA + seg.RadB), seg.Atten);
                }
                return 0f;
            }
            // *** THE SAME MODEL THE PAINT USES. ***
            // This was `LightNear(...) * EntranceLux` -- a LINEAR 0..1 scaled into lux, which is
            // not lux: it has no inverse-square term and no passage radius, so it disagreed with
            // the conduit branch directly above it by up to 6.7x. One function now.
            return Lux(c, seed, ref rel, surfaceR, surfaceAt, 0f);
        }

        /// <summary>
        /// The direction back toward daylight along the conduit, for the deep-zone algae that the
        /// survey says grow ONLY on surfaces facing the way out. Zero where unknown.
        /// </summary>
        public static bool TryExitDir(ref Vector3 rel, out Vector3 toExit)
        {
            toExit = Vector3.Zero;
            if (Conduits == null) return false;
            Conduit.Seg seg; float d;
            if (!Conduits.NearestSeg(rel, out seg, out d)) return false;
            if (seg.ToExit == Vector3.Zero) return false;
            toExit = seg.ToExit;
            return true;
        }
        public static string LastReport = "";

        static byte _rock = 254, _wetF, _dryF, _twi, _ent, _entW;

        static byte Resolve(string name)
        {
            try
            {
                var def = MyDefinitionManager.Static.GetVoxelMaterialDefinition(name ?? "");
                if (def == null) { LastReport += "unknown '" + name + "'; "; return 255; }
                return def.Index;
            }
            catch (Exception e) { LastReport += "lookup failed '" + name + "': " + e.Message + "; "; return 255; }
        }

        public static void Ensure()
        {
            if (_rock != 254) return;
            LastReport = "";
            _rock = Resolve(RockName);   _wetF = Resolve(WetFloorName);
            _dryF = Resolve(DryFloorName); _twi = Resolve(TwilightName);
            _ent  = Resolve(EntranceName); _entW = Resolve(EntranceWallName);

            // ---- AND A PALETTE PER CLIMATE ZONE ----
            // Owner, 2026-10-10: "painting grass isnt realistic in a snowy area."
            // The light zoning above is right and stays; what changes is WHAT each zone is made
            // of. `CaveClimate` holds the per-zone names, all checked against
            // VoxelMaterials_planetary.sbc, and the same `Resolve` reports any that this game
            // does not have instead of silently returning the 255 sentinel.
            int zn = (int)CaveClimate.Zone.Alien + 1;
            _pEnt = new byte[zn]; _pEntW = new byte[zn]; _pTwi = new byte[zn];
            _pWet = new byte[zn]; _pDry = new byte[zn];
            for (int i = 0; i < zn; i++)
            {
                var z = (CaveClimate.Zone)i;
                _pEnt[i]  = Resolve(CaveClimate.EntranceFloor(z));
                _pEntW[i] = Resolve(CaveClimate.EntranceWall(z));
                _pTwi[i]  = Resolve(CaveClimate.Twilight(z));
                _pWet[i]  = Resolve(CaveClimate.WetFloor(z));
                _pDry[i]  = Resolve(CaveClimate.DryFloor(z));
            }
            // The byte -> zone table, built from the by-NAME lookup only. See `CaveClimate`.
            int known = CaveClimate.BuildTable(Resolve);
            LastReport += "climate: " + known + "/" + CaveClimate.KnownMaterials.Length + " ground materials known; ";

            if (LastReport.Length == 0) LastReport = "palette resolved";
        }

        // Per-zone palettes, indexed by (int)CaveClimate.Zone.
        static byte[] _pEnt, _pEntW, _pTwi, _pWet, _pDry;

        static byte Pick(byte[] table, int zone, byte fallback)
        {
            if (table == null || zone < 0 || zone >= table.Length) return fallback;
            byte b = table[zone];
            return b == 255 ? fallback : b;
        }

        /// <summary>
        /// Daylight at a point, 0..1.
        ///
        /// APPROXIMATE, AND THE APPROXIMATION IS NAMED. Light in a real cave falls off along the
        /// PASSAGE from an entrance, not with depth -- twenty metres down a straight shaft is
        /// bright and twenty metres round two bends is black. Path distance needs the conduit
        /// network, which is the next piece of work (RiverFlow is in the build but not yet
        /// wired), so for now this uses depth below the surface AND whether the crust above is
        /// sealed: outside mouth country there is no opening overhead, so no light however
        /// shallow you are. That second term is what stops moss appearing in a sealed pocket
        /// five metres down with no way in.
        /// </summary>
        /// <summary>
        /// Daylight at a point, 0..1.
        ///
        /// *** DEPTH STRAIGHT UP IS THE WRONG MEASURE, AND IT COST THE WHOLE ENTRANCE ZONE. ***
        ///
        /// The first version used `surfaceR - |rel|`: how much rock is directly overhead. The
        /// flora test then found no lit cave ANYWHERE. The reason is structural -- BranchTop
        /// puts the shallowest passage about 66 m down while daylight reaches 45 m, so measured
        /// that way the two never overlap and there is no entrance zone on the planet.
        ///
        /// But real cave entrances are not under flat ground with a thin roof. They are in
        /// CLIFF FACES, VALLEY WALLS and gorge sides, where a passage sixty metres below the
        /// hilltop is a couple of metres behind daylight. Measuring the rock straight up asks
        /// about the hill; the cave opens sideways.
        ///
        /// So this takes the NEAREST surface, not the one overhead: the point's own depth and
        /// its depth against the surface a short way off in several directions, whichever is
        /// least. On flat ground every sample agrees and nothing changes. On a cliff the
        /// sideways samples are far lower and the point is correctly lit.
        ///
        /// Cheap, because SurfaceGrid caches on a 64 m lattice: the offsets mostly land in
        /// cells a neighbouring query already filled.
        ///
        /// It is still an approximation of the right thing, which is distance along the PASSAGE
        /// from an opening -- twenty metres down a straight shaft is bright, twenty metres round
        /// two bends is black. That needs the conduit network.
        /// </summary>
        /// <summary>
        /// *** ONE LIGHT MODEL, IN LUX. THE PAINT AND THE FLORA NOW ASK THE SAME QUESTION. ***
        ///
        /// There were two, and they disagreed by up to 6.7x.
        ///
        ///   `LightNear` -- what the PAINT used -- returned 0..1 and was **LINEAR IN PATH**:
        ///   `1 - path / VineDaylightM`, with `VineDaylightM` 45 m. Its thresholds put the
        ///   entrance zone at 24.8 m and twilight at 41.4 m and called everything past 41.4 m
        ///   dark. It has NO PASSAGE-RADIUS TERM, so a 27 m trunk and a 4 m crawl got the same
        ///   lit band.
        ///
        ///   `Conduit.LuxAt` -- what the FLORA path used -- is real lux: inverse-square solid
        ///   angle times absorption, `EntranceLux * (r/(r+path))^2 * exp(-path/(3.7 r))`.
        ///
        /// MEASURED by inverting the second against the published vegetation ladder:
        ///
        ///       light level            4 m crawl   10.4 m branch   27 m trunk
        ///       flowering plants 24      28 m          72 m          188 m
        ///       moss             10      35 m          91 m          236 m
        ///       liverworts        5      41 m         106 m          276 m
        ///
        /// The paint's single 41 m cutoff is almost exactly right for a crawlway and wrong by
        /// 6.7x for a trunk. And an 8-patch census of the isosurface says the lit band really
        /// reaches p90 120 m and max 256 m, so the painter was blind to most of the lit surface
        /// it was supposed to be painting.
        ///
        /// So light is lux everywhere now, and the radius is in it.
        ///
        /// WHAT THIS DELIBERATELY DOES NOT CHANGE: the PATH is still the straight-up depth, and
        /// openness is still `MouthCountry`. A real path -- the lateral search in `LightNear`, or
        /// a ray-march to the sky -- is 24 surface lookups or 30 field samples per point, which
        /// is per-BLOCK work, not per-voxel work. That is a separate change and bundling it here
        /// would make this one unmeasurable.
        /// </summary>
        public static float Lux(CaveParams c, int seed, ref Vector3 rel, float surfaceR,
                                Func<Vector3, float> surfaceAt, float passageRadiusM)
        {
            float r = rel.Length();
            if (r < 1f) return 0f;
            float path = PathToDaylightM(c, seed, ref rel, surfaceR, surfaceAt);
            if (path < 0f) path = 0f;
            float open = MathHelper.Clamp(CaveWall.MouthCountry(c, seed, ref rel), 0f, 1f);
            if (open <= 0f) return 0f;
            float rad = passageRadiusM > 0.05f ? passageRadiusM : PassageRadiusAt(c, seed, ref rel);
            return Conduit.LuxAt(path, rad, open);
        }

        /// <summary>
        /// The geometric half of the old `LightNear`: how far daylight has to travel to get here,
        /// in METRES, with no normalisation and no cap. `surfaceAt` null is the straight-up case.
        /// </summary>
        public static float PathToDaylightM(CaveParams c, int seed, ref Vector3 rel, float surfaceR,
                                            Func<Vector3, float> surfaceAt)
        {
            float r = rel.Length();
            if (r < 1f) return 0f;
            float depth = surfaceR - r;
            if (depth < 0f) return 0f;                    // above ground
            float best = depth;
            if (surfaceAt != null)
            {
                Vector3 up = rel / r;
                Vector3 t1 = Vector3.Normalize(Vector3.CalculatePerpendicularVector(up));
                Vector3 t2 = Vector3.Cross(up, t1);
                for (int ri = 0; ri < 4; ri++)
                {
                    float lat = FaceSearchM * (0.12f + 0.29f * ri);
                    for (int i = 0; i < 6; i++)
                    {
                        float a2 = i * 1.0471975f;
                        Vector3 off = rel + (t1 * (float)Math.Cos(a2) + t2 * (float)Math.Sin(a2)) * lat;
                        float sr;
                        try { sr = surfaceAt(off); } catch { continue; }
                        if (sr <= 0f) continue;
                        float over = sr - r;
                        if (over < 0f) over = 0f;
                        float cost = over + lat;
                        if (cost < best) best = cost;
                    }
                }
            }
            return best < 0f ? 0f : best;
        }

        /// <summary>
        /// *** THE REFERENCE RADIUS, SO THE LOCAL PASSAGE WIDTH CAN BE ASKED FOR. ***
        /// Set by each carver as it binds to a planet. `Branchwork` needs it and this file is
        /// not handed it; zero means "no lookup available", and `Lux` then uses `FallbackRadiusM`
        /// rather than silently pretending every passage is the same size, which is the bug.
        /// </summary>
        public static float ReferenceRadiusM;

        /// <summary>Used only when the local radius cannot be looked up. A branch, not a trunk:
        /// erring small makes the lit band SHORTER, which is the conservative direction.</summary>
        public static float FallbackRadiusM = 6f;

        public static float PassageRadiusAt(CaveParams c, int seed, ref Vector3 rel)
        {
            float R = ReferenceRadiusM;
            if (R <= 1f) return FallbackRadiusM;
            float t, radM;
            if (!Branchwork.Nearest(c, ref rel, seed, R, 0, out t, out radM)) return FallbackRadiusM;
            return radM > 0.05f ? radM : FallbackRadiusM;
        }

        // ================= THE BANDS, FROM THE PUBLISHED LADDER =================
        //
        // BCRA's entrance-life page and the bryophyte-ecology chapter, against ~50,000 lux sun:
        //   flowering plants down to  24 lux        ferns  18-10        Fissidens  80-90
        //   mosses commonest at       10 lux        liverworts 10-5     algae only below that
        // and a Hungarian cave moss recorded surviving at 232 lux.
        //
        // Mapped onto this file's three zones. These replace 0.45 and 0.08, which were a
        // normalised fraction of a linear model and meant nothing physical.
        /// <summary>Vascular growth -- grasses, ferns, vines over the lip.</summary>
        public static float EntranceLuxMin = 24f;
        /// <summary>Algae and mosses. Below this only cyanobacteria, then nothing.</summary>
        public static float TwilightLuxMin = 5f;

        /// <summary>
        /// Dither a lux threshold MULTIPLICATIVELY. The old dither added +/-0.25 to a 0..1 value;
        /// lux spans decades, so the same job is an octave either side -- which is also what the
        /// research shows, Fissidens tolerating 80-90 lux and "sometimes" going deeper while
        /// another moss was recorded at 232.
        /// </summary>
        static float DitherLux(float threshold, float d01)
        {
            return threshold * (float)Math.Pow(2.0, (d01 - 0.5) * 1.2);   // x0.66 .. x1.52
        }

        /// <summary>
        /// Kept for any caller that wants a 0..1, and DERIVED FROM THE LUX so there is still only
        /// one model. Log-scaled across the band that matters: 0 at the algae floor, 1 at full
        /// entrance light. Nothing outside this file uses it today.
        /// </summary>
        public static float Light(CaveParams c, int seed, ref Vector3 rel, float surfaceR)
        {
            float lux = Lux(c, seed, ref rel, surfaceR, null, 0f);
            if (lux <= TwilightLuxMin) return 0f;
            float hi = Conduit.EntranceLux;
            if (hi <= TwilightLuxMin) return 1f;
            double t = Math.Log(lux / TwilightLuxMin) / Math.Log(hi / TwilightLuxMin);
            return MathHelper.Clamp((float)t, 0f, 1f);
        }

        /// <summary>Metres sideways to look for a lower surface -- a cliff within this reach.</summary>
        public static float FaceSearchM = 70f;

        public static float LightNear(CaveParams c, int seed, ref Vector3 rel, float surfaceR,
                                      Func<Vector3, float> surfaceAt)
        {
            float r = rel.Length();
            if (r < 1f) return 0f;
            float depth = surfaceR - r;
            if (depth < 0f) return 1f;

            // The straight-up case costs only its depth: nothing to walk.
            float best = depth;

            if (surfaceAt != null)
            {
                // *** GOING SIDEWAYS COSTS THE DISTANCE, AND THE FIRST VERSION FORGOT THAT. ***
                //
                // Sampling at one fixed 70 m radius made everything fully lit: on any slope,
                // ground 70 m away is far lower, depth collapsed to zero and every cave read as
                // daylight. But an opening 70 m away is 70 m of passage -- that is darkness, not
                // daylight. The cost of a way out is the rock above it PLUS the travel to it.
                //
                // Several radii, because the distance is the answer, not a fixed search range:
                // a passage two metres behind a cliff and one seventy metres back both have a
                // lower surface nearby, and only the near one is lit.
                Vector3 up = rel / r;
                Vector3 t1 = Vector3.Normalize(Vector3.CalculatePerpendicularVector(up));
                Vector3 t2 = Vector3.Cross(up, t1);
                for (int ri = 0; ri < 4; ri++)
                {
                    float lat = FaceSearchM * (0.12f + 0.29f * ri);    // ~8, 29, 49, 70 m
                    for (int i = 0; i < 6; i++)
                    {
                        float a2 = i * 1.0471975f;                     // 60 degrees apart
                        Vector3 off = rel + (t1 * (float)Math.Cos(a2) + t2 * (float)Math.Sin(a2)) * lat;
                        float sr;
                        try { sr = surfaceAt(off); } catch { continue; }
                        if (sr <= 0f) continue;
                        float over = sr - r;                 // rock above this point, over there
                        if (over < 0f) over = 0f;            // that ground is below us: no roof
                        float cost = over + lat;             // crude path length to daylight
                        if (cost < best) best = cost;
                    }
                }
            }
            if (best < 0f) best = 0f;

            float reach = Math.Max(10f, c.VineDaylightM);
            float byDepth = MathHelper.Clamp(1f - best / reach, 0f, 1f);
            if (byDepth <= 0f) return 0f;
            float open = CaveWall.MouthCountry(c, seed, ref rel);   // is the crust open above?
            return byDepth * MathHelper.Clamp(open, 0f, 1f);
        }

        /// <summary>
        /// Wetness, 0..1. Driven by the WATER TABLE, which the plugin's config already carries
        /// at 350 m: at and below it the rock is saturated, above it the cave dries upward. This
        /// is the same boundary that decides whether a passage is a round phreatic tube or a
        /// vadose canyon, so the look and the morphology agree instead of being two systems.
        /// </summary>
        /// <summary>
        /// Wetness, 0..1. TWO SOURCES, NOT ONE, and the first version only had the second.
        ///
        /// I drove this from the water table alone, so at 36 m depth with the table at 350 m it
        /// returned 0 -- bone dry -- and every community that needs moisture (moss cushions,
        /// liverwort mats, tufa curtains) could never fire anywhere near an entrance. The flora
        /// test found it by placing nothing at all in the one place flora should be thickest.
        ///
        /// A cave has two water supplies and they are at opposite ends:
        ///
        ///   INFILTRATION  rain percolating down from the surface through soil and joints. This
        ///                 is why entrances DRIP and why the survey's wettest communities -- the
        ///                 tufa mosses, the liverworts on seepage, Fox-tail Feather-moss in the
        ///                 splash zone -- are all found at the threshold. It is strongest just
        ///                 below the surface and dies out with depth.
        ///   PHREATIC      the water table itself: saturated at and below it.
        ///
        /// Between them sits the DRY MIDDLE VADOSE -- an abandoned upper level, well below the
        /// soil and well above the water, which is genuinely dusty. That dry band is a real
        /// feature of cave systems and it falls out of taking the max of the two rather than
        /// being modelled.
        /// </summary>
        public static float Moisture(CaveParams c, ref Vector3 rel, float surfaceR)
        {
            float depth = surfaceR - rel.Length();
            if (depth < 0f) depth = 0f;

            // Percolation from above. The decay length scales with the seal -- the depth the
            // config already treats as "still connected to the surface" -- so a world with a
            // thick sealed crust also has its wet zone pushed deeper, which is the same physics.
            float infilRange = Math.Max(30f, c.Seal * 2.5f);
            float infil = MathHelper.Clamp(1f - depth / infilRange, 0f, 1f);
            infil *= infil * 0.9f;              // falls away fast: drips, then damp, then dry

            float phre = 0f;
            if (c.WaterTable > 0f)
            {
                if (depth >= c.WaterTable) phre = 1f;
                else
                {
                    float above = c.WaterTable - depth;
                    phre = MathHelper.Clamp(1f - above / Math.Max(1f, c.WaterTable * 0.35f), 0f, 1f);
                }
            }

            return Math.Max(infil, phre);
        }

        /// <summary>Stable 0..1 per point, for dithering a boundary instead of cutting it.</summary>
        static float Dither(int seed, ref Vector3 rel)
        {
            return CaveNoise.Hash(seed ^ SDither,
                       (int)Math.Floor(rel.X), (int)Math.Floor(rel.Y), (int)Math.Floor(rel.Z))
                   * 0.5f + 0.5f;
        }

        /// <summary>
        /// The material for one face. 255 means leave what is there.
        ///
        /// `normal` is the face's OUTWARD direction, which this mod knows exactly for every
        /// shape it carves -- the plugin has to spend up to six density probes to estimate it.
        /// </summary>
        public static byte Material(CaveParams c, int seed, ref Vector3 rel, ref Vector3 normal,
                                    float surfaceR)
        {
            return Material(c, seed, ref rel, ref normal, surfaceR, CaveClimate.Zone.Unknown);
        }

        /// <summary>
        /// *** THE SAME LIGHT ZONING, WITH A PALETTE THAT KNOWS WHERE IT IS. ***
        ///
        /// `zone` is what the ground overhead is made of -- see `SurfaceGrid.ZoneAt`. The
        /// daylight bands below are unchanged and are still the thing real cave ecology obeys;
        /// what the climate decides is whether anything can grow in them. In a frozen zone the
        /// entrance gets snow and ice and the twilight band gets bare rock, because moss needs
        /// light AND liquid water and at an ice cap it has neither.
        ///
        /// `Zone.Unknown` reproduces the old behaviour exactly, so a planet whose ground cannot
        /// be read is never worse off than before.
        /// </summary>
        public static byte Material(CaveParams c, int seed, ref Vector3 rel, ref Vector3 normal,
                                    float surfaceR, CaveClimate.Zone zone)
        {
            return Material(c, seed, ref rel, ref normal, surfaceR, zone, 0f);
        }

        /// <summary>
        /// `passageRadiusM` is the local passage width -- the term the old light model did not
        /// have. Pass 0 and it is looked up, which costs a skeleton query; the carvers supply it
        /// ONCE PER BLOCK instead, because a passage does not change width across eight metres.
        /// </summary>
        public static byte Material(CaveParams c, int seed, ref Vector3 rel, ref Vector3 normal,
                                    float surfaceR, CaveClimate.Zone zone, float passageRadiusM)
        {
            if (!Enabled) return 255;
            Ensure();
            int zi = (int)zone;

            float r = rel.Length();
            if (r < 1f) return 255;
            Vector3 up = rel / r;
            float facing = Vector3.Dot(normal, up);     // +1 soffit/ceiling, -1 floor

            float lux   = Lux(c, seed, ref rel, surfaceR, null, passageRadiusM);
            float wet   = Moisture(c, ref rel, surfaceR);
            float d     = Dither(seed, ref rel);

            // ---- ENTRANCE ZONE: vascular growth, and it hangs over the lip onto the walls ----
            // 24 lux is the measured limit for shade-tolerant flowering plants. Dithered by an
            // octave so the green thins out instead of ending on a line.
            if (lux >= DitherLux(EntranceLuxMin, d))
                return facing < -0.2f ? Pick(_pEnt, zi, _ent) : Pick(_pEntW, zi, _entW);

            // ---- TWILIGHT: ferns, then moss, then liverworts, down to 5 lux. Not on a ceiling
            // -- nothing holds there. ----
            if (lux >= DitherLux(TwilightLuxMin, d))
                return facing > 0.3f ? _rock : Pick(_pTwi, zi, _twi);

            // ---- DARK ZONE: nothing grows for light. Water decides the floor. ----
            // A ceiling is always bare rock: no light, no deposition, nothing to hold on.
            if (facing > 0.2f) return _rock;
            // Floor: mud, or dry fill -- and ICE where the ground is permanently frozen, which
            // is the spec's own "Ice caves: caves within glaciers or permanently frozen rock".
            // This is the only way climate reaches the dark zone, and it reaches it through the
            // state of the water rather than through light, which there is none of.
            if (facing < -0.25f) return wet > 0.5f ? Pick(_pWet, zi, _wetF) : Pick(_pDry, zi, _dryF);
            return _rock;                                              // wall
        }

        /// <summary>
        /// Whether growth belongs here, and how vigorous, 0..1.
        ///
        /// Separate from Material because the two answer different questions: a surface can be
        /// painted mossy without a vine hanging off it. Growth needs light AND a face that can
        /// hold it, so a dark-zone ceiling scores zero however wet it is -- which is the rule
        /// that keeps vines out of places they could not grow.
        /// </summary>
        /// <summary>
        /// *** THE MARCH'S PAINT: LIGHT AND CLIMATE, NO ORIENTATION CLAIM. ***
        ///
        /// `FieldCarver` was calling `Material` with the cell's own radial UP as the face normal,
        /// under a comment calling it "the face normal for the soffit test". It is not one.
        /// `facing = Dot(normal, up)` then evaluates to exactly +1 at every cell on the planet,
        /// so every branch that asks about orientation took the ceiling arm -- the identical
        /// defect that made the one-metre painter treat every cave as roof.
        ///
        /// AND THE MARCH CANNOT HONESTLY ANSWER IT. It carves a SPHERE at a lattice cell; a
        /// sphere has no single face normal, and the only real answer is the density gradient,
        /// which is six more field evaluations on the pass whose entire purpose is to be cheap
        /// -- it would roughly double the four-metre placeholder, from about 2.0 s a region to
        /// 4.0 s.
        ///
        /// So it does not claim one. The march paints by DAYLIGHT and CLIMATE, which it does
        /// know, and picks the wall variant wherever orientation would have decided -- walls
        /// being the commonest face. The one-metre pass then repaints with the real normal taken
        /// from the content gradient, for free. A placeholder that is honestly approximate beats
        /// one that is confidently wrong.
        /// </summary>
        public static byte MaterialFlat(CaveParams c, int seed, ref Vector3 rel, float surfaceR,
                                        CaveClimate.Zone zone)
        {
            return MaterialFlat(c, seed, ref rel, surfaceR, zone, 0f);
        }

        public static byte MaterialFlat(CaveParams c, int seed, ref Vector3 rel, float surfaceR,
                                        CaveClimate.Zone zone, float passageRadiusM)
        {
            if (!Enabled) return 255;
            Ensure();
            int zi = (int)zone;
            float r = rel.Length();
            if (r < 1f) return 255;

            float lux   = Lux(c, seed, ref rel, surfaceR, null, passageRadiusM);
            float wet   = Moisture(c, ref rel, surfaceR);
            float d     = Dither(seed, ref rel);

            if (lux >= DitherLux(EntranceLuxMin, d)) return Pick(_pEntW, zi, _entW);
            if (lux >= DitherLux(TwilightLuxMin, d)) return Pick(_pTwi, zi, _twi);
            // Dark zone: no light, so the only climate input is the state of the water.
            return wet > 0.5f ? Pick(_pWet, zi, _wetF) : _rock;
        }

        public static float Growth(CaveParams c, int seed, ref Vector3 rel, ref Vector3 normal,
                                   float surfaceR)
        {
            float light = Light(c, seed, ref rel, surfaceR);
            if (light <= 0.12f) return 0f;                       // dark: no photosynthesis
            float r = rel.Length();
            if (r < 1f) return 0f;
            Vector3 up = rel / r;
            float facing = Vector3.Dot(normal, up);
            // Vines hang from the lip and the roof NEAR an entrance; grass takes the floor.
            float hold = facing > 0.2f ? 0.9f : (facing < -0.3f ? 0.5f : 0.75f);
            float wet  = Moisture(c, ref rel, surfaceR);
            return MathHelper.Clamp(light * hold * (0.5f + 0.5f * wet), 0f, 1f);
        }

        public static string Report()
        {
            Ensure();
            return "biome palette: " + LastReport
                 + " (rock " + _rock + ", wet " + _wetF + ", dry " + _dryF
                 + ", twilight " + _twi + ", entrance " + _ent + "/" + _entW + ")";
        }
    }
}
