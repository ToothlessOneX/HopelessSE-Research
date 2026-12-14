// MAPTEXTURES, AS A MOD: THE SHADED GLOBE IS THE ONE THING THAT CANNOT CROSS.
//
// WHAT THE PLUGIN VERSION DID. A text surface script draws sprites, and a TEXTURE sprite names
// an LCD texture DEFINITION, never an image -- so a globe rendered at runtime had nowhere to go.
// The plugin got around that by injecting an in-memory bitmap into the engine's own generated
// texture table (MyRenderProxy.CreateGeneratedTexture / ResetGeneratedTexture), which
// MyFileTextureManager.GetTexture then returns for a sprite that names it. That whole chain was
// read out of the 1.210 IL before a line of it was written, and it works.
//
// WHY IT STOPS HERE. `MyRenderProxy` is plugin-only. The standing rule is that the Mod API is the
// whole budget: if a feature needs MyRenderProxy, HarmonyLib, System.IO or MySession.Static, it is
// not a feature, it is a prototype. There is no mod-side route to a generated texture -- confirmed
// in the record ("generated textures and video" are listed as what cannot cross) and consistent
// with VRageRender.MyTransparentMaterial* not being whitelisted either.
//
// WHY THIS COSTS ALMOST NOTHING. The map was already written to work without it. In
// MapScript.Planet.cs:
//
//     bool shaded = !m_opt.GlobeContour && MapTextures.Available;
//     if (g != null && shaded) PumpGlobe(g, side);     // the MyRenderProxy path
//     ...
//     else FlatChart(f, g, off, mapW, h, fg, bg);      // ordinary sprites
//
// `Available` false means `shaded` is false, `PumpGlobe` is never reached, and `FlatChart` draws
// the body as a contour chart out of plain MySprite calls -- which is how v2's existing map has
// always drawn. So the galaxy view, the system view, discovery, the body panels and every bit of
// navigation survive intact. What is lost is the shaded 3D globe, and only that.
//
// KEPT AS A STUB RATHER THAN DELETED, deliberately. MapIcons and MapScript.Planet both call into
// this class; a stub keeps those call sites honest and keeps the plugin's version diffable against
// it. If a mod-legal route to a runtime texture is ever found, this is the one file that changes.
//
// RULE THIS FOLLOWS: an optional sub-path must never be able to kill the feature. Upload() returns
// false rather than throwing, so a caller that ignores the return value still renders.

using System;

namespace HopelessGalaxies.Map
{
    /// <summary>
    /// Mod-side stub. Always unavailable; every method is a safe no-op.
    /// See the header for why, and for what is lost.
    /// </summary>
    public static class MapTextures
    {
        /// <summary>
        /// Always false in a mod. The caller falls back to FlatChart, which is mod-legal.
        /// Not a setting: there is no mod-side generated-texture API to turn on.
        /// </summary>
        public static bool Available { get { return false; } }

        /// <summary>A name is still handed out, so call sites keep their shape.</summary>
        public static string NameFor(long blockId, int surfaceHash)
        {
            return "HopelessMapGlobe_" + blockId.ToString() + "_" + surfaceHash.ToString();
        }

        /// <summary>
        /// Refuses, without throwing. A caller that does not check the result still draws,
        /// because m_texLive stays false and the shaded branch is unreachable anyway.
        /// </summary>
        public static bool Upload(string name, int size, byte[] rgba)
        {
            return false;
        }

        /// <summary>Nothing was ever created, so nothing is released.</summary>
        public static void Release(string name) { }

        /// <summary>Session end. Nothing to forget.</summary>
        public static void Forget() { }
    }
}
