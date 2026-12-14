// BiomeGoCheck (v0.53.1): /bio goto's grid scan (Core/LandCover.CellBiome, the code the plugin runs) on Hopeless Water's real EarthLike
// manifest: B1 every one of the 10 land biomes has dry-land cells (so every /bio goto word can find a place); B2 a cell's direction is a unit
// vector and its biome equals LandCover.BiomeAt at that direction and height (the rule the ground swap uses); B3 the scan of the whole grid
// takes under 2 s (the plugin spreads it over frames, 2 ms each). (saved test)
using System; using System.Diagnostics; using System.IO; using System.Linq; using HopelessBiosphere.Core; using HopelessWorlds; using VRageMath;
static class BiomeGoCheck {
  static int Main(string[] a) {
    int fail = 0; LandCover.Load(File.ReadAllText(a[0])); Manifest mf; using (var s = File.OpenRead(a[1])) mf = Manifest.Read(s);
    var g = new ClimateGrid { W = mf.ClimW, H = mf.ClimH, Lapse = mf.Lapse, Mean = mf.ClimMean, Elev = mf.ClimElev, Rain = mf.ClimPrecip, Warm = mf.ClimWarm };
    var count = new long[11]; var sw = Stopwatch.StartNew(); double worst = 0; int bad = 0;
    for (int c = 0; c < g.W * g.H; c++)
    {
      double dx, dy, dz; int b = LandCover.CellBiome(g, c, 1, 0, mf.R, out dx, out dy, out dz); var d = new Vector3D(dx, dy, dz);
      if (mf.Ocean(d) || mf.LakeAt(d) >= 0) continue;
      count[b]++; worst = Math.Max(worst, Math.Abs(d.Length() - 1));
      if (c % 997 == 0) { double h = g.Elev[c], gr = mf.R + h; if (LandCover.BiomeAt(g, dx * gr, dy * gr, dz * gr, h) != b) bad++; }
    }
    double ms = sw.Elapsed.TotalMilliseconds;
    var missing = Enumerable.Range(0, 10).Where(b => count[b] == 0).Select(b => LandCover.Names[b]).ToArray();
    Console.WriteLine((missing.Length == 0 ? "PASS" : "FAIL") + " B1 every land biome has dry cells: " + string.Join(", ", Enumerable.Range(0, 10).Select(b => LandCover.Names[b] + " " + count[b]))); if (missing.Length > 0) fail++;
    Console.WriteLine((worst < 1e-9 && bad == 0 ? "PASS" : "FAIL") + " B2 unit directions (worst " + worst.ToString("E1") + "), biome = BiomeAt at the cell (" + bad + " differ)"); if (worst >= 1e-9 || bad > 0) fail++;
    Console.WriteLine((ms < 2000 ? "PASS" : "FAIL") + " B3 whole grid " + g.W + " x " + g.H + " in " + ms.ToString("0") + " ms"); if (ms >= 2000) fail++;
    Console.WriteLine(fail == 0 ? "BIOME GOTO PASS" : fail + " FAIL"); return fail;
  }
}
