// The swap: inside the game's MyPlanetMaterialProvider.GetMaterialForPosition, right after it picks the surface material for a
// point (GetLayeredMaterialForPosition), a transpiler calls Swap with plain values from the sample. Under Water's water the
// surface material becomes ours; the game's own layer-depth and subsurface rules then apply unchanged.
// Runs on the game's voxel worker threads: no allocation, no locks, no game calls.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using HopelessBiosphere.Core;
using Sandbox.Definitions;
using Sandbox.Engine.Voxels.Planet;
using Sandbox.Game.Entities;
using VRage.Game;
using VRageMath;

namespace HopelessBiosphere
{
    [HarmonyPatch(typeof(MyPlanetMaterialProvider), "GetMaterialForPosition",
        new[] { typeof(Vector3), typeof(float), typeof(byte), typeof(bool) },
        new[] { ArgumentType.Ref, ArgumentType.Normal, ArgumentType.Out, ArgumentType.Normal })]
    static class SeabedSwap
    {
        internal static bool Patched;
        internal static long Swaps, Asks, KelpTooWarmOrCold, IceShores; internal static readonly long[] ByKind = new long[30];   // = Names.Length (a literal: static fields initialise in text order, Names comes later)                        // probes (read by the status line), updated without locks: approximate
        static readonly Type TP = typeof(MyPlanetMaterialProvider);
        internal static readonly Type TParams = AccessTools.Inner(TP, "MaterialSampleParams");
        internal static readonly Type TMat = AccessTools.Inner(TP, "PlanetMaterial");
        internal static readonly MethodInfo Layered = AccessTools.Method(TP, "GetLayeredMaterialForPosition");
        static readonly ConstructorInfo CMat = AccessTools.Constructor(TMat, new[] { typeof(MyPlanetMaterialDefinition), typeof(float) });

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
        {
            bool done; var r = InsertAfterLayered(code, new CodeInstruction(OpCodes.Ldarg_0), AccessTools.Method(typeof(SeabedSwap), "Swap"), out done);
            Patched = done; return r;
        }

        /// <summary>mat = the game's surface material for the point; up = unit direction from the planet centre ("Gravity" in the
        /// game's sample); ground = the game's SampledHeight (m over the shape radius; made a radius below); cosSlope = the ground normal's Z.</summary>
        public static object Swap(object mat, MyPlanetMaterialProvider provider, Vector3 up, float ground, float cosSlope)
        {
            var views = WaterLink.Views;
            WaterView v = null;
            for (int i = 0; i < views.Length; i++) if (views[i].Provider == provider) { v = views[i]; break; }
            if (v == null) { NoView++; if (_env) EnvNoView++; return mat; }   // v0.22.1: tree/item placement before the seabed is on for this planet (needs the rescan)
            if (mat == null) return mat;
            Asks++;
            var d = new Vector3D(up.X, up.Y, up.Z);
            double level;
            ground += v.ShapeRadius;                       // 'ground' arrives as SampledHeight: metres over the shape's radius, not from the centre
            var kind = Kind(v, d, ground, cosSlope, out level);
            if (v.Said == 0 && !double.IsNaN(level) && System.Threading.Interlocked.Exchange(ref v.Said, 1) == 0)
                Plugin.Log("probe " + v.Name + ": first submerged sample: shape radius " + v.ShapeRadius.ToString("F1") + " + height " + (ground - v.ShapeRadius).ToString("F1") + " = ground " + ground.ToString("F1")
                    + " m; water level " + level.ToString("F1") + " m; depth " + (level - ground).ToString("F1") + " m; cos slope " + cosSlope.ToString("F2") + " -> " + kind);
            if (kind == SeabedKind.None)
            {
                if (double.IsNaN(level)) { NoneDry++; if (v.Land != null) return LandSwap.Apply(v.Land, mat, d, ground, cosSlope); }
                else if (level - ground <= 0) { NoneAbove++; if (v.Land != null) return LandSwap.Apply(v.Land, mat, d, ground, cosSlope); }
                else { SubmergedVanilla++; if (_env) EnvSubmergedVanilla++; if (v.SeaKind == WaterKind.Other && !double.IsNaN(v.Sea) && v.Ocean(d)) NoneOtherLiquid++; }   // under water and still vanilla (methane seas by design)
                return mat;
            }
            int idx = Index(kind, (float)(level - ground));
            var ours = kind == SeabedKind.None ? null : v.Mat[idx];
            if (ours == null) { NoMaterial++; return mat; }
            Swaps++; ByKind[idx]++;
            return ours;
        }

        /// <summary>The plan for one place: the water above it (sea, else lake), the depth, the slope, and the kelp temperature.
        /// Pure lookups, no allocation; used by the swap (worker threads) and by /seabed goto (game thread).</summary>
        internal static SeabedKind Kind(WaterView v, Vector3D d, double ground, float cosSlope, out double level)
        {
            double surfM; WaterKind w;
            if (!double.IsNaN(v.Sea) && v.Ocean(d)) { level = v.Sea; w = v.SeaKind; surfM = v.SeaSurfM; }
            else if (!double.IsNaN(v.Sea) && ground > v.Sea - Plugin.Settings.BeachBottom && ground < v.Sea + Plugin.Settings.BeachTop && v.OceanNear != null && v.OceanNear(d))
            { level = v.Sea; w = v.SeaKind; surfM = v.SeaSurfM; }               // the sea's shore just outside its mask (cheap height test first)
            else
            {
                int L = v.LakeAt(d);
                if (L < 0 || L >= v.LakeLevel.Length) { level = double.NaN; return SeabedKind.None; }
                level = v.LakeLevel[L]; w = v.LakeKind[L]; surfM = v.LakeSurfM[L];
            }
            float depth = (float)(level - ground);
            var kind = Plugin.Plan.Classify(w, depth, cosSlope);
            // v0.38.0 (owner 2026-11-02: "we need to stop modifying ice within this plugin"): the ice shore band (HS_IceShore ground and its
            // boulder items on the shores of water that freezes every winter) is no longer given. Ice belongs to Hopeless Water / Hopeless Hydro,
            // so the two plugins never work on the same frozen shore. The material stays defined (never chosen) so saved voxels keep their index.
            if (v.Climate != null && w == WaterKind.SaltSea && Plugin.Plan.CoralBand(depth, cosSlope))
            {
                double mean, day;                                               // coral reef: the reef rock band in warm water
                if (v.Climate(d, surfM, out mean, out day) && Plugin.Plan.CoralWater(mean)) return SeabedKind.CoralReef;
            }
            if (kind == SeabedKind.Kelp && v.Climate != null)
            {
                double mean, day;
                if (v.Climate(d, surfM, out mean, out day) && !Plugin.Plan.KelpWater(mean)) { KelpTooWarmOrCold++; return SeabedKind.SubtidalRock; }   // v0.21: bare subtidal rock (was vanilla)
            }
            return kind;
        }

        static readonly HashSet<string> _missingSaid = new HashSet<string>();
        /// <summary>Probe for the environment path (ComputeCombinedMaterialAndSurface): its sample's Gravity points DOWN (the game negates
        /// it before the call, measured from the IL), so up = -down here.</summary>
        public static object SwapEnv(object mat, MyPlanetStorageProvider storage, Vector3 down, float ground, float cosSlope)
        {
            EnvAsks++; _env = true;
            try { return Swap(mat, storage.Material, -down, ground, cosSlope); } finally { _env = false; }
        }
        internal static long EnvAsks, SubmergedVanilla, EnvSubmergedVanilla, NoneDry, NoneAbove, NoneOtherLiquid, NoMaterial, NoView, EnvNoView;
        [ThreadStatic] static bool _env;

        /// <summary>Inserts a call right after the game's GetLayeredMaterialForPosition call in 'code'. 'loadProvider' pushes the provider argument.</summary>
        internal static List<CodeInstruction> InsertAfterLayered(IEnumerable<CodeInstruction> code, CodeInstruction loadProvider, MethodInfo swap, out bool done)
        {
            var list = new List<CodeInstruction>(code); done = false;
            for (int i = 0; i < list.Count; i++)
            {
                if (!((list[i].opcode == OpCodes.Call || list[i].opcode == OpCodes.Callvirt) && list[i].operand as MethodInfo == Layered)) continue;
                object local = null;
                for (int j = i - 1; j >= 0 && j >= i - 8; j--)
                    if ((list[j].opcode == OpCodes.Ldloca_S || list[j].opcode == OpCodes.Ldloca) && list[j].operand is LocalBuilder lb && lb.LocalType == TParams) { local = list[j].operand; break; }
                if (local == null) { Plugin.Log("transpiler: sample local not found in " + swap.Name + "; not patched"); return list; }
                list.InsertRange(i + 1, new List<CodeInstruction>
                {
                    loadProvider,
                    new CodeInstruction(OpCodes.Ldloca_S, local), new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(TParams, "Gravity")),
                    new CodeInstruction(OpCodes.Ldloca_S, local), new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(TParams, "SampledHeight")),
                    new CodeInstruction(OpCodes.Ldloca_S, local), new CodeInstruction(OpCodes.Ldflda, AccessTools.Field(TParams, "Normal")),
                    new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(Vector3), "Z")),
                    new CodeInstruction(OpCodes.Call, swap),
                    new CodeInstruction(OpCodes.Castclass, TMat),
                });
                done = true; return list;
            }
            Plugin.Log("transpiler: GetLayeredMaterialForPosition call not found for " + swap.Name + "; not patched");
            return list;
        }

        internal static readonly string[] Names = { null, "HS_Seagrass", "HS_KelpReef", "HS_SeabedSand", "HS_LakeBed", "HS_KelpReefMid", "HS_KelpReefDeep", "HS_Beach", "HS_Shingle", "HS_SaltMarsh", "HS_SaltMarshLow", "HS_IceShore", "HS_CoralReef", "HS_DeepOoze",
            "HS_CoralReefMid", "HS_CoralReefDeep", "HS_KelpCanopy06", "HS_KelpCanopy08", "HS_KelpCanopy10", "HS_KelpCanopy12", "HS_KelpCanopy14", "HS_KelpCanopy16", "HS_KelpCanopy18", "HS_KelpCanopy20", "HS_KelpCanopy22", "HS_KelpCanopy24", "HS_KelpCanopy26", "HS_KelpCanopy28", "HS_SubtidalRock", "HS_LakeRock" };
        /// <summary>Material index for a plan kind: the kelp depth band (2, 5, 6) and the marsh band (9 high, 10 low) are materials of their own.</summary>
        internal static int Index(SeabedKind kind, float depth)
        {
            if (kind == SeabedKind.Kelp) { int b = Plugin.Plan.KelpBand(depth); return b == 0 ? 2 : b == 1 ? 5 : b == 14 ? 6 : 14 + b; }   // 2 low, 5 band 4-6 m, 16..27 bands 6-30 m, 6 park
            if (kind == SeabedKind.CoralReef) { int z = Plugin.Plan.CoralZone(depth); return z == 0 ? 12 : z == 1 ? 14 : 15; }
            if (kind == SeabedKind.SaltMarsh) return Plugin.Plan.MarshLow(depth) ? 10 : 9;
            return (int)kind;
        }
        /// <summary>Game thread: our PlanetMaterial for each kind, made the way the game makes a rule's material (2 m layer).</summary>
        internal static object[] MaterialsFor(MyPlanet planet)
        {
            var r = new object[Names.Length];
            float minLayer = planet.Generator != null ? planet.Generator.MinimumSurfaceLayerDepth : 0;
            for (int i = 1; i < Names.Length; i++)
            {
                if (MyDefinitionManager.Static.GetVoxelMaterialDefinition(Names[i]) == null) { if (_missingSaid.Add(Names[i])) Plugin.Log("material " + Names[i] + " missing; that kind stays vanilla"); continue; }
                var def = new MyPlanetMaterialDefinition { Material = Names[i], MaxDepth = 2 };
                r[i] = CMat.Invoke(new object[] { def, minLayer });
            }
            return r;
        }
    }
}

namespace HopelessBiosphere
{
    /// <summary>The environment's surface sample (trees, bushes and any items placed by voxel material) gets our material too.</summary>
    [HarmonyLib.HarmonyPatch(typeof(Sandbox.Engine.Voxels.Planet.MyPlanetStorageProvider), "ComputeCombinedMaterialAndSurface")]
    static class SeabedSwapEnv
    {
        internal static bool Patched;
        static System.Collections.Generic.IEnumerable<HarmonyLib.CodeInstruction> Transpiler(System.Collections.Generic.IEnumerable<HarmonyLib.CodeInstruction> code)
        {
            bool done; var r = SeabedSwap.InsertAfterLayered(code, new HarmonyLib.CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_0), HarmonyLib.AccessTools.Method(typeof(SeabedSwap), "SwapEnv"), out done);
            Patched = done; return r;
        }
    }
}
