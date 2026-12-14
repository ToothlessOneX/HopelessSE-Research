using System;
using System.Diagnostics;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>
    /// *** LAKES, EACH AT ITS OWN LEVEL. ***
    ///
    /// WHY THIS EXISTS, measured before it was written.
    ///
    /// The base game's EarthLike has NO OCEAN BASIN. Its heightmap was read off disk and the
    /// numbers are not close: HillParams Min -0.01, Max 0.12, so on a 60 km radius the terrain
    /// runs -504 m to +7,080 m -- but the SHAPE is what matters. The hypsometric curve is
    /// UNIMODAL AND MOUNTAINOUS. Mean elevation is about +1,900 m and HALF THE SURFACE IS ABOVE
    /// +1,736 m. Earth's curve is bimodal -- a shelf near 0 m and an abyssal plain near -4,000 m --
    /// and this planet has nothing of the kind. There is no deep flat place for an ocean to sit.
    ///
    /// So a single global sea level cannot work here, and the connectivity test says why: at
    /// +180 m the water is already 134 SEPARATE basins, the largest covering 1.14% of the surface.
    /// At +960 m it is 240 basins, largest 4.6%. There is no level on this planet that makes one
    /// ocean.
    ///
    /// AND THE NUMBER THE MOD HAD WAS ACTIVELY WRONG. `EarthLike.OceanFraction` was 0.709 --
    /// Earth's measured ocean fraction -- applied as a sea-level quantile to a planet that is not
    /// Earth-shaped. That lands at +2,522 m and drowns 71% of the world: a global flood with
    /// mountain tops in it. Earth's constants are only Earth's on Earth's hypsometry.
    ///
    /// HOW A LAKE DECIDES ITS OWN LEVEL.
    ///
    /// Two steps, both standard, neither invented here.
    ///
    /// 1. DEPRESSION FILLING (Priority-Flood, Barnes/Lehman/Mulla 2014). Every cell rises to the
    ///    lowest level at which water could still escape toward the planet's single low point.
    ///    Where the filled surface sits above the ground, that is a basin, and the filled value is
    ///    its SPILL LEVEL -- the elevation of the lowest saddle out of it.
    ///
    /// 2. SUPPLY LIMIT. Filling every basin to its spill point assumes unlimited water, and on
    ///    this planet that gives 52% water and a 2,186 m deep sea over a third of the world. Real
    ///    closed-basin lakes stop BELOW their spill point, where evaporation balances inflow --
    ///    the Caspian and Great Salt Lake both sit far under their saddles. So each basin fills to
    ///
    ///        level = floor + FillFraction * (spill - floor)
    ///
    ///    FillFraction stands in for the climate's P_eff/E ratio. THAT IS AN HONEST
    ///    SIMPLIFICATION, NOT THE REAL RELATION: the physical law is A_lake/A_catchment = P_eff/E,
    ///    which needs flow routing to get each basin's catchment. Written down here so the next
    ///    person knows exactly what was traded away and what replaces it.
    ///
    /// THE GRID, chosen by measurement rather than taste. The same solver was run offline against
    /// the real heightmap from 96x48 up to 1440x720. The LAKE COUNT scales with resolution
    /// (108 -> 3,619) but THE WATER BUDGET BARELY MOVES (11.1% to 14.6%). A coarse grid therefore
    /// gets the right amount of water and all the large lakes, and only loses small ones. At
    /// 256x128 the measured result is 301 lakes, 13.1% of the surface, 287 distinct levels.
    /// Equirectangular and not a cubemap on purpose: cube-face adjacency is fiddly and a seam bug
    /// would invent basin boundaries that are not there. Longitude wraps and the poles join
    /// across, so this grid has no seams at all.
    ///
    /// WHAT THE RENDERER GETS. One number per frame. A lake is LOCALLY FLAT and the camera is in
    /// exactly one lake at a time, so `PlanetWater` keeps its single `s_seaR` and simply asks this
    /// table which lake it is standing in. Basin boundaries are ridges by definition, and a ridge
    /// occludes the water behind it, so the one place a single level is wrong is the one place it
    /// cannot be seen. That is why this is not a rewrite of the draw.
    /// </summary>
    public static class Lakes
    {
        /// <summary>Equirectangular grid. 256x128 = 32,768 samples; see THE GRID above.</summary>
        public const int W = 256;
        public const int H = 128;

        /// <summary>
        /// The supply limit. 0.40 was chosen by the owner from rendered maps of this planet at
        /// 0.15 / 0.25 / 0.40: it gives 13.1% water with the largest lake at 2.97% of the surface
        /// -- big inland seas without flooding the terrain.
        /// </summary>
        public static double FillFraction = 0.40;

        /// <summary>
        /// *** THE REAL RELATION, NOT THE KNOB. ***
        ///
        /// The comment above FillFraction has always said what it was standing in for:
        ///     "the physical law is A_lake/A_catchment = P_eff/E, which needs flow routing to
        ///      get each basin's catchment."
        /// The flow routing is now here, so the law can be used directly. A closed lake is in
        /// steady state when evaporation off its surface equals the effective precipitation its
        /// catchment delivers:
        ///
        ///     A_lake * E = A_catchment * P_eff        ->    A_lake = A_catchment * (P_eff / E)
        ///
        /// Each basin is filled to the level whose flooded AREA equals that target, read off the
        /// basin's own hypsometry. Two outcomes, and the second one is the whole point:
        ///
        ///   * the target area is reached below the saddle  -> a CLOSED lake, as before
        ///   * the bowl cannot hold that much area at all   -> the lake fills TO THE SADDLE and
        ///                                                     OVERFLOWS, and has an outlet
        ///
        /// WHY THIS HAD TO CHANGE AT ALL. FillFraction sets every lake to 40% of its own bowl,
        /// which puts EVERY lake below its own saddle BY CONSTRUCTION -- so nothing could ever
        /// overflow, and no outflow feature could ever have produced a drop of water. Measured
        /// over all 2,927 basins of a 1024x512 global grid: median freeboard 17 m, minimum 0 m,
        /// and 670 lakes within 5 m of their lip. The water was always nearly there.
        ///
        /// 0.147 WAS MEASURED, NOT PICKED. Swept offline against this planet's real heightmap
        /// (tools/hydro/catchment.py). At 0.147 the model reproduces the water fraction the
        /// owner already chose by eye and improves the rest:
        ///
        ///        P_eff/E = 0.147          FillFraction = 0.40
        ///     water           13.1%                11.3%
        ///     OVERFLOWING       156                    0
        ///     largest lake    1.41%                1.29%
        ///     lakes > 10 km2     95                   63
        ///     median lake    3.9 km2              2.2 km2
        ///
        /// Same look, fewer single-cell grid artefacts, larger typical lakes, and 156 lakes that
        /// spill. Catchment areas on this planet: median 30 km2, max 4,487 km2 over 418 basins.
        /// </summary>
        public static double PrecipEvapRatio = 0.147;

        /// <summary>
        /// False falls all the way back to the FillFraction knob above, untouched. THE FALLBACK IS
        /// NOT DECORATION: the owner tests in single player and a world that will not load is
        /// worse than a world without streams. If the catchment pass throws for any reason it
        /// sets this false itself and the next solve uses the old path.
        /// </summary>
        public static bool CatchmentFill = true;

        /// <summary>How many lakes reached their saddle and are overflowing. 0 on the old path.</summary>
        public static int OverflowCount { get { return s_overflowCount; } }
        static int s_overflowCount;

        /// <summary>Samples taken per tick while building. Keeps the hitch off the game thread.</summary>
        public static int SampleBudget = 512;

        public enum Phase { Idle = 0, Sampling = 1, Solving = 2, Ready = 3, Failed = 4 }

        static Phase   s_phase = Phase.Idle;
        static long    s_body;
        static Vector3D s_centre;
        static double  s_minR, s_maxR;
        static float[] s_ground;      // terrain radius per cell
        static float[] s_level;       // water radius per cell, NaN where dry
        static int     s_cursor;
        static int     s_lakeCount;
        static int[] s_lakeIds;
        /// <summary>
        /// *** THE LEVEL OF THE BASIN A CELL BELONGS TO, WET OR NOT. NaN off every basin. ***
        ///
        /// `s_level` is the level of cells that came out WET, and a cell is wet only when its one
        /// sampled ground radius happens to sit below the basin's level. The grid is 256x128, so
        /// that single sample decides wet or dry for a 1.6 km cell -- 2.4 km2 of ground. Measured
        /// 2026-10-11: the owner was swimming 7 m under a drawn surface at r=61,029 with his own
        /// ground at 61,014, and his cell still read DRY, because the sample had landed on higher
        /// ground inside the same cell. `own=dry` in 178 of 178 solved frames.
        ///
        /// Everything that asked `LevelHere` then concluded "no water here": the fog and the
        /// buoyancy through `PlanetWater.DepthAt`, and the sediment writer through
        /// `SeaBedFill.LevelAtDir`. Only the RENDERER had a fallback, so the only thing that
        /// worked was the surface -- water you can see, swim through, and not float in.
        ///
        /// This fixes the division of labour. A coarse grid is the right resolution for a LEVEL,
        /// because a lake's surface is flat and levels vary slowly. It is the wrong resolution
        /// for WET OR DRY, which depends on the ground at the exact point -- and `Hydro
        /// .IsWetOrFlooded` already takes that point's own ground radius and already decides it
        /// correctly. So the grid now supplies the level and stops rendering a verdict.
        ///
        /// *** AND IT IS BASIN-EXACT, WHICH IS WHY IT CANNOT BECOME THE 672 m SHEET AGAIN. ***
        /// This is filled from the members of ONE connected basin component with that component's
        /// own level. A dry valley that drains somewhere else is not a member, so it gets NaN --
        /// never a neighbouring lake's level. No distance rule, no ring search, no
        /// max-over-nine: a cell is offered the level of the basin it is actually in, or nothing.
        /// </summary>
        static float[] s_basinLevel;
        /// <summary>Points answered from the basin level rather than from a wet cell.</summary>
        public static long BasinRescues;
        static double[] s_lakeAreas;
        static PreparedLakeMap s_prepared;

        public sealed class PreparedLakeMap
        {
            public readonly long PlanetId;
            public readonly float[] Levels;
            public readonly int[] BodyIds;
            public readonly double[] AreasKm2;
            public readonly bool OwnCellFirst;
            public readonly float[] BasinLevels;
            readonly double[] resolved;
            readonly int[] owners;

            public PreparedLakeMap(long planetId, float[] levels, int[] bodies, double[] areas,
                                   bool ownFirst, float[] basinLevels)
            {
                PlanetId = planetId;
                OwnCellFirst = ownFirst;
                BasinLevels = basinLevels == null ? null : (float[])basinLevels.Clone();
                Levels = (float[])levels.Clone(); BodyIds = (int[])bodies.Clone();
                AreasKm2 = (double[])areas.Clone();
                resolved = new double[W * H]; owners = new int[W * H];
                var nb = new int[8];
                for (int i = 0; i < resolved.Length; i++)
                {
                    double best = Levels[i]; int owner = BodyIds[i];
                    if (!ownFirst || double.IsNaN(best))
                    {
                        int count = Neighbours(i, nb);
                        for (int j = 0; j < count; j++)
                        {
                            double v = Levels[nb[j]];
                            if (double.IsNaN(v)) continue;
                            if (double.IsNaN(best) || (ownFirst ? v < best : v > best))
                            { best = v; owner = BodyIds[nb[j]]; }
                        }
                    }
                    resolved[i] = best; owners[i] = owner;
                }
            }

            public bool TryCell(int cell, out int body, out double level)
            {
                body = -1; level = double.NaN;
                if (cell < 0 || cell >= resolved.Length) return false;
                body = owners[cell]; level = resolved[cell];
                return body >= 0 && body < AreasKm2.Length && !double.IsNaN(level);
            }
            public double LevelAt(Vector3D direction) { return resolved[IndexOf(direction)]; }
            /// <summary>
            /// The physics level for the background seabed pass: this cell's water level if wet,
            /// else the level of the basin it sits in. Same rule as `Lakes.LevelForPhysics`, from
            /// the snapshot, so a lake prepared in the background and the same lake measured live
            /// cannot disagree about where the water is.
            /// </summary>
            public double LevelForPhysicsAt(Vector3D direction)
            {
                int i = IndexOf(direction);
                double own = Levels[i];
                if (!double.IsNaN(own)) return own;
                if (BasinLevels == null) return double.NaN;
                double b = BasinLevels[i];
                return double.IsNaN(b) ? double.NaN : b;
            }
            public int BodyAt(Vector3D direction) { return owners[IndexOf(direction)]; }
        }

        public static PreparedLakeMap CopyPreparedMap(MyPlanet planet)
        {
            if (planet == null || planet.EntityId != s_body || !Ready || s_lakeIds == null) return null;
            if (s_prepared == null || s_prepared.OwnCellFirst != OwnCellFirst)
                s_prepared = new PreparedLakeMap(s_body, s_level, s_lakeIds, s_lakeAreas, OwnCellFirst, s_basinLevel);
            return s_prepared;
        }

        // ---- THE LAKE CATALOGUE --------------------------------------------
        //
        // Owner: "I need a better way to find inland lakes." There was no way at
        // all. The flood fill below walks all 421 basins, knows each one's member
        // cells, its surface level and its deepest ground -- and then DISCARDED
        // every bit of it, keeping only the count. Nothing in this mod could say
        // where a single lake was, and Fathom has no chat command path either
        // (no MessageEntered, no notifications anywhere in the mod).
        //
        // So the fill now keeps the biggest basins. No sort of 421: the same
        // top-N insertion SeaSpray uses for emitters, which is bounded and needs
        // no allocation per basin.
        //
        // Coordinates follow DirOf EXACTLY -- lon = ((x+0.5)/W)*2pi - pi,
        // lat = pi/2 - ((y+0.5)/H)*pi, Y as the polar axis. A catalogue in a
        // different convention from the sampler would send you to the wrong
        // place, which is worse than having none.
        public const int CatalogueMax = 24;
        static double[] s_catLat, s_catLon, s_catArea, s_catDepth, s_catLevel;
        // *** THE DEEPEST CELL, BECAUSE THE CENTROID IS NOT ALWAYS IN THE WATER. ***
        //
        // The direction-sum centroid is seam-safe, which is why it is used, but it is NOT
        // guaranteed to lie inside its own lake. A lake that WRAPS AROUND A POLE has its
        // longitudes cancel in the sum, so the summed unit vector points AT the pole -- a
        // place with no lake in it. Measured against this planet's own catalogue: lake 01
        // reports a centroid at latitude -85.34 while its cells average 77.3, and lake 02
        // reports +87.70 against cells averaging 74.8. Both are rings around a pole and both
        // centroids are 8 and 13 degrees outside the water.
        //
        // (For the record: I first read this as the AREAS being overstated 2.8x and 6.7x and
        // said so. That was wrong. Lakes.cs applies cos(lat) PER CELL and the areas are
        // right; what is wrong is using a mean direction as a PLACE. The giveaway was that
        // mean cell area implied a mean latitude far from the reported centroid -- the area
        // and the position disagreed with each other, and the area was the honest one.)
        //
        // So the catalogue also keeps the DEEPEST member cell. It is in the water by
        // construction, and it is the most useful place to be sent anyway.
        static double[] s_catDeepLat, s_catDeepLon;
        static double[] s_catOutLat, s_catOutLon, s_catFreeboard;
        static bool[]   s_catOverflow;
        static double[] s_catCatchKm2;
        static int[]    s_catCells;
        static int      s_catCount;
        /// <summary>How many lakes the catalogue is holding (the largest found).</summary>
        public static int CatalogueCount { get { return s_catCount; } }
        /// <summary>Latitude in degrees of catalogued lake `i`, biggest first.</summary>
        public static double CatLatDeg(int i)   { return s_catLat[i]   * 180.0 / Math.PI; }
        /// <summary>Longitude in degrees of catalogued lake `i`.</summary>
        public static double CatLonDeg(int i)   { return s_catLon[i]   * 180.0 / Math.PI; }
        /// <summary>Surface area in square kilometres.</summary>
        public static double CatAreaKm2(int i)  { return s_catArea[i]; }
        /// <summary>Deepest water in metres: surface level minus lowest ground.</summary>
        public static double CatDepthM(int i)   { return s_catDepth[i]; }
        /// <summary>The water surface radius from the planet centre.</summary>
        public static double CatLevelM(int i)   { return s_catLevel[i]; }
        /// <summary>Unit direction from the planet centre to the lake's centroid.</summary>
        /// <summary>
        /// WHERE TO GO. This is the DEEPEST cell of the lake, not the centroid -- it is in the
        /// water by construction, and the centroid is not (see the note on s_catDeepLat: a lake
        /// ringing a pole has a centroid at the pole, 8 to 13 degrees outside itself). The
        /// centroid is still available as CatCentroidDir for anything that wants a mean bearing.
        /// </summary>
        public static Vector3D CatDir(int i)
        {
            double cl = Math.Cos(s_catDeepLat[i]);
            return new Vector3D(cl * Math.Cos(s_catDeepLon[i]), Math.Sin(s_catDeepLat[i]),
                                cl * Math.Sin(s_catDeepLon[i]));
        }

        /// <summary>Latitude in degrees of the point CatDir points at (the deepest cell).</summary>
        public static double CatDeepLatDeg(int i) { return s_catDeepLat[i] * 180.0 / Math.PI; }
        public static double CatDeepLonDeg(int i) { return s_catDeepLon[i] * 180.0 / Math.PI; }

        static void CatReset()
        {
            if (s_catLat == null || s_catLat.Length != CatalogueMax)
            {
                s_catLat   = new double[CatalogueMax]; s_catLon   = new double[CatalogueMax];
                s_catArea  = new double[CatalogueMax]; s_catDepth = new double[CatalogueMax];
                s_catDeepLat = new double[CatalogueMax]; s_catDeepLon = new double[CatalogueMax];
                s_catOutLat  = new double[CatalogueMax]; s_catOutLon  = new double[CatalogueMax];
                s_catFreeboard = new double[CatalogueMax];
                s_catOverflow  = new bool[CatalogueMax];
                s_catCatchKm2  = new double[CatalogueMax];
                s_catLevel = new double[CatalogueMax]; s_catCells = new int[CatalogueMax];
            }
            for (int i = 0; i < CatalogueMax; i++)
            {
                s_catArea[i] = 0.0; s_catOverflow[i] = false;
                s_catFreeboard[i] = 0.0; s_catCatchKm2[i] = 0.0;
            }
            s_overflowCount = 0;
            s_catCount = 0;
        }

        /// <summary>Keep this basin if it is bigger than the smallest one held.</summary>
        static void CatOffer(double areaKm2, double lat, double lon, double level,
                             double depth, int cells,
                             double deepLat, double deepLon,
                             double outLat, double outLon, bool overflow,
                             double freeboard, double catchKm2)
        {
            if (!(areaKm2 > 0.0)) return;
            int worst = 0;
            for (int i = 1; i < CatalogueMax; i++) if (s_catArea[i] < s_catArea[worst]) worst = i;
            if (!(areaKm2 > s_catArea[worst])) return;
            s_catArea[worst] = areaKm2; s_catLat[worst] = lat; s_catLon[worst] = lon;
            s_catLevel[worst] = level;  s_catDepth[worst] = depth; s_catCells[worst] = cells;
            s_catDeepLat[worst] = deepLat; s_catDeepLon[worst] = deepLon;
            s_catOutLat[worst] = outLat;   s_catOutLon[worst] = outLon;
            s_catOverflow[worst] = overflow; s_catFreeboard[worst] = freeboard;
            s_catCatchKm2[worst] = catchKm2;
            if (s_catCount < CatalogueMax) s_catCount++;
        }

        /// <summary>True if this lake has reached its saddle and has an outlet.</summary>
        public static bool CatOverflowing(int i) { return s_catOverflow[i]; }
        /// <summary>Metres of lip left before this lake spills. 0 when it already does.</summary>
        public static double CatFreeboardM(int i) { return s_catFreeboard[i]; }
        /// <summary>The area draining into this lake, km2.</summary>
        public static double CatCatchmentKm2(int i) { return s_catCatchKm2[i]; }
        /// <summary>Where a stream would leave this lake. Only meaningful when overflowing.</summary>
        public static Vector3D CatOutletDir(int i)
        {
            double cl = Math.Cos(s_catOutLat[i]);
            return new Vector3D(cl * Math.Cos(s_catOutLon[i]), Math.Sin(s_catOutLat[i]),
                                cl * Math.Sin(s_catOutLon[i]));
        }
        /// <summary>The mean DIRECTION of the lake's cells. Seam-safe, but see the note on
        /// s_catDeepLat: for a lake that rings a pole this is not inside the water.</summary>
        public static Vector3D CatCentroidDir(int i)
        {
            double cl = Math.Cos(s_catLat[i]);
            return new Vector3D(cl * Math.Cos(s_catLon[i]), Math.Sin(s_catLat[i]),
                                cl * Math.Sin(s_catLon[i]));
        }

        /// <summary>The catalogued lake nearest this direction that is at least `minAreaKm2`
        /// across, or -1. For "take me to a lake I can actually stand beside" rather than
        /// "take me to the biggest one on the planet".</summary>
        public static int NearestCatalogued(Vector3D dirFromCentre, double minAreaKm2)
        {
            if (s_catCount <= 0) return -1;
            Vector3D d = Vector3D.Normalize(dirFromCentre);
            int best = -1; double bestDot = -2.0;
            for (int i = 0; i < s_catCount; i++)
            {
                if (s_catArea[i] < minAreaKm2) continue;
                double dot = Vector3D.Dot(d, CatDir(i));
                if (dot > bestDot) { bestDot = dot; best = i; }
            }
            return best;
        }

        static double LonOf(int i) { int y = i / W; int x = i - y * W;
                                     return ((x + 0.5) / W) * (2.0 * Math.PI) - Math.PI; }
        static double  s_waterFrac;
        static string  s_note = "not started";

        // ---- 2026-11-06 THE MANIFEST: the same water in the same places as Hopeless Waters (WaterManifest.cs) ----------------
        // When this mod ships the planet's manifest, every level below comes from it, at its own 1024 x 512 resolution, and the
        // 256 x 128 grid is filled from it for the old consumers (the seabed snapshot, counts, the catalogue). No manifest: Solve.
        static WaterManifest s_man;
        static double s_manScale = 1.0;
        /// <summary>True while the planet's water comes from the shipped manifest (Hopeless Waters' placement).</summary>
        public static bool FromManifest { get { return s_man != null && s_phase == Phase.Ready; } }
        public static WaterManifest Manifest { get { return s_man; } }
        public static double ManifestScale { get { return s_manScale; } }
        public static long ManifestAsks;
        static double ManLevel(Vector3D dir, bool near)
        {
            int lake; bool sea; ManifestAsks++;
            double r = s_man.LevelRadius(Vector3D.Normalize(dir), near, out lake, out sea);
            return double.IsNaN(r) ? double.NaN : r * s_manScale;
        }
        /// <summary>The manifest body at a place: true with sea or the lake's index; false off every body or without a manifest.</summary>
        public static bool ManifestBodyAt(Vector3D dir, out bool sea, out int lake)
        {
            sea = false; lake = -1;
            if (!FromManifest) return false;
            double r = s_man.LevelRadius(Vector3D.Normalize(dir), true, out lake, out sea);
            return !double.IsNaN(r);
        }

        static void SolveFromManifest()
        {
            int n = W * H;
            s_level = new float[n]; s_basinLevel = new float[n]; s_lakeIds = new int[n];
            CatReset();
            int seaId = s_man.Lakes.Length;
            var areas = new double[seaId + 1];
            for (int k = 0; k < seaId; k++) areas[k] = s_man.Lakes[k].Area * 1e-6 * s_manScale * s_manScale;
            double wet = 0.0, tot = 0.0, seaCells = 0;
            var used = new bool[seaId];
            for (int i = 0; i < n; i++)
            {
                Vector3D d = DirOf(i);
                int lake; bool sea;
                double own = s_man.LevelRadius(d, false, out lake, out sea);
                double basin = s_man.LevelRadius(d, true, out lake, out sea);
                double cosLat = Math.Cos(LatOf(i)); tot += cosLat;
                s_basinLevel[i] = double.IsNaN(basin) ? float.NaN : (float)(basin * s_manScale);
                s_level[i] = float.NaN; s_lakeIds[i] = -1;
                if (!double.IsNaN(own) && s_ground[i] <= own * s_manScale)
                {
                    s_level[i] = (float)(own * s_manScale); wet += cosLat;
                    s_lakeIds[i] = sea ? seaId : lake;
                    if (sea) seaCells++; else if (lake >= 0) used[lake] = true;
                }
            }
            areas[seaId] = 0.0;   // the sea is not a catalogue lake; its area is not in the manifest
            // the catalogue: the manifest's largest lakes (the deepest point is the lake's own seed direction, Lake.Dir)
            for (int k = 0; k < seaId; k++)
            {
                var L = s_man.Lakes[k]; Vector3D d = L.Dir;
                double lat = Math.Asin(MathHelper.Clamp(d.Y, -1.0, 1.0)), lon = Math.Atan2(d.Z, d.X);
                CatOffer(areas[k], lat, lon, L.Level * s_manScale, double.NaN, 0, lat, lon, lat, lon, !L.Endorheic, 0.0, 0.0);
            }
            int lakesWet = 0; for (int k = 0; k < seaId; k++) if (used[k]) lakesWet++;
            s_lakeCount = s_man.Lakes.Length; s_lakeAreas = areas; s_prepared = null;
            s_waterFrac = tot > 0.0 ? wet / tot : 0.0;
            s_phase = Phase.Ready;
            s_note = "MANIFEST (Hopeless Waters' placement): " + s_man.Describe() + "; scale " + s_manScale.ToString("0.0000")
                   + "; on this 256x128 grid " + (s_waterFrac * 100.0).ToString("0.0") + "% wet, " + lakesWet + " lakes and the sea reach a cell centre"
                   + " (the full 1024x512 masks answer every level ask)";
            FathomLog.Line("lakes: " + s_note, true);
        }

        public static Phase State { get { return s_phase; } }
        public static bool  Ready { get { return s_phase == Phase.Ready; } }
        public static int   LakeCount { get { return s_lakeCount; } }

        // ---- lifecycle -----------------------------------------------------------------------

        public static void Forget()
        {
            s_man = null; s_manScale = 1.0;
            s_phase = Phase.Idle; s_body = 0; s_ground = null; s_level = null; s_basinLevel = null; s_prepared = null; s_lakeIds = null; s_lakeAreas = null;
            s_cursor = 0; s_lakeCount = 0; s_waterFrac = 0.0; s_note = "not started";
        }

        /// <summary>
        /// Drive the solve. Call once per tick with the planet the camera is at. Re-targets (and
        /// restarts) when the planet changes, so a world with several bodies does not keep a
        /// stale table.
        /// </summary>
        /// <summary>
        /// *** THE SAMPLES ARE KEPT PER PLANET. ***
        ///
        /// Changing planets used to throw `s_ground` away and re-sample all 32,768 points --
        /// 32,768 `GetClosestSurfacePointGlobal` calls, 64 ticks at `SampleBudget` -- every time
        /// the player came back. The terrain has not moved in the meantime.
        ///
        /// Only the SAMPLES are cached, not the solved result. `Solve()` is deterministic from
        /// `s_ground`, so re-running it from a cached sample set cannot produce a different lake
        /// table, and caching one array instead of the dozen `s_cat*` arrays the solve fills
        /// removes any chance of restoring a half-consistent state. The expensive half is the
        /// sampling; this is the half worth keeping.
        /// </summary>
        static readonly Dictionary<long, float[]> s_samples = new Dictionary<long, float[]>();
        public static int CachedPlanets { get { return s_samples.Count; } }
        public static long SolveMs, WorstSolveMs, SampleMs;
        public static int SolvesRun, SamplesReused;

        public static void Tick(MyPlanet planet)
        {
            if (planet == null) { return; }
            if (planet.EntityId != s_body)
            {
                s_body   = planet.EntityId; s_prepared = null; s_lakeIds = null; s_lakeAreas = null; s_basinLevel = null;
                s_centre = planet.PositionComp.GetPosition();
                s_minR   = planet.MinimumRadius;
                s_maxR   = planet.MaximumRadius;
                s_level  = null;

                // 2026-11-06: the shipped manifest, if this mod has one for the planet (WaterManifest.For logs why not)
                s_man = WaterManifest.For(planet);
                s_manScale = s_man != null ? s_man.ScaleFor(planet.MinimumRadius) : 1.0;
                FathomLog.Line("lakes: " + WaterManifest.LastNote + (s_man != null ? " (scale " + s_manScale.ToString("0.0000") + ")" : ""), true);

                float[] had;
                if (s_samples.TryGetValue(s_body, out had) && had != null && had.Length == W * H)
                {
                    // Seen this planet before: skip 32,768 terrain queries and go straight to the
                    // solve, which runs on the next tick through the ordinary path.
                    s_ground = had;
                    s_cursor = W * H;
                    s_phase  = Phase.Sampling;
                    s_note   = "samples reused";
                    SamplesReused++;
                    FathomLog.Line("lakes: REUSING " + (W * H) + " cached samples for "
                        + planet.StorageName + " -- no terrain re-sampling.");
                }
                else
                {
                    s_ground = new float[W * H];
                    s_cursor = 0;
                    s_phase  = Phase.Sampling;
                    s_note   = "sampling";
                    FathomLog.Line("lakes: sampling " + (W * H) + " points on " + planet.StorageName
                        + " (" + SampleBudget + " per tick, about "
                        + ((W * H + SampleBudget - 1) / SampleBudget) + " ticks).");
                }
            }

            if (s_phase == Phase.Sampling) { SampleSome(planet); return; }
        }

        static void SampleSome(MyPlanet planet)
        {
            int end = Math.Min(W * H, s_cursor + SampleBudget);
            double far = s_maxR * 1.5;
            try
            {
                for (; s_cursor < end; s_cursor++)
                {
                    Vector3D d = DirOf(s_cursor);
                    Vector3D probe = s_centre + d * far;
                    Vector3D surf = planet.GetClosestSurfacePointGlobal(ref probe);
                    s_ground[s_cursor] = (float)(surf - s_centre).Length();
                }
            }
            catch (Exception e)
            {
                s_phase = Phase.Failed;
                s_note = "sampling failed: " + e.Message;
                FathomLog.Line("lakes: " + s_note + " -- no water will be drawn.");
                return;
            }
            if (s_cursor >= W * H)
            {
                // KEEP THE SAMPLES BEFORE SOLVING. They cost 32,768 terrain queries and they are
                // valid for as long as the terrain is.
                try { s_samples[s_body] = s_ground; } catch { }

                s_phase = Phase.Solving;
                // *** TIME THE SOLVE, BECAUSE NOBODY HAS. ***
                // The sampling is budgeted at `SampleBudget` a tick; the flood fill, the
                // catchments and the basin pass then run TOGETHER, inline, on the tick the
                // sampling happens to finish. That is a hitch of unknown size, and splitting a
                // flood fill into resumable phases is real surgery with real risk of changing the
                // result -- so it gets measured before it gets cut. The number lands in
                // `Report()` and in his log.
                var sw = Stopwatch.StartNew();
                try { if (s_man != null) SolveFromManifest(); else Solve(); }
                catch (Exception e)
                {
                    s_phase = Phase.Failed;
                    s_note = "solve failed: " + e.Message;
                    FathomLog.Line("lakes: " + s_note);
                }
                sw.Stop();
                SolveMs = (long)sw.Elapsed.TotalMilliseconds;
                if (SolveMs > WorstSolveMs) WorstSolveMs = SolveMs;
                SolvesRun++;
                FathomLog.Line("lakes: SOLVE took " + SolveMs + " ms IN ONE TICK"
                    + (SolveMs > 50 ? "  <- this is a visible hitch; budget it" : "")
                    + " (solves " + SolvesRun + ", samples reused " + SamplesReused
                    + ", planets cached " + s_samples.Count + ")", true);
            }
        }

        // ---- the grid ------------------------------------------------------------------------

        static Vector3D DirOf(int i)
        {
            int y = i / W, x = i - y * W;
            double lon = ((x + 0.5) / W) * (2.0 * Math.PI) - Math.PI;
            double lat = Math.PI * 0.5 - ((y + 0.5) / H) * Math.PI;
            double cl = Math.Cos(lat);
            return new Vector3D(cl * Math.Cos(lon), Math.Sin(lat), cl * Math.Sin(lon));
        }

        static int IndexOf(Vector3D dir)
        {
            Vector3D d = Vector3D.Normalize(dir);
            double lat = Math.Asin(MathHelper.Clamp(d.Y, -1.0, 1.0));
            double lon = Math.Atan2(d.Z, d.X);
            int x = (int)(((lon + Math.PI) / (2.0 * Math.PI)) * W);
            int y = (int)(((Math.PI * 0.5 - lat) / Math.PI) * H);
            if (x < 0) x = 0; else if (x >= W) x = W - 1;
            if (y < 0) y = 0; else if (y >= H) y = H - 1;
            return y * W + x;
        }

        /// <summary>
        /// The eight neighbours of a cell, with longitude wrapping and the poles joined ACROSS:
        /// stepping north out of the top row comes back down the far side at longitude + 180.
        /// Without that the two pole rows would behave like map edges and water would appear to
        /// drain off the top of the world.
        /// </summary>
        static int Neighbours(int i, int[] outIdx)
        {
            int y = i / W, x = i - y * W, n = 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int ny = y + dy, nx = x + dx;
                    if (ny < 0)       { ny = 0;     nx += W / 2; }
                    else if (ny >= H) { ny = H - 1; nx += W / 2; }
                    nx %= W; if (nx < 0) nx += W;
                    outIdx[n++] = ny * W + nx;
                }
            return n;
        }

        // ---- priority flood ------------------------------------------------------------------

        static float[] s_key;    // heap keys
        static int[]   s_idx;    // heap payload
        static int     s_heapN;

        static void HeapClear(int cap)
        {
            if (s_key == null || s_key.Length < cap + 1) { s_key = new float[cap + 1]; s_idx = new int[cap + 1]; }
            s_heapN = 0;
        }
        static void HeapPush(float k, int v)
        {
            int i = ++s_heapN; s_key[i] = k; s_idx[i] = v;
            while (i > 1)
            {
                int p = i >> 1;
                if (s_key[p] <= s_key[i]) break;
                float tk = s_key[p]; s_key[p] = s_key[i]; s_key[i] = tk;
                int ti = s_idx[p]; s_idx[p] = s_idx[i]; s_idx[i] = ti;
                i = p;
            }
        }
        static int HeapPop(out float k)
        {
            k = s_key[1]; int v = s_idx[1];
            s_key[1] = s_key[s_heapN]; s_idx[1] = s_idx[s_heapN]; s_heapN--;
            int i = 1;
            while (true)
            {
                int l = i << 1, r = l + 1, m = i;
                if (l <= s_heapN && s_key[l] < s_key[m]) m = l;
                if (r <= s_heapN && s_key[r] < s_key[m]) m = r;
                if (m == i) break;
                float tk = s_key[m]; s_key[m] = s_key[i]; s_key[i] = tk;
                int ti = s_idx[m]; s_idx[m] = s_idx[i]; s_idx[i] = ti;
                i = m;
            }
            return v;
        }

        /// <summary>
        /// Area of one grid cell at this cell's latitude, in km2.
        ///
        /// An equirectangular cell SHRINKS AS cos(lat) and forgetting that is the single
        /// easiest way to get a wrong answer on this grid. I made exactly that mistake in the
        /// offline analysis -- weighted the lake areas correctly and then reported the
        /// below-sea fraction as an unweighted cell-count mean, which over-weights the poles
        /// and read 8.1% against a measured 13%. Everything here that totals an area goes
        /// through this one method.
        /// </summary>
        static double CellKm2(int i, double radius)
        {
            double dLat = radius * Math.PI / H;
            double dLon = radius * (2.0 * Math.PI / W) * Math.Cos(LatOf(i));
            return dLat * dLon * 1e-6;
        }

        /// <summary>
        /// *** FLOW ROUTING: WHICH BASIN EACH CELL DRAINS INTO, AND HOW MUCH LAND THAT IS. ***
        ///
        /// Routes on the FILLED surface, never on the raw ground, and that is not a detail.
        /// The filled surface descends everywhere by construction, so following it always
        /// leaves the basin you are in. Steepest descent on the raw GROUND does the opposite
        /// at exactly the place it matters: a spill point is a SADDLE, and the steepest way
        /// down from a saddle points back into the bowl you are trying to leave, because that
        /// bowl is deeper than the valley ahead. Measured offline, the ground-routed version
        /// returned every outflow as 1-4 km long and "ending in" the lake it started from,
        /// against 35-83 km when routed on the filled surface.
        ///
        /// Terminus by pointer doubling rather than by walking each path: 16 rounds of
        /// next[i] = next[next[i]] resolves any chain up to 65,536 long, and the grid is
        /// 32,768 cells. Walking would be fine too; doubling is bounded, which matters in a
        /// method that must not be the thing that hangs a world load.
        /// </summary>
        static void CatchmentPass(float[] filled, out int[] basin, out double[] catchKm2,
                                  out int[] outletOf)
        {
            int n = W * H;
            int[] nb = new int[8];

            // 1. label the basins
            basin = new int[n];
            int[] stack = new int[n];
            int nb_count = 0;
            for (int s = 0; s < n; s++)
            {
                if (basin[s] != 0 || !(filled[s] - s_ground[s] > 1e-4f)) continue;
                nb_count++;
                int sp = 0; stack[sp++] = s; basin[s] = nb_count;
                while (sp > 0)
                {
                    int c = stack[--sp];
                    int cnt = Neighbours(c, nb);
                    for (int j = 0; j < cnt; j++)
                    {
                        int m = nb[j];
                        if (basin[m] != 0 || !(filled[m] - s_ground[m] > 1e-4f)) continue;
                        basin[m] = nb_count; stack[sp++] = m;
                    }
                }
            }

            // 2. steepest descent on the filled surface; a basin cell points at itself
            int[] next = new int[n];
            for (int i = 0; i < n; i++)
            {
                if (basin[i] != 0) { next[i] = i; continue; }
                float lo = filled[i]; int pick = i;
                int cnt = Neighbours(i, nb);
                for (int j = 0; j < cnt; j++)
                {
                    int m = nb[j];
                    if (filled[m] < lo) { lo = filled[m]; pick = m; }
                }
                next[i] = pick;
            }

            // 3. pointer doubling to the terminus
            for (int r = 0; r < 16; r++)
                for (int i = 0; i < n; i++) next[i] = next[next[i]];

            // 4. catchment area per basin, cos(lat) weighted
            catchKm2 = new double[nb_count + 1];
            double radius = s_catLevelRadiusHint > 0.0 ? s_catLevelRadiusHint : s_minR;
            for (int i = 0; i < n; i++)
            {
                int b = basin[next[i]];
                if (b > 0) catchKm2[b] += CellKm2(i, radius);
            }

            // 5. the outlet: the lowest cell NOT in the basin that touches it. That is where
            //    an overflowing lake would actually spill, and where a stream would start.
            outletOf = new int[nb_count + 1];
            for (int b = 0; b <= nb_count; b++) outletOf[b] = -1;
            float[] bestOut = new float[nb_count + 1];
            for (int b = 0; b <= nb_count; b++) bestOut[b] = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                int b = basin[i];
                if (b == 0) continue;
                int cnt = Neighbours(i, nb);
                for (int j = 0; j < cnt; j++)
                {
                    int m = nb[j];
                    if (basin[m] == b) continue;
                    if (s_ground[m] < bestOut[b]) { bestOut[b] = s_ground[m]; outletOf[b] = m; }
                }
            }
        }

        /// <summary>Set by Solve so CellKm2 uses a sea-level radius rather than the planet floor.</summary>
        static double s_catLevelRadiusHint;

        /// <summary>
        /// The level at which this basin's flooded AREA equals `targetKm2`, read off the
        /// basin's own hypsometry. Sets `overflow` when the whole bowl cannot hold that much
        /// area -- the lake then sits at its saddle and spills.
        ///
        /// Insertion sort over the member cells by ground height. The basins on this planet
        /// run to a few thousand cells at the very largest and the solve happens once per
        /// world load, so this is bounded work in a place where being clever buys nothing and
        /// costs readability. It allocates one array per basin rather than per cell.
        /// </summary>
        static double LevelForArea(int[] member, int mc, float floor, float spill,
                                   double targetKm2, out bool overflow)
        {
            overflow = false;
            if (mc <= 0) return floor;
            double radius = s_catLevelRadiusHint > 0.0 ? s_catLevelRadiusHint : s_minR;

            // order the members by ground height, cheapest first
            int[] ord = new int[mc];
            for (int i = 0; i < mc; i++) ord[i] = member[i];
            for (int i = 1; i < mc; i++)
            {
                int v = ord[i]; int j = i - 1;
                while (j >= 0 && s_ground[ord[j]] > s_ground[v]) { ord[j + 1] = ord[j]; j--; }
                ord[j + 1] = v;
            }

            double acc = 0.0;
            for (int i = 0; i < mc; i++)
            {
                acc += CellKm2(ord[i], radius);
                if (acc >= targetKm2)
                {
                    double lv = s_ground[ord[i]];
                    if (lv >= spill) { overflow = true; return spill; }
                    // A lake must at least cover its own deepest cell, or "lake" means a
                    // single dry pixel and the renderer is asked to draw nothing.
                    return lv > floor ? lv : floor;
                }
            }
            // the bowl cannot hold the target area at all: fill to the saddle and spill
            overflow = true;
            return spill;
        }

        static void Solve()
        {
            int n = W * H;
            float[] filled = new float[n];
            bool[]  done   = new bool[n];
            int[]   nb     = new int[8];

            // The planet's single low point is the only outlet. A sphere has no map edge, and
            // seeding anything else -- the pole rows, for instance -- lets water escape where it
            // physically cannot, which shows up as missing lakes near the poles.
            int outlet = 0;
            for (int i = 1; i < n; i++) if (s_ground[i] < s_ground[outlet]) outlet = i;

            HeapClear(n * 2);
            filled[outlet] = s_ground[outlet];
            done[outlet] = true;
            HeapPush(filled[outlet], outlet);

            while (s_heapN > 0)
            {
                float k; int c = HeapPop(out k);
                int cnt = Neighbours(c, nb);
                for (int j = 0; j < cnt; j++)
                {
                    int m = nb[j];
                    if (done[m]) continue;
                    done[m] = true;
                    filled[m] = s_ground[m] > k ? s_ground[m] : k;   // max(ground, water came in at k)
                    HeapPush(filled[m], m);
                }
            }

            // ---- basins: connected cells whose filled surface stands above the ground ---------
            s_level = new float[n];
            s_basinLevel = new float[n];
            for (int i = 0; i < n; i++) s_basinLevel[i] = float.NaN;
            s_lakeIds = new int[n];
            for (int i = 0; i < n; i++) s_lakeIds[i] = -1;
            var fullAreas = new List<double>();
            for (int i = 0; i < n; i++) s_level[i] = float.NaN;

            int[] stack = new int[n];
            int[] member = new int[n];
            bool[] seen = new bool[n];
            int lakes = 0;
            double wet = 0.0, tot = 0.0;
            for (int i = 0; i < n; i++) tot += Math.Cos(LatOf(i));

            // ---- CATCHMENTS -------------------------------------------------------------
            // Labelled first, then routed, then solved -- three passes instead of one,
            // because a basin's level now depends on how much land drains into it and that
            // cannot be known while the basins are still being discovered.
            //
            // If ANY of this throws, CatchmentFill goes false and the old FillFraction path
            // below runs instead. The owner tests in single player; a world that will not
            // load is worse than a world without streams.
            s_catLevelRadiusHint = s_minR + 0.5 * (s_maxR - s_minR);
            int[] basin = null; double[] catchKm2 = null;
            int[] outletOf = null;
            if (CatchmentFill)
            {
                try { CatchmentPass(filled, out basin, out catchKm2, out outletOf); }
                catch (Exception e)
                {
                    basin = null; catchKm2 = null; outletOf = null;
                    CatchmentFill = false;
                    FathomLog.Line("lakes: catchment pass failed (" + e.Message
                        + ") -- falling back to the fill fraction knob.");
                }
            }

            CatReset();
            for (int s = 0; s < n; s++)
            {
                if (seen[s] || !(filled[s] - s_ground[s] > 1e-4f)) continue;
                int sp = 0, mc = 0;
                stack[sp++] = s; seen[s] = true;
                float spill = float.MinValue, floor = float.MaxValue;
                int deepCell = s;
                while (sp > 0)
                {
                    int c = stack[--sp];
                    member[mc++] = c;
                    if (filled[c] > spill)   spill = filled[c];
                    if (s_ground[c] < floor) { floor = s_ground[c]; deepCell = c; }
                    int cnt = Neighbours(c, nb);
                    for (int j = 0; j < cnt; j++)
                    {
                        int m = nb[j];
                        if (seen[m] || !(filled[m] - s_ground[m] > 1e-4f)) continue;
                        seen[m] = true; stack[sp++] = m;
                    }
                }

                bool overflow = false;
                double catchment = 0.0;
                double level;
                if (basin != null && basin[s] > 0)
                {
                    catchment = catchKm2[basin[s]];
                    level = LevelForArea(member, mc, floor, spill,
                                         catchment * PrecipEvapRatio, out overflow);
                }
                else
                {
                    level = floor + FillFraction * (spill - floor);
                }
                if (overflow) s_overflowCount++;
                bool any = false;
                // Centroid is summed as a DIRECTION, not as lat/lon: averaging longitudes
                // breaks across the +/-180 seam and would put a lake on the wrong side of
                // the planet. Summing unit vectors has no seam.
                Vector3D cen = Vector3D.Zero;
                double areaM2 = 0.0; int wetCells = 0;
                double dLat = level * Math.PI / H;          // metres per cell in latitude
                for (int j = 0; j < mc; j++)
                {
                    int c = member[j];
                    // EVERY member, before the wet test. This cell is inside this basin and this
                    // is the level standing water reaches in it. Whether this particular cell's
                    // single ground sample is above or below that level is a question about the
                    // SAMPLE, not about the basin.
                    s_basinLevel[c] = (float)level;
                    if (s_ground[c] <= level)
                    {
                        s_level[c] = (float)level; s_lakeIds[c] = lakes; any = true;
                        double cosLat = Math.Cos(LatOf(c));
                        wet += cosLat;
                        cen += DirOf(c);
                        areaM2 += dLat * (level * (2.0 * Math.PI / W) * cosLat);
                        wetCells++;
                    }
                }
                if (any)
                {
                    fullAreas.Add(areaM2 * 1e-6);
                    lakes++;
                    double cl = cen.Length();
                    if (cl > 1e-9)
                    {
                        cen /= cl;
                        double cLat = Math.Asin(MathHelper.Clamp(cen.Y, -1.0, 1.0));
                        double cLon = Math.Atan2(cen.Z, cen.X);
                        int oc = (outletOf != null && basin != null && basin[s] > 0)
                                 ? outletOf[basin[s]] : -1;
                        CatOffer(areaM2 * 1e-6, cLat, cLon, level, level - floor, wetCells,
                                 LatOf(deepCell), LonOf(deepCell),
                                 oc >= 0 ? LatOf(oc) : cLat, oc >= 0 ? LonOf(oc) : cLon,
                                 overflow, overflow ? 0.0 : (spill - level), catchment);
                    }
                }
            }

            s_lakeCount = lakes; s_lakeAreas = fullAreas.ToArray(); s_prepared = null;
            s_waterFrac = tot > 0.0 ? wet / tot : 0.0;
            s_phase = Phase.Ready;
            s_note = lakes + " lakes, " + (s_waterFrac * 100.0).ToString("0.0") + "% of the surface";
            FathomLog.Line("lakes: " + s_note + " ("
                + (CatchmentFill
                   ? ("catchment fill, P_eff/E " + PrecipEvapRatio.ToString("0.000")
                      + ", " + s_overflowCount + " OVERFLOWING")
                   : ("fill fraction " + FillFraction.ToString("0.00") + ", nothing can overflow"))
                + ", grid " + W + "x" + H + ", terrain " + s_minR.ToString("0") + ".."
                + s_maxR.ToString("0") + " m).");

            // THE CATALOGUE GOES TO THE LOG BECAUSE THE LOG IS THE ONLY CHANNEL THIS MOD HAS.
            // There is no chat command, no notification and no GPS call anywhere in Fathom, and
            // adding one is new whitelist surface that has not been probed. The log is already
            // proven, costs nothing, and the owner can read it himself at
            // %AppData%\SpaceEngineers\Storage\HopelessFathom_HopelessFathom\Fathom.log
            if (s_catCount > 0)
            {
                // Print biggest first. Selection sort over at most 24 entries, which is cheaper
                // to read than to be clever about and runs once per world load.
                int[] order = new int[s_catCount];
                bool[] used = new bool[s_catCount];
                for (int r = 0; r < s_catCount; r++)
                {
                    int pick = -1; double bestA = -1.0;
                    for (int i = 0; i < s_catCount; i++)
                        if (!used[i] && s_catArea[i] > bestA) { bestA = s_catArea[i]; pick = i; }
                    used[pick] = true; order[r] = pick;
                }
                double cellKm = (s_maxR * (2.0 * Math.PI / W)) * 1e-3;
                FathomLog.Line("lakes: the " + s_catCount + " largest, biggest first. A grid cell is "
                    + cellKm.ToString("0.0") + " km, so anything under about "
                    + (cellKm * cellKm).ToString("0") + " km2 is ONE CELL and its shape is the "
                    + "grid's, not the terrain's.", true);
                for (int r = 0; r < s_catCount; r++)
                {
                    int i = order[r];
                    // THE POSITION PRINTED IS THE DEEPEST CELL, NOT THE CENTROID.
                    // The centroid is printed beside it only when the two disagree, which is
                    // the polar-ring case and is worth being able to see rather than hiding.
                    double dLatD = CatDeepLatDeg(i), dLonD = CatDeepLonDeg(i);
                    double cLatD = CatLatDeg(i),     cLonD = CatLonDeg(i);
                    bool apart = Math.Abs(dLatD - cLatD) > 3.0;
                    FathomLog.Line("  lake " + (r + 1).ToString("00")
                        + "  lat " + dLatD.ToString("0.00")
                        + "  lon " + dLonD.ToString("0.00")
                        + "  " + s_catArea[i].ToString("0.0") + " km2 (" + s_catCells[i] + " cells)"
                        + "  deepest " + s_catDepth[i].ToString("0") + " m"
                        + "  surface r=" + s_catLevel[i].ToString("0") + " m"
                        + (s_catCatchKm2[i] > 0.0
                           ? ("  catchment " + s_catCatchKm2[i].ToString("0") + " km2") : "")
                        + (s_catOverflow[i]
                           ? "  *** OVERFLOWING ***"
                           : ("  freeboard " + s_catFreeboard[i].ToString("0") + " m"))
                        + (apart
                           ? ("   [centroid " + cLatD.ToString("0.0") + "/" + cLonD.ToString("0.0")
                              + " is outside the water -- a ring around a pole]") : ""), true);
                }
            }
        }

        static double LatOf(int i) { int y = i / W; return Math.PI * 0.5 - ((y + 0.5) / H) * Math.PI; }

        // ---- the lookup ----------------------------------------------------------------------

        /// <summary>
        /// The water radius in this direction, or NaN where there is no lake.
        ///
        /// A cell is 1.4 degrees across, which is about 1.5 km on this planet, so the cell a
        /// shoreline falls in is part wet and part dry. This deliberately takes the HIGHEST level
        /// among the cell and its neighbours rather than only its own: it errs by extending a lake
        /// slightly past the grid, and the terrain then cuts the shoreline exactly. Erring the
        /// other way would leave a visible gap of dry ground around every lake at grid resolution.
        /// </summary>
        public static double LevelAt(Vector3D dirFromCentre)
        {
            if (s_phase != Phase.Ready || s_level == null) return double.NaN;
            if (s_man != null) return ManLevel(dirFromCentre, true);
            int i = IndexOf(dirFromCentre);
            float best = float.NaN;
            if (!float.IsNaN(s_level[i])) best = s_level[i];
            int[] nb = new int[8];
            int cnt = Neighbours(i, nb);
            for (int j = 0; j < cnt; j++)
            {
                float v = s_level[nb[j]];
                if (float.IsNaN(v)) continue;
                if (float.IsNaN(best) || v > best) best = v;
            }
            return float.IsNaN(best) ? double.NaN : (double)best;
        }

        /// <summary>Set false to restore `LevelAt`'s max-over-nine rule everywhere, in one line.</summary>
        public static bool OwnCellFirst = true;

        /// <summary>
        /// *** THE LEVEL THAT BELONGS TO THIS DIRECTION. USE THIS, NOT `LevelAt`. ***
        ///
        /// Measured in the owner's world, 2026-10-10, standing in a gorge:
        ///
        ///     seaR=62277  eyeR=62304  lvlSrc=2   nearest=#3 85.2km2 lvl 61605
        ///
        /// The surface was bound 672 m above the nearest real lake and drawn as a sheet across
        /// the sky. `LevelAt` is why: it takes the HIGHEST level among the cell and its eight
        /// neighbours. At this radius a cell is `62277 * 2pi / 256` = **1,529 m**, so that is a
        /// 1.5 km-radius MAXIMUM FILTER over a field whose basins differ by hundreds of metres.
        /// Its own comment defends it -- *"it errs by extending a lake slightly past the grid, and
        /// the terrain then cuts the shoreline exactly"* -- and every word holds while the planet
        /// has ONE sea. This one has 134 basins. The filter reaches across a ridge, takes the
        /// higher basin, and the terrain cannot cut a shoreline 672 m above the ground: every cell
        /// reads wet instead. 12,132 of 16,512 vertices, standing on dry rock.
        ///
        /// *** THE RULE. *** The cell's OWN level, which is the depression fill's own answer about
        /// this cell. Only where that cell is dry does an adjacent lake extend into it, and then
        /// the LOWEST adjacent one, never the highest.
        ///
        /// Lowest is not a softer version of highest, it is the opposite error on purpose. The
        /// anti-gap job survives: at a true shoreline the adjacent lake sits just below the local
        /// ground, so extending it still fills the half-wet cell and the terrain still cuts it.
        /// What cannot happen any more is a basin from over a ridge painting water up a hillside,
        /// because the lowest neighbour is the one the ground is most likely to actually be under.
        ///
        /// `nb8` must be at least 8 long; a shorter one answers the own cell alone rather than
        /// throwing, because this runs inside the draw path.
        /// </summary>
        public static double LevelHere(Vector3D dirFromCentre, int[] nb8)
        {
            if (s_phase != Phase.Ready || s_level == null) return double.NaN;
            if (s_man != null) return ManLevel(dirFromCentre, true);
            if (!OwnCellFirst) return LevelAtInto(dirFromCentre, nb8);

            int i = IndexOf(dirFromCentre);
            float own = s_level[i];
            if (!float.IsNaN(own)) return own;                 // this cell is in a filled basin
            if (nb8 == null || nb8.Length < 8) return double.NaN;

            // Dry cell: let the LOWEST adjacent lake reach in, and let the terrain cut it.
            float low = float.NaN;
            int cnt = Neighbours(i, nb8);
            for (int j = 0; j < cnt; j++)
            {
                float v = s_level[nb8[j]];
                if (float.IsNaN(v)) continue;
                if (float.IsNaN(low) || v < low) low = v;
            }
            return float.IsNaN(low) ? double.NaN : (double)low;
        }

        /// <summary>The own cell's level alone, for diagnostics -- NaN where this cell is dry.</summary>
        public static double LevelAtOwn(Vector3D dirFromCentre)
        {
            if (s_phase != Phase.Ready || s_level == null) return double.NaN;
            if (s_man != null) return ManLevel(dirFromCentre, false);
            float v = s_level[IndexOf(dirFromCentre)];
            return float.IsNaN(v) ? double.NaN : (double)v;
        }

        /// <summary>
        /// `LevelAt` WITHOUT THE ALLOCATION. Identical answer -- the body is the same lines with
        /// the caller's scratch array in place of `new int[8]`.
        ///
        /// It exists because `PlanetWater` now asks this question 5,504 times per grid rebuild
        /// instead of once per frame, and `new int[8]` on that loop is 5,504 garbage objects a
        /// rebuild. `LevelAt` is left exactly as it was for the one-shot callers (`DepthAt`,
        /// `UseLakeAt`), so nothing that works today changes shape.
        ///
        /// `nb8` must be at least 8 long. A shorter one answers NaN rather than throwing, because
        /// this runs inside the draw path.
        /// </summary>
        /// <summary>
        /// *** THE LEVEL FOR A PHYSICAL TEST: fog, buoyancy, sediment. ***
        ///
        /// Own cell's water level if it is wet; otherwise the level of the BASIN this cell belongs
        /// to; otherwise NaN, meaning this cell is in no basin at all and there is genuinely no
        /// standing water here.
        ///
        /// It returns a LEVEL and never a verdict. The caller still decides wet or dry from the
        /// point's own ground and its own radius -- `Hydro.IsWetOrFlooded` -- which is the only
        /// thing that knows the terrain at better than 1.6 km.
        /// </summary>
        public static double LevelForPhysics(Vector3D dirFromCentre)
        {
            if (s_phase != Phase.Ready || s_level == null) return double.NaN;
            if (s_man != null) return ManLevel(dirFromCentre, true);
            int i = IndexOf(dirFromCentre);
            float own = s_level[i];
            if (!float.IsNaN(own)) return own;
            if (s_basinLevel == null) return double.NaN;
            float b = s_basinLevel[i];
            if (float.IsNaN(b)) return double.NaN;
            BasinRescues++;
            return b;
        }

        public static double LevelAtInto(Vector3D dirFromCentre, int[] nb8)
        {
            if (s_phase != Phase.Ready || s_level == null) return double.NaN;
            if (s_man != null) return ManLevel(dirFromCentre, true);
            if (nb8 == null || nb8.Length < 8) return double.NaN;
            int i = IndexOf(dirFromCentre);
            float best = float.NaN;
            if (!float.IsNaN(s_level[i])) best = s_level[i];
            int cnt = Neighbours(i, nb8);
            for (int j = 0; j < cnt; j++)
            {
                float v = s_level[nb8[j]];
                if (float.IsNaN(v)) continue;
                if (float.IsNaN(best) || v > best) best = v;
            }
            return float.IsNaN(best) ? double.NaN : (double)best;
        }

        /// <summary>
        /// The level of the NEAREST lake within `maxRings` grid cells, or NaN if there is none.
        ///
        /// *** THIS EXISTS BECAUSE THE FIRST VERSION CULLED THE SEA FROM UNDER THE PLAYER. ***
        ///
        /// `Draw` asked only "is there a lake directly under the camera", and returned if not.
        /// 13.1% of this planet is water, so the camera is over dry ground 86.9% OF THE TIME --
        /// and the moment a jetpack carried the player off a lake, every lake on screen vanished
        /// at once. The owner found it in about a minute: "the LOD problem occurs when flying with
        /// a jet pack ... we probably don't need to cull the water."
        ///
        /// He is right, and the cull was never justified. The patch is centred on the camera and
        /// reaches to the horizon; whether the camera's own column happens to be wet says nothing
        /// about whether there is water IN VIEW. The terrain already removes water wherever the
        /// ground stands above the level, so drawing from a nearby lake's level costs nothing and
        /// shows the lake you are flying towards.
        ///
        /// Searched as expanding square rings so the first hit is the nearest, in cells.
        /// </summary>
        public static double NearestLevel(Vector3D dirFromCentre, int maxRings)
        {
            if (s_phase != Phase.Ready || s_level == null) return double.NaN;
            if (s_man != null)
            {
                // rings in this grid's cells -> rings in the manifest's lake mask
                double r0 = s_man.NearestRadius(Vector3D.Normalize(dirFromCentre), Math.Max(1, Math.Min(256, maxRings * s_man.LakeW / W)));
                return double.IsNaN(r0) ? double.NaN : r0 * s_manScale;
            }
            int i0 = IndexOf(dirFromCentre);
            float own = s_level[i0];
            if (!float.IsNaN(own)) return own;

            int y0 = i0 / W, x0 = i0 - y0 * W;
            if (maxRings < 1) maxRings = 1;
            if (maxRings > W / 2) maxRings = W / 2;

            for (int r = 1; r <= maxRings; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    int y = y0 + dy;
                    if (y < 0 || y >= H) continue;          // past a pole: the wrap is handled by
                    int step = (dy == -r || dy == r) ? 1 : 2 * r;   // Neighbours, not needed here
                    for (int dx = -r; dx <= r; dx += step)
                    {
                        int x = x0 + dx;
                        x %= W; if (x < 0) x += W;
                        float v = s_level[y * W + x];
                        if (!float.IsNaN(v)) return v;
                    }
                }
            }
            return double.NaN;
        }

        /// <summary>Angular size of one grid cell, in metres at a given radius. Lets the caller
        /// turn a reach in metres into a ring count for NearestLevel.</summary>
        public static double CellMetres(double radius) { return radius * (2.0 * Math.PI / W); }

        /// <summary>Ground radius this solver measured in a direction; NaN before it has sampled.</summary>
        public static double GroundAt(Vector3D dirFromCentre)
        {
            if (s_ground == null || s_phase == Phase.Idle) return double.NaN;
            return s_ground[IndexOf(dirFromCentre)];
        }

        public static string Report()
        {
            if (s_phase == Phase.Sampling)
                return "lakes: sampling " + s_cursor + "/" + (W * H);
            return "lakes: " + s_phase + " -- " + s_note
                 + " | solve " + SolveMs + " ms (worst " + WorstSolveMs + "), solves " + SolvesRun
                 + ", samples reused " + SamplesReused + ", planets cached " + s_samples.Count
                 + " | basin rescues " + BasinRescues
                 + " (points answered from the basin level because their own 1.6 km cell sampled dry)"
                 + (s_man != null ? " | manifest level asks " + ManifestAsks : " | own basin search (" + WaterManifest.LastNote + ")");
        }
    }
}
