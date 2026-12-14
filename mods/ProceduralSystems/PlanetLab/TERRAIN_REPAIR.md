# ProceduralSystems terrain repair — 2026-09-28

Reviewed all 21 bundled planets (126 heightmaps at 2048 × 2048). Repaired 14 planets; left 7 unchanged.

The new check identified 4,070,350 pixels adjacent to excessive height changes before repair. The final PNGs have zero violations of this check, including diagonals and cube-face borders.

## What changed

- Repaired the existing bundled heightmaps instead of replacing their geography with newly seeded worlds. Quagi has no generator in the inherited source tree.
- Corrected Shattered’s plate blend: every plate in the transition band contributes continuously. Switching the second-nearest plate no longer creates a discontinuity.
- Added an 80° sampling-slope guard using cubemap angular spacing and the actual HillParams range. Its paired lower/upper envelopes widen unresolved jumps while retaining compliant terrain.
- Applied two local smoothing passes around repaired pixels to reduce grid faceting, then reapplied and checked the slope bound. No global normalization or blur was applied.
- Added a separate 75-degree narrow-fin/slot check, including diagonals and face boundaries, with stricter local limits only around detected thin features. All final maps have zero detections under both checks.
- Added export validation to terrain/gen_planet_maps.py and a standalone checker that reads the actual definitions and final PNGs. Missing faces and invalid parameters fail explicitly.

Material maps, ore maps, planet definitions, water configuration, and in-game C# scripts are unchanged. No saved games were modified.

## Results

Maximum jump includes all eight neighboring directions and cube-face borders. Values are percentages of each planet’s normalized height range, not percentages of its radius.

| Planet | Pixels changed | Largest jump before | Largest jump after | Final violations |
|---|---:|---:|---:|---:|
| Continental | 0.0112% | 5.994% | 4.851% | 0 |
| Archipelago | 0.4944% | 13.182% | 7.527% | 0 |
| Highland | 0.0072% | 4.128% | 3.743% | 0 |
| Canyon | 10.8412% | 7.639% | 3.671% | 0 |
| Shattered | 0.8583% | 30.761% | 3.740% | 0 |
| Cratered | 0.0000% | 2.882% | 2.882% | 0 |
| Volcanic | 0.2232% | 3.795% | 3.326% | 0 |
| Glacial | 0.0000% | 4.399% | 4.399% | 0 |
| Dunes | 0.0000% | 2.518% | 2.518% | 0 |
| Mesa | 0.3647% | 6.741% | 4.091% | 0 |
| Tundra | 0.0000% | 1.643% | 1.643% | 0 |
| Quagi | 4.6903% | 62.853% | 5.046% | 0 |
| Basin | 0.0000% | 1.807% | 1.807% | 0 |
| Methane | 0.0000% | 6.224% | 6.224% | 0 |
| Rift | 0.8274% | 3.790% | 2.934% | 0 |
| Spire | 0.0030% | 32.862% | 30.814% | 0 |
| Terminator | 18.5583% | 13.692% | 2.623% | 0 |
| Cinder | 0.0036% | 5.531% | 3.966% | 0 |
| Fissure | 0.0002% | 3.386% | 3.386% | 0 |
| Floe | 2.3398% | 6.285% | 3.510% | 0 |
| Seam | 0.0000% | 2.025% | 2.025% | 0 |

Unchanged planets: Cratered, Glacial, Dunes, Tundra, Basin, Methane, Seam.

## Validation and limits

- Nine regression tests cover steps, two-pixel ridges, diagonal ridges, face-border defects, flat-ground preservation, invalid input, non-convergence, plate-blend continuity, validated export, and a narrow fin below the broad cliff limit (some tests cover multiple cases).
- Repaired PNGs were decoded and compared with the intended uint16 arrays after writing.
- The final installed files must match installed-change-manifest.json, and check_bundled_walls.py must pass against the installed folder.
- These are offline heightmap checks and visual data previews, not an in-game flight or collision test. The 80° criterion permits steep cliffs; it does not certify rover accessibility or every behavior of the engine’s voxel mesher.

## Use and recovery

Update requirement: include the repaired maps for players who explicitly reseed their systems. Preserve the existing saved-layout, migration, existing-planet, and reseed safeguards. No new planet subtypes or automatic regeneration are introduced. In-game save/reload and reseed behavior has not been exercised in this maintenance session.

The backup archive ProceduralSystems-before-terrain-fix.zip contains all original terrain/material files and the original generator source. Restore its Data/PlanetDataFiles and PlanetLab/terrain/gen_planet_maps.py into the mod with the game closed to roll back the terrain and generator. Newly added Python checker/test files are inert in the game.

Run future checks from PlanetLab:

```powershell
python -B test_wall_guard.py
python -B check_bundled_walls.py .. --report terrain-validation.json
```

Python requires NumPy; Pillow speeds up PNG decoding. Source generation uses terrain.gen_planet_maps.generate with optional hill_span and hill_min arguments; supply the actual definition values when available.

The private authorship register was not read or modified: automatic approval rejected that access. Existing attribution was preserved, and the new repair/check modules carry David Mulkey / Hopeless Engineering credit. No claim is made that a new hidden watermark was added or verified.
