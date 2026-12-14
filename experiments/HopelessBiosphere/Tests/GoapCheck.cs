// GoapCheck (v0.67.0): the GOAP planner measured against a brute-force reference. (saved test)
// Built twice: -define:HE tests HopelessEncounters' planner unchanged (Core/People/GoapHE.cs, the baseline), no define tests ours
// (Core/People/Goap.cs). Same checks, same seeds, so the two runs compare directly.
// P1 1000 random problems (6 flags, 1 count, 6-14 actions, 1-3 goal conditions, costs 1-30 s): when the reference (exhaustive
//    cheapest-first over states, no budget) finds a plan, the planner finds one, it is VALID (replayed from the start, every action's
//    preconditions hold and the goal holds at the end) and OPTIMAL (same cost); when the reference proves none, the planner says none.
// P2 the NPC day problem (the city's own actions: walk between 8 places, sleep, eat, wash, work, ...): every goal from 50 start states
//    is planned within the node budget, validly and optimally.
// P3 the same problem planned twice gives the same plan (deterministic).
// P4 Best() picks the more important goal however far; between comparable weights, the cheaper.
// P5 an agent replans when its current action's preconditions stop holding, and follows a plan to the end.
using System; using System.Collections.Generic; using System.Linq;
#if HE
using HopelessBiosphere.People.HE;
#else
using HopelessBiosphere.People;
#endif
class GoapCheck {
  static int fail; static readonly List<string> fails = new List<string>();
  static void Check(string w, bool ok, string d = "") { if (!ok) { fail++; if (fails.Count < 30) fails.Add(w + (d.Length > 0 ? ": " + d : "")); } }

  // ---- the reference: exhaustive cheapest-first (Dijkstra) over states; counts capped at 12 so the space is finite
  static float Reference(WorldState start, Goal goal, IList<GoapAction> acts, out bool found)
  {
    found = false; var best = new Dictionary<string, float>(); var open = new SortedSet<Tuple<float, int>>(); var states = new List<WorldState>(); int seq = 0;
    states.Add(start); best[start.Signature()] = 0; open.Add(Tuple.Create(0f, 0)); var dist = new List<float> { 0f };
    while (open.Count > 0)
    {
      var top = open.Min; open.Remove(top); var s = states[top.Item2]; float d = top.Item1;
      if (d > best[s.Signature()]) continue;
      if (goal.SatisfiedBy(s)) { found = true; return d; }
      foreach (var a in acts)
      {
        if (!a.IsApplicable(s)) continue; var n = a.Apply(s); if (n.Get("n") > 12) continue;
        string k = n.Signature(); float nd = d + Math.Max(0f, a.Cost); float old;
        if (best.TryGetValue(k, out old) && old <= nd) continue;
        best[k] = nd; states.Add(n); seq++; open.Add(Tuple.Create(nd, states.Count - 1));
      }
    }
    return float.NaN;
  }
  static bool Valid(WorldState start, Goal goal, GoapPlan p, out float cost)
  {
    cost = 0; var s = start.Clone();
    foreach (var a in p.Actions) { if (!a.IsApplicable(s)) return false; s = a.Apply(s); cost += Math.Max(0f, a.Cost); }
    return goal.SatisfiedBy(s);
  }

  // ---- the NPC day problem: places, needs, the actions the city will use
  static readonly string[] Places = { "bed", "mess", "wash", "toilet", "work", "lounge", "locker", "outside" };
  static List<GoapAction> DayActions(Random r)
  {
    var l = new List<GoapAction>();
    for (int i = 0; i < Places.Length; i++) l.Add(new GoapAction("walk to " + Places[i], 20 + r.Next(100)).Sets("at", i + 1));   // travel seconds differ by layout
    l.Add(new GoapAction("sleep", 28800).Needs("at", Compare.Eq, 1).Sets("tired", 0).SetsFlag("rested"));
    l.Add(new GoapAction("get a meal", 60).Needs("at", Compare.Eq, 2).Needs("has_meal", Compare.Eq, 0).SetsFlag("has_meal"));
    l.Add(new GoapAction("eat", 900).Needs("at", Compare.Eq, 2).NeedsFlag("has_meal").SetsFlag("has_meal", false).Sets("hungry", 0).SetsFlag("fed"));
    l.Add(new GoapAction("shower", 600).Needs("at", Compare.Eq, 3).NeedsFlag("in_work_clothes", false).Sets("dirty", 0).SetsFlag("clean"));
    l.Add(new GoapAction("use the toilet", 240).Needs("at", Compare.Eq, 4).Sets("bladder", 0).SetsFlag("relieved"));
    l.Add(new GoapAction("change into work clothes", 120).Needs("at", Compare.Eq, 7).NeedsFlag("in_work_clothes", false).SetsFlag("in_work_clothes"));
    l.Add(new GoapAction("change out of work clothes", 120).Needs("at", Compare.Eq, 7).NeedsFlag("in_work_clothes").SetsFlag("in_work_clothes", false));
    l.Add(new GoapAction("work a shift", 14400).Needs("at", Compare.Eq, 5).NeedsFlag("in_work_clothes").Needs("hungry", Compare.Eq, 0).Adds("shifts", 1).SetsFlag("worked").Sets("hungry", 1).Sets("dirty", 1));
    l.Add(new GoapAction("relax", 1800).Needs("at", Compare.Eq, 6).SetsFlag("relaxed"));
    l.Add(new GoapAction("take a walk", 1200).Needs("at", Compare.Eq, 8).SetsFlag("relaxed").Sets("tired", 1));
    return l;
  }
  static List<Goal> DayGoals()
  {
    return new List<Goal> {
      new Goal("sleep", 5).WantsFlag("rested"), new Goal("eat", 4).WantsFlag("fed"), new Goal("relieve", 4.5f).WantsFlag("relieved"),
      new Goal("work", 3).Wants("shifts", Compare.Ge, 1), new Goal("wash", 2).WantsFlag("clean"), new Goal("relax", 1).WantsFlag("relaxed"),
      new Goal("work then wash", 2.5f).Wants("shifts", Compare.Ge, 1).WantsFlag("clean"),
      new Goal("a whole day", 6).Wants("shifts", Compare.Ge, 1).WantsFlag("clean").WantsFlag("fed").WantsFlag("rested") };
  }

  static int Main()
  {
    var sw = System.Diagnostics.Stopwatch.StartNew();
    // ---------------- P1 random problems
    var rng = new Random(20261104); int solvable = 0, unsolvable = 0, found = 0, valid = 0, optimal = 0, falseNone = 0, exhausted = 0, wrongImpossible = 0; long nodes = 0; double worstRatio = 1;
    string[] flags = { "a", "b", "c", "d", "e", "f" };
    for (int t = 0; t < 1000; t++)
    {
      int na = 6 + rng.Next(9); var acts = new List<GoapAction>();
      for (int i = 0; i < na; i++)
      {
        var a = new GoapAction("act" + i, 1 + rng.Next(30));
        int np = rng.Next(3); for (int k = 0; k < np; k++) { if (rng.Next(5) == 0) a.Needs("n", Compare.Ge, 1 + rng.Next(3)); else a.NeedsFlag(flags[rng.Next(6)], rng.Next(3) != 0); }
        int ne = 1 + rng.Next(2); for (int k = 0; k < ne; k++) { int w = rng.Next(6); if (w == 0) a.Adds("n", 1 + rng.Next(2)); else if (w == 1) a.Sets("n", 0); else a.SetsFlag(flags[rng.Next(6)], rng.Next(4) != 0); }
        acts.Add(a);
      }
      var start = new WorldState(); foreach (var f in flags) if (rng.Next(3) == 0) start.SetFlag(f);
      var goal = new Goal("g" + t); int ng = 1 + rng.Next(3); for (int k = 0; k < ng; k++) { if (rng.Next(4) == 0) goal.Wants("n", Compare.Ge, 1 + rng.Next(4)); else goal.WantsFlag(flags[rng.Next(6)], rng.Next(4) != 0); }
      bool rf; float rc = Reference(start, goal, acts, out rf);
      var p = GoapPlanner.Plan(start, goal, acts); nodes += p.NodesExpanded; if (p.Exhausted) exhausted++;
      if (rf)
      {
        solvable++; if (!p.Found) { falseNone++; Check("P1 solvable problem planned", false, "#" + t + " ref cost " + rc + (p.Exhausted ? " (search truncated, " + p.NodesExpanded + " nodes)" : " (said impossible)")); continue; }
        found++; float c; bool ok = Valid(start, goal, p, out c); if (ok) valid++; else Check("P1 plan valid", false, "#" + t + ": " + p);
        if (ok && Math.Abs(c - rc) < 1e-3) optimal++; else if (ok) { worstRatio = Math.Max(worstRatio, c / rc); }
      }
      else { unsolvable++; if (p.Found) Check("P1 no plan where none exists", false, "#" + t); else if (!p.Exhausted) { } else wrongImpossible++; }
    }
    Console.WriteLine("  P1: " + solvable + " solvable: found " + found + ", valid " + valid + ", optimal " + optimal + " (worst " + worstRatio.ToString("F2") + "x the optimum); " + unsolvable + " unsolvable (" + wrongImpossible + " only 'truncated'); " + (nodes / 1000.0).ToString("F0") + " nodes a plan on average; " + exhausted + " truncated");
    Check("P1 every solvable problem is planned", falseNone == 0, falseNone + " of " + solvable + " missed");
    Check("P1 every plan is optimal", optimal == found, (found - optimal) + " of " + found + " cost more than the optimum (worst " + worstRatio.ToString("F2") + "x)");
    // ---------------- P2 the NPC day problem
    var perGoal = new Dictionary<string, int>(); double planMs = 0, maxMs = 0; int dayPlans = 0, dayFound = 0, dayOpt = 0, dayRefFound = 0; long dayNodes = 0; int dayMaxNodes = 0; string dayMiss = "";
    var dr = new Random(7);
    for (int t = 0; t < 50; t++)
    {
      var acts = DayActions(dr); var start = new WorldState().Set("at", 1 + dr.Next(8)).Set("hungry", dr.Next(2)).Set("dirty", dr.Next(2)).Set("tired", dr.Next(2)).SetFlag("in_work_clothes", dr.Next(2) == 1);
      foreach (var g in DayGoals())
      {
        bool rf; float rc = Reference(start, g, acts, out rf); var tp = System.Diagnostics.Stopwatch.StartNew(); var p = GoapPlanner.Plan(start, g, acts); planMs += tp.Elapsed.TotalMilliseconds; maxMs = Math.Max(maxMs, tp.Elapsed.TotalMilliseconds); dayPlans++; dayNodes += p.NodesExpanded; dayMaxNodes = Math.Max(dayMaxNodes, p.NodesExpanded); int pg; perGoal.TryGetValue(g.Name, out pg); perGoal[g.Name] = Math.Max(pg, p.NodesExpanded);
        if (!rf) continue; dayRefFound++;
        if (!p.Found) { if (dayMiss.Length < 160) dayMiss += " " + g.Name + (p.Exhausted ? "(truncated " + p.NodesExpanded + ")" : "(none)"); continue; }
        dayFound++; float c; if (Valid(start, g, p, out c) && Math.Abs(c - rc) < 1e-3) dayOpt++;
      }
    }
    Console.WriteLine("  P2: " + dayRefFound + " solvable day plans: found " + dayFound + ", optimal " + dayOpt + "; " + (dayNodes / (double)dayPlans).ToString("F0") + " nodes a plan, most " + dayMaxNodes + "; planner " + (planMs / dayPlans).ToString("F2") + " ms a plan, most " + maxMs.ToString("F1") + " ms");
    Console.WriteLine("  P2 most nodes per goal: " + string.Join(", ", perGoal.Select(kv => kv.Key + " " + kv.Value)));
    Check("P2 every day goal planned", dayFound == dayRefFound, (dayRefFound - dayFound) + " missed:" + dayMiss);
    Check("P2 every day plan optimal", dayOpt == dayFound, (dayFound - dayOpt) + " not optimal");
    // ---------------- P3 deterministic
    { var a1 = DayActions(new Random(3)); var a2 = DayActions(new Random(3)); var s = new WorldState().Set("at", 2).Set("hungry", 1); var g = DayGoals()[7];
      var p1 = GoapPlanner.Plan(s, g, a1); var p2 = GoapPlanner.Plan(s, g, a2); Check("P3 deterministic", p1.ToString() == p2.ToString(), p1 + " vs " + p2); }
    // ---------------- P4 Best()
    { var acts = new List<GoapAction> { new GoapAction("near", 5).SetsFlag("x"), new GoapAction("far", 500).SetsFlag("y"), new GoapAction("far2", 400).SetsFlag("z") };
      var goals = new List<Goal> { new Goal("cheap but minor", 1).WantsFlag("x"), new Goal("important and far", 3).WantsFlag("y") };
      var b = GoapPlanner.Best(new WorldState(), goals, acts); Check("P4 importance wins over distance", b.Found && b.Goal.Name == "important and far", b.ToString());
      var goals2 = new List<Goal> { new Goal("far", 2).WantsFlag("y"), new Goal("nearer, about as important", 2.1f).WantsFlag("z") };
      var b2 = GoapPlanner.Best(new WorldState(), goals2, acts); Check("P4 comparable weights: the cheaper", b2.Found && b2.Goal.Name == "nearer, about as important", b2.ToString()); }
    // ---------------- P5 agent
    { var ag = new GoapAgent("npc"); ag.Actions = DayActions(new Random(1)); ag.Goals = new List<Goal> { new Goal("eat", 4).WantsFlag("fed") };
      var s = new WorldState().Set("at", 1); var a = ag.Think(s); Check("P5 first step walks to the mess", a != null && a.Name == "walk to mess", a == null ? "null" : a.Name);
      s = a.Apply(s); ag.Finished(); a = ag.Think(s); Check("P5 then gets a meal", a != null && a.Name == "get a meal", a == null ? "null" : a.Name);
      s.Set("at", 6); a = ag.Think(s); Check("P5 replans when moved away", a != null && a.Name == "walk to mess", a == null ? "null" : a.Name);
      int steps = 0; while (a != null && steps < 10) { s = a.Apply(s); ag.Finished(); a = ag.Think(s); steps++; } Check("P5 reaches the goal", s.Flag("fed"), s.ToString()); }
    Console.WriteLine("  " + sw.Elapsed.TotalSeconds.ToString("F1") + " s");
    foreach (var f in fails) Console.WriteLine("FAIL " + f);
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail;
  }
}
