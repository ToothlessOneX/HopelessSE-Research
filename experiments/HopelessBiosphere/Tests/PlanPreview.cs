// PlanPreview: runs the shipped SeabedPlan (HopelessBiosphere.dll) on one heightmap face with the water levels Water's manifest gives
// (ManifestDump). One class byte a texel (saved test). usage: mono PlanPreview.exe <prefix> <n> <innerR> <outerR> <kd>
using System; using System.IO; using HopelessBiosphere.Core;
class PlanPreview { static void Main(string[] a) {
  string p = a[0]; int n = int.Parse(a[1]); float inner = float.Parse(a[2]), outer = float.Parse(a[3]);
  var h = Read(p + "_h.bin", n * n); var s = Read(p + "_s.bin", n * n); var lv = Read(p + "_level.bin", n * n); var kind = File.ReadAllBytes(p + "_kind.bin"); var tc = Read(p + "_temp.bin", n * n); int bare = 0;
  var st = new SeabedSettings(); if (a.Length > 4) st.WaterKd = float.Parse(a[4]);
  var plan = new SeabedPlan(st); var o = new byte[n * n]; var cnt = new int[11];
  for (int i = 0; i < n * n; i++) {
    var w = kind[i] == 2 ? WaterKind.SaltSea : kind[i] == 1 ? WaterKind.FreshSea : kind[i] == 3 ? WaterKind.Lake : WaterKind.Dry;
    float ground = inner + h[i] * (outer - inner), cos = (float)Math.Cos(s[i] * Math.PI / 180);
    var k = plan.Classify(w, float.IsNaN(lv[i]) ? 0 : lv[i] - ground, cos);
    if (k == SeabedKind.Kelp && !plan.KelpWater(tc[i])) { k = SeabedKind.None; bare++; }
    o[i] = (byte)k; cnt[o[i]]++; }
  File.WriteAllBytes(p + "_class.bin", o);
  Console.WriteLine("seagrass max depth " + st.SeagrassMaxDepth.ToString("F1") + " m;  none " + cnt[0] + "  seagrass " + cnt[1] + "  kelp " + cnt[2] + "  sand " + cnt[3] + "  lake bed " + cnt[4] + "  sand beach " + cnt[7] + "  shingle " + cnt[8] + "  kelp spots too warm/cold " + bare); }
  static float[] Read(string f, int c) { var b = File.ReadAllBytes(f); var r = new float[c]; Buffer.BlockCopy(b, 0, r, 0, c * 4); return r; } }
