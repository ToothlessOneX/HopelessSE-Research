# Headless renderer

Runs **the game's own shaders**, compiled from the game's own HLSL, on a
software GPU. No reimplementation.

## Why it exists

The previous approach was a Python model of the cloud shader. It drifted. The
model marched the whole chord through the planet while the real shader clipped
to the cloud slab, so a space view came back empty and looked exactly like the
shader being broken. Hours went into the wrong place, and the model kept
reporting soft 50%-coverage skies that the real shader does not produce.

Two implementations of one shader disagree silently. There is now one.

## What is real, and where it came from

| thing | source |
|---|---|
| shader code | `Content/Shaders/**` - the game's files, flattened, not rewritten |
| cbuffer field offsets | read back from the compiled SPIR-V (`reflect.py`) |
| LBuffer format R11G11B10_FLOAT | `MyGBuffer::get_LBufferFormat` IL |
| no backface culling | `MyCloudRenderer::Render` - `NocullRasterizerState` |
| blend / depth state | `BlendTransparent`, `DepthTestReadOnly`, same method |
| `CloudsConstants{World,ViewProj,Color}` | the engine's own struct |
| camera-relative world space | `ViewProjectionAt0`, and `get_camera_position()` returns 0 |
| matrix packing | **measured** by `calib/matrix.hlsl`, not reasoned about |

`./check.sh` re-measures all of it. Run it before trusting a frame.

## Known divergences - stated, not hidden

1. **Compiler.** The game uses FXC (D3DCompile, DX11). This uses glslang's
   HLSL front end. Same source, different code generation. The matrix-packing
   calibration exists because that difference could have been silent.
2. **`precise` is dropped** and FXC's `FLOAT`/`BOOL` spellings are shimmed.
   Both are documented in `prep.py`; neither can change a value.
3. **Compound assignment onto a matrix swizzle** is expanded to its own
   definition (`a op= b` -> `a = a op (b)`). Same arithmetic.
4. **The proxy sphere** is generated here with float32 attributes; the engine
   streams a packed `.mwm`. Vertex precision only.
5. **Vertex attributes are in one buffer**; the engine uses two. The shader
   cannot tell.
6. **The atmosphere, terrain and fog passes are not wired in.** The TONEMAP
   now is (`post.py`, the engine's own
   `Postprocess/Tonemapping/Main.hlsl` with the engine's own exposure rule
   from `CalculateExposure`), so a frame can be compared with a photograph
   without the comparison being between two different pipelines. The rest of
   what you see is still the cloud pass over a
   flat cleared colour - not the finished frame the player sees.

## Use

    ./check.sh                                  # re-measure every assumption
    python3 render_clouds.py alt=200 pitch=35   # one frame -> frame.png
    ./anim.sh 8 25 200 35 ground                # a GIF, because stills hide motion


## Material functions, measured rather than looked at

`snowtest/` runs a shipping shader function on the GPU and reads its outputs
back as numbers. It exists because the terrain pass is not wired in yet - the
voxel material is a permutation needing a generated `Declarations.hlsli`, the
GBuffer pixel stage, merge-instancing SRVs and material texture arrays - but
the function this project actually adds to that shader is small, pure, and can
be executed on its own.

    python3 snowtest/check.py                     # nine checks, exact floats
    mono probe > days.txt && python3 snowtest/season.py < days.txt   # the GIF

The function compiled there is `shaders/GroundSnow_HV.hlsli`, unmodified - the
same text that gets included into the engine's `TriplanarMulti/Pixel.hlsl`. So
the thing tested and the thing shipped are one file, and a drift between them
is not possible rather than merely unlikely.

What this does NOT do is prove the splice site: that needs the terrain pass,
and that is the next piece of this harness.

### A fix this needed

`Target.pixels()` had bytes-per-pixel as two inline conditionals that knew
about exactly two formats, and silently dropped alpha. Asking for a 32-bit
float target - which is what a numeric probe wants - made the readback copy
four times what the staging buffer held. There is now a format table, an error
by name for a format it does not know, and `pixels(4)` for the alpha.


## What the white-planet investigation established (2026-10-25)

`check.sh` section 6 fails: 37.5 per cent of the disc reads white against a
band of 10 to 32 and an Earth reference of 19.7. Four candidates, three
eliminated by measurement:

| candidate | verdict |
|---|---|
| the harness's own `pixels()` change | NO - same frame byte-identical before and after |
| the cloud physics | NO - matches Wood (2012) on deck depth, water path and optical depth at once, given a marine airmass |
| the missing tonemap | NO - wiring it moved 37.5 to 35.1 per cent |
| the cloud MAP | the remaining one, and it is not a simulation output at all |

`tools/gen_weather_map.py` builds the deck from a hand-written zonal profile
normalised to ISCCP's **total** cloud amount of 0.676, and encodes R =
coverage, G = type. There is nothing in it about optical thickness, so the
shader draws Earth's total cloud amount as a uniformly substantial deck.

On Earth that same 0.676 of cover reads only 19.7 per cent white *because most
of it is optically thin* - and the model knows which parts: its own climatology
puts 45.5 per cent of the sunlit planet below optical depth 4. That number
never reaches the texture.

So the deck is not too extensive and it is not made of the wrong stuff; every
part of it is drawn equally thick.
