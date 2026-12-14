// WildPacksCheck (v0.60.0): the wolf simulation joined to the wild layer (Core/Animals/WildPacks.cs). (saved test)
// W1 binding: a cell gets its pack back; a new cell adopts a pack nobody holds before founders are made; founders = the drawn size.
// W2 save/load: the text read back writes the same text; the loaded copy and the original, run on, stay the same (genes, rng).
// W3 feeding: meat raises a hungry pack's affinity (Taming.Feed); a full pack eats nothing and the meat is left.
// W4 a kill: the wolf is dead and gone from its pack; its packmates fear players more (Pack.Forget -> SawPackmateDie).
// W5 the response reads the pack: distances x (1 - affinity); a tolerant pack approaches to its StandM and does not run; a hit ends it.
// W6 generations: the HopelessWolves balance through the game's paths (kindness alone moves the Tameness gene little; selection by
//    play -- the bold eat the player's meat first, the shy are shot -- moves it); a cell whose pack died out gets founders again.
using System; using System.IO; using System.Linq; using HopelessBiosphere.Animals;
class WildPacksCheck {
  static int fail;
  static void Check(string w, bool ok, string d = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + w + (d.Length > 0 ? ": " + d : "")); if (!ok) fail++; }
  static string Text(WildPacks wp) { var s = new StringWriter(); wp.Save(s); return s.ToString(); }
  static double GeneMean(WildPacks wp, string gene) { double t = 0; int n = 0; foreach (var p in wp.Planet.Packs) foreach (var a in WildPacks.Living(p)) if (a.Gene.Species == Species.Wolf) { t += a.Gene.Get(gene); n++; } foreach (var a in wp.Planet.Dispersers) if (a.Alive && a.Gene.Species == Species.Wolf) { t += a.Gene.Get(gene); n++; } return n > 0 ? t / n : double.NaN; }
  static int Wolves(WildPacks wp) { return wp.Planet.Predators; }
  static int Main() {
    // W1
    var wp = new WildPacks("t", 6e4, 11);
    var p1 = wp.Bind("A", 6, 1, 2, 3); var p1b = wp.Bind("A", 3, 9, 9, 9);
    Check("W1 a cell gets its own pack back", ReferenceEquals(p1, p1b) && wp.Rebound == 1);
    Check("W1 founders = the drawn pack size, adult", WildPacks.Living(p1).Count == 6 && WildPacks.Living(p1).All(a => a.Age >= a.Lifespan * Species.Wolf.BreedingShare));
    var stray = new Pack { Id = wp.Planet.NextPackId++ }; stray.Members.Add(new Animal(Genome.Ancestral(Species.Wolf, 77), wp.Planet.NextAnimalId++) { PackId = stray.Id, Age = 300 }); wp.Planet.Packs.Add(stray);
    var p2 = wp.Bind("B", 4, 5, 5, 5);
    Check("W1 a new cell adopts the pack nobody holds", ReferenceEquals(p2, stray) && wp.Adopted == 1 && stray.DenX == 5);
    var p3 = wp.Bind("C", 2, 7, 7, 7);
    Check("W1 then founders", !ReferenceEquals(p3, p1) && !ReferenceEquals(p3, p2) && wp.Founded == 2);
    // W2
    wp.Advance(2 * Species.Wolf.YearSeconds);
    string t1 = Text(wp); var back = WildPacks.Load(new StringReader(t1), "t", 6e4); string t2 = Text(back);
    Check("W2 saved text reads back and writes the same", t1 == t2, t1.Length + " chars, " + t1.Split('\n').Length + " lines");
    wp.Advance(Species.Wolf.YearSeconds); back.Advance(Species.Wolf.YearSeconds);
    Check("W2 the loaded copy runs on the same as the original", Text(wp) == Text(back));
    // W3
    var w3 = new WildPacks("t", 6e4, 5); var fp = w3.Bind("F", 4, 0, 0, 0); foreach (var a in fp.Members) a.Hunger = 0.9;
    double a0 = Taming.PackAffinity(fp), left; double worth = w3.Feed(fp, 10, out left); double a1 = Taming.PackAffinity(fp);
    Check("W3 10 kg to a hungry pack: eaten, affinity rises", left < 1e-9 && worth > 0 && a1 > a0, a0.ToString("F4") + " -> " + a1.ToString("F4") + ", worth " + worth.ToString("F3"));
    foreach (var a in fp.Members) a.Hunger = Lifecycle.HungerFloor; double a2 = Taming.PackAffinity(fp); double worth2 = w3.Feed(fp, 10, out left);
    Check("W3 a full pack eats nothing and the meat is left", worth2 == 0 && Math.Abs(left - 10) < 1e-9 && Taming.PackAffinity(fp) == a2);
    // W4
    var kp = w3.Bind("K", 5, 0, 0, 0); var victim = WildPacks.Living(kp)[0]; var mates = WildPacks.Living(kp).Skip(1).ToList(); double f0 = mates.Average(m => m.Mind.FearOfPlayers);
    w3.Kill(victim);
    Check("W4 the killed wolf is dead and gone from its pack", !victim.Alive && !kp.Members.Contains(victim) && victim.CauseOfDeath == "killed by player");
    Check("W4 its packmates fear players more", mates.Average(m => m.Mind.FearOfPlayers) > f0, f0.ToString("F3") + " -> " + mates.Average(m => m.Mind.FearOfPlayers).ToString("F3"));
    // W5
    Check("W5 distance factor = 1 - pack affinity", Math.Abs(WildPacks.DistanceFactor(fp) - (1 - Taming.PackAffinity(fp))) < 1e-12);
    var r = new Response(ResponseRules.Wolf, new Random(3)) { Z = 0 }; r.Step(200, 1, 0.5, 0, false, 0, 1, true);
    Check("W5 a tolerant pack approaches when it notices the player (324 m)", r.State == Mood.Approach && r.TowardPlayer);
    r.Step(r.StandM - 1, 1, 0.5, 0, false, 0, 1, true);
    Check("W5 it stands at its StandM (10-30 m) facing the player, never running", r.State == Mood.Approach && r.Standing && !r.Running && r.StandM >= 10 && r.StandM <= 30, r.StandM.ToString("F1") + " m");
    r.Step(20, 1, 0.5, 0, true, 0, 1, true);
    Check("W5 a hit: it runs", r.State == Mood.Flee);
    var h = new Response(ResponseRules.Wolf, new Random(3)) { Z = 0 }; h.Step(170, 1, 0.5, 0, false, 0, 0.5, false);
    Check("W5 affinity 0.5 halves the distances: at 170 m (alert 162, flight 124) it is still unaware", h.State == Mood.Unaware); h.Step(150, 1, 0.5, 0, false, 0, 0.5, false);
    Check("W5 ... and alert at 150 m", h.State == Mood.Alert);
    // W6 the HopelessWolves balance (Tests/Animals/Tame.cs: "feeding wolves without selecting them moves the lineage essentially
    // nowhere", "while sustained selection moves it"), now through the game's own paths on 12 planets x 40 wolf years:
    //   plain: nobody fed. kind: every pack fed in full when hungry (no selection). hunter: one 5 kg item when hungry (the boldest eat
    //   it, WildPacks.Feed) and, once a wolf year, the player shoots the wolf of each pack that least tolerates people (WildPacks.Kill).
    var sw = System.Diagnostics.Stopwatch.StartNew(); int runs = 12, hunterHigher = 0, extinct = 0; double sP = 0, sK = 0, sH = 0; int nP = 0, nK = 0, nH = 0;
    for (ulong seed = 1; seed <= (ulong)runs; seed++)
    {
      var plain = new WildPacks("x", 6e4, seed * 7919); var kind = new WildPacks("x", 6e4, seed * 7919); var hunter = new WildPacks("x", 6e4, seed * 7919);
      foreach (var x in new[] { plain, kind, hunter }) for (int k = 0; k < 6; k++) x.Bind("c" + k, 6, k * 9000, 0, 0);
      double step = Species.Wolf.YearSeconds / 24;
      for (int s = 0; s < 40 * 24; s++)
      {
        plain.Advance(step); kind.Advance(step); hunter.Advance(step);
        foreach (var p in kind.Planet.Packs.ToList()) { var l = WildPacks.Living(p); if (l.Count > 0 && l[0].Gene.Species == Species.Wolf && l.Average(q => q.Hunger) > 0.5) kind.Feed(p, 9 * l.Count, out left); }
        foreach (var p in hunter.Planet.Packs.ToList())
        {
          var l = WildPacks.Living(p); if (l.Count == 0 || l[0].Gene.Species != Species.Wolf) continue;
          if (l.Average(q => q.Hunger) > 0.5) hunter.Feed(p, 5, out left);
          if (s % 24 == 12 && l.Count > 2) hunter.Kill(l.OrderBy(q => q.Mind.Affinity).First());
        }
      }
      double gp = GeneMean(plain, "Tameness"), gk = GeneMean(kind, "Tameness"), gh = GeneMean(hunter, "Tameness");
      if (!double.IsNaN(gp)) { sP += gp; nP++; } else extinct++; if (!double.IsNaN(gk)) { sK += gk; nK++; } if (!double.IsNaN(gh)) { sH += gh; nH++; }
      if (!double.IsNaN(gh) && !double.IsNaN(gk) && gh > gk) hunterHigher++;
      Console.WriteLine("  W6 planet " + seed + ": tameness gene plain " + gp.ToString("F3") + " (" + Wolves(plain) + "), kind " + gk.ToString("F3") + " (" + Wolves(kind) + "), hunter " + gh.ToString("F3") + " (" + Wolves(hunter) + ")");
    }
    double mP = sP / nP, mK = sK / nK, mH = sH / nH;
    Console.WriteLine("  W6 means: plain " + mP.ToString("F3") + ", kind " + mK.ToString("F3") + ", hunter " + mH.ToString("F3") + "; unfed planets whose wolves died out: " + extinct + " of " + runs + "; " + sw.Elapsed.TotalSeconds.ToString("F1") + " s");
    Check("W6 kindness without selection moves the gene little (kind - plain within 0.05)", Math.Abs(mK - mP) < 0.05, (mK - mP).ToString("+0.000;-0.000"));
    Check("W6 selection through play (feed the bold, shoot the shy) raises it: hunter above plain and kind on average, above kind on at least 9 of 12", mH > mP && mH > mK && hunterHigher >= 9, (mH - mP).ToString("+0.000;-0.000") + "; higher on " + hunterHigher + " of " + runs);
    // a cell whose pack died out gets a pack again (immigrants: founders), so the wild layer never shows an empty boreal forest by accident
    var ex = new WildPacks("x", 6e4, 3); var gone = ex.Bind("Z", 3, 0, 0, 0); foreach (var a in WildPacks.Living(gone)) ex.Kill(a);
    var again = ex.Bind("Z", 3, 0, 0, 0);
    Check("W6 a cell whose pack is dead gets founders again", !ReferenceEquals(gone, again) && WildPacks.Living(again).Count == 3);
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail;
  }
}
