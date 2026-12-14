using System;
using System.Collections.Generic;
using ProcSys3.Core;

// Replicates EXACTLY the composition GalaxyMapBridge.Build performs, minus the game types:
// supplied bodies in systems 0..k, then the exterior catalogue offset past them.
// The thing under test is the index arithmetic -- a collision here draws two systems as one.
class OffsetTests
{
    static int fails = 0;
    static void Check(bool ok, string what)
    { Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + what); if (!ok) fails++; }

    static SuppliedBody S(string n, int sys, double r)
    {
        var s = new SuppliedBody();
        s.Name = n; s.Subtype = "Gen_" + n; s.System = sys; s.RadiusM = r; s.ParentSupplied = -1;
        return s;
    }

    static void Main()
    {
        // v2's world: 3 systems (0,1,2) with bodies in each -- SystemCount up to 5 is supported
        var supplied = new List<SuppliedBody> {
            S("Earth", 0, 30000), S("Mars", 0, 22000),
            S("AlphaA", 1, 28000),
            S("BetaA", 2, 31000), S("BetaB", 2, 19000),
        };

        // v2's stars, one per system
        int worldStars = 3;

        var frame = CatalogueFrame.FromV2Config("exterior", 60000, 120000, 0.45, 30000, 20000000);
        List<Star> exStars;
        var exterior = Catalogue.Build(frame, 777UL, 12, 6, frame.GalaxySpacing, 1000000.0, 1.6, out exStars);

        Console.WriteLine("        world stars " + worldStars + ", exterior systems " + exStars.Count
                          + ", exterior bodies " + exterior.Count);

        // ---- the offset, exactly as the bridge does it ----
        int baseSystem = worldStars;
        for (int i = 0; i < exterior.Count; i++)
        { var b = exterior[i]; b.System += baseSystem; exterior[i] = b; }

        var stars = new List<Star>();
        for (int i = 0; i < worldStars; i++) { var st = new Star(); st.Index = i; stars.Add(st); }
        for (int i = 0; i < exStars.Count; i++) { var st = exStars[i]; st.Index += baseSystem; stars.Add(st); }

        // ---- 1. star indices are dense and unique ----
        var seen = new HashSet<int>();
        bool dense = true;
        for (int i = 0; i < stars.Count; i++)
        { if (!seen.Add(stars[i].Index)) dense = false; if (stars[i].Index != i) dense = false; }
        Check(dense, "*** every star index is unique and equals its position -- no two systems collide");

        // ---- 2. no exterior body claims a world system ----
        bool trespass = false;
        foreach (var b in exterior) if (b.System < worldStars) trespass = true;
        Check(!trespass, "*** no exterior body claims one of v2's own system indices");

        // ---- 3. every body's system has a star (MapHost indexes s_reach by System) ----
        List<int> pk;
        var bodies = WorldMerge.Merge(supplied, exterior, out pk);
        bool orphan = false;
        foreach (var b in bodies) if (b.System < 0 || b.System >= stars.Count) orphan = true;
        Check(!orphan, "*** every body's System indexes a real star -- none would be skipped by the reach pass");

        // ---- 4. supplied bodies keep indices 0..n-1 ----
        bool stable = true;
        for (int i = 0; i < supplied.Count; i++)
            if (bodies[i].Name != supplied[i].Name || bodies[i].Graft == null) stable = false;
        Check(stable, "supplied bodies still occupy 0..n-1 with their grafts");
        Check(pk.Count == supplied.Count, "and exactly they are pre-known");

        // ---- 5. exterior parents point inside the exterior, never at a v2 body ----
        bool badParent = false;
        for (int i = supplied.Count; i < bodies.Count; i++)
        {
            int p = bodies[i].Parent;
            if (p >= 0 && p < supplied.Count) badParent = true;     // a seeded moon orbiting Earth
            if (p >= bodies.Count) badParent = true;
        }
        Check(!badParent, "*** no seeded moon ends up orbiting one of v2's authored planets");

        // ---- 6. exterior OFF must leave the world untouched ----
        List<int> pk2;
        var off = WorldMerge.Merge(supplied, null, out pk2);
        bool same = off.Count == supplied.Count;
        for (int i = 0; i < off.Count && same; i++)
            if (off[i].Name != bodies[i].Name || off[i].System != bodies[i].System) same = false;
        Check(same, "*** exterior OFF yields the identical authored bodies, same indices, same systems");

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL PASS" : (fails + " FAILED"));
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
