// A harness around HvGroundSnow so its outputs can be MEASURED rather than
// looked at. One pixel per (depth, slope) pair; the four outputs come back as
// four float channels, so a sweep is a read of the render target.
//
// This compiles the shipping .hlsli unmodified. If the function stops
// compiling, or an output moves, this fails before anything is spliced into
// the engine's own file.
#include "GroundSnow_HV.hlsli"

cbuffer Sweep : register(b1)
{
    // x: metres of depth across the image, y: degrees of slope down it,
    // z: density, w: albedo
    float4 Range;
};

void __vertex_shader(float4 p : POSITION, out float4 sv : SV_Position)
{
    sv = p;
}

void __pixel_shader(float4 sv : SV_Position, out float4 o : SV_Target0)
{
    // 64x64: u is depth, v is slope.
    float u = (floor(sv.x) + 0.5) / 64.0;
    float v = (floor(sv.y) + 0.5) / 64.0;

    float depthM = u * Range.x;
    float slopeDeg = v * Range.y;
    float upDotN = cos(radians(slopeDeg));

    HvSnowLayer s = HvGroundSnow(depthM, Range.z, Range.w, upDotN);
    o = float4(s.coverage, s.albedo.r, s.gloss, s.normalBlend);
}
