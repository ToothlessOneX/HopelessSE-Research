using System;
using HopelessBiosphere.Animals;

// The loop: wolves press the herd, the herd presses back.
//
// Every number asserted here came out of a source, not out of my head.
//   Fuller et al. 2003   W = 3.5 + 3.3 x UB, wolves per 1000 km2 against
//                        deer-equivalents per km2 (deer 1, elk 3, moose 6).
//   Bearville study area, north-central Minnesota: 12.68 deer per km2 on
//                        1 June, 6.16 on 15 January; 39 wolves per 1000
//                        km2; about 19 deer per wolf per year.
//
// The point of this suite is that it fails when somebody retunes the food
// economy and quietly breaks the one thing the plugin exists to do - make
// an animal population the player can actually press on.
public static class Prey
{
    static int fails = 0;
    static void Check(bool ok, string label)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + label);
        if (!ok) fails++;
    }

    static PlanetPopulation Range(out Rng rng, ulong seed)
    {
        var p = new PlanetPopulation { PlanetId = 1, PlanetName = "range", PlanetRadius = 60000.0 };
        p.SeedPrey();
        rng = new Rng(seed);
        return p;
    }

    static Pack Wolves(PlanetPopulation p, int id, int n, double age)
    {
        var pack = new Pack { Id = id };
        for (int i = 0; i < n; i++)
        {
            var a = new Animal(Genome.Ancestral(Species.Wolf, id), p.NextAnimalId++);
            a.Age = a.Lifespan * age; a.Hunger = 0.3; a.PackId = id;
            pack.Members.Add(a);
        }
        p.Packs.Add(pack);
        return pack;
    }

    public static void Main()
    {
        Console.WriteLine("=== HopelessWolves: the predator-prey loop ===\n");

        // ---------------------------------------------- the published law
        Console.WriteLine("--- wolves follow prey, by Fuller's regression ---");
        {
            // break: return a constant from WolvesPer1000Km2
            Check(Math.Abs(Ecology.WolvesPer1000Km2(0.0) - 3.5) < 1e-9,
                  "ground with no ungulates on it still has Fuller's intercept");
            Check(Math.Abs(Ecology.WolvesPer1000Km2(12.68) - (3.5 + 3.3 * 12.68)) < 1e-9,
                  "and the slope is 3.3 per deer-equivalent per km2");

            double atJune = Ecology.WolvesPer1000Km2(12.68);
            double atJan = Ecology.WolvesPer1000Km2(6.16);
            Console.WriteLine("        Bearville 1 June  " + atJune.ToString("F1")
                              + " wolves/1000km2 (measured 45 in early winter)");
            Console.WriteLine("        Bearville 15 Jan  " + atJan.ToString("F1")
                              + " wolves/1000km2 (measured 33 in late winter)");
            // break: swap the intercept and slope
            Check(atJune > 33.0 && atJune < 55.0,
                  "the regression brackets the measured wolf density from the measured deer density");
            Check(atJan < atJune,
                  "and fewer deer means fewer wolves, which is the whole content of it");
        }

        // ------------------------------------------- the derived carcass
        Console.WriteLine("--- what a deer is worth, which is not mine to choose ---");
        {
            double a = Ecology.EquilibriumPreyShare(Species.Wolf, Species.Deer, 12.68);
            double units = Ecology.CarcassUnits(Species.Wolf, Species.Deer, 12.68);
            Console.WriteLine("        equilibrium prey share " + a.ToString("F3")
                              + ", carcass worth " + units.ToString("F3") + " feeds");
            // break: return 1.0 from EquilibriumPreyShare
            Check(a > 0.6 && a < 0.9,
                  "a wolf-held range carries noticeably fewer deer than empty ground, but not half");

            // The bare-maintenance value the first version used. If the
            // carcass is only worth that, the observed state is also the
            // ONLY survivable state and the system has no equilibrium.
            double bare = Species.Wolf.MealsPerYear / Species.Wolf.KillsPerHeadPerYear;
            // break: set CarcassUnits to MealsPerYear / KillsPerHeadPerYear
            Check(units > bare * 1.15,
                  "and a kill feeds better than bare maintenance, or nothing can ever sit below capacity");

            // break: make EquilibriumPreyShare ignore preyPerKm2
            double poor = Ecology.EquilibriumPreyShare(Species.Wolf, Species.Deer, 3.0);
            Check(poor < a,
                  "poorer ground is held further below its own capacity");

            Check(Ecology.CarcassUnits(Species.Deer, Species.Deer, 12.68) == 0.0,
                  "a deer kills nothing, so a carcass is worth nothing to it");
        }

        // ------------------------------------------------ the kill rate
        Console.WriteLine("--- a healthy pack hunts at the measured rate ---");
        {
            Rng rng; var p = Range(out rng, 5UL);
            var pack = Wolves(p, 0, 6, 0.4);
            double perYear = Offline.HuntChancePerSecond(pack, p, 0.0) * Species.Wolf.YearSeconds;
            double perWolf = perYear / pack.Count;
            Console.WriteLine("        " + perWolf.ToString("F1") + " deer per wolf per year (measured 19)");
            // break: drop the KillsPerHeadPerSecond term for the old breakEven
            Check(perWolf > 14.0 && perWolf < 26.0,
                  "which is the Bearville figure, not a number chosen to balance hunger");

            // break: remove the prey term from HuntChancePerSecond
            p.PreyStock = 0.0;
            double starved = Offline.HuntChancePerSecond(pack, p, 0.0);
            Check(starved < 1e-12,
                  "and a range with no deer left on it offers no hunting at all");
        }

        // --------------------------------------------- a kill is a deer
        Console.WriteLine("--- every kill costs the herd exactly one animal ---");
        {
            Rng rng; var p = Range(out rng, 6UL);
            double before = p.PreyTotal;
            bool took = Offline.TakePrey(p, null, 0.0);
            // break: make TakePrey return true without decrementing
            Check(took, "a stocked range can be hunted");
            Check(Math.Abs((before - p.PreyTotal) - 1.0) < 1e-9,
                  "and the herd is exactly one animal smaller: " + (before - p.PreyTotal).ToString("F2"));

            p.PreyStock = 0.0;
            // every windowed deer eaten too
            for (int i = 0; i < 200 && Offline.TakePrey(p, null, 0.0); i++) { }
            Check(!Offline.TakePrey(p, null, 0.0),
                  "an emptied range cannot be hunted, rather than going negative");
            Check(p.PreyTotal >= 0.0, "and the herd never goes below nothing");
        }

        // ------------------------------------------------ the recovery
        Console.WriteLine("--- the herd grows back on its own measured rate ---");
        {
            Rng rng; var p = Range(out rng, 7UL);
            p.PreyStock = p.PreyCapacity * 0.2;
            double start = p.PreyTotal;
            double year = Species.Deer.YearSeconds;
            Offline.GrowPrey(p, year);
            double grew = p.PreyTotal / start;
            double expected = 1.0 + (Species.Deer.AnnualGrowth - 1.0) * 0.8;
            Console.WriteLine("        from a fifth of capacity, one year of growth x"
                              + grew.ToString("F3") + " (unchecked would be x"
                              + Species.Deer.AnnualGrowth.ToString("F2") + ")");
            // break: use a fixed growth rate instead of AnnualGrowth
            Check(grew > 1.10 && grew < Species.Deer.AnnualGrowth + 0.01,
                  "fast, but held under the unchecked rate by the room left");

            // The cap at carrying capacity is NOT evidence of a logistic.
            // Dropping the room term entirely still gives a herd that stops
            // at capacity, because the clamp catches it - so the check has
            // to look at the SHAPE on the way up, not the ceiling. Halfway
            // to capacity a logistic grows at about half its unchecked rate.
            // break: drop the room term from GrowPrey
            Rng r2; var h = Range(out r2, 71UL);
            h.PreyStock = h.PreyCapacity * 0.5;
            double half = h.PreyTotal;
            Offline.GrowPrey(h, year);
            double gotIncrement = (h.PreyTotal - half) / half;
            double unchecked_ = Species.Deer.AnnualGrowth - 1.0;
            Console.WriteLine("        at half capacity it grows "
                              + (gotIncrement * 100).ToString("F1") + "% in a year, against "
                              + (unchecked_ * 100).ToString("F1") + "% unchecked");
            Check(gotIncrement < unchecked_ * 0.8,
                  "a herd halfway to capacity grows well under the unchecked rate");
            Check(gotIncrement > unchecked_ * 0.25,
                  "but it is still clearly growing, not stalled");

            // break: drop the logistic room term
            p.SeedPrey();
            double full = p.PreyTotal;
            Offline.GrowPrey(p, year);
            Check(p.PreyTotal <= full + 1e-6,
                  "and a full range does not grow at all");
            Check(p.PreyTotal <= p.PreyCapacity + 1e-6,
                  "nor past what the ground carries");

            p.PreyStock = 0.0;
            for (int i = 0; i < p.Packs.Count; i++) p.Packs[i].Members.Clear();
            Offline.GrowPrey(p, year * 50.0);
            Check(p.PreyTotal < 1e-9,
                  "an exterminated herd does not come back from nothing");
        }

        // ------------------------------------------- no double counting
        Console.WriteLine("--- the simulated deer are the herd, not extra deer ---");
        {
            Rng rng; var p = Range(out rng, 8UL);
            double total = p.PreyTotal;
            Offline.Restock(p, rng, 0.0);
            Console.WriteLine("        window " + p.CountAlive(Diet.Herbivore)
                              + " animals, herd total " + p.PreyTotal.ToString("F0"));
            // break: add to the window without subtracting from the stock
            Check(Math.Abs(p.PreyTotal - total) < 1e-6,
                  "filling the window moved deer, it did not create any");
            Check(p.CountAlive(Diet.Herbivore) == p.VisibleHerbivores,
                  "and the window is filled to its budget");

            Offline.Restock(p, rng, 0.0);
            Check(p.CountAlive(Diet.Herbivore) == p.VisibleHerbivores,
                  "filling a full window again changes nothing");
        }

        // --------------------------------- shoot the deer, lose the wolves
        Console.WriteLine("--- the player can remove the wolves without touching one ---");
        {
            Rng rng; var p = Range(out rng, 9UL);
            Wolves(p, 0, 6, 0.3); Wolves(p, 1, 6, 0.3);
            int rich = p.CarryingCapacity;

            // Shoot out nine tenths of the deer and nothing else.
            p.PreyStock *= 0.1;
            int poor = p.CarryingCapacity;
            Console.WriteLine("        capacity " + rich + " wolves -> " + poor
                              + " after the deer are shot out");
            // break: compute CarryingCapacity from a constant density again
            Check(poor < rich / 2,
                  "thinning the herd more than halves what the range will carry");

            double clock = 0.0;
            for (int i = 0; i < 1200; i++) { Offline.Step(p, null, rng, 20.0, clock); clock += 20.0; }
            Console.WriteLine("        after " + (clock / Species.Wolf.YearSeconds).ToString("F0")
                              + " wolf-years on a stripped range: " + p.Predators + " wolves");
            Check(p.Predators <= 8,
                  "and a range that has been stripped does not hold a full complement of wolves");
        }

        // --------------------------------------------- they are separate
        Console.WriteLine("--- a wolf and a deer do not have a litter ---");
        {
            var w = Genome.Ancestral(Species.Wolf, 0);
            var d = Genome.Ancestral(Species.Deer, 0);
            var rng = new Rng(10UL);
            Genome child = null; bool threw = false;
            try { child = Breeding.Breed(w, d, rng); } catch { threw = true; }
            // break: remove the species guard from Breed
            Check(!threw, "and asking does not crash, which it did the day deer arrived");
            Check(child != null && ReferenceEquals(child.Species, Species.Wolf),
                  "the refusal returns the parent's own kind rather than a hybrid");
        }

        // ------------------------------------------ step-size neutrality
        Console.WriteLine("--- stepping coarsely must not change the loop ---");
        {
            double span = 20.0 * Species.Wolf.YearSeconds;
            double fineKills = 0.0, coarseKills = 0.0;
            int trials = 8;
            for (ulong k = 0; k < (ulong)trials; k++)
            {
                Rng r1; var a = Range(out r1, 40UL + k);
                Wolves(a, 0, 6, 0.3); Wolves(a, 1, 6, 0.3);
                var la = new Ledger();
                for (double t = 0; t < span; t += 5.0) Offline.Step(a, la, r1, 5.0, t);
                fineKills += la.Count(Species.Deer, Event.Eaten);

                Rng r2; var b = Range(out r2, 40UL + k);
                Wolves(b, 0, 6, 0.3); Wolves(b, 1, 6, 0.3);
                var lb = new Ledger();
                for (double t = 0; t < span; t += 40.0) Offline.Step(b, lb, r2, 40.0, t);
                coarseKills += lb.Count(Species.Deer, Event.Eaten);
            }
            fineKills /= trials; coarseKills /= trials;
            double drift = Math.Abs(fineKills - coarseKills) / Math.Max(1.0, fineKills);
            Console.WriteLine("        kills over 20 wolf-years: fine " + fineKills.ToString("F0")
                              + ", coarse " + coarseKills.ToString("F0")
                              + " (" + (drift * 100).ToString("F1") + "% apart)");
            // break: read pack hunger at the end of the step instead of its middle
            Check(drift < 0.15,
                  "the herd is pressed the same whether the player is watching or not");
        }

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL CHECKS PASSED" : fails + " CHECK(S) FAILED");
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
