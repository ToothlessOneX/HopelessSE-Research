# Hopeless Fathom handoff (2026-11-06, for the next assistant)

Fathom = David's Space Engineers WORKSHOP MOD (ModAPI C# scripts, Mods\HopelessFathom). Goal: make it behave as close as possible to his
Hopeless Waters PLUGIN, then release on the Steam Workshop. Rules: never launch the game (David tests); measure, never guess; log/probe
everything; back up live files before replacing; read back sha256 after install; answer short (ASD-STE100).

## Done AND installed in the live mod folder
1. Hopeless Astronaut code only runs when the character uses a Hopeless_Astronaut* controller; chat nag removed (log only).
2. WaterTypes.cs: water colour/clarity by type and place (Waters' WaterOptics: Pitarch 2019 Kd/Secchi, FU hues). Underwater fog light
   falls by the water's Kd, floor 0.12 light / 0.02 colour (never black). /water type on|off.
3. WaterManifest.cs + Lakes.cs: Fathom reads the plugin's own water manifests (Data/Hydro/<Planet>.hydro, copied from
   %AppData%\SpaceEngineers\HopelessWater\manifests by tools/sync_manifests.py) and places sea + lakes exactly where Waters does
   (identity check: 300k directions per planet, 0 differences). No file -> Fathom's own basin search. /water manifest.
   Installed: EarthLike.hydro, Alien.hydro.

## Done, committed (c77f5cb), NOT installed (this package, folder new/)
- Planets: EarthLike, Alien, Mars, Pertam, Titan enabled by default (EarthLike.Subtypes); old world lists migrated once (header line).
  Europa, Moon, Triton have no water in the plugin either.
- Mars.hydro, Pertam.hydro, Titan.hydro added to Data/Hydro.
- WaterLiquids.cs: each body's liquid from the manifest: salt sea (sea_water), lakes fresh 1000, methane 447 (NIST 94 K), bloom 1020.
  All buoyancy/drag/pressure sites use WaterLiquids.At(position) instead of Liquid.Water.
- Methane/bloom look = Waters LiquidFog (methane K 0.15, hue 1/0.47/0.12; bloom K 1.0, hue 0.59/1/0.35).
- Ice: manifest climate at body level vs the liquid's freeze point (sea -1.92, fresh 0, methane -182.48, bloom -1.5).
- Compiles with mcs against game DLLs. Whitelist note: MemoryStream is NOT allowed in mods; BinaryReader/Stream/System.Text are.
TO INSTALL: copy new/*.cs to Mods\HopelessFathom\Data\Scripts\HopelessFathom\ and new/Hydro/*.hydro to Mods\HopelessFathom\Data\Hydro\
(back up the live files first; the git history in the tgz also has the installed versions). Then David loads a world and the log (Storage\HopelessFathom_HopelessFathom\Fathom.log and
SpaceEngineers_*.log) is checked for: "lakes: MANIFEST", "water type:", whitelist errors, "water selection:".

## Still to do (in order)
1. Install + David's in-game test of the above (check script whitelist errors in the SE log first).
2. Rim re-solve like Waters (SheetLakes.Manifest.cs: lower a lake to its rim when its level would run out; wet must join the outline).
3. Lake ice, splashes, ripples from Waters (only mod-safe parts; no shaders).
4. Feature ideas (owner approved, in this order: a, b, c, then d, then e). Skip Biosphere support: Biosphere is a plugin, not released for a while.
   a. Go-to-water command: nearest lake / sea / frozen lake on any watered planet, from the manifest's lake list (like Waters' /water frozen).
   b. Toxic bloom lakes on Alien: suit damage first, then health (Waters Toxic.cs); soft blue-green glow at night where disturbed, with billboards.
   c. Titan methane: ships and players sink (447 kg/m^3); methane ice sinks (FloatingIce false); cold damage to an unsealed suit.
      Also: depth/pressure instruments show the liquid and its real pressure.
   d. Seasons: the manifest climate (mean C, day range, rain, evaporation, warm month) drives ice that grows and melts through the year
      (Waters IceSeason / SeaIce.Today); rain/evaporation can set spray, foam and clear/muddy water.
   e. Modded planets like Waters: read the planet's height + material maps with ReadBinaryFileInGameContent / ReadBinaryFileInModLocation,
      decode PNG with our own inflate (MemoryStream and System.IO.Compression are not allowed), run Waters' planet model
      (projects/waters/src/Water/model: PlanetModel, CellGrid, Science, Painted, Cube) in the mod. Largest item.
   More ideas (approved to list; do after a-e unless David reorders):
   f. Walkable ice: Waters IceModel (thickness, Freeboard, Walkable) -- a crust thick enough stops the waves and holds players and ships.
   g. Sound by liquid: WaterAudio changes for methane (thin) and bloom (thicker); use the fluid table's density and viscosity.
   h. Far lakes in their own colour: give every manifest lake its WaterType at load, not only the lake under the camera.
   i. Salt vs fresh float height: sea 1027, lakes 1000 kg/m^3 -- add a probe line that logs a grid's float height so it is measured.
   j. Lake facts command: type, area, depth, temperature, liquid, outlet/closed of the lake you stand in.
   k. Seasonal clarity: warm lowland lakes greener in summer, clearer in winter (with d).
   l. Ice sounds and cracks: ice creaks when it is thin and a player walks on it (Waters IceModel thickness).
   m. Snow on frozen lakes: white cover when the climate's day range stays under 0 C.
   n. Waves by planet: wind and gravity per planet (Titan low gravity -> taller, slower waves; JONSWAP already in SeaState).
   o. Evaporation haze: thin mist billboards over warm water on cold mornings (manifest mean temp + day range).
   p. Drown and pressure by liquid on every planet: crush depth and air time use the body's liquid density.
   q. Lake map on an LCD: draw the manifest's lakes and sea around the player on a text panel (mod-safe sprites).
   r. Tides: the moon's direction (it is an entity) moves sea level a little; use published tide ranges, cite them.
   s. Wakes behind boats and swimmers: billboard V-wakes from speed (Kelvin wake angle 19.47 deg, published).
   t. Rain rings on water: when the weather says rain, small ripple billboards near the camera.
   u. Underwater bubbles: from the player's suit and from damaged hull blocks under water.
   v. Floating debris: loose items and small grids float or sink by the body's liquid density.
   w. Water in O2/H2 generators: a block next to or under water can take water ice from frozen lakes; check game mechanics first.
   x. Shore foam lines by beach type: SeaBed already reads sand/rock/ice; foam bands follow the shore slope.
   y. Storm surge: high wind raises the sea level at the shore for a while (published surge per wind speed).
   z. Fog banks over cold sea: sea fog where warm air meets cold water (manifest climate).
   aa. Splash sounds by size: falling grids/players make splashes and sounds scaled by mass and speed.
   ab. Swim speed by liquid: Swim.SpeedMs already takes density; check methane and bloom values in game.
   ac. Thermal shock: hot thrusters under water make steam billboards; cold methane frosts nearby blocks (visual only).
   ad. Fathom status panel: one command with water source, planet, liquid, type, ice, fog density and frame cost.
   ae. Water pressure on hull blocks: deep blocks take slow damage past a crush depth set by the liquid's density (check block integrity mechanics first).
   af. Diving lights: underwater view dims by the liquid, so helmet and spotlights matter more; log light reach per liquid.
   ag. Icebergs: floating ice billboards/grids drift on the sea near the ice edge (manifest climate).
   ah. Submarine ballast: a block/script that takes in or pushes out water to change a grid's mean density (Archimedes; Fathom's GridBuoyancy).
   ai. Water drag on grids by shape: drag from the grid's cross-section in the flow direction, per liquid (WaterPhysics drag already exists).
   aj. Propellers/water thrusters: thrust only when the block is submerged, scaled by liquid density (check thruster mechanics first).
   ak. Sonar on an LCD: depth under the keel and the lake bed profile, from ground radius vs water level.
   al. Multiplayer check: every new feature runs on the server for physics and on clients for visuals; log which side ran it.
   Rivers stay out: no river work until David says so.
5. Workshop package: tools/release.sh; foam atlas 22 MB must be split for transfer. Never ship the private watermark register.
Source: this tgz (includes .git). Waters source: repo ToothlessOneX/HopelessWater, projects/waters.

## How Waters does pressurised rooms under water (port this into Fathom)
Source: projects/waters/src/Worlds/DryRoom.cs (+ RoomMask.cs, shader part not portable).
1. THE TEST (the game's own): the camera is "in a dry room" when the grid cube at the eye point belongs to an AIRTIGHT oxygen room
   whose oxygen level is at least 0.05 (DryRoom.Pressure). A hole, a projection or an empty airtight room does NOT count.
   Waters reads MyOxygenRoom.OxygenLevel (plugin, Sandbox.Game.GameSystems). For the MOD use ModAPI calls instead and verify each
   against the whitelist: IMyCubeGrid.IsRoomAtPositionAirtight(Vector3I) and
   MyAPIGateway.Session.OxygenProviderSystem.GetOxygenInPoint(Vector3D). CAREFUL: Fathom registers its own oxygen provider
   (FathomOxygenProvider.cs) -- make sure the room test reads the grid room, not Fathom's own underwater value.
2. CACHE: the answer is reused while the eye stays within 0.2 m, so fog, wash and breath checks in one frame share one grid query.
3. WHAT IT SWITCHES: when the eye is in a dry room, no underwater fog (FogOff), no underwater sheet/motes/shafts, no drowning,
   no buoyancy for the character. Water outside the windows still draws.
4. THE WATER LINE INSIDE: when a room floods/drains, Waters draws a real water sheet inside: one quad per interior air cell at the
   current level (so it follows the room's shape), level moving over DrainSeconds = 4 s, max 1024 quads. Cell list copied on the
   game thread (oxygen room is game state); quads built on a worker; game thread only submits finished triangles.
5. Do it in third person too (camera position and character position both tested). Log every state change ("dry room: in/out,
   grid, cell, oxygen").

## DAVID'S GOAL FOR RELEASE: "set up good enough that I don't have to touch it again"
So: ship FEW features and make them unbreakable. Release scope = installed items + new/ package + rim check. Leave the feature
ideas (a-al) out of 1.0 unless one is small and fully tested; every extra feature is a future bug report.
Release checklist (each must PASS before upload):
1. No script whitelist errors in the SE log (one error kills ALL Fathom scripts).
2. Every new path has a fallback that runs when it throws (log it once, never crash, never spam chat).
3. No chat messages except replies to commands. Nothing nags.
4. Dedicated server + 2-player multiplayer: physics on server, visuals on clients, no desync, no errors.
5. Save, reload, leave and rejoin: fog and weather overrides are always restored (FogOff), no leaks, no stuck state.
6. Performance: water draw + physics within budget on David's PC; log the numbers (/water perf).
7. Works alongside Hopeless Waters plugin? Decide: Fathom should STEP ASIDE when the plugin is loaded (one water only).
8. Works alongside Jakaria's Water Mod? Decide: detect it and step aside, log why.
9. Modded / unknown planets: fallback basin search or no water -- never an error.
10. Third person works for every effect.
11. Workshop page states: what it does, which planets, known limits, "no support planned" if David wants that.
