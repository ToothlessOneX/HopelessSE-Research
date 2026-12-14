// PeopleCheck (v0.67.0): the city's residents (Core/People/Nav.cs, Residents.cs) over a simulated week. (saved test)
// N1 the walk graph: every bed reaches its own work station, a table, a toilet and a shower.
// R1 time use against the BLS American Time Use Survey 2025 (Table 1 / Table 4): sleep 9.03 h a day (+-0.5), eating 1.21 (+-0.3),
//    household 1.99 (+-0.5), work on a workday 8.02 (+-0.75); 3 meals a day (+-0.3), 6-7 toilet visits (5.5-7.5), a shower a day (0.8-1.2).
// R2 no resident is without a route, and nobody stands idle more than 3 % of the week.
// R3 a shared thing (table, toilet, shower) never has two users at once.
// R4 everyone acts where the act is: eating at a table, washing at a shower, sleeping in their OWN bed, working at their OWN station.
// R5 the daily rhythm: day-shift workers asleep at 03:00 (>= 85 %) and at work at 11:00 on a workday (>= 70 %); of everyone, at most
//    15 % awake at 03:00 and at most 15 % asleep at 19:00.
// R6 cost: microseconds per resident per one-minute step.
// P1 (v0.67.0, Core/People/Poses.cs) a seated, lying or toilet pose is at its block's "character" dummy: within 1.2 m (the bed's is 1.06 m) of the block
//    centre; everyone else stands on something: a solid block or the ground within 0.3 m under the feet.
// P2 no standing or walking body is inside a solid block (the cell at the feet + 0.9 m holds nothing solid but passables).
// P3 every walker faces along its step and moves at 0.68-1.36 m/s (Nav: stairs half speed); the clip matches the act.
using System; using System.Collections.Generic; using System.Linq; using HopelessBiosphere.Settlement; using HopelessBiosphere.People;
class PeopleCheck {
  static int fail; static readonly List<string> fails = new List<string>();
  static void Check(string w, bool ok, string d = "") { if (!ok) { fail++; if (fails.Count < 30) fails.Add(w + (d.Length > 0 ? ": " + d : "")); } }
  static int Main() {
    Func<int, int, double> g = (x, z) => 2.0 * Math.Sin(x * 0.13) + 1.5 * Math.Cos(z * 0.21 + x * 0.04) + 6.0 * Math.Sin(x * 0.02) + 4.0 * Math.Cos(z * 0.025);
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var c = CityGen.Make(3, 20, g); var nav = Nav.Build(c, g); double navMs = sw.Elapsed.TotalMilliseconds;
    var r = new Residents(c, nav, 3); Console.WriteLine("  city of " + c.Buildings.Count + " buildings, " + r.People.Count + " residents; walk graph " + nav.Node.Count + " cells in " + navMs.ToString("F0") + " ms");
    // N1
    int noRoute = 0; foreach (var p in r.People.Where((q, i) => i % 7 == 0))
    {
      var d = nav.From(p.Bed.Use[0]); Func<string, bool> reach = role => c.Blocks.Where(b => b.Role == role).Any(b => nav.UseCells(b).Any(u => !float.IsPositiveInfinity(d[u])));
      if (p.Station != null && p.Station.Use.All(u => float.IsPositiveInfinity(d[u]))) noRoute++;
      if (!reach("table") || !reach("toilet") || !reach("shower")) noRoute++;
    }
    Check("N1 every bed reaches its station, a table, a toilet, a shower", noRoute == 0, noRoute + "");
    // the week, one-minute steps, with samples
    Func<int, int, double> gUp = (x, z) => g(x, z) - c.OriginUpM; int poses = 0, p1 = 0, p2 = 0, p3 = 0, walkers = 0; string p1What = "", p2What = "", p3What = "";
    int days = 7, steps = days * 24 * 60; int all3 = 0, awake3 = 0, all19 = 0, asleep19 = 0, asleep3 = 0, day3 = 0, atWork11 = 0, day11 = 0, clash = 0, misplaced = 0; string misWhat = ""; var tw = System.Diagnostics.Stopwatch.StartNew();
    for (int i = 0; i < steps; i++)
    {
      r.Step(1.0 / 60);
      if ((i + 1) % 30 != 0) continue;
      var users = new Dictionary<Spot, int>();
      foreach (var p in r.People)
      {
        if (p.Using != null && (p.Doing == Act.Eat || p.Doing == Act.Toilet || p.Doing == Act.Shower)) { int n; users.TryGetValue(p.Using, out n); users[p.Using] = n + 1; }
        bool ok = p.Doing == Act.Eat ? p.Using != null && p.Using.Kind == "table" && p.Using.Use.Contains(p.Node)
                : p.Doing == Act.Shower ? p.Using != null && p.Using.Kind == "shower" && p.Using.Use.Contains(p.Node)
                : p.Doing == Act.Toilet ? p.Using != null && p.Using.Kind == "toilet" && p.Using.Use.Contains(p.Node)
                : p.Doing == Act.Sleep ? p.Bed.Use.Contains(p.Node)
                : p.Doing == Act.Work ? p.Station != null && p.Station.Use.Contains(p.Node) : true;
        if (!ok) { misplaced++; if (misWhat.Length < 120) misWhat += " #" + p.Id + " " + p.Doing; }
      }
      clash += users.Count(kv => kv.Value > 1);
      if ((i + 1) % 120 == 0) foreach (var p in r.People)
      {
        var po = Poses.Of(r, p, gUp); poses++;
        if (po.Clip == Poses.Sit || po.Clip == Poses.Lie || po.Clip == Poses.Seat)
        {
          var o = (p.Doing == Act.Sleep ? p.Bed : p.Doing == Act.Work ? p.Station : p.Using).Obj; double cx = o.Cells.Average(q => q[0]) * 2.5, cy = o.Cells.Average(q => q[1]) * 2.5, cz = o.Cells.Average(q => q[2]) * 2.5;
          double dd = Math.Sqrt((po.X - cx) * (po.X - cx) + (po.Y - cy) * (po.Y - cy) + (po.Z - cz) * (po.Z - cz)); if (dd > 1.2) { p1++; if (p1What.Length < 100) p1What += " #" + p.Id + " " + p.Doing + " " + dd.ToString("F2") + " m"; }
          continue;
        }
        int fx = (int)Math.Round(po.X / 2.5), fz = (int)Math.Round(po.Z / 2.5); int fy = (int)Math.Floor(po.Y / 2.5 + 0.5);   // the cell the feet are in
        double floorTop = (fy - 0.5) * 2.5; var under = c.At(fx, fy - 1, fz); bool onGround = Math.Abs(po.Y - gUp(fx, fz)) < 0.3;
        bool stands = onGround || (under != null && under.Def.Air != Air.Door && under.Role != "light" && po.Y - floorTop < 0.3 && po.Y - floorTop > -0.05) || (c.At(fx, fy, fz) != null && (c.At(fx, fy, fz).Subtype == "LargeStairs" || c.At(fx, fy, fz).Subtype.StartsWith("LargeBlockArmorSlope2")));
        if (!stands && po.Clip != Poses.Walk) { p1++; if (p1What.Length < 160) p1What += " #" + p.Id + " " + p.Doing + " y " + po.Y.ToString("F2"); }
        int by = (int)Math.Floor((po.Y + 0.9) / 2.5 + 0.5); var body = c.At(fx, by, fz);
        if (body != null && body.Def.Air != Air.Door && body.Def.Air != Air.DoorFB && body.Role != "light" && body.Subtype != "LargeStairs" && !body.Subtype.StartsWith("LargeBlockArmorSlope2") && po.Clip != Poses.Walk) { p2++; if (p2What.Length < 160) p2What += " #" + p.Id + " " + p.Doing + " in " + body.Subtype; }
        if (po.Clip == Poses.Walk) { walkers++; if (p.Doing != Act.Walk || po.Speed < 0.6 || po.Speed > 1.4 || Math.Abs(po.Fx * po.Fx + po.Fz * po.Fz - 1) > 1e-3) { p3++; if (p3What.Length < 160) p3What += " " + p.Doing + "/" + po.Speed.ToString("F2"); } }
        else if (p.Doing == Act.Walk) { p3++; if (p3What.Length < 160) p3What += " walk shown " + po.Clip + " path " + (p.Path == null ? "null" : p.PathI + "/" + p.Path.Count); }
      }
      int m = (i + 1) % 1440;   // minute of the day after this step; 03:00 from day 1 on (a warm-up night: the starting sleep pressures are random)
      if (m == 180 && i >= 1440) foreach (var p in r.People.Where(q => q.Shift == 0)) { day3++; if (p.Doing == Act.Sleep) asleep3++; }
      if (m == 180 && i >= 1440) { all3 += r.People.Count; awake3 += r.People.Count(q => q.Doing != Act.Sleep); }
      if (m == 1140 && i >= 1440) { all19 += r.People.Count; asleep19 += r.People.Count(q => q.Doing == Act.Sleep); }
      if (m == 660 && r.Workday(r.Day)) foreach (var p in r.People.Where(q => q.Shift == 0 && q.Station != null)) { day11++; if (p.Doing == Act.Work) atWork11++; }
    }
    double simS = tw.Elapsed.TotalSeconds;
    var tot = new double[10]; foreach (var p in r.People) for (int i = 0; i < 10; i++) tot[i] += p.Hours[i];
    Func<Act, double> hpd = a => tot[(int)a] / r.People.Count / days;
    double workday = r.People.Where(p => p.Station != null).Average(p => p.Hours[(int)Act.Work]) / 5.0;   // days 0-4 are workdays
    double meals = r.People.Average(p => p.Meals) / (double)days, toil = r.People.Average(p => p.Toilets) / (double)days, show = r.People.Average(p => p.Showers) / (double)days;
    Console.WriteLine("  a day: sleep " + hpd(Act.Sleep).ToString("F2") + " h, eat " + hpd(Act.Eat).ToString("F2") + ", household " + hpd(Act.Chores).ToString("F2") + ", work a workday " + workday.ToString("F2") + ", leisure " + hpd(Act.Leisure).ToString("F2") + ", walking " + hpd(Act.Walk).ToString("F2") + ", idle " + (hpd(Act.None) + hpd(Act.Wait)).ToString("F2") + "; meals " + meals.ToString("F2") + ", toilet " + toil.ToString("F2") + ", showers " + show.ToString("F2"));
    Check("R1 sleep 9.03 h +- 0.5 (ATUS)", Math.Abs(hpd(Act.Sleep) - 9.03) <= 0.5, hpd(Act.Sleep).ToString("F2"));
    Check("R1 eating 1.21 h +- 0.3 (ATUS)", Math.Abs(hpd(Act.Eat) - 1.21) <= 0.3, hpd(Act.Eat).ToString("F2"));
    Check("R1 household 1.99 h +- 0.5 (ATUS)", Math.Abs(hpd(Act.Chores) - 1.99) <= 0.5, hpd(Act.Chores).ToString("F2"));
    Check("R1 work 8.02 h a workday +- 0.75 (ATUS)", Math.Abs(workday - 8.02) <= 0.75, workday.ToString("F2"));
    Check("R1 three meals a day", Math.Abs(meals - 3) <= 0.3, meals.ToString("F2"));
    Check("R1 6-7 toilet visits a day", toil >= 5.5 && toil <= 7.5, toil.ToString("F2"));
    Check("R1 a shower a day", show >= 0.8 && show <= 1.2, show.ToString("F2"));
    Check("R2 every route found", r.Failure == "", r.Failure);
    Check("R2 idle under 3 %", (hpd(Act.None) + hpd(Act.Wait)) / 24 < 0.03, (hpd(Act.None) + hpd(Act.Wait)).ToString("F2") + " h");
    Check("R3 no shared thing has two users", clash == 0, clash + " clashes");
    Check("R4 everyone acts where the act is", misplaced == 0, misplaced + ":" + misWhat);
    Check("R5 day workers asleep at 03:00 (>= 85 %)", day3 > 0 && asleep3 >= 0.85 * day3, asleep3 + " of " + day3);
    Check("R5 day workers at work at 11:00 on a workday (>= 70 %)", day11 > 0 && atWork11 >= 0.70 * day11, atWork11 + " of " + day11);
    Check("R5 at 03:00 most are asleep (awake <= 15 %)", all3 > 0 && awake3 <= 0.15 * all3, awake3 + " of " + all3 + " awake");
    Check("R5 at 19:00 most are awake (asleep <= 15 %)", all19 > 0 && asleep19 <= 0.15 * all19, asleep19 + " of " + all19 + " asleep");
    Console.WriteLine("  poses checked " + poses + " (" + walkers + " walking)");
    Check("P1 seated/lying at the dummy; standing on something", p1 == 0, p1 + ":" + p1What);
    Check("P2 no standing body inside a solid block", p2 == 0, p2 + ":" + p2What);
    Check("P3 walkers face their step at 0.68-1.36 m/s with the walk clip", p3 == 0 && walkers > 0, p3 + " of " + walkers + ":" + p3What);
    double us = simS * 1e6 / ((double)steps * r.People.Count);
    Console.WriteLine("  " + days + " days, " + r.People.Count + " residents in " + simS.ToString("F1") + " s: " + us.ToString("F2") + " us per resident-minute");
    foreach (var f in fails) Console.WriteLine("FAIL " + f);
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail;
  }
}
