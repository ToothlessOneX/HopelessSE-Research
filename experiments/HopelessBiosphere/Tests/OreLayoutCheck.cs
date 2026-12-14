// OreLayoutCheck (v0.40.0): the packed ore layout (Mod/Ore/EarthLike.hbore) reads back, its faces equal tools/ore_layout.py's output, Keen's
// faces hash to the stored Keen hashes (so the plugin will recognise the game's own map), and the rules hold on the packed map:
// every ore keeps Keen's deposit amount within 1 %, ice is unchanged, and Keen's map is not ours (the layout really moved ores).
// usage: mono OreLayoutCheck.exe <HopelessBiosphere.dll> <EarthLike.hbore> <dir with keen0..5.raw, ours0..5.raw>
using System; using System.IO; using System.Reflection;
class OreLayoutCheck { static int fail;
  static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fail++; }
  static int Main(string[] a) {
    var t = Assembly.LoadFrom(a[0]).GetType("HopelessBiosphere.OreLayout"); const BindingFlags F = BindingFlags.Static | BindingFlags.NonPublic;
    var read = t.GetMethod("Read", F); var hash = t.GetMethod("Hash", F, null, new[] { typeof(byte[]), typeof(int) }, null);
    var args = new object[] { a[1], 0, null, null }; var faces = (byte[][])read.Invoke(null, args); int res = (int)args[1]; var hk = (ulong[])args[2]; var ho = (ulong[])args[3];
    Check(faces.Length == 6 && res == 2048, "file reads back: 6 faces of " + res + " px");
    int same = 0, keenOk = 0, iceSame = 0; long[] k = new long[256], o = new long[256];
    for (int f = 0; f < 6; f++) {
      var keen = File.ReadAllBytes(Path.Combine(a[2], "keen" + f + ".raw")); var ours = File.ReadAllBytes(Path.Combine(a[2], "ours" + f + ".raw"));
      bool eq = ours.Length == faces[f].Length; for (int i = 0; eq && i < ours.Length; i++) if (ours[i] != faces[f][i]) eq = false; if (eq) same++;
      if ((ulong)hash.Invoke(null, new object[] { keen, res }) == hk[f]) keenOk++;
      foreach (var b in keen) k[b]++; foreach (var b in faces[f]) o[b]++;
      bool ice = true; for (int i = 0; i < keen.Length; i++) { bool ki = keen[i] >= 132 && keen[i] <= 152 && keen[i] % 4 == 0; if (ki && faces[f][i] != keen[i]) { ice = false; break; } } if (ice) iceSame++;
    }
    Check(same == 6, "faces equal ore_layout.py's output (" + same + "/6)");
    Check(keenOk == 6, "Keen's faces hash to the stored Keen hashes (" + keenOk + "/6): the plugin recognises the game's map");
    Check(iceSame == 6, "ice deposits unchanged on every face (" + iceSame + "/6)");
    long moved = 0; for (int v = 0; v < 255; v++) moved += Math.Abs(k[v] - o[v]);
    // per ore family (OreMappings of EarthLike: value -> ore), amounts within 1 %
    var fam = new System.Collections.Generic.Dictionary<string, int[]> { { "Cobalt", new[] { 72, 76, 80, 84, 88, 92, 156, 160, 164 } }, { "Gold", new[] { 168, 172, 176, 180, 184, 188 } }, { "Iron", new[] { 200, 1, 4, 8, 12, 16, 20 } }, { "Magnesium", new[] { 120, 124, 128 } }, { "Nickel", new[] { 220, 24, 28, 32, 36, 40, 44 } }, { "Silicon", new[] { 240, 48, 52, 56, 60, 64, 68 } }, { "Silver", new[] { 96, 100, 104, 108, 112, 116 } } };
    foreach (var kv in fam) { long ks = 0, os = 0; foreach (var v in kv.Value) { ks += k[v]; os += o[v]; } double d = 100.0 * (os - ks) / ks; Check(Math.Abs(d) <= 1.0, kv.Key + " amount " + os + " vs Keen " + ks + " (" + d.ToString("+0.00;-0.00") + " %)"); }
    Check(hk[0] != ho[0], "our map differs from Keen's (ores really moved)");
    Console.WriteLine(fail == 0 ? "ORE LAYOUT PASS" : "ORE LAYOUT FAIL"); return fail; } }
