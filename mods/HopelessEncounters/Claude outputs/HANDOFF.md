# HopelessVolumetrics - source handoff

David Mulkey / Hopeless Engineering. Watermark id `HV-09FE-2026-10-23`.
Snapshot: 2026-10-23. Deployed build: 0.2.1, sha256 `737f1869...`.

A Space Engineers Pulsar plugin that replaces the cloud pixel shader with a
raymarch through a SIMULATED cloud, plus a headless renderer that runs the
game's own shaders offline so changes can be checked without launching SE.

---

## 1. What is here

```
src/          the cloud simulation. Pure C#, no game types, no dependencies.
              Builds and runs with mono alone.
test/         133 checks over that simulation. ./run.sh runs all of them.
shaders/      Clouds_HV.hlsl - the payload spliced into Keen's Clouds.hlsl.
plugin/       the Pulsar plugin. ./build.sh builds it against the game DLLs.
tools/        texture generators + verifiers for the two cloud textures.
headless/     THE IMPORTANT PART - see section 4.
```

`./run.sh` - the whole simulation, 133 checks, no game needed.
`./tools/validate_payload.sh` - the shader payload compiles.
`headless/check.sh` - the harness's own assumptions, re-measured.

## 2. The simulation (src/)

Not a noise field with a cloud-shaped curve on it. A lifted air parcel:

- `Thermo.cs` - saturation vapour pressure (Bolton 1980), moist adiabatic
  lapse rate, adiabatic liquid water, extinction `3*LWC/(2*rho_w*r_e)`.
- `Parcel.cs` - `Sounding` (an airmass) and the ascent. Cloud base is the
  lifting condensation level. Cloud top is where the ascent stops, found by
  integrating the updraft's kinetic energy `w^2 += 2*B*dz` rather than by
  looking for the first non-buoyant level - that is what gives convective
  inhibition, lid-punching and anvil overshoot from one mechanism.
- `CloudProfile.cs` - the compact form the renderer gets. Droplet radius is
  DERIVED from the water present and the aerosol, not supplied.
- `Wind.cs` - Ekman spiral, shear, advection.
- `CloudLife.cs`, `Disturbance.cs` - cell life cycle, and the physics of a
  wake through cloud. BOTH ARE BUILT AND TESTED BUT NOT YET USED by the
  renderer.
- `Defines.cs` - the single place the simulation becomes shader constants.

Validated against three independent measured sources, not against taste:

| | model | observed |
|---|---|---|
| marine deck thickness | 325 m | Wood (2012): median 320 m |
| liquid water path | 110 g/m2 | 40-150 g/m2 |
| optical depth | 13.8 | usually < 20 |
| droplet radius maritime | 10.3 um | Geerts: 12.7 um |
| droplet radius continental | 5.7 um | Geerts: 7.3 um |
| cap that an ordinary trigger breaks | 53 J/kg breaks, 68 holds | Stull: "about 60" |

## 3. The shader (shaders/Clouds_HV.hlsl)

Spliced into Keen's `Transparent/Clouds/Clouds.hlsl` at compile time by a
Harmony prefix on the 11-argument `MyShaderCompiler.Compile`, at
`Priority.Last`. HopelessWater also rewrites that file, so this composes with
whatever source the chain provides rather than replacing it.

The engine multiplies the layer's `Color` by fade and by
`CloudsIntensityMultiplier`, so Color cannot be used to pass parameters.
Everything is injected as `#define`s instead (`Shaders.Defines()`).

Three bugs were found and fixed in it on 2026-10-23, all by the harness:

1. **Coverage was an additive bias.** `saturate(weather + bias)` does not
   survive mip filtering, because saturate does not commute with averaging.
   From orbit the footprint averaged the map to its mean of 0.62 and
   `0.62 - 0.55` clamped to nothing: the planet had NO clouds from space.
   Coverage is now a multiplier, which does commute.
2. **Distance LOD diluted instead of mixing.** Converging density to its mean
   fills a far pixel with half-strength cloud; at this optical depth that is
   still opaque, so the planet came back solid white. It is now the
   independent-column approximation: some fraction cloud, the rest clear.
3. **The shape field was isotropic**, so a column counted as cloudy if any
   height was, and projected cover far exceeded the map's fraction. Clouds are
   columns; the footprint lookup is squashed radially now.

## 4. The headless renderer (headless/) - READ THIS FIRST

Runs **the game's own shaders**, compiled from the game's own HLSL, on a
software GPU (Vulkan/lavapipe). There is no reimplementation anywhere in the
path. This exists because the previous approach - a Python model of the shader
- drifted and cost a session's work: the model marched the whole chord through
the planet while the real shader clipped to the cloud slab, so a space view
came back empty and looked exactly like the shader being broken.

Setup on a fresh machine:

    apt-get install -y mesa-vulkan-drivers libvulkan1 vulkan-tools \
                       vulkan-validationlayers glslang-tools spirv-tools
    pip install vulkan numpy pillow

Then:

    headless/check.sh                               # re-measure assumptions
    python3 headless/render_clouds.py alt=200 pitch=35
    python3 headless/frame.py                       # atmosphere + clouds
    headless/anim.sh 8 25 200 35 ground             # a GIF

Everything it assumes about the engine was read out of the game, not guessed:
cbuffer offsets from the compiled SPIR-V; `R11G11B10_FLOAT` from
`MyGBuffer::get_LBufferFormat`; `NocullRasterizerState`, `BlendTransparent`,
`DepthTestReadOnly` from `MyCloudRenderer::Render`; camera-relative world
space from `ViewProjectionAt0`. Matrix packing is MEASURED by
`calib/matrix.hlsl` (glslang decorates HLSL cbuffer matrices RowMajor where
FXC packs column-major; the observable behaviour matches FXC, but that had to
be checked, not reasoned about).

`headless/README.md` lists every known divergence from the game.

## 5. What is wrong right now - the honest list

- **The weather map has no longitudinal structure.** Zonally it is right
  (area-weighted mean 0.623 against Earth's ~0.67, ITCZ 0.775, subtropics
  0.56) but p5 is 0.259, so nowhere on the planet is genuinely clear, and
  there are no weather systems - no fronts, no spirals, no convective
  clusters. Measured decorrelation length is 7 km zonal by 10 km meridional
  on a 377 km circumference, i.e. isotropic blobs. Earth's defining feature at
  this scale is long thin curved bands. **This is the biggest visual gap.**
  The dynamics layer in `src/` (wind, shear, cell life cycle) exists to drive
  this and is not yet connected.
- **Cloud edges are hard and stair-stepped** - march aliasing, not addressed.
- **The atmosphere pass runs but its colour is wrong.** `headless/frame.py`
  executes the engine's `AtmosphereGBuffer.hlsl` and gets a scattering
  gradient, but `PlanetScaleFactor`, `AtmosphereScaleFactor` and the beta
  scaling are marked `untraced` in `headless/atmosphere.py` - I have not
  followed them to their source in the game, and the sky comes out mauve
  rather than blue. **Tracing those three constants is a well-defined job.**
- **Terrain, fog and tonemap passes are not wired in**, so a headless frame is
  not yet the finished frame a player sees.
- `Disturbance.cs` and `CloudLife.cs` are tested but unused.

## 6. House rules this code was written under

- Check the game's CODE, not documentation, before building on a claim.
- Every new test is proven change-sensitive by breaking the code on purpose.
- No non-ASCII in shipped .cs or docs. No dependencies.
- Derived, not typed: if a number can be computed from something measured,
  compute it.
- Where a constant could not be traced, say so in the code at the point of
  use. There are three such places and they are all labelled `untraced`.
