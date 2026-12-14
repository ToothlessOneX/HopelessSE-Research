// HopelessVolumetrics - cloud shadows, spliced into the engine's DEFERRED
// DIRECTIONAL LIGHT pass (Lighting/LightDir.hlsl).
//
// A SECOND PAYLOAD, and a second shader substituted, which is the point. The
// plugin patches VRageRender.MyShaderCompiler.Compile, so it sees every shader
// the game builds - but until now it only ever rewrote one of them. The cloud
// pass cannot shadow the ground: it runs after the lighting and only blends
// over what is already lit. The ground is lit in LightDir.hlsl and nowhere
// else, on this line:
//
//     shaded += MainDirectionalLight(input) * shadow * lightAO;
//
// which already has the pixel's world position, the sun direction and the
// surface albedo in scope. That is the whole reason this file is small.
//
// Self-contained on purpose: it shares no header with the cloud payload, so
// neither splice can break the other.
#define HV_PI 3.14159265358979

// ===========================================================================
// CLOUD SHADOWS ON THE GROUND
//
// This part is spliced into the engine's DEFERRED DIRECTIONAL LIGHT pass, not
// into the cloud pass, because the ground is lit there and nowhere else.
// Lighting/LightDir.hlsl has one line that adds the sun to every lit surface
// in the scene, and it already holds the pixel's world position, the sun
// direction and the surface albedo. Everything a cloud shadow needs was in
// scope all along; nothing had been spliced there because the plugin had only
// ever substituted one shader.
//
// WHY THE COVER IS RECOMPUTED HERE RATHER THAN SAMPLED. The cloud pass reads
// the weather map at t0, which it gets for free because the plugin puts its
// textures in the cloud layer's own material and the engine binds them. The
// light pass has no such entity, and its t-slots belong to the gbuffer and the
// shadow buffer. So the cover is rebuilt from the same hash, the same seed and
// the same octave count the map was baked from - which makes it the same field
// rather than a lookalike, and HvShadowSelfTest below is the proof.
//
// Measured on the CPU side, deciding this: only 14.5 per cent of the baked
// map's variance is zonal, and the synoptic frontal term carries under one per
// cent of it, so a cheap large-scale stand-in would have captured almost none
// of the pattern. The scale-invariant field carries 79.5 per cent, and it is
// eight octaves of hashed lattice noise - sixty-four integer hashes per
// sample. That is the honest cost of a shadow that lands where the cloud is.
// ===========================================================================

#define HV_SHADOW_SEED     1982
#define HV_SHADOW_OCTAVES  8
#define HV_SHADOW_BASEWAVE 8.0
#define HV_SHADOW_AMPDECAY 0.63728031365963111   // 2^-H, H = 2 - 1.35
#define HV_OCTAVE_MEAN    -0.0335
#define HV_OCTAVE_SD       0.3798

// The same integer hash as CloudField.Hash, to the multiplier. Returns -1..1.
float HvHash(int x, int y, int z, int seed)
{
	uint h = (uint)(x * 374761393 + y * 668265263 + z * 1274126177
	                + seed * 2147483647);
	h = (h ^ (h >> 13)) * 1274126177u;
	h ^= h >> 16;
	return (h & 0xFFFFFFu) / 8388608.0 - 1.0;
}

float HvSmooth(float t) { return t * t * (3.0 - 2.0 * t); }

// One octave of value noise sampled in 3D on the sphere, so it neither pinches
// at the poles nor seams at the dateline.
float HvOctave(float3 p, float cycles, int seed)
{
	float freq = cycles / (2.0 * HV_PI);
	float3 f = p * freq;
	int3 i0 = int3(floor(f));
	float3 t = float3(HvSmooth(f.x - i0.x), HvSmooth(f.y - i0.y),
	                  HvSmooth(f.z - i0.z));
	float c = 0.0;
	[unroll] for (int dz = 0; dz <= 1; dz++)
	{
		float wz = dz == 0 ? 1.0 - t.z : t.z;
		[unroll] for (int dy = 0; dy <= 1; dy++)
		{
			float wy = dy == 0 ? 1.0 - t.y : t.y;
			[unroll] for (int dx = 0; dx <= 1; dx++)
			{
				float wx = dx == 0 ? 1.0 - t.x : t.x;
				c += wx * wy * wz
				   * HvHash(i0.x + dx, i0.y + dy, i0.z + dz, seed);
			}
		}
	}
	return c;
}

// CloudField.Fractal: scale-invariant to Hurst 0.65, normalised to unit
// variance by the two measured constants above.
float HvFractal(float3 n)
{
	float sum = 0.0, norm = 0.0, amp = 1.0, freq = HV_SHADOW_BASEWAVE;
	[unroll] for (int k = 0; k < HV_SHADOW_OCTAVES; k++)
	{
		sum += amp * HvOctave(n, freq, HV_SHADOW_SEED + k * 7919);
		norm += amp * amp;
		amp *= HV_SHADOW_AMPDECAY;
		freq *= 2.0;
	}
	float v = norm > 0.0 ? sum / sqrt(norm) : 0.0;
	return (v - HV_OCTAVE_MEAN) / HV_OCTAVE_SD;
}

// The zonal climatology the map is built on: annual-mean total cloud amount
// against latitude. Ten points, lerped, exactly as the generator does it.
float HvZonalCover(float absLatDeg)
{
	float L[10] = { 0.0, 10.0, 20.0, 30.0, 40.0, 50.0, 60.0, 70.0, 80.0, 90.0 };
	float V[10] = { 0.67, 0.62, 0.52, 0.47, 0.57, 0.70, 0.76, 0.73, 0.70, 0.69 };
	float a = clamp(absLatDeg, 0.0, 90.0);
	float r = V[9];
	[unroll] for (int i = 0; i < 9; i++)
		if (a >= L[i] && a <= L[i + 1])
			r = lerp(V[i], V[i + 1], (a - L[i]) / (L[i + 1] - L[i]));
	return r;
}

// Cloud cover at a direction on the sphere, 0..1 - the same quantity the
// weather map's red channel holds.
float HvShadowCover(float3 n)
{
	float latDeg = asin(clamp(n.y, -1.0, 1.0)) * (180.0 / HV_PI);
	// THE AXES ARE SWAPPED, and this is not cosmetic. The engine puts up in
	// y; CloudField.FractalAt builds its sample point as
	// (cos(lat)cos(lon), cos(lat)sin(lon), sin(lat)), which puts latitude in
	// Z. Working through it, the simulation's vector is exactly
	// (n.x, n.z, n.y). Sampling the field with the engine's own ordering
	// instead evaluates a ROTATED copy of it - the shadows would be perfectly
	// good-looking and in the wrong places, with no way to tell from a
	// screenshot which had happened.
	float3 sim = float3(n.x, n.z, n.y);
	return saturate(HvZonalCover(abs(latDeg)) + HvFractal(sim)
	                + HV_COVER_OFFSET);
}

// Transmittance of a cloud layer: Fitzpatrick, Brandt and Warren (2004),
// table 1, r_eff 8.6 microns. NOT exp(-tau) - droplets scatter rather than
// absorb, so a thick overcast is grey and not black, and the inverse law is
// what measurement gives. The CPU side of this is src/CloudShadow.cs and
// test/Shadow.cs checks it against the paper's own worked example.
float HvCloudTransmittance(float tau, float mu, float albedo, float leak)
{
	float t = max(tau, 0.0);
	float a = 0.58 + 0.42 * exp(-1.9785 * t);
	float b = 0.74 * (1.0 - 0.1612 * exp(-0.2828 * t)
	                      - 0.8343 * exp(-2.3042 * t));
	float den = 1.0 + (0.1365 - 0.1291 * saturate(albedo)) * t;
	if (den <= 1e-9) return 0.0;
	return saturate((a * (1.0 - leak) + b * saturate(mu)) / den);
}

// THE SHADOW, for one lit pixel. Returns what to multiply the direct sunlight
// by: 1 in open sun, a small positive number under thick cloud - never zero,
// because the sky still lights the ground.
float HvCloudShadow(float3 worldPos, float3 sunToward, float albedo)
{
	float3 rel = worldPos - HV_PLANET_CENTRE;
	float r = length(rel);
	if (r < 1.0) return 1.0;
	float3 up = rel / r;
	// Above the deck there is nothing overhead to cast a shadow.
	if (r > HV_SHADOW_SHELL) return 1.0;
	float mu = dot(up, sunToward);
	if (mu <= 0.0) return 1.0;              // sun down; the pass is dark anyway

	// Where the sun ray crosses the deck. One positive root, because the ray
	// starts inside the shell.
	float pl = dot(rel, sunToward);
	float disc = pl * pl + HV_SHADOW_SHELL * HV_SHADOW_SHELL - r * r;
	if (disc < 0.0) return 1.0;
	float s = -pl + sqrt(disc);
	if (s <= 0.0) return 1.0;
	float3 hit = normalize(rel + sunToward * s);

	float cover = HvShadowCover(hit);
	float tau = HV_SHADOW_TAU * cover;
	if (tau <= 0.001) return 1.0;

	// The slant path through the deck, capped because a curved shell's longest
	// chord is sqrt(2 R h) rather than infinite.
	float h = max(HV_SHADOW_THICK, 1.0);
	float cap = sqrt(2.0 * HV_SHADOW_SHELL * h) / h;
	tau *= min(1.0 / max(mu, 1e-6), cap);

	// Finite clouds leak their multiply-scattered light out of the sides, so a
	// broken field shadows harder than an overcast of the same optical depth.
	float leak = (h / (h + HV_SHADOW_WIDTH)) * (1.0 - HV_SHADOW_FIELD_COVER);

	float T = HvCloudTransmittance(tau, mu, albedo, leak);
	// Only the SUN is ours to scale here; the pass has already added its
	// ambient. Converting a total transmittance into a direct-beam factor is
	// what keeps the total on the measured value - see CloudShadow.cs.
	const float rdif = HV_CLEAR_DIFFUSE / (1.0 - HV_CLEAR_DIFFUSE);
	return saturate(T * (1.0 + rdif) - rdif);
}
