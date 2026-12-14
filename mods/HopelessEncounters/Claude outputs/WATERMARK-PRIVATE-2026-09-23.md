# Watermarking — private note. DO NOT SHIP THIS FILE.

Standing rule from 2026-09-23: **every plugin and mod from now on carries both
an open credit and a hidden mark.** One tells people who made it; the other
proves it if someone strips the first.

## 1. The open credit (meant to be seen)

- Assembly attributes in `src/AssemblyInfo.cs`: Title, Product, Company
  ("Hopeless Engineering"), Copyright ("Copyright (c) 2026 David Mulkey,
  Hopeless Engineering. All rights reserved."), Version. Windows' file
  properties, Pulsar and any plugin listing read these.
- The plugin's first log line: `Hopeless Radio v0.3.0 by David Mulkey (Hopeless Engineering)`.
- In game: `/radio` says it, and the block panel header says it.
- The Pulsar description file (`HopelessRadio.xml`) carries Author.

## 2. The hidden mark (meant to be found only by you)

Where, in Hopeless Radio: `src/Salt.cs`, the byte array `Salt.Table`.

It reads as the salt used to turn a station's name into its shuffle seed, and
it genuinely is — `Station.SeedOf` calls `Salt.Of`, so the table is load-bearing:
change it and every station reshuffles. That is the point. It is not a comment
someone can delete, and it is not a string that shows up in a strings dump.

**It is the marker text XOR 0x5A, byte for byte.**

Marker text for this build:

```
HopelessRadio/1 (c)2026 David Mulkey, Hopeless Engineering; id=HR-7F3C-2026-09-23
```

`id=` is the per-product identifier. Give each product its own (`HR-...` radio,
`PS3-...` ProcSys3, `HC-...` Caverns) and keep the list in this file.

### Proving it, from a DLL alone

```python
data = open("HopelessRadio.dll","rb").read()
hits = []
for i in range(len(data)-40):
    s = bytes(b ^ 0x5A for b in data[i:i+81])
    if s.startswith(b"HopelessRadio/"):
        hits.append((i, s.decode()))
print(hits)
```

Verified on 2026-09-23 against `bin/HopelessRadio.dll` (sha256 6f83290d…): found
at offset 42496, decoding to the marker text above.

### Why XOR and not something cleverer

Because you have to be able to run the check years from now without a tool you
have lost. A one-line XOR is readable by anyone you show it to — including a
lawyer — and the strength here is not secrecy of the method, it is that the
bytes are in a place a thief has no reason to touch and every reason to keep.

## 3. Applying it to the rest

For each product, add:

1. `AssemblyInfo.cs` with the same attributes (change Title/Product).
2. A first log line naming you.
3. A load-bearing salt or table carrying the XOR'd marker, in a file where such
   a thing belongs — something a rewrite would keep because removing it changes
   behaviour. Candidates:
   - **ProcSys3**: the generator already has constant tables; a salt used in the
     seed mix is the natural home. Anything that changes the ground must NOT be
     changed on a live world, so pick a table whose change is cosmetic, or add
     it as a new salt used only for a non-terrain hash (e.g. a station or name
     hash), never in terrain generation.
   - **Hopeless Caverns**: same rule — nothing that alters carving on an
     existing save.
   - **Mods** (data-only or script mods): a script mod can carry the same table;
     a data-only mod carries it in a definition's description or a spare field.
4. Record the product's `id=` string here, with the date and the build's sha256.

## 4. Product register

| product | id | first build carrying it | sha256 (first 8) |
|---|---|---|---|
| Hopeless Radio | HR-7F3C-2026-09-23 | 2026-09-23, v0.4.0 | 33d799c3 |
| ProcSys3 | PS3-4E19-2026-09-23 | 2026-09-23 | 81934fac (client), 96a81bb7 (dedicated) |
| Hopeless Caverns | HC-B52A-2026-09-23 | 2026-09-23, 1.7.1 | c33f037c (client), 2d3b1a46 (dedicated) |
| HopelessGenerations | HG-C3E7-2026-10-01 | 2026-10-01, v0.1.0 | e8145e78 |
| Hopeless Rivers | HRV-9D41-2026-09-30 | 2026-09-30, 0.1.0 | d5f1d3ab |
| Hopeless Fathom | HF-6B8D-2026-10-03 | 2026-10-03, v1.0 | 55e34b2e (desktop verify build) |
| Hopeless Flora | HFL-2C96-2026-10-10 | 2026-10-10, v0.1.0 | 3e43c03e (desktop verify build) |
| Hopeless Water | HW-5E21-2026-10-14 | 2026-10-14, v0.1.0 | d6844ca5 |
| Hopeless Hydro | HH-70F7-2026-10-16 | 2026-10-16, v0.1.0 | 35104ae9 |
| Hopeless Hydro | HH-70F7-2026-10-16 | 2026-10-20, v0.12.2 (ground beds from the planet's shape, one column a tile checked against the voxels) | 730255d8 |
| Hopeless Shipwright | HSW-3A6E-2026-10-17 | 2026-10-17, v0.1.0 | 3b394571 (Linux build; Windows exe not built yet) |
| Hopeless Game Reader | HGR-5C1D-2026-10-17 | 2026-10-17, v0.1.0 (source, for the vault MCP server) | a0772bfe (game_reader.py) |
| Gaian (planet mod) | GA-1E8B-2026-10-17 | 2026-10-17, v1.0.0 | 7fa2a6be (Data/Hydro/Gaian.hydro) |
| Hopeless System Map (script mod) | HSM-779C-2026-10-18 | 2026-10-19, v1.0.0 | fd8c7049 (verify build; the artifact is the .cs source, Credit.cs) |
| GaianProphesy (plugin) | GP-4B7D-2026-10-18 | 2026-10-19, v0.1.0 | f958537c |
| GaianProphesy (plugin) | GP-4B7D-2026-10-18 | 2026-10-19, v0.2.0 (ground-up rebuild: ocean shores) | 51ae230f |
| GaianProphesy (plugin) | GP-4B7D-2026-10-18 | 2026-10-19, v0.2.1 (shore lines stop at the next shore; per-texel rules) | 2f221edf |
| GaianProphesy (plugin) | GP-4B7D-2026-10-18 | 2026-10-19, v0.3.0 (rivers and streams: every watercourse cut into its ground; saved per world) | c4fd1c15 |
| GaianProphesy (plugin) | GP-4B7D-2026-10-18 | 2026-10-19, v0.3.1 (rivers, creeks and gullies cut to Hopeless Deep's sections; builds against .NET 4.8 refs) | b27e20ce |
| GaianProphesy (plugin) | GP-4B7D-2026-10-18 | 2026-10-20, v0.5.0 (cube seams stitched and smoothed; ocean floor and sea floor sections) | 277ec98c |
| GaianProphesy (plugin) | GP-4B7D-2026-10-18 | 2026-10-20, v0.5.1 (Keen's early-outs kept where no layer reaches; voxels outside the ground band left as Keen made them) | 6988bd04 |
| Hopeless Volumetrics (plugin) | HV-09FE-2026-10-23 | 2026-10-23, v0.2.0 (the cloud simulation wired to the renderer: parcel ascent, capping inversion, rainout, glaciation, Ekman advection) | 12a647ad |

Where each mark lives, and what makes it load-bearing:

- **Hopeless Radio** -- `src/Salt.cs`. The salt that turns a station's name into
  its shuffle seed. Change it and every station reshuffles.
- **ProcSys3** -- `src/Plugin/Brand.cs`. The table decodes to "ProcSys3Globe",
  the prefix of every generated galaxy-map texture name (MapTextures.NameFor).
  Remove it and the map's screens lose their pictures. Nothing persistent
  depends on it: texture names live for one session.
- **Hopeless Caverns** -- `src/Brand.cs`. The table decodes to
  "hopeless.caverns", the id the plugin announces itself by on the interop
  channel (Interop.CavernsId). Remove it and ProcSys3 and ColossusScale stop
  recognising it. It changes no voxel and no save.

- **Hopeless Volumetrics** -- `plugin/Brand.cs`. The table decodes to the marker text;
  `Brand.Prefix` is its first 19 characters, "HopelessVolumetrics", and EVERYTHING the plugin is
  reached by is built from it and nothing else: the chat command (`Brand.Command` = "/" + the word
  after "Hopeless", lower case, so `/volumetrics`), the log file's name, and the folder under the
  game's user data that holds the cloud TEXTURES. Change a byte and three things break at once --
  the command stops answering, the log goes somewhere nobody looks, and the texture path no longer
  resolves, so the shader samples nothing and the sky renders empty. It touches no voxel and
  nothing written to a save.

  The id was chosen as the first four hex digits of sha256("HopelessVolumetrics") = 09FE, checked
  against every id already in this register for collision, so it is reproducible rather than
  picked. It replaced an "HV-PENDING-2026-10-23" placeholder that shipped in 0.1.0 through 0.1.8
  while this file had not yet been read; those builds carry the placeholder and are identifiable
  by it.

- **HopelessGenerations** -- `src/Brand.cs`. The table decodes to the marker text; `Brand.Channel` is its first 19 characters, "HopelessGenerations", the id this plugin announces itself by on the Hopeless interop channel. Change a byte and the other Hopeless plugins stop recognising it. It touches no voxel and nothing written to a save, so it can never alter an existing world.

- **Hopeless Fathom** -- `Data/Scripts/HopelessFathom/Brand.cs`. The table decodes to the marker
  text; `Brand.Prefix` is its first 14 characters, "HopelessFathom", and `PlanetWaterMaterial.Name`
  is built from it as `Prefix + "_Water"`. That name has to match the SubtypeId in the mod's own
  `Data/TransparentMaterials.sbc` exactly. It is load-bearing in an unusually sharp way: a mod
  CANNOT read the transparent-material table back -- the API is off the script whitelist -- so a
  mismatched name does not throw and does not log. The sea simply draws with an unresolved material
  and renders as a missing-texture surface. Change a byte and the ocean visibly loses its skin. It
  touches no voxel, nothing written to a save, and no terrain.

  NOTE, because Fathom is a SCRIPT MOD and not a plugin: the artifact a player receives is the .cs
  source, not a DLL -- the game compiles it at load. So it is verified twice. In the shipped source,
  pull the hex out of the `Table` initializer ONLY (a plain scan for 0x.. also catches the `^ 0x5A`
  in the decoder and adds a spurious trailing NUL):

      import re
      src = open("Data/Scripts/HopelessFathom/Brand.cs").read()
      m   = re.search(r"Table = new byte\[\]\s*\{(.*?)\}", src, re.S)
      tbl = bytes(int(h,16) for h in re.findall(r"0x([0-9A-Fa-f]{2})", m.group(1)))
      print(bytes(b ^ 0x5A for b in tbl).decode())

  And in a compiled build, the ordinary byte scan works: mcs emits the array as a raw metadata blob,
  so the mark survives compilation unchanged. Verified 2026-10-03 against the desktop verify build
  (sha256 55e34b2e...): found at offset 118272, decoding to the marker text.

- **Hopeless Flora** -- `Data/Scripts/HopelessFlora/Brand.cs`. The table decodes to the marker
  text; `Brand.Prefix` is its first 13 characters, "HopelessFlora", and THREE things are built from
  it and nothing else: `Brand.Command` (the chat command, `"/" + Prefix.Substring(8).ToLower()` =
  `/flora`), `Brand.LogFile` (`Prefix + ".log"`, the local-storage log), and the id the mod
  announces itself by. Change a byte and the command stops answering, the log goes to a different
  file, and the other Hopeless mods stop recognising it. It writes voxels only on an explicit
  command and every write is undoable, so the table itself can never alter an existing world.

  Script mod, so verified twice like Fathom. Source: pull the hex from the `Table` initializer
  only. Compiled: the ordinary byte scan works -- verified 2026-10-10 against the desktop verify
  build (sha256 3e43c03e..., 25,600 bytes): found at offset 23552, decoding to the marker text.

- **Hopeless Water** -- `src/Brand.cs` (plugin). The table decodes to the marker text
  `HopelessWater/1 (c)2026 David Mulkey, Hopeless Engineering; id=HW-5E21-2026-10-14`; `Brand.Prefix`
  is its first 13 characters, "HopelessWater", and EVERYTHING the plugin names is built from it: the
  chat command (`/water`), the log file and the plugin's folder under %AppData%\SpaceEngineers, the
  material names (`HopelessWater_Water`, `HopelessWater_Control`), and the runtime-model prefix
  (`HopelessWater/`) that the render-thread bridge uses to recognise its own messages. Change a byte
  and the command stops answering and the renderer never gets the water's materials. It touches no
  voxel and no terrain: the water is drawn over the planet, never written into it. Decoded out of the
  deployed DLL (sha256 d6844ca5..., 48,640 B) on 2026-10-14 at offset 46080.

  Hopeless Water v0.6.3 (sha256 f034d7b8..., 220,672 B, installed 2026-10-16, Revale's look pass merged) decoded at offset 217600.

- **Hopeless Hydro** -- `src/Brand.cs` (plugin). The table decodes to the marker text
  `HopelessHydro/1 (c)2026 David Mulkey, Hopeless Engineering; id=HH-70F7-2026-10-16`; `Brand.Prefix`
  is its first 13 characters, "HopelessHydro", and the chat command (`/hydro`), the log file and the
  plugin's folder under %AppData%\SpaceEngineers are built from it. Change a byte and the command stops
  answering and the log goes elsewhere. It touches no voxel and no terrain: the water is simulated and
  drawn over the planet, never written into it. Decoded out of the built DLL (sha256 35104ae9...,
  46,080 B) on 2026-10-16 at offset 43520. v0.2.0 (sha256 4e2595c1..., 60,416 B, installed 2026-10-16)
  decoded at offset 57856. v0.3.0 (sha256 94c2432b..., 96,256 B, installed 2026-10-16) decoded at offset 93696. v0.3.1 (sha256 6bdc21a1..., 111,104 B, installed 2026-10-16) decoded at offset 108544. v0.3.2 (sha256 9a6e961c..., 115,712 B, installed 2026-10-17) decoded at offset 113152. v0.4.0 (sha256 f57bd9f3..., 127,488 B, installed 2026-10-17) decoded at offset 124928. v0.5.0 (sha256 600005fc..., 157,696 B, installed 2026-10-17) decoded at offset 155136. v0.6.0 (sha256 3d52fa35..., 182,784 B, installed 2026-10-17) decoded at offset 180224. v0.6.1 (sha256 ac66352f..., 185,856 B, installed 2026-10-17) decoded at offset 183296. v0.7.0 (sha256 a8fc3657..., 200,192 B, installed 2026-10-17, the Gaian hydration driver) decoded out of the INSTALLED file at offset 197632. v0.7.1 (sha256 70265874..., 203,776 B, installed 2026-10-18, ground-anchored hydration and the placement check) decoded out of the INSTALLED file at offset 201216. v0.7.2 (sha256 8147329c..., 203,264 B, installed 2026-10-18, every planet region searches from the planet surface -- the jetpack rule) decoded out of the INSTALLED file at offset 200704. v0.7.3 (sha256 a879599e..., 203,776 B, installed 2026-10-18, an empty saved region is planned again; /hydro clear hands back to the planet) decoded out of the INSTALLED file at offset 201216. v0.8.0 (sha256 736a43d0..., 214,016 B, installed 2026-10-18, the sea from orbit -- FarWater.cs) decoded out of the INSTALLED file at offset 211456. v0.8.2 (sha256 1a85534b..., 225,280 B, installed 2026-10-18, the far sea's measured depth and coast cover (0.8.1, never installed alone) plus the sun's shadow per pixel) decoded out of the INSTALLED file at offset 222720. v0.9.0 (sha256 a51ec361..., 611,328 B, installed 2026-10-18, Revale's visual5/7 water look and effects plus his sea-foam texture embedded, 0.8.3's near-water levels and probes) decoded out of the INSTALLED file at offset 608768. v0.9.1 (sha256 ff6d4f1b..., 614,912 B, installed 2026-10-18, the water steps on a worker thread, the deep-sea sponge, the per-triangle wave seams and the coarse shore fixed) decoded out of the INSTALLED file at offset 612352. v0.9.2 (sha256 a65450e3..., 653,312 B, installed 2026-10-18, far lakes and rivers, river channel prefill, lake sponge, weather on the water: wind, swell, rain rings, rain and runoff into the simulation) decoded out of the INSTALLED file at offset 650752. v0.10.0 (sha256 26099611..., 5,460,480 B, installed 2026-10-19, Revale's Hopeless Water visual8-13 ported: the engine fog per channel under the water and the moon-depth fixes (FogShader), sunlight lost with depth, underwater particulates and sun glow, the moon on the water, the rebuilt underside, and his twelve water-audio clips embedded) decoded out of the INSTALLED file at offset 5457920. v0.10.1 (sha256 d9f33659..., 5,463,040 B, installed 2026-10-19, a sea goes in still -- the region held while it fills, no dam break at every slice -- and the wind's waves grown in the water's own depth (Young & Verhagen 1996), each surface showing its own sea's wind) decoded out of the INSTALLED file at offset 5460480. v0.11.0 (sha256 e952cf8f..., 6,903,808 B, installed 2026-10-19, the surf: refraction, shoaling and breaking solved from the open sea to the shore, bores with their own heights, lace foam and the swash, its own surf texture embedded) decoded out of the INSTALLED file at offset 6901248. v0.11.1 (sha256 907eca55..., 6,906,368 B, installed 2026-10-19, no far lake water hanging over lower ground, far rivers only where the ground has a channel) decoded out of the INSTALLED file at offset 6903808. v0.12.0 (sha256 3c3a9700..., 6,912,000 B, installed 2026-10-19, the river graph taken from the world's GaianProphesy rivers where it has them) decoded out of the INSTALLED file at offset 6909440. v0.12.1 (sha256 c656c38a..., 6,913,024 B, installed 2026-10-19: reads GaianProphesy's GPRS v3 rivers; water saved before a world's rivers were cut is hydrated anew; replaced a same-day 855d7cca build) decoded from the INSTALLED dll at offset 6910464.

- **Hopeless Shipwright** -- `cli/src/se.rs` in the StarBreaker fork (Rust tool, `starbreaker se blueprint`).
  The table `SEED_SALT` decodes to the marker text
  `HopelessShipwright/1 (c)2026 David Mulkey, Hopeless Engineering; id=HSW-3A6E-2026-10-17`.
  Load-bearing twice: `grid_entity_id` hashes the decoded table before the ship name to make the
  blueprint's EntityId, and `brand()` takes its first 18 characters, "Hopeless Shipwright", for the
  first log line and the credit comment in every bp.sbc. Change a byte and every grid id and the
  credit change. It touches no block, position or colour. Decoded out of the Linux release binary
  (sha256 3b394571..., 23,607,880 B) on 2026-10-17 at offset 1550405. Verify the Windows exe the
  same way (key 0x5A, 87 bytes) when it is built.

- **Gaian** (planet mod, data-only plus a Hydro manifest) -- `Data/Hydro/Gaian.hydro`. The manifest's header
  carries the marker text `Gaian/1 (c)2026 David Mulkey, Hopeless Engineering; id=GA-1E8B-2026-10-17`
  XOR 0x5A, as a length-prefixed field right after "HHYD" and the version (int n at offset 8, the bytes
  at offset 12). Load-bearing: Hopeless Hydro 0.7.0 decodes it and takes the text before the '/' as the
  planet name the manifest belongs to, matching it against the planet's generator; change a byte and
  Hydro no longer recognises the file as Gaian's, so nothing on the planet is watered automatically.
  It touches no voxel and no terrain. Decoded on 2026-10-17 from the delivered manifest (sha256
  7fa2a6be..., 3,269,824 B). The open credit is in metadata.mod and the planet's Description.
  Manifest v2 (lake outlines appended after the v1 records, header version 2, mark field unchanged; sha256 f9072e25..., 3,327,728 B, installed 2026-10-18 over v1 7fa2a6be, backup D:\Claude\tmp\deployed-before\Gaian-v1-7fa2a6be-before-v2.hydro) decoded out of the INSTALLED file at offset 12.

- **Hopeless System Map** (script mod, standalone; v3's galaxy map remade to read the save's own planets) --
  `Data/Scripts/HopelessSystemMap/Credit.cs`, the byte array `Credit.Table`. It decodes to
  `HopelessSystemMap/1 (c)2026 David Mulkey, Hopeless Engineering; id=HSM-779C-2026-10-18`. Load-bearing twice:
  `Credit.StarfieldSeed` folds every byte of it (FNV-1a) into each screen's starfield seed, so a changed byte moves
  every screen's background stars; and `Credit.Prefix` (the text before the '/', "HopelessSystemMap") is the prefix of
  every line the mod writes to the game log. It touches no planet, no voxel and nothing in a save. Script mod, so
  verified twice: in the shipped source by pulling the hex from the `Table` initializer only, and in a compiled verify
  build (sha256 fd8c7049..., 103,424 B) at offset 101376. Installed 2026-10-19 to Mods\HopelessSystemMap; the 26 script
  and credit files hash-match the package.

- **GaianProphesy** (plugin; Gaian's terrain below the heightmap: river and stream channels carved into the voxels) --
  `src/Brand.cs`. The table holds "gaian.prophesy", a NUL, then the marker text
  `GaianProphesy/1 (c)2026 David Mulkey, Hopeless Engineering; id=GP-4B7D-2026-10-18`, all XOR 0x5A. Load-bearing:
  `Brand.Id` is decoded from it (up to the NUL) and is the Harmony id the voxel patch is registered and removed under,
  the id Hopeless Caverns and Hopeless Rivers order their own passes against; change a byte and the patch is filed under
  another owner and the ordering against them is lost. It writes nothing to any save:
  the carve is a function of the planet's channel file, the same on every load. Decoded out of the INSTALLED file
  (Pulsar-v2.3.1\Legacy\Local\GaianProphesy\GaianProphesy.dll, sha256 f958537c..., 30,208 B) on 2026-10-19 at offset 27663.
  v0.2.0 (rebuilt from scratch, same Brand table): decoded from the INSTALLED dll (sha256 51ae230fed63ac5d82e6532d831a786cf4233c76db40c9a89c623e022a3fbd34, 55,296 B) on 2026-10-19 at offset 52327. v0.2.1 (the coast fault fix: no headland cut, no deep fill; faulty prophesies made again once): decoded from the INSTALLED dll (sha256 2f221edf15494f99d42b9e8458be66b906d479edf7865fd64a42bcc98b946a5f, 59,904 B) on 2026-10-19 at offset 56935. v0.3.0 (the river and stream sections; same Brand table; NOTE it now writes <save>/GaianProphesy/<planet>.field and .rivers into each world, the line above "writes nothing to any save" is 0.1.0 history): decoded from the INSTALLED dll (sha256 c4fd1c15362619bbcf71523cf209ddeaea558add5d7f6503225f93afb7ce9fae, 471,552 B) on 2026-10-19 at offset 468463. Its data file Mods\Gaian\Data\Prophesy\Gaian.courses (sha256 7eb8557415f75c3882e4f44465cb22b8aa43e919eda277b1a7044a5488673d84, 15,146,048 B) carries the planet-name field "Gaian/GaianProphesy river courses" XOR 0x5A after its header, as Gaian.coast does (it names the planet the file is for; not the product mark).

- **Hopeless Game Reader** -- `game_reader.py`, added to the vault MCP server (Python source; the source is the artifact).
  `_SALT` decodes to `HopelessGameReader/1 (c)2026 David Mulkey, Hopeless Engineering; id=HGR-5C1D-2026-10-17`.
  Load-bearing twice: `_tag()` hashes the decoded table into every extract tag (log line and _manifest.tsv), and
  `_brand()` takes its first 18 characters for the log prefix. It only reads game files and writes copies to
  D:\HopelessExtract. Verified in the delivered source (sha256 a0772bfe..., 7,855 B) on 2026-10-17 by pulling
  the hex from the `_SALT = bytes([...])` initializer only. Re-check after David installs it.

All four decoded back out of the built DLLs on 2026-09-23.
HopelessGenerations decoded out of its own build on 2026-10-01 at offset 19968.

## 5. Keep this file private

It is in `Procsys Conversation`, not in any package. Nothing that ships should
explain where the mark is — the open credit is the part the public gets.


GaianProphesy v0.3.1: decoded from the INSTALLED dll (sha256 b27e20ce6680650d34cbb305bc388015238452f511ee0c82b03a07b5377c0009, 470,528 B) on 2026-10-19 at offset 467439.
GaianProphesy v0.5.0: decoded from the INSTALLED dll (sha256 277ec98c4d91ec6fbf1699c3736eb128779a5d8aa26f28e497f32d5f1720a081, 577,536 B) on 2026-10-20 at offset 574487.
GaianProphesy v0.5.1: decoded from the INSTALLED dll (sha256 6988bd045c20644a7ea6ab0e216780aac31713ee6680dfa96929accbf64af3a4, 580,096 B) on 2026-10-20 at offset 577047.
Hopeless Hydro v0.12.2: decoded from the INSTALLED dll (sha256 730255d827812b1036891ad3f46eb452d76991562f86c6b9010abf1dd5fe60a5, 6,916,608 B) on 2026-10-20 at offset 6914048.
