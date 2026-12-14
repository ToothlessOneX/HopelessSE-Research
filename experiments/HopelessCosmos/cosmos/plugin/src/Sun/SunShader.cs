// HOPELESS SUN -- THE SHADER: one full-screen triangle drawn into the lit scene (the LBuffer) just before the game adds its atmosphere
// (SunRender: a prefix on MyAtmosphereRenderer.RenderGBuffer), blended additively:
//   - THE DISC, only where nothing is in front (the scene's depth is the background's): 0.533 degrees across, limb-darkened per channel,
//     the Sun's own colour, extinguished per pixel by the air along that pixel's own line of sight (its own elevation: the lower limb
//     redder than the upper at sunset). A moon in front is in the depth, so an eclipse cuts the disc exactly where the moon is.
//   - THE CORONA round it (Baumbach's K-corona profile with streamers), at its true brightness against the disc -- a millionth -- raised
//     only as the disc is covered (the eye adapts over a range the game's exposure cannot).
//   - THE GLARE everywhere (the eye's point-spread function: Spencer et al. 1995 photopic f1 and f2 terms, the ciliary corona's radial
//     streaks, the lenticular halo), scaled by the share of the disc the depth shows (the vertex shader reads it at 64 points of the disc).
// The game's atmosphere is then ADDED over all of it (its sky and haze), and the clouds composite over it.
// Same maths as SunPhysics (the CPU's): ShoreScale-style twins, checked offline (test/SunCheck runs the HLSL through fxc).
namespace HopelessCosmos
{
    internal static class SunShader
    {
        internal const int CbSlot = 12, DepthSlot = 40, ImageSlot = 41;
        internal const int CbFloats = 4 * 12;

        internal const string Source = @"// Hopeless Sun (written by the plugin; see SunShader.cs)
#include <Common.hlsli>
#include <Frame.hlsli>

cbuffer HopelessSunCb : register(b12)
{
    float4 HS_Sun;      // xyz unit direction to the sun (world), w its angular radius (rad)
    float4 HS_Disc;     // rgb the disc's centre radiance outside the air (linear HDR), w 1: draw the disc and corona
    float4 HS_Glare;    // rgb the glare's scale (radiance per unit PSF, the air on the sun included), w the CPU's visible share
    float4 HS_Tau;      // rgb the zenith optical depth over the camera (0: no air), w 1: the camera is in an atmosphere
    float4 HS_Up;       // xyz the camera's local up, w unused
    float4 HS_TOut;     // rgb the transmittance toward the sun when the camera is in no atmosphere, w the corona's boost
    float4 HS_LdR;      // xy: red u1 u2; zw: green u1 u2
    float4 HS_LdB;      // xy: blue u1 u2; zw: the image's (617 nm) u1 u2
    float4 HS_Misc;     // x the image: 0 none, 1 grey detail over the law, 2 the colour photograph; y its rotation (rad), z the glare's streak count, w the glare's lenticular halo radius (deg)
    float4 HS_Frame1;   // xyz the frame's first in-plane axis round the sun (world), w unused
    float4 HS_Frame2;   // xyz the second, w unused
    float4 HS_Pad;      // x the glare's soft cap (radiance), y the image's scale (its full value is this much of the disc's mean), z its square's half-side in disc radii
};
Texture2D<float> HS_Depth : register(t40);
Texture2D<float4> HS_Image : register(t41);

struct HsVs { float4 position : SV_Position; nointerpolation float vis : TEXCOORD0; };

static const float HS_PI = 3.14159265;

// the view ray through pixel centre pos (world-oriented, camera-relative), as the engine's own sky reconstructs it (Frame.hlsli)
float3 HS_Ray(float2 pos) { return normalize(view_to_world(compute_screen_ray(screen_to_uv(floor(pos))))); }

// the pixel a world direction falls on (false: behind the camera or off the screen)
bool HS_Pixel(float3 d, out int2 px)
{
    float4 c = mul(float4(world_to_view(d) * 1000.0, 1), frame_.Environment.projection_matrix);
    px = 0;
    if (c.w <= 0) return false;
    float2 uv = float2(c.x / c.w * 0.5 + 0.5, 0.5 - c.y / c.w * 0.5);
    float2 p = uv * frame_.Screen.resolution + frame_.Screen.offset;
    px = (int2)p;
    return p.x >= frame_.Screen.offset.x && p.y >= frame_.Screen.offset.y && p.x < frame_.Screen.offset.x + frame_.Screen.resolution.x && p.y < frame_.Screen.offset.y + frame_.Screen.resolution.y;
}

float HS_Ld(float2 u, float mu) { float x = 1 - mu; return 1 - u.x * x - u.y * x * x; }

// Kasten & Young (1989) relative air mass at elevation el (deg), as SunPhysics.AirMass
float HS_AirMass(float el)
{
    float z = 90 - max(0, el);
    return 1 / (cos(z * HS_PI / 180) + 0.50572 * pow(max(96.07995 - z, 1e-3), -1.6364));
}

// the air toward direction d, as SunPhysics.Slant (in an atmosphere) or the CPU's transmittance (outside every atmosphere)
float3 HS_Air(float3 d)
{
    if (HS_Tau.w < 0.5) return HS_TOut.rgb;
    float el = asin(clamp(dot(HS_Up.xyz, d), -1, 1)) * 180 / HS_PI;
    return exp(-HS_Tau.rgb * HS_AirMass(el));
}

// the angle between d and the sun (rad), accurate at a few arcseconds (atan2 of the cross and dot products)
float HS_Angle(float3 d) { return atan2(length(cross(d, HS_Sun.xyz)), dot(d, HS_Sun.xyz)); }

// value noise in one variable, periodic in n cells over 2 pi
float HS_Hash(float x) { return frac(sin(x * 12.9898) * 43758.5453); }
float HS_Noise(float a, float n)
{
    float x = a / (2 * HS_PI) * n; float i = floor(x), f = x - i; f = f * f * (3 - 2 * f);
    return lerp(HS_Hash(fmod(i, n)), HS_Hash(fmod(i + 1, n)), f);
}

HsVs __vertex_shader(uint id : SV_VertexID)
{
    HsVs o;
    float2 uv = float2((id << 1) & 2, id & 2);
    o.position = float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);
    // the share of the disc the depth shows: 64 points of the disc (an equal-area spiral), limb-darkened, each looked up in the depth;
    // off screen or behind the camera: the CPU's share (the bodies) stands for it
    float vis = 0, sum = 0, ta = tan(HS_Sun.w);
    [loop] for (int i = 0; i < 64; i++)
    {
        float r = sqrt((i + 0.5) / 64.0), a = i * 2.39996323;
        float w = HS_Ld(HS_LdR.zw, sqrt(max(0, 1 - r * r)));
        float3 d = normalize(HS_Sun.xyz + (HS_Frame1.xyz * cos(a) + HS_Frame2.xyz * sin(a)) * (r * ta));
        float seen = HS_Glare.w; int2 px;
        if (HS_Pixel(d, px)) seen = IsDepthForeground(HS_Depth.Load(int3(px, 0))) ? 0 : 1;
        vis += w * seen; sum += w;
    }
    o.vis = sum > 0 ? vis / sum : 0;
    return o;
}

void __pixel_shader(HsVs i, out float4 output : SV_Target0)
{
    float3 d = HS_Ray(i.position.xy);
    float th = HS_Angle(d), alpha = HS_Sun.w, rho = th / alpha;
    float3 col = 0;
    bool sky = !IsDepthForeground(HS_Depth.Load(int3((int2)i.position.xy, 0)));
    float3 air = HS_Air(d);
    // the point in the disc's own frame (disc radii), the image's coordinates and their screen derivatives (taken here, in uniform flow)
    float3 rel = d - HS_Sun.xyz * dot(d, HS_Sun.xyz);
    float2 q = float2(dot(rel, HS_Frame1.xyz), dot(rel, HS_Frame2.xyz)) / tan(alpha);
    float cr = cos(HS_Misc.y), sr = sin(HS_Misc.y); q = float2(cr * q.x - sr * q.y, sr * q.x + cr * q.y);
    float ext = HS_Misc.x > 1.5 ? max(HS_Pad.z, 1) : 1;
    float2 iuv = q / ext * float2(0.5, -0.5) + 0.5, idx = ddx(iuv), idy = ddy(iuv);
    if (sky && HS_Disc.w > 0.5)
    {
        if (HS_Misc.x > 1.5 && rho < ext)
        {
            // THE OWNER'S PHOTOGRAPH (2026-10-25, 'use this for the sun': NASA SDO's colour Sun, its prominences and the flare's plume past
            // the limb included): its colours as they are, scaled so the disc's mean is the disc's luminance; the air on it as on the rest
            float3 img = HS_Image.SampleGrad(LinearSampler, iuv, idx, idy).rgb * HS_Pad.y;
            col += dot(HS_Disc.rgb, float3(0.2126, 0.7152, 0.0722)) * img * air;
        }
        else if (rho < 1)
        {
            // THE DISC: limb darkening per channel; a grey image (if bound) gives the spots, faculae and granulation: the photograph over
            // its own radial mean (tools/sunimage.py), so the limb darkening is the law's per channel and the image adds only what is not round
            float mu = sqrt(max(0, 1 - rho * rho));
            float3 ld = float3(HS_Ld(HS_LdR.xy, mu), HS_Ld(HS_LdR.zw, mu), HS_Ld(HS_LdB.xy, mu));
            float detail = HS_Misc.x > 0.5 ? HS_Image.SampleGrad(LinearSampler, iuv, idx, idy).r * HS_Pad.y : 1;
            col += HS_Disc.rgb * ld * detail * air;
        }
        if (rho >= 1 && rho < 8)
        {
            // THE CORONA (Baumbach 1937: B / B_centre = 1e-6 (0.0532 r^-2.5 + 1.425 r^-7 + 2.565 r^-17)), streamers along the position angle
            float b = 1e-6 * (0.0532 * pow(rho, -2.5) + 1.425 * pow(rho, -7) + 2.565 * pow(rho, -17));
            float pa = atan2(dot(rel, HS_Frame2.xyz), dot(rel, HS_Frame1.xyz));
            // streamers: broad helmets (7 round the limb) and fine rays (61), stronger with the distance; faded out before the drawn edge
            float streak = 0.45 + 0.8 * pow(HS_Noise(pa, 7), 2) + 0.35 * pow(HS_Noise(pa + 0.9, 61), 3) * saturate(rho - 1.5);
            float fade = 1 - smoothstep(4.5, 8.0, rho);
            col += HS_Disc.rgb * (b * lerp(1, streak, saturate((rho - 1.1) / 0.6)) * fade * HS_TOut.w) * air;
        }
    }
    // THE GLARE (Spencer et al. 1995, photopic; theta in degrees, per steradian of the light arriving): f1 with the ciliary corona's
    // streaks (diffraction: their reach grows with the wavelength), f2 the wide veil, and the lenticular halo (red outside)
    float deg = th * 180 / HS_PI;
    if (i.vis > 0 && deg < 60)
    {
        float3 lam = float3(611, 549, 465) / 549.0;
        float3 t1 = deg / lam + 0.02;
        float3 f1 = 20.91 / (t1 * t1 * t1), f2 = 72.37 / ((deg + 0.02) * (deg + 0.02));
        float pa = atan2(dot(rel, HS_Frame2.xyz), dot(rel, HS_Frame1.xyz));
        float st = pow(HS_Noise(pa, HS_Misc.z), 4) * 2.5 + pow(HS_Noise(pa + 0.31, HS_Misc.z * 0.5), 6) * 1.5;
        float reach = exp(-deg / 1.5);
        float3 halo = 0.12 * f1 * exp(-pow((deg - HS_Misc.w * lam) / (0.08 * HS_Misc.w), 2));
        float3 g = HS_Glare.rgb * i.vis * (0.478 * f1 * (1 + st * reach) + 0.138 * f2 + halo);
        col += g / (1 + g / max(HS_Pad.x, 1e-3));                     // soft cap (SunRender.GlareCap)
    }
    output = float4(col, 0);
}
";
    }
}
