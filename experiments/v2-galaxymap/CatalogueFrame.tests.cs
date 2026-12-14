using System;
using System.Collections.Generic;
using ProcSys3.Core;

class Harness
{
    static int fails = 0;
    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + what);
        if (!ok) fails++;
    }

    static string Fingerprint(List<Body> b)
    {
        // order-sensitive digest of what the generator asserted about every body
        var sb = new System.Text.StringBuilder();
        foreach (var x in b)
            sb.Append(x.System).Append(':').Append(x.Index).Append(':')
              .Append(x.Radius.ToString("0.000")).Append(':')
              .Append(x.IsMoon ? 1 : 0).Append(';');
        return sb.ToString();
    }

    static List<Body> Run(CatalogueFrame f)
    {
        List<Star> stars;
        return Catalogue.Build(f, 12345UL, 6, 8, 20000000.0, 1000000.0, 1.6, out stars);
    }

    static void Main()
    {
        var interior = new CatalogueFrame("interior", 3500, 117000, 14000, 1.41, 1.0, 30000, 0.40, 0.62, 12000000);
        var exterior = new CatalogueFrame("exterior", 3500,  60000, 14000, 1.41, 1.0, 30000, 0.40, 0.62, 12000000);

        Console.WriteLine(interior);
        Console.WriteLine(exterior);
        Console.WriteLine();

        // 1. the frames must actually differ in output
        var a1 = Run(interior); string fa1 = Fingerprint(a1);
        var b1 = Run(exterior); string fb1 = Fingerprint(b1);
        Check(fa1 != fb1, "two frames produce different worlds");

        double maxA = 0, maxB = 0;
        foreach (var x in a1) if (!x.IsMoon && x.Radius > maxA) maxA = x.Radius;
        foreach (var x in b1) if (!x.IsMoon && x.Radius > maxB) maxB = x.Radius;
        Console.WriteLine("        interior largest planet " + (maxA/1000).ToString("0.0") + " km");
        Console.WriteLine("        exterior largest planet " + (maxB/1000).ToString("0.0") + " km");
        Check(maxA > maxB, "the frame with the higher ceiling makes the bigger planet");
        Check(maxA <= 117000.0001 && maxB <= 60000.0001, "neither frame exceeds its own ceiling");

        // 2. THE ACTUAL POINT: running one must not reframe the other
        var a2 = Run(interior);
        Check(Fingerprint(a2) == fa1, "interior is byte-identical after exterior ran -- NO GLOBAL LEAK");
        var b2 = Run(exterior);
        Check(Fingerprint(b2) == fb1, "exterior is byte-identical after interior ran again");

        // 3. interleaved, which is what two live generators actually do
        var a3 = Run(interior); var b3 = Run(exterior); var a4 = Run(interior);
        Check(Fingerprint(a3) == fa1 && Fingerprint(a4) == fa1 && Fingerprint(b3) == fb1,
              "interleaved runs stay independent");

        // 4. the legacy static path still works and still matches the statics
        List<Star> st;
        var legacy = Catalogue.Build(12345UL, 6, 8, 20000000.0, 1000000.0, 1.6, out st);
        Check(Fingerprint(legacy) == fa1,
              "the legacy static entry point equals the frame built from those same statics");

        // 5. a frame must refuse nonsense rather than clamp quietly
        Check(Throws(() => new CatalogueFrame("x", -1, 117000, 14000, 1.41, 1.0, 30000, 0.40, 0.62, 12000000)),
              "negative minRadius is refused");
        Check(Throws(() => new CatalogueFrame("x", 50000, 1000, 14000, 1.41, 1.0, 30000, 0.40, 0.62, 12000000)),
              "maxPlanetRadius below minRadius is refused");
        Check(Throws(() => new CatalogueFrame("", 3500, 117000, 14000, 1.41, 1.0, 30000, 0.40, 0.62, 12000000)),
              "an unlabelled frame is refused");
        Check(Throws(() => new CatalogueFrame("x", 3500, 117000, 14000, 1.41, 1.0, 30000, 1.9, 0.62, 12000000)),
              "systemFootprint above 1.0 is refused");

        // 6. the engine wall is ENFORCED, not refused
        var over = new CatalogueFrame("over", 3500, 9000000, 14000, 1.41, 1.0, 30000, 0.40, 0.62, 12000000);
        double wall = Catalogue.EngineMaxRadius(CatalogueFrame.DefaultHillMax);
        Console.WriteLine("        engine wall " + (wall/1000).ToString("0.0") + " km");
        Check(Math.Abs(over.MaxPlanetRadius - wall) < 1e-6,
              "a frame asking past the engine wall is held AT the wall, not rejected");

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL PASS" : (fails + " FAILED"));
        Environment.Exit(fails == 0 ? 0 : 1);
    }

    static bool Throws(Action a) { try { a(); return false; } catch { return true; } }
}
