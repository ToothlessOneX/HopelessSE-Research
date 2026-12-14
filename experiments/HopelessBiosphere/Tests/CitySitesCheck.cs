// CitySitesCheck (v0.68.0): where the auto-placed cities go (Core/Settlement/CitySites.cs). (saved test)
// S1 a cell's area is one US place's share of land: 9,147,593 km2 / 19,500 = 469 km2 (+-1).
// S2 sizes follow the Zipf/Pareto zeta = 1.005 truncated to 10-100: the measured CDF at 10, 15, 20, 30, 50, 80 buildings within 0.012
//    of the formula over 40,000 cells; every size within 10..100; the median 18-22.
// S3 freshwater bands drawn 0.50 / 0.40 / 0.10 (Kummu et al. 2011), each within 0.01.
// S4 the same cell of the same world gives the same city; another world gives other seeds; seeds differ between cells (< 0.1 % repeats).
// S5 every candidate is at least SeparationM / 2 inside its cell, so sites of neighbouring cells are >= SeparationM apart.
// S6 Pick: the flattest good candidate of the city's band; the nearest band when its own has none; nothing over MaxRangeM, wet or bad.
using System; using System.Collections.Generic; using System.Linq; using HopelessBiosphere.Settlement;
class CitySitesCheck {
  static int fail;
  static void Check(string w, bool ok, string d = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + w + (d.Length > 0 ? ": " + d : "")); if (!ok) fail++; }
  static int Main() {
    double km2 = CitySites.CellM * CitySites.CellM / 1e6; Check("S1 cell area 469 km2 (US places per land area)", Math.Abs(km2 - 9147593.0 / 19500) < 1, km2.ToString("F1"));
    var sites = new List<CitySites.Site>(); for (int u = -100; u < 100; u++) for (int v = -100; v < 100; v++) sites.Add(CitySites.For(u & 1, u, v, 123456789L));
    int n = sites.Count; double a = Math.Pow(10.0 / 100, CitySites.Zeta); double worst = 0; string at = "";
    foreach (int s in new[] { 10, 15, 20, 30, 50, 80 })
    {
      double want = (1 - Math.Pow(10.0 / (s + 0.5), CitySites.Zeta)) / (1 - a), got = sites.Count(q => q.Size <= s) / (double)n;
      if (Math.Abs(got - want) > worst) { worst = Math.Abs(got - want); at = s + " buildings: " + got.ToString("F3") + " vs " + want.ToString("F3"); }
    }
    Check("S2 sizes follow Pareto zeta 1.005 on 10-100", worst < 0.012, "worst " + at);
    Check("S2 sizes within 10..100", sites.All(q => q.Size >= 10 && q.Size <= 100));
    var sorted = sites.Select(q => q.Size).OrderBy(x => x).ToList(); int med = sorted[n / 2]; Check("S2 median 18-22 buildings", med >= 18 && med <= 22, med + "");
    for (int b = 0; b < 3; b++) { double sh = sites.Count(q => q.Band == b) / (double)n; Check("S3 band " + b + " share " + CitySites.BandP[b], Math.Abs(sh - CitySites.BandP[b]) < 0.01, sh.ToString("F3")); }
    var x1 = CitySites.For(2, 5, -3, 42); var x2 = CitySites.For(2, 5, -3, 42); var y = CitySites.For(2, 5, -3, 43);
    Check("S4 same cell, same world: same city", x1.Seed == x2.Seed && x1.Size == x2.Size && x1.Heading == x2.Heading && x1.CandU[7] == x2.CandU[7]);
    Check("S4 another world: another seed", x1.Seed != y.Seed);
    int rep = n - sites.Select(q => q.Seed).Distinct().Count(); Check("S4 seeds differ between cells", rep < n / 1000, rep + " repeats of " + n);
    double m = CitySites.SeparationM / 2, C = CitySites.CellM; bool inside = sites.All(q => Enumerable.Range(0, CitySites.Candidates).All(i => q.CandU[i] >= q.U * C + m - 1e-6 && q.CandU[i] <= (q.U + 1) * C - m + 1e-6 && q.CandV[i] >= q.V * C + m - 1e-6 && q.CandV[i] <= (q.V + 1) * C - m + 1e-6));
    Check("S5 candidates >= SeparationM/2 inside their cell", inside);
    var site = CitySites.For(0, 0, 0, 1); site.Band = 1;
    var ev = Enumerable.Range(0, CitySites.Candidates).Select(i => new CitySites.Eval { Ok = false }).ToList();
    ev[0] = new CitySites.Eval { Ok = true, WaterKm = 1, RangeM = 2 }; ev[1] = new CitySites.Eval { Ok = true, WaterKm = 5, RangeM = 9 }; ev[2] = new CitySites.Eval { Ok = true, WaterKm = 6, RangeM = 4 }; ev[3] = new CitySites.Eval { Ok = true, WaterKm = 7, RangeM = 30 };
    Check("S6 the flattest good one of its band", CitySites.Pick(site, ev) == 2);
    ev[1] = new CitySites.Eval { Ok = false }; ev[2] = new CitySites.Eval { Ok = false, WaterKm = 6, RangeM = 1 };
    Check("S6 nearest band when its own has none; never over MaxRangeM", CitySites.Pick(site, ev) == 0);
    ev[0] = new CitySites.Eval { Ok = false }; Check("S6 none good: -1", CitySites.Pick(site, ev) == -1);
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail;
  }
}
