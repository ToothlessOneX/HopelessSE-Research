# PlanetLab Studio (Standalone)

Create seamless, game-ready Space Engineers planets on your own machine and export them directly as playable Space Engineers mods.

## Highlights
- **22 Planet Archetypes** — including the **Tectonic** plate-tectonics generator paired with Earth's **ETOPO5** hypsometric curve.
- **Geologically Gated Relief, Folded Strata, Karst & Dry-Slope Micro-Relief** — folded highland ridges, dipping sedimentary cliffs, humid limestone sinkholes, and arid badland ribs that keep lowlands rover-friendly.
- **Spherical D8 Rivers, Inland Lakes & Polar Cryosphere** — Priority-Flood hydrology with riparian corridors, natural inland lakes (frozen at high latitudes), and shallow-ice glacier caps across all 6 cubemap faces.
- **Whittaker Climate & Solar Slope Aspect** — 3-cell winds, upwind ocean moisture, rain shadows, solar aspect, and riparian riverbanks mapped cleanly onto `_mat.png` channels.
- **5 Live Globe Inspection Overlays & Interactive Globe Probe** — switch between **Surface**, **Slope Heatmap**, **Hydrology (Lakes/Rivers/Ice)**, **Climate Biomes**, and **Ore X-Ray** right on the 3D globe, and hover anywhere for real-time lat/lon, elevation, slope, climate, and ore readouts.
- **Per-Ore Mix Designer** — choose curated ore mix presets or tune individual ore weights from 0.0x to 3.0x per archetype.
- **Atmosphere, Sky & Gravity Designer** — choose curated sky scatter presets (Earth Azure, Mars Ochre, Titan Amber, Alien Emerald, etc.) or tune gravity, oxygen, density, and temperature directly into the exported `.sbc`.
- **Share Codes, Studio Card & PlanetSculpt** — copy/paste compact `PL1:...` recipe codes, export 1024x512 Workshop Studio Card PNGs, or hand off directly into **PlanetSculpt Studio** (11-brush spherical sculpting).
- **Built-In 80° Wall Guard** — gnomonic sampling-slope repair and 75° narrow-fin protection across every face, diagonal, and cube border.

## Requirements
- **Python 3** (with `tkinter`, included in standard python.org Windows/macOS installers)
- **NumPy** (`pip install numpy`) — zero other dependencies!

## Quick Start
1. Extract **all files** from the ZIP before launching (do not run `.cmd` from inside Explorer's zip preview).
2. Double-click **`PlanetLab.cmd`** (or run `python -B planetlab.py`).
3. Pick an archetype (try **Tectonic**), inspect overlays, tune Shape/Surface/Atmo, and click **Generate Planet**.
4. By default it exports a ready-to-enable Space Engineers mod straight into `%AppData%\SpaceEngineers\Mods\<WorldName>`.
   - To sculpt a generated world by hand, click **Open in PlanetSculpt** (or double-click **`PlanetSculpt.cmd`**).

## Using Exported Worlds
- **Single-player / local testing:** Enable the exported mod in *New Game -> Mods* (or *Edit Settings -> Mods*) and spawn it from the Admin menu or let **Procedural Systems** discover and place it automatically.
- **Multiplayer / Dedicated Server:** Publish your exported `<WorldName>` mod folder to Steam Workshop first, because Space Engineers cannot sync local-only mods to clients.

See `MANUAL.txt` and `PLANETSCULPT.txt` for detailed reference.
