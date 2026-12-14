# HopelessBiosphere

Space Engineers Pulsar plugin by David Mulkey (Hopeless Engineering). It needs Hopeless Water (`projects/water`): it reads Water's sea
and lakes and gives everything under water a real sea floor and life. Current version: 0.23.1 (2026-11-02).

## What it does
- **Seabed materials:** every place under water gets one of our voxel materials (`Data/HopelessBiosphere_VoxelMaterials.template.sbc`):
  sea sand, seagrass, kelp reef (14 depth bands), coral reef (3 zones), deep ooze, beach, shingle, salt marsh, ice shore, subtidal rock,
  lake bed, lake rock. Ground textures are photo scans (ambientCG, CC0, `tools/make_scan_set.sh`) or our own (`tools/make_*.py`).
  The plan is `Core/SeabedPlan.cs` (depth, slope, water kind, temperature); the swap is a transpiler on the game's material lookup
  (`Game/SeabedSwap.cs`). No vanilla ground, grass or trees under water; land items placed before Water is found are rescanned.
- **3D life:** kelp, seagrass, corals, shells, lake plants, marsh grass, ice-shore boulders as environment items (`Game/KelpItems.cs`, `Mod/`).
- **Fish:** 298 species with FishBase data (`Data/fish_eco.csv`), models and a GPU swim wave (`Game/FishShader.cs`).
- **Food web:** a full Ecosim-type web per 1 km cell of every planet with water, from 10 published Ecopath models (`Core/EcoWeb.cs`,
  `Data/eco_templates.csv`, sources in `research/ecobase`), on the world clock, stored in SQLite (`Core/EcoStore.cs`). Wild fish near
  the camera come from the biomass of the cell you are in (`Game/FishWorld.cs`).
- **Probes:** `Game/Probe.cs`. A report every minute in `%AppData%\SpaceEngineers\HopelessBiosphere\HopelessBiosphere.log` and
  `HopelessBiosphere.probe.txt`; chat `/seabed probe [part]`. Other chat commands: `/seabed` (help), `/seabed goto <type>`, `/seabed fish ...`.

## Build
`G=<SpaceEngineers Bin64 with 0Harmony.dll> A=<.NET Framework 4.8 reference assemblies> sh build.sh [outdir]` (mono `mcs`). Game
binaries and Harmony are not in this repo. The DLL goes in Pulsar `Legacy/Local/HopelessBiosphere/`; `Mod/` (models, textures, data)
goes in `%AppData%\SpaceEngineers\HopelessBiosphere\Mod` (the plugin checks every file against `Mod/assets.txt` at start).

## Tests
`sh tools/run_tests.sh out` builds and runs the 11 suites (food web, store, save, fish, material plan and swap, crowd, probes).

## Folders
`Core/` game-free model code; `Game/` plugin code; `Data/` tables; `Mod/` run-time assets; `Tests/`; `tools/` (saved tools, each
says how to run it); `research/` sources and photo scans (ambientCG CC0); `preview/` and the habitat folders: rendered previews and work files.

Do not tidy `Game/TemplateStamp.cs`: the table is load-bearing.

## History (older notes, v0.1-v0.5)

Sea-floor surfaces for Space Engineers planets, on the same layer as grass: our own voxel materials with GPU foliage cards.

- `HS_Seagrass`: sand bottom with eelgrass cards (0.8 m), slope under 15 deg, 0.5 m down to the 11 % light depth (Duarte 1991; Kd setting).
- `HS_KelpReef`: rock with understory kelp cards (2.5 m), slope 15-60 deg, 2-30 m deep (giant kelp depth limit, Aquarium of the Pacific).
- `HS_SeabedSand`: bare sand on the rest of the soft bottom.

How it works (measured from the game code, 2026-10-31):
- Materials: Harmony prefix on `MyDefinitionManager.InitVoxelMaterials()` loads our sbc with the game's own `LoadVoxelMaterials`. Limit 256 materials (`MyLoadingTooManyVoxelMaterialsException`).
- Placement: postfix on the `MyPlanetMaterialProvider` constructor puts our rules first in every biome (first match wins; rules sort by `Index`).
  Ranges are converted with `ConvertToCosine`/`ConvertToSine`/`ConvertToCosineLongitude`, as `MyPlanetGeneratorDefinition.Init` does.
  Height is `(sampled - InnerRadius) / (OuterRadius - InnerRadius)`.
- Pixels from a planet's `CustomMaterialTable` skip all rules, so they keep vanilla material.
- Foliage cards sway with the air wind (`frame_.Foliage.wind_vec`), not a current. Tall giant kelp needs instanced models: next stage.

Settings: `HopelessBiosphere.cfg` (written with defaults on first start). `sea.<PlanetType>` is the sea surface as a fraction of the height range.

Build: `sh build.sh`. Checks: `Tests/Resolve.exe` (every game member and Harmony argument name), `Tests/PlanPreview.exe` + `tools/render_plan.py` (the plan on a real heightmap).
Cards: `tools/make_cards.py` (formats copied from vanilla Grass_01: 512 px, _cm DXT5, _ng BC7_UNORM, 10 mips).
Do not tidy `Game/TemplateStamp.cs`: the table is load-bearing.

## 3D kelp (v0.5.0)
- Kelp rock is three materials by depth band: `HS_KelpReef` (2-8 m), `HS_KelpReefMid` (8-16 m), `HS_KelpReefDeep` (16-40 m). Settings `kelp.mid`, `kelp.deep`, `kelp.density`.
- `Mod/` is loaded as one more mod context (prefix on `MyDefinitionManager.LoadDefinitions(contexts, sets)`): `Mod/Data/HopelessBiosphere_Kelp.sbc` holds 3 PhysicalModelDefinitions (`Mod/Models/HS_Kelp*.mwm`), 3 model collections and 3 DestroyableItems classes (HS_KelpShallow/Mid/Deep).
- Prefix on `MyProceduralEnvironmentDefinition.Prepare` adds item type `HS_Kelp` (copied from the environment's Bush type) and one mapping per band, all 256 biomes. The item Density is a chance per item spot (`MyEnvironmentItemMapping.PrepareSampler` pads to 1 with "nothing").
- Item spots: vanilla legacy planets have 0.0034 per m2 (`FromLegacyPlanet`), about one per 17 x 17 m. We do not change that (it would change every tree and bush).
- Test: `Tests/KelpEnvCheck.exe` runs the real patched Prepare and samples each band.
Mod/Models and Mod/Textures/Kelp are copies of kelp/HS_Kelp*.mwm, kelp/Kelp_*.dds, seagrass/HS_Seagrass*.mwm, seagrass/Seagrass3D_*.dds, reef/HS_*.mwm and reef/Reef*_cm|ng.dds (excluded from the source tarball; copy back before build).
