using System;
using System.Collections.Generic;
using ProcSys3.Core;

class DiscTests
{
    static int fails = 0;
    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + what);
        if (!ok) fails++;
    }

    static void Main()
    {
        // ---- 1. the existing behaviour must be untouched -----------------------
        var d = new Discovery();
        Check(!d.HasSystem(5) && !d.HasBody(50), "nothing is known in a fresh record");
        d.AddBody(50, 5);
        Check(d.HasBody(50) && d.HasSystem(5), "visiting a body knows it and its system");
        Check(d.Dirty, "visiting dirties the save");
        Check(d.SystemCount == 1 && d.BodyCount == 1, "counts reflect the visit");
        Check(d.WasVisitedBody(50), "and it reads as actually visited");

        // ---- 2. an authored / foreign body is known without going there --------
        var a = new Discovery();
        a.Dirty = false;
        Check(a.MarkPreKnownBody(7, 0), "marking an authored body is a change");
        Check(a.HasBody(7), "an authored body answers HasBody -- the map will draw it");
        Check(a.HasSystem(0), "and its system answers HasSystem -- no 'unexplored' message");
        Check(!a.WasVisitedBody(7), "but it is NOT recorded as visited");
        Check(a.IsPreKnownBody(7), "it reports as pre-known, so a panel can say so");
        Check(!a.Dirty, "*** marking it does NOT dirty the save -- derived state is not player state");
        Check(a.SystemCount == 0 && a.BodyCount == 0, "and it does not inflate the explored count");
        Check(a.VisibleSystemCount == 1, "but it IS visible");

        // ---- 3. THE POINT: it must never reach the save file -------------------
        var lines = new List<string>(a.ToLines());
        bool leaked = false;
        foreach (var l in lines) if (l == "B7" || l == "S0") leaked = true;
        Check(!leaked, "*** a pre-known body is NEVER written to the player's record");

        // ---- 4. visiting a pre-known body still earns it ----------------------
        a.AddBody(7, 0);
        Check(a.WasVisitedBody(7), "a pre-known body can still be genuinely visited");
        Check(!a.IsPreKnownBody(7), "and then stops reporting as merely pre-known");
        Check(a.Dirty, "that visit DOES dirty the save");
        bool wrote = false;
        foreach (var l in a.ToLines()) if (l == "B7") wrote = true;
        Check(wrote, "and now it is written, because the player earned it");

        // ---- 5. reload must not resurrect another mod's bodies ----------------
        var r = new Discovery();
        r.MarkPreKnownBody(11, 1);                       // this session's world has it
        r.AddBody(22, 2);                                // the player found this one
        var saved = r.ToLines();

        var next = new Discovery();                      // next load: the other mod is GONE
        next.FromLines(saved, 100, 100);                 // so nothing is marked pre-known
        Check(next.HasBody(22), "the player's own find survives a reload");
        Check(!next.HasBody(11), "*** a body that only existed because of another mod is GONE after reload");

        // ---- 6. FromLines must not wipe what the world established ------------
        var w = new Discovery();
        w.MarkPreKnownBody(33, 3);
        w.FromLines(saved, 100, 100);
        Check(w.HasBody(33), "FromLines does not clear pre-known entries established first");
        Check(w.HasBody(22), "and still loads the player's record");

        // ---- 7. ClearPreKnown drops only derived state ------------------------
        w.Dirty = false;
        w.ClearPreKnown();
        Check(!w.HasBody(33), "ClearPreKnown drops the derived body");
        Check(w.HasBody(22), "and leaves the player's find alone");
        Check(!w.Dirty, "and does not dirty the save");

        // ---- 8. Systems enumerates the union ---------------------------------
        var e = new Discovery();
        e.AddSystem(4);
        e.MarkPreKnownSystem(0);
        var got = new List<int>(e.Systems); got.Sort();
        Check(got.Count == 2 && got[0] == 0 && got[1] == 4,
              "Systems lists found AND pre-known, so the authored system is navigable");
        var only = new List<int>(e.VisitedSystems);
        Check(only.Count == 1 && only[0] == 4, "VisitedSystems stays the earned-only list");

        // ---- 9. no double counting -------------------------------------------
        var dup = new Discovery();
        dup.AddSystem(9); dup.MarkPreKnownSystem(9);
        Check(dup.VisibleSystemCount == 1, "a system both found and pre-known counts once");
        var dl = new List<int>(dup.Systems);
        Check(dl.Count == 1, "and is enumerated once");

        // ---- 10. Version bumps so the screen redraws -------------------------
        var v = new Discovery();
        int v0 = v.Version;
        v.MarkPreKnownBody(1, 1);
        Check(v.Version > v0, "marking pre-known bumps Version so the map redraws");
        int v1 = v.Version;
        v.MarkPreKnownBody(1, 1);
        Check(v.Version == v1, "and marking the same thing twice does not");

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL PASS" : (fails + " FAILED"));
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
