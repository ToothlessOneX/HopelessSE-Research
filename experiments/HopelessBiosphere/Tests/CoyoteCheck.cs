// CoyoteCheck (v0.57.0): our coyote model (Core/Animals/EnergyPack.cs) against the measured coyote numbers. (saved test)
// The model is never told a density. These are what must come out:
// CALIBRATION (not a check): the coyote's share of the prey food is not measured; it is set so that the resident density equals the
//    measured 17.5 per 100 km2 (Cape Cod resident packs, Way et al. 2009). Everything below is NOT used to set anything.
// K1 FINDING, reported: a HUNTED closed range (Bath County VA survival 0.32 a year, pups 0.04) cannot hold coyotes without immigration:
//    Morin 2015's measured 2.4-9.0 per 100 km2 there is a range kept up by animals moving in. Reported, not passed or failed.
// v2: the range sits in a landscape; dispersers leave and arrive (the arriving flow = the model's own undisturbed emigration).
// K2 the litter at the steady state lies in the measured mean 4-8 (Knowlton, Gese & Jaeger 1999), with Knowlton 1972's density rule.
// K3 the breeding share: females in a breeding pair / all females, inside the measured 23-72 % (Morin 2015 review), unhunted.
// K4 rebound after a cull: South Carolina went 50 -> 14 per 100 km2 (-72 %) and was back at 44 (88 %) two years later (Gaya et al.
//    2025). The model, culled by 72 % at its own steady state, must be back to at least 75 % within 3 years.
// K6 territory size from food (not told): inside the measured 9-30 km2 (Morin 2015 VA mean 13.5, monthly 9.1-19.9; Way 2011 Cape Cod 20-30).
// K5 food: the yearly prey food the coyote takes covers its need on the unhunted range (q >= 1): reported, with the coyote share of the
//    prey food at which food alone would set the density (that share is not measured; the model's choice is printed beside it).
using System; using System.Linq; using HopelessBiosphere.Animals;
class CoyoteCheck {
  static int fail; static void Check(string w, bool ok, string d) { Console.WriteLine((ok ? "PASS " : "FAIL ") + w + ": " + d); if (!ok) fail++; }
  static double Settle(EnergyPack c) { var r = c.Run(1000, 20, 0, 60); return r.Skip(40).Average(y => y.PerKm2) * 100; }
  static int Main() {
    var h = EnergyPack.Coyote(true); var u = EnergyPack.Coyote(false);
    double share = u.CalibrateTake(17.5); h.TakeShare = share; u.ImmigrantsPerKm2 = u.SteadyEmigrationPerKm2();
    Console.WriteLine("landscape flow (undisturbed emigration = immigration): " + (u.ImmigrantsPerKm2 * 100).ToString("F1") + " dispersers per 100 km2 a year");
    Console.WriteLine("CALIBRATED take share of the prey food: " + (share * 100).ToString("F1") + " % (resident packs 17.5 per 100 km2, Cape Cod)");
    double dh = Settle(h), du = Settle(u);
    Console.WriteLine("FINDING K1 hunted closed range: " + dh.ToString("F1") + " per 100 km2 (Morin 2015 measured 2.4-9.0 with immigration)");
    var r2 = u.Run(1000, 20, 0, 60); var l2 = r2.Last(); double lit = l2.Pairs > 0 ? l2.Pups / l2.Pairs : 0;
    Check("K2 steady litter inside the measured mean 4-8", lit >= 4 && lit <= 8, lit.ToString("F1") + " pups (density " + du.ToString("F1") + " per 100 km2)");
    var ru = u.Run(1000, 20, 0, 60); var last = ru.Last(); double bshare = last.Pairs / ((last.Residents + last.Transients) / 2);
    Check("K3 breeding females 23-72 % of females (unhunted)", bshare >= 0.23 && bshare <= 0.72, (bshare * 100).ToString("F0") + " %");
    var rc = u.Run(1000, 20, 0, 60, 45, 0.72); double before = rc[44].PerKm2, after3 = rc[48].PerKm2;
    Check("K4 back to >= 75 % within 3 years of a 72 % cull (SC: 88 % in 2)", after3 / before >= 0.75, (after3 / before * 100).ToString("F0") + " % (yr+1 " + (rc[46].PerKm2 / before * 100).ToString("F0") + " %, yr+2 " + (rc[47].PerKm2 / before * 100).ToString("F0") + " %)");
    double q = last.Q; double need = u.NeedKcalPerDay * 365 * (last.Residents + last.Transients + 0.5 * last.Pups) / 1000;
    double total = u.Food.Sum(f => f.KcalPerKm2Year); double limitShare = need / total;
    Check("K5 the residents are fed on the unhunted range (q >= 1)", q >= 0.99, "q " + q.ToString("F2") + "; prey food " + (total / 1e3).ToString("F0") + " Mcal/km2/yr (" + string.Join(", ", u.Food.Select(f => f.Name + " " + (f.KcalPerKm2Year / total * 100).ToString("F0") + " %")) + "); food alone would limit the coyote at a take share of " + (limitShare * 100).ToString("F1") + " % (model choice " + (u.TakeShare * 100).ToString("F0") + " %)");
    Check("K6 territory from food inside the measured 9-30 km2", u.TerritoryFromFoodKm2 >= 9 && u.TerritoryFromFoodKm2 <= 30, u.TerritoryFromFoodKm2.ToString("F1") + " km2");
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail; } }
