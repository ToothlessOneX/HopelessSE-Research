// Resolve: proves every game member HopelessBiosphere patches or reflects exists with the expected signature (saved test).
using System; using System.Reflection; using HarmonyLib;
using Sandbox.Definitions; using Sandbox.Engine.Voxels.Planet; using VRage.Game;
class Resolve { static int fail;
  static void Ok(string what, object x) { Console.WriteLine((x != null ? "PASS " : "FAIL ") + what); if (x == null) fail++; }
  static int Main() {
    var P = typeof(MyPlanetMaterialProvider);
    Ok("MyDefinitionManager.InitVoxelMaterials()", AccessTools.Method(typeof(MyDefinitionManager), "InitVoxelMaterials", new Type[0]));
    var lvm = AccessTools.Method(typeof(MyDefinitionManager), "LoadVoxelMaterials"); Ok("MyDefinitionManager.LoadVoxelMaterials", lvm);
    Console.WriteLine("LoadVoxelMaterials is " + (lvm.IsStatic ? "static" : "an instance method") + " (the prefix calls it on the manager when it is not static)");
    Ok("MyDefinitionManager.m_definitions", AccessTools.Property(typeof(MyDefinitionManager), "m_definitions"));
    var set = AccessTools.Inner(typeof(MyDefinitionManager), "DefinitionSet");
    Ok("DefinitionSet.m_voxelMaterialsByName", AccessTools.Field(set, "m_voxelMaterialsByName"));
    Ok("MyPlanetMaterialProvider ctor(gen, shape, maps)", AccessTools.Constructor(P, new[] { typeof(MyPlanetGeneratorDefinition), typeof(MyPlanetShapeProvider), typeof(MyCubemap[]) }));
    var B = AccessTools.Inner(P, "PlanetBiome"); var R = AccessTools.Inner(P, "PlanetMaterialRule");
    Ok("PlanetBiome", B); Ok("PlanetMaterialRule", R);
    Ok("m_biomes", AccessTools.Field(P, "m_biomes")); Ok("PlanetBiome.Rules", AccessTools.Field(B, "Rules")); Ok("PlanetBiome.MateriaTree", AccessTools.Field(B, "MateriaTree"));
    Ok("PlanetMaterialRule ctor(rule,int,float)", AccessTools.Constructor(R, new[] { typeof(MyPlanetMaterialPlacementRule), typeof(int), typeof(float) }));
    var ctorParams = AccessTools.Constructor(P, new[] { typeof(MyPlanetGeneratorDefinition), typeof(MyPlanetShapeProvider), typeof(MyCubemap[]) }).GetParameters();
    Console.WriteLine("ctor parameter names: " + string.Join(", ", Array.ConvertAll(ctorParams, p => p.Name)));
    var T = AccessTools.Inner(P, "MaterialSampleParams"); Ok("MaterialSampleParams", T);
    foreach (var f in new[] { "Gravity", "SampledHeight", "Normal" }) Ok("MaterialSampleParams." + f, AccessTools.Field(T, f));
    Ok("GetMaterialForPosition(ref Vector3, float, out byte, bool)", AccessTools.Method(P, "GetMaterialForPosition", new[] { typeof(VRageMath.Vector3).MakeByRefType(), typeof(float), typeof(byte).MakeByRefType(), typeof(bool) }));
    Ok("GetLayeredMaterialForPosition", AccessTools.Method(P, "GetLayeredMaterialForPosition"));
    Ok("PlanetMaterial ctor(def, float)", AccessTools.Constructor(AccessTools.Inner(P, "PlanetMaterial"), new[] { typeof(MyPlanetMaterialDefinition), typeof(float) }));
    Ok("MyPlanets.GetPlanets()", AccessTools.Method(typeof(Sandbox.Game.Entities.Planet.MyPlanets), "GetPlanets"));
    Ok("IMyStorage.NotifyChanged", AccessTools.Method(typeof(VRage.Game.Voxels.IMyStorage), "NotifyChanged"));
    Ok("MyPlanet.Provider", AccessTools.Property(typeof(Sandbox.Game.Entities.MyPlanet), "Provider"));
    Ok("MyPlanetStorageProvider.Material", AccessTools.Property(typeof(MyPlanetStorageProvider), "Material"));
    Ok("MyVoxelBase.GetMaterialAt(ref Vector3D)", AccessTools.Method(typeof(Sandbox.Game.Entities.MyVoxelBase), "GetMaterialAt", new[] { typeof(VRageMath.Vector3D).MakeByRefType() }));
    Ok("MyPlanet.GetClosestSurfacePointGlobal(Vector3D)", AccessTools.Method(typeof(Sandbox.Game.Entities.MyPlanet), "GetClosestSurfacePointGlobal", new[] { typeof(VRageMath.Vector3D) }));
    Ok("MyEntity.Teleport(MatrixD, object, bool)", AccessTools.Method(typeof(VRage.Game.Entity.MyEntity), "Teleport", new[] { typeof(VRageMath.MatrixD), typeof(object), typeof(bool) }));
    Ok("MySession.LocalCharacter", AccessTools.Property(typeof(Sandbox.Game.World.MySession), "LocalCharacter"));
    Ok("MyCharacter.IsSitting", AccessTools.Property(typeof(Sandbox.Game.Entities.Character.MyCharacter), "IsSitting"));
    Ok("IMyUtilities.MessageEntered", typeof(VRage.Game.ModAPI.IMyUtilities).GetEvent("MessageEntered"));
    Ok("MyGamePruningStructure.GetClosestPlanet", AccessTools.Method(typeof(Sandbox.Game.Entities.MyGamePruningStructure), "GetClosestPlanet", new[] { typeof(VRageMath.Vector3D) }));
    // 3D kelp (v0.5.0)
    Ok("MyDefinitionManager.m_modDefinitionSets", AccessTools.Field(typeof(MyDefinitionManager), "m_modDefinitionSets"));
    Ok("MyDefinitionManager+DefinitionSet", AccessTools.Inner(typeof(MyDefinitionManager), "DefinitionSet"));
    Ok("MyModContext.ModId (settable)", AccessTools.Property(typeof(MyModContext), "ModId") != null && AccessTools.Property(typeof(MyModContext), "ModId").GetSetMethod(true) != null ? AccessTools.Property(typeof(MyModContext), "ModId") : null);
    Ok("MyProceduralEnvironmentDefinition.m_ob", AccessTools.Field(typeof(Sandbox.Game.WorldEnvironment.Definitions.MyProceduralEnvironmentDefinition), "m_ob"));
    // the converted ranges must match what the definition loader stores
    var d = new MyPlanetMaterialPlacementRule(); d.Slope = new VRageMath.SerializableRange(15, 60); d.Slope.ConvertToCosine();
    Console.WriteLine("slope 15..60 deg -> cos " + d.Slope.Min.ToString("F4") + ".." + d.Slope.Max.ToString("F4") + " (expect 0.5000..0.9659)");
    if (Math.Abs(d.Slope.Min - 0.5f) > 1e-4 || Math.Abs(d.Slope.Max - 0.9659f) > 1e-4) fail++;
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail; } }
