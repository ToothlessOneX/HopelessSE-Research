// FishPackCheck: runs the plugin's real FishPack.Run on a scratch folder holding Mod\HS_Fish.pack, then checks every file it wrote is
// byte-equal to the source Mod tree, the pack is removed, and a second run (no pack) does nothing. Then a damaged pack (one byte
// flipped inside an entry's data) must be reported bad and kept. (saved test)
// usage: MONO_PATH=/home/claude/gamebin mono FishPackCheck.exe <pack> <source Mod dir> <scratch dir>
using System; using System.IO; using System.Linq; using System.Reflection;
class FishPackCheck { static int Main(string[] a) {
  string pack = a[0], src = a[1], scr = a[2]; int fail = 0;
  var fp = typeof(HopelessBiosphere.Plugin).Assembly.GetType("HopelessBiosphere.FishPack"); var F = BindingFlags.Static | BindingFlags.NonPublic;
  Action run = () => fp.GetMethod("Run", F).Invoke(null, new object[] { scr });
  Func<string, int> get = n => (int)fp.GetField(n, F).GetValue(null);
  Action<string, int> set = (n, v) => fp.GetField(n, F).SetValue(null, v);
  if (Directory.Exists(scr)) Directory.Delete(scr, true); Directory.CreateDirectory(Path.Combine(scr, "Mod"));
  File.Copy(pack, Path.Combine(scr, "Mod", "HS_Fish.pack"));
  run(); Console.WriteLine("run 1: wrote " + get("Wrote") + ", kept " + get("Kept") + ", bad " + get("Bad"));
  var files = Directory.GetFiles(Path.Combine(src, "Models"), "HS_Fish_*.mwm").OrderBy(x => x, StringComparer.Ordinal).Concat(Directory.GetFiles(Path.Combine(src, "Textures", "Fish"), "*.dds").OrderBy(x => x, StringComparer.Ordinal)).ToArray();   // the pack's order
  int same = 0; foreach (var f in files) { string rel = f.Substring(src.Length).TrimStart('/'); string g = Path.Combine(scr, "Mod", rel);
    if (File.Exists(g) && File.ReadAllBytes(g).SequenceEqual(File.ReadAllBytes(f))) same++; else { if (fail < 5) Console.WriteLine("  DIFFERS " + rel); fail++; } }
  Console.WriteLine((same == files.Length ? "PASS" : "FAIL") + " " + same + " of " + files.Length + " files byte-equal to the source");
  bool gone = !File.Exists(Path.Combine(scr, "Mod", "HS_Fish.pack")); Console.WriteLine((gone ? "PASS" : "FAIL") + " pack removed after a clean run"); if (!gone) fail++;
  set("Wrote", 0); set("Kept", 0); run(); bool idle = get("Wrote") == 0 && get("Kept") == 0; Console.WriteLine((idle ? "PASS" : "FAIL") + " second run with no pack does nothing"); if (!idle) fail++;
  // damaged pack: flip one byte near the end (inside the last entry's data); with the files already in place every OTHER entry is kept
  var b = File.ReadAllBytes(pack); b[b.Length - 10] ^= 0xFF; File.Delete(Path.Combine(scr, "Mod", "Textures", "Fish", Path.GetFileName(files.Last())));
  File.WriteAllBytes(Path.Combine(scr, "Mod", "HS_Fish.pack"), b); set("Wrote", 0); set("Kept", 0); set("Bad", 0); run();
  bool caught = get("Bad") == 1 && File.Exists(Path.Combine(scr, "Mod", "HS_Fish.pack"));
  Console.WriteLine((caught ? "PASS" : "FAIL") + " damaged entry reported (bad " + get("Bad") + ", kept " + get("Kept") + ") and pack kept"); if (!caught) fail++;
  Console.WriteLine(fail == 0 ? "FISH PACK PASS" : "FISH PACK FAIL"); return fail; } }
