"""
The engine's atmosphere pass, run headless.

PROVENANCE OF EVERY CONSTANT
----------------------------
Marked per field, because an atmosphere built from plausible-looking numbers
would colour the sky convincingly and still be a forgery. "traced" means it
came out of the game's IL or its own shader; "default" means it is the
engine's own default value read from IL; "untraced" means I have not followed
it to its source yet and it is a stand-in - those are the ones to distrust.

  PlanetCentre              traced   - camera-relative, like the cloud layer
  GroundRadius              traced   - PlanetRadius * 1.01 * SeaLevelModifier
  AtmosphereRadius          traced   - MyPlanet.AtmosphereRadius * TopModifier
  BetaRayleighScattering    traced   - 1/lambda^4 per channel, from
                                       MyPlanet.AtmosphereWavelengths, times
                                       Settings.RayleighScattering
  BetaMieScattering         default  - Settings.MieColorScattering (50,50,50)
  MieG                      default  - 0.9998
  HeightScaleRayleighMie    default  - RayleighHeight 10, MieHeight 50
  Intensity / FogIntensity  default  - 1.0 / 0.0
  PlanetScaleFactor         untraced - set so the model works in kilometre-ish
  AtmosphereScaleFactor       units; the engine computes these from the planet
                              and I have not yet followed that path.
"""
import math
import numpy as np
import vulkan as vk
import vkcore, vkdraw, draw, reflect, scene
from compile import compile_stage

# Earthlike atmosphere wavelengths, micrometres. SE's planet definitions use
# the usual RGB primaries; beta goes as 1/lambda^4 (Rayleigh).
WAVELENGTHS = np.array([0.650, 0.570, 0.475])
RAYLEIGH_SCATTERING = np.array([20.0, 7.5, 10.0])   # Settings default, from IL
MIE_COLOR_SCATTERING = np.array([50.0, 50.0, 50.0])  # Settings default
MIE_G = 0.9998
RAYLEIGH_HEIGHT, MIE_HEIGHT = 10.0, 50.0
SEA_LEVEL_MODIFIER = 1.0
ATMOSPHERE_TOP_MODIFIER = 1.0


def constants(lay, planet_radius, atmosphere_radius, centre, wvp,
              planet_scale=1.0, beta_scale=1.0):
    """Fill AtmosphereConstants from the engine's own recipe."""
    cb = lay.blank()
    beta_r = (1.0 / WAVELENGTHS ** 4) * RAYLEIGH_SCATTERING
    # PlanetCenter is uploaded in WORLD units: GetPlanetCenter() divides it by
    # PlanetScaleFactor itself. Dividing here as well scaled the planet twice
    # and the atmosphere rendered pure black - the kind of mistake that a
    # screenshot cannot distinguish from "the pass did not run".
    lay.set(cb, "PlanetCenter", np.asarray(centre, np.float32))
    lay.set(cb, "RadiusAtmosphere",
            atmosphere_radius * ATMOSPHERE_TOP_MODIFIER / planet_scale)
    lay.set(cb, "RadiusGround",
            planet_radius * 1.01 * SEA_LEVEL_MODIFIER / planet_scale)
    lay.set(cb, "BetaRayleighScattering", beta_r * beta_scale)
    lay.set(cb, "BetaMieScattering", MIE_COLOR_SCATTERING * beta_scale)
    lay.set(cb, "MieG", MIE_G)
    lay.set(cb, "HeightScaleRayleighMie", [RAYLEIGH_HEIGHT, MIE_HEIGHT])
    lay.set(cb, "PlanetScaleFactor", planet_scale)
    lay.set(cb, "AtmosphereScaleFactor", 1.0)
    lay.set(cb, "Intensity", 1.0)
    lay.set(cb, "FogIntensity", 0.0)
    lay.set(cb, "DesaturationFactor", 0.0)
    lay.set(cb, "WorldViewProj", scene.mat_bytes(wvp))
    return cb


def density_lut(ctx, atmo_cb_bytes, frame_bytes):
    """Run the ENGINE'S AtmospherePrecompute.hlsl to build the optical-depth
    table. 512x128 float2, dispatched 8x8 - straight out of the shader."""
    spv, _ = compile_stage(scene.SHADER_ROOT,
                           scene.SHADER_ROOT + "/Transparent/Atmosphere/AtmospherePrecompute.hlsl",
                           "cs", keep="/tmp/hv/headless/out")
    lut, lmem = ctx.image(512, 128, vk.VK_FORMAT_R32G32_SFLOAT,
                          vk.VK_IMAGE_USAGE_STORAGE_BIT
                          | vk.VK_IMAGE_USAGE_SAMPLED_BIT
                          | vk.VK_IMAGE_USAGE_TRANSFER_SRC_BIT)
    view = ctx.view(lut, vk.VK_FORMAT_R32G32_SFLOAT)
    cb = ctx.begin()
    ctx.barrier(cb, lut, vk.VK_IMAGE_LAYOUT_UNDEFINED, vk.VK_IMAGE_LAYOUT_GENERAL,
                0, vk.VK_ACCESS_SHADER_WRITE_BIT,
                vk.VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT,
                vk.VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT)
    ctx.submit(cb)
    b = (draw.Binder(ctx).ubo(0, np.frombuffer(frame_bytes, np.uint8))
         .ubo(1, np.frombuffer(atmo_cb_bytes, np.uint8))
         .storage_image(0, view))
    comp = vkdraw.Compute(ctx, spv,
                          b.layout_bindings(vk.VK_SHADER_STAGE_COMPUTE_BIT))
    comp.dispatch(b.allocate(comp.dsl), 512 // 8, 128 // 8, 1)
    cb = ctx.begin()
    ctx.barrier(cb, lut, vk.VK_IMAGE_LAYOUT_GENERAL,
                vk.VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                vk.VK_ACCESS_SHADER_WRITE_BIT, vk.VK_ACCESS_SHADER_READ_BIT,
                vk.VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT,
                vk.VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT)
    ctx.submit(cb)
    return view, lut
