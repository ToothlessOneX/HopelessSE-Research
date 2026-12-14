// PartAssemblerTest: the real PartAssembler on files split by tools/pack/split-parts.py: a clean join, a missing part, one flipped
// byte, and no sidecar. (saved test)  usage: mono PartAssemblerTest.exe <scratch dir> <python split tool> <source file>
using System; using System.IO; using System.Diagnostics; using System.Reflection; using System.Security.Cryptography;
class T { static string Sha(string f) { using (var s = SHA256.Create()) return BitConverter.ToString(s.ComputeHash(File.ReadAllBytes(f))).Replace("-", "").ToLowerInvariant(); }
  static void Split(string tool, string f, string outd) { var p = Process.Start(new ProcessStartInfo("python3", "\"" + tool + "\" \"" + f + "\" --max 700000 --out \"" + outd + "\"") { UseShellExecute = false, RedirectStandardOutput = true }); p.StandardOutput.ReadToEnd(); p.WaitForExit(); }
  static int Main(string[] a) {
  var F = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public; var t = typeof(HopelessBiosphere.Plugin).Assembly.GetType("HopelessBiosphere.PartAssembler");
  Func<string, int[]> run = d => { t.GetField("Joined", F).SetValue(null, 0); t.GetField("Failed", F).SetValue(null, 0); t.GetMethod("Run", F).Invoke(null, new object[] { d }); return new[] { (int)t.GetField("Joined", F).GetValue(null), (int)t.GetField("Failed", F).GetValue(null) }; };
  int fail = 0; string src = a[2], name = Path.GetFileName(src), want = Sha(src);
  foreach (var c in new[] { "clean", "missing", "flipped", "nosidecar" }) {
    string d = Path.Combine(a[0], c, "Mod", "Textures"); if (Directory.Exists(Path.Combine(a[0], c))) Directory.Delete(Path.Combine(a[0], c), true); Directory.CreateDirectory(d);
    Split(a[1], src, d); var parts = Directory.GetFiles(d, name + ".part*"); Array.Sort(parts);
    if (c == "missing") File.Delete(parts[1]);
    if (c == "flipped") { var b = File.ReadAllBytes(parts[0]); b[1000] ^= 0x40; File.WriteAllBytes(parts[0], b); }
    if (c == "nosidecar") File.Delete(Path.Combine(d, name + ".sha256"));
    var r = run(Path.Combine(a[0], c)); string tgt = Path.Combine(d, name); bool joined = File.Exists(tgt);
    bool ok = c == "clean" ? (r[0] == 1 && joined && Sha(tgt) == want && Directory.GetFiles(d, "*.part*").Length == 0)
            : c == "nosidecar" ? (r[0] == 1 && joined && Sha(tgt) == want)
            : (r[1] == 1 && !joined && Directory.GetFiles(d, "*.part*").Length > 0);
    Console.WriteLine((ok ? "PASS " : "FAIL ") + c + ": " + parts.Length + " parts, joined " + r[0] + ", failed " + r[1] + (joined ? ", sha " + (Sha(tgt) == want ? "matches" : "DIFFERS") : ", no file written")); if (!ok) fail++; }
  Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail; } }
