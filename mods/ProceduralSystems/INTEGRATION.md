# Optional mod integration

[Discord](https://discord.gg/e6dnBMQmpR)

Procedural Systems now supports four other mods, and works exactly as it did
before when none is present. Nothing here is a dependency: no entry was
added to `metadata.mod`, so nobody is force-subscribed to anything.

- **Real Stars** (workshop `3152436752`) -- a real star for the system, and a
  day/night cycle for every world.
- **Terminus - Black Hole** (workshop `3481843850`), or any other mod that
  supplies a black hole planet generator -- a rare *Singularity* system with the
  black hole at the centre.
- **Rich HUD Master** (workshop `1965654081`) -- a settings terminal for the
  config, with sliders and checkboxes. The client is bundled under its MIT
  licence; see section 7.
- **TouchScreenAPI** (workshop `2668820525`) -- makes the LCD system map
  draggable and tappable. One client file is bundled under the permission in
  its own header; see section 8.

---

## 1. What you have to do

Nothing, if both mods are enabled in the world. Both integrations are wired to
the real values, read out of the mods' own files.

### Real Stars

Its API is reached over mod-message channel **635917436927**, taken from the
`RealStarsApiClient.cs` that ships inside the mod. `RealStarsApiChannel` in
config stays at `0`, which means "use the built-in id" -- it is an override for
the day Echthros changes the channel, not a blank you have to fill in.

It does require its two dependencies:

| | Workshop ID |
|---|---|
| Visual Overrides API | `3222232482` |
| Solar Blocks Override | `3240629702` |

Subscribing to Real Stars subscribes you to those, but **subscription is not
enabling**: Space Engineers does not add a mod to a world just because you own
it. All three have to be ticked in the world's mod list, or Real Stars will not
load and the handshake will time out -- which looks identical to a wrong channel
id. Real Stars' own docs also ask you to set `<OverrideFromConfig>` to `true` in
its config; that is its instruction, not ours.

Procedural Systems needs neither dependency itself. It calls Real Stars' API and
nothing else.

### Terminus

Its planet generator SubtypeId is **`Terminus (Black Hole)`** -- with a space and
parentheses. That is in the shipped `SingularitySubtypes` list, along with two
plainer spellings in case of a reupload. Its real `HillParams Max` is `0.01` and
its gravity is 100,000 g at falloff 3.6, all read from its own `Terminus.sbc`.

Nothing to configure. The mod finds it by scanning the loaded planet generator
definitions.

### If you would rather use the official API client

Delete `Data/Scripts/ProceduralSystems/RealStarsApi.cs`, drop Echthros's
`RealStarsApiClient.cs` in beside it, and repoint the calls in
`StarIntegration.cs` -- they all sit in the "Wrapped calls" region and use the
documented names. Ours differs from his deliberately in two ways, both
documented at the top of the file: it binds defensively instead of with hard
casts, and it does not echo the tamper-check dictionary back onto the channel.

---

## 2. Real Stars

### What it does

- **A star.** Generated from the seed like everything else: spectral class M, K,
  G, F or A on realistic weights, with radius, colour and brightness following
  from the class. It takes an inner orbit at half the innermost planet's
  distance -- **never the world origin**, which is where the game spawns the
  player. See section 4.
- **Day cycles.** Every world gets a rotation period, 16-90 minutes by default.
  The innermost planets are candidates for being near-locked -- a day so long the
  terminator barely moves -- and most moons are near-locked to their parent, as
  most real moons are. Retrograde spin is a coin flip. True tidal locking is not
  available: Real Stars' `API_SetPlanetInfo` hardcodes `DayCycleEnabled = true`
  and clamps the period to a minimum of one second.
- **Sun awareness in the commands.** `/procsys info` and `/procsys nearest` gain
  a `Sunlight` line with a plain verdict ("good", "marginal -- reactors advised",
  "effectively dark") taken from Real Stars' own weighted brightness at that
  point, and the live day length read back off the planet rather than the value
  we asked for.

### The star is generated whether or not Real Stars is installed

A `StarSpec` costs a few dozen bytes in the save and nothing at runtime. Storing
it unconditionally means a world that adds Real Stars later already has the star
its seed should have produced, rather than one invented on the day the mod was
installed.

### Tuning

```xml
<RealStarsEnabled>true</RealStarsEnabled>
<StarMinRadiusKm>250</StarMinRadiusKm>   <!-- radius, not diameter -->
<StarMaxRadiusKm>900</StarMaxRadiusKm>
<StarEffectBrightness>1.0</StarEffectBrightness>
<StarLightBrightness>1.0</StarLightBrightness>
<StarDamageRadiusFactor>1.6</StarDamageRadiusFactor>  <!-- 0 = no star damage -->
<StarGravityG>15</StarGravityG>                       <!-- 0 = decorative -->
<StarGravityFalloff>5.0</StarGravityFalloff>

<StarRadiationStrength>1.0</StarRadiationStrength>    <!-- 0 = no solar radiation -->

<DayCyclesEnabled>true</DayCyclesEnabled>
<MinDayMinutes>16</MinDayMinutes>
<MaxDayMinutes>90</MaxDayMinutes>
<TidalLockInnerCount>2</TidalLockInnerCount>
<MoonTidalLockChance>0.55</MoonTidalLockChance>
```

### Radiation, and why airless worlds kill you

Real Stars has a second damage system besides the incineration sphere, and it
reaches the whole system: `SunRadiationSource` deals `Radioactivity` damage,
and it protects you in proportion to **air density** --
`GetAirDensity(position) * SolarRadiationProtectionFactor`. On a body with no
atmosphere that product is zero, so standing in daylight on an airless world is
lethal however far from the star you are.

This generator makes a lot of airless worlds: Cratered, Basin, Rift, Moon,
Europa, Titan. So the mechanic is much more present here than in a stock
system, and it is the likeliest thing to kill somebody who has not gone
anywhere near the star.

`StarRadiationStrength` is the dial. `1.0` is Real Stars' own default, `0`
turns solar radiation off entirely **without** touching `SunDamagePlayers`, so
the incineration sphere near the star still works. It is applied when the star
is created; to change it on a world that already has one:

```
/procsys star radiation 0.4
```

That takes effect immediately and is admin-gated with `reseed`. Put the same
number in `StarRadiationStrength` to make it stick for new worlds.

`SpawnStar` takes no radiation argument -- it hardcodes 1.0 into the StarInfo it
builds -- so this is necessarily a second call, and it is only made when the
configured value differs from 1.

If `InnerOrbitKm` is turned down far enough that a 900 km star would not fit,
the **star** shrinks -- the planets are never moved. The config validator warns
when that is about to happen, because "my star is tiny" points nowhere near the
setting that caused it.

---

## 3. Singularity systems

Roughly 8% of seeds produce a system with a black hole at the centre instead of
a star at the centre -- but only when a black hole planet generator is actually
loaded. Where the mod is absent the archetype simply never rolls.

The star is still there. It takes an inner orbit around the black hole rather
than the origin, so the system reads as a star captured by something heavier.

### The SubtypeId

For Terminus it is already correct: `Terminus (Black Hole)`. It was worth
getting from the file rather than guessing -- an earlier build of this shipped
`Terminus`, `BlackHole` and `Terminus_BlackHole`, and matched none of them.

For any other black hole mod, run the scanner rather than guessing:

```
python scan_planets.py --workshop
python scan_planets.py "C:\...\workshop\content\244850\3481843850"
```

It recognises a black hole by its gravity (anything at or above 50 g), prints a
ready-made `<Singularity...>` block with the real `SubtypeId`, `HillParams`,
gravity and falloff, and deliberately leaves that subtype **out** of the
generator-pool block -- a black hole drawn as an ordinary planet would land on a
normal orbit with nothing kept away from it.

### The clearance radius is derived, not typed in

This is the part worth understanding. SE models planet gravity as

```
g(r) = g_surface - (R_surface / r) ^ falloff        for r > R
```

so the radius at which the field falls to a chosen threshold is

```
r = R_surface - (g_surface / g_threshold) ^ (1 / falloff)
```

For Terminus at its shipped 100,000 g, falloff 3.6, 120 km across, and a 0.05 g
threshold, that is **about 3,376 km**. No planet is generated inside it, and the
star sits on it.

It is computed rather than hardcoded so that changing the size or the gravity in
config moves the clearance with it. A hand-picked "3,400 km" would be silently
wrong the moment anyone set `SingularitySizeKm` to 300.

```xml
<SingularityEnabled>true</SingularityEnabled>
<SingularityChance>0.08</SingularityChance>
<SingularityName>Terminus</SingularityName>
<SingularitySizeKm>120</SingularitySizeKm>
<SingularityHillMax>0.01</SingularityHillMax>
<SingularityGravityG>100000</SingularityGravityG>
<SingularityGravityFalloff>3.6</SingularityGravityFalloff>
<SingularitySafeGravityG>0.05</SingularitySafeGravityG>
<SingularitySubtypes>
  <Subtype>Terminus (Black Hole)</Subtype>
  <Subtype>Terminus</Subtype>
  <Subtype>BlackHole</Subtype>
</SingularitySubtypes>
```

`SingularitySubtypes` is an **alias list**, not a random pool: the first entry
that is actually loaded wins. List every spelling you might meet -- a reuploaded
copy of a planet mod carries a different `SubtypeId`.

### How the black hole behaves in-game

- Purple GPS marker reading `SINGULARITY ... EVENT HORIZON -- 100,000g, no air, no
  ore, no return`.
- Excluded from moons, rings, ore lookups and the GPS temperature ramp.
- Excluded from `/procsys find` trait matching -- its survey line contains the
  words "no air", so without that exclusion `/procsys find airless` would
  cheerfully route someone to the nearest event horizon.
- `/procsys travel` prints the distance and then says what is actually there.
- `/procsys goto` warns once and needs the command repeated before it teleports
  you.

---

## 4. Existing worlds are never retrofitted

Layout format v5. A v4 save is migrated with **no star, no day cycles and no
black hole**, on the same rule that governs every other migration in this mod:
never change a system somebody has already built in.

The black hole is the obvious case -- it needs thousands of kilometres of
clearance and every existing planet is inside that. The star is less obvious and
is refused for a concrete reason: Real Stars replaces the skybox sun, so
dropping a star into a running world moves where the light comes from, re-lights
every base and kills or revives solar arrays depending on which way they happen
to face.

To get any of it on an existing world:

```
/procsys reseed <seed>
/procsys reseed confirm
```

which destroys and regenerates the system, exactly as it always did.

---

## 5. `/procsys star`

The integration's failure mode is **silence** -- no star appears, no error is
thrown, and the world plays as if the mod were not there. That is the right
behaviour and it is indistinguishable from "it's broken", so one command says
which:

```
=== Real Stars ===
Mod in world : yes (workshop 3152436752)
API          : connected on <channel>, 8 method(s) bound
Star         : class G, radius 612km, spawned (id=...)
Position     : 0 km from the origin
Gravity      : 15g, falloff 5 (read from the entity)
Day cycles   : 14 turning, 5 tidally locked, 0 pending
Singularity  : 'Terminus' available, 8% per seed, clearance 3,376km
```

Gravity is read back off the live entity, because "we called SpawnStar" and
"there is a star out there with the gravity we asked for" are different claims.

---

## 6. Verification performed

The generator was compiled and run outside the game against a stub of the SE
API, with real vector maths:

- **200 seeds, byte-identical to the previous generator** when no black hole
  generator is available. The Singularity roll uses its own RNG stream (11) and
  the archetype weight table is untouched, so a seed anyone wrote down still
  produces the system they saved. The star and day cycles draw on streams 9 and
  10 for the same reason.
- **4,000 seeds with the black hole available, zero invariant failures:** the
  exotic body is always index 0 and at the origin; the archetype and the exotic
  body always agree; no planet or moon is ever inside the clearance radius; no
  moon orbits the black hole; no ring surrounds it; every star is in range and
  classified; every day length is sane. Singularity rate 8.28% against a
  configured 8%.
- **Star/body overlap, 3,000 seeds each on three configurations** including
  giant stars (3,000-9,000 km) and pathologically tight orbits. Stock defaults
  and giant stars: zero overlaps. Tight orbits: four, in a configuration whose
  planets already overlap each other before any star exists.
- **Config and layout XML round-trip**, including the new `StarSpec` and the
  alias list.

Everything about the two integrations was then re-derived from the mods' own
files rather than from their documentation, after a live test showed the
documentation was not enough:

- The planet definition scan used `GetAllDefinitions()`, which does not contain
  planet generators. It returned zero on a world with a dozen loaded -- a scan
  that "succeeds" and finds nothing, which reads as authoritative. Now uses
  `GetPlanetsGeneratorsDefinitions()`.
- `SpawnStar` returns `MyPlanet`, not void; `GetSunInfoAtPosition` returns three
  items, not two; the dictionary keys carry no `API_` prefix. All three would
  have failed to bind silently.
- Real Stars ignores the `radius` you pass to `SpawnStar` when creating the
  body: it always spawns a fixed 19 km `RealStar` voxel and keeps your radius as
  the visual and gameplay figure. It also forwards the position to `SpawnPlanet`
  as a min corner, so the star lands ~28 km off unless you pre-compensate.
- Terminus's SubtypeId is `Terminus (Black Hole)`, and its `HillParams Max` is
  `0.01`, not the `0.05` this shipped with.

One inference remains: the `MyTuple` field meanings for `GetPlanetInfo` are
taken from `SetPlanetInfo`'s parameter order. Every caller treats a false first
item as "no answer", so a wrong reading degrades to reporting our own stored
values rather than someone else's numbers as fact.

---

## 7. Rich HUD Master, and the settings terminal

With Rich HUD Master installed the config gets a real terminal: sliders for
every ranged number, checkboxes for every flag, grouped into eight sections.
Without it the config file and the `/procsys` commands are unchanged.

### The menu is built from the config, not from a second list

`SettingsCatalog` reads the setting names and values out of the SERIALISED
config and the ranges out of the `Clamp` calls that already validate them.
There is no hand-maintained table of controls to fall out of step with the
config, which is the failure this arrangement exists to prevent.

A setting with no declared range gets no slider. Guessing a range would let a
player pick a value that `Validate()` then silently overrides, and a control
that lies about what it did is worse than no control.

### Moving a control writes the file and stops

It does NOT regenerate anything. Layout settings take effect on the next
`/procsys reseed`, which re-reads the file, or on the next world.

### Absence is safe

`RichHudClient.Init` sends one mod message on channel `1965654081`. With no
Master present nothing handles it, no exception is raised, and the callback
never fires, so nothing is built. A player who installs Master later gets the
menu without doing anything: Master broadcasts on the queue channel when it
loads and the client re-sends its registration.

### What is bundled, and on what terms

The Rich HUD Framework client is bundled under its MIT licence (Copyright 2021
Zach Hembree), with both `LICENSE` files kept beside the code. MIT permits
this; the notice is the condition, and it is met.

The only file in this mod that names a Rich HUD type is
`Integration/RichHudMenu.cs`. `RichHudApi.cs` decides what the menu contains
with no reference to any UI framework, so the offline regression can check it
with Rich HUD absent entirely.

---

## 8. TouchScreenAPI, and why no dependency is declared

The LCD system map is touchable when TouchScreenAPI is installed: drag to pan,
tap a world to select it, on-screen zoom buttons. Without it the map draws,
cycles through the bodies on its own, and answers Custom Data exactly the same.

### Absence is safe, and this was read rather than assumed

`TouchScreenAPI.Load()` registers a message handler on channel `2668820525` and
sends one request on it. With their mod absent nothing answers, no exception is
raised, nothing is written to the log, and `IsReady` simply stays false. The
map never asks it anything else.

It also means a player who installs it LATER gets touch on their next world
load without doing anything.

### What is bundled, and on what terms

`Data/Scripts/ProceduralSystems/Lima/Api/TouchScreenAPI.cs` is Adriano Lima's
client file, copied byte for byte with its header intact. That header says, in
the author's words:

> Copy this file to your mod, and add TouchScreenAPI mod as dependency.

The first half is the permission this relies on. The repository carries no
LICENSE file, so nothing else in it is free to take, and nothing else is
taken -- not the `Touch/`, `Utils/` or `Apps/` folders, and not the 61 KB
`TouchUiKit`. The map draws its own widgets; all that is wanted here is the
cursor and the buttons.

The second half is declined deliberately. This mod declares no dependencies,
and it costs their mod nothing: with it installed everything works, and without
it this mod asks nothing of anybody.

### Registration is owned by a session component

`TouchGate` loads the API once per session from `TouchGateComponent`, not from
the surface script. Surface scripts are constructed per screen, and each one
registering its own handler on the same channel would be wrong. Screens ask
`TouchGate` for a reading and hand their `TouchScreen` back on `Dispose`.

Skipped entirely on a dedicated server, which draws no screens and has no
cursor.

---

## 9. Files

New:

| File | Purpose |
|---|---|
| `ModCompat.cs` | Is that mod here? Workshop id **and** definition scan, with a documented fallback when neither can answer. |
| `RealStarsApi.cs` | Mod-message client for the Real Stars API. The reconstruction described in section 1. |
| `StarIntegration.cs` | Policy: spawn or adopt the star, push day cycles, answer sun queries. Server-side, deferred, backs off when done. |
| `Galaxy/SystemMapView.cs` | The LCD map's arithmetic: projection, fit, zoom about the cursor, hit testing, info text. Names no game type, so the offline regression covers it. |
| `Galaxy/SystemMapData.cs` | Where a screen finds the layout. The session publishes; screens pull. |
| `Galaxy/MapOptions.cs` | The map's Custom Data, read side: `Body`, `Zoom`, `Cycle`, `ShowFaction`, `Density`. |
| `Galaxy/MapOptionsWriter.cs` | The same text, write side, for the terminal controls. Section boundaries match `MapOptions` exactly, because a writer that disagrees edits lines the script is not reading. Names no game type, so the offline regression covers it. |
| `Galaxy/FleetData.cs` | Faction positions, built per recipient on the server. |
| `Integration/SystemMapScript.cs` | The text surface script itself. Sprites only; the thinking is in `SystemMapView`. |
| `Integration/TouchGate.cs` | Optional touch, and the session component that owns its lifetime. |
| `Integration/MapTerminalControls.cs` | The map's settings as real terminal controls on the block. A front end on Custom Data: nothing new is stored, synced or persisted. |
| `Lima/Api/TouchScreenAPI.cs` | Adriano Lima's client file, unchanged. See section 8. |
| `RichHudApi.cs`, `Integration/RichHudMenu.cs` | The settings terminal, split the same way: model without the framework, drawing with it. |
| `SettingsCatalog.cs` | Setting names, ranges and types, read off the serialised config rather than kept in a second table. |

Also changed for the map: `vanillaize.py` (rewrites `MapTerminalControls.ScriptId`
alongside the `MyTextSurfaceScript` attribute -- miss it and the vanilla edition's
controls match no block and never appear, with no error anywhere), `Net.cs`
(`FleetPositions` message, `BroadcastLayout`),
`Session.cs` (`_layout` is a property that publishes, fleet push, reseed push),
`GpsManager.cs` (bot filter), `PlayerJoinHandler.cs` (bot filter),
`ModConfig.cs` (`IncludeStockPlanets`), `PlanetDiscovery.cs` (`IsStock`).

Changed: `SystemLayout.cs` (v5, `StarSpec`, `BodyClass`, cycle fields),
`SystemGenerator.cs` (Singularity archetype, star and cycle generation),
`ModConfig.cs` (both config sections, derived clearance), `Session.cs`
(lifecycle, v4->v5 migration, runtime resolution), `PlanetGeometry.cs`
(exotic metadata and trait exclusion), `GpsManager.cs` (star and hazard
markers), `CommandHandler.cs` (`/procsys star`, hazard guards, sun lines),
`scan_planets.py` (`--workshop`, falloff parsing, Singularity block).

## 10. The terminal controls

`Sandbox.ModAPI.Interfaces.Terminal` is whitelisted for mods at **namespace**
level -- verified by reading `AllowSandboxNamespaces` out of
`SpaceEngineers.Game.dll`, the same way every other claim in this document was
checked. This is the game's own terminal API. Nothing is bundled and no other
mod is involved.

**They are a front end on Custom Data, not a second source of truth.** Every
getter parses `block.CustomData`; every setter rewrites one key in it through
`MapOptionsWriter`. The alternative -- a block component holding the five
values, synced over the network -- was rejected because it gives the mod two
copies of the same settings, and two copies disagree within a week: the player
edits the text, the checkbox still shows the old value, and one of them wins on
next load with nothing to say which.

What that choice buys:

* Screens configured by hand before the controls existed keep working, and come
  up showing what was typed.
* `CustomData` is already synchronised by the game, so multiplayer needs no
  message, no channel and no server code.
* The surface script already re-reads Custom Data twice a second, so a control
  takes effect with nothing wired to it.
* Nothing new is persisted, so a world saved with this build loads on the one
  before it.

**Registered against `IMyTerminalBlock`, hidden by a predicate.** A text
surface can live on an LCD, a cockpit, a console, a control seat and more, and
that list grows with the game. Registering per block type would silently miss
whatever Keen adds next. Instead each control is registered once against the
common base, and `Visible` asks the only question that matters: is one of this
block's surfaces running our script? Everywhere else they do not appear.

**Per block, not per surface.** Custom Data belongs to the block, so a cockpit
with four map screens shares one set of settings. That is what the text box
already did; matching it is the point.

**The risk this carries, and what guards it.** Custom Data is a shared box.
A careless writer does not break our screen -- it silently deletes another
mod's configuration, and the player has no way to know which mod did it.
`regress/MapWrite.cs` is weighted accordingly: a key with our own name in a
following `[Section]`, a section before ours, free text, duplicate keys at
either end, unknown keys inside our own section, CRLF, and the Reset button.
Eight mutations of the writer were each confirmed to make it fail before it was
called done.
