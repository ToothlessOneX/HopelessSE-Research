using System;
using System.Collections.Generic;
using HopelessBiosphere.Animals;

// Taming, and whether it is balanced.
//
// MEASURED, from Belyaev's farm-fox experiment:
//   fewer than 20% of foxes bred each generation, on tolerance of human
//   contact alone; the tameness score rose from generation 2; by
//   generation 6 a new top class was needed; 35% were in it by generation
//   20 and 70-80% by generation 30; correlated changes followed - piebald
//   coats at generations 8-10, then floppy ears and curled tails, shorter
//   skulls, longer breeding seasons and litters one cub larger.
//
// What this suite asserts is the SHAPE that was measured - generational,
// slow, unreachable within one life, and worth nothing without sustained
// selection. It does NOT assert his class percentages: that boundary was a
// handler's behavioural rating, and mapping it onto a number here would be
// inventing the mapping and then claiming the agreement.
public static class Tame
{
    static int fails = 0;
    static void Check(bool ok, string label)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + label);
        if (!ok) fails++;
    }

    static Animal Wolf(double tameness, int id)
    {
        var g = Genome.Ancestral(Species.Wolf, 0);
        g.Set("Tameness", tameness);
        var a = new Animal(g, id);
        a.Age = a.Lifespan * 0.4;
        return a;
    }

    static double FeedHard(Animal a, int times)
    {
        for (int i = 0; i < times; i++) { a.Hunger = 0.9; Taming.Feed(a, 1.0, null, 0.0); }
        return a.Mind.Affinity;
    }

    public static void Main()
    {
        Console.WriteLine("=== HopelessWolves: taming, and what it costs ===\n");

        Console.WriteLine("--- two layers, and they are not the same thing ---");
        {
            var a = Wolf(0.05, 1);
            // break: start Affinity at 0 regardless of the gene
            Check(Math.Abs(a.Mind.Affinity - 0.05) < 1e-9,
                  "a cub starts where its lineage left off, not at zero");

            var tameBorn = Wolf(0.80, 2);
            Check(tameBorn.Mind.Affinity > a.Mind.Affinity,
                  "and a cub of a tamed lineage starts further along");

            // break: let FedByPlayer learn toward 1.0
            double wild = FeedHard(Wolf(0.05, 3), 60);
            Console.WriteLine("        a wild-gened wolf fed sixty times reaches affinity "
                              + wild.ToString("F2"));
            Check(wild < 0.45,
                  "no amount of feeding domesticates a wild-born wolf inside its own life");
            Check(wild > 0.25,
                  "but it can certainly be got used to a person");

            double tamed = FeedHard(Wolf(0.90, 4), 60);
            Console.WriteLine("        a wolf of a tamed lineage reaches " + tamed.ToString("F2"));
            Check(tamed > Taming.EliteAffinity,
                  "while one bred for it goes past anything a wild lineage can reach");
        }

        Console.WriteLine("--- a full wolf cannot be bought ---");
        {
            var hungry = Wolf(0.05, 5); hungry.Hunger = 0.9;
            var full = Wolf(0.05, 6); full.Hunger = 0.0;
            double gotHungry = Taming.Feed(hungry, 1.0, null, 0.0);
            double gotFull = Taming.Feed(full, 1.0, null, 0.0);
            Console.WriteLine("        one meal is worth " + gotHungry.ToString("F2")
                              + " to a starving wolf and " + gotFull.ToString("F2") + " to a fed one");
            // break: make FeedValue a constant
            Check(gotFull < 0.05,
                  "standing at a den with a crate of meat buys nothing from a fed pack");
            Check(gotHungry > 0.5,
                  "but finding them hungry is worth a great deal");
            // break: drop the squaring in FeedValue
            var middling = Wolf(0.05, 7); middling.Hunger = 0.5;
            Check(Taming.FeedValue(middling) < 0.35,
                  "and half-hungry is worth much less than half as much");
        }

        Console.WriteLine("--- everything is spent the moment a player shoots one ---");
        {
            var a = Wolf(0.05, 8);
            FeedHard(a, 40);
            double earned = a.Mind.Affinity;
            a.Mind.Hurt(0.5);
            Console.WriteLine("        affinity " + earned.ToString("F2") + " -> "
                              + a.Mind.Affinity.ToString("F2") + " after one shot");
            // break: leave Affinity alone in Hurt
            Check(a.Mind.Affinity < earned * 0.35,
                  "a single injury spends most of what feeding bought");

            var pack = new Pack { Id = 0 };
            for (int i = 0; i < 5; i++) { var m = Wolf(0.05, 20 + i); FeedHard(m, 40); pack.Members.Add(m); }
            double packBefore = Taming.PackAffinity(pack);
            var victim = pack.Members[4];
            victim.Alive = false;
            pack.Forget(victim, true);
            double packAfter = Taming.PackAffinity(pack);
            Console.WriteLine("        pack affinity " + packBefore.ToString("F2") + " -> "
                              + packAfter.ToString("F2") + " after one was killed in front of them");
            // break: ignore toPlayer in SawPackmateDie
            Check(packAfter < packBefore * 0.7,
                  "and a player cannot cull a pack and keep the survivors");
        }

        Console.WriteLine("--- a pack follows its breeding pair, not a show of hands ---");
        {
            var alphaTame = new Pack { Id = 0 };
            var restTame = new Pack { Id = 1 };
            for (int i = 0; i < 6; i++)
            {
                // Age decides the alpha, so the oldest is the leader.
                var a = Wolf(0.05, 30 + i); a.Age = a.Lifespan * (0.8 - 0.1 * i);
                var b = Wolf(0.05, 40 + i); b.Age = b.Lifespan * (0.8 - 0.1 * i);
                if (i < 2) FeedHard(a, 40); else FeedHard(b, 40);
                alphaTame.Members.Add(a); restTame.Members.Add(b);
            }
            double lead = Taming.PackAffinity(alphaTame);
            double crowd = Taming.PackAffinity(restTame);
            Console.WriteLine("        winning the breeding pair: " + lead.ToString("F2")
                              + "   winning four youngsters: " + crowd.ToString("F2"));
            // break: average every member equally
            Check(lead > crowd * 1.5,
                  "taming the pair that leads is worth far more than taming the rest");
        }

        Console.WriteLine("--- a tame wolf is still a wolf ---");
        {
            var pack = new Pack { Id = 0 };
            for (int i = 0; i < 5; i++)
            {
                var m = Wolf(0.95, 50 + i); m.Age = m.Lifespan * (0.8 - 0.1 * i);
                FeedHard(m, 40); m.Hunger = 0.1;
                pack.Members.Add(m);
            }
            Check(Taming.Tolerates(pack), "a tamed, fed pack will let a player walk up to it");

            foreach (var m in pack.Members) m.Hunger = 1.2;
            // break: decide Tolerates on affinity alone
            Check(!Taming.Tolerates(pack),
                  "and a tamed pack that has not eaten will NOT - hunger wins, because that is what it is");

            // The SAME animal, twice, differing only in affinity. Comparing
            // a tame wolf with a different wild one passed even with the
            // affinity term deleted, because the two differed in hunger and
            // boldness as well and the comparison never ran the branch.
            var hostile = Wolf(0.95, 60); hostile.Hunger = 1.2;
            hostile.Mind.Affinity = 0.0;
            var friendly = Wolf(0.95, 61); friendly.Hunger = 1.2;
            friendly.Mind.Boldness = hostile.Mind.Boldness;
            friendly.Mind.FearOfPlayers = hostile.Mind.FearOfPlayers;
            friendly.Mind.Affinity = 0.95;
            Console.WriteLine("        the same starving wolf, hostile " + Taming.NerveToward(hostile).ToString("F2")
                              + " and tame " + Taming.NerveToward(friendly).ToString("F2"));
            // break: ignore Affinity in NerveToward
            Check(Taming.NerveToward(friendly) < Taming.NerveToward(hostile) * 0.3,
                  "affinity is most of what stops a starving tame wolf going at a player");
        }

        Console.WriteLine("--- affinity fades, injury does not ---");
        {
            var a = Wolf(0.05, 70);
            FeedHard(a, 40);
            double held = a.Mind.Affinity;
            double fear = a.Mind.FearOfPlayers;
            a.Mind.Forget(Taming.ForgettingHalfLife(Species.Wolf), Taming.ForgettingHalfLife(Species.Wolf));
            Console.WriteLine("        after one half-life away: affinity " + held.ToString("F2")
                              + " -> " + a.Mind.Affinity.ToString("F2"));
            // break: decay FearOfPlayers in Forget too
            Check(Math.Abs(a.Mind.Affinity - held * 0.5) < 0.02,
                  "a player who walks away comes back to animals that half remember them");
            Check(Math.Abs(a.Mind.FearOfPlayers - fear) < 1e-9,
                  "but being shot is a fact, and facts do not fade");
        }

        Console.WriteLine("--- the syndrome follows the behaviour, it does not lead it ---");
        {
            // break: make DomesticationSyndrome linear in Tameness from 0
            Check(Taming.DomesticationSyndrome(Genome.Ancestral(Species.Wolf, 0)) < 1e-9,
                  "a wild lineage shows none of it");
            var mid = Genome.Ancestral(Species.Wolf, 0); mid.Set("Tameness", 0.35);
            Check(Taming.DomesticationSyndrome(mid) < 0.05,
                  "nor does one a third of the way there - the coats did not appear until generation eight");
            var far = Genome.Ancestral(Species.Wolf, 0); far.Set("Tameness", 0.90);
            Check(Taming.DomesticationSyndrome(far) > 0.9,
                  "a thoroughly tamed one shows it plainly");
        }

        Console.WriteLine("--- inheritance is particulate, or selection has nothing to work on ---");
        {
            var rng = new Rng(9UL);
            var mum = Genome.Ancestral(Species.Wolf, 0); mum.Set("Tameness", 0.40);
            var dad = Genome.Ancestral(Species.Wolf, 0); dad.Set("Tameness", 0.60);
            int outside = 0, n = 2000;
            double lo = 1.0, hi = 0.0;
            for (int i = 0; i < n; i++)
            {
                var kid = Breeding.Breed(mum, dad, rng);
                double t = kid.Get("Tameness");
                if (t < 0.40 - 1e-9 || t > 0.60 + 1e-9) outside++;
                if (t < lo) lo = t; if (t > hi) hi = t;
            }
            Console.WriteLine("        2000 cubs of a 0.40 and a 0.60 parent spanned "
                              + lo.ToString("F2") + " to " + hi.ToString("F2") + "; "
                              + (100.0 * outside / n).ToString("F0") + "% fell outside both parents");
            // break: blend between the parents instead of midparent + segregation
            Check(outside > n / 8,
                  "some cubs fall OUTSIDE both parents - transgressive segregation, which is how "
                  + "a breeder gets a line better than anything they started with");
            Check(hi > 0.60 + 0.02,
                  "and a lineage can therefore pass its best ancestor, instead of only approaching it");

            // Identical parents: no segregation, and mutation alone.
            var same = Breeding.Breed(mum, mum.Clone(), rng);
            Check(Math.Abs(same.Get("Tameness") - 0.40) < 1e-9,
                  "two identical parents give an identical cub - the spread comes from their difference");
        }

        Console.WriteLine("--- the balance: selection moves a lineage, kindness does not ---");
        {
            // Belyaev's protocol against casual play, same code, same seeds.
            double selected = RunGenerations(25, 4, Taming.BelyaevBreedingShare);
            double casual = RunGenerations(25, 1, 1.00);
            Console.WriteLine("        after 25 generations of breeding the tamest fifth: Tameness "
                              + selected.ToString("F3"));
            Console.WriteLine("        after 25 generations of feeding everyone and selecting nobody: "
                              + casual.ToString("F3"));
            // break: let Affinity feed back into the genome
            Check(casual < 0.15,
                  "feeding wolves without selecting them moves the lineage essentially nowhere");
            Check(selected > casual * 3.0,
                  "while sustained selection moves it a long way");
            Check(selected < 0.95,
                  "and twenty-five generations is still not a finished job");
        }

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL CHECKS PASSED" : fails + " CHECK(S) FAILED");
        Environment.Exit(fails == 0 ? 0 : 1);
    }

    /// <summary>Belyaev's protocol, as a function of selection intensity.</summary>
    static double RunGenerations(int generations, int contacts, double share)
    {
        var rng = new Rng(4242);
        int id = 0;
        var gen = new List<Animal>();
        for (int i = 0; i < 120; i++)
        {
            var a = new Animal(Genome.Founder(Species.Wolf, 0, rng, 0.10), id++);
            a.Age = a.Lifespan * 0.3;
            gen.Add(a);
        }
        for (int g = 0; g < generations; g++)
        {
            foreach (var a in gen)
                for (int c = 0; c < contacts; c++) { a.Hunger = 0.8; Taming.Feed(a, 1.0, null, 0.0); }

            var kept = Taming.SelectForTameness(gen, share);
            var next = new List<Animal>();
            for (int i = 0; i < 120; i++)
            {
                var mum = kept[rng.NextInt(kept.Count)];
                var dad = kept[rng.NextInt(kept.Count)];
                var child = Breeding.Breed(mum.Gene, dad.Gene, rng);
                Breeding.Mutate(child, rng, 0.25);
                var a = new Animal(child, id++);
                a.Age = a.Lifespan * 0.3;
                next.Add(a);
            }
            gen = next;
        }
        double mean = 0.0;
        foreach (var a in gen) mean += a.Gene.Get("Tameness");
        return mean / gen.Count;
    }
}
