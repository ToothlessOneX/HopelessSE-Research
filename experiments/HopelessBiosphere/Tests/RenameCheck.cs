// RenameCheck (v0.39.0): the old HopelessSeabed folder moves into HopelessBiosphere with nothing lost, the cfg gets the new name, the
// old-named definition files are deleted, an entry the new folder already has stays behind, and a world's HopelessSeabed_eco.db is renamed.
using System; using System.IO; using System.Reflection;
class RenameCheck { static int fail;
  static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fail++; }
  static int Main(string[] a) {
    var bio = Assembly.LoadFrom(a[0]); var r = bio.GetType("HopelessBiosphere.Rename");
    var move = r.GetMethod("MoveOldFolder", BindingFlags.Static | BindingFlags.NonPublic); var world = r.GetMethod("OldWorldFile", BindingFlags.Static | BindingFlags.NonPublic);
    string root = Path.Combine(Path.GetTempPath(), "renamecheck_" + Guid.NewGuid().ToString("N")), old = Path.Combine(root, "HopelessSeabed"), neu = Path.Combine(root, "HopelessBiosphere");
    Directory.CreateDirectory(Path.Combine(old, "Mod", "Models")); Directory.CreateDirectory(Path.Combine(old, "Mod", "Data")); Directory.CreateDirectory(Path.Combine(old, "eco")); Directory.CreateDirectory(Path.Combine(old, "Data"));
    File.WriteAllText(Path.Combine(old, "HopelessSeabed.cfg"), "kelp.density = 0.5"); File.WriteAllText(Path.Combine(old, "HopelessSeabed.cfg.v16.bak"), "x");
    File.WriteAllText(Path.Combine(old, "Mod", "Models", "HS_Benthos_x_1.mwm"), "model"); File.WriteAllText(Path.Combine(old, "Mod", "Data", "HopelessSeabed_Kelp.sbc"), "old defs");
    File.WriteAllText(Path.Combine(old, "eco", "w_1.db"), "eco"); File.WriteAllText(Path.Combine(old, "Data", "HopelessSeabed_VoxelMaterials.sbc"), "old mats");
    string msg = (string)move.Invoke(null, new object[] { neu }); Console.WriteLine("  " + msg);
    Check(File.ReadAllText(Path.Combine(neu, "HopelessBiosphere.cfg")) == "kelp.density = 0.5", "settings moved and renamed to HopelessBiosphere.cfg");
    Check(File.Exists(Path.Combine(neu, "HopelessBiosphere.cfg.v16.bak")), "cfg backup renamed");
    Check(File.ReadAllText(Path.Combine(neu, "Mod", "Models", "HS_Benthos_x_1.mwm")) == "model", "installed models moved");
    Check(File.ReadAllText(Path.Combine(neu, "eco", "w_1.db")) == "eco", "food-web work files moved");
    Check(!File.Exists(Path.Combine(neu, "Mod", "Data", "HopelessSeabed_Kelp.sbc")) && !File.Exists(Path.Combine(neu, "Data", "HopelessSeabed_VoxelMaterials.sbc")), "old-named definition files deleted");
    Check(!Directory.Exists(old), "old folder removed when empty");
    // second case: the new folder already has a cfg -> the old one stays, nothing is overwritten
    Directory.CreateDirectory(old); File.WriteAllText(Path.Combine(old, "HopelessSeabed.cfg"), "old"); File.WriteAllText(Path.Combine(neu, "HopelessBiosphere.cfg"), "new");
    msg = (string)move.Invoke(null, new object[] { neu }); Console.WriteLine("  " + msg);
    Check(File.ReadAllText(Path.Combine(neu, "HopelessBiosphere.cfg")) == "new" && File.Exists(Path.Combine(old, "HopelessSeabed.cfg")), "an entry the new folder has is not overwritten (the old one stays)");
    // world file
    string w = Path.Combine(root, "World"); Directory.CreateDirectory(w); File.WriteAllText(Path.Combine(w, "HopelessSeabed_eco.db"), "fish"); File.WriteAllText(Path.Combine(w, "HopelessSeabed_eco.db-wal"), "wal");
    string nf = Path.Combine(w, "HopelessBiosphere_eco.db"); world.Invoke(null, new object[] { w, nf });
    Check(File.ReadAllText(nf) == "fish" && File.ReadAllText(nf + "-wal") == "wal" && !File.Exists(Path.Combine(w, "HopelessSeabed_eco.db")), "world food-web copy renamed with its -wal");
    Directory.Delete(root, true);
    Console.WriteLine(fail == 0 ? "RENAME PASS" : "RENAME FAIL"); return fail; } }
