// A hillside through a season, to show the snow line move.
//
// THE TERRAIN HERE IS A STAND-IN - the voxel pass is not wired into this
// harness yet - but THE SNOW IS NOT. HvGroundSnow is the shipping function,
// and the depth at every height comes from the shipping snowpack, stepped at
// eight elevations whose only difference is the lapse rate. The snow line is
// therefore a RESULT: the low bands melt out while the high ones keep theirs.
#include "GroundSnow_HV.hlsli"

cbuffer Day : register(b1)
{
    float4 DepthLo;     // depth (m) at 0, 500, 1000, 1500 m
    float4 DepthHi;     // depth (m) at 2000, 2500, 3000, 3500 m
    float4 P;           // x density, y albedo, z day, w unused
};

// The pack's depth at a height, by walking the eight bands the model stepped.
float DepthAt(float heightM)
{
    float t = saturate(heightM / 3500.0) * 7.0;     // 0..7 across the bands
    float i = floor(t);
    float f = t - i;
    float d[8] = { DepthLo.x, DepthLo.y, DepthLo.z, DepthLo.w,
                   DepthHi.x, DepthHi.y, DepthHi.z, DepthHi.w };
    int a = (int)min(i, 6.0);
    return lerp(d[a], d[a + 1], f);
}

void __vertex_shader(float4 p : POSITION, out float4 sv : SV_Position)
{
    sv = p;
}

void __pixel_shader(float4 sv : SV_Position, out float4 o : SV_Target0)
{
    float2 uv = sv.xy / 192.0;
    float x = uv.x;

    // A ridge 3,500 m high across 12 km of ground: slopes of ten to twenty-five
    // degrees, which is a mountain you could walk up, rather than the 66-degree
    // wall the first version of this drew.
    float g = exp(-pow((x - 0.5) * 2.4, 2.0));
    float ground = g * 3500.0;
    float horizon = 0.93 - g * 0.62;

    if (uv.y < horizon)
    {
        float s = uv.y / max(horizon, 1e-3);
        o = float4(lerp(0.30, 0.55, s), lerp(0.40, 0.69, s),
                   lerp(0.56, 0.86, s), 1.0);
        return;
    }

    // The surface normal from the ridge's own gradient.
    float dh = -2.0 * (x - 0.5) * 2.4 * 2.4 * g * 3500.0;    // m per unit x
    float run = 12000.0;                                      // m across
    float3 n = normalize(float3(dh / run, 1.0, 0.0));
    float upDotN = n.y;

    float depth = DepthAt(ground);
    HvSnowLayer s = HvGroundSnow(depth, P.x, P.y, upDotN);

    float3 rock = float3(0.24, 0.21, 0.18) * (0.70 + 0.30 * upDotN);
    float3 col = lerp(rock, s.albedo, s.coverage);
    col *= 0.60 + 0.40 * upDotN;
    o = float4(col, 1.0);
}
