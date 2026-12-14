"""
Vulkan device, memory and offscreen targets for the headless harness.

WHY VULKAN AND NOT A PYTHON RENDERER
------------------------------------
Because a Python renderer is a SECOND implementation of the shader, and two
implementations disagree silently. This session already paid for that: the
Python model marched the whole chord through the planet while the real shader
clipped to the cloud slab, so a space view came back empty and looked exactly
like the shader failing. The model was wrong, and three hours went into the
wrong place.

Here the engine's own HLSL is compiled to SPIR-V and executed. There is no
second implementation to drift. What is reproduced instead is the ENGINE'S
PIPELINE STATE - blend, depth, cull, formats, bindings - and every one of
those is read out of the game's IL rather than assumed, because that is the
other half of what makes a frame look the way it does.
"""
import ctypes, os
import numpy as np
import vulkan as vk

os.environ.setdefault("XDG_RUNTIME_DIR", "/tmp/xdg")


class Ctx(object):
    def __init__(self, width=1280, height=720):
        self.w, self.h = width, height
        ai = vk.VkApplicationInfo(pApplicationName="hopeless-headless",
                                  apiVersion=vk.VK_MAKE_VERSION(1, 1, 0))
        # Validation on by default. A harness that silently produces a wrong
        # frame is the exact failure mode this whole thing exists to end.
        layers = []
        if os.environ.get("HV_NOVALIDATE") != "1":
            have = [l.layerName for l in vk.vkEnumerateInstanceLayerProperties()]
            if "VK_LAYER_KHRONOS_validation" in have:
                layers = ["VK_LAYER_KHRONOS_validation"]
        self.instance = vk.vkCreateInstance(
            vk.VkInstanceCreateInfo(pApplicationInfo=ai,
                                    ppEnabledLayerNames=layers), None)
        self.validated = bool(layers)
        self.phys = vk.vkEnumeratePhysicalDevices(self.instance)[0]
        self.props = vk.vkGetPhysicalDeviceProperties(self.phys)
        fams = vk.vkGetPhysicalDeviceQueueFamilyProperties(self.phys)
        self.qfam = next(i for i, f in enumerate(fams)
                         if f.queueFlags & vk.VK_QUEUE_GRAPHICS_BIT)
        qci = vk.VkDeviceQueueCreateInfo(queueFamilyIndex=self.qfam,
                                         queueCount=1, pQueuePriorities=[1.0])
        self.device = vk.vkCreateDevice(
            self.phys, vk.VkDeviceCreateInfo(pQueueCreateInfos=[qci]), None)
        self.queue = vk.vkGetDeviceQueue(self.device, self.qfam, 0)
        self.pool = vk.vkCreateCommandPool(self.device, vk.VkCommandPoolCreateInfo(
            queueFamilyIndex=self.qfam,
            flags=vk.VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT), None)
        self.memprops = vk.vkGetPhysicalDeviceMemoryProperties(self.phys)
        self._trash = []

    # ---- memory -----------------------------------------------------------
    def mem_type(self, bits, want):
        for i in range(self.memprops.memoryTypeCount):
            if (bits & (1 << i)) and (
                    self.memprops.memoryTypes[i].propertyFlags & want) == want:
                return i
        raise RuntimeError("no memory type with flags 0x%x" % want)

    def alloc(self, req, want=vk.VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT
              | vk.VK_MEMORY_PROPERTY_HOST_COHERENT_BIT):
        mem = vk.vkAllocateMemory(self.device, vk.VkMemoryAllocateInfo(
            allocationSize=req.size,
            memoryTypeIndex=self.mem_type(req.memoryTypeBits, want)), None)
        self._trash.append(("mem", mem))
        return mem

    # ---- buffers ----------------------------------------------------------
    def buffer(self, data_or_size, usage):
        if isinstance(data_or_size, (bytes, bytearray, np.ndarray)):
            raw = bytes(data_or_size) if not isinstance(data_or_size, np.ndarray) \
                else data_or_size.tobytes()
            size = max(len(raw), 4)
        else:
            raw, size = None, max(int(data_or_size), 4)
        buf = vk.vkCreateBuffer(self.device, vk.VkBufferCreateInfo(
            size=size, usage=usage,
            sharingMode=vk.VK_SHARING_MODE_EXCLUSIVE), None)
        req = vk.vkGetBufferMemoryRequirements(self.device, buf)
        mem = self.alloc(req)
        vk.vkBindBufferMemory(self.device, buf, mem, 0)
        if raw is not None:
            self.write(mem, raw)
        self._trash.append(("buf", buf))
        return buf, mem, size

    def write(self, mem, raw, offset=0):
        p = vk.vkMapMemory(self.device, mem, 0, len(raw) + offset, 0)
        ctypes.memmove(ctypes.addressof(ctypes.c_char.from_buffer(p)) + offset,
                       raw, len(raw))
        vk.vkUnmapMemory(self.device, mem)

    def read(self, mem, size):
        p = vk.vkMapMemory(self.device, mem, 0, size, 0)
        buf = (ctypes.c_char * size).from_buffer(p)
        out = bytes(buf)
        del buf
        vk.vkUnmapMemory(self.device, mem)
        return out

    # ---- images -----------------------------------------------------------
    def image(self, w, h, fmt, usage, mips=1, layers=1, tiling=None):
        img = vk.vkCreateImage(self.device, vk.VkImageCreateInfo(
            imageType=vk.VK_IMAGE_TYPE_2D, format=fmt,
            extent=vk.VkExtent3D(w, h, 1), mipLevels=mips, arrayLayers=layers,
            samples=vk.VK_SAMPLE_COUNT_1_BIT,
            tiling=tiling if tiling is not None else vk.VK_IMAGE_TILING_OPTIMAL,
            usage=usage, sharingMode=vk.VK_SHARING_MODE_EXCLUSIVE,
            initialLayout=vk.VK_IMAGE_LAYOUT_UNDEFINED), None)
        req = vk.vkGetImageMemoryRequirements(self.device, img)
        mem = self.alloc(req, vk.VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT)
        vk.vkBindImageMemory(self.device, img, mem, 0)
        self._trash.append(("img", img))
        return img, mem

    def view(self, img, fmt, aspect=vk.VK_IMAGE_ASPECT_COLOR_BIT, mips=1):
        v = vk.vkCreateImageView(self.device, vk.VkImageViewCreateInfo(
            image=img, viewType=vk.VK_IMAGE_VIEW_TYPE_2D, format=fmt,
            subresourceRange=vk.VkImageSubresourceRange(aspect, 0, mips, 0, 1)), None)
        self._trash.append(("view", v))
        return v

    # ---- one-shot command buffers ----------------------------------------
    def begin(self):
        cb = vk.vkAllocateCommandBuffers(self.device, vk.VkCommandBufferAllocateInfo(
            commandPool=self.pool, level=vk.VK_COMMAND_BUFFER_LEVEL_PRIMARY,
            commandBufferCount=1))[0]
        vk.vkBeginCommandBuffer(cb, vk.VkCommandBufferBeginInfo(
            flags=vk.VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT))
        return cb

    def submit(self, cb):
        vk.vkEndCommandBuffer(cb)
        vk.vkQueueSubmit(self.queue, 1,
                         [vk.VkSubmitInfo(pCommandBuffers=[cb])], None)
        vk.vkQueueWaitIdle(self.queue)
        vk.vkFreeCommandBuffers(self.device, self.pool, 1, [cb])

    def barrier(self, cb, img, old, new, src_access, dst_access,
                src_stage, dst_stage,
                aspect=vk.VK_IMAGE_ASPECT_COLOR_BIT, mips=1):
        vk.vkCmdPipelineBarrier(
            cb, src_stage, dst_stage, 0, 0, None, 0, None, 1,
            [vk.VkImageMemoryBarrier(
                oldLayout=old, newLayout=new,
                srcAccessMask=src_access, dstAccessMask=dst_access,
                srcQueueFamilyIndex=vk.VK_QUEUE_FAMILY_IGNORED,
                dstQueueFamilyIndex=vk.VK_QUEUE_FAMILY_IGNORED, image=img,
                subresourceRange=vk.VkImageSubresourceRange(aspect, 0, mips, 0, 1))])

    def readback(self, img, w, h, fmt_bytes=8,
                 layout=vk.VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL,
                 src_access=vk.VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT,
                 src_stage=vk.VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT):
        """Copy a colour image to host memory and return raw bytes."""
        buf, mem, size = self.buffer(w * h * fmt_bytes,
                                     vk.VK_BUFFER_USAGE_TRANSFER_DST_BIT)
        cb = self.begin()
        self.barrier(cb, img, layout,
                     vk.VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, src_access,
                     vk.VK_ACCESS_TRANSFER_READ_BIT, src_stage,
                     vk.VK_PIPELINE_STAGE_TRANSFER_BIT)
        vk.vkCmdCopyImageToBuffer(
            cb, img, vk.VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, buf, 1,
            [vk.VkBufferImageCopy(
                bufferOffset=0, bufferRowLength=0, bufferImageHeight=0,
                imageSubresource=vk.VkImageSubresourceLayers(
                    vk.VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1),
                imageOffset=vk.VkOffset3D(0, 0, 0),
                imageExtent=vk.VkExtent3D(w, h, 1))])
        self.submit(cb)
        return self.read(mem, size)
