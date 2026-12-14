// @define SAMPLE_FREQ_PASS
// @define LQ,MQ,HQ

#ifndef SAMPLE_FREQ_PASS
#define PIXEL_FREQ_PASS
#endif


#include "AtmosphereCommon.hlsli"

#include <Frame.hlsli>
#include <GBuffer/GBuffer.hlsli>

#ifdef LQ
#define SKIP_FOG 1
#define PASS_COUNT 1
#elif defined(MQ)
#define PASS_COUNT 2
#else
#define PASS_COUNT 4
#endif
// additive blend
void __pixel_shader(float4 svPos : SV_Position, out float4 output : SV_Target0
#ifdef SAMPLE_FREQ_PASS
	, uint sample_index : SV_SampleIndex
#endif
	) 
{
#if !defined(MS_SAMPLE_COUNT) || defined(PIXEL_FREQ_PASS)
	SurfaceInterface input = read_gbuffer(svPos.xy);
#else
	SurfaceInterface input = read_gbuffer(svPos.xy, sample_index);
#endif

#ifdef SKIP_FOG
    if(input.native_depth > 0)
		discard;
#endif

	// We need to clamp it to mitigate artefacts in the tonemapper
	// 10 is the smallest value for which it still looks acceptable
    //output = float4(input.position, 0);
	{ float2 ii; GetRaySphereIntersection(0.0f, -normalize(input.V), GetPlanetCenter(), RadiusAtmosphere, ii); output = float4(input.depth / 1.0e6, ii.x, ii.y, 1.0); }
}
