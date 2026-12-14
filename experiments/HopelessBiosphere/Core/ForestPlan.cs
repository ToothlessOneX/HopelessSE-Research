// ForestPlan (v0.42.0): which of the game's EarthLike tree densities a land biome gets. The game places trees and bushes by the value of
// its "biome" map (the planet's _mat.png GREEN channel, MyPlanetMaterialProvider.m_biomeMap, measured in the IL 2026-11-02) and the
// ground material (EarthLike EnvironmentItems, PlanetGeneratorDefinitions.sbc): 85 no trees (bushes, snow items), 113 forest edge
// (trees 0.3), 141 forest, 198 dense forest. Keen's map has forests where Keen painted them; ours follows the climate's biome.
// GAME CHOICE (the game has only these four steps): rain forests dense, boreal and deciduous forest, savanna and chaparral the open
// "forest edge" (scattered trees), tundra, grassland, deserts and perpetual frost none (no tree grows where the warmest month is under
// 10 C: Koppen 1936). Water keeps Keen's value. The ground material there stays the game's (snow and ice are Water's); only trees go.
namespace HopelessBiosphere.Core
{
    static class ForestPlan
    {
        internal const byte None = 85, Edge = 113, Forest = 141, Dense = 198;
        /// <summary>v0.43.0: true when our savanna plants are loaded (Game/LandItems.cs). The savanna's trees then come from our own items on our
        /// own ground (HS_SavannaLong), so the savanna gets no Keen trees: "no trees" (85), where Keen's rules give nothing on Soil or DustyRocks3.</summary>
        internal static bool OwnSavanna;
        /// <summary>v0.44.0: the same for the boreal forest (our boreal trees on HS_BorealFloor / HS_BorealMeadow).</summary>
        internal static bool OwnBoreal;
        /// <summary>v0.45.0: true when our deciduous plants are loaded (Game/LandItems.cs); the deciduous forest's trees then come from our items.</summary>
        internal static bool OwnDeciduous;
        /// <summary>v0.46.0: true when our tropical rain forest plants are loaded (Game/LandItems.cs).</summary>
        internal static bool OwnTropical;
        /// <summary>v0.47.0: true when our temperate rain forest plants are loaded (Game/LandItems.cs).</summary>
        internal static bool OwnTemperate;
        /// <summary>v0.48.0: true when our chaparral plants are loaded (Game/LandItems.cs).</summary>
        internal static bool OwnChaparral;
        /// <summary>The values of Keen's map that are tree densities (and their blended edges): only these are replaced.</summary>
        internal static bool IsForestValue(byte v) { return v == 85 || v == 87 || v == 113 || v == 114 || v == 140 || v == 141 || v == 142 || v == 198; }

        internal static byte Value(int biome)
        {
            switch (biome)
            {
                case LandCover.TropicalRain: return OwnTropical ? None : Dense;
                case LandCover.TemperateRain: return OwnTemperate ? None : Dense;
                case LandCover.Boreal: return OwnBoreal ? None : Forest;
                case LandCover.Deciduous: return OwnDeciduous ? None : Forest;
                case LandCover.Savanna: return OwnSavanna ? None : Edge;
                case LandCover.Shrubland: return OwnChaparral ? None : Edge;
                default: return None;   // tundra, grassland, desert, cold desert, perpetual frost
            }
        }

        /// <summary>The unit direction (planet frame) of texcoord (u, v) in -1..1 on the game's cube face f. MEASURED 2026-11-02 with the
        /// game's own MyCubemapHelpers.CalculateSampleTexcoord (axis directions and their texcoord steps): 0 front -Z, 1 back +Z, 2 left +X,
        /// 3 right -X, 4 up +Y, 5 down -Y; texcoord = (u + 1) / 2, pixel x = texcoord.x * resolution.</summary>
        internal static void Dir(int f, double u, double v, out double x, out double y, out double z)
        {
            switch (f)
            {
                case 0: x = -u; y = -v; z = -1; break;
                case 1: x = u; y = -v; z = 1; break;
                case 2: x = 1; y = -v; z = -u; break;
                case 3: x = -1; y = -v; z = u; break;
                case 4: x = -u; y = 1; z = -v; break;
                default: x = u; y = -1; z = -v; break;
            }
            double l = System.Math.Sqrt(x * x + y * y + z * z); x /= l; y /= l; z /= l;
        }
    }
}
