using System;
using System.Collections.Generic;
using ProcSys3.Core;

class MergeTests
{
    static int fails = 0;
    static void Check(bool ok, string what)
    { Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + what); if (!ok) fails++; }
    static bool Throws(Action a) { try { a(); return false; } catch { return true; } }

    static SuppliedBody S(string name, string sub, int sys, double radius, bool moon, int parent)
    {
        var s = new SuppliedBody();
        s.Name = name; s.Subtype = sub; s.System = sys; s.RadiusM = radius;
        s.IsMoon = moon; s.ParentSupplied = parent;
        return s;
    }

    static List<Body> Exterior(int n)
    {
        var l = new List<Body>();
        for (int i = 0; i < n; i++)
        {
            var b = new Body();
            b.System = 1 + i / 4; b.Index = i; b.Radius = 40000 + i * 100;
            b.Name = "X" + i; b.Parent = (i % 4 == 0) ? -1 : (i - i % 4);
            l.Add(b);
        }
        return l;
    }

    static void Main()
    {
        var sup = new List<SuppliedBody> {
            S("Earth",  "EarthLike",       0, 60000, false, -1),
            S("Moon",   "Moon",            0, 19000, true,   0),
            S("Mars",   "Mars",            0, 45000, false, -1),
        };

        List<int> pk;
        var off = WorldMerge.Merge(sup, null, out pk);
        Check(off.Count == 3, "exterior OFF: only the supplied bodies");
        Check(pk.Count == 3, "all three are pre-known");
        Check(off[0].Graft == "EarthLike" && off[1].Graft == "Moon" && off[2].Graft == "Mars",
              "every supplied body is grafted with its real subtype");
        Check(off[1].Parent == 0, "the moon's parent survives the merge");
        Check(off[0].Gravity > 0, "gravity is derived from the real radius");
        Check(off[0].Name == "Earth", "the name is kept");

        // *** THE ORDERING GUARANTEE ***
        var ext = Exterior(9);
        var on = WorldMerge.Merge(sup, ext, out pk);
        Check(on.Count == 12, "exterior ON: supplied + seeded");
        bool stable = true;
        for (int i = 0; i < 3; i++)
            if (on[i].Name != off[i].Name || on[i].Graft != off[i].Graft || on[i].Index != i) stable = false;
        Check(stable, "*** turning the exterior ON does not renumber the authored bodies");
        Check(pk.Count == 3, "and only the supplied ones are pre-known");

        bool grafted = false;
        for (int i = 3; i < on.Count; i++) if (on[i].Graft != null) grafted = true;
        Check(!grafted, "no seeded body is grafted -- those ARE ours to chart");

        // exterior parent indices must be shifted past the supplied block
        Check(on[3].Parent == -1, "a seeded planet keeps Parent -1");
        Check(on[4].Parent == 3, "a seeded moon's parent is shifted by the supplied count");
        bool idx = true;
        for (int i = 0; i < on.Count; i++) if (on[i].Index != i) idx = false;
        Check(idx, "every body's Index equals its position");

        // ---- the refusals that stop the modded-world bug ----
        Check(Throws(() => { List<int> q; WorldMerge.Merge(
                  new List<SuppliedBody>{ S("Nameless", null, 0, 60000, false, -1) }, null, out q); }),
              "*** a supplied body with no Subtype is REFUSED -- it would be charted from a seed");
        Check(Throws(() => { List<int> q; WorldMerge.Merge(
                  new List<SuppliedBody>{ S("Flat", "EarthLike", 0, 0, false, -1) }, null, out q); }),
              "a supplied body with no radius is refused (the diameter/radius trap)");

        // a bad parent index is dropped, not trusted
        List<int> q2;
        var bad = WorldMerge.Merge(new List<SuppliedBody>{ S("Lone","Moon",0,19000,true,99) }, null, out q2);
        Check(bad[0].Parent == -1, "an out-of-range parent is dropped to -1, not carried");

        // ---- and it marks Discovery correctly ----
        var d = new Discovery(); d.Dirty = false;
        int n = WorldMerge.MarkSupplied(d, on, pk);
        Check(n == 3, "MarkSupplied marks all three");
        Check(d.HasBody(0) && d.HasBody(1) && d.HasBody(2), "the authored bodies read as known");
        Check(!d.HasBody(3), "a seeded body is NOT known until visited");
        Check(!d.Dirty, "*** and none of it dirties the player's save");
        bool leak = false;
        foreach (var l in d.ToLines()) if (l == "B0" || l == "B1" || l == "B2" || l == "S0") leak = true;
        Check(!leak, "*** none of it reaches the record file");

        Console.WriteLine();
        Console.WriteLine(WorldMerge.Report(sup, ext));
        Console.WriteLine(WorldMerge.Report(sup, null));
        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL PASS" : (fails + " FAILED"));
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
