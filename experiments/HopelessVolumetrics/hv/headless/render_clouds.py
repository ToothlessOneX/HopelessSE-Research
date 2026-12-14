"""Render the cloud pass with the engine's own VS and PS. One frame, one PNG."""
import math, sys, os
import numpy as np
import vulkan as vk
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vkcore, vkdraw, draw, reflect, scene
from compile import compile_stage
from PIL import Image

TEX = "/mnt/user-data/uploads/Roaming--SpaceEngineers/HopelessVolumetrics/textures/"
SPLICED = os.environ.get("HV_SPLICED", "/tmp/spliced.hlsl")

# The planet, and the plugin's own numbers for this airmass.
#
# SLAB_TOP, not CLOUD_TOP: the stack now reaches from the cumulus base to the
# tropopause, so the shell goes above the CIRRUS. Read from the spliced
# defines, because the shader inverts exactly this to recover the ground datum
# and a disagreement here puts every deck at the wrong altitude.
SEA = 60000.0
SHELL_MARGIN = 0.06


def _slab_top(path=None):
    import re
    src = open(path or SPLICED).read()
    m = re.search(r"#define\s+HV_SLAB_HI\s+([0-9.eE+-]+)", src)
    if m:
        return float(m.group(1))
    m = re.search(r"#define\s+HV_CLOUD_TOP\s+([0-9.eE+-]+)", src)
    return float(m.group(1)) if m else 1700.0


SLAB_TOP = _slab_top()
CLOUD_TOP = SLAB_TOP
SHELL = SEA + SLAB_TOP * (1.0 + SHELL_MARGIN)


# The resolution the game actually runs at. Not a quality setting: see below.
GAME_HEIGHT = 1080


# THE SKY BEHIND THE CLOUDS, which was a constant daytime blue whatever the
# sun was doing.
#
# This is a stand-in and says so: the engine draws the atmosphere here, and
# headless/atmosphere.py exists to run that pass but needs precompute LUTs
# that are not wired yet. Until they are, the background follows the SAME
# day/night curve the cloud shader uses on its own lighting - a smoothstep on
# the sun's elevation between HV_NIGHT_LO and HV_NIGHT_HI, which are
# sin(elevation) of -0.10 and +0.10, about six degrees either side of the
# horizon. Using the shader's own curve rather than a second invented one
# means the background and the clouds go dark together, which is the only
# property this needs to have.
#
# The night floor is not zero. A moonless night sky is not black: airglow and
# starlight leave it at a few tens of microcandela, which against full
# daylight is of order 1e-4, and a true zero would make the clouds silhouette
# against nothing.
NIGHT_LO, NIGHT_HI = -0.10, 0.10
DAY_SKY = (0.05, 0.10, 0.22)
NIGHT_SKY_FRACTION = 2.0e-3


def sky_clear(sun_elev_deg):
    import math as _m
    s = _m.sin(_m.radians(sun_elev_deg))
    t = (s - NIGHT_LO) / (NIGHT_HI - NIGHT_LO)
    t = min(max(t, 0.0), 1.0)
    day = t * t * (3.0 - 2.0 * t)                 # the shader's smoothstep
    f = NIGHT_SKY_FRACTION + (1.0 - NIGHT_SKY_FRACTION) * day
    return (DAY_SKY[0] * f, DAY_SKY[1] * f, DAY_SKY[2] * f, 1.0)


def render(cam_alt=200.0, pitch_deg=35.0, w=1920, h=1080, t=0.0,
           out="/tmp/hv/headless/frame.png", cull=vk.VK_CULL_MODE_NONE,
           tonemap=False, lat_deg=90.0, lon_deg=0.0, sun_elev_deg=38.0):
    # THE RENDER RESOLUTION IS A PHYSICAL PARAMETER OF THIS SHADER.
    #
    # The distance level-of-detail is driven by the pixel footprint:
    #     pixAng = 2 / (projection._22 * resolution.y)
    #     detail = saturate(1 - midT * pixAng / (HV_TILE_METRES * 0.08))
    # so rendering small does not give a smaller picture of the same sky. It
    # gives a DIFFERENT sky, with every pixel covering more ground and the
    # detail fading out sooner.
    #
    # Measured at 90 km, same build, same scene, only the resolution changing:
    #     256x144  0.0%   512x288  0.5%   960x540  6.3%   1920x1080  8.8%
    # of the frame brighter than the cleared sky. The first of those was
    # reported as "the planet is nearly invisible from orbit" and sent a whole
    # session after a bug that was not there. Hence the warning, and hence the
    # default being the real resolution rather than a fast one.
    if h < GAME_HEIGHT // 2:
        print("  WARNING: rendering at %dx%d. The distance LOD depends on the"
              % (w, h))
        print("           pixel footprint, so this is a DIFFERENT SKY from the"
              " game's %d-line" % GAME_HEIGHT)
        print("           output, not a smaller picture of it. Distant cloud"
              " will read far too thin.")
    ctx = vkcore.Ctx(w, h)
    target = vkdraw.Target(ctx)                       # R11G11B10, engine LBuffer
    vs, _ = compile_stage(scene.SHADER_ROOT, SPLICED, "vs", keep="/tmp/hv/headless/out")
    ps, _ = compile_stage(scene.SHADER_ROOT, SPLICED, "ps", keep="/tmp/hv/headless/out")
    lay = reflect.parse("/tmp/hv/headless/out/spliced_ps.spv")

    # ---- camera. The engine renders CAMERA-RELATIVE (ViewProjectionAt0), so
    # the camera sits at the origin and the planet is placed relative to it.
    # WHERE ON THE PLANET THE CAMERA IS STANDING, which this harness could not
    # express until now.
    #
    # The centre was hardcoded to [0, -(R+alt), 0], so the point under the
    # camera was always n = +Y, and HvWeather turns that into latitude 90. The
    # harness has therefore rendered EVERY frame at the north pole, where the
    # shipped weather map reads type 0.12 - the stratiform end of its range.
    # The map's whole 0-to-1 spatial structure was invisible to it, and so was
    # anything driven by it.
    #
    # The shader takes the planet centre from the World matrix and samples the
    # map at the WORLD-space radial direction, so the planet cannot be turned
    # by a rotation here: the camera has to be moved around the sphere
    # instead. lat_deg 90 reproduces the old framing exactly - proven by a
    # byte-compare, not by inspection - because at the pole the horizontal
    # reference below resolves to +Z, which is what it was.
    eye = np.array([0.0, 0.0, 0.0])
    pitch = math.radians(pitch_deg)
    la, lo = math.radians(lat_deg), math.radians(lon_deg)
    d = np.array([math.cos(la) * math.cos(lo), math.sin(la),
                  math.cos(la) * math.sin(lo)])          # camera's radial direction
    ref = np.array([0.0, 0.0, 1.0])
    if abs(np.dot(ref, d)) > 0.99:
        ref = np.array([1.0, 0.0, 0.0])
    horiz = ref - np.dot(ref, d) * d                     # local horizontal, "north"
    horiz /= np.linalg.norm(horiz)
    fwd = math.sin(pitch) * d + math.cos(pitch) * horiz
    fwd /= np.linalg.norm(fwd)
    up = d
    if abs(np.dot(fwd, up)) > 0.98:
        up = horiz
    view = scene.look_at_rh(eye, eye + fwd, up)
    proj = scene.perspective_reverse_z(math.radians(70.0), w / float(h), 0.5)
    viewproj = view @ proj

    centre = -d * (SEA + cam_alt)                        # planet centre, camera-relative
    world = np.eye(4, dtype=np.float64)
    world[:3, :3] *= SHELL
    world[3, :3] = centre

    # ---- constants, filled by NAME from the reflected layout
    cc = lay["CloudsConstants"]
    cbuf = cc.blank()
    cc.set(cbuf, "World", scene.mat_bytes(world))
    cc.set(cbuf, "ViewProj", scene.mat_bytes(viewproj))
    # MyCloudRenderer::Render multiplies Settings.Color by the fade and by
    # float4(CloudsIntensityMultiplier x3, alpha). Our payload reads nothing
    # out of Color except W, which must be non-zero or the engine itself
    # skips the layer (IL_375DF).
    cc.set(cbuf, "Color", [1.0, 1.0, 1.0, 1.0])

    fr = lay["Frame"]
    fbuf = fr.blank()
    fr.set(fbuf, "frame_.Environment.view_matrix", scene.mat_bytes(view))
    fr.set(fbuf, "frame_.Environment.projection_matrix", scene.mat_bytes(proj))
    fr.set(fbuf, "frame_.Environment.view_projection_matrix", scene.mat_bytes(viewproj))
    fr.set(fbuf, "frame_.Environment.inv_view_matrix", scene.mat_bytes(np.linalg.inv(view)))
    fr.set(fbuf, "frame_.Environment.inv_proj_matrix", scene.mat_bytes(np.linalg.pinv(proj)))
    fr.set(fbuf, "frame_.Screen.resolution", [float(w), float(h)])
    fr.set(fbuf, "frame_.frameTime", t)
    fr.set(fbuf, "frame_.randomSeed", 0.37)
    # SUN ELEVATION, MEASURED AGAINST THE LOCAL UP, so the harness can render
    # a night.
    #
    # It was pinned at 38 degrees, which is fine for every daylight question
    # and useless for anything that lights the cloud from inside: a flash is
    # invisible against a sunlit deck and obvious against a dark one.
    #
    # And it was built against the WORLD Y axis. That was harmless for as long
    # as the camera was nailed to the north pole, where the local up IS +Y -
    # but the camera can now stand anywhere, and at 16.6 N 164.4 W a sun asked
    # for at 12 degrees BELOW the horizon came out 57 degrees above it. The
    # first night renders were simply daylight, and the mean luminance said so
    # (0.5899 against 0.5973) while I looked for the fault in the tonemap.
    #
    # `d` and `horiz` are the camera's own radial and horizontal directions,
    # built above, so this is the same frame the pitch is measured in.
    # The horizontal reference for the sun is the local EAST rather than the
    # local north, because at the pole east is +X and that is exactly where
    # the old world-space sun sat - so lat_deg 90 renders are unchanged to the
    # byte and every earlier measurement taken there still stands.
    east = np.cross(d, horiz)
    east /= np.linalg.norm(east)
    sunElev = math.radians(sun_elev_deg)
    # Minus east, which is the side the old world-space sun stood on. Checked
    # against the old vector rather than reasoned about: [cos e, -sin e, 0] is
    # the light's direction of TRAVEL, so the sun itself was at -X.
    toSun = math.sin(sunElev) * d - math.cos(sunElev) * east
    toSun /= np.linalg.norm(toSun)
    # directionalLightVec is the direction the light TRAVELS, so it points
    # away from the sun: the shader negates it to get the sun direction.
    sun = -toSun
    sun /= np.linalg.norm(sun)
    fr.set(fbuf, "frame_.Light.directionalLightVec", sun.tolist())
    fr.set(fbuf, "frame_.Light.directionalLightColor", [1.0, 0.98, 0.95])
    fr.set(fbuf, "frame_.Fog.color", [0.55, 0.65, 0.8])
    fr.set(fbuf, "frame_.Fog.density", 0.0)
    fr.set(fbuf, "frame_.Fog.mult", 1.0)

    cm, cw, ch, cmips = scene.load_dds(ctx, TEX + "hv_clouds_cm.dds")
    am, aw, ah, amips = scene.load_dds(ctx, TEX + "hv_clouds_alphamask.dds")
    smp = scene.cloud_sampler(ctx, max(cmips, amips))

    b = (draw.Binder(ctx).ubo(0, np.frombuffer(bytes(fbuf), dtype=np.uint8))
         .ubo(1, np.frombuffer(bytes(cbuf), dtype=np.uint8))
         .texture(0, cm).texture(1, am).sampler(0, smp))

    verts, idx = scene.uv_sphere(128, 64)
    vb, _, _ = ctx.buffer(verts, vk.VK_BUFFER_USAGE_VERTEX_BUFFER_BIT)
    ib, _, _ = ctx.buffer(idx, vk.VK_BUFFER_USAGE_INDEX_BUFFER_BIT)

    # Pipeline state straight out of MyCloudRenderer::Render:
    #   NocullRasterizerState, BlendTransparent, DepthTestReadOnly.
    pipe = vkdraw.Pipeline(ctx, target, vs, ps, b.layout_bindings(),
                           vertex_stride=scene.VERTEX_STRIDE,
                           vertex_attrs=scene.VERTEX_ATTRS,
                           cull=cull, blend="transparent",
                           depth_test=True, depth_write=False)
    ds = b.allocate(pipe.dsl)
    # GPU WORK, measured: the cloud draw alone, timed on the software GPU,
    # best of HV_DRAWS runs (default 3). lavapipe time scales with the work
    # the shader asks for; it is a RATIO between builds, not game milliseconds.
    import time as _time
    best = 1e9
    for _i in range(int(os.environ.get("HV_DRAWS", "3"))):
        _t0 = _time.perf_counter()
        draw.run(ctx, target, pipe, ds, vbuf=vb, ibuf=ib, count=len(idx),
                 clear=sky_clear(sun_elev_deg))
        best = min(best, _time.perf_counter() - _t0)
    print("  GPU WORK: cloud draw %.0f ms on lavapipe (best of %s)"
          % (best * 1000.0, os.environ.get("HV_DRAWS", "3")))

    px = target.pixels()
    # THE ENGINE'S OWN TONEMAP, or a bare gamma curve.
    #
    # The LBuffer is HDR and what reaches a monitor has been through
    # ToneMapFilmic_Hable with a white point, not through x^(1/2.2). The two
    # are very different where it matters here: linear 1.0 comes out at 1.0
    # under gamma and at 0.59 under the engine's curve, so a frame that is
    # being compared against a PHOTOGRAPH - which is tonemapped by definition
    # - has to go through the same operation or the comparison is between two
    # different pipelines.
    if tonemap:
        import post
        img = post.tonemap(np.ascontiguousarray(px[..., :3]))
    else:
        img = np.clip(px, 0, 1) ** (1 / 2.2)
    Image.fromarray((img * 255).astype(np.uint8)).save(out)
    lit = (px.sum(-1) > 0.40).mean()
    print("  cam %.0f m, pitch %.0f deg, t=%.0fs -> %s" % (cam_alt, pitch_deg, t, out))
    print("  pixels brighter than the cleared sky: %.1f%%   mean luminance %.3f"
          % (lit * 100, px.mean()))
    return px


if __name__ == "__main__":
    a = dict(arg.split('=') for arg in sys.argv[1:] if '=' in arg)
    render(cam_alt=float(a.get('alt', 200)), pitch_deg=float(a.get('pitch', 35)),
           w=int(a.get('w', 1920)), h=int(a.get('h', 1080)),
           t=float(a.get('t', 0)), out=a.get('out', '/tmp/hv/headless/frame.png'))
