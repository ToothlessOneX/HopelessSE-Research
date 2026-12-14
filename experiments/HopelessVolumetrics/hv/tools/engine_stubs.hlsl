// Stubs matching the ENGINE'S OWN declarations, read from
// Content/Shaders/Transparent/Clouds/Clouds.hlsl, so the payload is parsed and
// type-checked against the real signatures. glslang cannot parse Keen's D3DX
// headers (hlsl_precise), and those are not ours to change - but the payload is.
struct LightSettingsC { float3 directionalLightVec; float3 directionalLightColor; };
struct EnvC { matrix projection_matrix; };
struct ScreenC { float2 resolution; };
struct FrameC { float frameTime; float randomSeed; float3 eye;
                LightSettingsC Light; EnvC Environment; ScreenC Screen; };
static FrameC frame_;
cbuffer CloudsConstants : register(b1) {
	matrix World;
	matrix ViewProj;
	float4 Color;
};
Texture2D<float4> ColorMetalTexture : register(t0);
Texture2D<float4> AlphamaskTexture  : register(t1);   // widened by Splice
SamplerState Sampler : register(s0);
struct PsInput
{
	float4 positionScreen : SV_Position;
	float3 normal : NORMAL0;
	float2 uv : TEXCOORD0;
	float4 positionWorld : POSITION0;
};
float3 Fog(float3 color, float3 fogColor, float dist, float m) { return color; }
float3 Fog(float3 color, float dist) { return color; }
