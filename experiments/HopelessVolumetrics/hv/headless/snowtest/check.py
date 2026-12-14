"""
HvGroundSnow, executed on the GPU and MEASURED.

The shipping .hlsli goes in unmodified; the numbers that come out are the
numbers the engine's terrain shader will use. The point is that this cannot
drift from what ships: there is one copy of the function and this runs it.
"""
import os, sys, numpy as np, vulkan as vk
sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
import vkcore, vkdraw, draw
from compile import compile_stage

HERE = os.path.dirname(os.path.abspath(__file__))
# The function under test is the SHIPPING one, included straight out of
# shaders/. A copy here would be a second copy of the thing this is meant to
# be checking, which is the exact failure mode the harness exists to avoid.
SHADERS = os.path.join(os.path.dirname(os.path.dirname(HERE)), "shaders")
N = 64
_p = _f = 0


def ok(label, cond, detail=""):
    global _p, _f
    if cond: _p += 1
    else: _f += 1
    print(("  PASS" if cond else "  FAIL") + "  " + label
          + ("   " + detail if detail else ""))


def sweep(max_depth_m, max_slope_deg, density, albedo):
    """Returns an (N, N, 4) array: [slope, depth] -> coverage, albedo, gloss, blend."""
    vs, _ = compile_stage(SHADERS, os.path.join(HERE, "probe.hlsl"), "vs")
    ps, _ = compile_stage(SHADERS, os.path.join(HERE, "probe.hlsl"), "ps")
    c = vkcore.Ctx(N, N)
    t = vkdraw.Target(c, fmt=vk.VK_FORMAT_R32G32B32A32_SFLOAT, depth=False)
    b = draw.Binder(c).ubo(1, np.array([max_depth_m, max_slope_deg, density,
                                        albedo], dtype=np.float32))
    vb, _, _ = c.buffer(np.array([[-1, -1, 0, 1], [3, -1, 0, 1], [-1, 3, 0, 1]],
                                 np.float32), vk.VK_BUFFER_USAGE_VERTEX_BUFFER_BIT)
    attrs = [vk.VkVertexInputAttributeDescription(0, 0,
             vk.VK_FORMAT_R32G32B32A32_SFLOAT, 0)]
    p = vkdraw.Pipeline(c, t, vs, ps, b.layout_bindings(), vertex_stride=16,
                        vertex_attrs=attrs, blend='none', depth_test=False)
    draw.run(c, t, p, b.allocate(p.dsl), vbuf=vb, count=3)
    return np.array(t.pixels(4), dtype=np.float64).reshape(N, N, 4)


print("GROUND SNOW  the shipping shader function, run on the GPU")

# Depth 0..200 mm across, slope 0..90 degrees down, settled pack, fresh albedo.
a = sweep(0.200, 90.0, 300.0, 0.80)
depth_mm = (np.arange(N) + 0.5) / N * 200.0
slope_deg = (np.arange(N) + 0.5) / N * 90.0
flat = a[0]                                   # the flattest row

# ---- coverage against depth ------------------------------------------------
cov = flat[:, 0]
ok("the function compiles and runs, and coverage rises with depth",
   np.all(np.diff(cov) > 0),
   "%d samples, monotonic from %.3f to %.3f" % (N, cov[0], cov[-1]))

# The relation is f = d/(d+d0): at d = d0 it must be exactly a half. That is
# the whole claim of the form, so it is worth checking against the constant
# rather than against a picture.
d0 = 0.020
i = int(np.argmin(np.abs(depth_mm - d0 * 1000.0)))
ok("AND AT THE ROUGHNESS DEPTH IT IS EXACTLY HALF COVERED, which is what"
   " d/(d+d0) means and what makes d0 a measurable property of the ground",
   abs(cov[i] - 0.5) < 0.02,
   "at %.1f mm the coverage is %.4f, against the 20 mm roughness length"
   % (depth_mm[i], cov[i]))

thin = cov[int(np.argmin(np.abs(depth_mm - 5.0)))]
deep = cov[int(np.argmin(np.abs(depth_mm - 150.0)))]
ok("a dusting is patchy and a drift is solid - no step, which is what makes"
   " game snow look like a decal switching on",
   0.1 < thin < 0.3 and deep > 0.85,
   "5 mm covers %.0f per cent, 150 mm covers %.0f per cent"
   % (thin * 100, deep * 100))

# ---- slope ------------------------------------------------------------------
deep_col = a[:, -1, 0]                        # deepest snow, every slope
held = slope_deg[deep_col > 0.5]
gone = slope_deg[deep_col <= 0.001]
ok("SNOW STAYS ON A ROOF AND NOT ON A CLIFF, tapering over the measured angle"
   " of repose rather than vanishing at a threshold",
   held.max() > 40.0 and held.max() < 62.0 and gone.min() < 70.0,
   "half-covered up to %.0f degrees, bare from %.0f; settled snow's measured"
   " repose is 45 to 55" % (held.max(), gone.min()))
ok("and it is a taper, not a cliff - several degrees of partial cover",
   np.sum((deep_col > 0.05) & (deep_col < 0.95)) >= 6,
   "%d of %d slope samples are partly covered"
   % (int(np.sum((deep_col > 0.05) & (deep_col < 0.95))), N))

# ---- density moves the repose band -----------------------------------------
powder = sweep(0.200, 90.0, 80.0, 0.85)[:, -1, 0]
spring = sweep(0.200, 90.0, 500.0, 0.50)[:, -1, 0]
p_edge = slope_deg[powder > 0.5].max()
s_edge = slope_deg[spring > 0.5].max()
ok("a dense spring pack holds a steeper slope than fresh powder, from the"
   " density already in the pack's state rather than a second constant",
   s_edge > p_edge + 1.0,
   "powder at 80 kg/m3 holds to %.0f degrees, settled at 500 holds to %.0f"
   % (p_edge, s_edge))

# ---- the albedo is the pack's, not a colour chosen here ---------------------
ok("the albedo shown is the one the snowpack computed - old snow goes grey on"
   " screen for the same reason it melts faster",
   abs(a[0, -1, 1] - 0.80) < 1e-5 and abs(spring[0] - spring[0]) < 1e-9
   and abs(sweep(0.2, 90.0, 300.0, 0.45)[0, -1, 1] - 0.45) < 1e-5,
   "asked for 0.80 and 0.45, got %.4f and %.4f"
   % (a[0, -1, 1], sweep(0.2, 90.0, 300.0, 0.45)[0, -1, 1]))

# ---- nothing out of range ---------------------------------------------------
bad = (a[..., 0] < -1e-6) | (a[..., 0] > 1.0 + 1e-6)
ok("coverage never leaves 0..1 anywhere in the sweep, including straight down",
   not bad.any(), "%d of %d samples in range" % (a[..., 0].size - int(bad.sum()),
                                                a[..., 0].size))
# Zero depth, probed directly: the sweep's own columns start at a pixel centre
# and so never reach exactly zero - 1.6 mm of snow correctly shows 7 per cent
# coverage, which is a trace being faintly visible and not a bug.
zero = sweep(0.0, 90.0, 300.0, 0.80)
ok("and ZERO depth is exactly bare, at every slope - no snow is drawn where"
   " the pack says there is none",
   float(np.abs(zero[..., 0]).max()) == 0.0,
   "every one of %d samples at zero depth reads exactly 0.0; the thinnest"
   " column of the 200 mm sweep is 1.6 mm and correctly shows %.0f per cent,"
   " a trace being faintly visible"
   % (zero[..., 0].size, float(a[:, 0, 0].max()) * 100))

print()
print(("ALL %d GROUND-SNOW CHECKS PASSED" % _p) if _f == 0
      else "%d passed, %d FAILED" % (_p, _f))
sys.exit(0 if _f == 0 else 1)
