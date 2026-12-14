// HopelessVolumetrics - volumetric replacement for Space Engineers' cloud shader.
//
// Compiled in place of Content/Shaders/Transparent/Clouds/Clouds.hlsl by a
// Harmony prefix on MyShaderCompiler.Compile(string path, ...), which rewrites
// the path argument to point here. Every <...> include below resolves against
// the game's own Shaders folder, because MyIncludeProcessor.Open sends system
// includes to m_basePath (= MyShaderCompiler.ShadersPath) regardless of where
// the file being compiled lives. Verified from IL_354C7.
//
// The vertex shader is UNCHANGED from Keen's. Only the pixel shader is replaced.
//
// WHAT WE GET FOR FREE, measured from the original shader:
//   input.positionWorld   - the shell point, in CAMERA-RELATIVE world space
//                           (Frame.hlsli defines get_camera_position() as 0)
//   World._41.._43        - the planet centre, camera-relative
//   Color                 - a float4 of OUR parameters; see below
// so the ray origin is the origin, the ray direction is
// normalize(input.positionWorld.xyz), and no new bindings are needed at all.
//
// CloudsConstants is at register(b1). So is AtmosphereConstants. They collide,
// so AtmosphereCommon.hlsli cannot be included; the two formulae we want from
// it (ray/sphere and Henyey-Greenstein) are reproduced here instead.

#ifndef NUMTHREADS
#define NUMTHREADS 1
#endif
#ifndef NUMTHREADS_X
#define NUMTHREADS_X NUMTHREADS
#endif
#ifndef NUMTHREADS_Y
#define NUMTHREADS_Y NUMTHREADS_X
#endif

#include <Frame.hlsli>
#include <VertexTransformations.hlsli>
#include <Lighting/Fog.hlsli>

cbuffer CloudsConstants : register(b1) {
	matrix World;
	matrix ViewProj;
	float4 Color;
};

Texture2D<float4> ColorMetalTexture : register(t0);   // weather map: r=coverage g=type
Texture2D<float4> AlphamaskTexture  : register(t1);   // shape atlas: r=base g=erosion

SamplerState Sampler : register(s0);

struct VsInputVertex
{
	float4 positionLocal : POSITION0;
	uint2 normal : NORMAL0;
	float4 tangent4 : TANGENT0;
	float2 uv : TEXCOORD0;
};

struct PsInput
{
	float4 positionScreen : SV_Position;
	float3 normal : NORMAL0;
	float2 uv : TEXCOORD0;
	float4 positionWorld : POSITION0;
};

void __vertex_shader(VsInputVertex inputVertex, out PsInput output)
{
	output.positionWorld = mul(unpack_position_and_scale(inputVertex.positionLocal), World);
	output.positionScreen = mul(output.positionWorld, ViewProj);
	output.normal = normalize(mul(unpack_normal(inputVertex.normal), (float3x3)World));
	output.uv = inputVertex.uv;
}

// ===================== HV PAYLOAD BEGIN =====================
// Everything below this line is spliced into whatever copy of Clouds.hlsl the
// shader compiler is about to build, replacing its __pixel_shader. Keeping it
// in one contiguous, self-contained block is what lets HopelessVolumetrics
// compose with other plugins that rewrite the same file (HopelessWater pastes
// its own fog into it) instead of fighting them for the path.
// It must not depend on anything declared only in OUR copy of the file.

// PARAMETERS DO NOT COME THROUGH Color. They cannot.
//
// MyCloudRenderer::Render multiplies the layer's Color before it ever reaches
// the shader (IL_37591..IL_375D1):
//
//     Color = Settings.Color * fade * float4(CloudsIntensityMultiplier.xxx, a)
//
// Packing (slabLo, slabHi, coverBias, density) into it therefore arrived
// scaled by a render setting. The coverage bias in particular became large and
// negative, so saturate(coverage + bias) clamped to zero and HvDensity returned
// 0 on its first test for every sample of every ray - a completely black sky
// that looked identical to "the march found no cloud".
//
// So the numbers below are injected as #defines by the plugin at splice time
// (Shaders.Splice), which keeps one source of truth in Layers.cs, and the slab
// is derived from layerScale - which comes out of the World matrix and is NOT
// scaled by anything.
//
// Fallbacks only matter if the injection ever fails; they are deliberately
// recognisable rather than plausible.
// HV_BASE_FRAC and HV_TOP_FRAC used to live here. They are gone: the slab is
// no longer a fraction of anything, it is the cloud base and top in metres,
// and the shader recovers each planet's sea level from the layer scale.
// COVERAGE IS A FRACTION, AND IT IS SCALED, NEVER OFFSET.
//
// This used to be an additive bias: cov = saturate(weather + bias), with bias
// at -0.55. It broke the sky in a way no still frame revealed and no CPU model
// reproduced, because the fault is in how the weather map FILTERS.
//
// The map stores actual cloud fraction, so its mip chain is a box average of
// cloud fraction - which is exactly what you should see when a pixel covers
// many clouds. But saturate() does not commute with averaging:
//     mean(saturate(x - b))  !=  saturate(mean(x) - b)
// Near the ground you sample fine mips and see the peaks of the field. From
// orbit the footprint is huge, the sample converges to the map's mean of
// 0.62, and saturate(0.62 - 0.55) collapses to almost nothing. Measured in
// the headless harness: at bias -0.55 the planet from 70 km was 0.0% covered
// - the clouds were simply not there from space, which is the one thing that
// was explicitly asked for.
//
// A SCALE commutes with the box filter - mean(k*x) = k*mean(x) - so the same
// cloud fraction survives at every distance. Anything else that wants to
// change how cloudy the world is belongs in the map, not here.
#ifndef HV_COVER_SCALE
#define HV_COVER_SCALE   1.0
#endif

// ---------------------------------------------------------------------------
// SIMULATED CLOUD PROFILE.
//
// Every one of these comes out of the parcel model in HopelessVolumetrics'
// simulation (Thermo/Parcel/CloudProfile), computed on the CPU once per planet
// from its surface temperature, dew point and lapse rate. Not one of them is a
// number I picked because the sky looked better with it.
//
//   HV_CLOUD_BASE   lifting condensation level, metres above sea level
//   HV_CLOUD_TOP    where the ascent that built the cloud stops
//   HV_LWC_SLOPE    adiabatic liquid water gain, kg/m^3 per metre of lift
//   HV_ENTRAIN      fraction of that water lost to dry air mixing in
//   HV_ENTRAIN_SCALE  depth over which entrainment takes hold, metres
//   HV_EFF_RADIUS   droplet effective radius, metres (maritime 12um, land 7um)
//
// The fallbacks are a marine stratocumulus deck, so a failed injection still
// produces cloud rather than a black screen - but the base is deliberately an
// un-round number, so a sky built from fallbacks is recognisable in the log.
#ifndef HV_SHELL_MARGIN
#define HV_SHELL_MARGIN  0.06
#endif
#ifndef HV_SLAB_LO
#define HV_SLAB_LO       1237.0
#endif
#ifndef HV_SLAB_HI
#define HV_SLAB_HI       2437.0
#endif
#ifndef HV_THINNEST_DECK
#define HV_THINNEST_DECK 200.0
#endif
#ifndef HV_OVERSHOOT
#define HV_OVERSHOOT     240.0    // m a mature cell punches above the deck
#endif
#ifndef HV_EIL
#define HV_EIL           52.0     // m of cloud-top entrainment interface
#endif
#ifndef HV_BASE_SPREAD
#define HV_BASE_SPREAD   63.0     // m of cell-to-cell base scatter
#endif
#ifndef HV_TOP_SPREAD
#define HV_TOP_SPREAD    148.0    // m the capping lid itself varies by
#endif

#ifndef HV_MID_BASE
#define HV_MID_BASE      0.0
#endif
#ifndef HV_MID_TOP
#define HV_MID_TOP       0.0
#endif
#ifndef HV_MID_LWC
#define HV_MID_LWC       1.0e-4
#endif
#ifndef HV_MID_RADIUS
#define HV_MID_RADIUS    1.02e-5
#endif
#ifndef HV_MID_COVER
#define HV_MID_COVER     0.284
#endif
#ifndef HV_LOW_COVER
#define HV_LOW_COVER     1.0
#endif
#ifndef HV_HIGH_BASE
#define HV_HIGH_BASE     0.0
#endif
#ifndef HV_HIGH_TOP
#define HV_HIGH_TOP      0.0
#endif
#ifndef HV_HIGH_IWC
#define HV_HIGH_IWC      3.0e-6
#endif
#ifndef HV_HIGH_RADIUS
#define HV_HIGH_RADIUS   2.18e-5
#endif
#ifndef HV_HIGH_COVER
#define HV_HIGH_COVER    0.320
#endif
#ifndef HV_RHO_ICE
#define HV_RHO_ICE       917.0
#endif
#ifndef HV_CLOUD_BASE
#define HV_CLOUD_BASE    1237.0
#endif
#ifndef HV_CLOUD_TOP
#define HV_CLOUD_TOP     2437.0
#endif
#ifndef HV_LWC_SLOPE
#define HV_LWC_SLOPE     1.6e-6
#endif
#ifndef HV_ENTRAIN
#define HV_ENTRAIN       0.35
#endif
#ifndef HV_ENTRAIN_SCALE
#define HV_ENTRAIN_SCALE 900.0
#endif
#ifndef HV_EFF_RADIUS
#define HV_EFF_RADIUS    12.0e-6
#endif
#ifndef HV_CUMULIFORM
#define HV_CUMULIFORM    0.3        // 0 = flat sheet, 1 = tower
#endif

// THE NIGHT SKY IS NOT THE DAY SKY.
//
// After sunset the ground keeps radiating heat away and stops receiving any,
// so the air against it cools and the deep well-mixed layer of the afternoon
// collapses into a shallow stable one, typically 20 to 500 m deep. Three
// things follow, and all three were missing: convection has nothing feeding
// it so the cumulus deck dies; the surface cools toward its dew point so what
// cloud remains sits lower; and if it reaches the dew point the cloud is on
// the ground, which is fog.
//
// The simulation computes both skies on the CPU and sends both, because these
// are compile-time constants and cannot be recomputed per frame. The shader
// blends between them on the local sun elevation, which the engine already
// provides as the directional light vector.
#ifndef HV_NIGHT_BASE
#define HV_NIGHT_BASE       200.0
#endif
#ifndef HV_NIGHT_TOP
#define HV_NIGHT_TOP        400.0
#endif
#ifndef HV_NIGHT_LWC_SLOPE
#define HV_NIGHT_LWC_SLOPE  1.6e-6
#endif
#ifndef HV_NIGHT_ENTRAIN
#define HV_NIGHT_ENTRAIN    0.55
#endif
#ifndef HV_NIGHT_ENTRAIN_SCALE
#define HV_NIGHT_ENTRAIN_SCALE 1500.0
#endif
#ifndef HV_NIGHT_CUMULIFORM
#define HV_NIGHT_CUMULIFORM 0.0
#endif
#ifndef HV_NIGHT_DROPLET_N
#define HV_NIGHT_DROPLET_N  1.0e8
#endif
#ifndef HV_NIGHT_LWC_CAP
#define HV_NIGHT_LWC_CAP    3.5e-3
#endif
#ifndef HV_NIGHT_HAS_CLOUD
#define HV_NIGHT_HAS_CLOUD  1.0
#endif

// Sun elevations, in sin(elevation), over which day turns into night. Civil
// twilight ends when the sun is 6 degrees below the horizon, and the
// convective decay is not instant, so the handover runs from a little above
// the horizon to a little below it.
#define HV_NIGHT_HI      0.10       // sun ~6 deg up: still daytime
#define HV_NIGHT_LO     -0.10       // sun ~6 deg down: fully night
#ifndef HV_DROPLET_N
#define HV_DROPLET_N     1.0e8      // droplets per m^3; the aerosol, not a size
#endif
#ifndef HV_LWC_CAP
#define HV_LWC_CAP       3.5e-3     // kg/m^3, where droplets rain out
#endif
#ifndef HV_FREEZING
#define HV_FREEZING      0.0        // 0 C level, m; 0 means none in this cloud
#endif
#ifndef HV_ICE_RADIUS
#define HV_ICE_RADIUS    30.0e-6
#endif
#ifndef HV_R_EFF_RATIO
#define HV_R_EFF_RATIO   1.1
#endif

// Wind, from the Ekman spiral in the simulation's WindProfile. Direction is
// radians in the local east/north plane; veer is how far friction has turned
// the surface wind back from the free-stream direction.
#ifndef HV_WIND_SPEED
#define HV_WIND_SPEED    9.0
#endif
#ifndef HV_WIND_DIR
#define HV_WIND_DIR      0.0
#endif
#ifndef HV_WIND_VEER
#define HV_WIND_VEER     0.5236
#endif
#ifndef HV_WIND_SHEAR
#define HV_WIND_SHEAR    0.0019
#endif
#ifndef HV_CELL_METRES
#define HV_CELL_METRES   950.0
#endif
#ifndef HV_CELL_LIFE
#define HV_CELL_LIFE     1920.0
#endif
#ifndef HV_JET_SPEED
#define HV_JET_SPEED     30.0
#endif
#ifndef HV_JET_LAT
#define HV_JET_LAT       45.0
#endif
#ifndef HV_JET_WIDTH
#define HV_JET_WIDTH     15.0
#endif
#ifndef HV_WAVE_N
#define HV_WAVE_N        5.0
#endif
#ifndef HV_WAVE_AMP
#define HV_WAVE_AMP      10.0
#endif
#ifndef HV_JET_PHASE
#define HV_JET_PHASE     0.0
#endif
#ifndef HV_PHASE_TILT
#define HV_PHASE_TILT    0.030
#endif
#ifndef HV_TROPOPAUSE
#define HV_TROPOPAUSE    11000.0
#endif
#ifndef HV_EKMAN_DEPTH
#define HV_EKMAN_DEPTH   1000.0
#endif

#define HV_RHO_WATER     1000.0     // kg/m^3. Not a tunable; it is water.

// ---------------------------------------------------------------------------
// Tunables. Compile-time so they cost nothing.
// ---------------------------------------------------------------------------
#define HV_DEBUG         0       // 0 = render clouds; 1,3,4,5 are diagnostic modes
#define HV_PI            3.14159265358979
#define HV_N             128.0      // the baked volume is 128^3
#define HV_TILES_X       16.0
#define HV_ATLAS_W       2048.0
#define HV_ATLAS_H       1024.0
#define HV_WEATHER_W     2048.0     // weather map width, for footprint LOD
#define HV_TILE_METRES   7000.0     // one wrap of the volume spans this much world
#define HV_TAU_STEP      0.5     // most optical depth allowed in one sample
#ifndef HV_GRAZE_FLOOR
#define HV_GRAZE_FLOOR   0.50    // floor on |d(altitude)/d(path)| in the cap
#endif
#define HV_STEPS_MIN     28
#ifndef HV_STEPS_MAX
#define HV_STEPS_MAX     64
#endif
// HOW MANY ITERATIONS THE MARCH MAY SPEND, as a multiple of the nominal step
// count. It is separate from HV_STEPS_MAX on purpose: that one also sets the
// nominal stride `seg`, so raising it to buy iterations silently shortens
// every clear-air step as well and the two effects cannot be told apart.
#ifndef HV_STEP_BUDGET
#define HV_STEP_BUDGET   3
#endif
#define HV_LIGHT_STEPS   6
#define HV_LIGHT_BASE    90.0
#define HV_LIGHT_GROW    1.75
#define HV_MS_OCTAVES    3
#define HV_AMBIENT       0.52
#define HV_GROUND_BOUNCE 0.16
#define HV_FOG_BLEND     0.25    // how much of the engine's fog to accept
#define HV_PHASE_G       0.72
#define HV_SHAPE_MEAN    0.5     // measured: mean(shape) = 0.5 * cov

// VERTICAL COHERENCE. How much of a metre of ALTITUDE counts as a metre of
// noise, for the shape lookup.
//
// Clouds are columns. A cumulus occupies a patch of sky from its base to its
// top; it does not reappear somewhere else 200 m higher. Sampling the shape
// field isotropically breaks that: a ray crossing the deck tests the noise at
// every height independently, so a column counts as cloudy if ANY height is
// cloudy, and the projected cloud cover comes out far above the fraction the
// weather map actually specifies. Seen from orbit with a map averaging 0.62,
// the planet rendered close to solid white.
//
// Squashing the radial axis makes a cloud's horizontal footprint nearly the
// same at every height, so "62 percent cloud fraction" means 62 percent of
// the planet, seen from anywhere. The erosion octave is left isotropic, so
// the cloud still has vertical detail - it just stops being a different cloud
// every few hundred metres.
// Area-weighted mean of the weather map's TYPE channel, measured from the
// shipped hv_clouds_cm.dds rather than assumed. It is here so the map can
// supply an ANOMALY and the airmass the level - the same structure
// gen_weather_map.py already uses for coverage, where a solved offset puts the
// area-weighted mean on ISCCP's 0.676. check.sh re-measures the texture and
// fails if this drifts from it.
#define HV_TYPE_MEAN     0.5537
#define HV_EROSION_FREQ  3.0
#define HV_EROSION_AMT   0.35

// ---------------------------------------------------------------------------
// The 3D volume, stored as a 16 x 8 grid of 128x128 slices in a Texture2D.
// Nothing binds t2+ during the cloud pass, so a Texture3D is not available
// without a C# binding patch. A flipbook needs no engine change at all.
// ---------------------------------------------------------------------------
float2 HvSlice(float2 f, float slice)
{
	float tx = fmod(slice, HV_TILES_X);
	float ty = floor(slice / HV_TILES_X);
	// Wrap inside the tile ourselves, then inset by half a texel: hardware
	// filtering cannot wrap within a tile, and without the inset the bilinear
	// tap bleeds into the neighbouring slice.
	float2 g = clamp(frac(f), 0.5 / HV_N, 1.0 - 0.5 / HV_N);
	float2 uv = (float2(tx, ty) * HV_N + g * HV_N) / float2(HV_ATLAS_W, HV_ATLAS_H);
	return AlphamaskTexture.SampleLevel(Sampler, uv, 0).rg;
}

// Trilinear through the flipbook: hardware bilinear within each slice, manual
// lerp across Z.
float2 HvVolume(float3 q)
{
	float3 f = frac(q);
	float z = f.z * HV_N;
	float z0 = floor(z);
	float wz = z - z0;
	float2 a = HvSlice(f.xy, fmod(z0, HV_N));
	float2 b = HvSlice(f.xy, fmod(z0 + 1.0, HV_N));
	return lerp(a, b, wz);
}

// Equirectangular weather lookup by direction. The map was generated by
// evaluating noise ON THE SPHERE, so there is no seam and no polar pinching to
// work around here.
float2 HvWeather(float3 n, float mip)
{
	float lon = atan2(n.z, n.x);
	float lat = asin(clamp(n.y, -1.0, 1.0));
	float2 uv = float2(lon * (0.5 / HV_PI) + 0.5, 0.5 - lat * (1.0 / HV_PI));
	return ColorMetalTexture.SampleLevel(Sampler, uv, mip).rg;
}

float HvRemap(float v, float lo, float hi)
{
	return saturate((v - lo) / max(hi - lo, 1e-5));
}

// Density at a point. Returns 0 fast where there is nothing, which is what
// pays for long rays.
// THE LIFE CYCLE. src/CloudLife.cs has modelled a convective cell's stages
// since before this renderer existed - growing, mature, dissipating, with a
// vigour that peaks in the middle and a top that climbs then sinks, checked by
// eleven tests - and the shader never called it. So the sky carried the same
// pattern around forever: no cloud ever formed, none ever died, and with the
// wind set to zero it was a photograph.
//
// Vigour and top fraction, replicated from Cell.VigourAt and
// Cell.TopFractionAt as functions of PHASE alone, so test/Bridge.cs can check
// these curves against the simulation's the way it checks the jet.
float HvVigour(float p)
{
	if (p <= 0.0 || p >= 1.0) return 0.0;
	if (p < 0.35) return p / 0.35;          // the updraft building
	if (p < 0.65) return 1.0;               // mature
	return (1.0 - p) / 0.35;                // the downdraft starving it
}

float HvTopFraction(float p)
{
	if (p >= 1.0) return 0.0;
	if (p < 0.35) return 0.25 + 0.75 * (p / 0.35);
	if (p < 0.65) return 1.0;
	return 0.4 + 0.6 * ((1.0 - p) / 0.35);
}

// WHERE EACH CELL IS IN ITS LIFE, from position and the clock.
//
// THE PHASE OFFSET MUST BE SPREAD OVER THE WHOLE CYCLE, and getting that wrong
// is a subtler failure than it sounds. The first version used a sum of three
// incommensurate sinusoids, normalised: smooth, seamless, cheap, and WRONG,
// because a sum of sines is bell-distributed rather than uniform, so most
// cells started near the middle of their life and the entire sky then went
// through its stages as one body. Measured, with the wind off: every tile of
// the frame brightened together, +22 to +53 of 255, a standard deviation of
// 9.1 across tiles against a mean of +35.4. Not a sky of cells - one cell the
// size of the sky.
//
// frac() of a higher-frequency sum would spread the distribution, and would
// put a sawtooth discontinuity through the field - a hard edge in the LIFE of
// a cloud, which shows as a crease of sky that brightens and fades as a unit.
// The worst kind of artefact, because it only appears over time.
//
// So the offset comes from the shape volume, sampled at the cell scale. That
// field is already built to be decorrelated at its tile size, roughly uniform
// in value, and seamless on a sphere - which is exactly the three properties
// wanted. It costs one texture sample per density evaluation, and it is
// sampled at an OFFSET position so a cloud's life does not correlate with its
// own shape; otherwise clouds would always start dying at the same place in
// their own outline.
//
// Evaluated on the FOOTPRINT, with the altitude removed, so a whole column
// shares one phase - otherwise the base and the top of one cloud would be in
// different stages of life.
//
// And on the ADVECTED footprint, so a cell travels with the flow and lives its
// life as it goes. A convective cell is a Lagrangian object; cells pinned to
// the ground while the noise slides through them would be a grid of stationary
// lamps.
float HvCellPhase(float3 adv, float3 n, float altitude)
{
	float3 g = (adv - n * altitude) * (1.0 / max(HV_CELL_METRES, 1.0));
	float off = HvVolume(g + float3(13.7, 41.3, 7.9)).r;
	return frac(frame_.frameTime / max(HV_CELL_LIFE, 1.0) + off);
}

// A CELL'S OWN IDENTITY, 0..1, steady for its whole life.
//
// The same footprint HvCellPhase uses, with the altitude removed and the SAME
// advection, so this belongs to the same cell: the base of a cloud and the
// phase of a cloud have to be two facts about one object. Sampled at a
// different offset from the phase so a cell's base height does not correlate
// with where it is in its life - a sky where the tall clouds were
// systematically the low-based ones would read as a pattern.
//
// No frameTime: this is what the cell IS, not what it is doing.
// `scale` widens the footprint: 1 is one cell, 4 is a patch of landscape.
// THE ALTITUDE COMES OFF FIRST. Scaling the advected position before removing
// the radial part makes the sample point depend on altitude, so the value is
// no longer constant up a column - and a cloud whose TOP changes as you march
// up it is not a cloud, it is a smear. That is exactly what it drew.
float HvCellHash(float3 adv, float3 n, float altitude, float scale)
{
	float3 foot = (adv - n * altitude)
	            * (1.0 / max(HV_CELL_METRES * scale, 1.0));
	return HvVolume(foot + float3(61.1, 5.3, 29.7)).r;
}

// EXTINCTION PER METRE FROM CONDENSATE, in one place.
//
// Lifted out of HvLowDeck so the storm uses the SAME chain rather than a
// second copy of it that can drift. The droplet radius is derived, not handed
// in: air carries a population of condensation nuclei, not a size, so
//     LWC = N * (4/3) pi rho_w r_v^3
// inverted gives the volume radius and the effective radius is a little
// larger. Above the freezing level the condensate is ice, which is far
// coarser and therefore much less opaque per unit mass - which is why an
// anvil is thin and fibrous while the wall below it is opaque.
float HvSigma(float lwcHere, float altitude, float dropN)
{
	if (lwcHere <= 0.0) return 0.0;
	float reff;
	if (HV_FREEZING > 0.0 && altitude >= HV_FREEZING)
	{
		reff = HV_ICE_RADIUS;
	}
	else
	{
		float rv = pow(3.0 * lwcHere
		    / (4.0 * HV_PI * HV_RHO_WATER * dropN), 1.0 / 3.0);
		reff = rv * HV_R_EFF_RATIO;
	}
	if (reff <= 0.0) return 0.0;
	return (3.0 * lwcHere) / (2.0 * HV_RHO_WATER * reff);
}

// ONE DECK OF THREE. The boundary-layer cloud: cumulus and stratocumulus,
// built from a parcel lifted off the ground, with its water increasing upward
// from a flat base at the condensation level.
// THE JET, as a function of position: the same spectrum src/Synoptic.cs sums,
// so this computes the field the simulation computes rather than an imitation
// of it. test/Bridge.cs checks the two against each other point by point.
//
// A Gaussian profile about a MEANDERING axis. The axis is three wavenumbers
// with amplitudes falling as 1/k^2 and fixed irrational phase offsets so they
// never line up into symmetry, plus a phase tilt with latitude - which is what
// makes a frontal band trail away from its low in a slant instead of lying
// along a parallel.
void HvJetWind(float latDeg, float lonRad, out float east, out float north, out float axisOut)
{
	float hemi = latDeg >= 0.0 ? 1.0 : -1.0;
	float sum = 0.0, slope = 0.0, norm = 0.0;
	int lo = (int)max(2.0, HV_WAVE_N - 1.0);
	int hi = (int)(HV_WAVE_N + 1.0);
	[loop]
	for (int k = lo; k <= hi; k++)
	{
		float fk = (float)k;
		float amp = 1.0 / (fk * fk);
		float ph = HV_JET_PHASE + fk * 2.39996323
		         + (hemi > 0.0 ? 0.0 : 1.61803399) * fk
		         + HV_PHASE_TILT * latDeg;
		sum += amp * sin(fk * lonRad + ph);
		slope += amp * fk * cos(fk * lonRad + ph);
		norm += amp;
	}
	float inv = 1.0 / max(norm, 1e-9);
	float axis = HV_JET_LAT * hemi + HV_WAVE_AMP * sum * inv;
	axisOut = axis;
	float d = (latDeg - axis) / max(HV_JET_WIDTH, 1e-6);
	float core = exp(-d * d);
	east = HV_JET_SPEED * core;
	// The jet following its own meander, carried into north-south motion.
	north = east * (HV_WAVE_AMP * slope * inv) * (HV_PI / 180.0);
}

// THE SURFACE BELTS, which mirror Synoptic.SurfaceWind on the CPU exactly.
//
// The three circulation cells give three sign changes in ninety degrees, so
// u = -amp * sin(pi * lat / 30) has its zeros at the doldrums, the horse
// latitudes and 60, and its extrema at the trade and westerly maxima. The
// meridional part is the quadrature cosine. The whole pattern is displaced by
// however far this longitude's jet axis has wandered, so a trough drags the
// trades poleward under it - which is what gives the SURFACE a longitudinal
// structure, and therefore what lets a deck's base deform instead of slide.
//
// The shares are the C# constants in Synoptic, written out here because they
// are compile-time constants on both sides; test/Bridge.cs asserts the two
// agree rather than trusting that they do.
#define HV_SURF_SHARE   0.35
#define HV_TRADE_SHARE  0.7777777777777778
#define HV_WEST_SHARE   1.0
#define HV_POLAR_SHARE  0.2222222222222222
#define HV_EQ_WIDTH     5.0

void HvSurfaceWind(float latDeg, float axis, out float u, out float v)
{
	float scale = HV_JET_SPEED * HV_SURF_SHARE;
	float hemi = latDeg >= 0.0 ? 1.0 : -1.0;
	float disp = axis - HV_JET_LAT * hemi;
	float eff = abs(latDeg - disp);
	if (eff > 90.0) eff = 180.0 - eff;
	eff = max(eff, 0.0);
	float share = eff < 30.0 ? HV_TRADE_SHARE
	            : (eff < 60.0 ? HV_WEST_SHARE : HV_POLAR_SHARE);
	u = -scale * share * sin(HV_PI * eff / 30.0);
	// No separate meridional term: the Hadley cell's equatorward surface
	// branch and the Ekman cross-isobar inflow are the same air, and the
	// inflow is the veer below. Carrying both double counted it.
	v = 0.0;
}

// ADVECTION. Clouds ride the wind, and the wind is the same at no two points
// and no two heights.
//
// THREE THINGS, and two of them were missing.
//
// FRICTION turns and slows the wind near the ground - the Ekman spiral. That
// was here.
//
// Above the friction layer the wind keeps GROWING, all the way to the jet.
// That was not, so the shader handed cirrus at 10 km the same speed as the top
// of a cumulus deck. Cirrus is the fastest cloud in the sky.
//
// And the wind VARIES WITH POSITION. That was not here either, and it is the
// larger omission: with one wind vector for the whole planet every level
// slides as a rigid sheet, and a field that only slides cannot stretch along
// shear or gather where the flow converges - which is most of what advection
// is, and what the standing rule on shortcuts names explicitly.
//
// So the profile is the thermal wind picture with its top end made
// position-dependent: the boundary-layer wind at the ground, the LOCAL jet at
// the tropopause, linear in height between them. A field carried by this
// stretches where the jet accelerates into a trough and gathers where it
// decelerates out of one.
//
// Sampling the noise at a position offset backwards along the local wind is
// a first-order semi-Lagrangian back-trace. With a wind that varies in space
// it is exact only for short times; over long times the trace drifts from the
// true characteristic. What it buys is real deformation instead of none, and
// the alternative - integrating the back-trace in sub-steps inside the march's
// inner loop - costs a multiple of the whole pass.
//
// WHAT IS STILL MISSING, said rather than left to be found. The
// THE BOUNDARY LAYER IS LOCAL NOW, and this comment used to say it was not:
// "still one vector for the whole planet, so the deformation grows from
// exactly zero at the ground to its full value at the tropopause: a cumulus
// deck's base still slides". It did, and it does not any more. The surface
// carries the three circulation belts riding the jet's meander, so the strain
// rate at the ground is no longer 0.0 and a deck's base deforms as its top
// does. Nothing new had to be measured for it: the belts come from counting
// the cells.
//
// And nothing here has a LIFE. src/CloudLife.cs models the stages - growing,
// mature, dissipating, with vigour and a climbing-then-sinking top, checked by
// eleven tests - and the shader never calls it, so the same pattern is carried
// around forever and no cloud ever forms or dies.
float3 HvAdvect(float3 rel, float3 n, float altitude)
{
	float3 east = normalize(cross(float3(0.0, 1.0, 0.0), n));
	float3 north = cross(n, east);
	float alt = max(altitude, 0.0);

	// The local jet at the tropopause, and the axis it meanders about.
	float latDeg = asin(clamp(n.y, -1.0, 1.0)) * (180.0 / HV_PI);
	float lonRad = atan2(n.z, n.x);
	float je, jn, axis;
	HvJetWind(latDeg, lonRad, je, jn, axis);

	// The LOCAL surface belt wind, backed and slowed by friction. The Ekman
	// spiral turns and slows whatever geostrophic wind is actually overhead,
	// which is the point of it, so the veer applies to the belt direction and
	// not to a fixed one.
	float su, sv;
	HvSurfaceWind(latDeg, axis, su, sv);
	float sm = sqrt(su * su + sv * sv);
	float gdir = sm > 1e-6 ? atan2(sv, su) : HV_WIND_DIR;
	// The veer turns the wind TOWARD LOW PRESSURE, which is to the left in
	// the northern hemisphere and to the right in the southern, so the sign
	// carries the hemisphere. It read gdir minus the veer with no hemisphere
	// at all - toward high pressure, and the same way in both - which could
	// not be seen while the boundary-layer wind was one arbitrary vector with
	// no isobar to be turned across. With it right, both hemispheres' trades
	// blow equatorward as well as easterly and CONVERGE on the equator.
	// The sense of rotation passes smoothly through zero at the equator the
	// way the Coriolis parameter does, over the observed width of the ITCZ.
	// A step there gave a zonal-mean divergence of -3.9e-2 per second
	// against a few times 1e-4 everywhere else.
	float hemiS = tanh(latDeg / HV_EQ_WIDTH);
	float ek = exp(-alt / HV_EKMAN_DEPTH);
	float wdir = gdir + hemiS * HV_WIND_VEER * ek;
	float wspd = sm * (1.0 - (1.0 - cos(HV_WIND_VEER)) * ek);
	float be = wspd * cos(wdir);
	float bn = wspd * sin(wdir);

	float f = saturate(alt / max(HV_TROPOPAUSE, 1.0));
	float3 wind = east * lerp(be, je, f) + north * lerp(bn, jn, f);
	return rel - wind * frame_.frameTime;
}

float HvLowDeck(float3 rel, float rLo, float rHi, float coverScale, float detail, float wmip, out float ctype, out float frac, inout float4 dbg, out float2 wOut)
{
	frac = 1.0;
	float r = length(rel);
	float3 n = rel / max(r, 1e-5);

	// HOW FAR INTO THE NIGHT THIS PATCH OF SKY IS.
	//
	// The sun's elevation at THIS point on the planet, not the camera's: on a
	// sphere the terminator runs across the sky, so a cloud near the horizon
	// can still be in daylight while the one overhead is not. The engine hands
	// the shader the directional light vector; the local up is the radial
	// direction we already have.
	float sunUp = dot(-frame_.Light.directionalLightVec, n);
	float night = 1.0 - smoothstep(HV_NIGHT_LO, HV_NIGHT_HI, sunUp);

	float2 w = HvWeather(n, wmip);
	wOut = w;   // 0.42.0: HvDensity reuses this fetch (same n, same mip)
	// The boundary-layer deck takes the whole stored amount. ISCCP's 26.5% for
	// low cloud is the fraction of sky where low cloud is the TOPMOST cloud,
	// not where it exists, and the march already composites the decks - so
	// scaling by it would apply the occlusion twice. See Defines.LowShare.
	float cov = saturate(w.x * coverScale * HV_LOW_COVER);
	// A night with no cloud at all is a clear night, and that is a real
	// outcome, not an absence of data: the convection that built the daytime
	// deck has stopped and the air never reached its dew point.
	cov *= lerp(1.0, HV_NIGHT_HAS_CLOUD, night);
	ctype = w.y;
	dbg.x = max(dbg.x, cov);
	if (cov <= 0.001) return 0.0;

	// VERTICAL STRUCTURE FROM THE SIMULATION, not from a curve that looked right.
	//
	// This used to be an invented ramp: a lerp for the cloud top and a hand-made
	// gradient that I tuned until the sky passed. It is now the adiabatic liquid
	// water profile the parcel model produces - water condensing almost linearly
	// above the lifting condensation level, bent over by entrainment of dry air,
	// stopping where the ascent that made it stops.
	//
	// The flat base is not a stylistic choice either: every parcel in the same
	// airmass saturates at the same height, so every cloud shares it.
	// SEA LEVEL IS RECOVERED, NOT INJECTED.
	//
	// One compiled shader serves every planet, so a sea-level radius cannot be
	// a compile-time constant - a 60 km Earthlike and a 9.5 km moon would both
	// get whichever one was baked in. The caller has already placed the slab's
	// lower edge at this planet's cloud base, so sea level is rLo minus the
	// base altitude, exactly, with nothing else needed in scope.
	//
	// It was written as layerScale - HV_CLOUD_TOP * (1 + margin) first, which
	// is the same number but reads a variable that only exists in the pixel
	// shader. Offline validation of the payload caught it; the game would have
	// reported it as a shader compile failure and no clouds at all.
	// The caller placed the slab's lower edge at this planet's lowest cloud
	// base, so the ground datum is rLo minus that altitude. HV_SLAB_LO, not
	// HV_CLOUD_BASE: with three decks stacked the slab starts at whichever of
	// them is lowest, and using the boundary-layer base here would offset every
	// altitude in the march by the difference.
	float altitude = r - (rLo - HV_SLAB_LO);
	// 0.42.0: outside the low deck's whole hull (day and night, full spreads
	// and overshoot) every check below returns zero; skip the cell work.
	if (altitude <= min(min(HV_SLAB_LO, HV_CLOUD_BASE), HV_NIGHT_BASE) - HV_BASE_SPREAD * 0.5
	    || altitude >= max(HV_CLOUD_TOP, HV_NIGHT_TOP) + HV_OVERSHOOT + HV_TOP_SPREAD * 0.5)
		return 0.0;

	// The airmass this patch of sky currently has: the afternoon one, the one
	// it becomes after a night of cooling, or somewhere between.
	float cBase   = lerp(HV_CLOUD_BASE,   HV_NIGHT_BASE,   night);
	float cTop    = lerp(HV_CLOUD_TOP,    HV_NIGHT_TOP,    night);
	float cSlope  = lerp(HV_LWC_SLOPE,    HV_NIGHT_LWC_SLOPE, night);
	float cEntr   = lerp(HV_ENTRAIN,      HV_NIGHT_ENTRAIN,   night);
	float cEntrS  = lerp(HV_ENTRAIN_SCALE, HV_NIGHT_ENTRAIN_SCALE, night);
	float cCap    = lerp(HV_LWC_CAP,      HV_NIGHT_LWC_CAP,   night);
	float cDropN  = lerp(HV_DROPLET_N,    HV_NIGHT_DROPLET_N, night);
	float cForm   = lerp(HV_CUMULIFORM,   HV_NIGHT_CUMULIFORM, night);

	// HOW CUMULIFORM THIS CELL IS, and until now nothing in this shader knew.
	//
	// Two numbers described it and BOTH WERE DISCARDED. `ctype` is the weather
	// map's convective fraction, read from the texture's green channel,
	// handed out of this function, threaded through HvDensity, and never once
	// read. `cForm` is CloudProfile.Cumuliform - the fraction of the cloud's
	// depth that sits ABOVE THE LID, derived from the sounding - assigned on
	// the line above and never read either. Defines.cs says what the cost of
	// that is, and it was right: "Without it every sky is an extruded slab."
	//
	// They are the same quantity at two scales. `cForm` is the airmass the
	// plugin is simulating, which is one sounding and therefore one number for
	// the whole planet. `ctype` is the planet-wide PATTERN - measured on the
	// shipped map it runs the full 0 to 1, p5 0.03 to p95 0.94 - which a
	// single sounding cannot supply. So the airmass sets the level and the map
	// supplies the anomaly about its own mean, which is what gen_weather_map
	// already does for coverage. Summing them keeps the global mean at the
	// airmass's own answer instead of double-counting it.
	float conv = saturate(cForm + (ctype - HV_TYPE_MEAN));

	// Advected position first, because the cell's life depends on where it is
	// and the cloud's TOP depends on its life.
	float3 adv = HvAdvect(rel, n, altitude);
	float phase = HvCellPhase(adv, n, altitude);
	float vigour = HvVigour(phase);
	if (vigour <= 0.0) return 0.0;
	// The top climbs through the growing stage and sinks as the cell dies, so a
	// sky full of cells is never flat.
	cTop = cBase + (cTop - cBase) * HvTopFraction(phase);

	// AND THE STRONG CELLS PUNCH OUT OF THE DECK.
	//
	// HvTopFraction tops out at exactly 1.0, so every mature cell ended at
	// the SAME altitude - and "mature" is a third of the life cycle, so a
	// third of the sky was one flat ceiling. A thermal does not stop where it
	// stops being buoyant; it carries on into the warm air above until its
	// kinetic energy is spent, which is CloudTop.OvershootM and goes as the
	// square of the updraft. Vigour stands in for the updraft here, so the
	// cells that are climbing hardest are the ones that bulge.
	// SCALED BY `conv`, because a sheet has nothing to punch with. The
	// overshoot is derived from the airmass's updraft, which is one number
	// planet-wide, so without this every stratiform region got the tropics'
	// turrets poking out of it.
	cTop += HV_OVERSHOOT * vigour * vigour * conv;

	// AND THE LID THIS CELL GREW UNDER IS NOT THE SAME HEIGHT AS ITS
	// NEIGHBOUR'S. Mixed ground heats unevenly and a boundary layer grows as
	// the square root of the heat it has taken, so the cap varies by about a
	// tenth of its depth across a field. For a capped deck - which is most
	// fair-weather skies - this is the term that actually breaks the ceiling;
	// the overshoot above only matters when something is climbing hard.
	// Sampled on a coarser footprint than the cell, because the ground that
	// sets it is a landscape and not a cloud.
	// NOT faded by `detail`, and that was measured rather than assumed.
	//
	// Fading the cell scatter toward the mean top as the footprint grows, and
	// putting its variance into the entrainment interface instead, is the
	// right idea and buys nothing here: at the three reference views it moved
	// the pixel residual by half a percent, at 150 km and 400 km by less, and
	// the shimmer test - how much the frame changes for a 1 m camera move -
	// could not tell the two builds apart to five decimals. It was taken out
	// again rather than left in unmeasurable. The reason it looked worth
	// having was that it was first measured against a build whose stride fed
	// the filter, which is the thing that turned out to be wrong.
	cTop += HV_TOP_SPREAD * (HvCellHash(adv, n, altitude, 4.0) - 0.5);

	// AND THE BASES ARE SCATTERED, NOT BLURRED.
	//
	// The surface dew point is not uniform across a field, and the
	// condensation level moves 125 m for every kelvin of it. So each cell
	// gets its OWN base - sharp, as a real cumulus base is - drawn from the
	// same hash that gave it its phase, rather than every cloud in the sky
	// resting on one plane.
	cBase += HV_BASE_SPREAD * (HvCellHash(adv, n, altitude, 1.0) - 0.5);

	float d = altitude - cBase;
	if (d <= 0.0 || altitude >= cTop) return 0.0;

	float adiabatic = cSlope * d;
	float mixed = 1.0 - cEntr * (1.0 - exp(-d / max(cEntrS, 1.0)));
	float lwc = min(adiabatic * max(mixed, 0.0), cCap);   // kg/m^3
	// How much of its potential water the cell is actually holding.
	lwc *= vigour;
	if (lwc <= 0.0) return 0.0;

	// A CLOUD TOP IS A LAYER, NOT A SURFACE. Cutting the density to zero at a
	// plane is what made the tops razor-edged. Across the entrainment
	// interface the cloud's own eddies mix dry air down and cloudy air up,
	// and the cloud fraction falls from one to zero over it - 20 to 80 m
	// through stratocumulus, measured from aircraft, and a tenth of the deck
	// depth here.
	// A DEGENERATE SMOOTHSTEP IS UNDEFINED, and this one nearly cost a
	// correct change: with HV_EIL at zero the two edges coincide, the
	// division inside smoothstep is 0/0, and the whole low deck came back
	// empty. The "before" picture in the comparison that found this was not
	// the old shader, it was this shader with its low cloud deleted - so the
	// new one looked like it had invented a horizon full of cloud when in
	// fact the old one had lost all of it.
	float eil = max(HV_EIL, 1.0);
	lwc *= 1.0 - smoothstep(cTop - eil, cTop, altitude);
	if (lwc <= 0.0) return 0.0;

	float h = saturate(d / max(cTop - cBase, 1.0));
	dbg.y = max(dbg.y, lwc);
	dbg.w = max(dbg.w, h);

	// Columnar coordinate for the cloud's FOOTPRINT, isotropic for its detail.
	// THE EXTRUSION IS NOW THE CUMULIFORM FRACTION, not a constant 0.15.
	//
	// Removing the radial part of the position makes the footprint identical
	// at every height, which is an extruded sheet; leaving it in makes the
	// noise isotropic, which is a dome. That is exactly the difference between
	// stratiform and cumuliform cloud, and it was pinned at 0.15 for the whole
	// sky - so a tropical cumulus field and a mid-latitude stratus deck were
	// the same shape, cut to different heights.
	//
	// With `conv` the storm track flattens to a sheet and the tropics dome,
	// and the planet-wide mean lands on the airmass's own Cumuliform rather
	// than on a tuned constant.
	// 0.42.0: AT ZERO DETAIL THE TWO 3D FETCHES BELOW ARE THROWN AWAY - base
	// becomes 0.5, the erosion amount 0, the shape the mean - so take that
	// answer without fetching. The same numbers, exactly.
	if (detail <= 0.0)
	{
		if (HvRemap(0.5, 1.0 - cov, 1.0) <= 0.0) return 0.0;
		frac = cov;
		return HvSigma(lwc * HV_SHAPE_MEAN, altitude, cDropN);
	}
	float3 qcol = (adv - n * (altitude * (1.0 - conv))) * (1.0 / HV_TILE_METRES);
	float3 q = adv * (1.0 / HV_TILE_METRES);
	float base = HvVolume(qcol).r;
	dbg.z = max(dbg.z, base);
	// LEVEL OF DETAIL. The shape atlas has one mip on purpose - mips of a slice
	// atlas average across tile borders - so it cannot be filtered down. When a
	// march step is long compared to the noise tile (seen from orbit a step is
	// kilometres), neighbouring pixels land in unrelated parts of the volume and
	// the detail aliases into salt-and-pepper static rather than cloud.
	// Past that point the 3D detail is not resolvable anyway, so fade it toward
	// the equalised mean and let the low-frequency weather map carry the shape.
	base = lerp(0.5, base, detail);
	// The baked channels are histogram-equalised, so this threshold selects
	// exactly `cov` of the volume - coverage maps linearly to sky covered.
	float shape = HvRemap(base, 1.0 - cov, 1.0);
	if (shape <= 0.0) return 0.0;

	// EROSION, APPLIED TO THE SHAPE AND SCALED BY HEIGHT.
	//
	// This used to run last, subtracting a flat ero*0.35 from the FINAL
	// density - which by then had already been multiplied down by the coverage
	// remap and the height gradient and was typically 0.02..0.17. The subtraction
	// was larger than the cloud, so it deleted it outright: a CPU trace of this
	// exact code found 0 of 28 samples surviving on a ray straight up.
	//
	// Eroding the shape BEFORE the vertical profile is also the right order:
	// erosion is meant to eat a cloud's edges into wisps, and it should bite
	// hardest near the top where the cloud is thinning, not at the solid base.
	float ero = HvVolume(q * HV_EROSION_FREQ).g;
	float eroAmt = HV_EROSION_AMT * h * detail;
	shape = HvRemap(shape, ero * eroAmt, 1.0);

	// DISTANCE LOD ON THE SHAPE ITSELF, not just on the erosion.
	//
	// Fading only the fine detail left the base shape being point-sampled at
	// any distance, so near the horizon - where one pixel spans many cloud
	// cells - the deck rendered as speckle that crawls when the camera moves.
	// Physically, once a pixel is wider than the clouds in it you no longer
	// see individual clouds; you see the coverage. So the shape converges to
	// the coverage fraction as the footprint grows, which is what makes a
	// distant deck read as a smooth sheet instead of noise.
	// UNRESOLVED CLOUD IS A MIXTURE, NOT A DILUTION.
	//
	// When a pixel is wider than the clouds in it, the honest answer is that
	// some FRACTION of it is cloud and the rest is clear sky. The previous
	// version averaged the shape field instead - converging the DENSITY to its
	// mean - and that is a different thing entirely: it fills the whole pixel
	// with half-strength cloud. Seen from 70 km the planet came back almost
	// solid white, because every point in the deck had non-zero density and a
	// 700 m path at this optical depth is opaque at any strength.
	//
	// So the march is told two things: how dense the cloud is where there IS
	// cloud, and how much of the footprint that cloud occupies. This is the
	// independent-column approximation, the same thing radiative transfer does
	// with partial cloud cover.
	//
	//   resolved   (detail -> 1): shape as sampled, fraction 1
	//   unresolved (detail -> 0): shape at its in-cloud mean, fraction = cov
	//
	// The in-cloud mean is 0.5, not 0.5*cov: measured from the shipped atlas,
	// mean(shape) = 0.5*cov over the whole field, and the field is zero outside
	// cloud, so the mean WITHIN cloud is 0.5.
	// BOTH OF THESE TAKE THE PIXEL WIDTH, AND NOTHING TAKES THE STRIDE.
	//
	// Folding the march stride into `detail` was tried at length, on the
	// reasoning that a stride longer than the noise cannot resolve it either.
	// It is the wrong model, and the measurement is unambiguous: on the
	// 2600 m grazing view it deleted 82 percent of the distant cumulus while
	// the pixel-residual metric IMPROVED, because cloud that is gone has no
	// stipple. Splitting the two terms, so only `shape` took the stride, did
	// not rescue it either - 21 percent left instead of 18.
	//
	// The reason is that this fade means one specific thing: THIS FOOTPRINT
	// CANNOT RESOLVE INDIVIDUAL CLOUDS, SO SHOW THE AREA MEAN. That is a
	// statement about the pixel's WIDTH. A long stride does not make a
	// pixel's clouds unresolvable - they are right there, 26 m per pixel at
	// 20 km - it only integrates them coarsely along the ray, and the honest
	// answers to that are a shorter stride, the dither, or nothing. Turning
	// scattered cumulus into a uniform veil is not one of them.
	frac = lerp(cov, 1.0, detail);
	shape = lerp(HV_SHAPE_MEAN, shape, detail);

	// What comes back is EXTINCTION PER METRE, not an abstract density.
	//   sigma = 3 * LWC / (2 * rho_water * r_eff)
	// the same relation that turns liquid water path into cloud optical depth.
	//
	// The droplet radius is DERIVED here rather than handed in. Air carries a
	// population of condensation nuclei, not a droplet size: the size follows
	// from how much water has condensed onto them, so
	//     LWC = N * (4/3) pi rho_w r_v^3
	// inverted gives the radius, and r_e is a little larger than r_v. Above the
	// freezing level the condensate is ice, which is far coarser and therefore
	// much less opaque per unit mass - that is why an anvil is thin and fibrous
	// while the cloud base below it is a wall.
	return HvSigma(lwc * shape, altitude, cDropN);
}

// A DECK WITH NO CONNECTION TO THE GROUND.
//
// Altocumulus, altostratus and cirrus are not thin versions of a cumulus.
// They are filled from a base ALOFT and driven by radiative cooling at their
// own tops, so their condensate PEAKS AT THE TOP - the opposite of a
// boundary-layer deck, and the reason they read as a lid lit from above rather
// than a mass lit from the side. Nine of Carey's twelve measured altocumulus
// profiles put the peak in the upper half of the layer.
//
// The coverage comes from the same weather map through a different threshold.
// The map's stored value measures how much lifting a place is getting, and the
// three cloud families need progressively more of it: a subsiding subtropical
// high gets stratocumulus and nothing else, a frontal zone gets all three
// stacked. The thresholds are the ones that reproduce ISCCP's observed area
// fractions, so no new texture channel is needed.
float HvUpperDeck(float3 rel, float altitude, float cov, float detail,
                  float baseM, float topM, float peak, float radius,
                  float rho, float skyFrac, out float frac)
{
	frac = 0.0;
	if (topM <= baseM) return 0.0;
	if (altitude <= baseM || altitude >= topM) return 0.0;

	// This family's SHARE of the stored cloud amount - a multiplier, not a
	// threshold. A threshold was tried and is wrong for this map: the coverage
	// field is deliberately bimodal, so nearly half of it is pinned at 1.0 and
	// no cut below that can select a fifth of the sky. Every upper deck painted
	// over half the planet and the frame came back a uniform grey wash.
	float gate = saturate(cov * skyFrac);
	if (gate <= 0.0) return 0.0;

	// CONDENSATE THAT GOES TO ZERO AT BOTH EDGES, because a cloud layer has
	// neither a floor nor a lid.
	//
	// This was `peak * h`: rising linearly from the base to its MAXIMUM at
	// the top, where the function above cuts it to zero at a plane. The
	// densest part of the deck sat exactly on a discontinuity. The low deck
	// has carried an entrainment interface for precisely this reason - "a
	// cloud top is a layer, not a surface... cutting the density to zero at a
	// plane is what made the tops razor-edged" - and the upper decks never
	// got it.
	//
	// It shows when a camera is near a thin deck's altitude: this airmass
	// puts a 150 m mid deck at 6650 m, and from 6000 m the near-horizontal
	// rays graze that razor plane for tens of kilometres. The deck came back
	// as a comb of hard vertical slivers, which was mistaken for a fault in
	// the storm that had just been added underneath it.
	//
	// A parabola in height is the standard idealisation of a stratiform
	// layer's water profile - zero at the base where saturation begins, zero
	// at the top where it ends - and it is continuous at both. The factor of
	// three is not a tuning knob: the integral of 3h(1-h) over 0..1 is one
	// half, exactly the integral of the linear ramp it replaces, so the
	// deck's water path and therefore its optical depth are UNCHANGED and
	// this cannot brighten or darken the sky. It peaks at 0.75 of
	// PeakCondensate, in the middle of the layer rather than against the lid.
	float h = saturate((altitude - baseM) / max(topM - baseM, 1.0));
	float q = peak * 3.0 * h * (1.0 - h);
	if (q <= 0.0) return 0.0;

	// Shape from the same volume, sampled at the deck's own altitude so the
	// three decks are not copies of one another. No columnar squash: these are
	// sheets, not towers, and squashing them vertically would make them towers.
	//
	// ADVECTED, and it was not. This function sampled `rel` directly, so the
	// mid-level and high decks were NAILED TO THE PLANET. Measured in the
	// harness: rendered 1,800 seconds apart with 19.8 km of wind travel, the
	// two frames were identical to the bit - mean difference 0.0000 of 255,
	// maximum 0.0, not one pixel changed. Meanwhile cirrus is the fastest cloud
	// there is. A whole deck family that did not move, for as long as the
	// upper decks have existed.
	float3 qv = HvAdvect(rel, normalize(rel), altitude) * (1.0 / HV_TILE_METRES);
	float shp = HvVolume(qv).r;
	shp = lerp(0.5, shp, detail);
	shp = HvRemap(shp, 1.0 - gate, 1.0);
	if (shp <= 0.0) return 0.0;

	frac = lerp(gate, 1.0, detail);
	shp = lerp(HV_SHAPE_MEAN, shp, detail);

	float qHere = q * shp;
	if (qHere <= 0.0 || radius <= 0.0) return 0.0;
	return (3.0 * qHere) / (2.0 * rho * radius);
}

// THE WHOLE STACK. Three decks, summed.
//
// About forty per cent of the Earth's cloud area is above the boundary layer -
// altocumulus and altostratus near 19% of the sky, cirrus and cirrostratus and
// deep convection near 22% - and until this existed none of it was drawn.
// Cirrus alone is 13% of the sky at an optical depth of 0.39, which is a veil
// that shows as structure against blue, not a white cloud.
//
// The fractions combine by RANDOM OVERLAP, 1 - prod(1 - f), rather than adding:
// a cirrus sheet over a cumulus field covers more of the footprint than either
// but less than their sum, because they overlap.
// ===========================  THE STORM  ===========================
//
// Everything below is geometry around numbers src/Storm.cs produced. Nothing
// here decides how tall a thunderstorm is, how far its anvil reaches or how
// fast its gust front runs; it draws what the simulation already computed and
// that no part of this renderer had ever been told. A planet whose physics
// knew the height of a cumulonimbus could only draw a 520 m deck.
//
// WHERE THE STORMS STAND. One per cell of a lattice whose spacing is
// HV_STORM_SPACING - which is Storms.InflowLimitedRadius, the reach a cell
// gathers its inflow over its own lifetime at its own gust-front speed. Two
// storms closer than that are competing for the same air, so that reach IS
// the spacing, and nobody had to choose a number.
//
// The lattice is laid out in longitude and latitude of the ADVECTED direction
// rather than in a tangent plane, because a tangent frame built from the local
// radial turns with it: over a 20 km span on a 60 km planet it rotates about
// twenty degrees, which shears a storm as the ray crosses it. Longitude and
// latitude are global and cost two trig calls.
float2 HvHash22(float2 c)
{
	float a = dot(c, float2(127.1, 311.7));
	float b = dot(c, float2(269.5, 183.3));
	return frac(sin(float2(a, b)) * 43758.5453);
}

// Density of the storm at a point, or zero. `conv` is how convective this
// region is - the same number the decks use - and it decides which lattice
// cells fire at all: a storm lattice that fires everywhere is a planet of
// thunderstorms.
// Flash colour. A return stroke heats its channel to about 30,000 K, which is
// five times the sun's surface, so the light is blue-white rather than yellow
// - that is why lightning photographs cold against a warm sky.
static const float3 HvFlashColour = float3(0.74, 0.84, 1.0);
// How bright the flash makes the cloud, against the sunlit scattering the
// march already computes. SAID PLAINLY: this is a gain, not a derived
// radiance. Turning a channel's radiance into the illumination it puts into a
// cloud is a radiative-transfer problem this renderer does not solve, and
// inventing a number with a physical-looking derivation would be worse than
// admitting one. 1.0 means "about as bright as full sun on the same cloud",
// which is roughly what a flash looks like from outside at night.
#ifndef HV_FLASH_LUM
#define HV_FLASH_LUM     1.0
#endif

float HvStormDensity(float3 rel, float3 n, float altitude, float rLo,
                     float conv, out float fracOut, out float flashOut)
{
	fracOut = 1.0;
	flashOut = 0.0;
	if (HV_STORM < 0.5) return 0.0;
	if (altitude <= 0.0 || altitude >= HV_STORM_TOP) return 0.0;

	float3 adv = HvAdvect(rel, n, altitude);
	float3 na = normalize(adv);
	float lat = asin(clamp(na.y, -1.0, 1.0));
	float lon = atan2(na.z, na.x);
	float2 p = float2(lon * cos(lat), lat) * (rLo / max(HV_STORM_SPACING, 1.0));

	// NEAREST CELL THAT ACTUALLY HAS A STORM, which is not the same as the
	// nearest cell. Taking the nearest centre and then asking whether it
	// carries a storm deletes every point that sits inside a NEIGHBOUR's
	// anvil while being nearest to an empty cell - and an anvil is 16 km
	// across on a 20 km lattice, so that is most of it. The occupancy test
	// belongs inside the search.
	//
	// Three by three because a jittered centre can be in any neighbour.
	float2 cell = floor(p);
	float best = 1e9;
	float2 bestId = cell;
	bool found = false;
	[unroll] for (int j = -1; j <= 1; j++)
	{
		[unroll] for (int i = -1; i <= 1; i++)
		{
			float2 c = cell + float2(i, j);
			// `conv` runs near 0 in the storm track and to about 0.5 in the
			// deep tropics, so this is the fraction of the lattice that
			// fires; the rest of the sky keeps its ordinary decks.
			if (HvHash22(c + 17.0).x > conv) continue;
			float2 h = HvHash22(c);
			float d = length(p - (c + 0.25 + 0.5 * h));
			if (d < best) { best = d; bestId = c; found = true; }
		}
	}
	if (!found) return 0.0;

	float2 hid = HvHash22(bestId + 17.0);
	float phase = frac(hid.y + frame_.frameTime / max(HV_STORM_LIFE, 1.0));
	float vig = HvVigour(phase);
	if (vig <= 0.0) return 0.0;

	float d = best * HV_STORM_SPACING;          // metres from the core

	// TURBULENT, NOT ANALYTIC. Rendered as plain cylinders and discs the
	// storm came back as geometry: flat lids, straight cut edges, a tower
	// with the silhouette of a pipe. A cumulonimbus is the most violently
	// turbulent thing in the sky and it has to be built from the same noise
	// the decks are, or it reads as a prop.
	//
	// Two fields, because a tower and an anvil are not turbulent in the same
	// way. The tower is isotropic - the boiling cauliflower of a hard
	// updraft. The anvil is SHEARED: it is ice being blown downwind off the
	// top, so its noise is stretched along the flow and that is what makes it
	// fibrous rather than lumpy.
	float3 qs = adv * (1.0 / HV_TILE_METRES);
	float lump = HvVolume(qs * 2.5).r;
	float fib  = HvVolume(float3(qs.x * 0.35, qs.y * 3.0, qs.z * 3.0)).g;

	float base = HV_STORM_BASE;
	float neutral = max(HV_STORM_NEUTRAL, base + 1.0);
	float lwc = 0.0;

	// THE TOWER, base to the level of neutral buoyancy, widening upward
	// because a plume entrains as it climbs. Its water is the SAME adiabatic
	// profile the boundary-layer deck uses - it is the same parcel ascent,
	// only deeper - capped where rainout takes over.
	if (altitude >= base && altitude <= neutral)
	{
		float hh = saturate((altitude - base) / (neutral - base));
		// Widening upward because a plume entrains as it climbs, but the
		// core radius IS the updraft's radius - the visible tower is not
		// four times it. Doubling it put 12 km of tower on a 20 km lattice
		// and the sky closed up.
		float rT = HV_STORM_CORE_R * (0.6 + 0.7 * hh) * vig
		         * (0.72 + 0.56 * lump);
		if (d < rT)
		{
			float edge = 1.0 - smoothstep(rT * 0.55, rT, d);
			lwc = min(HV_LWC_SLOPE * (altitude - base), HV_LWC_CAP)
			    * vig * edge * (0.55 + 0.75 * lump);
		}
	}

	// THE ANVIL. The outflow spreads at the neutral level into a layer
	// HV_STORM_ANVIL_THICK deep and HV_STORM_ANVIL_R across, and it grows:
	// a cell that has just gone up has no anvil yet. It is ice, so its
	// condensate is the simulation's own high-deck value - the ISCCP high
	// share this model carries already counts deep convection with cirrus -
	// and HvSigma turns ice into far less extinction per unit mass, which is
	// why an anvil is a veil and the tower under it is a wall.
	float anvilLo = neutral - HV_STORM_ANVIL_THICK;
	if (altitude >= anvilLo && altitude <= neutral)
	{
		float spread = saturate(phase / 0.45);
		float rA = HV_STORM_ANVIL_R * spread * vig * (0.8 + 0.4 * fib);
		if (d < rA)
		{
			// Thinning outward, and feathered at the rim rather than cut:
			// an anvil's edge is where the ice finally sublimes, not a
			// boundary.
			float rim = 1.0 - smoothstep(rA * 0.35, rA, d);
			float ah = saturate((altitude - anvilLo)
			                    / max(HV_STORM_ANVIL_THICK, 1.0));
			float lid = smoothstep(0.0, 0.25, ah) * (1.0 - smoothstep(0.7, 1.0, ah));
			lwc = max(lwc, HV_HIGH_IWC * rim * lid * vig
			              * (0.35 + 1.3 * fib));
		}
	}

	// THE OVERSHOOTING TOP: the dome that punches above the neutral level on
	// the kinetic energy the updraft had left. HV_STORM_OVERSHOOT is that
	// height, from the simulation; it only exists while the cell is climbing.
	if (HV_STORM_OVERSHOOT > 0.0 && altitude > neutral)
	{
		float oh = saturate((altitude - neutral) / HV_STORM_OVERSHOOT);
		float rO = HV_STORM_CORE_R * 1.2 * sqrt(max(1.0 - oh * oh, 0.0)) * vig
		         * (0.75 + 0.5 * lump);
		if (d < rO)
			lwc = max(lwc, HV_LWC_CAP * 0.5 * vig * (1.0 - oh)
			              * (0.6 + 0.7 * lump));
	}

	// THE SHELF CLOUD, which is the gust front made visible. The cold pool
	// spreads at HV_STORM_GUST and lifts the warm air it undercuts to its own
	// condensation level, so the cloud is a ring riding the pool's head at
	// the pool's depth - and the ring's radius is just speed times age.
	if (HV_STORM_GUST > 0.0 && HV_STORM_COLD_DEPTH > 0.0
	    && altitude < HV_STORM_COLD_DEPTH * 1.35)
	{
		float age = phase * HV_STORM_LIFE;
		float rG = HV_STORM_GUST * age;
		float band = HV_STORM_CORE_R * 1.1;
		if (abs(d - rG) < band)
		{
			float across = 1.0 - smoothstep(0.0, band, abs(d - rG));
			// A wedge: deepest at the leading edge, thinning backwards.
			float lift = 1.0 - smoothstep(HV_STORM_COLD_DEPTH * 0.55,
			                              HV_STORM_COLD_DEPTH * 1.35, altitude);
			lwc = max(lwc, HV_LWC_CAP * 0.55 * across * lift
			              * (0.6 + 0.7 * lump));
		}
	}

	if (lwc <= 0.0) return 0.0;

	// LIGHTNING, from Electrification.cs: how often this storm flashes, and
	// where the flash starts.
	//
	// The rate is Price and Rind's, scaled from their 1296 km^2 reference box
	// to the ground ONE storm owns on this lattice. The initiation height is
	// not the middle of the cloud: it is the top of the charging zone, where
	// the runaway breakdown threshold is lowest because the air is thinnest,
	// and that is why a flash lights the upper cloud first.
	if (HV_FLASH >= 0.5 && HV_FLASH_RATE > 0.0)
	{
		float period = 60.0 / HV_FLASH_RATE;         // seconds between flashes
		// Each storm keeps its own clock, or the whole sky would flash
		// together.
		float ph = frac(frame_.frameTime / period + hid.x * 7.31 + hid.y * 3.77);
		float dur = saturate(HV_FLASH_SECONDS / period);
		if (ph < dur)
		{
			// A FLASH IS NOT A BLINK. It is three or four return strokes over
			// a couple of tenths of a second, which is why lightning
			// flickers, and the flicker is most of what makes it read as
			// lightning rather than as a lamp being switched on.
			float u = ph / max(dur, 1e-5);
			float strokes = 0.55 + 0.45 * sin(u * 34.0);
			float env = (1.0 - u) * strokes;
			// Distance from the initiation point, which is on the storm's
			// axis at the top of the charging zone. The falloff length is the
			// charging zone's own depth - the light spreads by diffusion
			// through cloud, which this does not solve, so the zone's scale
			// stands in for it.
			float dz = altitude - HV_FLASH_M;
			float dist = sqrt(d * d + dz * dz);
			float scale = max(HV_FLASH_ZONE, 1.0);
			float q = dist / scale;
			flashOut = env * HV_FLASH_LUM / (1.0 + q * q);
		}
	}

	return HvSigma(lwc, altitude, HV_DROPLET_N);
}

// 0.42.0: CAN ANY DECK HAVE CLOUD AT THIS ALTITUDE? A conservative hull of
// every deck's own limits (the low deck's day and night bases and tops with
// their full spreads and overshoot, the two upper decks, the storm). Outside
// it every deck function returns exactly zero, so returning zero here first
// gives the same picture and skips the weather fetches and cell hashing.
// Measured on the software GPU: the light march spends most of its samples
// above every deck (headless/gpubench.sh).
float HvTopOfAll()
{
	float top = max(HV_CLOUD_TOP, HV_NIGHT_TOP) + HV_OVERSHOOT + HV_TOP_SPREAD * 0.5;
	if (HV_MID_TOP > HV_MID_BASE) top = max(top, HV_MID_TOP);
	if (HV_HIGH_TOP > HV_HIGH_BASE) top = max(top, HV_HIGH_TOP);
	if (HV_STORM >= 0.5) top = max(top, HV_STORM_TOP);
	return top;
}

bool HvAnyDeckAt(float altitude)
{
	float lowLo = min(min(HV_SLAB_LO, HV_CLOUD_BASE), HV_NIGHT_BASE) - HV_BASE_SPREAD * 0.5;
	float lowHi = max(HV_CLOUD_TOP, HV_NIGHT_TOP) + HV_OVERSHOOT + HV_TOP_SPREAD * 0.5;
	if (altitude > lowLo && altitude < lowHi) return true;
	if (HV_MID_TOP > HV_MID_BASE && altitude > HV_MID_BASE && altitude < HV_MID_TOP) return true;
	if (HV_HIGH_TOP > HV_HIGH_BASE && altitude > HV_HIGH_BASE && altitude < HV_HIGH_TOP) return true;
	if (HV_STORM >= 0.5 && altitude > 0.0 && altitude < HV_STORM_TOP) return true;
	return false;
}

float HvDensity(float3 rel, float rLo, float rHi, float coverScale, float detail, float wmip, out float ctype, out float frac, out float flash, inout float4 dbg)
{
	flash = 0.0;
	float r = length(rel);
	float3 n = rel / max(r, 1e-5);
	float altitude = r - (rLo - HV_SLAB_LO);
	if (!HvAnyDeckAt(altitude)) { ctype = 0.0; frac = 1.0; return 0.0; }

	float fLow;
	float2 w;
	float sigma = HvLowDeck(rel, rLo, rHi, coverScale, detail, wmip, ctype, fLow, dbg, w);
	float clear = 1.0 - saturate(fLow);

	float cov = saturate(w.x * coverScale);

	float fMid, fHigh;
	sigma += HvUpperDeck(rel, altitude, cov, detail,
	                     HV_MID_BASE, HV_MID_TOP, HV_MID_LWC, HV_MID_RADIUS,
	                     HV_RHO_WATER, HV_MID_COVER, fMid);
	clear *= 1.0 - saturate(fMid);

	sigma += HvUpperDeck(rel, altitude, cov, detail,
	                     HV_HIGH_BASE, HV_HIGH_TOP, HV_HIGH_IWC, HV_HIGH_RADIUS,
	                     HV_RHO_ICE, HV_HIGH_COVER, fHigh);
	clear *= 1.0 - saturate(fHigh);

	// THE STORM, on top of the decks rather than instead of them: a
	// thunderstorm stands IN a sky, with the boundary-layer cumulus that fed
	// it still around its base and the cirrus still above its anvil.
	//
	// `conv` is rebuilt here from the same two numbers HvLowDeck uses, which
	// is four instructions and keeps the storm's siting consistent with the
	// deck's shape. ctype is already out of HvLowDeck above.
	if (HV_STORM >= 0.5)
	{
		float sunUp = dot(-frame_.Light.directionalLightVec, n);
		float night = 1.0 - smoothstep(HV_NIGHT_LO, HV_NIGHT_HI, sunUp);
		float conv = saturate(lerp(HV_CUMULIFORM, HV_NIGHT_CUMULIFORM, night)
		                      + (ctype - HV_TYPE_MEAN));
		float fStorm, lit;
		float sStorm = HvStormDensity(rel, n, altitude, rLo, conv, fStorm, lit);
		if (sStorm > 0.0)
		{
			sigma += sStorm;
			clear *= 1.0 - saturate(fStorm);
			flash = lit;
		}
	}

	frac = 1.0 - clear;
	if (frac <= 0.0) frac = 1.0;        // nothing here; the march skips it anyway
	return sigma;
}

// EMPTY-SPACE SKIPPING, BY ALTITUDE BAND.
//
// The march used to span one kilometre and now spans eleven, because the stack
// reaches from a cumulus base to the tropopause. Almost all of that is clear
// air between decks, and stepping through it at a stride fine enough to resolve
// a 200 m altocumulus would need hundreds of samples to cross the gaps.
//
// But the decks are known at compile time: three altitude bands, fixed. So a
// ray that is between them can be advanced straight to the next one. What makes
// this exact rather than a heuristic is that the altitude changes along the ray
// at a known rate - dot(rd, up) - so the altitude gap converts to a path length.
//
// A near-horizontal ray is the interesting case and it is handled by the same
// arithmetic: its altitude barely changes, so the path length to the next band
// is enormous, which is correct - it will leave the slab sideways without ever
// entering another deck.
bool HvInsideDeckBands(float altitude);

bool HvInsideDeck(float altitude)
{
	// THE BAND HAS TO COVER WHAT THE DECK CAN NOW REACH. Cells overshoot
	// their deck, the lid they grew under varies, their bases are scattered
	// and the top fades over an interface - so the altitudes HvLowDeck can
	// return density at run WIDER than the deck's own base and top. Testing
	// against the bare HV_CLOUD_TOP told the march that the overshoot region
	// was empty, and the march strode over it: cloud tops came back striped
	// and smeared into a bank at the horizon, because the one place the
	// skipping is most aggressive is the long slant path.
	//
	// Half of each SPREAD, because a spread is centred: a cell's top moves up
	// or down by at most half of it.
	return HvInsideDeckBands(altitude)
	    || (HV_STORM >= 0.5 && altitude > 0.0 && altitude < HV_STORM_TOP);
}

// The deck bands alone, with no storm. Named separately because the stride cap
// has to tell "inside a thin deck" from "inside the storm's column".
bool HvInsideDeckBands(float altitude)
{
	float lowLo = HV_SLAB_LO - HV_BASE_SPREAD * 0.5;
	float lowHi = HV_CLOUD_TOP + HV_OVERSHOOT + HV_TOP_SPREAD * 0.5;
	if (altitude > lowLo && altitude < lowHi) return true;
	if (altitude > HV_NIGHT_BASE - HV_BASE_SPREAD * 0.5
	    && altitude < HV_NIGHT_TOP + HV_OVERSHOOT + HV_TOP_SPREAD * 0.5)
		return true;
	if (HV_MID_TOP > HV_MID_BASE
	    && altitude > HV_MID_BASE && altitude < HV_MID_TOP) return true;
	if (HV_HIGH_TOP > HV_HIGH_BASE
	    && altitude > HV_HIGH_BASE && altitude < HV_HIGH_TOP) return true;
	return false;
}

// THE THINNEST THING AT THIS ALTITUDE, which is not the thinnest thing on the
// planet.
//
// The stride cap is a third of the thinnest feature so the march cannot step
// over one. HV_THINNEST_DECK is the thinnest of the DECKS - 150 m for this
// airmass - and applying it through the storm's column asks the march to walk
// thirteen kilometres at fifty metres a step. It runs out of its budget part
// way up and stops, each pixel at a different height, and a cumulonimbus
// comes back as vertical combing. That is exactly what the first storm render
// showed.
//
// Inside the storm but outside every deck there is nothing thin: the tower is
// 13 km tall, and the thinnest storm feature is the anvil. So the cap there is
// the anvil's depth, and the march crosses the column in tens of samples
// rather than hundreds.
float HvThinnestAt(float altitude)
{
	if (HV_STORM >= 0.5 && !HvInsideDeckBands(altitude))
		return max(HV_STORM_ANVIL_THICK, HV_THINNEST_DECK);
	return HV_THINNEST_DECK;
}

// Altitude distance to the nearest deck the ray is heading toward, or a huge
// number when it is heading toward none of them.
float HvAltitudeToNextDeck(float altitude, float dAlt)
{
	float best = 1e9;
	// Six edges: the low deck (day and night bases differ), the mid deck and
	// the high deck. Entering means crossing a BASE going up or a TOP going
	// down.
	float bases[4] = { HV_SLAB_LO, HV_NIGHT_BASE, HV_MID_BASE, HV_HIGH_BASE };
	float tops[4]  = { HV_CLOUD_TOP, HV_NIGHT_TOP, HV_MID_TOP, HV_HIGH_TOP };
	[unroll]
	for (int i = 0; i < 4; i++)
	{
		if (tops[i] <= bases[i]) continue;
		if (dAlt > 0.0 && altitude < bases[i]) best = min(best, bases[i] - altitude);
		if (dAlt < 0.0 && altitude > tops[i]) best = min(best, altitude - tops[i]);
	}
	return best;
}

// Segment of a ray inside a spherical shell. Reproduced from
// AtmosphereCommon.hlsli's GetRaySphereIntersection, which we cannot include
// because its cbuffer collides with ours at b1.
bool HvShell(float3 ro, float3 rd, float3 c, float rLo, float rHi,
             out float t0, out float t1)
{
	t0 = 0.0; t1 = 0.0;
	float3 oc = ro - c;
	float b = dot(oc, rd);
	float cc = dot(oc, oc);

	float dHi = b * b - (cc - rHi * rHi);
	if (dHi < 0.0) return false;
	float sHi = sqrt(dHi);
	float hiA = -b - sHi;
	float hiB = -b + sHi;
	if (hiB <= 0.0) return false;

	float dLo = b * b - (cc - rLo * rLo);
	if (dLo < 0.0) { t0 = max(hiA, 0.0); t1 = hiB; return t1 > t0; }

	float sLo = sqrt(dLo);
	float loA = -b - sLo;
	float loB = -b + sLo;

	if (cc < rLo * rLo) { t0 = loB; t1 = hiB; return t1 > t0; }      // below the deck
	if (cc <= rHi * rHi) {                                           // inside the deck
		t0 = 0.0;
		t1 = (loA > 0.0) ? loA : hiB;
		return t1 > t0;
	}
	t0 = max(hiA, 0.0);                                              // above the deck
	t1 = (loA > t0) ? loA : hiB;
	return t1 > t0;
}

float HvHG(float cosT, float g)
{
	float gg = g * g;
	return (1.0 - gg) / (4.0 * HV_PI * pow(max(1.0 + gg - 2.0 * g * cosT, 1e-4), 1.5));
}

void __pixel_shader(PsInput input, out float4 output : SV_Target0)
{
#if HV_DEBUG == 3
	// Emitted BEFORE anything of ours runs. Anything unpainted in the top half
	// is a pixel the shell never reached - an engine, layer or depth problem,
	// not our shader. The bottom half is left to render clouds normally, so one
	// look answers both "does the shell cover the sky" and "do clouds appear".
	if (input.positionScreen.y < frame_.Screen.resolution.y * 0.5)
	{
		float2 c = floor(input.positionScreen.xy / 32.0);
		float k = frac((c.x + c.y) * 0.5) * 2.0;          // 0 or 1 checker
		output = float4(lerp(0.15, 0.95, k), 0.15, lerp(0.95, 0.15, k), 1.0);
		return;
	}
#endif

	float3 centre = float3(World._41, World._42, World._43);
	float3 rd = normalize(input.positionWorld.xyz);
	float3 ro = float3(0.0, 0.0, 0.0);          // the camera IS the origin here

	// The shell's own radius, recoverable because CloudSphere.mwm is a unit
	// sphere so World is pure scale-and-translate. Keen's shader does the same.
	float layerScale = length(float3(World._13, World._23, World._33));

	// The slab is a fixed FRACTION of the shell's own radius, and the plugin
	// picks the shell radius per planet so those fractions land where that
	// planet's terrain needs them.
	//
	// It used to be fixed metres above sea level (800..2600), straight out of
	// the WMO low-etage table. That is an Earth number and these are not Earth:
	// this Earthlike has 7,200 m hills, so an 1800 m deck sat buried in the
	// mountains and rendered as fog draped over rock. On a moon in the same
	// system - sea level 9,500 m, max hill 9,785 m, a 285 m hill span - the
	// same deck floated kilometres above anything solid.
	//
	// One shader serves every planet, and the engine transforms Color, so the
	// shell radius is the only per-planet number that reaches here intact.
	// Fractions of it are therefore the only honest way to scale the deck.
	// The slab is the cloud, in metres, on whatever planet this is.
	// The shell was placed above the TOP OF THE WHOLE STACK, so that is what
	// comes back out. Defines.FitShell and this line are exact inverses and
	// both use HV_SLAB_HI; using the boundary-layer top here while the shell
	// was fitted to the cirrus top would bury every deck ten kilometres
	// underground.
	float seaR = layerScale - HV_SLAB_HI * (1.0 + HV_SHELL_MARGIN);
	float rLo = seaR + HV_SLAB_LO;
	float rHi = seaR + HV_SLAB_HI;
	float coverScale = HV_COVER_SCALE;

	float t0, t1;
	bool hit = HvShell(ro, rd, centre, rLo, rHi, t0, t1);
#if HV_DEBUG == 1
	// MAGENTA = the shell rasterised this pixel but the slab test rejected the
	// ray. Anything still showing the plain scene means the shell never covered
	// that pixel at all - a rasterisation or clipping problem, not a shader one.
	if (!hit) { output = float4(1.0, 0.0, 1.0, 1.0); return; }
#else
	if (!hit) discard;
#endif

	// Step count scales with how far the ray actually travels through the deck.
	// Measured: a ray from the ground crosses ~7.4 km at worst, but one from
	// deck altitude looking along it crosses up to ~45 km. Fixed stepping would
	// either waste samples on the first case or smear the second.
#if HV_DEBUG == 1
	// DIAGNOSTIC MODE. Draws one sample at the middle of the slab, with no
	// density test at all, so it paints wherever the proxy shell covers the
	// screen. Reading it:
	//   nothing changes      -> the shell is not drawing, or HvShell rejected
	//   flat dark blue       -> shell and march fine, BOTH textures read zero
	//   red varies           -> the weather map is binding and being sampled
	//   green varies         -> the 3D shape atlas is binding
	//   red and green vary   -> both textures are live; the fault is downstream
	{
		float tm = 0.5 * (t0 + t1);
		float3 relm = (ro + rd * tm) - centre;
		float rm = length(relm);
		float2 wm = HvWeather(relm / max(rm, 1e-5), 0);
		float2 vm = HvVolume(relm * (1.0 / HV_TILE_METRES));
		output = float4(wm.x, vm.x, 0.25, 1.0);
		return;
	}
#endif

	float span = t1 - t0;
	float steps = clamp(span / 150.0, HV_STEPS_MIN, HV_STEPS_MAX);
	float seg = span / steps;

	// Dither the start so step banding becomes noise. There is no history
	// buffer in this engine, so this is the only tool available.
	float2 sp = input.positionScreen.xy;
	// DITHER HAS TO BE NOISE, NOT A RAMP.
	//
	// This was frac(dot(pixel, float2(0.7548, 0.5698))) - a linear diagonal
	// gradient. Fed through a nonlinear response that is what it looks like:
	// regular diagonal hatching across every cloud, clearly visible at 4x on
	// a ground frame. Changing the random seed only slid the pattern along,
	// because a constant offset to a ramp is still a ramp.
	//
	// Interleaved gradient noise (Jimenez, Next Generation Post Processing in
	// Call of Duty: Advanced Warfare) has the same cost and no visible
	// structure: the frac() of a large multiple breaks the regularity up.
	float2 ign = sp + 5.588238 * frac(frame_.randomSeed) * 64.0;
	float dither = frac(52.9829189
	                    * frac(dot(ign, float2(0.06711056, 0.00583715))));

	float3 L = -frame_.Light.directionalLightVec;
	float cosT = dot(rd, L);
	float phase0 = HvHG(cosT, HV_PHASE_G);
	float phase1 = HvHG(cosT, HV_PHASE_G * 0.63);
	float phase2 = HvHG(cosT, HV_PHASE_G * 0.397);

	// LEVEL OF DETAIL, driven by the PIXEL FOOTPRINT rather than the step length.
	// From orbit the steps are still short - it is the pixels that are coarse:
	// one covers hundreds of metres of planet, so the 2048-wide weather map has
	// several texels per pixel and the 3D noise is far below the sample rate.
	// Marching that at full detail produces salt-and-pepper static, not cloud.
	//
	// pixAng is the angle one pixel subtends: projection._22 is 1/tan(fovY/2).
	float pixAng = 2.0 / max(frame_.Environment.projection_matrix._22
	                         * frame_.Screen.resolution.y, 1e-6);
	// THE FOOTPRINT IS PER SAMPLE, NOT PER RAY.
	//
	// This was one value taken from the MIDPOINT of the span and used for
	// every sample along it. For a ray that crosses the deck and leaves,
	// midpoint is fine. For a ray along the horizon - t0 five kilometres, t1
	// a hundred and fifty - it is one 49 m footprint applied to samples whose
	// real footprints run from 3 m to 96 m. The near half is over-blurred and
	// THE FAR HALF IS UNDER-FILTERED, which is aliasing by construction: the
	// weather map is sampled below its own texel size and the cell pattern
	// beats against the step.
	//
	// Undersampling is cured by filtering, not by more samples, so the mip
	// level has to follow each sample's own distance. It costs one log2 per
	// sample and it also RECOVERS near-field detail on long rays, which the
	// midpoint had been throwing away.
	float wTexel = (6.2831853 * rHi) / HV_WEATHER_W;    // metres per weather texel

	float4 dbg = float4(0.0, 0.0, 0.0, 0.0);   // max cov, max grad, max base, max h
	float4 dbgL = float4(0.0, 0.0, 0.0, 0.0);  // light march, discarded
	float trans = 1.0;
	float3 lum = float3(0.0, 0.0, 0.0);
	float3 sunCol = frame_.Light.directionalLightColor;
	float firstHit = -1.0;

	// VARIABLE STEP, BOUNDED BY OPTICAL DEPTH.
	//
	// A fixed stride cannot serve both cases: a ray straight down through the
	// deck crosses 700 m, one along it crosses tens of kilometres. At the
	// extinction real cloud has, a long stride puts an optical depth of 20 or
	// more into a single sample - and then the only thing that decides the
	// pixel is where the dither happened to place that sample. That is what
	// the diagonal hatching across the clouds was. Measured on a 960x540
	// ground frame: 42 percent of the image's spatial energy sat above
	// |k| > 60, which is noise, not cloud.
	//
	// So the step is capped at HV_TAU_STEP of optical depth wherever there is
	// cloud, and runs long wherever there is not. Raising the step COUNT did
	// not fix this - six times the steps moved the worst edge gradient from
	// 0.164 to 0.107 - because the stride, not the count, was the problem.
	float t = t0 + seg * dither;
	int n = (int)steps * HV_STEP_BUDGET;
	[loop]
	for (int i = 0; i < n; i++)
	{
		if (trans < 0.01 || t >= t1) break;

		float3 p = ro + rd * t;
		float3 rel = p - centre;

		// Geometry first. The altitude here and the rate it changes along the
		// ray are needed BOTH by the filtering just below and by the stride
		// further down, and neither depends on the density. They used to be
		// computed after the sample, which is precisely why the filtering
		// could not see the stride.
		float altHere = length(rel) - (rLo - HV_SLAB_LO);
		float dAlt = dot(rd, normalize(rel));
		bool inDeck = HvInsideDeck(altHere);

		// THE FILTER WIDTH IS THE SAMPLE'S WHOLE FOOTPRINT: as wide as the
		// pixel AND AS LONG AS THE STRIDE.
		//
		// The detail fade in HvLowDeck has always been documented as firing
		// "when a march step is long compared to the noise tile" - and it was
		// never given the step. It got the pixel footprint alone. The two
		// disagree worst exactly where the picture looked worst: a ray along
		// the horizon has a small pixel footprint and a stride of well over a
		// kilometre, because the stride cap below is bounded by the rate the
		// altitude changes and that sits on its 0.05 floor on a grazing ray.
		//
		// Measured on the 2600 m grazing view, pixel-scale residual in the
		// horizon strip: 0.0428 as shipped, 0.0302 with the stride forced ten
		// times shorter. So the stride was most of that stipple, and it was
		// invisible to the filter that exists to suppress it.
		//
		// This is also why the footprint is per sample rather than one value
		// taken from the midpoint of the span, as it was: on a ray that runs
		// 5 km to 150 km, one midpoint footprint over-blurs the near half and
		// under-filters the far half.
		// This sample's own footprint - how wide the pixel is HERE, not at
		// the midpoint of the span.
		float foot = max(t * pixAng, 0.01);
		float wmip = max(0.0, log2(max(foot / wTexel, 1.0)));
		// The shape atlas cannot be mipped (one mip, by design), so its detail
		// is faded out instead once the footprint approaches the feature size.
		float detail = saturate(1.0 - foot / (HV_TILE_METRES * 0.08));

		float ctype;
		float frac;
		float flashHere;
		float dens = HvDensity(rel, rLo, rHi, coverScale, detail, wmip, ctype, frac, flashHere, dbg);

		// How far to advance from here: a full stride through clear air, or
		// enough to accumulate HV_TAU_STEP of optical depth inside cloud.
		float eff = dens * frac;
		// A THIN DECK INSIDE A TALL SLAB IS INVISIBLE TO A STEP SIZED FOR THE
		// SLAB, and a slab eleven kilometres tall is mostly clear air. So the
		// stride does two different things depending on where the sample is:
		//
		//   INSIDE a deck: capped at a third of the thinnest deck in the
		//     stack, so a 200 m altocumulus always gets at least three
		//     samples, and capped again at HV_TAU_STEP of optical depth so a
		//     dense cumulus cannot put twenty of it into one sample.
		//
		//   BETWEEN decks: advanced straight to the next deck's edge. The
		//     altitude changes at dot(rd, up) per metre of path, so the
		//     altitude gap converts exactly to a path length - no heuristic.
		//     A near-horizontal ray gets an enormous step, which is right: it
		//     will leave the slab sideways without entering another deck.
		float step;
		if (inDeck)
		{
			step = (eff > 1e-6) ? min(seg, HV_TAU_STEP / eff) : seg;
			// THE THIN-DECK CAP IS IN ALTITUDE, NOT IN PATH LENGTH, and that
			// distinction is what makes the planet visible from orbit.
			//
			// Capping the path at a third of the thinnest deck is right for a
			// ray crossing it vertically and catastrophic for one running
			// along it. A ray near the limb stays inside the cirrus band for
			// tens of kilometres; at 67 m a step that is hundreds of samples,
			// the loop runs out, and the march never reaches the decks below.
			// Measured in the harness: from 90 km, 0.0% of pixels came back
			// brighter than the cleared sky with the low deck alone, where the
			// Earth reference reads 19.7%. The disc was a small speckled patch
			// in the middle - the only rays that finished were the vertical
			// ones.
			//
			// What the cap is actually for is not missing a deck's vertical
			// structure, so it belongs on the rate the altitude changes:
			// dot(rd, up) per metre of path. A horizontal ray changes altitude
			// slowly and needs no fine stepping at all, and the optical-depth
			// cap is still there to stop it putting a wall into one sample.
			// THE FLOOR ON THIS IS WHAT THE HORIZON COSTS, and it was 0.05.
			//
			// A ray along the deck changes altitude so slowly that this cap
			// divides by nearly nothing, so the floor is what really sets the
			// stride there: at 0.05 it is a third of 200 m over 0.05, or
			// 1.3 km. Inside dense cloud the optical-depth cap above already
			// shortens the step to tens of metres, so the long stride happens
			// exactly at EDGES AND IN THIN WISPS, where one sample lands in
			// faint cloud, takes the full stride, and steps clean over the
			// next kilometre. That is the stipple along the horizon, and it
			// was also quietly LOSING cloud.
			//
			// Swept on the three reference views - pixel residual, whole
			// frame, and seconds to render:
			//
			//   floor   ground            graze             orbit
			//   0.05    0.04550  12.4 s   0.03565   8.6 s   0.03665  12.9 s
			//   0.50    0.03850  12.4 s   0.03232   9.5 s   0.03630  15.6 s
			//   1.00    0.03297  13.8 s   0.02234  11.4 s   0.03551  21.3 s
			//
			// and the distant cumulus in the grazing view came back RATHER
			// than being blurred away: 111 percent of the shipped count at
			// 0.50, against 96 percent at 0.05. At 1.00 the floor never binds
			// at all - |d(alt)/d(path)| cannot exceed 1 - so the cap is a
			// flat 67 m everywhere and the orbital view pays 65 percent for
			// it. 0.50 takes most of the quality for a fifth of that.
			//
			// The orbital disc does NOT collapse at any of these, which the
			// comment above feared: lit fraction 12.25 / 12.32 / 12.30.
			float vertical = max(abs(dAlt), HV_GRAZE_FLOOR);
			step = min(step, (HvThinnestAt(altHere) * 0.333) / vertical);
			// A HORIZONTAL BOUND WAS TRIED HERE AND DOES NOT BIND.
			//
			// The cap above limits how far a sample moves in ALTITUDE, and
			// nothing limited how far it moves SIDEWAYS, which looked like
			// the obvious cause of the combing along every thin layer seen
			// edge-on. Capping the horizontal distance per sample - divided
			// by the ray's horizontal component, so a vertical ray is left
			// alone - changed NOTHING: the storm view read 0.00895 at both
			// 1e9 and 1000 m of cap, identical to five decimals, and 400 m
			// made it slightly worse at 0.00927. The mid-deck view was
			// byte-identical at all three.
			//
			// It never binds because the optical-depth cap and the altitude
			// cap have already shortened the step below it wherever there is
			// cloud to alias. Recorded so it is not tried a third time.
		}
		else
		{
			float gap = HvAltitudeToNextDeck(altHere, dAlt);
			// NO THRESHOLD. This was
			//     along = (abs(dAlt) > 0.02) ? gap / abs(dAlt) : 1e9
			// and the 1e9 is the whole bug: for any ray within about 1.1
			// degrees of horizontal the jump-to-the-next-deck arithmetic was
			// switched OFF and the step fell through to the seg*8 cap - a
			// blind 25 km stride that lifts the ray a few hundred metres.
			// Against a 150 m deck that is a clean miss, and whether a given
			// pixel's ray happens to land inside the deck is then decided by
			// where its dither put it. Neighbouring pixels differ, and the
			// deck comes back as a comb of vertical slivers.
			//
			// It cost a whole diagnosis: the comb was first blamed on the
			// storm that had just been added underneath it, then on the step
			// budget, then on the upper deck's hard lid - and it is visible
			// with the storm switched off, at every budget.
			//
			// The threshold was guarding a division, so it should guard the
			// DIVISOR. `along` can then be enormous, which is correct - a
			// horizontal ray really is a long way from the next deck - and
			// the seg*8 cap below is safe precisely because a step SHORTER
			// than `along` lands before the deck rather than past it.
			float along = gap / max(abs(dAlt), 1e-6);
			// JITTERED margin, not a fixed one. Landing every ray at exactly
			// the same distance below a deck's edge quantises the entry point,
			// and because the entry altitude then has no per-pixel variation
			// the deck's silhouette comes back as hard polygonal steps - which
			// is what the first render of the stack showed along every cloud
			// edge. The same dither that breaks up the start of the march
			// breaks up each jump.
			float margin = HV_THINNEST_DECK * (0.25 + 0.5 * dither);
			step = max(along - margin, HV_THINNEST_DECK * 0.333);
			step = min(step, seg * 8.0);
		}
		step = min(step, t1 - t);

		if (dens <= 0.001) { t += step; continue; }
		if (firstHit < 0.0) firstHit = t;

		// Light march. Geometrically growing steps so six samples still reach
		// about 2.5 km, which is the depth that decides whether a cloud reads
		// as lit or as flat.
		float ltau = 0.0;
		float ldist = 0.0;
		[unroll]
		for (int k = 0; k < HV_LIGHT_STEPS; k++)
		{
			float slen = HV_LIGHT_BASE * pow(HV_LIGHT_GROW, float(k));
			ldist += slen;
			// 0.44.0: above every deck and still climbing, every sample left is zero (HvAnyDeckAt); stop. A straight
			// line climbing away from the planet's centre only climbs further, so this is exact.
			float3 lp = rel + L * ldist;
			float lr = length(lp);
			if (lr - (rLo - HV_SLAB_LO) >= HvTopOfAll() && dot(lp, L) > 0.0) break;
			float lct;
			float lfrac;
			float lflash;
			float ld = HvDensity(rel + L * ldist, rLo, rHi, coverScale, detail, wmip, lct, lfrac, lflash, dbgL)
			           * lfrac;
			ltau += ld * slen;   // optical depth toward the sun
		}

		// Multiple-scattering approximation. Clouds absorb very little and
		// scatter a great deal, so a single Beer's-law term makes their
		// interiors far too dark. Three octaves with decaying extinction,
		// contribution and anisotropy recover most of the brightness cheaply.
		// This is the single term that makes a cloud read white, not grey.
		float3 scatter = float3(0.0, 0.0, 0.0);
		float e0 = exp(-ltau);
		float e1 = exp(-ltau * 0.46);
		float e2 = exp(-ltau * 0.2116);
		// The rim-lit look of cloud near the moon is the forward lobe of the
		// phase function. By day the ambient swamps it; at night it is all
		// there is, which is why a moonlit cloud is bright at its edge and
		// dark in its body.
		scatter += 1.00 * e0 * (0.52 + 5.2 * phase0);
		scatter += 0.52 * e1 * (0.52 + 5.2 * phase1);
		scatter += 0.27 * e2 * (0.52 + 5.2 * phase2);

		// Transmittance of this step: the cloudy fraction attenuates, the
		// clear fraction does not. lerp(1, exp(-tau), frac).
		float stepT = lerp(1.0, exp(-dens * step), frac);
		float dtau = -log(max(stepT, 1e-6));
		float a = 1.0 - exp(-dtau);
		// Powder: the darkening on faces turned toward both viewer and sun,
		// where light scatters back out before going deep. Without it lit
		// faces look flat.
		float powder = 1.0 - exp(-dtau * 2.0);

		t += step;

		float h = saturate((length(rel) - rLo) / max(rHi - rLo, 1.0));
		// Ambient has to follow the sun. A flat HV_AMBIENT left the clouds
		// blazing white against a night sky, because nothing in the term knew
		// the sun had set.
		//
		// THE NIGHT FLOOR IS SET BY WHAT PHOTOGRAPHS OF NIGHT CLOUD SHOW, not
		// by a photometric ratio. Direct sunlight is of order a hundred
		// thousand lux and full moonlight a fraction of one, but that ratio is
		// not the useful constraint here because the engine tonemaps and the
		// eye dark-adapts. The useful constraint is the one visible in any
		// photograph of a moonlit sky: AWAY FROM THE MOON, CLOUD IS DARKER
		// THAN THE SKY BEHIND IT. It silhouettes. Only where the moon is
		// behind or beside it does it light up, and then at its edges first,
		// because that is forward scattering.
		//
		// So the floor is small enough to let cloud go darker than the sky,
		// and everything that makes a night cloud bright comes from the
		// directional term and the phase function, which is where it comes
		// from in reality. At 0.08 the clouds glowed grey against a black sky
		// and never silhouetted at all.
		// GATED ON THE SUN'S ELEVATION, NOT ON THE LIGHT COLOUR.
		//
		// Using the directional light's luminance assumed the engine dims it
		// when the sun sets. Relying on that is exactly the kind of untested
		// assumption that has cost this project repeatedly - if the colour
		// stays bright below the horizon, every night cloud is lit like noon
		// and nothing silhouettes. The sun's elevation at this sample is
		// something the shader can work out for itself, from the light vector
		// and the local up, and it cannot be wrong about it.
		float3 nUp = normalize(rel);
		float sunElev = dot(-frame_.Light.directionalLightVec, nUp);
		float dayHere = smoothstep(HV_NIGHT_LO, HV_NIGHT_HI, sunElev);

		float sunLum = dot(sunCol, float3(0.2126, 0.7152, 0.0722));
		float amb = HV_AMBIENT * (0.02 + 0.98 * saturate(sunLum) * dayHere);
		float3 inscat = sunCol * dayHere * scatter * (0.30 + 0.70 * powder)
		              + amb
		              + HV_GROUND_BOUNCE * saturate(sunLum) * dayHere * (1.0 - h)
		              // The flash lights the cloud from INSIDE, so unlike every
		              // other term here it does not go to zero at night - which
		              // is the whole point of it.
		              + HvFlashColour * flashHere;

		lum += trans * a * inscat;
		trans *= (1.0 - a);
	}

	float alpha = saturate(1.0 - trans);

#if HV_DEBUG == 5
	// MEASUREMENT, not a guess. Two bands across the top half of the screen.
	//
	//  BAND 1 (top eighth)    R = highest coverage the march saw
	//                         G = highest vertical-profile value it saw
	//                         B = highest base-shape value it saw
	//     a black channel is the factor that is killing the density.
	//
	//  BAND 2 (second eighth) R = |planet centre| / 100000
	//                             ~0.60 means World._41.._43 really is the
	//                             camera-relative planet centre and the whole
	//                             geometry is sound. 0 means it is not, and
	//                             every altitude in the march is nonsense.
	//                         G = highest slab height h the march reached
	//                         B = march span / 10000 metres
	{
		float yy = input.positionScreen.y;
		float res = frame_.Screen.resolution.y;
		if (yy < res * 0.125)
		{
			output = float4(dbg.x, dbg.y, dbg.z, 1.0);
			return;
		}
		if (yy < res * 0.25)
		{
			output = float4(length(centre) / 100000.0, dbg.w, (t1 - t0) / 10000.0, 1.0);
			return;
		}
	}
#endif

#if HV_DEBUG == 4
	// Top half: the march's OWN opacity, with no lighting and no fog at all.
	// White is dense cloud, black is clear sky. This separates "the march found
	// no cloud" from "the march found cloud and then something erased its
	// colour" - the two causes I could not tell apart from a screenshot.
	if (input.positionScreen.y < frame_.Screen.resolution.y * 0.5)
	{
		output = float4(alpha, alpha, alpha, 1.0);
		return;
	}
#endif

	if (alpha < 0.003) discard;

	// Aerial perspective, APPLIED IN PART.
	//
	// Fog() clamps distance to 1000 m, so at cloud range 1-exp(-1000*density)
	// saturates and lerp(colour, fogColour, ~1) returns essentially pure fog
	// colour. Passing our clouds straight through it painted them exactly the
	// sky colour and they disappeared - completely, and worst in rain, where
	// the fog density is highest. I wrote this limitation down during the
	// research and then used the function anyway.
	//
	// Blending only a fraction keeps the engine's (and HopelessWater's) fog
	// influencing the clouds, so they still sit in the same atmosphere as
	// everything else, without it being able to erase them.
	float depth = (firstHit > 0.0) ? firstHit : t0;
	float3 col = lerp(lum, Fog(lum, depth), HV_FOG_BLEND);

	output = float4(col, alpha);
}
// ====================== HV PAYLOAD END ======================
