using System;
using HopelessBiosphere.Animals;

// Does the model reproduce the animal it claims to be modelling?
//
// Every figure asserted here came out of a source, not out of my head:
// Fuller 1989 (radio-collar study, north-central Minnesota) and Western
// Wildlife Outreach's gray wolf biology summary. The point of a calibration
// test is that it fails when somebody retunes a constant and quietly moves
// the simulation away from the animal.
public static class Biology
{
    static int fails = 0;
    static void Check(bool ok, string label)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + label);
        if (!ok) fails++;
    }

    public static void Main()
    {
        Console.WriteLine("=== HopelessWolves: calibration against real wolves ===\n");

        // ---- the time scale
        Console.WriteLine("--- the clock ---");
        {
            var g = Genome.Ancestral(Species.Wolf, 0);
            double years = g.Get("Lifespan") / Species.Wolf.YearSeconds;
            Console.WriteLine("        default lifespan = " + years.ToString("F1") + " wolf-years");
            Check(years >= 4.5 && years <= 5.5,
                  "the default wolf lives about five years - 'few wolves live more than 5 years'");

            int li = Species.Wolf.IndexOf("Lifespan");
            double maxYears = Species.Wolf.Table[li].Max / Species.Wolf.YearSeconds;
            Console.WriteLine("        ceiling          = " + maxYears.ToString("F0") + " wolf-years");
            Check(maxYears >= 14.0 && maxYears <= 16.0,
                  "and the ceiling is about fifteen - the cited ideal-conditions figure");

            double gestYears = Species.Wolf.GestationSeconds / Species.Wolf.YearSeconds;
            Console.WriteLine("        gestation        = " + (gestYears * 365.0).ToString("F0") + " days");
            Check(Math.Abs(gestYears * 365.0 - 63.0) < 2.0, "gestation is 63 days");
        }

        // ---- growing up
        Console.WriteLine("--- growing up ---");
        {
            var g = Genome.Ancestral(Species.Wolf, 0);
            var w = new Animal(g, 1);
            double span = w.Lifespan;

            w.Age = 0.0;                             Check(w.Stage == Stage.Pup, "newborn is a pup");
            w.Age = span * 0.20;                     Check(w.Stage == Stage.Juvenile, "at 1 year it is a yearling");
            w.Age = span * 0.50;                     Check(w.Stage == Stage.Adult, "at 2.5 years it is adult");
            w.Age = span * 0.90;                     Check(w.Stage == Stage.Elder, "at 4.5 years it is old");

            // Breeding age is 2-3 years, NOT physical maturity.
            w.Age = span * 0.30; w.Hunger = 0.0;
            Check(!w.CanBreed(), "a yearling cannot breed, though it is at full strength");
            double breedYears = span * Species.Wolf.BreedingShare / Species.Wolf.YearSeconds;
            Console.WriteLine("        breeding age     = " + breedYears.ToString("F1") + " years");
            Check(breedYears >= 1.9 && breedYears <= 3.1,
                  "breeding begins between two and three years, as reported");
            w.Age = span * 0.50;
            Check(w.CanBreed(), "a two-and-a-half year old in good condition can breed");

            w.Hunger = 0.9;
            Check(!w.CanBreed(), "a starving animal does not breed");
        }

        // ---- the litter, and how little of it lives
        Console.WriteLine("--- litters ---");
        {
            Console.WriteLine("        litter at birth  = " + Species.Wolf.LitterMean.ToString("F1"));
            Console.WriteLine("        pup mortality    = " + (Species.Wolf.JuvenileMortality * 100.0).ToString("F0") + "%");
            double survivors = Species.Wolf.LitterMean * (1.0 - Species.Wolf.JuvenileMortality);
            Console.WriteLine("        survivors        = " + survivors.ToString("F1"));
            Check(Math.Abs(Species.Wolf.LitterMean - 6.6) < 0.01,
                  "mean litter is 6.6 at birth - Fuller 1989");
            Check(Math.Abs(survivors - 3.2) < 0.25,
                  "and 3.2 of them are left by mid-November, which is what that study measured");
            Check(Species.Wolf.JuvenileMortality > 0.5,
                  "more than half of every litter dies - 'fewer than half survive to adulthood'");
        }

        // ---- only the alpha pair breeds
        Console.WriteLine("--- who is allowed to breed ---");
        {
            var pack = new Pack { Id = 1 };
            for (int i = 0; i < 8; i++)
            {
                var w = new Animal(Genome.Ancestral(Species.Wolf, 0), i);
                w.Age = w.Lifespan * 0.55;   // all breeding-age adults
                w.Hunger = 0.1;
                pack.Members.Add(w);
            }
            // Give one a clear claim to the top.
            pack.Members[3].Offspring = 4;

            int allowed = 0;
            for (int i = 0; i < pack.Members.Count; i++)
                if (pack.MayBreed(pack.Members[i])) allowed++;

            Console.WriteLine("        pack of 8 adults, all fed and of age: " + allowed + " may breed");
            Check(allowed == 2, "exactly two - the alpha and its consort, as in a real pack");
            Check(pack.Alpha() == pack.Members[3], "and the alpha is the one that has raised young");

            int able = 0;
            for (int i = 0; i < pack.Members.Count; i++)
                if (pack.Members[i].CanBreed()) able++;
            Check(able == 8, "all eight are ABLE - the restriction is social, not physical");

            // The pack must promote rather than stop.
            var oldAlpha = pack.Alpha();
            oldAlpha.Alive = false;
            pack.Members.Remove(oldAlpha);
            Check(pack.Alpha() != null && pack.MayBreed(pack.Alpha()),
                  "losing the alpha promotes the next, it does not end the pack's breeding");
        }

        // ---- a pack is worth more than the same wolves apart
        Console.WriteLine("--- why a pack is worth joining ---");
        {
            var solo = new Pack { Id = 2 };
            var one = new Animal(Genome.Ancestral(Species.Wolf, 0), 0);
            one.Age = one.Lifespan * 0.5; one.Hunger = 0.1;
            one.Mind.PackTrust = 1.0;
            solo.Members.Add(one);

            var group = new Pack { Id = 3 };
            for (int i = 0; i < 5; i++)
            {
                var w = new Animal(Genome.Ancestral(Species.Wolf, 0), i);
                w.Age = w.Lifespan * 0.5; w.Hunger = 0.1;
                w.Mind.PackTrust = 1.0;
                group.Members.Add(w);
            }

            double soloPower = solo.HuntingPower();
            double groupPower = group.HuntingPower();
            double perHead = groupPower / 5.0;
            Console.WriteLine("        one wolf   = " + soloPower.ToString("F1"));
            Console.WriteLine("        five wolves= " + groupPower.ToString("F1")
                              + "  (" + perHead.ToString("F1") + " each)");
            Check(groupPower > soloPower * 5.0,
                  "five together bring down more than five apart - cooperation pays");
            Check(groupPower < soloPower * 10.0,
                  "but not so much that a big pack is unstoppable");

            // And cohesion is what buys it.
            for (int i = 0; i < group.Members.Count; i++) group.Members[i].Mind.PackTrust = 0.0;
            Check(group.HuntingPower() < groupPower,
                  "a pack that does not trust itself hunts worse than one that does");
        }

        // ---- subordinates get their genes through their relatives
        Console.WriteLine("--- what a non-breeder gets out of it ---");
        {
            var pack = new Pack { Id = 4 };
            var helper = new Animal(Genome.Ancestral(Species.Wolf, 0), 0);
            var breeder = new Animal(Genome.Ancestral(Species.Wolf, 0), 1);
            breeder.Offspring = 6;
            pack.Members.Add(helper); pack.Members.Add(breeder);

            double aloneValue = Kin.Reproductive(helper, null);
            double inPackValue = Kin.Reproductive(helper, pack);
            Console.WriteLine("        a helper that never bred: alone " + aloneValue.ToString("F2")
                              + ", in the pack " + inPackValue.ToString("F2"));
            Check(aloneValue == 0.0, "a wolf with no pups of its own has no fitness by itself");
            Check(inPackValue > 0.0,
                  "but in a pack whose alpha raised six, it does - which is why helping is selected for");
        }

        // ---- territory, from the measured range
        Console.WriteLine("--- territory ---");
        {
            double rich = Territory.NeededKm2(7, 1.0);
            double poor = Territory.NeededKm2(7, 0.15);
            Console.WriteLine("        pack of 7, Minnesota-grade prey: " + rich.ToString("F0") + " km2");
            Console.WriteLine("        pack of 7, poor ground         : " + poor.ToString("F0") + " km2");
            Check(rich >= 78.0 && rich <= 153.0,
                  "rich ground gives 78-153 km2, the range Fuller 1989 measured");
            Check(poor >= 518.0 && poor <= 1295.0,
                  "poor ground gives 518-1295 km2, the Northern Rockies range");

            double big = Territory.NeededKm2(14, 1.0);
            Check(big > rich && big < rich * 2.0,
                  "doubling the pack does NOT double the ground - a territory is a foraging radius");

            // Overlap is where packs meet.
            var a = new Territory { X = 0, Y = 0, Z = 0, Radius = 5000 };
            var b = new Territory { X = 20000, Y = 0, Z = 0, Radius = 5000 };
            Check(Territory.Overlap(a, b) == 0.0, "territories 20km apart do not overlap");
            b.X = 6000;
            Check(Territory.Overlap(a, b) > 0.0, "territories 6km apart do");
        }

        // ---- a planet's worth of wolves
        Console.WriteLine("--- a planet ---");
        {
            var p = new PlanetPopulation
            {
                PlanetId = 1, PlanetName = "EarthLike",
                PlanetRadius = 60000.0        // read from the planet in game, not assumed
            };
            p.SeedPrey();
            Console.WriteLine("        " + p.Describe());
            Console.WriteLine("        surface " + p.SurfaceKm2.ToString("F0") + " km2");
            Check(p.SurfaceKm2 > 40000.0 && p.SurfaceKm2 < 50000.0,
                  "a 60km planet has about 45,000 km2 of surface");
            Check(p.CarryingCapacity > 15 && p.CarryingCapacity < 200,
                  "which carries a population a player could come to know: " + p.CarryingCapacity);

            // The harvest threshold is the whole balance of a persistent threat.
            p.PopulationAtYearStart = 100;
            p.KilledThisYear = 20;
            Check(!p.BeingExterminated(), "killing 20 of 100 in a year is sustainable");
            p.KilledThisYear = 35;
            Check(p.BeingExterminated(),
                  "killing 35 is not - over the 28% that Fuller 1989 found causes decline");
            Check(Math.Abs(PlanetPopulation.SustainableHarvest - 0.28) < 0.001,
                  "and that threshold is the measured 28%, not a guess");
        }

        // ---- experience is not inheritance
        Console.WriteLine("--- learning is not heredity ---");
        {
            var g = Genome.Ancestral(Species.Wolf, 0);
            var w = new Animal(g, 0);
            double bornFear = w.Mind.FearOfPlayers;
            for (int i = 0; i < 12; i++) w.Mind.Hurt(0.6);
            Console.WriteLine("        after twelve maulings: " + w.Mind.Describe());
            Check(w.Mind.FearOfPlayers > bornFear + 0.2, "a wolf that keeps being shot learns to fear");
            Check(w.Mind.Nerve() < 0.4, "and loses its nerve");
            Check(w.Mind.FearOfPlayers <= 1.0 && w.Mind.Boldness >= 0.0,
                  "and no amount of experience pushes a trait out of its range");

            // Its children start where the GENOME says, not where it ended.
            var pupMind = new Personality(g);
            Check(Math.Abs(pupMind.FearOfPlayers - bornFear) < 1e-12,
                  "its pups are born as brave as the genome says - experience does not inherit");

            // Hunger makes an animal bolder, which is the interesting one.
            var hungry = new Animal(Genome.Ancestral(Species.Wolf, 0), 1);
            double calmBold = hungry.Mind.Boldness;
            for (int i = 0; i < 8; i++) hungry.Mind.Starved();
            Check(hungry.Mind.Boldness > calmBold,
                  "a starving wolf grows bolder - a hungry pack is the dangerous one");

            // Plasticity is heritable, and it is what selection can act on.
            var slow = Genome.Ancestral(Species.Wolf, 0); slow.V[Species.Wolf.IndexOf("Plasticity")] = 0.0;
            var fast = Genome.Ancestral(Species.Wolf, 0); fast.V[Species.Wolf.IndexOf("Plasticity")] = 1.0;
            var ws = new Animal(slow, 2); var wf = new Animal(fast, 3);
            ws.Mind.Hurt(1.0); wf.Mind.Hurt(1.0);
            Check(wf.Mind.FearOfPlayers > ws.Mind.FearOfPlayers,
                  "a plastic animal learns more from the same mauling than a rigid one");
            Check(Math.Abs(ws.Mind.FearOfPlayers - (1.0 - slow.Get("BornBold"))) < 1e-9,
                  "and an animal with no plasticity learns nothing at all");
        }

        // ---- hunger has to cost the big animals more
        Console.WriteLine("--- the price of being large ---");
        {
            var small = Genome.Ancestral(Species.Wolf, 0);
            var large = Genome.Ancestral(Species.Wolf, 0);
            large.V[Species.Wolf.IndexOf("Mass")] = Species.Wolf.Table[Species.Wolf.IndexOf("Mass")].Max;

            // Measured as TIME TO GET HUNGRY, not hunger after a fixed
            // window - with the feeding cycle at 150s both animals sit at
            // the cap after ten minutes and the comparison cannot be seen.
            // The first version of this check compared the capped values and
            // read as a failure when nothing was wrong with the model.
            var ws = new Animal(small, 0); var wl = new Animal(large, 1);
            double ts = 0.0, tl = 0.0;
            while (ws.Hunger < 1.0 && ts < 10000.0) { Lifecycle.Tick(ws, 1.0); ts += 1.0; }
            while (wl.Hunger < 1.0 && tl < 10000.0) { Lifecycle.Tick(wl, 1.0); tl += 1.0; }
            Console.WriteLine("        time to go hungry: 20kg " + ts.ToString("F0")
                              + "s, 140kg " + tl.ToString("F0") + "s");
            Check(tl < ts / 1.3,
                  "a 140kg wolf goes hungry considerably faster than a 20kg one");
            Check(ws.Alive && wl.Alive, "and neither has starved to death yet");

            // The ratio from the biology: starvation takes about five
            // feeding cycles, whatever the absolute scale is set to.
            var faster = new Animal(Genome.Ancestral(Species.Wolf, 0), 2);
            double t = 0.0;
            while (faster.Alive && t < Species.Wolf.FeedingCycleSeconds * 20.0)
            { Lifecycle.Tick(faster, 5.0); t += 5.0; }
            double cycles = t / Species.Wolf.FeedingCycleSeconds;
            Console.WriteLine("        an unfed default wolf died after "
                              + cycles.ToString("F1") + " feeding cycles, cause: "
                              + faster.CauseOfDeath);
            Check(faster.CauseOfDeath == "starved",
                  "an unfed wolf starves - it must not die of old age first, which is what "
                  + "the first choice of feeding cycle did");
            // The real fortnight-against-three-days ratio was the original
            // target and it was ABANDONED on purpose: at this compression a
            // wolf gets only a couple of feeding opportunities a year, which
            // turns food into a lottery that starves the population out. The
            // calibration that survived is the SHARE OF MORTALITY - Fuller
            // 1989 has 80% of deaths human-caused and 10% from other wolves,
            // leaving starvation a minor cause - so starving has to be slow.
            Check(cycles > 8.0,
                  "starving is slow, because the literature makes it a minor cause of death");

            // A wolf has to be able to get hungry MANY times in its life, or
            // hunger never drives anything and the food loop is decoration.
            var span = Genome.Ancestral(Species.Wolf, 0).Get("Lifespan");
            double feedsPerLife = span / Species.Wolf.FeedingCycleSeconds;
            Console.WriteLine("        a default wolf feeds about " + feedsPerLife.ToString("F0")
                              + " times in its life");
            Check(feedsPerLife >= 8.0,
                  "which is often enough for hunger to actually drive behaviour");

            // And the two clocks are deliberately different. Say so in a
            // check, so nobody "fixes" it by making them agree.
            Check(Math.Abs(Species.Wolf.FeedingCycleSeconds - Species.Wolf.YearSeconds) > 1.0,
                  "appetite and lifespan run on different clocks, on purpose");
        }

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL CHECKS PASSED" : fails + " CHECK(S) FAILED");
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
