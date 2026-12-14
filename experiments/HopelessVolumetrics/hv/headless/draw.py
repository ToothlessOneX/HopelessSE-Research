"""Record and submit a draw, with descriptors bound the way D3D bound them."""
import ctypes
import numpy as np
import vulkan as vk


class Binder(object):
    """Builds a descriptor set from HLSL register numbers."""

    def __init__(self, ctx):
        self.ctx = ctx
        self.ubos = {}      # b# -> (buffer, size)
        self.textures = {}  # t# -> (view, layout)
        self.samplers = {}  # s# -> sampler
        self.images = {}    # u# -> storage image view

    def ubo(self, reg, data):
        raw = data.tobytes() if isinstance(data, np.ndarray) else bytes(data)
        buf, mem, size = self.ctx.buffer(raw, vk.VK_BUFFER_USAGE_UNIFORM_BUFFER_BIT)
        self.ubos[reg] = (buf, size)
        return self

    def texture(self, reg, view):
        self.textures[reg] = view
        return self

    def sampler(self, reg, smp):
        self.samplers[reg] = smp
        return self

    def storage_image(self, reg, view):
        self.images[reg] = view
        return self

    def layout_bindings(self, stages=vk.VK_SHADER_STAGE_ALL_GRAPHICS):
        out = []
        for r in sorted(self.ubos):
            out.append(vk.VkDescriptorSetLayoutBinding(
                binding=0 + r, descriptorType=vk.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER,
                descriptorCount=1, stageFlags=stages))
        for r in sorted(self.textures):
            out.append(vk.VkDescriptorSetLayoutBinding(
                binding=100 + r, descriptorType=vk.VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE,
                descriptorCount=1, stageFlags=stages))
        for r in sorted(self.samplers):
            out.append(vk.VkDescriptorSetLayoutBinding(
                binding=200 + r, descriptorType=vk.VK_DESCRIPTOR_TYPE_SAMPLER,
                descriptorCount=1, stageFlags=stages))
        for r in sorted(self.images):
            out.append(vk.VkDescriptorSetLayoutBinding(
                binding=400 + r, descriptorType=vk.VK_DESCRIPTOR_TYPE_STORAGE_IMAGE,
                descriptorCount=1, stageFlags=stages))
        return out

    def allocate(self, dsl):
        sizes = []
        if self.ubos:
            sizes.append(vk.VkDescriptorPoolSize(
                vk.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, len(self.ubos)))
        if self.textures:
            sizes.append(vk.VkDescriptorPoolSize(
                vk.VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE, len(self.textures)))
        if self.samplers:
            sizes.append(vk.VkDescriptorPoolSize(
                vk.VK_DESCRIPTOR_TYPE_SAMPLER, len(self.samplers)))
        if self.images:
            sizes.append(vk.VkDescriptorPoolSize(
                vk.VK_DESCRIPTOR_TYPE_STORAGE_IMAGE, len(self.images)))
        if not sizes:
            sizes = [vk.VkDescriptorPoolSize(vk.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, 1)]
        pool = vk.vkCreateDescriptorPool(self.ctx.device, vk.VkDescriptorPoolCreateInfo(
            maxSets=1, pPoolSizes=sizes), None)
        ds = vk.vkAllocateDescriptorSets(self.ctx.device,
            vk.VkDescriptorSetAllocateInfo(descriptorPool=pool, pSetLayouts=[dsl]))[0]
        writes = []
        for r, (buf, size) in self.ubos.items():
            writes.append(vk.VkWriteDescriptorSet(
                dstSet=ds, dstBinding=0 + r, descriptorCount=1,
                descriptorType=vk.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER,
                pBufferInfo=[vk.VkDescriptorBufferInfo(buf, 0, size)]))
        for r, view in self.textures.items():
            writes.append(vk.VkWriteDescriptorSet(
                dstSet=ds, dstBinding=100 + r, descriptorCount=1,
                descriptorType=vk.VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE,
                pImageInfo=[vk.VkDescriptorImageInfo(
                    None, view, vk.VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL)]))
        for r, smp in self.samplers.items():
            writes.append(vk.VkWriteDescriptorSet(
                dstSet=ds, dstBinding=200 + r, descriptorCount=1,
                descriptorType=vk.VK_DESCRIPTOR_TYPE_SAMPLER,
                pImageInfo=[vk.VkDescriptorImageInfo(smp, None, 0)]))
        for r, view in self.images.items():
            writes.append(vk.VkWriteDescriptorSet(
                dstSet=ds, dstBinding=400 + r, descriptorCount=1,
                descriptorType=vk.VK_DESCRIPTOR_TYPE_STORAGE_IMAGE,
                pImageInfo=[vk.VkDescriptorImageInfo(
                    None, view, vk.VK_IMAGE_LAYOUT_GENERAL)]))
        if writes:
            vk.vkUpdateDescriptorSets(self.ctx.device, len(writes), writes, 0, None)
        return ds


def run(ctx, target, pipeline, ds=None, vbuf=None, ibuf=None, count=3,
        clear=(0.0, 0.0, 0.0, 0.0), clear_depth=0.0, load=True):
    # load=False keeps what an earlier pass wrote, so passes compose the way
    # the engine's frame graph composes them instead of each clearing.
    cb = ctx.begin()
    clears = [vk.VkClearValue(color=vk.VkClearColorValue(float32=list(clear)))]
    if target.dview is not None:
        clears.append(vk.VkClearValue(
            depthStencil=vk.VkClearDepthStencilValue(clear_depth, 0)))
    vk.vkCmdBeginRenderPass(cb, vk.VkRenderPassBeginInfo(
        renderPass=target.rp if load else target.rp_load, framebuffer=target.fb,
        renderArea=vk.VkRect2D(vk.VkOffset2D(0, 0),
                               vk.VkExtent2D(target.w, target.h)),
        pClearValues=clears), vk.VK_SUBPASS_CONTENTS_INLINE)
    vk.vkCmdBindPipeline(cb, vk.VK_PIPELINE_BIND_POINT_GRAPHICS, pipeline.pipe)
    if ds is not None:
        vk.vkCmdBindDescriptorSets(cb, vk.VK_PIPELINE_BIND_POINT_GRAPHICS,
                                   pipeline.layout, 0, 1, [ds], 0, None)
    if vbuf is not None:
        vk.vkCmdBindVertexBuffers(cb, 0, 1, [vbuf], [0])
    if ibuf is not None:
        vk.vkCmdBindIndexBuffer(cb, ibuf, 0, vk.VK_INDEX_TYPE_UINT32)
        vk.vkCmdDrawIndexed(cb, count, 1, 0, 0, 0)
    else:
        vk.vkCmdDraw(cb, count, 1, 0, 0)
    vk.vkCmdEndRenderPass(cb)
    ctx.submit(cb)
