"""A season of snow on a hillside: the shipping shader function, fed the
shipping snowpack at eight elevations. A still cannot show a snow line moving,
so this is a GIF."""
import os, sys, numpy as np, vulkan as vk
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
import vkcore, vkdraw, draw
from compile import compile_stage

HERE = os.path.dirname(os.path.abspath(__file__))
# The function under test is the SHIPPING one, included straight out of
# shaders/. A copy here would be a second copy of the thing this is meant to
# be checking, which is the exact failure mode the harness exists to avoid.
SHADERS = os.path.join(os.path.dirname(os.path.dirname(HERE)), "shaders")
W = H = 192

days = []
for line in sys.stdin:
    line = line.strip()
    if not line or line.startswith('#'):
        continue
    f = [float(x) for x in line.split()]
    days.append(f)       # day, 8 depths (mm), density, albedo
print("%d days of pack read from the model, 8 elevations each" % len(days))

vs, _ = compile_stage(SHADERS, os.path.join(HERE, "hill.hlsl"), "vs")
ps, _ = compile_stage(SHADERS, os.path.join(HERE, "hill.hlsl"), "ps")
c = vkcore.Ctx(W, H)
t = vkdraw.Target(c, fmt=vk.VK_FORMAT_R32G32B32A32_SFLOAT, depth=False)
vb, _, _ = c.buffer(np.array([[-1, -1, 0, 1], [3, -1, 0, 1], [-1, 3, 0, 1]],
                             np.float32), vk.VK_BUFFER_USAGE_VERTEX_BUFFER_BIT)
attrs = [vk.VkVertexInputAttributeDescription(0, 0,
         vk.VK_FORMAT_R32G32B32A32_SFLOAT, 0)]

frames = []
for row in days:
    depths_m = [d / 1000.0 for d in row[1:9]]
    density, albedo = row[9], row[10]
    payload = np.array(depths_m + [density, albedo, row[0], 0.0],
                       dtype=np.float32)
    b = draw.Binder(c).ubo(1, payload)
    p = vkdraw.Pipeline(c, t, vs, ps, b.layout_bindings(), vertex_stride=16,
                        vertex_attrs=attrs, blend='none', depth_test=False)
    draw.run(c, t, p, b.allocate(p.dsl), vbuf=vb, count=3)
    px = np.array(t.pixels(3), dtype=np.float32)
    img = np.clip(px, 0, 1) ** (1 / 2.2)
    frames.append(Image.fromarray((img * 255).astype(np.uint8)))

out = os.path.join(HERE, "season.gif")
# No frame de-duplication: every day is a frame, so the pace of the thaw is
# the model's pace and not the optimiser's.
frames[0].save(out, save_all=True, append_images=frames[1:], duration=80,
               loop=0, optimize=False, disposal=1)
print("wrote %s  (%d frames)" % (out, len(frames)))
