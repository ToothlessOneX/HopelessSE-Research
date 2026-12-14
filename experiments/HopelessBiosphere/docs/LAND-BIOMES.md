# Land biomes (v0.41.0, 2026-11-02)

Dry ground on a planet with Hopeless Water's v6 climate takes the ground materials of its biome.

- **Climate:** Water's manifest (CLIM mean temperature with its lapse rate, PREC rain and warmest month), read by reflection, never changed. One climate for all plugins.
- **Biome:** Whittaker chart (Ricklefs 2008 via plotbiomes, MIT) as a table (`Core/WhittakerTable.cs`, made by `tools/whittaker_table.py`); Koppen: warmest month < 10 C tundra, < 0 C frost (the game's ground kept: ice is Water's). Temperate grassland under 30 cm/yr = cold desert (GAME CHOICE).
- **Ground:** `Data/landcover.csv`: per biome a mix of the game's own Earth materials, with shares and patch sizes (sources in the file; GAME CHOICE where none found).
- **Trees:** the game places EarthLike trees by ground material. Tundra, grassland and deserts use only tree-free materials, so the game's forest map puts no trees there. Forests keep tree materials. Our own trees for rain forests are a later step.
- **Kept as the game's:** cliffs steeper than 40 degrees, stone, snow, ice, and any planet without Water's v6 climate. Only EarthLike's soft surface materials (Grass, Grass_old, Woods_grass, Rocks_grass, Soil, Sand_02) are replaced.
- **Off:** `land.on = 0` in HopelessBiosphere.cfg.
- **Checks:** `Tests/LandCoverCheck.cs` (L1-L8, on `biome/earthlike_v7.hhyd`); preview `tools/render_landcover.py`.

## Tree map (v0.42.0)

- The game places trees by its tree map (`_mat.png` green channel, `m_biomeMap`) and the ground material. We rewrite that map in memory from the land biomes (`Game/ForestMap.cs`, `Core/ForestPlan.cs`): rain forests 198 (dense), boreal and deciduous 141 (forest), savanna and chaparral 113 (forest edge), tundra, grassland, deserts and perpetual frost 85 (no trees). Water keeps Keen's value.
- Made once per map on a worker thread from copies of the game's map and heightmap (about 6 s for EarthLike here), then written on the game thread; the environment sectors are closed so the game places its trees again.
- Face directions measured with the game's own `MyCubemapHelpers.CalculateSampleTexcoord` (ForestMapCheck F1).
- Off: `forest.on = 0` (Keen's tree map).

## Found: Water's seasonal swing is small over land

Water's warmest month is the mean plus a zonal half swing (North 1981 energy-balance model, 12 C at the pole). That is a sea-and-land mean. Over continents the real swing is larger, so on EarthLike few places have a cold year with a warm (>= 10 C) summer, and boreal forest is only 0.2 % of the land. Measured on EarthLike's v6 climate, land 45-60 deg: median warmest month 0.1 C, swing 9.3 C, ground 1.95 km above the sea. A continentality term would be a change to Water's climate (owner's decision).
