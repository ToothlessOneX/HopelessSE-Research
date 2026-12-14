// BenthosCheck (v0.24.0): the bottom-animal plan (Core/BenthosPlan) - the data table loads against the food-web templates, a square
// keeps its key when the point moves inside it, counts are fixed per square, and the mean count over many squares matches biomass / mass
// (the food web's numbers are what you see). (saved test)
// usage: mono BenthosCheck.exe <eco_templates.csv> <benthos.csv>
using System; using System.IO; using System.Linq; using System.Collections.Generic; using HopelessBiosphere.Core;
class BenthosCheck { static int Main(string[] a) {
  int fail = 0; Action<bool, string> Check = (ok, msg) => { Console.WriteLine((ok ? "PASS " : "FAIL ") + msg); if (!ok) fail++; };
  var web = EcoWeb.Load(new StreamReader(a[0])); var problems = new List<string>();
  var kinds = BenthosPlan.Load(new StreamReader(a[1]), web, problems);
  foreach (var p in problems) Console.WriteLine("   problem: " + p);
  Check(kinds.Count > 0 && problems.Count == 0, kinds.Count + " kinds load, every one on a food-web group (" + problems.Count + " problems)");
  foreach (var g in kinds.GroupBy(k => k.Template)) Console.WriteLine("   " + g.Key + ": " + string.Join(", ", g.Select(k => k.Species + " " + k.MassG + " g")));
  Check(kinds.All(k => k.SizeM > 0.005 && k.SizeM < 3 && (k.Where == "rock" || k.Where == "soft" || k.Where == "any")), "sizes 5 mm - 3 m, ground rock/soft/any");
  // squares: equal key inside, neighbours 1 m apart, longitude wraps
  double R = 60000; long r1, c1, n1, r2, c2, n2;
  BenthosPlan.Square(0.3, 1.0, R, out r1, out c1, out n1); BenthosPlan.Square(0.3 + 0.2 / R, 1.0 + 0.2 / R / Math.Cos(0.3), R, out r2, out c2, out n2);
  double la, lo; long nc; BenthosPlan.Centre(r1, c1, R, out la, out lo, out nc); long r3, c3, n3; BenthosPlan.Square(la, lo, R, out r3, out c3, out n3);
  Check(r3 == r1 && c3 == c1, "a square's centre is in the square (" + r1 + "," + c1 + ")");
  double w = 2 * Math.PI * R * Math.Cos(la) / nc; Check(Math.Abs(w - 1) < 0.01, "squares are 1 m wide (" + w.ToString("0.0000") + " m at lat 0.3)");
  long r4, c4, n4; BenthosPlan.Square(0.3, -2 * Math.PI + 1.0, R, out r4, out c4, out n4); Check(r4 == r1 && c4 == c1, "longitude wraps (same square at lon and lon - 2 pi)");
  Check(Enumerable.Range(0, 50).All(i => BenthosPlan.Count(r1, c1, i, 104.4, 60) == BenthosPlan.Count(r1, c1, i, 104.4, 60)), "the same square gives the same count every time");
  // mean over 40 000 squares = biomass / mass (Poisson); clumps use one of 1, 2, 4, 8
  foreach (var x in new[] { new { b = 104.4, m = 60f }, new { b = 10.5, m = 120f }, new { b = 280.0, m = 45f }, new { b = 3.9, m = 400f }, new { b = 2000.0, m = 40f } })
  {
    double sum = 0; int N = 40000; for (int i = 0; i < N; i++) sum += BenthosPlan.Count(i / 200, i % 200, 3, x.b, x.m);
    double want = x.b / x.m, got = sum / N, se = Math.Sqrt(want / N);
    Check(Math.Abs(got - want) < 4 * se + 1e-3, "biomass " + x.b + " g/m2 / " + x.m + " g: mean " + got.ToString("0.0000") + " animals a square, expected " + want.ToString("0.0000"));
  }
  Check(BenthosPlan.Clump(0) == 0 && BenthosPlan.Clump(1) == 1 && BenthosPlan.Clump(3) == 2 && BenthosPlan.Clump(7) == 4 && BenthosPlan.Clump(30) == 8, "clump model: largest of 1, 2, 4, 8 not above the count");
  // animals shown (clump models) = animals the food web gives, on average (rounding between models by chance)
  foreach (var x in new[] { 0.35, 1.0, 4.16, 5.59 }) {
    double cnt = 0, shown = 0; int N = 40000; for (int i = 0; i < N; i++) { int n = BenthosPlan.Count(i / 200, i % 200, 5, x * 50, 50); cnt += n; shown += BenthosPlan.Clump(n, BenthosPlan.U(BenthosPlan.Hash(i / 200, i % 200, 9005), 60)); }
    double over8 = 0; for (int i = 0; i < N; i++) { int n = BenthosPlan.Count(i / 200, i % 200, 5, x * 50, 50); if (n > 8) over8 += n - 8; }
    Check(Math.Abs(shown + over8 - cnt) / cnt < 0.03, "mean " + x + " a square: shown " + (shown / N).ToString("0.000") + " + cut above 8 " + (over8 / N).ToString("0.000") + " = counted " + (cnt / N).ToString("0.000"));
  }
  // v0.27.0 density mode (fixed animals): mean = published density x cell biomass / template biomass; same hash as the mass mode
  var dk = new BenthosKind { DensityM2 = 3.0f };
  Check(Math.Abs(BenthosPlan.Mean(dk, 40, 40) - 3.0) < 1e-9 && Math.Abs(BenthosPlan.Mean(dk, 80, 40) - 6.0) < 1e-9 && BenthosPlan.Mean(dk, 10, 0) == 0, "density mode: 3/m2 at template biomass, 6/m2 at twice the biomass, none without a template biomass");
  var mk = new BenthosKind { MassG = 60f };
  Check(Enumerable.Range(0, 2000).All(i => BenthosPlan.CountMean(i, 7, 2, BenthosPlan.Mean(mk, 104.4, 0)) == BenthosPlan.Count(i, 7, 2, 104.4, 60f)), "mass mode through Mean/CountMean gives the same animals as before (2000 squares)");
  { double sr1 = BenthosPlan.ShareRadius(25, 1.2, 600, 10), sr2 = BenthosPlan.ShareRadius(25, 0.0117, 600, 10), sr3 = BenthosPlan.ShareRadius(6, 50, 600, 10);
    double objs = Math.PI * sr1 * sr1 * (1 - Math.Exp(-1.2));
    Check(Math.Abs(objs - 60) < 0.5 && sr2 == 25 && Math.Abs(sr3 - Math.Sqrt(60 / Math.PI)) < 0.01, "share radius: dense black coral cut to " + sr1.ToString("0.0") + " m (" + objs.ToString("0") + " objects = its share 600/10), a rare kind keeps 25 m, a crowded 6 m kind is cut to " + sr3.ToString("0.00") + " m");
    Check(BenthosPlan.ShareRadius(25, 1000, 600, 1000) == 4, "share radius never under 4 m");
    var rr = BenthosPlan.ShareRadii(new[] { 25.0, 25.0, 25.0 }, new[] { 1.2, 0.0117, 0.5 }, 600);
    Func<double, double, double> objsAt = (r, m) => Math.PI * r * r * (1 - Math.Exp(-m)); double tot = objsAt(rr[0], 1.2) + objsAt(rr[1], 0.0117) + objsAt(rr[2], 0.5);
    Check(rr[1] == 25 && Math.Abs(tot - 600) < 1 && Math.Abs(objsAt(rr[0], 1.2) - objsAt(rr[2], 0.5)) < 1, "shares filled like water: the rare kind keeps 25 m, the 2 dense kinds share the rest equally, " + tot.ToString("0") + " objects in all (limit 600)"); }
  { var ga = BenthosPlan.ShareRadii(new[] { 25.0, 25.0 }, new[] { 1.2, 1.2 }, 600, new[] { 1.0, 0.25 });
    Func<double, double, double> ob = (r, f) => Math.PI * r * r * (1 - Math.Exp(-1.2)) * f;
    Check(Math.Abs(ob(ga[0], 1) - 300) < 1 && Math.Abs(ob(ga[1], 0.25) - 300) < 1 && ga[1] > ga[0], "ground acceptance: a kind that can use 1/4 of the squares gets a wider radius for the same 300 objects (" + ga[0].ToString("0.0") + " m vs " + ga[1].ToString("0.0") + " m)"); }
  Check(BenthosPlan.ShowRadius(0.05f) == 7.5 && BenthosPlan.ShowRadius(0.01f) == 4 && BenthosPlan.ShowRadius(1f) == 25, "show radius 150 sizes, 4-25 m");
  Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAILED"); return fail;
} }
