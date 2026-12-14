// Tune: counts what the plan puts on one face for a set of settings (real heightmap + Water's manifest dump). (saved test)
// usage: mono Tune.exe <prefix> <n> <innerR> <outerR> key=value ...
using System; using System.IO; using System.Globalization; using HopelessBiosphere.Core;
class Tune { static void Main(string[] a) {
  string p = a[0]; int n = int.Parse(a[1]); float inner = float.Parse(a[2]), outer = float.Parse(a[3]);
  var st = new SeabedSettings();
  for (int i = 4; i < a.Length; i++) { var kv = a[i].Split('='); float v = float.Parse(kv[1], CultureInfo.InvariantCulture);
    switch (kv[0]) { case "kelp.max": st.KelpMaxDepth = v; break; case "kelp.min": st.KelpMinDepth = v; break; case "kd": st.WaterKd = v; break;
      case "rock": st.RockSlopeDeg = v; break; case "maxslope": st.MaxSlopeDeg = v; break; case "tmin": st.KelpMinTempC = v; break; case "tmax": st.KelpMaxTempC = v; break; } }
  var h = R(p + "_h.bin", n * n); var s = R(p + "_s.bin", n * n); var lv = R(p + "_level.bin", n * n); var tc = R(p + "_temp.bin", n * n); var kind = File.ReadAllBytes(p + "_kind.bin");
  var plan = new SeabedPlan(st); var cnt = new int[5]; int shallow = 0;
  for (int i = 0; i < n * n; i++) {
    if (kind[i] != 2) continue; float ground = inner + h[i] * (outer - inner), depth = float.IsNaN(lv[i]) ? 0 : lv[i] - ground;
    if (depth > 0 && depth <= 60) shallow++;
    var k = plan.Classify(WaterKind.SaltSea, depth, (float)Math.Cos(s[i] * Math.PI / 180));
    if (k == SeabedKind.Kelp && !plan.KelpWater(tc[i])) k = SeabedKind.None; cnt[(int)k]++; }
  Console.WriteLine(string.Join(" ", a, 4, a.Length - 4).PadRight(60) + string.Format("seagrass {0,6}  kelp {1,6}  sand {2,7}   of sea floor to 60 m ({3}): seagrass {4:F1} %  kelp {5:F1} %",
    cnt[1], cnt[2], cnt[3], shallow, 100.0 * cnt[1] / shallow, 100.0 * cnt[2] / shallow)); }
  static float[] R(string f, int c) { var b = File.ReadAllBytes(f); var r = new float[c]; Buffer.BlockCopy(b, 0, r, 0, c * 4); return r; } }
