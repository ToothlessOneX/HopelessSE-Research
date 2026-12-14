"""
The engine's own tonemap, run on an HDR frame.

WHY THIS MATTERS AND IS NOT A COSMETIC STEP. The harness renders the cloud pass
into the engine's LBuffer format and then wrote a PNG from it with a gamma
curve. That is not what a player sees and it is not what a satellite photograph
is: the engine maps HDR to display through ToneMapFilmic_Hable with a white
point and an exposure, and a filmic curve is precisely a thing that changes how
much of a frame reads as WHITE. Comparing a linear render to a photograph and
concluding the clouds are too bright is comparing two different operations.

So this runs Postprocess/Tonemapping/Main.hlsl - the game's file, compiled by
the same path as every other shader here.

WHAT IS TURNED OFF, AND WHY THAT IS HONEST
    bloom       bound as a 1x1 black texture, BloomMult 0. Bloom spreads
                bright pixels into their neighbours; with none bound the curve
                is still the engine's.
    dirt        1x1 white, BloomDirtRatio 1, so the dirt term is identity.
    grain       GrainStrength 0. Grain is noise added per pixel and would make
                a whiteness fraction depend on a random seed.
    eye adapt   AvgLuminance is a 1x1 texture the engine fills from the
                previous frame's histogram. There is no previous frame here,
                so the exposure is SET and stated rather than simulated.
Each is a term that would otherwise be invented, and inventing them is what
this harness exists to avoid.
"""
import os
import numpy as np
import vulkan as vk
import vkcore, vkdraw, draw, reflect
from compile import compile_stage

SHADERS = "/mnt/user-data/uploads/common--SpaceEngineers/Content/Shaders"
MAIN = os.path.join(SHADERS, "Postprocess/Tonemapping/Main.hlsl")

# The engine's own default white point, from MyPostprocessSettings. A tonemap
# curve is defined by where it puts white, so this is not a free parameter.
WHITE_POINT = 11.2


def _texture(ctx, arr, fmt, bpp):
    """A sampled texture from a numpy array, in the layout a shader reads."""
    h, w = arr.shape[0], arr.shape[1]
    img, mem = ctx.image(w, h, fmt,
                         vk.VK_IMAGE_USAGE_TRANSFER_DST_BIT
                         | vk.VK_IMAGE_USAGE_SAMPLED_BIT)
    staging, smem, ssize = ctx.buffer(np.ascontiguousarray(arr).tobytes(),
                                      vk.VK_BUFFER_USAGE_TRANSFER_SRC_BIT)
    cb = ctx.begin()
    ctx.barrier(cb, img, vk.VK_IMAGE_LAYOUT_UNDEFINED,
                vk.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 0,
                vk.VK_ACCESS_TRANSFER_WRITE_BIT,
                vk.VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT,
                vk.VK_PIPELINE_STAGE_TRANSFER_BIT)
    region = vk.VkBufferImageCopy(
        bufferOffset=0, bufferRowLength=0, bufferImageHeight=0,
        imageSubresource=vk.VkImageSubresourceLayers(
            vk.VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1),
        imageOffset=vk.VkOffset3D(0, 0, 0),
        imageExtent=vk.VkExtent3D(w, h, 1))
    vk.vkCmdCopyBufferToImage(cb, staging, img,
                              vk.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
                              1, [region])
    ctx.barrier(cb, img, vk.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
                vk.VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                vk.VK_ACCESS_TRANSFER_WRITE_BIT, vk.VK_ACCESS_SHADER_READ_BIT,
                vk.VK_PIPELINE_STAGE_TRANSFER_BIT,
                vk.VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT)
    ctx.submit(cb)
    return ctx.view(img, fmt)


def luminance_key_value_cendos(avg):
    """LuminanceKeyValueCendos, the one Postprocess/Defines.hlsli actually
    enables (the other two are commented out above it)."""
    krawczyk = 1.03 - 2.0 / (2.0 + np.log10(avg + 1.0))
    simple = 1.0
    t = min(max(avg * 2.0, 0.0), 1.0)
    return krawczyk + (simple - krawczyk) * t


# THE ENGINE'S EYE ADAPTATION IS CLAMPED, and leaving that out is why this
# harness could not render a night.
#
# MyRender11 builds the histogram constants from MyPostprocessSettings and
# passes HistogramMinBrightness = 2^MinEyeAdaptationLogBrightness and
# HistogramMaxBrightness = 2^MaxEyeAdaptationLogBrightness. Read out of the
# game's own IL rather than guessed:
#
#   MinEyeAdaptationLogBrightness  -1   -> 0.5
#   MaxEyeAdaptationLogBrightness   2   -> 4.0
#   HistogramLogMin / LogMax      -4 / 4
#
# So the adapted average luminance cannot leave [0.5, 4.0]. A night scene
# averaging 0.01 adapts to 0.5, not to 0.01, and therefore STAYS DARK.
#
# Without this clamp CalculateExposure is handed the raw average and brightens
# a night frame without limit: asking the harness for a sun 12 degrees below
# the horizon gave mean luminance 0.5968 against daylight's 0.5974, which is
# to say it could not tell night from noon. Every "it looks the same at night"
# measurement taken through this function before today is suspect.
#
# PROVENANCE, stated exactly: the VALUES and their names are traced. The line
# that APPLIES them lives in the histogram compute pass, which is not in
# Content/Shaders and which I have not followed. The clamp is applied here at
# the point CalculateExposure consumes the average, which is where a bound by
# those names has to bite.
MIN_ADAPT_LOG = -1.0     # traced: MyPostprocessSettings.MinEyeAdaptationLogBrightness
MAX_ADAPT_LOG = 2.0      # traced: MyPostprocessSettings.MaxEyeAdaptationLogBrightness
HISTOGRAM_LOG_MIN = -4.0
HISTOGRAM_LOG_MAX = 4.0


def engine_exposure_log2(hdr, luminance_exposure=0.0, clamp_adaptation=True):
    """The exposure the ENGINE would choose for this frame.

    CalculateExposure, from Postprocess/Defines.hlsli, transcribed:

        avg_lum  = max(avgLuminance, 1e-4)
        exposure = log2(max(LuminanceKeyValue(avg_lum) / avg_lum, 1e-4))
                 + frame_.Post.LuminanceExposure

    STATED DIVERGENCE: the engine gets avgLuminance from a reduction pass over
    the previous frame; there is no previous frame here, so the average is
    taken over THIS frame as a log-average, which is the standard definition
    and what a reduction of log luminance produces. The FORMULA above is the
    engine's, unchanged - only the source of its one input differs, and a
    harness that invented the formula too would be a model of the engine
    rather than the engine."""
    lum = 0.2126 * hdr[..., 0] + 0.7152 * hdr[..., 1] + 0.0722 * hdr[..., 2]
    avg = float(np.exp(np.mean(np.log(np.maximum(lum, 1e-5)))))
    avg = max(avg, 1e-4)
    if clamp_adaptation:
        avg = min(max(avg, 2.0 ** MIN_ADAPT_LOG), 2.0 ** MAX_ADAPT_LOG)
    linear = luminance_key_value_cendos(avg) / avg
    return float(np.log2(max(linear, 1e-4))) + luminance_exposure


def tonemap(hdr, exposure_log2=None, white_point=WHITE_POINT):
    """HDR (h, w, 3) float -> display (h, w, 3) float in 0..1.

    exposure_log2 is what the engine's eye adaptation would have written into
    AvgLuminance.g, and get_exposure() is exp2 of it."""
    if exposure_log2 is None:
        exposure_log2 = engine_exposure_log2(hdr)
    h, w = hdr.shape[0], hdr.shape[1]
    if w % 8 or h % 8:
        raise ValueError("the tonemap dispatches 8x8 groups; give it a size "
                         "that is a multiple of 8 rather than letting the "
                         "edge threads fall off the image")

    keep = "/tmp/hv/headless/out"
    spv, log = compile_stage(SHADERS, MAIN, "cs", {"NUMTHREADS": "8"},
                             keep=keep)
    lay = reflect.parse(os.path.join(keep, "Main_cs.spv"))
    ctx = vkcore.Ctx(w, h)

    src = np.zeros((h, w, 4), dtype=np.float32)
    src[..., :3] = hdr
    src_view = _texture(ctx, src, vk.VK_FORMAT_R32G32B32A32_SFLOAT, 16)

    # AvgLuminance: the engine writes log2 exposure into .g of one texel.
    lum = np.array([[[0.0, exposure_log2]]], dtype=np.float32)
    lum_view = _texture(ctx, lum, vk.VK_FORMAT_R32G32_SFLOAT, 8)
    bloom_view = _texture(ctx, np.zeros((1, 1, 4), dtype=np.float32),
                          vk.VK_FORMAT_R32G32B32A32_SFLOAT, 16)
    dirt_view = _texture(ctx, np.ones((1, 1, 1), dtype=np.float32),
                         vk.VK_FORMAT_R32_SFLOAT, 4)

    dst_fmt = vk.VK_FORMAT_R8G8B8A8_UNORM
    dst, dmem = ctx.image(w, h, dst_fmt,
                          vk.VK_IMAGE_USAGE_STORAGE_BIT
                          | vk.VK_IMAGE_USAGE_TRANSFER_SRC_BIT)
    cb = ctx.begin()
    ctx.barrier(cb, dst, vk.VK_IMAGE_LAYOUT_UNDEFINED,
                vk.VK_IMAGE_LAYOUT_GENERAL, 0, vk.VK_ACCESS_SHADER_WRITE_BIT,
                vk.VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT,
                vk.VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT)
    ctx.submit(cb)
    dst_view = ctx.view(dst, dst_fmt)

    smp = vk.vkCreateSampler(ctx.device, vk.VkSamplerCreateInfo(
        magFilter=vk.VK_FILTER_LINEAR, minFilter=vk.VK_FILTER_LINEAR,
        mipmapMode=vk.VK_SAMPLER_MIPMAP_MODE_LINEAR,
        addressModeU=vk.VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE,
        addressModeV=vk.VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE,
        addressModeW=vk.VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE,
        maxLod=0.0), None)

    fr = lay["Frame"]
    fbuf = bytearray(fr.size)
    fr.set(fbuf, "frame_.Screen.resolution", [float(w), float(h)])
    fr.set(fbuf, "frame_.Post.WhitePoint", [white_point])
    # THE COLOUR FILTERS RUN AFTER THE CURVE and they are MULTIPLIERS, so a
    # zeroed Post block does not mean "filters off", it means brightness zero,
    # contrast zero and saturation zero - a matrix that maps every colour in
    # the frame to the same one. The first run of this produced a flat 0.737
    # everywhere and looked like the source texture was unbound. Identity for
    # these is ONE, not zero, and that is the whole lesson: a constant buffer
    # left blank is not a neutral setting, it is an extreme one.
    for name, value in (("frame_.Post.BloomMult", 0.0),
                        ("frame_.Post.BloomDirtRatio", 1.0),
                        ("frame_.Post.GrainStrength", 0.0),
                        ("frame_.Post.GrainAmount", 0.0),
                        ("frame_.Post.GrainSize", 0.0),
                        ("frame_.Post.Contrast", 1.0),
                        ("frame_.Post.Brightness", 1.0),
                        ("frame_.Post.Saturation", 1.0),
                        ("frame_.Post.BrightnessFactorR", 1.0),
                        ("frame_.Post.BrightnessFactorG", 1.0),
                        ("frame_.Post.BrightnessFactorB", 1.0),
                        ("frame_.Post.Vibrance", 0.0),
                        ("frame_.Post.VibranceR", 1.0),
                        ("frame_.Post.VibranceG", 1.0),
                        ("frame_.Post.VibranceB", 1.0),
                        ("frame_.Post.SepiaStrength", 0.0),
                        ("frame_.frameTime", 0.0)):
        try:
            fr.set(fbuf, name, [value])
        except KeyError:
            pass          # a field this build does not have

    b = (draw.Binder(ctx)
         # Common.hlsli: #define FRAME_SLOT 0
         .ubo(0, np.frombuffer(bytes(fbuf), dtype=np.uint8))
         .texture(0, src_view).texture(1, lum_view)
         .texture(2, bloom_view).texture(3, dirt_view)
         .sampler(0, smp).storage_image(0, dst_view))
    pipe = vkdraw.Compute(ctx, spv,
                          b.layout_bindings(vk.VK_SHADER_STAGE_COMPUTE_BIT))
    pipe.dispatch(b.allocate(pipe.dsl), w // 8, h // 8)

    raw = ctx.readback(dst, w, h, 4, layout=vk.VK_IMAGE_LAYOUT_GENERAL)
    out = np.frombuffer(raw, dtype=np.uint8).reshape(h, w, 4)
    return out[..., :3].astype(np.float32) / 255.0
