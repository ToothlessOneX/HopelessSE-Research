// Diagnostic: the ENGINE'S cloud vertex shader, with a pixel shader that just
// paints. Separates "the proxy sphere is not rasterising" from "the cloud
// shader is discarding", which look identical in a finished frame.
#include <Frame.hlsli>
#include <VertexTransformations.hlsli>
cbuffer CloudsConstants : register(b1) { matrix World; matrix ViewProj; float4 Color; };
struct VsInputVertex { float4 positionLocal : POSITION0; uint2 normal : NORMAL0;
                       float4 tangent4 : TANGENT0; float2 uv : TEXCOORD0; };
struct PsInput { float4 positionScreen : SV_Position; float3 normal : NORMAL0;
                 float2 uv : TEXCOORD0; float4 positionWorld : POSITION0; };
void __vertex_shader(VsInputVertex v, out PsInput o)
{
	o.positionWorld = mul(unpack_position_and_scale(v.positionLocal), World);
	o.positionScreen = mul(o.positionWorld, ViewProj);
	o.normal = float3(0,1,0);
	o.uv = v.uv;
}
void __pixel_shader(PsInput i, out float4 o : SV_Target0)
{
	// radius of this vertex from the layer centre, normalised - shows whether
	// the sphere is the size and place we think it is.
	float3 c = float3(World._41, World._42, World._43);
	float r = length(i.positionWorld.xyz - c);
	float s = length(float3(World._13, World._23, World._33));
	o = float4(saturate(r / max(s,1)), i.uv.x, 1.0, 1.0);
}
