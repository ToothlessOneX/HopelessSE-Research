"""
Graphics pipelines whose state is the ENGINE'S state.

Every value in PipelineState below was read out of the game's IL, not chosen.
That matters more than it sounds: MyCloudRenderer::Render sets
NocullRasterizerState, which means a sphere's BACK face is rasterised too and
the pixel shader runs twice for every covered pixel, blending twice. No
Python preview would ever have shown that, and nothing in the shader source
hints at it.
"""
import ctypes
import numpy as np
import vulkan as vk

# DXGI -> Vulkan, for the formats the engine actually asks for.
DXGI = {
    10: vk.VK_FORMAT_R16G16B16A16_SFLOAT,       # R16G16B16A16_FLOAT  (HDR_HQ)
    26: vk.VK_FORMAT_B10G11R11_UFLOAT_PACK32,   # R11G11B10_FLOAT     (HDR)
    28: vk.VK_FORMAT_R8G8B8A8_SRGB,             # R8G8B8A8_UNORM_SRGB (LDR)
}

# glslang maps HLSL registers to descriptor bindings. D3D has separate spaces
# for b#/t#/s# and Vulkan does not, so the compile step shifts them apart and
# the harness must use the same shifts.
UBO_SHIFT, TEX_SHIFT, SMP_SHIFT = 0, 100, 200


class Target(object):
    """An offscreen colour target, optionally with depth, matching a GBuffer."""

    def __init__(self, ctx, fmt=vk.VK_FORMAT_B10G11R11_UFLOAT_PACK32, depth=True):
        self.ctx, self.fmt, self.w, self.h = ctx, fmt, ctx.w, ctx.h
        self.color, self.cmem = ctx.image(
            self.w, self.h, fmt,
            vk.VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT
            | vk.VK_IMAGE_USAGE_TRANSFER_SRC_BIT
            | vk.VK_IMAGE_USAGE_SAMPLED_BIT)
        self.cview = ctx.view(self.color, fmt)
        atts = [vk.VkAttachmentDescription(
            format=fmt, samples=vk.VK_SAMPLE_COUNT_1_BIT,
            loadOp=vk.VK_ATTACHMENT_LOAD_OP_CLEAR,
            storeOp=vk.VK_ATTACHMENT_STORE_OP_STORE,
            stencilLoadOp=vk.VK_ATTACHMENT_LOAD_OP_DONT_CARE,
            stencilStoreOp=vk.VK_ATTACHMENT_STORE_OP_DONT_CARE,
            initialLayout=vk.VK_IMAGE_LAYOUT_UNDEFINED,
            finalLayout=vk.VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL)]
        views = [self.cview]
        self.dview = None
        if depth:
            self.dfmt = vk.VK_FORMAT_D32_SFLOAT
            self.depth, self.dmem = ctx.image(
                self.w, self.h, self.dfmt,
                vk.VK_IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT
                | vk.VK_IMAGE_USAGE_SAMPLED_BIT)
            self.dview = ctx.view(self.depth, self.dfmt,
                                  vk.VK_IMAGE_ASPECT_DEPTH_BIT)
            atts.append(vk.VkAttachmentDescription(
                format=self.dfmt, samples=vk.VK_SAMPLE_COUNT_1_BIT,
                loadOp=vk.VK_ATTACHMENT_LOAD_OP_CLEAR,
                storeOp=vk.VK_ATTACHMENT_STORE_OP_STORE,
                stencilLoadOp=vk.VK_ATTACHMENT_LOAD_OP_DONT_CARE,
                stencilStoreOp=vk.VK_ATTACHMENT_STORE_OP_DONT_CARE,
                initialLayout=vk.VK_IMAGE_LAYOUT_UNDEFINED,
                finalLayout=vk.VK_IMAGE_LAYOUT_DEPTH_STENCIL_ATTACHMENT_OPTIMAL))
            views.append(self.dview)
        sub = vk.VkSubpassDescription(
            pipelineBindPoint=vk.VK_PIPELINE_BIND_POINT_GRAPHICS,
            pColorAttachments=[vk.VkAttachmentReference(
                0, vk.VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL)],
            pDepthStencilAttachment=vk.VkAttachmentReference(
                1, vk.VK_IMAGE_LAYOUT_DEPTH_STENCIL_ATTACHMENT_OPTIMAL)
            if depth else None)
        self.rp = vk.vkCreateRenderPass(ctx.device, vk.VkRenderPassCreateInfo(
            pAttachments=atts, pSubpasses=[sub]), None)
        # A second render pass that LOADs instead of clearing, so later passes
        # compose onto earlier ones exactly as the engine's frame graph does.
        atts_load = []
        for a in atts:
            atts_load.append(vk.VkAttachmentDescription(
                format=a.format, samples=a.samples,
                loadOp=vk.VK_ATTACHMENT_LOAD_OP_LOAD,
                storeOp=vk.VK_ATTACHMENT_STORE_OP_STORE,
                stencilLoadOp=vk.VK_ATTACHMENT_LOAD_OP_DONT_CARE,
                stencilStoreOp=vk.VK_ATTACHMENT_STORE_OP_DONT_CARE,
                initialLayout=a.finalLayout, finalLayout=a.finalLayout))
        self.rp_load = vk.vkCreateRenderPass(ctx.device, vk.VkRenderPassCreateInfo(
            pAttachments=atts_load, pSubpasses=[sub]), None)
        self.fb = vk.vkCreateFramebuffer(ctx.device, vk.VkFramebufferCreateInfo(
            renderPass=self.rp, pAttachments=views,
            width=self.w, height=self.h, layers=1), None)

    # Bytes per pixel, per format. This was two inline conditionals that knew
    # about exactly two formats, and asking for a 32-bit float target made the
    # readback copy four times what the staging buffer held - a Vulkan
    # validation error rather than a wrong picture, but only by luck. A format
    # this does not know is refused by name instead of being guessed at.
    BYTES = {
        vk.VK_FORMAT_B10G11R11_UFLOAT_PACK32: 4,
        vk.VK_FORMAT_R8G8B8A8_UNORM: 4,
        vk.VK_FORMAT_B8G8R8A8_UNORM: 4,
        vk.VK_FORMAT_R16G16B16A16_SFLOAT: 8,
        vk.VK_FORMAT_R32G32B32A32_SFLOAT: 16,
    }

    def bytes_per_pixel(self):
        if self.fmt not in Target.BYTES:
            raise KeyError("Target: no byte size known for format %r - add it"
                           " to Target.BYTES rather than letting the readback"
                           " guess" % self.fmt)
        return Target.BYTES[self.fmt]

    def pixels(self, channels=3):
        """Decoded pixels, (h, w, channels).

        channels defaults to 3 because every caller that predates a float
        target wants RGB; a numeric probe asks for 4 and gets the alpha too,
        which is a whole output channel that used to be silently discarded."""
        raw = self.ctx.readback(self.color, self.w, self.h,
                                self.bytes_per_pixel())
        if self.fmt == vk.VK_FORMAT_B10G11R11_UFLOAT_PACK32:
            a = unpack_r11g11b10(raw, self.w, self.h)
            if channels == 4:
                raise ValueError("R11G11B10 has no alpha channel to read")
            return a
        if self.fmt == vk.VK_FORMAT_R32G32B32A32_SFLOAT:
            a = np.frombuffer(raw, dtype=np.float32).reshape(self.h, self.w, 4)
            return a[..., :channels].astype(np.float32)
        if self.fmt == vk.VK_FORMAT_R16G16B16A16_SFLOAT:
            a = np.frombuffer(raw, dtype=np.float16).reshape(self.h, self.w, 4)
            return a[..., :channels].astype(np.float32)
        a = np.frombuffer(raw, dtype=np.uint8).reshape(self.h, self.w, 4)
        return a[..., :channels].astype(np.float32) / 255.0


def unpack_r11g11b10(raw, w, h):
    """The engine's default LBuffer format. 11/11/10 bits, unsigned float,
    no alpha and no sign - which is itself a fact worth knowing, because a
    pass that writes a negative value there gets zero, not a negative."""
    u = np.frombuffer(raw, dtype=np.uint32).reshape(h, w)

    def f(bits, mant, expo_bits):
        e = (bits >> mant) & ((1 << expo_bits) - 1)
        m = bits & ((1 << mant) - 1)
        out = np.where(e == 0, m.astype(np.float32) / (1 << mant) * 2.0 ** -14,
                       (1.0 + m.astype(np.float32) / (1 << mant))
                       * 2.0 ** (e.astype(np.float32) - 15.0))
        return np.where(e == 31, np.float32(65504.0), out)

    r = f(u & 0x7FF, 6, 5)
    g = f((u >> 11) & 0x7FF, 6, 5)
    b = f((u >> 22) & 0x3FF, 5, 5)
    return np.stack([r, g, b], -1).astype(np.float32)


class Pipeline(object):
    def __init__(self, ctx, target, vs_spv, ps_spv, bindings,
                 vertex_stride=0, vertex_attrs=(),
                 cull=vk.VK_CULL_MODE_NONE,
                 blend="transparent", depth_test=True, depth_write=False,
                 topology=vk.VK_PRIMITIVE_TOPOLOGY_TRIANGLE_LIST):
        self.ctx, self.target = ctx, target
        mods = []
        for spv in (vs_spv, ps_spv):
            mods.append(vk.vkCreateShaderModule(ctx.device,
                        vk.VkShaderModuleCreateInfo(codeSize=len(spv), pCode=spv), None))
        self.vs, self.ps = mods
        stages = [
            vk.VkPipelineShaderStageCreateInfo(
                stage=vk.VK_SHADER_STAGE_VERTEX_BIT, module=self.vs, pName="main"),
            vk.VkPipelineShaderStageCreateInfo(
                stage=vk.VK_SHADER_STAGE_FRAGMENT_BIT, module=self.ps, pName="main")]

        self.dsl = vk.vkCreateDescriptorSetLayout(ctx.device,
            vk.VkDescriptorSetLayoutCreateInfo(pBindings=bindings), None) \
            if bindings else vk.vkCreateDescriptorSetLayout(ctx.device,
            vk.VkDescriptorSetLayoutCreateInfo(pBindings=[]), None)
        self.layout = vk.vkCreatePipelineLayout(ctx.device,
            vk.VkPipelineLayoutCreateInfo(pSetLayouts=[self.dsl]), None)

        vi = vk.VkPipelineVertexInputStateCreateInfo(
            pVertexBindingDescriptions=[vk.VkVertexInputBindingDescription(
                0, vertex_stride, vk.VK_VERTEX_INPUT_RATE_VERTEX)]
            if vertex_stride else [],
            pVertexAttributeDescriptions=list(vertex_attrs))
        ia = vk.VkPipelineInputAssemblyStateCreateInfo(topology=topology)
        vp = vk.VkPipelineViewportStateCreateInfo(
            pViewports=[vk.VkViewport(0, 0, float(target.w), float(target.h), 0.0, 1.0)],
            pScissors=[vk.VkRect2D(vk.VkOffset2D(0, 0),
                                   vk.VkExtent2D(target.w, target.h))])
        rs = vk.VkPipelineRasterizationStateCreateInfo(
            polygonMode=vk.VK_POLYGON_MODE_FILL, cullMode=cull,
            frontFace=vk.VK_FRONT_FACE_COUNTER_CLOCKWISE, lineWidth=1.0)
        ms = vk.VkPipelineMultisampleStateCreateInfo(
            rasterizationSamples=vk.VK_SAMPLE_COUNT_1_BIT)
        ds = vk.VkPipelineDepthStencilStateCreateInfo(
            depthTestEnable=vk.VK_TRUE if depth_test else vk.VK_FALSE,
            depthWriteEnable=vk.VK_TRUE if depth_write else vk.VK_FALSE,
            depthCompareOp=vk.VK_COMPARE_OP_GREATER_OR_EQUAL)

        if blend == "transparent":      # MyBlendStateManager::BlendTransparent
            att = vk.VkPipelineColorBlendAttachmentState(
                blendEnable=vk.VK_TRUE,
                srcColorBlendFactor=vk.VK_BLEND_FACTOR_SRC_ALPHA,
                dstColorBlendFactor=vk.VK_BLEND_FACTOR_ONE_MINUS_SRC_ALPHA,
                colorBlendOp=vk.VK_BLEND_OP_ADD,
                srcAlphaBlendFactor=vk.VK_BLEND_FACTOR_ONE,
                dstAlphaBlendFactor=vk.VK_BLEND_FACTOR_ONE_MINUS_SRC_ALPHA,
                alphaBlendOp=vk.VK_BLEND_OP_ADD, colorWriteMask=0xF)
        elif blend == "additive":
            att = vk.VkPipelineColorBlendAttachmentState(
                blendEnable=vk.VK_TRUE,
                srcColorBlendFactor=vk.VK_BLEND_FACTOR_ONE,
                dstColorBlendFactor=vk.VK_BLEND_FACTOR_ONE,
                colorBlendOp=vk.VK_BLEND_OP_ADD,
                srcAlphaBlendFactor=vk.VK_BLEND_FACTOR_ONE,
                dstAlphaBlendFactor=vk.VK_BLEND_FACTOR_ONE,
                alphaBlendOp=vk.VK_BLEND_OP_ADD, colorWriteMask=0xF)
        else:
            att = vk.VkPipelineColorBlendAttachmentState(
                blendEnable=vk.VK_FALSE, colorWriteMask=0xF)
        cb = vk.VkPipelineColorBlendStateCreateInfo(pAttachments=[att])

        self.pipe = vk.vkCreateGraphicsPipelines(ctx.device, None, 1, [
            vk.VkGraphicsPipelineCreateInfo(
                pStages=stages, pVertexInputState=vi, pInputAssemblyState=ia,
                pViewportState=vp, pRasterizationState=rs,
                pMultisampleState=ms, pDepthStencilState=ds,
                pColorBlendState=cb, layout=self.layout,
                renderPass=target.rp, subpass=0)], None)[0]


class Compute(object):
    """A compute pipeline. The engine precomputes its atmosphere optical-depth
    LUT with one (AtmospherePrecompute.hlsl), so the harness runs that same
    shader rather than approximating the table."""

    def __init__(self, ctx, spv, bindings):
        self.ctx = ctx
        self.mod = vk.vkCreateShaderModule(ctx.device, vk.VkShaderModuleCreateInfo(
            codeSize=len(spv), pCode=spv), None)
        self.dsl = vk.vkCreateDescriptorSetLayout(ctx.device,
            vk.VkDescriptorSetLayoutCreateInfo(pBindings=bindings), None)
        self.layout = vk.vkCreatePipelineLayout(ctx.device,
            vk.VkPipelineLayoutCreateInfo(pSetLayouts=[self.dsl]), None)
        # The stage struct is kept on the instance: constructed inline, the
        # binding frees the entry-point string before the driver reads it and
        # the pipeline fails with a garbled name ("eter"). Validation caught
        # it; without validation this would have been a silent wrong result.
        self._name = "main"
        self._stage = vk.VkPipelineShaderStageCreateInfo(
            stage=vk.VK_SHADER_STAGE_COMPUTE_BIT, module=self.mod,
            pName=self._name)
        self._ci = vk.VkComputePipelineCreateInfo(stage=self._stage,
                                                  layout=self.layout)
        self.pipe = vk.vkCreateComputePipelines(ctx.device, None, 1,
                                                [self._ci], None)[0]

    def dispatch(self, ds, gx, gy=1, gz=1):
        cb = self.ctx.begin()
        vk.vkCmdBindPipeline(cb, vk.VK_PIPELINE_BIND_POINT_COMPUTE, self.pipe)
        vk.vkCmdBindDescriptorSets(cb, vk.VK_PIPELINE_BIND_POINT_COMPUTE,
                                   self.layout, 0, 1, [ds], 0, None)
        vk.vkCmdDispatch(cb, gx, gy, gz)
        self.ctx.submit(cb)
