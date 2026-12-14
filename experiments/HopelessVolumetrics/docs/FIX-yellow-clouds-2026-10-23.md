---
tags: [fix, hopelessvolumetrics, measured]
date: 2026-10-23
---
# Why the clouds were yellow

David, first launch of 0.1.0: *"why are the clouds yellow? I believe something went wrong"*.

## The cause

**Two plugins were rewriting the same shader compile, and HopelessWater won.**

Game log line 496:

    [HopelessWater] fog: Transparent/Clouds/Clouds.hlsl uses Lighting/Fog.hlsli
      -> copy C:\...\HopelessWater\Shaders\Fog\Transparent_Clouds_Clouds.hlsl

HopelessWater flattens the entire include closure of the cloud shader into a
284,918-byte single file with its own fog pasted in, and redirects the compile
to that copy. It keeps **Keen's original pixel shader** - the `// wtf? w`
comment is still sitting there at line 1894 of its output.

Our 0.1.0 patched the FIVE-argument `MyShaderCompiler.Compile` and swapped the
path for our own file. Water patched the same call. Both are prefixes writing
the same `ref string`; whoever ran last won, and Water won.

So Keen's pixel shader compiled - but our *layer* patch had already succeeded,
and it replaces the layer's `Color` with our parameter pack:

    Color = (slabLo, slabHi, coverBias, density) = (60800, 62600, -0.10, 0.055)

Keen's shader uses `Color.xyz` as an RGB tint:

    colorSample = ColorMetalTexture.Sample(...).xyz * Color.xyz

The colour texture is a 4x4 white pixel, so that is just `Color.xyz`:
red 60800 and green 62600 both saturate to 1, blue -0.10 clamps to 0.

**(1, 1, 0) is yellow.** The clouds were our slab radii painted as a colour.
Red and green were within 3% of each other, which is why it was a clean neutral
yellow with no orange or green cast.

The yellow was proof the layer patch worked and the shader patch had lost.

## The fix, in 0.1.1

Stop fighting for the path. Two changes:

1. **Patch the ELEVEN-argument `Compile` instead of the five-argument one.**
   The chain is
   `Compile(ref info, bool)` -> `Compile(path, macros, profile, name, bool)` ->
   `Compile(path, ..., 11 args)`, and the eleven-arg one is where the path is
   normalised, the precompiled cache is consulted and the file is preprocessed.
   Water redirects at the five-arg level, so patching downstream of it means we
   see whatever it settled on and nothing can overwrite us afterwards.
   Prefix priority is also set to `Priority.Last`.

2. **Splice instead of swap.** We take the source we are handed and replace only
   its `__pixel_shader`, plus widen `Texture2D<float> AlphamaskTexture` to
   `float4` because our atlas is R16G16. Everything else in the file survives -
   including Water's fog.

The payload is one contiguous block in `Clouds_HV.hlsl` between
`HV PAYLOAD BEGIN` / `HV PAYLOAD END` markers, so it can drop into anyone's copy.

The splice refuses rather than guesses: if an anchor is missing or appears more
than once, it bails and logs why. A half-spliced shader is worse than no change.

## Verified before redeploying

Ran the REAL `Shaders.Splice` over the REAL files, offline:

| input | size | result |
|---|---|---|
| Keen's `Clouds.hlsl` | 4,565 | 13,823 chars, 1 pixel shader, alphamask widened, marked |
| Water's flattened copy | 284,918 | 294,207 chars, same |

Then compiled Water's spliced output - the exact source the game builds on this
machine - to **23,348 bytes of SPIR-V**. Composition confirmed in that output:

- `HOPELESS HYDRO FOG` markers: still there (5)
- `Extremely simple shading` (Keen's PS body): **gone**
- our `HvShell` / `HvDensity` / `HvVolume`: present
- our `Fog(lum, depth)` at line 2165 resolves to **Water's** `Fog` at line 1737

So the two plugins now compose: Water's underwater fog, our march.

Caveat unchanged: glslang is not fxc, and the D3DX block plus Keen's
`M._41_42_43 +=` had to be neutered for the test harness. Neither is our code.

## Deployed

| file | sha256 | bytes |
|---|---|---|
| `Legacy\Local\HopelessVolumetrics\HopelessVolumetrics.dll` (0.1.1) | 0d6d95d5975ce781... | 82,944 |
| `...\deployed-before\HopelessVolumetrics-135e91b6-2026-10-23.dll` (0.1.0) | 135e91b6d76096ca... | 72,192 |

Both re-read from disk and hashed. Watermark decoded out of the deployed file at
offset 80896. Textures and `Current.xml` unchanged from the first deploy.

## What to expect now

`/volumetrics status` should show **2 hits**, not 1 - the cloud file is compiled
twice, once as a vertex shader and once as a pixel shader, and the splice runs
for both. One hit was the tell that something else was intercepting.

If it still says 1, something else is in the chain and I want the game log line.
