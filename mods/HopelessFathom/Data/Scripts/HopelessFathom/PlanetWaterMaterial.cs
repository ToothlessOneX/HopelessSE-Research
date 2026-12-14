using System;
using VRage.Utils;

namespace HopelessFathom
{
    /// <summary>
    /// *** THE SEA'S MATERIAL -- A DEFINITION, NOT A RUNTIME CLONE. ***
    ///
    /// REWRITTEN 2026-10-03, and the reason is worth keeping because it nearly shipped wrong.
    ///
    /// The plugin version of this file cloned a stock transparent material at runtime: read
    /// `Square` out of `MyTransparentMaterials`, copy its 20-odd fields into a new
    /// `MyTransparentMaterial`, raise the reflectivity, `AddMaterial` it, and draw with the
    /// clone. That is legal in a PLUGIN, which Harmony-patches the game and has no script
    /// whitelist over it. IT IS NOT LEGAL IN A MOD.
    ///
    /// Measured, not guessed. The ModApi whitelist allows `VRageRender.MyBillboard`,
    /// `MyBillboard/BlendTypeEnum` and `MyTriangleBillboard` BY NAME -- and `VRageRender` is not
    /// an allowed namespace, so those names are the whole of what a mod gets out of it.
    /// `MyTransparentMaterial`, `MyTransparentMaterials` and `MyTransparentMaterialTextureType`
    /// are not in that list, under any target. Thirty-one references to them from this one file
    /// would have failed the in-game compile on every one.
    ///
    /// It compiled perfectly on the desktop, because the desktop compiler has no whitelist. This
    /// is exactly the gap the standing rule names: a green desktop build is not the in-game
    /// compile. What caught it was running every type the built assembly references against the
    /// whitelist decoded out of `MySpaceGameDefaultIlChecker` -- see Sun.cs for that decode.
    ///
    /// THE MOD ROUTE IS BETTER ANYWAY. `Data/TransparentMaterials.sbc` declares the material
    /// before the world loads: no registration race, no field-by-field clone that silently
    /// inherits whatever Keen changes in `Square`, and -- the part that matters for water -- a
    /// TEXTURE slot of its own instead of a stock sprite's. The sea gets its own art, declared
    /// where art belongs.
    ///
    /// WHAT THIS COSTS, stated rather than hidden: reflectivity is no longer live-tunable. The
    /// plugin could raise it with a chat command because it owned the material object. A mod
    /// cannot touch that object at all, so the value is fixed in the SBC. `MyBillboard.Reflectivity`
    /// IS whitelisted, so a per-billboard route exists -- it needs the draw to build billboard
    /// objects instead of calling `AddTriangleBillboard`, which is a change to the draw loop and
    /// not something to bolt on today. Noted as the way back in if the fixed value proves wrong.
    /// </summary>
    public static class PlanetWaterMaterial
    {
        /// <summary>
        /// Must match the SubtypeId in Data/TransparentMaterials.sbc EXACTLY. If they ever
        /// disagree the sea draws with an unresolved material, which the game shows as a
        /// missing-texture surface -- loud, which is what we want from a packaging mistake.
        /// </summary>
        public static readonly string Name = Brand.Prefix + "_Water";

        static MyStringId s_id;
        static bool s_init;
        static bool s_said;

        /// <summary>
        /// Still called `Enabled` so the draw's call sites did not have to change. Off means the
        /// sea draws with the stock `Square`, which is the pre-texture look -- kept as the beside
        /// path, not as a secret default.
        /// </summary>
        public static bool Enabled = true;

        public const string BaseName = "Square";
        static MyStringId s_base;

        public static MyStringId Id
        {
            get
            {
                if (!s_init) Ensure();
                return Enabled ? s_id : s_base;
            }
        }

        /// <summary>
        /// Resolves the two ids once. There is no registration to do and -- honestly -- no way
        /// for a mod to VERIFY the definition loaded, because the only API that could answer is
        /// the prohibited one. The SBC loading is the mod loader's job; if it did not, the sea is
        /// visibly wrong rather than quietly wrong.
        /// </summary>
        public static void Ensure()
        {
            if (s_init) return;
            s_init = true;
            s_id   = MyStringId.GetOrCompute(Name);
            s_base = MyStringId.GetOrCompute(BaseName);
            if (!s_said)
            {
                s_said = true;
                FathomLog.Line("water material: drawing with '" + (Enabled ? Name : BaseName)
                    + "', declared in Data/TransparentMaterials.sbc. A mod cannot read the "
                    + "material table back, so this is the NAME it asked for, not a confirmation "
                    + "that the definition loaded -- if the sea looks untextured, the SBC did not "
                    + "ship or the SubtypeId does not match.");
            }
        }

        /// <summary>
        /// Kept so the chat command still has something to call, and so it says what changed
        /// rather than appearing to work. Reflectivity lives in the SBC now.
        /// </summary>
        public static string Tune(float v)
        {
            return "reflectivity is fixed in Data/TransparentMaterials.sbc at mod load and cannot "
                 + "be changed at runtime by a mod -- the material object is behind a prohibited "
                 + "type. Edit <Reflectivity> on '" + Name + "' and reload the world. (Requested "
                 + v.ToString("0.###") + ".)";
        }

        public static string Report()
        {
            if (!s_init) Ensure();
            return "water material: " + (Enabled ? Name + " (mod definition)" : BaseName + " (stock)")
                 + "; reflectivity and softness are SBC-side.";
        }
    }
}
