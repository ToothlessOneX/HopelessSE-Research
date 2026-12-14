"""
A composited planet frame: GBuffer -> atmosphere -> clouds.

The pass order and the blend modes are the engine's. Atmosphere is additive
into the LBuffer (AtmosphereGBuffer.hlsl says so in its own comment and the
renderer binds an additive state); clouds are alpha-blended over it with
NocullRasterizerState and DepthTestReadOnly, per MyCloudRenderer::Render.
"""
import math, sys, os
import numpy as np
import vulkan as vk
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vkcore, vkdraw, draw, reflect, scene, atmosphere, gbuffer
from compile import compile_stage
from PIL import Image

TEX = "/mnt/user-data/uploads/Roaming--SpaceEngineers/HopelessVolumetrics/textures/"
SPLICED = "/tmp/spliced.hlsl"
SEA, CLOUD_TOP, MARGIN = 60000.0, 1700.0, 0.06
SHELL = SEA + CLOUD_TOP * (1.0 + MARGIN)
ATMO_R = SEA * 1.75          # MyPlanet.AtmosphereRadius for an Earthlike


def linear_sampler(ctx):
    return vk.vkCreateSampler(ctx.device, vk.VkSamplerCreateInfo(
        magFilter=vk.VK_FILTER_LINEAR, minFilter=vk.VK_FILTER_LINEAR,
        mipmapMode=vk.VK_SAMPLER_MIPMAP_MODE_LINEAR,
        addressModeU=vk.VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE,
        addressModeV=vk.VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE,
        addressModeW=vk.VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE,
        maxLod=16.0, maxAnisotropy=1.0), None)


def camera(alt, pitch_deg, w, h, fov=70.0):
    pitch = math.radians(pitch_deg)
    fwd = np.array([0.0, math.sin(pitch), math.cos(pitch)])
    fwd /= np.linalg.norm(fwd)
    up = np.array([0.0, 1.0, 0.0])
    if abs(np.dot(fwd, up)) > 0.98:
        up = np.array([0.0, 0.0, 1.0])
    view = scene.look_at_rh(np.zeros(3), fwd, up)
    proj = scene.perspective_reverse_z(math.radians(fov), w / float(h), 0.5)
    return view, proj, view @ proj


def fill_frame(lay, view, proj, vp, w, h, t, sun):
    fb = lay.blank()
    lay.set(fb, "frame_.Environment.view_matrix", scene.mat_bytes(view))
    lay.set(fb, "frame_.Environment.projection_matrix", scene.mat_bytes(proj))
    lay.set(fb, "frame_.Environment.projection_matrix_for_skybox", scene.mat_bytes(proj))
    lay.set(fb, "frame_.Environment.view_projection_matrix", scene.mat_bytes(vp))
    lay.set(fb, "frame_.Environment.inv_view_matrix", scene.mat_bytes(np.linalg.inv(view)))
    lay.set(fb, "frame_.Environment.inv_proj_matrix", scene.mat_bytes(np.linalg.pinv(proj)))
    lay.set(fb, "frame_.Environment.inv_view_proj_matrix", scene.mat_bytes(np.linalg.pinv(vp)))
    lay.set(fb, "frame_.Screen.resolution", [float(w), float(h)])
    lay.set(fb, "frame_.frameTime", t)
    lay.set(fb, "frame_.randomSeed", 0.37)
    lay.set(fb, "frame_.Light.directionalLightVec", sun.tolist())
    lay.set(fb, "frame_.Light.directionalLightColor", [1.0, 0.98, 0.95])
    lay.set(fb, "frame_.Light.SunDiscIntensity", 1.0)
    lay.set(fb, "frame_.Fog.color", [0.55, 0.65, 0.80])
    lay.set(fb, "frame_.Fog.density", 0.0)
    lay.set(fb, "frame_.Fog.mult", 1.0)
    lay.set(fb, "frame_.Fog.atmo", 1.0)
    lay.set(fb, "frame_.Fog.sky", 1.0)
    return fb


def render(alt=200.0, pitch=35.0, w=480, h=270, t=0.0, sun_deg=38.0,
           out="/tmp/hv/headless/composite.png", clouds=True, atmo=True):
    ctx = vkcore.Ctx(w, h)
    target = vkdraw.Target(ctx)
    view, proj, vp = camera(alt, pitch, w, h)
    sun = np.array([math.cos(math.radians(sun_deg)),
                    -math.sin(math.radians(sun_deg)), 0.0])
    sun /= np.linalg.norm(sun)
    centre = np.array([0.0, -(SEA + alt), 0.0])

    gb = gbuffer.GBuffer(ctx, w, h)
    lin = linear_sampler(ctx)
    verts, idx = scene.uv_sphere(128, 64)
    vb, _, _ = ctx.buffer(verts, vk.VK_BUFFER_USAGE_VERTEX_BUFFER_BIT)
    ib, _, _ = ctx.buffer(idx, vk.VK_BUFFER_USAGE_INDEX_BUFFER_BIT)
    first = True

    # ---------------------------------------------------------- atmosphere
    if atmo:
        avs, _ = compile_stage(scene.SHADER_ROOT,
            scene.SHADER_ROOT + "/Transparent/Atmosphere/AtmosphereVS.hlsl",
            "vs", keep="/tmp/hv/headless/out")
        aps, _ = compile_stage(scene.SHADER_ROOT,
            scene.SHADER_ROOT + "/Transparent/Atmosphere/AtmosphereGBuffer.hlsl",
            "ps", keep="/tmp/hv/headless/out")
        alay = reflect.parse("/tmp/hv/headless/out/AtmosphereGBuffer_ps.spv")
        aworld = np.eye(4); aworld[:3, :3] *= ATMO_R; aworld[3, :3] = centre
        acb = atmosphere.constants(alay["AtmosphereConstants"], SEA, ATMO_R,
                                   centre, aworld @ vp, 1.0, 1e-7)
        afb = fill_frame(alay["Frame"], view, proj, vp, w, h, t, sun)
        lutv, _ = atmosphere.density_lut(ctx, bytes(acb), bytes(afb))
        ab = (draw.Binder(ctx).ubo(0, np.frombuffer(bytes(afb), np.uint8))
              .ubo(1, np.frombuffer(bytes(acb), np.uint8))
              .texture(5, lutv).sampler(2, lin).sampler(0, lin))
        gb.bind(ab)
        apipe = vkdraw.Pipeline(ctx, target, avs, aps, ab.layout_bindings(),
                                vertex_stride=scene.VERTEX_STRIDE,
                                vertex_attrs=[scene.VERTEX_ATTRS[0]],
                                cull=vk.VK_CULL_MODE_NONE, blend="additive",
                                depth_test=False, depth_write=False)
        draw.run(ctx, target, apipe, ab.allocate(apipe.dsl), vbuf=vb, ibuf=ib,
                 count=len(idx), clear=(0.0, 0.0, 0.0, 1.0), load=first)
        first = False

    # -------------------------------------------------------------- clouds
    if clouds:
        cvs, _ = compile_stage(scene.SHADER_ROOT, SPLICED, "vs",
                               keep="/tmp/hv/headless/out")
        cps, _ = compile_stage(scene.SHADER_ROOT, SPLICED, "ps",
                               keep="/tmp/hv/headless/out")
        clay = reflect.parse("/tmp/hv/headless/out/spliced_ps.spv")
        cworld = np.eye(4); cworld[:3, :3] *= SHELL; cworld[3, :3] = centre
        ccb = clay["CloudsConstants"].blank()
        clay["CloudsConstants"].set(ccb, "World", scene.mat_bytes(cworld))
        clay["CloudsConstants"].set(ccb, "ViewProj", scene.mat_bytes(vp))
        clay["CloudsConstants"].set(ccb, "Color", [1.0, 1.0, 1.0, 1.0])
        cfb = fill_frame(clay["Frame"], view, proj, vp, w, h, t, sun)
        cm, _, _, cmips = scene.load_dds(ctx, TEX + "hv_clouds_cm.dds")
        am, _, _, amips = scene.load_dds(ctx, TEX + "hv_clouds_alphamask.dds")
        smp = scene.cloud_sampler(ctx, max(cmips, amips))
        cbnd = (draw.Binder(ctx).ubo(0, np.frombuffer(bytes(cfb), np.uint8))
                .ubo(1, np.frombuffer(bytes(ccb), np.uint8))
                .texture(0, cm).texture(1, am).sampler(0, smp))
        cpipe = vkdraw.Pipeline(ctx, target, cvs, cps, cbnd.layout_bindings(),
                                vertex_stride=scene.VERTEX_STRIDE,
                                vertex_attrs=scene.VERTEX_ATTRS,
                                cull=vk.VK_CULL_MODE_NONE, blend="transparent",
                                depth_test=True, depth_write=False)
        draw.run(ctx, target, cpipe, cbnd.allocate(cpipe.dsl), vbuf=vb, ibuf=ib,
                 count=len(idx), clear=(0.0, 0.0, 0.0, 1.0), load=not first)

    px = target.pixels()
    Image.fromarray((np.clip(px, 0, 1) ** (1 / 2.2) * 255).astype(np.uint8)).save(out)
    print("  alt %6.0f pitch %4.0f -> %s   mean %.4f  max %.3f"
          % (alt, pitch, out, px.mean(), px.max()))
    return px


if __name__ == "__main__":
    a = dict(x.split('=') for x in sys.argv[1:] if '=' in x)
    render(alt=float(a.get('alt', 200)), pitch=float(a.get('pitch', 35)),
           w=int(a.get('w', 480)), h=int(a.get('h', 270)), t=float(a.get('t', 0)),
           out=a.get('out', '/tmp/hv/headless/composite.png'),
           clouds=a.get('clouds', '1') == '1', atmo=a.get('atmo', '1') == '1')
