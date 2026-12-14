// WildCellCheck (v0.56.0): the wild layer's cells (Core/WildCells.cs), offline. (saved test)
// W1 every cell of one cube face, summed, has the area of one sixth of the sphere (4 pi R^2 / 6) within 0.5 %.
// W2 a direction's cell, turned back into a direction at the cell's corner + (0.5, 0.5), is within one cell diagonal of it.
// W3 the Poisson draw has the asked mean (within 2 % over 200,000 draws) and the same seed gives the same draw.
// W4 the expected deer within 1000 m at 3.6/km2: the cells in the circle, summed (area x density), equals 3.6 x pi x 1 km2 within 25 % (whole 500 m cells by their centre: a coarse cut of the circle).
using System; using System.Reflection;
class WildCellCheck {
  static int fail; static void Check(string w, bool ok, string d) { Console.WriteLine((ok ? "PASS " : "FAIL ") + w + ": " + d); if (!ok) fail++; }
  static int Main() {
    var t = typeof(HopelessBiosphere.Plugin).Assembly.GetType("HopelessBiosphere.Core.WildCells"); var F = BindingFlags.Static | BindingFlags.NonPublic;
    var cellT = t.GetNestedType("Cell", BindingFlags.NonPublic); var of = t.GetMethod("Of", F); var dir = t.GetMethod("Dir", F); var area = t.GetMethod("AreaM2", F);
    var pois = t.GetMethod("Poisson", F);
    double R = 60000, C = 500; int n = (int)Math.Ceiling(R / C); double sum = 0;
    for (int u = -n; u < n; u++) for (int v = -n; v < n; v++) { var c = Activator.CreateInstance(cellT); cellT.GetField("Face").SetValue(c, 0); cellT.GetField("U").SetValue(c, u); cellT.GetField("V").SetValue(c, v);
      double U = (u + 0.5) * C, V = (v + 0.5) * C; if (Math.Abs(U) > R || Math.Abs(V) > R) continue; sum += (double)area.Invoke(null, new object[] { c, R, C }); }
    double want = 4 * Math.PI * R * R / 6; Check("W1 one face's cells = 4 pi R^2 / 6", Math.Abs(sum / want - 1) < 0.005, (sum / want).ToString("F4"));
    var rnd = new Random(5); double worst = 0;
    for (int i = 0; i < 2000; i++) { double x = rnd.NextDouble() * 2 - 1, y = rnd.NextDouble() * 2 - 1, z = rnd.NextDouble() * 2 - 1, l = Math.Sqrt(x * x + y * y + z * z); x /= l; y /= l; z /= l;
      var c = of.Invoke(null, new object[] { x, y, z, R, C }); int f = (int)cellT.GetField("Face").GetValue(c), cu = (int)cellT.GetField("U").GetValue(c), cv = (int)cellT.GetField("V").GetValue(c);
      var a = new object[] { f, (cu + 0.5) * C, (cv + 0.5) * C, R, 0.0, 0.0, 0.0 }; dir.Invoke(null, a);
      double dx = (double)a[4] - x, dy = (double)a[5] - y, dz = (double)a[6] - z; worst = Math.Max(worst, Math.Sqrt(dx * dx + dy * dy + dz * dz) * R); }
    Check("W2 cell <-> direction round trip within one cell diagonal (707 m)", worst < 0.71 * C + 1, worst.ToString("F0") + " m");
    var r1 = new Random(42); double s = 0; int N = 200000; for (int i = 0; i < N; i++) s += (int)pois.Invoke(null, new object[] { r1, 1.2 });
    int a1 = (int)pois.Invoke(null, new object[] { new Random(7), 2.5 }), a2 = (int)pois.Invoke(null, new object[] { new Random(7), 2.5 });
    Check("W3 Poisson mean 1.2, same seed same draw", Math.Abs(s / N / 1.2 - 1) < 0.02 && a1 == a2, (s / N).ToString("F3"));
    double exp = 0; for (int u = -4; u < 4; u++) for (int v = -4; v < 4; v++) { double U = (u + 0.5) * C, V = (v + 0.5) * C; if (U * U + V * V > 1000 * 1000) continue;
      var c = Activator.CreateInstance(cellT); cellT.GetField("U").SetValue(c, u); cellT.GetField("V").SetValue(c, v); exp += (double)area.Invoke(null, new object[] { c, R, C }) / 1e6 * 3.6; }
    Check("W4 cells inside 1000 m carry 3.6 x pi deer within 25 % (500 m cells cut the circle coarsely)", Math.Abs(exp / (3.6 * Math.PI) - 1) < 0.25, exp.ToString("F2") + " vs " + (3.6 * Math.PI).ToString("F2"));
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail; } }
