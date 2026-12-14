"""
The engine's GBuffer, as the atmosphere pass expects to read it.

GBuffer.hlsli binds DepthBuffer(t0), Gbuffer0..2(t1..t3), Stencil(t4) and
AOTexture(t12). The atmosphere pass calls read_gbuffer() for every pixel, so
all six must exist and be readable even for a sky-only frame - a missing bind
is not a blank sky, it is undefined behaviour.

For a sky frame the depth buffer is cleared to the reverse-Z far value (0),
which read_gbuffer turns into "nothing in front of the sky".
"""
import numpy as np
import vulkan as vk


class GBuffer(object):
    def __init__(self, ctx, w, h):
        self.ctx, self.w, self.h = ctx, w, h
        self.views = {}
        specs = {0: (vk.VK_FORMAT_R32_SFLOAT, 4),       # DepthBuffer  (float)
                 1: (vk.VK_FORMAT_R8G8B8A8_UNORM, 4),   # Gbuffer0
                 2: (vk.VK_FORMAT_R8G8B8A8_UNORM, 4),   # Gbuffer1
                 3: (vk.VK_FORMAT_R8G8B8A8_UNORM, 4),   # Gbuffer2
                 4: (vk.VK_FORMAT_R32G32_UINT, 8),      # Stencil (uint2)
                 12: (vk.VK_FORMAT_R32_SFLOAT, 4)}      # AOTexture
        for reg, (fmt, bpp) in specs.items():
            img, mem = ctx.image(w, h, fmt,
                                 vk.VK_IMAGE_USAGE_SAMPLED_BIT
                                 | vk.VK_IMAGE_USAGE_TRANSFER_DST_BIT)
            data = np.zeros(w * h * bpp, dtype=np.uint8)
            if reg == 12:                       # ambient occlusion: unoccluded
                data = np.ones((h, w), dtype=np.float32).view(np.uint8).ravel()
            buf, bmem, _ = ctx.buffer(data.tobytes(),
                                      vk.VK_BUFFER_USAGE_TRANSFER_SRC_BIT)
            cb = ctx.begin()
            ctx.barrier(cb, img, vk.VK_IMAGE_LAYOUT_UNDEFINED,
                        vk.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 0,
                        vk.VK_ACCESS_TRANSFER_WRITE_BIT,
                        vk.VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT,
                        vk.VK_PIPELINE_STAGE_TRANSFER_BIT)
            vk.vkCmdCopyBufferToImage(cb, buf, img,
                vk.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1,
                [vk.VkBufferImageCopy(
                    bufferOffset=0, bufferRowLength=0, bufferImageHeight=0,
                    imageSubresource=vk.VkImageSubresourceLayers(
                        vk.VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1),
                    imageOffset=vk.VkOffset3D(0, 0, 0),
                    imageExtent=vk.VkExtent3D(w, h, 1))])
            ctx.barrier(cb, img, vk.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
                        vk.VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                        vk.VK_ACCESS_TRANSFER_WRITE_BIT,
                        vk.VK_ACCESS_SHADER_READ_BIT,
                        vk.VK_PIPELINE_STAGE_TRANSFER_BIT,
                        vk.VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT)
            ctx.submit(cb)
            self.views[reg] = ctx.view(img, fmt)

    def bind(self, binder):
        for reg, view in self.views.items():
            binder.texture(reg, view)
        return binder
