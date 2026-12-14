// UnderwaterCoverCheck (v0.21.0): the plugin's own plan gives every submerged place a seabed material, so the vanilla material (and its
// grass and trees) never shows under water (owner 2026-11-01: "regular grass and trees still spawn underwater"). Sweeps depth 0.1-3000 m
// and slope 0-90 deg for salt sea, fresh sea and lakes; checks the shore above the water and other liquids stay vanilla; checks the
// new kinds have materials (Names 28, 29) and habitats; and that ByKind is as long as Names. (saved test)
using System; using System.Reflection; using HopelessBiosphere.Core;
class UnderwaterCoverCheck { static int Main() {
  int fail = 0; Action<bool, string> Check = (ok, what) => { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fail++; };
  var plan = new SeabedPlan(new SeabedSettings());
  foreach (var w in new[] { WaterKind.SaltSea, WaterKind.FreshSea, WaterKind.Lake })
  {
    int n = 0, none = 0; string first = null; var count = new int[30];
    for (float d = 0.1f; d < 3000; d *= 1.07f)
      for (int deg = 0; deg <= 90; deg++)
      {
        var k = plan.Classify(w, d, (float)Math.Cos(deg * Math.PI / 180)); n++; count[(int)k]++;
        if (k == SeabedKind.None) { none++; if (first == null) first = d.ToString("0.0") + " m " + deg + " deg"; }
      }
    string kinds = ""; for (int i = 0; i < 30; i++) if (count[i] > 0) kinds += " " + (SeabedKind)i + " " + (100.0 * count[i] / n).ToString("0.0") + "%";
    Check(none == 0, w + ": " + n + " submerged samples, " + none + " vanilla" + (first != null ? " (first at " + first + ")" : "") + ";" + kinds);
  }
  bool dryOk = true; for (int deg = 0; deg <= 90; deg += 5) { var k = plan.Classify(WaterKind.SaltSea, -5f, (float)Math.Cos(deg * Math.PI / 180)); if (k == SeabedKind.SubtidalRock || k == SeabedKind.LakeRock) dryOk = false; }
  Check(dryOk, "above the water (5 m up) no rock kind is given (land stays as the planet made it)");
  Check(plan.Classify(WaterKind.Other, 20, 1) == SeabedKind.None && plan.Classify(WaterKind.Dry, 20, 1) == SeabedKind.None, "other liquids and dry land: vanilla");
  var asm = typeof(HopelessBiosphere.Plugin).Assembly; var F = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
  var sw = asm.GetType("HopelessBiosphere.SeabedSwap"); var names = (string[])sw.GetField("Names", F).GetValue(null); var by = (long[])sw.GetField("ByKind", F).GetValue(null);
  Check(names.Length == 30 && names[28] == "HS_SubtidalRock" && names[29] == "HS_LakeRock" && by.Length == names.Length, "materials: Names[28] " + names[28] + ", Names[29] " + names[29] + ", ByKind " + by.Length + " = Names " + names.Length);
  var hab = asm.GetType("HopelessBiosphere.FishWorld").GetMethod("Habitat", F);
  Func<SeabedKind, float, float, bool, string> H = (k, d, c, s) => (string)hab.Invoke(null, new object[] { k, d, c, s });
  Check(H(SeabedKind.SubtidalRock, 25, 12, true) == "kelp" && H(SeabedKind.SubtidalRock, 400, 5, true) == "deep" && H(SeabedKind.LakeRock, 8, 14, false) == "lake",
    "habitats: subtidal rock 25 m -> " + H(SeabedKind.SubtidalRock, 25, 12, true) + ", 400 m -> " + H(SeabedKind.SubtidalRock, 400, 5, true) + "; lake rock -> " + H(SeabedKind.LakeRock, 8, 14, false));
  // the template: both new materials exist, and no seabed material still names a vanilla terrain texture
  var rd = new System.IO.StreamReader(asm.GetManifestResourceStream("HS/Data/HopelessBiosphere_VoxelMaterials.template.sbc")); var x = rd.ReadToEnd();
  int vanilla = 0; foreach (var line in x.Split('\n')) if (line.Contains(">Textures\\Voxels\\") && !line.Contains("Thumbnail")) vanilla++;
  Check(x.Contains("<SubtypeId>HS_SubtidalRock</SubtypeId>") && x.Contains("<SubtypeId>HS_LakeRock</SubtypeId>") && vanilla == 0, "embedded template: both rock materials present, " + vanilla + " vanilla terrain texture lines");
  Console.WriteLine(fail == 0 ? "UNDERWATER COVER PASS" : "UNDERWATER COVER FAIL (" + fail + ")"); return fail; } }
