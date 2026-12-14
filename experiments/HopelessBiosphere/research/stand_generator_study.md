# Stand generator - game code study (2026-11-03)

Read from the game IL (Sandbox.Game.il, ildasm text in /home/claude/hm/il; tool: tools/il_methods.py).
Class: Sandbox.Game.WorldEnvironment.MyProceduralLogicalSector unless stated.

## How the game fills item spots (ScanItems, IL_0000-IL_0338)
1. Spot count: .ctor sets m_itemCountTotal from the sector area (|basisX x basisY| x 4) x MyWorldEnvironmentDefinition.ItemDensity.
   Legacy planets: ItemsPerSqMeter 0.0034, SectorSize 200, MaxSyncLod 0, ScanningMethod Random (MyProceduralEnvironmentDefinition.FromLegacyPlanet).
2. Seed: m_seed from provider.GetSeed() and the sector x, y, lod; m_itemPositionRng = new MyRandom(m_seed). Same seed on every machine.
3. Positions: ComputeRandomItemPosition() = basisX * rng(-1,1) + basisY * rng(-1,1), one per spot, for all LODs of the pass.
4. Ground: Owner.QuerySurfaceParameters(...) = MyPlanetEnvironmentComponent.QuerySurfaceParameters ->
   MyPlanetStorageProvider.ComputeCombinedMaterialAndSurface for each point. Returns MySurfaceParams:
   Position, Gravity, Normal, Material, HeightRatio, Latitude, Longitude, Biome.
   The surface is the planet's procedural shape (MyPlanetShapeProvider), at full precision, not the rendered voxel LOD mesh.
5. Item choice: GetItemForPosition(surface, lod) - one weighted draw from the mapping for (biome, material).
   Skipped if lod < item type LodTo.
6. Item: ItemInfo { Position = surface position, Rotation = CreateFromForwardUp(random perpendicular from position hash, -Gravity),
   DefinitionIndex, ModelIndex -1, IsEnabled }. Items are always upright (up = -gravity); Normal is not used for rotation.
7. Item id = its index in m_items (m_totalSpawned). LOD passes run coarse to fine; m_itemCountForLod[lod] = m_totalSpawned after each pass.

## Saves, voxel edits, multiplayer
- Saves: GetObjectBuilder saves only module builders. MyObjectBuilder_StaticEnvironmentModule / DummyEnvironmentModule hold
  DisabledItems = HashSet<int> of item ids (cut or broken items).
  (Not a limit: old saves do not matter for this plugin.)
- Voxel edits: MyEnvironmentSectorExtensions.NotifyVoxelChanged -> DisableItemsInBox. Mined ground removes items in the box.
- Multiplayer: item events go by item id (RaiseItemEvent, HandleItemEventServer/Client). All machines make the same items from the seed.
  A server without our plugin has fewer ids, so an event on an extra item would fail there. The plugin must be on the server too.

## Result (revised 2026-11-03: old saves do NOT matter - nobody uses this plugin yet)
Item ids and DisabledItems are not a limit. Choose the design on look and cost only.
Best way: give our sectors more spots and place them as stands.
- Raise the spot count (m_itemCountTotal, set in the .ctor) and rebuild the scan helper for it.
- Replace the uniform random spot positions (ComputeRandomItemPosition) with a cluster process: stand centres, then
  trees around each centre at the measured spacing, with gaps between stands. Seeded from the sector seed, so all machines match.
- Every point still goes through the game's own QuerySurfaceParameters: own ground position, normal, material.
  Steep points are dropped (Normal vs -Gravity).
- WE OWN THE WHOLE SURFACE (David's rule): Keen's item rules decide nothing. The generator decides every spot on every
  material. Keen ground materials still in our land cover (Soil, DustyRocks3, CrackedSoil, Grass_old bare, Woods_grass bare...)
  become our own HS_ copies, or the generator treats them as ours. No Keen tree, bush or boulder is placed anywhere.
- No copy of ScanItems is needed. Cut trees, voxel edits and sync use the game's own code.
- Multiplayer: the plugin must be on the server too (all machines must make the same items). This is not a save issue.

## Open for the prototype
- Rendered voxel LOD at distance can differ from the procedural surface (vanilla items have the same limit). Check in a render.
- Physics/draw cost of more items (Tree type uses the Breakable proxy). Measure in the tick simulator.
- Liana cables between two extra trees: needs our own GPU draw. Not studied yet.

## Prototype results (2026-11-03, Tests/StandGenSim.cs via tools/stand_sim.sh; Core/StandGen.cs)
Keen's real EarthLike surface (KeenShape), the plugin's own LandCover biome, 12 tropical sectors of 200 m, 16,869 trees.
- Spots: a jittered grid (StandGen.Candidate) in place of pure random spots. Pure random gave trees 1.0 m apart (p10); the grid gives
  p10 2.0 m, median 3.0 m, p90 4.3 m nearest-neighbour spacing.
- Density: at 0.08 spots/m2 (23.5 x Keen's 0.0034) trees are 431/ha on ground under the slope limit (target 430/ha, BCI). At 0.06 the
  stand centres are capped (p 1.13) and density falls to 328-382/ha. Over all ground 351/ha: 18 % of spots are steeper than 45 deg.
- Ground fit: the game puts the item origin on the spot. Measured against a 1 m ground mesh (MODEL of the game's 1 m voxel mesh):
  sink rule (lower each tree by 0.4 m x tan(slope) + 0.05 m) + a trunk that goes 1.0 m into the ground + a ring check (4 extra ground
  queries at 0.6 m; drop the tree if the ground falls more than sink + 0.9 m) -> 31 of 16,869 trees (0.18 %) still over the mesh.
  Those are at steps in the offline surface (0.2-0.75 m between points 10 cm apart). Not yet known if the game's mesh has these steps:
  the plugin must log each tree's ring gap (probe) so the real number is read from the game.
- Cost: the stand rule is 0.0015 ms a spot (measured). The game's own ground query per spot is NOT measured (sim stand-in 0.006 ms);
  23.5 x more spots means 23.5 x more of those queries. Must be measured in game by a probe before it ships.
- GAME CHOICE values in this run: stand lattice 22 m, stand radius 9 m, floor 0.35, 12 % openings, tree slope limit 45 deg,
  shrubs 600/ha in the openings, trunk base radius 0.4 m.
