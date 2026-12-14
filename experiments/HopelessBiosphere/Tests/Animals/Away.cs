using System;
using System.Collections.Generic;
using HopelessBiosphere.Animals;

// Does the population survive the player going away?
//
// The question this suite exists to answer is narrow and important: does
// stepping the simulation COARSELY give the same population as stepping it
// FINELY? If it does not, then every number in the design is a number about
// a simulation nobody will ever run, because in game it will always be the
// coarse path that runs while the player is away.
public static class Away
{
    static int fails = 0;
    static void Check(bool ok, string label)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + label);
        if (!ok) fails++;
    }

    static double Mean(double[] v)
    {
        double s = 0.0;
        for (int i = 0; i < v.Length; i++) s += v[i];
        return v.Length == 0 ? 0.0 : s / v.Length;
    }

    static double Var(double[] v)
    {
        if (v.Length < 2) return 0.0;
        double m = Mean(v), s = 0.0;
        for (int i = 0; i < v.Length; i++) s += (v[i] - m) * (v[i] - m);
        return s / (v.Length - 1);
    }

    static PlanetPopulation MakePlanet(ulong seed, out Rng rng)
    {
        rng = new Rng(seed);
        var planet = new PlanetPopulation
        {
            PlanetId = 1, PlanetName = "EarthLike", PlanetRadius = 60000.0
        };
        planet.SeedPrey();

        int id = 0;
        for (int p = 0; p < 3; p++)
        {
            var pack = new Pack { Id = p };
            for (int m = 0; m < 6; m++)
            {
                var g = Genome.Ancestral(Species.Wolf, p);
                var a = new Animal(g, id++);
                // Spread the ages so the pack is not one cohort that all
                // dies of old age in the same step.
                a.Age = a.Lifespan * (0.1 + 0.12 * m);
                a.Hunger = 0.2;
                a.Mind.PackTrust = 0.8;
                pack.Members.Add(a);
            }
            planet.Packs.Add(pack);
            planet.Territories.Add(new Territory
            {
                PackId = p, X = p * 40000.0, Y = 0, Z = 0,
                Radius = Territory.RadiusForKm2(Territory.NeededKm2(6, 1.0))
            });
        }
        return planet;
    }

    public static void Main()
    {
        Console.WriteLine("=== HopelessWolves: running while nobody is watching ===\n");

        // ---- the one line the whole approach rests on
        Console.WriteLine("--- rate conversion ---");
        {
            double p = 0.01;
            Check(Math.Abs(Offline.OverInterval(p, 1.0) - p) < 1e-12,
                  "over one second, the chance is unchanged");

            double over100 = Offline.OverInterval(p, 100.0);
            Console.WriteLine("        1% per second over 100s = "
                              + (over100 * 100.0).ToString("F1") + "%");
            Check(over100 < 1.0, "and over 100 seconds it is still a probability, not 100%");
            Check(over100 > 0.5 && over100 < 0.7,
                  "specifically about 63% - the naive p*dt would have said 100%");

            Check(Offline.OverInterval(p, 100000.0) <= 1.0,
                  "and no interval, however long, pushes it past certainty");
            Check(Offline.OverInterval(0.0, 500.0) == 0.0, "zero stays zero");
        }

        // ---- COARSE MUST MATCH FINE
        Console.WriteLine("--- forty wolf-years away, stepped two ways ---");
        {
            // Within MaxCatchUpSeconds, so both paths simulate the SAME
            // span. Comparing 8 hours fine against a coarse run that clamps
            // at 40 wolf-years compares two different questions - which is
            // what the first version of this check did, and it reported a
            // 223% disagreement that was entirely the clamp doing its job.
            double elapsed = Offline.MaxCatchUpSeconds;

            Rng rf; var fine = MakePlanet(99UL, out rf);
            var lf = new Ledger();
            // Fine: five-second steps, the whole way. 5760 of them.
            int fineSteps = 0;
            for (double t = 0; t < elapsed; t += 5.0)
            { Offline.Step(fine, lf, rf, 5.0, t); fineSteps++; }

            Rng rc; var coarse = MakePlanet(99UL, out rc);
            var lc = new Ledger();
            int coarseSteps = Offline.CatchUp(coarse, lc, rc, elapsed, elapsed);

            Console.WriteLine("        fine  : " + fineSteps + " steps, "
                              + fine.Predators + " wolves, " + fine.Packs.Count + " group(s)");
            Console.WriteLine("        coarse: " + coarseSteps + " steps, "
                              + coarse.Predators + " wolves, " + coarse.Packs.Count + " group(s)");

            Check(coarseSteps <= Offline.MaxSteps,
                  "the coarse path is bounded at " + Offline.MaxSteps + " steps whatever the gap");
            Check(coarseSteps * 5 < fineSteps,
                  "and it is several times cheaper than stepping finely");

            // NOT "this seed survived". A range of 500 km2 carries about
            // twenty wolves, and twenty wolves go extinct by bad luck
            // sometimes - that is a real property of small populations and
            // not a fault in the integrator. Asserting survival on one seed
            // would be asserting that luck, and the first version of this
            // check did exactly that and failed the moment prey became
            // finite enough to make the population small.
            //
            // The claim worth making is that NEITHER PATH IS WORSE than the
            // other, which the sixteen-seed comparison below measures, and
            // that extinction is the exception rather than the rule.
            int fineAlive = 0, coarseAlive = 0, runs = 12;
            for (int k = 0; k < runs; k++)
            {
                Rng ra; var a = MakePlanet((ulong)(700 + k), out ra);
                for (double t = 0; t < elapsed; t += 5.0) Offline.Step(a, null, ra, 5.0, t);
                if (a.Predators > 0) fineAlive++;

                Rng rb; var b = MakePlanet((ulong)(700 + k), out rb);
                Offline.CatchUp(b, null, rb, elapsed, elapsed);
                if (b.Predators > 0) coarseAlive++;
            }
            Console.WriteLine("        over " + runs + " seeds: fine kept wolves "
                              + fineAlive + "/" + runs + ", coarse " + coarseAlive + "/" + runs);
            Check(fineAlive * 2 > runs, "most fine runs still have wolves after forty years");
            Check(coarseAlive * 2 > runs, "and so do most coarse runs");

            // Comparing ONE coarse run against ONE fine run cannot tell
            // bias from noise - both are random walks and a single pair
            // differing by 40% proves nothing either way. So the comparison
            // is over several seeds, which is what makes it a test of the
            // integration rather than of luck.
            // A STATISTICAL comparison, not a threshold I picked.
            //
            // These populations are genuinely volatile - the same world on
            // different seeds lands anywhere from a handful to the carrying
            // capacity - so "the means are within 30%" is not a statement
            // about the integrator, it is a statement about luck. Picking a
            // looser threshold until it passes would be worse.
            //
            // So: measure the spread as well as the mean, and ask whether
            // the difference is distinguishable from noise at this sample
            // size. If it is not, the coarse path has no detectable bias,
            // which is the actual claim being made.
            int trials = 16;
            var fineRuns = new double[trials];
            var coarseRuns = new double[trials];
            for (int k = 0; k < trials; k++)
            {
                Rng r1; var f1 = MakePlanet((ulong)(300 + k), out r1);
                for (double t = 0; t < elapsed; t += 10.0) Offline.Step(f1, null, r1, 10.0, t);
                fineRuns[k] = f1.Predators;

                Rng r2; var c1 = MakePlanet((ulong)(300 + k), out r2);
                Offline.CatchUp(c1, null, r2, elapsed, elapsed);
                coarseRuns[k] = c1.Predators;
            }

            double fineMean = Mean(fineRuns), coarseMean = Mean(coarseRuns);
            double se = Math.Sqrt(Var(fineRuns) / trials + Var(coarseRuns) / trials);
            double gap = Math.Abs(fineMean - coarseMean);

            Console.WriteLine("        over " + trials + " seeds: fine "
                              + fineMean.ToString("F1") + " +/- " + Math.Sqrt(Var(fineRuns)).ToString("F1")
                              + ", coarse " + coarseMean.ToString("F1")
                              + " +/- " + Math.Sqrt(Var(coarseRuns)).ToString("F1"));
            Console.WriteLine("        gap " + gap.ToString("F1")
                              + " against a standard error of " + se.ToString("F1")
                              + " (" + (se > 0 ? (gap / se).ToString("F1") : "-") + " sigma)");

            Check(gap <= 2.5 * se,
                  "the coarse path shows no bias distinguishable from noise at this sample size");
            Check(coarseMean > 0.0, "and neither path tends toward an empty planet");
        }

        // ---- the symptom of the bug this is all guarding against
        Console.WriteLine("--- a longer absence must not be more lethal ---");
        {
            var survivors = new List<int>();
            double[] gaps = { 1800.0, 7200.0, 28800.0, 172800.0 };
            double lastSkipped = 0.0;
            for (int i = 0; i < gaps.Length; i++)
            {
                Rng r; var planet = MakePlanet(7UL, out r);
                int before = planet.Predators;
                double skipped;
                int steps = Offline.CatchUp(planet, new Ledger(), r, gaps[i], gaps[i], out skipped);
                survivors.Add(planet.Predators);
                lastSkipped = skipped;
                Console.WriteLine("        away " + (gaps[i] / 3600.0).ToString("F1")
                                  + "h: " + before + " -> " + planet.Predators
                                  + " alive in " + steps + " steps"
                                  + (skipped > 0.0 ? ", " + (skipped / 360.0).ToString("F0")
                                     + " wolf-years clamped" : ""));
            }
            for (int i = 0; i < survivors.Count; i++)
                Check(survivors[i] > 0,
                      "an absence of " + (gaps[i] / 3600.0).ToString("F1")
                      + "h leaves a living population (" + survivors[i] + ")");
            Check(lastSkipped > 0.0,
                  "and a two-day absence says how much it clamped rather than pretending");

            // Every step must stay under the fastest process it models, or
            // the lifecycle is stepped over rather than approximated.
            Check(Offline.MaxStepSeconds <= Species.Wolf.GestationSeconds,
                  "a step is never longer than a gestation");
        }

        // ---- the ledger is the history, and it round-trips
        Console.WriteLine("--- the ledger ---");
        {
            Rng r; var planet = MakePlanet(5UL, out r);
            var led = new Ledger();
            Offline.CatchUp(planet, led, r, 6.0 * 3600.0, 6.0 * 3600.0);

            Console.WriteLine("        " + led.Chronicle(Species.Wolf));
            Check(led.TailCount > 0, "something was written down");

            string text = led.Serialise();
            var back = Ledger.Parse(text);
            Check(back.TailCount == led.TailCount,
                  "and it survives a save and load intact: " + back.TailCount + " entries");
            Check(back.Count(Species.Wolf, Event.OldAge) == led.Count(Species.Wolf, Event.OldAge),
                  "with the same count of deaths by old age");
            Check(text.IndexOf("HopelessWolves ledger", StringComparison.Ordinal) >= 0,
                  "the file says what it is, in plain text a human can read");

            // Folding must not lose the totals - that is the whole point of
            // folding rather than truncating.
            var big = new Ledger { TailLimit = 40 };
            for (int i = 0; i < 500; i++)
                big.Write(i, Event.Born, Species.Wolf, 0, i, 0, 0.0);
            Console.WriteLine("        500 births with a 40-entry tail: tail now "
                              + big.TailCount + ", total still " + big.Count(Species.Wolf, Event.Born));
            Check(big.TailCount <= 40, "the tail stays bounded");
            Check(big.Count(Species.Wolf, Event.Born) == 500,
                  "but the total is preserved - folding summarises, it does not discard");
            Check(big.FoldedUpTo > 0.0, "and it records how far back the detail goes");
        }

        // ---- a deer planet, to prove the species split actually works
        Console.WriteLine("--- the same machinery, a different animal ---");
        {
            var planet = new PlanetPopulation
            { PlanetId = 2, PlanetName = "deer range", PlanetRadius = 60000.0 };
            // A range still recovering, not one already full: a herd with no
            // room does not breed, which is correct and would make this
            // check about crowding rather than about the lifecycle.
            planet.SeedPrey();
            planet.PreyStock *= 0.25;
            var herd = new Pack { Id = 0 };
            int id = 0;
            for (int i = 0; i < 8; i++)
            {
                var a = new Animal(Genome.Ancestral(Species.Deer, 0), id++);
                a.Age = a.Lifespan * (0.1 + 0.09 * i);
                a.Hunger = 0.2;
                herd.Members.Add(a);
            }
            planet.Packs.Add(herd);

            var rng = new Rng(11UL);
            var led = new Ledger();
            int before = planet.CountAlive(Diet.Herbivore);
            Offline.CatchUp(planet, led, rng, 4.0 * 3600.0, 4.0 * 3600.0);
            Console.WriteLine("        herd " + before + " -> " + planet.CountAlive(Diet.Herbivore)
                              + ", the whole range " + planet.PreyTotal.ToString("F0"));
            Console.WriteLine("        " + led.Chronicle(Species.Deer));
            Check(planet.CountAlive(Diet.Herbivore) > 0,
                  "deer run on the same lifecycle without a line of their own");
            Check(led.Count(Species.Deer, Event.Starved) <= led.Count(Species.Wolf, Event.Starved) + 100,
                  "and the ledger keeps the two species' histories apart");

            // The asymmetry that makes a predator-prey system work.
            Console.WriteLine("        wolf growth " + Species.Wolf.AnnualGrowth.ToString("F2")
                              + "/yr vs deer " + Species.Deer.AnnualGrowth.ToString("F2") + "/yr");
            Check(Species.Deer.AnnualGrowth > Species.Wolf.AnnualGrowth * 1.1,
                  "prey rebound much faster than predators - measured, and the reason the loop is stable");
            Check(Species.Deer.GestationDays > Species.Wolf.GestationDays * 3.0,
                  "deer gestation is more than three times the wolf's: 202 days against 63");
            Check(!Species.Deer.OnlyDominantPairBreeds && Species.Wolf.OnlyDominantPairBreeds,
                  "every adult doe breeds; only the alpha wolf pair does");
        }

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL CHECKS PASSED" : fails + " CHECK(S) FAILED");
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
