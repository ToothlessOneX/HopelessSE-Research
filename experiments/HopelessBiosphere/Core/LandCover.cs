// LandCover (v0.41.0, owner 2026-11-02: "I want tropical rainforest the deciduous forest boreal forest savanna and chaparral to exist";
// "Biomes use many different ground materials in real life. One per biome would make it look generic."): the land biome of a place from
// HOPELESS WATER'S climate (one climate for all plugins: Water's manifest v6 CLIM + PREC, read, never changed), and the ground material
// of the place from that biome's mix (Data/landcover.csv). Pure code: no game types; safe on the game's voxel worker threads (no
// allocation, no locks after Load).
// - Biome: Whittaker's chart (Core/WhittakerTable.cs, the same rule as biome/biome_map.py) on the mean annual temperature at the place's
//   own height (Water's lapse rate) and the yearly rain; Koppen 1936 on top: warmest month under 10 C tundra, under 0 C perpetual frost
//   (Water's ice: the game's ground is kept). Temperate grassland under 30 cm/yr is cold desert (GAME CHOICE limit).
// - Edges: the climate grid is ~0.18 deg (about 190 m on EarthLike); it is read bilinearly and moved by a 600 m noise (+-0.8 C, +-12 % rain,
//   GAME CHOICE) so a biome's edge is a ragged line, not grid steps.
// - Patches: each material of a mix covers its share of the ground (the weights), in patches of its patch_m size: two octaves of value
//   noise mapped through their own measured distribution, so a 30 % weight is ~30 % of the ground.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace HopelessBiosphere.Core
{
    sealed class ClimateGrid
    {
        public int W, H; public float Lapse; public float[] Mean, Elev, Rain, Warm;   // Water's manifest: C, m over its R, m/yr, C (warmest month)
        public bool Ok { get { return W > 0 && H > 0 && Mean != null && Elev != null && Rain != null && Warm != null && Rain.Length == W * H && Mean.Length == W * H; } }

        /// <summary>Bilinear sample at a unit direction (Water's lat/lon: lat asin(y), lon atan2(x, -z); cells centred) of the mean and warmest
        /// month at height surfM (m over Water's R, the lapse rate from the cell's own height) and the rain (m/yr).</summary>
        public void At(double x, double y, double z, double surfM, out double meanC, out double warmC, out double rainM)
        {
            double lat = Math.Asin(Math.Max(-1, Math.Min(1, y))), lon = Math.Atan2(x, -z);
            double fy = (0.5 - lat / Math.PI) * H - 0.5, fx = (lon + Math.PI) / (2 * Math.PI) * W - 0.5;
            int j0 = (int)Math.Floor(fy), i0 = (int)Math.Floor(fx); double ty = fy - j0, tx = fx - i0;
            meanC = warmC = rainM = 0;
            for (int b = 0; b < 2; b++)
            {
                int j = Math.Max(0, Math.Min(H - 1, j0 + b)); double wy = b == 0 ? 1 - ty : ty;
                for (int a = 0; a < 2; a++)
                {
                    int i = i0 + a; if (i < 0) i += W; else if (i >= W) i -= W;   // longitude wraps
                    double w = wy * (a == 0 ? 1 - tx : tx); int q = j * W + i;
                    double drop = Lapse * (surfM - Elev[q]);
                    meanC += w * (Mean[q] - drop); warmC += w * (Warm[q] - drop); rainM += w * Rain[q];
                }
            }
        }
    }

    static class LandCover
    {
        // biomes 0..8 = Whittaker (biome_map.py order); 9 cold desert (dry temperate grassland); Frost = keep the game's ground
        internal const int Tundra = 0, Boreal = 1, Deciduous = 2, TemperateRain = 3, TropicalRain = 4, Savanna = 5, Desert = 6, Grassland = 7, Shrubland = 8, ColdDesert = 9, Frost = 10, Count = 10;
        internal static readonly string[] Names = { "tundra", "boreal", "deciduous", "temperate_rain", "tropical_rain", "savanna", "desert", "grassland", "shrubland", "cold_desert" };
        internal const double ColdDesertRainM = 0.30, EdgeNoiseM = 600, EdgeTempC = 0.8, EdgeRainFrac = 0.12;   // GAME CHOICE (see the header)

        /// <summary>One mix: material slots (into Materials) and the cumulative share at which each ends; patch size per material.</summary>
        internal sealed class Mix { public int[] Slot; public double[] Upto; public double[] PatchM; }
        internal static Mix[] Mixes = new Mix[Count];
        internal static string[] Materials = new string[0];   // the distinct voxel material names the mixes use (slot order)
        /// <summary>Our own ground materials (Data/HopelessBiosphere_VoxelMaterials.template.sbc, v0.43.0) and the game material each stands in for
        /// when it is not loaded: the same ground textures, without our foliage cards and plants.</summary>
        internal static readonly System.Collections.Generic.Dictionary<string, string> Fallback = new System.Collections.Generic.Dictionary<string, string>
        {
            { "HS_SavannaLong", "Grass_old" },        // long-grass savanna under the trees: Themeda, Hyparrhenia, Hyperthelia, Panicum... cards
            { "HS_SavannaShort", "Grass_old bare" },  // short-grass plains: Sporobolus, Digitaria, Harpachne, A. greenwayi... cards; no trees
            { "HS_BorealFloor", "Woods_grass" },      // v0.44.0 boreal moss floor: horsetail, cloudberry... cards; our spruce/birch/aspen/poplar/tamarack
            { "HS_BorealMeadow", "Grass" },
            { "HS_DeciduousFloor", "Woods_grass" },   // v0.45.0 deciduous leaf litter: fern and sedge cards; our NETN maples, oaks, pine, hemlock...
            { "HS_DeciduousHerb", "Grass" },
            { "HS_TropicalFloor", "Woods_grass" },    // v0.46.0 rain forest litter: palm seedling and fern cards; our BCI trees and palms
            { "HS_TundraShrub", "Woods_grass bare" }, // v0.52.0 moist shrub/tussock tundra (moss): cottongrass, sedge, blueberry, Labrador tea, lingonberry cards; dwarf birch, willows
            { "HS_TundraHeath", "Grass_old bare" },   // v0.52.0 dry dwarf-shrub heath: mountain avens, heather, crowberry, net-leaf willow, lichen cards
            { "HS_SageSteppe", "Grass_old bare" },  // v0.51.0 sagebrush steppe: cheatgrass, bluegrass, needle-and-thread, wheatgrass, ricegrass, balsamroot cards
            { "HS_SaltDesert", "DustyRocks3" },     // v0.51.0 salt desert: greasewood, shadscale, winterfat; sparse cheatgrass and ricegrass cards
            { "HS_PrairieUpland", "Grass_02" },       // v0.50.0 mixed-grass upland: little bluestem, threadleaf sedge, needle-and-thread, grama cards; prairie shrubs
            { "HS_PrairieSwale", "Grass_02" },        // v0.50.0 swales and flats: bluegrass, western wheatgrass, green needlegrass, scurfpea, sagewort cards
            { "HS_DesertScrub", "DustyRocks" },       // v0.49.0 creosote scrub: galleta, brome, needlegrass, globemallow cards; our JOTR shrubs, Joshua trees, yuccas, cacti
            { "HS_DesertWash", "PertamSand" },        // v0.49.0 desert washes: our palo verde, desert willow, mesquite, smoke tree, catclaw
            { "HS_ChaparralFloor", "Grass_old" },     // v0.48.0 chaparral shrub stands: sparse grass and yucca cards; our SAMO chamise, ceanothus, sumac, oaks...
            { "HS_ChaparralGrass", "Grass_old" },     // v0.48.0 chaparral openings: wild oat, ripgut brome, melic and mustard cards
            { "HS_TemperateFloor", "Woods_grass" },   // v0.47.0 temperate rain forest moss floor: oxalis, deer fern, sword fern cards; our NCCN spruce/hemlock/cedar...
            { "HS_TemperateHerb", "Grass" },          // v0.47.0 temperate rain forest fern layer: dense sword fern, deer fern, oxalis, woodrush cards
            { "HS_TropicalHerb", "Grass" },           // v0.46.0 rain forest herb patches: dense palm seedling and fern cards          // v0.45.0 deciduous herb layer and gaps: ferns, sedge, wildrye, buttercup, dandelion, dock           // v0.44.0 boreal openings: bluejoint, cotton-grass cards; willow/alder thickets
        };

        /// <summary>Reads Data/landcover.csv (mix,material,weight,patch_m,source; '#' lines are notes). Returns a problem or null.</summary>
        internal static string Load(string csv)
        {
            var mats = new List<string>(); var rows = new List<string[]>[Count]; for (int i = 0; i < Count; i++) rows[i] = new List<string[]>();
            foreach (var raw in csv.Split('\n'))
            {
                var line = raw.Trim(); if (line.Length == 0 || line[0] == '#' || line.StartsWith("mix,")) continue;
                var f = line.Split(','); if (f.Length < 4) return "landcover.csv: short line: " + line;
                int k = Array.IndexOf(Names, f[0].Trim()); if (k < 0) return "landcover.csv: unknown mix " + f[0];
                rows[k].Add(f);
            }
            var mixes = new Mix[Count];
            for (int k = 0; k < Count; k++)
            {
                if (rows[k].Count == 0) return "landcover.csv: no materials for " + Names[k];
                double sum = 0; foreach (var f in rows[k]) sum += double.Parse(f[2], CultureInfo.InvariantCulture);
                var m = new Mix { Slot = new int[rows[k].Count], Upto = new double[rows[k].Count], PatchM = new double[rows[k].Count] }; double acc = 0;
                for (int i = 0; i < rows[k].Count; i++)
                {
                    var f = rows[k][i]; string name = f[1].Trim(); int s = mats.IndexOf(name); if (s < 0) { s = mats.Count; mats.Add(name); }
                    acc += double.Parse(f[2], CultureInfo.InvariantCulture) / sum;
                    m.Slot[i] = s; m.Upto[i] = i == rows[k].Count - 1 ? 1.0 : acc; m.PatchM[i] = Math.Max(1, double.Parse(f[3], CultureInfo.InvariantCulture));
                }
                mixes[k] = m;
            }
            Mixes = mixes; Materials = mats.ToArray(); return null;
        }

        /// <summary>The biome (0..9) or Frost from the climate at the place.</summary>
        internal static int Biome(double meanC, double warmC, double rainM)
        {
            if (warmC < 0) return Frost;
            if (warmC < 10) return Tundra;
            double fi = (meanC - WhittakerTable.T0) / WhittakerTable.DT, fj = rainM * 100 / WhittakerTable.DP;
            int i = (int)Math.Round(Math.Max(0, Math.Min(WhittakerTable.NT - 1, fi))), j = (int)Math.Round(Math.Max(0, Math.Min(WhittakerTable.NP - 1, fj)));
            int b = WhittakerTable.Cells[i * WhittakerTable.NP + j];
            if (b == Grassland && rainM < ColdDesertRainM) return ColdDesert;
            return b;
        }

        /// <summary>The biome at a point p (metres from the planet's centre; d its unit direction), with the edge noise.</summary>
        internal static int BiomeAt(ClimateGrid g, double px, double py, double pz, double surfM)
        {
            double r = Math.Sqrt(px * px + py * py + pz * pz); if (r <= 0) return Frost;
            double mean, warm, rain; g.At(px / r, py / r, pz / r, surfM, out mean, out warm, out rain);
            double n1 = Noise(px / EdgeNoiseM, py / EdgeNoiseM, pz / EdgeNoiseM, 101) * 2 - 1;   // v0.42.2: one noise moves both (speed, L8)
            return Biome(mean + EdgeTempC * n1, warm + EdgeTempC * n1, rain * (1 + EdgeRainFrac * n1));
        }

        /// <summary>The material slot for a point in a biome's mix. The patches of each material are its own size: the place takes the first
        /// material (in the mix's order) whose own noise, mapped to a share, falls under that material's share of what is left.</summary>
        /// <summary>v0.53.1 (/bio goto): a climate-grid cell's unit direction (Water's lat/lon, cell centre) and its biome at the cell's own
        /// height; k, shift, r: Water's model to the game's radius (LandView). Pure: the plugin's search and Tests/BiomeGoCheck use the same.</summary>
        internal static int CellBiome(ClimateGrid g, int cell, double k, double shift, double r, out double dx, out double dy, out double dz)
        {
            int j = cell / g.W, i = cell % g.W;
            double lat = (0.5 - (j + 0.5) / g.H) * Math.PI, lon = (i + 0.5) / g.W * 2 * Math.PI - Math.PI;
            dx = Math.Cos(lat) * Math.Sin(lon); dy = Math.Sin(lat); dz = -Math.Cos(lat) * Math.Cos(lon);
            double h = g.Elev[cell], gr = k * (r + h) + shift;
            return BiomeAt(g, dx * gr, dy * gr, dz * gr, h);
        }

        internal static int Pick(int biome, double px, double py, double pz)
        {
            var m = Mixes[biome]; double prev = 0;
            for (int i = 0; i < m.Slot.Length - 1; i++)
            {
                double share = (m.Upto[i] - prev) / (1 - prev);           // this material's share of the ground the earlier ones left
                double s = m.PatchM[i]; int seed = 7 + 31 * biome + i;
                double u = Uniform(Noise(px / s, py / s, pz / s, seed));   // v0.42.2: one octave (speed, L8; measured 447 -> see L8)
                if (u < share) return m.Slot[i];
                prev = m.Upto[i];
            }
            return m.Slot[m.Slot.Length - 1];
        }

        // ---- noise: 3D value noise (hash of the lattice corners, smoothstep blend); value 0..1
        internal static double Noise(double x, double y, double z, int seed)
        {
            long ix = (long)x, iy = (long)y, iz = (long)z; if (x < ix) ix--; if (y < iy) iy--; if (z < iz) iz--;   // floor without Math.Floor (speed)
            double tx = x - ix, ty = y - iy, tz = z - iz; tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty); tz = tz * tz * (3 - 2 * tz);
            double c000 = H(ix, iy, iz, seed), c100 = H(ix + 1, iy, iz, seed), c010 = H(ix, iy + 1, iz, seed), c110 = H(ix + 1, iy + 1, iz, seed);
            double c001 = H(ix, iy, iz + 1, seed), c101 = H(ix + 1, iy, iz + 1, seed), c011 = H(ix, iy + 1, iz + 1, seed), c111 = H(ix + 1, iy + 1, iz + 1, seed);
            double a = c000 + (c100 - c000) * tx, b = c010 + (c110 - c010) * tx, c = c001 + (c101 - c001) * tx, d = c011 + (c111 - c011) * tx;
            double e = a + (b - a) * ty, f = c + (d - c) * ty; return e + (f - e) * tz;
        }
        static double H(long x, long y, long z, int seed)
        {
            uint h = (uint)x * 0x8DA6B343u ^ (uint)y * 0xD8163841u ^ (uint)z * 0xCB1AB31Fu ^ (uint)seed * 0x9E3779B1u;   // v0.42.2: 32-bit (murmur3 fmix32)
            h ^= h >> 16; h *= 0x85EBCA6Bu; h ^= h >> 13; h *= 0xC2B2AE35u; h ^= h >> 16;
            return h * (1.0 / 4294967296.0);
        }

        // The noise is not uniform (it bunches near 0.5): its measured distribution (quantiles) maps it to a uniform share.
        static readonly double[] Q = MeasureQuantiles();
        static double[] MeasureQuantiles()
        {
            const int N = 65536; var v = new double[N];
            for (int k = 0; k < N; k++)
            {
                double x = H(k, 1, 2, 3) * 997, y = H(k, 4, 5, 6) * 997, z = H(k, 7, 8, 9) * 997;
                v[k] = Noise(x, y, z, 11);
            }
            Array.Sort(v); var q = new double[257]; for (int i = 0; i <= 256; i++) q[i] = v[Math.Min(N - 1, i * (N - 1) / 256)];
            return q;
        }
        // v0.42.2: an O(1) table from the noise value (0..1, 1024 bins) to its share, made from the quantiles once (speed, L8)
        static readonly float[] U = MakeU();
        static float[] MakeU()
        {
            var u = new float[1025];
            for (int b = 0; b <= 1024; b++)
            {
                double n = b / 1024.0; if (n <= Q[0]) { u[b] = 0; continue; } if (n >= Q[256]) { u[b] = 1; continue; }
                int lo = 0, hi = 256; while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (Q[mid] <= n) lo = mid; else hi = mid; }
                u[b] = (float)((lo + (n - Q[lo]) / Math.Max(1e-12, Q[hi] - Q[lo])) / 256);
            }
            return u;
        }
        internal static double Uniform(double n)
        {
            double f = n * 1024; if (f <= 0) return U[0]; if (f >= 1024) return U[1024];
            int b = (int)f; double t = f - b; return U[b] + (U[b + 1] - U[b]) * t;
        }
    }
}
