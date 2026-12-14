// ReadSbc: reads voxel material files with the game's own serializer (MyObjectBuilderSerializerKeen), as the game does (saved test).
// Run under .NET 8 (Tests/ReadSbcNet): mono's XmlSerializer cannot build the game's types.
using System; using System.IO; using System.Reflection; using VRage.Game; using VRage.ObjectBuilders; using VRage.ObjectBuilders.Private;
using Medieval.ObjectBuilders.Definitions;
class ReadSbc { static int Main(string[] a) {
  VRage.FileSystem.MyFileSystem.Init("/tmp/sefs/Content", "/tmp/sefs/User", "Mods", null, null);
  VRage.Utils.MyLog.Default = new VRage.Utils.MyLog(false); VRage.Utils.MyLog.Default.Init("readsbc.log", new System.Text.StringBuilder("test"));
  MyObjectBuilderType.RegisterFromAssembly(typeof(MyObjectBuilder_Definitions).Assembly, true);
  VRage.MyXmlSerializerManager.RegisterSerializableBaseType(typeof(MyObjectBuilder_Base));
  VRage.MyXmlSerializerManager.RegisterFromAssembly(typeof(MyObjectBuilder_Base).Assembly);
  VRage.MyXmlSerializerManager.RegisterFromAssembly(typeof(MyObjectBuilder_Definitions).Assembly);
  int fail = 0;
  foreach (var file in a) {
    MyObjectBuilder_Definitions d; bool ok; using (var r = File.OpenRead(file)) {
      var ser = VRage.MyXmlSerializerManager.GetSerializer(typeof(MyObjectBuilder_Definitions));
      var xr = new VRage.MyXmlTextReader(r, new System.Xml.XmlReaderSettings { CheckCharacters = false });
      d = (MyObjectBuilder_Definitions)ser.Deserialize(xr); ok = d != null; }
    if (!ok || d == null || d.VoxelMaterials == null) { Console.WriteLine("FAIL " + file); fail++; continue; }
    Console.WriteLine(Path.GetFileName(file) + ": " + d.VoxelMaterials.Length + " materials");
    foreach (var mb in d.VoxelMaterials) { var m = mb as MyObjectBuilder_Dx11VoxelMaterialDefinition;
      if (m == null) { Console.WriteLine("  not Dx11: " + mb.Id.SubtypeId); continue; }
      Console.WriteLine("  " + m.Id.SubtypeId + "  type " + m.MaterialTypeName + "  cm " + m.ColorMetalXZnY + "  foliage " + (m.FoliageColorTextureArray == null ? 0 : m.FoliageColorTextureArray.Length)
        + "/" + (m.FoliageNormalTextureArray == null ? 0 : m.FoliageNormalTextureArray.Length) + "  density " + m.FoliageDensity + "  scale " + m.FoliageScale + "  damaged " + m.DamagedMaterial); }
  }
  Console.WriteLine(fail == 0 ? "ALL READ" : fail + " FAIL"); return fail; } }
