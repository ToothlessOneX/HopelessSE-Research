"""
A frame of the game's planet view, rendered by the game's own shaders.

Everything here that could have been invented is instead taken from the
engine: the constant-buffer layouts come from the compiled SPIR-V, the
pipeline state from MyCloudRenderer::Render, the render-target format from
MyGBuffer::get_LBufferFormat, and the matrix packing from a calibration that
is re-run rather than remembered.

Harness-side choices that are NOT the engine's, listed so they are never
mistaken for measurements:
  - The proxy sphere is generated here as a UV sphere with float32 vertex
    attributes. The engine streams a packed .mwm model. This changes vertex
    precision only; no pixel depends on it.
  - Vertex attributes sit in one buffer; the engine uses two. The shader
    cannot tell.
"""
import ctypes, math, os, struct
import numpy as np
import vulkan as vk

import vkcore, vkdraw, draw, reflect
from compile import compile_stage

SHADER_ROOT = "/mnt/user-data/uploads/common--SpaceEngineers/Content/Shaders"


# ---------------------------------------------------------------- geometry
def uv_sphere(seg=96, rings=48):
    """Unit sphere. positionLocal is (xyz, w) and the engine's VS computes
    xyz*w, so w carries the model scale and is 1 for a unit model."""
    v, idx = [], []
    for r in range(rings + 1):
        th = math.pi * r / rings
        for s in range(seg + 1):
            ph = 2.0 * math.pi * s / seg
            x = math.sin(th) * math.cos(ph)
            y = math.cos(th)
            z = math.sin(th) * math.sin(ph)
            v.append((x, y, z, 1.0,            # positionLocal
                      0, 0,                     # normal (uint2, unused by us)
                      x, y, z, 1.0,             # tangent4
                      s / seg, r / rings))      # uv
    for r in range(rings):
        for s in range(seg):
            a = r * (seg + 1) + s
            b = a + seg + 1
            idx += [a, b, a + 1, a + 1, b, b + 1]
    arr = np.array(v, dtype=np.float32)
    # normal is a uint2; reinterpret those two slots as raw uint bits of 0
    return arr, np.array(idx, dtype=np.uint32)


VERTEX_STRIDE = 12 * 4
VERTEX_ATTRS = [
    vk.VkVertexInputAttributeDescription(0, 0, vk.VK_FORMAT_R32G32B32A32_SFLOAT, 0),
    vk.VkVertexInputAttributeDescription(1, 0, vk.VK_FORMAT_R32G32_UINT, 16),
    vk.VkVertexInputAttributeDescription(2, 0, vk.VK_FORMAT_R32G32B32A32_SFLOAT, 24),
    vk.VkVertexInputAttributeDescription(3, 0, vk.VK_FORMAT_R32G32_SFLOAT, 40),
]


# ---------------------------------------------------------------- matrices
def look_at_rh(eye, target, up):
    f = target - eye; f /= np.linalg.norm(f)
    s = np.cross(f, up); s /= np.linalg.norm(s)
    u = np.cross(s, f)
    m = np.eye(4, dtype=np.float64)
    m[0, :3], m[1, :3], m[2, :3] = s, u, -f
    m[3, :3] = [-np.dot(s, eye), -np.dot(u, eye), np.dot(f, eye)]
    return m


def perspective_reverse_z(fov_y, aspect, near, far=1.0e6):
    """Reverse-Z with a FINITE far plane. The depth state compares GREATER and
    depth clears to 0, so near maps to 1 and far to 0.

    The far plane is not cosmetic. With an infinite far plane _33 is zero, and
    the engine's own compute_depth() is proj._43 / (depth + proj._33) - so a
    sky pixel at depth 0 linearises to 5e35 and every pass that works from the
    reconstructed world position gets a position astronomically far away. The
    atmosphere rendered pure black because of it."""
    t = 1.0 / math.tan(fov_y * 0.5)
    m = np.zeros((4, 4), dtype=np.float64)
    m[0, 0] = t / aspect
    m[1, 1] = t
    m[2, 2] = near / (far - near)
    m[2, 3] = -1.0
    m[3, 2] = far * near / (far - near)
    return m


def mat_bytes(m):
    """The engine transposes before upload; the calibration in
    calib/matrix.hlsl shows the shader then reads it exactly as the game's
    shader does. So transpose, flatten, done."""
    return np.ascontiguousarray(np.asarray(m, dtype=np.float32).T).ravel()


# ---------------------------------------------------------------- textures
def load_dds(ctx, path):
    raw = open(path, 'rb').read()
    h = struct.unpack('<7I', raw[4:32])
    height, width, mips = h[2], h[3], max(h[6], 1)
    fourcc = raw[84:88]
    if fourcc != b'DX10':
        raise RuntimeError("only DX10-header DDS supported: " + path)
    dxgi = struct.unpack('<I', raw[128:132])[0]
    fmt = {35: (vk.VK_FORMAT_R16G16_UNORM, 4),
           10: (vk.VK_FORMAT_R16G16B16A16_SFLOAT, 8),
           28: (vk.VK_FORMAT_R8G8B8A8_SRGB, 4)}[dxgi]
    vkfmt, bpp = fmt
    img, mem = ctx.image(width, height, vkfmt,
                         vk.VK_IMAGE_USAGE_TRANSFER_DST_BIT
                         | vk.VK_IMAGE_USAGE_SAMPLED_BIT, mips=mips)
    data = raw[148:]
    staging, smem, ssize = ctx.buffer(data, vk.VK_BUFFER_USAGE_TRANSFER_SRC_BIT)
    cb = ctx.begin()
    ctx.barrier(cb, img, vk.VK_IMAGE_LAYOUT_UNDEFINED,
                vk.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 0,
                vk.VK_ACCESS_TRANSFER_WRITE_BIT,
                vk.VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT,
                vk.VK_PIPELINE_STAGE_TRANSFER_BIT, mips=mips)
    regions, off, w, hh = [], 0, width, height
    for level in range(mips):
        regions.append(vk.VkBufferImageCopy(
            bufferOffset=off, bufferRowLength=0, bufferImageHeight=0,
            imageSubresource=vk.VkImageSubresourceLayers(
                vk.VK_IMAGE_ASPECT_COLOR_BIT, level, 0, 1),
            imageOffset=vk.VkOffset3D(0, 0, 0),
            imageExtent=vk.VkExtent3D(w, hh, 1)))
        off += w * hh * bpp
        w = max(1, w // 2); hh = max(1, hh // 2)
    vk.vkCmdCopyBufferToImage(cb, staging, img,
                              vk.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
                              len(regions), regions)
    ctx.barrier(cb, img, vk.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
                vk.VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                vk.VK_ACCESS_TRANSFER_WRITE_BIT, vk.VK_ACCESS_SHADER_READ_BIT,
                vk.VK_PIPELINE_STAGE_TRANSFER_BIT,
                vk.VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT, mips=mips)
    ctx.submit(cb)
    return ctx.view(img, vkfmt, mips=mips), width, height, mips


def cloud_sampler(ctx, mips):
    """MySamplerStateManager::CloudSampler - linear, wrapping, full mip range."""
    return vk.vkCreateSampler(ctx.device, vk.VkSamplerCreateInfo(
        magFilter=vk.VK_FILTER_LINEAR, minFilter=vk.VK_FILTER_LINEAR,
        mipmapMode=vk.VK_SAMPLER_MIPMAP_MODE_LINEAR,
        addressModeU=vk.VK_SAMPLER_ADDRESS_MODE_REPEAT,
        addressModeV=vk.VK_SAMPLER_ADDRESS_MODE_REPEAT,
        addressModeW=vk.VK_SAMPLER_ADDRESS_MODE_REPEAT,
        maxLod=float(mips), maxAnisotropy=1.0), None)
