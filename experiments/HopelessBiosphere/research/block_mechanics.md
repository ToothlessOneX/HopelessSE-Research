# SE1 block mechanics for the settlement generator

Source: game files on David's PC (Content/Data, Content/Models), decompiled from /home/claude/gamebin with ILSpy 9.1 (ICSharpCode.Decompiler) on 2026-11-04.
Notation: model axes +X Right, +Y Up, -Z Forward. sbc side "Front" = Forward (-Z), "Back" = +Z, "Top" = +Y, "Bottom" = -Y (checked in `MyCubeBlockDefinition.m_mountPointTransforms` and `BlockSideEnum`). Large grid cell = 2.5 m. Power in MW.

Tools made for this (saved, do not rebuild):
- `/home/claude/ilspy/bin/decomp.dll` : `dotnet decomp.dll <dll> <Full.Type.Name>`, `--find <text>`, `--all`.
- `/home/claude/seabed/research/tools/mwm_dummies.py` : list model dummies.
- `/home/claude/seabed/research/tools/conveyor_ports.py` : conveyor ports by the game's own rule.

---

## 1a. LargeBlockFarmPlot

**Answer.** The farm plot does **not** use the sun. It needs: power (0.02), a seed (1 of Fruit/Grain/Mushrooms/Vegetables), water delivered by conveyor, and a temperature that is not "extreme". Indoors under any roof works. Outdoors also works if the place is not extreme-hot/extreme-cold. In vacuum it dies unless it stands in an airtight room that has oxygen.
- Water: internal tank 180 L. It refills when it drops below 55 %. Use = 10 L/min x seed multiplier (Fruit 2.0, Grain 1.6, Mushrooms 0.8); x0.1 when fully grown. No water: -10 health/min, growth stops.
- Water source: Irrigation System (OxygenGenerator/IrrigationSystem): ice -> water, 10 ice/s, ratio 1, 0.25 power. Gas (also water) moves only through conveyors.
- Temperature: outside a room = planet temperature. Inside an airtight room = lerp(outside, 0.5 "cozy", room O2 level). ExtremeFreeze (<0.125) or ExtremeHot (>=0.875) costs 50 health per 3 s. Point with O2 < 0.01 (space, airless moon) = 0 = ExtremeFreeze.
- Growth: 20 min x seed GrowthTimeMultiplier (Fruit 1.75, Grain 1.5, Mushrooms 0.6). Yield 2-4 (min if health < 100).
- Note: the per-100-frame growth loop has no power check; power only starts the update (`UpdateState`). Do not rely on this; give it power.

**Evidence.**
- EntityContainers.sbc, FunctionalBlock/LargeBlockFarmPlot: components ResourceSink, ResourceSource, ResourceStorageComponent "FarmPlot", Lighting, SubModel, FarmPlotLogic "Default", ConveyorEndpoint. No solar component.
- EntityComponents.sbc FarmPlotLogic Default: PowerConsumption 0.02, SeedsRequired 1, PlantGrowthMinutes 20, ConsumedResourceId GasProperties/Water, DamagePerMinuteWithoutWater 10, HealthLossPerThreeSecondsInExtremeTemp 50. ResourceStorageComponent FarmPlot: Capacity 180, LowerLimitRatio 0.55. OB default PlantWaterConsumptionPerMinute = 10 (`MyObjectBuilder_FarmPlotLogicDefinition`).
- `MyFarmPlotLogic.UpdateAfterSimulation100`: water drain, `TemperatureToLevel(GetTemperatureAtPlot())`, ExtremeFreeze/ExtremeHot damage. No sun reference anywhere in the class.
- `MyFarmPlotLogic.GetTemperatureAtPlot`: `if room == null || !room.IsAirtight return outside; return Lerp(outside, 0.5f, room.OxygenLevel)`.
- `MySectorWeatherComponent.GetTemperatureInPoint`: `if (oxygenInPoint < 0.01f) return 0f;` `TemperatureToLevel`: <0.125 ExtremeFreeze, <0.375 Freeze, <0.625 Cozy, <0.875 Hot, else ExtremeHot.
- `MyResourceDistributorComponent`: every gas type has `ConveyorConnectionRequired = true`; electricity false.
- PhysicalItems_Food.sbc SeedItem multipliers as listed.
- Model FarmPlot.mwm: conveyor port `detector_conveyorline_001` -> Bottom face. Use box `detector_farmplot_001` on top.

**Placement rule.** Put farm plots anywhere (indoor rooms are fine) with the Bottom face on a conveyor that reaches an Irrigation System fed with ice, and power. On airless worlds put them in a sealed, oxygenated room.

## 1b. LargeBlockAlgaeFarm

**Answer.** Sun-driven. Needs power (0.02) and sun on its sample points. It produces 1 Algae per 180 s at 100 % sun (0.33/min), scaled by sun factor. No water, no oxygen, no temperature check. Glass, windows or any block between it and the sun blocks it. It does not work under a glass roof.
- Sun factor = |cos(angle between block Forward and sun)| (two-sided, so either face) x (sample points in sun / 8) x weather solar multiplier.
- Sample points: 8 points in the block plane (pairs in sbc are identical), at x = +0.625, -0.625, -1.875, -3.125 m and y = +-0.625 m from block centre. One point is tested every 100 frames.
- Ray: from the point to the point + 100 m toward the sun. Any hit on another entity (voxel, other grid, subgrid) = shaded. A hit on its own grid is checked with `RayCastBlocks`; any block other than the farm itself (armor, glass, window) = shaded. Beyond 100 m nothing counts. Planet night side and planet shadow (`MySolarOcclusionSystem`) = 0.
- Output stays in its 0.06 m3 inventory (ItemProducer "NonConveyor", UseConveyorSystem false); other blocks can pull it (CanSend true).

**Evidence.**
- EntityContainers.sbc LargeBlockAlgaeFarm: Inventory AlgaeFarm, ItemProducerComponent NonConveyor, NewSolarGameLogicComponent AlgaeFarm, SolarFoodGenerator Algae, ConveyorEndpoint, SolarOccludableComponent.
- EntityComponents.sbc SolarFoodGenerator Algae: ProductionTime 180, Quantity 1. NewSolarGameLogicComponent AlgaeFarm: PanelOrientation (0,0,-1), TwoSidedPanel true, 16 Pivots (8 identical pairs) x in {0.25,-0.25,-0.75,-1.25}, y +-0.25 (x2.5 m in `Initialize`).
- OB default `MyObjectBuilder_SolarFoodGeneratorDefinition.PowerConsumption = 0.02f`; `MySolarFoodGenerator.Init` -> `m_resourceSinkComponent.Init(group, PowerConsumption, ...)`. (Block sbc also has RequiredPowerInput 0.0002.)
- `MySolarFoodGenerator.UpdateAfterSimulation100`: `if (!IsWorking || maxOutput == 0) stop; m_itemProductionRemainingFrames -= 100f * maxOutput;` then `Produce(ItemDefinitionId, Quantity)`.
- `MyNewSolarGameLogicComponent.ComputeSunAngle`: `m_from = pivot + DirectionToSun*100; m_to = pivot; CastRayParallel(..., 15 /*DefaultCollisionLayer*/ ...)`. `OnRayCastCompleted`: `if (hitEntity != m_solarBlock.CubeGrid) shaded; ... RayCastBlocks(m_from,m_to) != own SlimBlock -> shaded`. `OnSunAngleComputed`: `num = |angle| * pivotsInSun / PivotAmount * m_solarModifier`.
- Model AlgaeFarm.mwm: port `detector_conveyor_001` -> cell x=2 (the Center cell), Right (+X) face.

**Placement rule.** Outdoors only, with a clear 100 m line from the block toward the sky; do not put any block (glass included) above or around its faces. Face Forward/Back toward the sun's path (two-sided).

## 2a. LargeBlockOxygenFarm

**Answer.** Same old-style solar test as solar panels used to have. Needs power 0.02 and sun. Output up to 0.03 L/s O2 x sun factor, into the conveyor gas network. No atmosphere needed (only the world setting EnableOxygen). Any block, glass included, between it and the sun shades it.
- 8 pivots: 4 along Left axis (-2.81, -0.94, +0.94, +2.81 m) x 2 along Up (+-0.625 m), in the block plane (PanelOffset 0).
- Ray: from pivot + 0.625 m (gridSize/4) toward the sun to pivot + 100 m. Same blocking rules as 1b.
- Sun factor = |cos(Forward, sun)| (two-sided) x pivotsInSun/8 x weather.

**Evidence.**
- CubeBlocks_Production.sbc LargeBlockOxygenFarm: Size 3x1x1, PanelOrientation (0,0,-1), TwoSidedPanel true, PanelOffset 0, MaxOutputPerSecond 0.03 (Oxygen), OperationalPowerConsumption 0.02.
- `MyOxygenFarm.Init`: `GameLogic = new MySolarGameLogicComponent(); Initialize(PanelOrientation, IsTwoSided, PanelOffset, this)`. `UpdateBeforeSimulation100`: `SetMaxOutputByType(gas, DefinedOutput * SolarComponent.MaxOutput)`. `CanProduce`: EnableOxygen && powered && IsWorking.
- `MySolarGameLogicComponent.ComputeSunAngle`: offsets `((i%4)-1.5)*2.5*(Size.X/4)` Left, `((i/4)-0.5)*2.5*(Size.Y/2)` Up; `m_from = p + sun*100; m_to = p + sun*GridSize/4`; layer 15.
- Model SolarHydroponics.mwm: port -> cell x=0, Left (-X) face.

**Placement rule.** Outdoors, nothing above it within 100 m toward the sun; Left (-X) end on a conveyor to O2 tanks/vents.

## 2b. LargeBlockSolarPanel

**Answer.** 0.16 max. Two-sided (Front and Back both work). Output = 0.16 x |cos(Forward, sun)| x (pivots in sun / 6) x weather. Any block (glass included) or any other entity on the 100 m line to the sun shades a pivot. Rotating the panel to face the sun raises output by the cosine.
- 6 sample points (12 entries in sbc, identical pairs): x = 0, +-3.325 m; y = +-1.25 m; z = +1.125 m (toward Back face). Ray from the point to point + 100 m sunward.

**Evidence.**
- CubeBlocks_Energy.sbc LargeBlockSolarPanel: Size 4x2x1, MaxPowerOutput 0.16, PanelOrientation (0,0,-1), TwoSidedPanel true, Pivots (0|+-1.33, +-0.5, 0.45) pairs.
- `MySolarPanel.Init`: `if (Pivots != null) new MyNewSolarGameLogicComponent()...` (else old component).
- `MyNewSolarGameLogicComponent` as in 1b; `PivotAmount = Length/2` when two-sided.
- `MyEnvironmentalPowerProducer.OnProductionChanged`: `SetMaxOutput(CurrentProductionRatio * MaxPowerOutput)`.

**Placement rule.** Outdoors, clear 100 m sky line on the sun side; no glass roof. Mount on Left side (default mount). Tilt toward the sun or use the tracker in section 8.

## 3. LargeBlockWindTurbine

**Answer.**
- 9 rays from the block centre (WorldMatrix.Translation, the middle of the 3x3x3 block, 3.75 m above its bottom face).
  - Ray 0: along gravity, 25 m (OptimalGroundClearance). Only voxel hits count. e0 = 1 if no voxel within 25 m.
  - Rays 1-8: 20 m (RaycasterSize) long, every 45 degrees in the block's Left/Forward plane (so horizontal only when the block Up is opposite gravity). Closest hit of any kind counts (collision filter 0).
  - Each ray: e = 1 if no hit; else e = (hitDistance/length - 0.3)/0.7, and 0 if the hit is closer than 30 % (6 m for side rays, 7.5 m for ray 0).
- Placement effectivity = (e1+...+e8)/7 x lerp(0.5, 1, e0). So 7 clear side rays give full value; ground too close halves it.
- Output = 0.4 x placement x weather wind multiplier x min(1, windSpeed/80).
- windSpeed = planet MaxWindSpeed x airDensity. airDensity = clamp(1 - (distance from planet centre - average radius)/atmosphere altitude, 0, 1) x Atmosphere.Density. EarthLike MaxWindSpeed 80, Density 1.0 -> full at or below average radius, less with altitude.
- Zero output if: not in atmosphere, grid not rooted (must be static or joined to a static grid), block not working.
- One ray is updated every 10 frames.

**Evidence.**
- CubeBlocks_Energy.sbc LargeBlockWindTurbine: Size 3x3x3, Center (1,0,1), mount only Bottom (1..2,1..2), MaxPowerOutput 0.4, RaycasterSize 20, RaycastersCount 9, MinRaycasterClearance 0.3, OptimalGroundClearance 25, RaycastersToFullEfficiency 7, OptimalWindSpeed 80, VoxelPlacement OutsideVoxel.
- `MyWindTurbine.GetRaycaster`: id 0 -> `start + GravityNormal * OptimalGroundClearance`; else `angle = 2pi/(n-1)*(id-1); end = start + RaycasterSize*(sin*Left + cos*Forward)`.
- `UpdateNextRay`: id 0 uses `CastRayParallel(..., 28 /*VoxelCollisionLayer*/)` and keeps only `MyVoxelBase` hits; others `CastRayParallel(ref start, ref end, 0, ...)`.
- `OnRaycastCompleted`: `num = hitFraction <= minClearance ? 0 : (hitFraction - minClearance)/(1 - minClearance)`.
- `UpdateEffectivity`: `sum(1..n)/RaycastersToFullEfficiency * Lerp(0.5,1,ray0) * WindEffectivity`; `!IsWorking || !IsInAtmosphere -> 0`.
- `CurrentProductionRatio`: `m_totalEffectivity * Min(1, WindSpeed / OptimalWindSpeed)`.
- `MySharedWindComponent.ComputeWindSpeed`: `!MyFixedGrids.IsRooted(grid) -> 0`; `planet.GetWindSpeed(com)`. `MyPlanet.GetWindSpeed = MaxWindSpeed * GetAirDensity`.
- PlanetGeneratorDefinitions.sbc: EarthLike/Alien/Mars/Titan MaxWindSpeed 80, Europa 30, Moon no atmosphere.

**Placement rule.** Upright on a static grid in atmosphere; block centre at least 25 m above voxel ground (bottom face >= 21.25 m up); no blocks, grids or terrain within 20 m of the centre in at least 7 of the 8 horizontal directions (45 deg apart).

## 4. Oxygen

### OxygenGenerator, large (TypeId OxygenGenerator, SubtypeId empty; "LargeBlockOxygenGenerator" does not exist)
**Answer.** Needs ice in its inventory (pulled by conveyor if "Use conveyor" is on), power 0.5 operational / 0.001 standby, and the EnableOxygen setting. 25 ice/s -> O2 x10 (250 L/s) and H2 x20 (500 L/s). Gas leaves only through conveyor ports.
**Evidence.** CubeBlocks_Production.sbc OxygenGenerator "": Size 1x2x1, IceConsumptionPerSecond 25, IceToGasRatio O2 10 / H2 20, OperationalPowerConsumption 0.5, IsAirTight true. `MyGasGenerator.CanProduce`: EnableOxygen (for O2-only) && powered && IsWorking && Enabled; `DefinedOutput = IceConsumptionPerSecond * IceToGasRatio`; production only `if (CanProduce && m_iceAmount > 0f)`. Ports (OxygenGenerator.mwm): cell y1 Top; cell y0 Bottom, Back, Front.
**Placement rule.** On the conveyor line with ice storage and the O2 tanks/vents.

### Air vent (TypeId AirVent, SubtypeId empty; also AirVentFull)
**Answer.** Fills or drains the room that contains the vent's own cell (dummy `vent_001` is at the block centre). Needs power (0.1 operational, 0.001 standby), EnableOxygen and EnableOxygenPressurization, and O2 from a conveyor-connected source. It pressurizes only if that room is airtight.
**Evidence.** `MyAirVent.GetOxygenBlock`: `GasSystem.GetOxygenBlock(VentDummy world position)`, VentDummy = "vent_001" (OxygenPressurizer.mwm, pos 0,0,0). `CanVent`: settings && powered && IsWorking. sbc AirVent "": VentilationCapacityPerSecond 300, mount full only on Back. Port: Back (+Z) face.
**Placement rule.** Vent Back face against the conveyor/wall; its open faces inside the room.

### What makes a room airtight
**Answer.**
- A room = a flood fill of grid cells on ONE grid. If the fill reaches the grid's bounding box + 1 border it is the outside room (not airtight). Subgrids (rotors, pistons, connectors) never seal a main-grid room.
- Between two cells the wall is sealed if either block's face is airtight.
- A block with `IsAirTight` true is sealed on all faces; `IsAirTight` false = never sealed. If `IsAirTight` is not set, a face is sealed only when ONE mount point covers the whole cell face (0.05 tolerance).
- Blocks under construction (below last build stage) are not sealed.
- Doors: AirtightSlideDoor (LargeBlockSlideDoor) seals only its Front (-Z) face and only when fully closed; its Left/Right/Top/Bottom faces are sealed always (full mount points). Generic airtight doors seal Front and Back when fully closed.
- Examples: LargeBlockArmorBlock and LargeHeavyBlockArmorBlock `IsAirTight=true`; armor slopes/inv-corners use full-face rule; armor corners, half-slopes `false`. Windows: Window1x1Slope/Face/Inv, Window1x2Slope/Face/Inv, WindowRound, WindowRoundInv, WindowRoundInwardsCorner(Inv) `true`; LargeWindowSquare, LargeWindowEdge, WindowRoundCorner/Face(Inv) `false`; flat windows (Window1x1Flat, 1x2Flat, 2x3Flat, 3x3Flat) sealed only on their Right (+X) face (full mount point). LargeBlockLargeContainer: no flag, mount points only centre cells -> not sealing. Conveyor (LargeBlockConveyor) true; ConveyorTube false; Connector false; Assembler true; MedicalRoom false; SolarPanel false; HydrogenEngine false; O2 tank false.
**Evidence.** `MyCubeGridGasContext.IsAirtightBetweenPositions` (either block airtight on that face). `MyGridGasSystem.IsAirtightBlock` / `IsAirtightFromDefinition` (BuildProgressModels check, then `IsAirTight`) / `IsDoorAirtight` (MyAirtightSlideDoor: `IsFullyClosed && normal == Forward`; MyAirtightDoorGeneric: Forward or Backward). `MyCubeBlockDefinition.InitPressurization` (one mount point must cover the face; `PressurizedWhenOpen` default true in `MyObjectBuilder_CubeBlockDefinition.MountPoint`). `MyGridGasSystem` room 0 started at `m_storedGridMin` = outside. IsAirTight values: CubeBlocks_Armor.sbc, CubeBlocks_Windows.sbc, CubeBlocks_Logistics.sbc, CubeBlocks_Doors.sbc.
**Placement rule.** Build sealed rooms from full armor blocks or `IsAirTight=true` windows on the same grid, close with slide doors whose Front faces outward/inward along the wall; check every wall cell with the rule above.

### Oxygen tank (TypeId OxygenTank, SubtypeId empty)
**Answer.** 100 000 L O2, power 0.001 / 0.000001, conveyor gas only. Size 1x2x1, mount full on Top/Bottom centres only. **Evidence.** CubeBlocks_Logistics.sbc. Ports: UNKNOWN (model not staged). **Placement rule.** On the O2 conveyor line.

## 5. LargeMedicalRoom, beds, cryo

**Answer (medical room).**
- Respawn point if: block working (powered, 0.002), player has access and is Owner or FactionShare (or the spawn is public), and `SpawnWithoutOxygen` (default true) or room O2 > 0. Spawn spot: dummy `detector_respawn` (model 1.06, -1.07, -0.21 -> cell x=1, z=0).
- Healing/recharge: player uses the box `detector_block_1` (model -0.45, 0.09, -0.41 -> cell x=0, z=0) while the block is working and the player is friendly to the owner. Oxygen is not needed.
- Power 0.002 (sink init in code; sbc has no value). Size 2x1x2, Center (0,0,1), mount points only Top and Bottom (no side can carry blocks). IsAirTight false.
- Entrance side: UNKNOWN (needs the collision mesh).
**Evidence.** `MySpaceRespawnComponent.FindRespawnById` / `GetAvailableRespawnPoints` (IsWorking; `!SpawnWithoutOxygen && GetOxygenLevel()==0 -> null`; `CanPlayerSpawn`). `MyRespawnComponent.CanPlayerSpawn` (HasPlayerAccess, Owner/FactionShare or acceptPublicRespawn), `GetSpawnPosition` ("dummy detector_respawn"). `MyObjectBuilder_MedicalRoomDefinition` defaults RespawnAllowed/HealingAllowed/RefuelAllowed/SpawnWithoutOxygenEnabled = true. `MyMedicalRoom.Init`: `SinkComp.Init(group, 0.002f, ...)`. `MyUseObjectLifeSupportingBlock` ("block" dummy): friendly check, `OnSupportRequested`; `MyLifeSupportingComponent.ProvideSupport`: `if (!Entity.IsWorking) return`. Ports (MedicalRoom.mwm): cell (0,0,1) Top and Bottom.
**Placement rule.** Medical room on a powered grid, owned by the settlement faction (share with faction); keep all four side cells at floor level walkable until the entrance is measured; conveyor optional (Top/Bottom of the back-left cell).

**Answer (LargeBlockBed, LargeBlockCryoChamber).** Neither is a respawn point. **Evidence.** Both TypeId CryoChamber -> `MyCryoChamber : MyCockpit`; no reference to a respawn component in MyCryoChamber, MyCockpit, MyShipController; EntityContainers for LargeBlockBed has only Inventory. Bed: IdlePowerConsumption 0.00003, IsPressurized false. Cryo: IdlePowerConsumption 0.00003, IsPressurized true, port Back face. **Placement rule.** Use beds/cryo as decoration only; use medical rooms (or survival kits, which also add a respawn component) for spawning.

## 6. Conveyor ports

**Answer.** A port is any model dummy named `detector_conveyor*` (`detector_conveyorline*` too). The game maps its position to a cell of the block and a face (dominant axis from the cell centre). Two ports connect when port B is in the neighbour cell across port A's face, faces opposite, both on the same grid, and both the same type (LARGE unless the name has `_small`). `_in` / `_out` in the name make it one-way.
**Evidence.** `MyConveyorLine.GetBlockLinePositions`; `ConveyorLinePosition.GetConnectingPosition` (`LocalGridPosition + VectorDirection`, flipped direction); `MyGridConveyorSystem.TryMergeEndpointEndpoint` (`if (line1.Type != line2.Type) return false`).

Ports (cell = 0-based index inside Size, before rotation; all LARGE, two-way):

| Block | Size | Ports (cell : face) |
|---|---|---|
| LargeAssembler | 1x1x2 | (0,0,1): Back; (0,0,0): Top, Front, Bottom |
| LargeRefinery | 2x4x2 | (1,0,1): Bottom, Right; (1,3,1): Top; (0,0,1): Left |
| LargeBlockLargeContainer | 3x3x3 | centre cell of each of the 6 faces |
| Connector | 1x1x1 | Back |
| ConveyorTube | 1x1x1 | Top, Bottom (straight) |
| LargeBlockConveyor | 1x1x1 | all 6 faces |
| OxygenGenerator (large) | 1x2x1 | (0,1,0): Top; (0,0,0): Bottom, Back, Front |
| LargeHydrogenEngine | 1x1x2 | (0,0,0): Front; (0,0,1): Bottom |
| AirVent | 1x1x1 | Back |
| LargeBlockOxygenFarm | 3x1x1 | (0,0,0): Left |
| LargeBlockAlgaeFarm | 3x1x1 | (2,0,0): Right |
| LargeBlockFarmPlot | 1x1x1 | Bottom |
| IrrigationSystem | 1x1x2 | (0,0,0): Front, Top; (0,0,1): Top |
| LargeMedicalRoom | 2x1x2 | (0,0,1): Top, Bottom |
| LargeBlockCryoChamber | 1x1x1 | Back |

**Placement rule.** Place blocks so each used port faces an opposite port (or a conveyor block face) in the next cell, on the same grid.

## 7. LargeHydrogenEngine

**Answer.** Fuel = hydrogen gas only, by conveyor (gas needs conveyor). Internal tank 100 000 L. Burn = output(MW) / 0.01 L per second (5 MW -> 500 L/s). Max 5.
**Evidence.** CubeBlocks_Energy.sbc: MaxPowerOutput 5, FuelCapacity 100000, FuelInfo Hydrogen, FuelProductionToCapacityMultiplier 0.01, Size 1x1x2, mount Bottom + Front only, IsAirTight false. `MyGasFueledPowerProducer.UpdateCapacity` (per frame): `CurrentOutput / FuelProductionToCapacityMultiplier / 60f`.
**Placement rule.** Front or Bottom port on a conveyor reaching H2 tanks or an O2/H2 generator with ice.

## 8. Sun tracking without scripts

**Answer.** Yes: the **Custom Turret Controller** (TurretControlBlock / LargeTurretControlBlock) has a "Sun Tracking" switch. When on, every 100 frames it aims its direction block at `position + DirectionToSun * 1000` by driving its azimuth and elevation rotors. The direction block must be a Camera (solar panels are not accepted as tools). It needs at least one bound rotor and a camera. No Event Controller event reads the sun; the only game classes that read the sun direction are the solar components, solar radiation hazard, MOTD/respawn screens and `MySunTrackingComponent`.
Simplest vanilla setup: static base -> LargeStator (azimuth, vertical axis) -> rotor head -> LargeStator (elevation, horizontal axis) -> rotor head carrying solar panels and one Camera whose Forward = the panels' Forward. Turret Controller anywhere on the same construct, powered (0.0005 idle).
Object builder (`MyObjectBuilder_TurretControlBlock`):
- `AzimuthId` = EntityId of the azimuth stator, `ElevationId` = EntityId of the elevation stator, `CameraId` = EntityId of the camera.
- `VelocityMultiplierAzimuth` / `VelocityMultiplierElevation` (default 0.3), `AIEnabled` false, `ToolIds` empty.
- `ComponentContainer` with `MyObjectBuilder_SunTrackingComponent { SunTrackingEnabled = true }`.
Aim precision while sun tracking: 0.06 rad.
**Evidence.** EntityContainers.sbc: LargeTurretControlBlock and SmallTurretControlBlock carry SunTrackingComponent. `MySunTrackingComponent.OnSunTrackerValueChanged` (`ChangeTimerTick(100)`), `AimToSun`, `GetAimPosition` (`vector3D + MySector.DirectionToSunNormalized * 1000f`). `MyTurretControlBlock.CheckTurretCorrectness` (needs Azimuthor or Elevator, and camera or tool); `CacheProcessBlock` (tools = `IMyGunObject<MyToolBase>` or non-turret `IMyGunObject<MyGunBase>`); `ResetDirectionSource`; `SUN_TRACKING_PRECISION = 0.06f`; `CheckNeedsUpdate`. OB fields from `Sandbox.Common.ObjectBuilders.MyObjectBuilder_TurretControlBlock`, `VRage.Game.ObjectBuilders.ComponentSystem.MyObjectBuilder_SunTrackingComponent`. Event list (24 events) has no sun event; `MyEventPowerOutput` only compares `CurrentOutputRatio` to a threshold.
**Placement rule.** For tracked arrays: two-rotor mount + camera parallel to the panels + Turret Controller with SunTrackingEnabled. Turret Controller: Size 1x1x1, mount Bottom full, Front full.

## 9. Size, mount faces, power (from sbc)

| Block | Size | Full-face mounts / notes | Power |
|---|---|---|---|
| LargeBlockFarmPlot | 1x1x1 | Bottom full; sides only lower 35 % | 0.02 in |
| LargeBlockAlgaeFarm | 3x1x1, Center x=2 | Right full, Front/Back/Top/Bottom on Center cell | 0.02 in (component) |
| LargeBlockOxygenFarm | 3x1x1 | Left full (default) | 0.02 in, 0.03 L/s O2 out |
| LargeBlockSolarPanel | 4x2x1 | edge strips only; Left default | 0.16 out |
| LargeBlockWindTurbine | 3x3x3, Center (1,0,1) | Bottom centre cell only | 0.4 out |
| OxygenGenerator "" | 1x2x1 | Bottom, Top, Front/Back lower cell, Left | 0.5 / 0.001 |
| IrrigationSystem | 1x1x2 | Bottom full | 0.25 / 0.001 |
| AirVent "" | 1x1x1 | Back full | 0.1 / 0.001 |
| OxygenTank "" | 1x2x1 | Top/Bottom centre | 0.001 / 0.000001 |
| LargeMedicalRoom | 2x1x2, Center (0,0,1) | Top/Bottom partial only | 0.002 (code) |
| LargeBlockBed | 1x1x1 | Bottom, Left, Top full | 0.00003 |
| LargeBlockCryoChamber | 1x1x1 | partial only | 0.00003 |
| LargeAssembler | 1x1x2 | all faces full | 0.56 / 0.001 |
| LargeRefinery | 2x4x2 | Back full; others partial | 0.56 / 0.001 |
| LargeBlockLargeContainer | 3x3x3 | centre cell of each face | none |
| Connector | 1x1x1 | Back (0.15-0.85) | UNKNOWN |
| ConveyorTube | 1x1x1 | Top/Bottom rings | none |
| LargeHydrogenEngine | 1x1x2 | Bottom, Front (partial) | 5 out |
| LargeBlockSlideDoor | 1x1x1 | Left/Right/Top/Bottom full | 0.00001 idle, 0.001 moving |
| LargeTurretControlBlock | 1x1x1 | Bottom, Front full | 0.0005 idle |
| LargeStator | 1x2x1 | - | 0.002 |

---

## Placement rules summary

| Block | Rule |
|---|---|
| Farm plot | Any room or outdoors; Bottom on conveyor to Irrigation System + ice; power; sealed O2 room on airless worlds. No sun needed. |
| Algae farm | Outdoors; no block (glass too) on the 100 m sun line; Right end port on conveyor to pull algae; power. |
| Oxygen farm | Outdoors; clear 100 m sun line; Left end on O2 conveyor; power. |
| Solar panel | Outdoors; clear 100 m sun line; no glass roof; tilt or track. |
| Wind turbine | Upright on static grid in atmosphere; centre >= 25 m above terrain; 20 m clear in >= 7 of 8 directions. |
| O2/H2 generator | On conveyor with ice; power 0.5. |
| Air vent | Its own cell inside the sealed room; Back on conveyor to O2 source; power. |
| Sealed room | One grid; full armor or airtight windows; slide doors closed; no gap to the grid's outside. |
| Medical room | Powered; faction-owned and shared; floor-level sides kept walkable. |
| Bed / cryo | Decoration only; not a spawn. |
| Conveyor blocks | Ports face-to-face, same grid, same size type (table in section 6). |
| Hydrogen engine | Front or Bottom on H2 conveyor. |
| Sun tracking | Turret Controller + 2 stators + camera parallel to panels, SunTrackingEnabled. |

## UNKNOWN

- Medical room entrance side (needs collision mesh of MedicalRoom.mwm).
- Oxygen tank conveyor port positions (model not staged).
- Connector power use (not in sbc fields read).
- Wind turbine side rays use collision filter 0: whether that hits characters/trees and the turbine's own block. Also no clamp seen on (sum/7) so 8 clear rays may give 8/7; downstream clamp not checked.
- Solar rays: whether trees/environment items stop the ray (layer 15 hit list; only "not own grid" is tested).
- Farm plot: whether unpowered plots keep growing (no power check in the growth loop; not tested in game).
- Algae farm: whether production stops when its 0.06 m3 inventory is full; whether block RequiredPowerInput 0.0002 or component 0.02 is the real draw.
- LargeRefinery has two `<Center>` tags (1,0,1 and 1,0,0); which one the loader keeps. Port cells above are given as 0-based cells, so they do not depend on it.
- Block WorldMatrix.Translation assumed to be the centre of the block's cell box (used for solar/wind ray origins) — not checked in code.

## 2026-11-04 (v0.66.0) — food, hangar doors, vehicles

### How much food a person needs, and what a farm plot gives
**Answer.** One person on a plant diet needs **1.91 farm plots** to be fully fed (Spaghetti, the best plant-only meal; one crop of each harvest kept as seed).
- Hunger: `MyFoodStat.Update100` runs every 100 frames and takes `DecayRate (0.062) x FoodConsumptionRate (1)` from a 0-100 bar (Stats.sbc SpaceCharacterFood) = 134 points per hour at 60 fps. No decay in a cryo chamber.
- A meal: `MyCharacterStatComponent.Consume` adds a regen effect, Interval 1 s, TickAmount = Value, Duration = Time; `MyEntityStatRegenEffect.Update` adds `MaxValue x amount` each tick -> points = Value x Time x 100 (Chili 0.01 x 30 = 30; Spaghetti 0.0237 x 30 = 71).
- A plot: `PlantGrowthMinutes` 20 x the seed's GrowthTimeMultiplier (Fruit 1.75, Grain 1.5, Vegetables 1.0, Mushrooms 0.6), output 2-4 (EntityComponents.sbc FarmPlotLogic, PhysicalItems_Food.sbc). Seeds: 1 crop -> 1 seed (Blueprints_Food.sbc).
- Plant-only meals, plots per person fed: Spaghetti 1.91, VeggieBurger 1.99, Dumplings 2.01, Curry 2.79, Chili 3.53, FruitPastry 3.64.

### Hangar doors
**Answer.** AirtightHangarDoor "" is a 1 x 3 x 1 segment (7.5 m tall); a door is a row of them. It seals its Front and Back when fully closed (`MyAirtightHangarDoor : MyAirtightDoorGeneric`; `MyGridGasSystem.IsDoorAirtight`). Mount points: Top full (holds it to the lintel), Left/Right partial. Power 0.00001 idle / 0.001 moving.

### Vehicle sizes (Keen's own vehicles)
`research/tools/vehicle_sizes.py` -> `research/vehicle_sizes.tsv` (88 prefabs: Economy/Sales, LegacyContent/Economy/Sales, Respawn, planetary-encounter and scrap rovers; all grids, real block sizes and orientations, box in the main grid's axes).
- Small-grid ships (38): median 8.0 x 6.5 x 3.5 m (L x W x H), max 12.0 x 13.0 x 5.5.
- Small-grid rovers (11): median 6.8 x 4.4 x 3.8 m, max 11.0 x 5.5 x 5.6. (The legacy "Lunar Scout mk.2" record is the Eco Mk2 with its main grid on its side: left out.)
- Large-grid ships (28): median 42.5 x 32.5 x 18.8 m, max 92.5 x 62.5 x 35.

### Ramps
LargeBlockArmorSlope2Base (1 -> 0.5) and Slope2Tip (0.5 -> 0): the high side is the Front (full Front mount point on Base). A pair rises one cell over two cells = 26.6 deg.

## 2026-11-04 (v0.67.0): seats and the walk clip, for the city's residents
- "character" dummies read from Keen's models (research/tools/mwm_dummies.py; model space, m from the block centre; the character's back = the dummy's +Z):
  Desk.mwm (LargeBlockDesk) (0, -0.25, -0.73), faces model -Z; Bed.mwm (LargeBlockBed) (-0.14, -0.86, 0.60), faces model +Z;
  Toilet.mwm (LargeBlockToilet) (0.58, -0.10, -0.01), faces model -X; Bathroom.mwm (0.37, -0.10, -0.01), faces model -X.
- LargeBlockDesk is a Cockpit (desk and chair in one cell); LargeBlockDeskChairless has no seat. City mess tables are now LargeBlockDesk.
- Keen's walk.mwm (1.167 s cycle) does not slide at 1.50 m/s: tools/clip_speed.py with STANCE=0.05, all four foot points 1.49-1.51 m/s
  (looser stance thresholds mix in heel rise and give 0.7-1.2 m/s for the ankles: use the tight value).

## 2026-11-04 (v0.67.1): conveyor pieces (owner: use straight, 90 and T, not junctions everywhere)
- TypeIds (CubeBlocks_Logistics.sbc): ConveyorTube, ConveyorTubeCurved, ConveyorTubeDuct, ConveyorTubeDuctCurved = ConveyorConnector; ConveyorTubeT,
  ConveyorTubeDuctT, LargeBlockConveyor (junction) = Conveyor. In Sandbox.Game: MyConveyorConnector : IMyConveyorSegmentBlock (runs merge into one
  conveyor line); MyConveyor : IMyConveyorEndpointBlock (MyMultilineConveyorEndpoint: a node of the conveyor graph).
- Ports (detector_conveyorline dummies): tube +-Y; curved +X, -Y; T +-X, -Y; duct +-X; duct curved +X, -Y; duct T +-X, -Y.
- Seal: IsAirTight unset -> MyCubeBlockDefinition.InitPressurization: a cell face seals only when ONE mount point covers it whole (0.05 tolerance);
  PressurizedWhenOpen defaults true. Duct seals Front/Top/Bottom; duct curved Front/Top/Left; duct T Front/Top; plain tubes nothing; junction all (IsAirTight true).
- Bottoms that seal (one full mount point): LargeBlockFarmPlot, FoodProcessor, IrrigationSystem (both cells); LargeBlockLargeContainer only its middle
  bottom cell; LargeRefinery not (partial).
- City result (100 buildings, seed 3): 1911 junctions -> 124; 1572 tubes/ducts; 215 conveyor cells not needed (back to floor).
