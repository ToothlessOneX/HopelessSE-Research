// ResponseCheck (v0.59.0): the animals' measured response to the player (Core/Animals/Response.cs; research/predator_behaviour.md). (saved test)
// R1 wolf distances at full and lowest detectability (Wam et al. 2014: alert 324 first / 264 later, flight 248; cuts 300 / 225; floors).
// R2 a player walking straight at 2,000 wolves: every wolf goes Unaware -> Alert -> Flee -> Resettle -> Unaware; none comes closer;
//    run distance median 351 m and quartiles near 201 / 573 m; settle time median 480 s (Wam14).
// R3 2,000 rural coyotes: 81 % run at once, the rest leave looking back (Breck et al. 2019); a looking-back one runs as soon as the
//    player is inside 40 m (Lajeunesse 2025), within one step (one met first inside 40 m, at the 30 m floor, runs at the next step).
// R4 a hit puts an unaware animal in Flee at once. R5 deer flee at the temperature distance they are given, with no alert state.
using System; using System.Collections.Generic; using System.Linq; using HopelessBiosphere.Animals;
class ResponseCheck {
  static int fail;
  static void Check(string w, bool ok, string d = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + w + (d.Length > 0 ? ": " + d : "")); if (!ok) fail++; }
  static double Q(List<double> v, double q) { var s = v.OrderBy(x => x).ToList(); return s[(int)(q * (s.Count - 1))]; }
  static int Main() {
    var W = ResponseRules.Wolf;
    Check("R1 wolf alert 324 m first meeting, 264 m later (detect 1)", Response.AlertM(W, 1, false, 0) == 324 && Response.AlertM(W, 1, true, 0) == 264);
    Check("R1 wolf alert at lowest detectability 324-300 -> floor 30 m", Response.AlertM(W, 0, false, 0) == 30);
    Check("R1 wolf flight 248 m (detect 1), 23 m (detect 0), floor 17 m", Response.TolM(W, 1, 0, 0) == 248 && Math.Abs(Response.TolM(W, 0, 0, 0) - 23) < 1e-9 && Response.TolM(W, 0, -3, 0) == 17);
    // R2
    var rng = new Random(7); var ran = new List<double>(); var settle = new List<double>(); int bad = 0, closer = 0; double dt = 0.5, walk = 1.4;
    for (int n = 0; n < 2000; n++) {
      var r = new Response(W, rng); double d = 600, t = 0; var seen = new List<Mood> { Mood.Unaware }; double runS = W.Name == "Wolf" ? 2.7 : 2.2;
      while (t < 3600) {
        double moved = 0; var st = r.State;
        if (st == Mood.Flee) moved = runS * dt; else if (st == Mood.Resettle || st == Mood.Unaware) moved = 0.669 * dt;
        bool away = r.AwayFromPlayer; double before = d;
        d += (r.Running ? runS * dt : 0) - (seen.Contains(Mood.Resettle) ? 0 : walk * dt);   // the player walks in until the wolf has fled
        if (d < before && !seen.Contains(Mood.Alert) && st != Mood.Unaware) closer++;
        r.Step(d, 0.6, dt, moved, false); t += dt;
        if (r.State != seen[seen.Count - 1]) seen.Add(r.State);
        if (r.State == Mood.Unaware && seen.Count > 1) break;
      }
      if (!string.Join(">", seen).StartsWith("Unaware>Alert>Flee>Resettle")) { bad++; if (bad < 3) Console.WriteLine("  seq " + string.Join(">", seen)); }
      ran.Add(r.NeedM); settle.Add(r.NeedS);
    }
    Check("R2 every wolf: Unaware > Alert > Flee > Resettle (then Unaware, or Alert again if it still sees the player)", bad == 0, bad + " of 2000 differ");
    Check("R2 no wolf moves toward the player", closer == 0);
    Check("R2 run distance median 351 m (330-372)", Math.Abs(Q(ran, 0.5) - 351) < 21, Q(ran, 0.5).ToString("F0"));
    Check("R2 run distance quartiles near 201 / 573 m (+-12 %)", Math.Abs(Q(ran, 0.25) / 201 - 1) < 0.12 && Math.Abs(Q(ran, 0.75) / 573 - 1) < 0.12, Q(ran, 0.25).ToString("F0") + " / " + Q(ran, 0.75).ToString("F0"));
    Check("R2 settle time median 480 s (+-6 %)", Math.Abs(Q(settle, 0.5) / 480 - 1) < 0.06, Q(settle, 0.5).ToString("F0"));
    // R3
    var C = ResponseRules.Coyote; int runNow = 0, look = 0, lookRanBy40 = 0, lookTotal = 0;
    for (int n = 0; n < 2000; n++) {
      var r = new Response(C, rng); double d = 400; Mood first = Mood.Unaware; bool wasLook = false; double ranAt = -1; int inside = 0;
      for (int s = 0; s < 4000 && d > 0; s++) {
        var b = r.State; r.Step(d, 0.6, dt, r.State == Mood.LeaveLooking && !r.Standing ? 0.562 * dt : 0, false);
        if (b != r.State && (r.State == Mood.Flee || r.State == Mood.LeaveLooking) && first == Mood.Unaware) first = r.State;
        if (r.State == Mood.LeaveLooking) { wasLook = true; if (d < 40) inside++; }
        if (wasLook && r.State == Mood.Flee) { ranAt = d; break; }
        if (first == Mood.Flee) break;
        d -= walk * dt;   // the player keeps walking in
      }
      if (first == Mood.Flee) runNow++; else if (first == Mood.LeaveLooking) { look++; lookTotal++; if (ranAt > 0 && inside <= 1) lookRanBy40++; }
    }
    double f = runNow / 2000.0;
    Check("R3 coyotes that run at once 81 % (78-84)", f > 0.78 && f < 0.84, (100 * f).ToString("F1") + " %");
    Check("R3 the rest leave looking back", runNow + look == 2000, look.ToString());
    Check("R3 every looking-back coyote runs within one step of the player being inside 40 m", lookRanBy40 == lookTotal, lookRanBy40 + " of " + lookTotal);
    // R4
    var h = new Response(W, rng); h.Step(5000, 1, dt, 0, true);
    Check("R4 a hit: Flee at once, far from the player", h.State == Mood.Flee);
    // R5
    var dr = new Response(ResponseRules.Deer, rng); dr.Step(60, 1, dt, 0, false, 49); var a = dr.State; dr.Step(48, 1, dt, 0, false, 49);
    Check("R5 deer: no alert at 60 m, flight at 48 m < 49 m FID", a == Mood.Unaware && dr.State == Mood.Flee);
    Check("R6 detectability from the player's speed: still/crouched 0.3, walking 0.6, running 1.0", Response.DetectFromSpeed(0, false) == 0.3 && Response.DetectFromSpeed(3, true) == 0.3 && Response.DetectFromSpeed(1.4, false) == 0.6 && Response.DetectFromSpeed(6, false) == 1);
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail;
  }
}
