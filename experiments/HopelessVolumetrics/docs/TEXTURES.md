# HopelessVolumetrics - texture format spec

Status 2026-10-23: both textures generated and verified. No shader yet.

This is the contract between `tools/gen_*.py` and the cloud pixel shader. If one
side changes, the other must change with it.

## Why we get to author these at all

Space Engineers binds exactly two `Texture2D` slots to the cloud pixel shader:

| slot | HLSL name           | file suffix the engine derives | vanilla content |
|------|---------------------|--------------------------------|-----------------|
| t0   | `ColorMetalTexture` | `_cm.dds`                      | a 4x4 WHITE pixel, 144 bytes |
| t1   | `AlphamaskTexture`  | `_alphamask.dds`               | 8192x4096 BC7_UNORM_SRGB |

Measured, not assumed:

- `MyCloudRenderer::CreateCloudLayer` takes the single `<Texture>` path from the
  planet definition and inserts `_alphamask` (IL_36F31) and `_cm` (IL_36F6B)
  before the last `.`. So the `.dds` named in the definition never exists; it is
  a stem. **We name our files to match that convention and the engine finds
  them.**
- `MyResourceUtils::GetTextureFullPath` returns the name verbatim when
  `Path.IsPathRooted(name)` is true (IL_4EC96). **An absolute path works**, so
  the plugin can own its textures with no companion mod.
- The vanilla `_cm` for every Earthlike layer is a single white texel, so slot
  t0 currently carries no information at all. Spending it costs nothing.

## The sRGB rule, which decides our formats

`MyFileTexture::Load` (IL_56510 to IL_56553):

```
keepLinear = (m_type == NORMALMAP_GLOSS) ? false : !IsSRgb(fileFormat)
m_format   = keepLinear ? MakeSrgb(fileFormat) : fileFormat
```

Read that carefully: for every texture type except NORMALMAP_GLOSS, the engine
**forces the format to its sRGB variant**. Our cloud textures are COLOR_METAL
(enum 1) and ALPHAMASK (enum 8), so both are forced.

The escape is that `MakeSrgb` only rewrites formats that HAVE an sRGB variant.
From its IL, that set is exactly:

```
28 R8G8B8A8_UNORM -> 29      71 BC1_UNORM -> 72      74 BC2_UNORM -> 75
77 BC3_UNORM      -> 78      87 B8G8R8A8  -> 91      88 B8G8R8X8  -> 93
98 BC7_UNORM      -> 99
```

and its default branch is `ldarg.0; ret` - returned unchanged (IL_4E5D0).

**So: author in a format absent from that set and the data stays linear.**
We use `R16G16_UNORM` (dxgi 35). `ddswrite.py` refuses any format in the set, so
this cannot be got wrong silently.

This also explains vanilla: the alphamask's header says dxgiFormat 99, which is
`BC7_UNORM_SRGB` - Keen's mask is gamma-encoded, 8192x4096, 14 mips.

## File 1 - `hv_clouds_cm.dds` : the weather map

```
2048 x 1024, R16G16_UNORM (35), 11 mips, 10.67 MB
equirectangular, 2:1, texel centres
  u = lon/2pi + 0.5      v = 0.5 - lat/pi
```

| ch | meaning       | range | notes |
|----|---------------|-------|-------|
| R  | cloud coverage| 0..1  | fraction of sky covered at that lat/long |
| G  | cloud type    | 0..1  | 0 = stratiform sheet, 1 = convective cumulus |

**Noise is evaluated as a 3D field at the unit-sphere direction**, not in image
space. Consequences, both verified numerically: the longitude seam is *exactly*
zero (the field at lon=-pi and lon=+pi is the same number, max |diff| 0.000e+00)
and the poles are a single value with zero spread, so there is no pinching. A
map generated in UV space has both defects and no amount of blending hides them.

**Latitude climatology.** Coverage is the standard zonal shape of annual-mean
total cloud amount - ITCZ maximum at the equator, minima under the descending
Hadley branch near 20-30 degrees, storm-track maximum at 50-60, high at the
poles. It is an approximation of that well-known shape, not a transcription of a
named dataset. Cloud type follows the same physics: convection in the tropics,
stratiform at mid and high latitudes. This is what makes three different
latitudes produce three visibly different skies from one texture.

**Weather systems, not texture.** The anomaly added to the zonal mean is pushed
through `SWING * tanh(CONTRAST * a / SWING)` with SWING 0.42, CONTRAST 2.2. A
plain FBM anomaly gives "partly cloudy everywhere", which is what vanilla
already looks like. The S-curve steepens the middle so clear stays clear and
overcast stays overcast, and saturates smoothly instead of clipping flat.
Measured effect: p5/p95 coverage went from 0.375/0.873 to 0.259/0.996, with only
0.19% of texels clipping at 1.0.

**Mips: R uses a MAXIMUM filter, G uses a box filter.** R's chain is therefore a
*conservative occupancy pyramid* - if a coarse texel reads zero the region
really is empty and the march can skip it without clipping thin wisps. That is
what pays for long chords.
**Consequence the shader must respect: R's higher mips read HIGH. Take actual
coverage from mip 0; use higher mips only for empty-space skipping.**

## File 2 - `hv_clouds_alphamask.dds` : the 3D shape volume

```
2048 x 1024, R16G16_UNORM (35), 1 mip, 8.00 MB
a 128^3 volume packed as a 16 x 8 grid of 128x128 slices
slice z lives at tile (z % 16, z // 16)
```

| ch | meaning              | notes |
|----|----------------------|-------|
| R  | Perlin-Worley base   | billowy, connected - the cloud's body |
| G  | Worley FBM erosion   | higher frequency - eats edges into wisps |

**Why an atlas.** Nothing binds t2 and above during the cloud pass, so a
`Texture3D` is not available without a C# binding patch. A slice atlas fits a
`Texture2D` and needs no engine change at all.

**mips = 1 deliberately.** A mip of a slice atlas averages across tile borders,
so every level below 0 would be meaningless. Do not add mips to this file.

**Shader must do the flipbook itself**: take the two slices bracketing z, sample
each with hardware bilinear, and lerp between them. Inset the sample by half a
texel inside each 128x128 tile or the bilinear filter bleeds into the
neighbouring slice.

**Both channels are histogram-equalised to uniform [0,1].** Not cosmetic: it
means a threshold at `1 - coverage` selects exactly `coverage` of the volume, so
the weather map's coverage channel maps linearly to sky actually covered. Raw
Perlin-Worley has std 0.067 and spans only 0.41..0.87, which would waste most of
the 16-bit range and make the coverage control badly non-linear. Verified: both
channels measure std 0.2887, which is 1/sqrt(12), i.e. exactly uniform.

**Tiling is exact in all three axes** - the lattice hash and the Worley jitter
are both indexed modulo the period. Verified by edge-gap versus random-slice-gap
(0.03 against 0.31 for the base channel).

## Memory

| | vanilla, per near layer | ours, shared by all layers |
|---|---|---|
| colour / weather | 144 B | 10.67 MB |
| mask / shape     | 44.7 MB | 8.00 MB |
| total            | **44.7 MB** | **18.67 MB** |

We use less VRAM than vanilla, not more.

## Verification

`tools/verify.py` checks header magic, DX10 fourcc, dimensions, mip count,
dxgiFormat, resource dimension, absence from MakeSrgb's rewrite set, byte-exact
file size against format footprint arithmetic, histogram equalisation, tiling on
all three axes, and that the ITCZ and storm-track maxima actually exceed the
subtropical minimum. All ten-plus checks pass, and each has been broken on
purpose to prove it is change-sensitive.
