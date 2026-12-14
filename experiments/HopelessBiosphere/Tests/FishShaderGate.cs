// FishShaderGate: asks the BUILT plugin's FishShader to patch the game's own shader tree (as staged from the owner's disk) and writes
// every Geometry vertex shader it would compile (all includes pasted, the template carrying the fish branch), plus two controls:
// the game's own pasted file (no branch) and a broken branch (must NOT compile). fishgate.sh compiles them with the game's compiler.
// Also checks: the branch is inserted once, in front of the game's sway block, and the game's block is unchanged. (saved test)
using System; using System.IO; using System.Linq; using System.Reflection; using System.Collections.Generic;
class FishShaderGate { static int Main(string[] a) {
  string root = a[0], csv = a[1], outd = a[2]; Directory.CreateDirectory(outd); int fail = 0;
  var t = typeof(HopelessBiosphere.Plugin).Assembly.GetType("HopelessBiosphere.FishShader");
  var F = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
  using (var s = File.OpenRead(csv)) t.GetMethod("LoadTable", F).Invoke(null, new object[] { s });
  var table = (System.Collections.IList)t.GetField("Table", F).GetValue(null);
  // v0.54.0: the crowd branch reads its block table from the VAT header (Mod/Models/HS_Crowd.vat)
  string vat = a.Length > 3 ? a[3] : Path.Combine(Path.GetDirectoryName(csv), "../Mod/Models/HS_Crowd.vat");
  using (var s = File.OpenRead(vat)) t.GetMethod("LoadVatHeader", F).Invoke(null, new object[] { s });
  Console.WriteLine("VAT blocks " + ((System.Collections.IList)t.GetField("VatBlocks", F).GetValue(null)).Count);
  Console.WriteLine("table rows " + table.Count); if (table.Count < 200) { Console.WriteLine("FAIL wave table under 200 rows"); fail++; }
  string tplPath = Path.Combine(root, "Geometry/VertexTemplateBase.hlsli"), orig = File.ReadAllText(tplPath).Replace("\r\n", "\n");
  var args = new object[] { orig, table, null };
  var patched = (string)t.GetMethod("PatchTemplate", F).Invoke(null, args);
  if (patched == null) { Console.WriteLine("FAIL template not patched: " + args[2]); return 1; }
  string anchor = (string)t.GetField("Anchor", F).GetValue(null), marker = (string)t.GetField("Marker", F).GetValue(null);
  int ia = patched.IndexOf(anchor), im = patched.IndexOf(marker);
  bool once = patched.Split(new[] { marker }, StringSplitOptions.None).Length == 2 && im >= 0 && im < ia;
  Console.WriteLine((once ? "PASS" : "FAIL") + " branch inserted once, in front of the game's sway block"); if (!once) fail++;
  bool same = patched.Replace(patched.Substring(im - 4, ia - im + 4), "") == orig || patched.Substring(ia) == orig.Substring(orig.IndexOf(anchor));
  Console.WriteLine((same ? "PASS" : "FAIL") + " the game's own block and everything after it are unchanged"); if (!same) fail++;
  string cm = (string)t.GetField("CrowdMarker", F).GetValue(null), ca = (string)t.GetField("CrowdAnchor", F).GetValue(null);
  int ic = patched.IndexOf(cm), ip = patched.IndexOf(ca), ib = patched.IndexOf(cm, ic + 1);
  bool crowd = patched.Split(new[] { cm }, StringSplitOptions.None).Length == 3 && ic >= 0 && ic < patched.IndexOf("VertexShaderInterface __prepare_interface(") && ib > ip && ip > 0;
  Console.WriteLine((crowd ? "PASS" : "FAIL") + " crowd: VAT declared once before __prepare_interface, branch once right after the vertex is loaded"); if (!crowd) fail++;
  bool fishGuard = patched.Contains("if (windScale < 0 && windScale > -999)");
  Console.WriteLine((fishGuard ? "PASS" : "FAIL") + " the fish branch skips the crowd codes (WindScale <= -999)"); if (!fishGuard) fail++;
  var paste = t.GetMethod("Paste", F); var reaches = t.GetMethod("Reaches", F);
  int n = 0;
  foreach (var v in Directory.GetFiles(Path.Combine(root, "Geometry/Materials"), "Vertex.hlsl", SearchOption.AllDirectories)) {
    bool r = (bool)reaches.Invoke(null, new object[] { v, root, null });
    string mat = Path.GetFileName(Path.GetDirectoryName(v));
    Console.WriteLine((r ? "reaches  " : "no       ") + mat);
    if (!r) continue;
    File.WriteAllText(Path.Combine(outd, "fish_" + mat + ".hlsl"), (string)paste.Invoke(null, new object[] { v, root, patched, 0 }));
    File.WriteAllText(Path.Combine(outd, "game_" + mat + ".hlsl"), (string)paste.Invoke(null, new object[] { v, root, orig, 0 }));
    n++;
  }
  // negative control: a broken branch must not compile
  var bad = patched.Replace("hsP.x * hsA * sin(hsArg);", "hsP.x * hsA * sin(hsArg) +;");
  File.WriteAllText(Path.Combine(outd, "neg_Standard.hlsl"), (string)paste.Invoke(null, new object[] { Path.Combine(root, "Geometry/Materials/Standard/Vertex.hlsl"), root, bad, 0 }));
  var badCrowd = patched.Replace("position_object = float4(hsP, 1);", "position_object = float4(hsP, 1) +;");
  File.WriteAllText(Path.Combine(outd, "neg_Crowd.hlsl"), (string)paste.Invoke(null, new object[] { Path.Combine(root, "Geometry/Materials/Standard/Vertex.hlsl"), root, badCrowd, 0 }));
  Console.WriteLine("wrote " + n + " material vertex shaders (+ game controls + 1 negative)"); if (n < 8) { Console.WriteLine("FAIL fewer than 8 materials reach the template"); fail++; }
  Console.WriteLine(fail == 0 ? "GENERATION PASS" : "GENERATION FAIL " + fail); return fail; } }
