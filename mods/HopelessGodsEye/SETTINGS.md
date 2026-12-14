# Hopeless God's Eye - settings

Put these lines in the screen block's **Custom Data**, under `[GodsEye]`.
Every key is optional. The values shown are the defaults. Text panels that run
the script also have a **God's Eye** section in the terminal that writes these
keys for you.

```
[GodsEye]
Role=main
Mode=normal
```

## Look

| Key | Default | Values |
|---|---|---|
| Mode | normal | normal, crt, nvg, flir, noir, sat |
| Palette | ironbow | ironbow, whitehot (FLIR colours) |
| Tint | none | none, amber, green, blue, red, cyan, #RRGGBB |
| Scanlines | auto | auto (CRT and NVG), on, off |
| Heat | on | FLIR: real block heat glows on the live picture |

## Camera

| Key | Default | Values |
|---|---|---|
| Role | main | main, map (top-down, wide), chase, intel (contact board), sky (looks up), holo (hologram), system (system map) |
| Tilt | 55 | 20..90 degrees below the horizon (90 = straight down) |
| Orbit | 4 | degrees per second; 0 holds still |
| Zoom | 1 | multiplies the camera distance (0.1..50) |
| Follow | orbit | orbit, chase, fixed |
| Cycle | 20 | seconds per target; 0 stays on one |
| CycleRange | 20km | contacts farther than this are skipped |
| Target | (empty) | pin the camera to a contact whose name contains this |
| Show | all | all, own, friendly, hostile, neutral |
| Sort | threat | threat (hostiles first) or distance |

## Picture (plugin)

| Key | Default | Values |
|---|---|---|
| Feed | auto | auto, quarter, half, full, 0.25..1, off |
| Layout | pip | single, pip (inset), split |
| Inset | auto | auto, overview, close, self |
| Wall | (none) | `name col row cols rows`, e.g. `bridge 1 0 3 1`; screen 0 0 leads |

## Marks and panels

| Key | Default | Values |
|---|---|---|
| Hud | on | panels and readouts |
| Contacts | on | the contact list |
| MiniMap | on | top-down radar in the view |
| Labels | 5 | name tags on the nearest contacts (0..20) |
| Trails | on | trails behind contacts; TrailColor=speed or relation |
| Vectors | on | velocity vectors; VectorSec=30 how far ahead |
| Paths | on | fall path and impact time for airborne contacts (if unpowered) |
| Rings | on | range rings round the target |
| WeaponRings | on | your turret ranges |
| Waypoints | on | your GPS markers |
| FactionTags | on | faction tag before names, colour stripe in lists |
| Damage | on | damaged blocks on the target |
| Replay | 600 | seconds of history kept for REPLAY (60..3600) |
| RouteAlt | 50 | ROUTE points stand this high over the ground (m) |

## Touch and control

| Key | Default | Values |
|---|---|---|
| Touch | on | on, off, calibrate |
| TouchRange | 6 | metres (1..50) |
| Keys | on | number keys and arrows while you aim at the screen |
| Link | (empty) | screens with the same name share their target lock |

## Alarm

| Key | Default | Values |
|---|---|---|
| Alarm | (empty) | a block or group name on this ship to switch on |
| AlarmOn | both | both, collision, hostile, off |
| AlarmRange | 3km | hostile distance that raises the alarm |

## Spoken alerts (plugin)

| Key | Default | Values |
|---|---|---|
| Voice | on | collision, hostile and all-clear alerts, heard near this screen |
| VoiceTheme | ryan | ryan (sarcastic, in the style of Jon Ryan) or plain |
| VoiceRange | 30 | metres from the screen |
| VoiceVolume | 80 | 0..100 (times the game volume) |
| VoiceName | (empty) | part of an installed Windows voice name (overrides the preset's voice) |
| VoicePreset | auto | the made voice: auto (named like VoiceTheme), none (plain Windows voice), a built-in voice (ryan, plain, deep, radio, android, young, giant) or a preset saved by the Voice Lab |

### Made voices

The screen does not use the Windows voice as it is. The Windows voice says the
line into memory, and the preset changes it into a new voice: pitch, body
(formant), speed, intonation, line ending, jitter, drift, pauses, breath, air,
EQ, radio, drive, compressor and room. A collision line comes out faster and
higher (Urgency); "all clear" falls at the end.

Make your own voices with **HopelessVoiceLab.exe**: choose a Windows voice and
a line, move the sliders, listen, then "Save as...". The preset goes to
`%AppData%\SpaceEngineers\Storage\HopelessGodsEye\voice\presets\<name>.voice`.
On the screen, set the terminal "Made voice" to that name, or `VoicePreset=<name>`.
The Voice Lab uses the same sound code as the plugin.

Own recordings play instead, when present:
`%AppData%\SpaceEngineers\Storage\HopelessGodsEye\voice\<theme>\collision.wav`, `hostile.wav`, `clear.wav`.

## System map (Role=system)

The whole system on one screen: every planet and moon, your ships, contacts,
GPS points, bookmarks and Hopeless Encounters sites. One zoom goes from the
whole system down to 30 m. Over the live picture (plugin) the real planets are
rendered; the map adds names, gravity edges and markers. Without the live
picture (the mod, or Feed=off) the planets are drawn as discs.

- **Touch** a planet, ship, GPS point or encounter: the camera flies there and it
  becomes the route destination. Touch a number (a group of contacts) to zoom in.
- **FIT** shows the whole system. **-** and **+** (or the mouse wheel) zoom.
- **ROUTE panel:** distance, time at your speed now and at the speed limit,
  hydrogen needed and in the tanks (EST until it is measured in flight), where
  the route leaves and enters gravity, and dangers near the route (planets in
  the way, asteroids, hostiles, hostiles seen there in the last hour, encounter
  sites). **GPS** makes GPS markers, **FLY** sends the points to your remote
  control's autopilot, **CLEAR** removes the route.
- Gravity edges (0.05 g) are measured from the game's own gravity.

| Key | Default | Values |
|---|---|---|
| MapHistory | on | hostile sightings of the last 4 hours, fading with age |
| MapOre | on | ore found by SURVEY, under each planet's name and in the left column |
| MapOwners | on | stations and large grids by faction tag, per planet |
| MapEncounters | on | Hopeless Encounters sites (read from its saved state, never changed) |
| HoloView | ship | ship, or system: Role=holo shows the system as a hologram (SYSTEM / SHIP buttons on the holo) |
| VoiceNav | on | spoken: leaving and entering gravity, asteroid fields, route set |

The HIST, ORE, OWN and ENC buttons switch a layer off on the screen for now.

## Drawn view only (mod, without the plugin)

| Key | Default | Values |
|---|---|---|
| Resolution | auto | auto, low, medium, high, or 2..32 px |
| Budget | 6 | ms per frame the auto resolution aims for |
