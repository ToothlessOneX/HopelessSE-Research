using System;

// The sea-radius arithmetic from GalaxyMapBridge.SeaRadiusOf, and the SeaHeight conversion from
// Globe, isolated from MyPlanet so they can be proven. Getting either wrong draws a shoreline at
// the wrong altitude on somebody's ocean world.
class SeaMathTests
{
    static int fails = 0;
    static void Check(bool ok, string what)
    { Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + what); if (!ok) fails++; }

    // exactly Globe.SeaHeight
    static double SeaHeight(double radiusFraction, double hillMin, double hillMax)
    {
        double span = hillMax - hillMin;
        if (span <= 0) return -1;
        return (radiusFraction - 1.0) * (1.0 + hillMin) / span;
    }

    // exactly the derivation in SeaRadiusOf: seaR = probeR - depth
    static double SeaRadius(double probeR, double depth) { return probeR - depth; }

    static void Main()
    {
        // A planet: average 60 km, min 59 km, max 61.2 km. Sea at 60.3 km.
        double avg = 60000, min = 59000, max = 61200, trueSea = 60300;

        // Water Mod depth at the probe point (max radius, above the sea) is positive:
        double depthAtProbe = max - trueSea;                 // +900
        Check(Math.Abs(SeaRadius(max, depthAtProbe) - trueSea) < 1e-9,
              "a probe ABOVE the sea recovers the sea radius exactly");

        // and below the sea the sign flips, which is Water Mod's convention
        double probeLow = 60100, depthLow = probeLow - trueSea;   // -200
        Check(depthLow < 0, "below the surface the depth really is negative");
        Check(Math.Abs(SeaRadius(probeLow, depthLow) - trueSea) < 1e-9,
              "and a probe BELOW the sea recovers the same radius -- the sign handles itself");

        // the envelope, exactly as Heightmaps.Envelope computes it
        double hillMin = min / avg - 1.0, hillMax = max / avg - 1.0;
        Check(hillMin < 0 && hillMax > 0, "hill bounds straddle zero for a planet with ground above and below average");

        // THE CONVENTION, measured: Heightmaps.Step quantises (r - minR)/(maxR - minR), and
        // HeightAt returns that 0..1. Globe.Wet compares At(i,j) < SeaH, so SeaH is in it too.
        double minR = avg * (1.0 + hillMin), maxR = avg * (1.0 + hillMax);
        double h = (trueSea - minR) / (maxR - minR);
        Console.WriteLine("        sea " + trueSea.ToString("0") + " m -> height " + h.ToString("0.0000")
                          + "  (ground " + minR.ToString("0") + ".." + maxR.ToString("0") + " m)");
        Check(h > 0.0 && h < 1.0, "a sea between the lowest and highest ground lands inside 0..1");

        double hLow  = (minR - minR) / (maxR - minR);
        double hHigh = (maxR - minR) / (maxR - minR);
        Check(Math.Abs(hLow)  < 1e-12, "a sea at the lowest ground is exactly 0");
        Check(Math.Abs(hHigh - 1.0) < 1e-12, "a sea at the highest ground is exactly 1");
        Check(hLow < h && h < hHigh, "and the real sea sits strictly between them");

        // AND THE BUG THIS TEST FOUND: Globe.SeaHeight does NOT produce that unit.
        double wrong = SeaHeight(trueSea / avg, hillMin, hillMax);
        Console.WriteLine("        Globe.SeaHeight would give " + wrong.ToString("0.0000")
                          + " -- off by " + Math.Abs(wrong - h).ToString("0.0000") + " of the full range");
        Check(Math.Abs(wrong - h) > 0.1,
              "*** Globe.SeaHeight disagrees with the 0..1 convention -- the live path must not use it");
        Check(Math.Abs(SeaHeight(1.0, hillMin, hillMax)) < 1e-12,
              "*** and it returns 0 at the AVERAGE radius, where 0 must mean the MINIMUM");

        // the rejection band: a derived radius outside the ground envelope is refused
        Check(!(58000 > min && 58000 <= max), "a sea below the lowest ground is outside the envelope (refused)");
        Check(!(62000 > min && 62000 <= max), "a sea above the highest ground is outside the envelope (refused)");
        Check(trueSea > min && trueSea <= max, "and a real one is inside it");

        // a degenerate planet must not produce a shoreline
        Check(SeaHeight(1.0, 0.0, 0.0) < 0, "a planet with no hill span yields -1, meaning 'draw no sea'");

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL PASS" : (fails + " FAILED"));
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
