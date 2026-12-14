using System;
using System.Collections.Generic;
using HopelessBiosphere.Animals;

// How the young are physically represented.
//
// MEASURED, wolf pups: first out of the den at about 24 days; moved to a
// rendezvous site at 8-16 weeks; travelling with the pack at 27-51 weeks;
// "nearly indistinguishable from adults" at 14-27 weeks; full skeletal
// growth at 1-3 years. Weights 3.5 lb at two weeks, 22-30 lb at 8-16
// weeks, 28-70 lb at 14-27 weeks, 60-100 lb grown.
// White-tailed fawns: hiders, left bedded alone for hours at a time for
// the first few weeks; 6-8 lb at birth, 60-70 lb by the first winter.
//
// MEASURED, the engine: MyCharacterDefinition has NO model scale; an .mwm
// keyframe carries rotation and translation only; MyPositionComponentBase
// .Scale bakes a uniform scale into the world matrix the renderer uses.
public static class Young
{
    static int fails = 0;
    static void Check(bool ok, string label)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + label);
        if (!ok) fails++;
    }

    static Animal At(Species sp, double ageFraction, int id)
    {
        var a = new Animal(Genome.Ancestral(sp, 0), id);
        a.Age = a.Lifespan * ageFraction;
        return a;
    }

    public static void Main()
    {
        Console.WriteLine("=== HopelessWolves: the young, and how they are drawn ===\n");

        Console.WriteLine("--- a newborn is not its parents' size ---");
        {
            var g = Genome.Ancestral(Species.Wolf, 0);
            var adult = Shape.For(g, 1.0);
            var newborn = Shape.For(g, Growth.LinearScale(Species.Wolf, 0.0));
            Console.WriteLine("        adult " + adult.Height.ToString("F1") + " m / "
                              + adult.Mass.ToString("F0") + " kg;  newborn "
                              + newborn.Height.ToString("F1") + " m / "
                              + newborn.Mass.ToString("F1") + " kg");
            // break: make Shape.For(g) ignore growth
            Check(newborn.Height < adult.Height - 1e-9,
                  "a newborn gets a smaller navmesh agent than an adult");
            Check(newborn.Mass < adult.Mass * 0.2,
                  "and much less mass, because mass goes as the cube of size");
            Check(newborn.HeightCells >= 1,
                  "but never zero cells tall, whatever the curve says");
        }

        Console.WriteLine("--- the curve is the weight tables, not a drawing ---");
        {
            // break: return a constant from NewbornMassShare
            double wolfBorn = Growth.LinearScale(Species.Wolf, 0.0);
            double deerBorn = Growth.LinearScale(Species.Deer, 0.0);
            Console.WriteLine("        newborn linear size: wolf " + wolfBorn.ToString("F2")
                              + " (3.5 lb of 80), deer " + deerBorn.ToString("F2") + " (7 lb of 100)");
            Check(Math.Abs(wolfBorn - Math.Pow(0.044, 1.0 / 3.0)) < 0.01,
                  "the wolf's is the cube root of its measured birth mass share");
            Check(Math.Abs(deerBorn - Math.Pow(0.07, 1.0 / 3.0)) < 0.01,
                  "and the deer's of its own");
            // break: give both species the same newborn share
            Check(deerBorn > wolfBorn,
                  "a fawn is born a larger fraction of its mother than a wolf pup is");

            // break: make LinearScale monotonic decreasing, or constant
            double prev = -1;
            for (double f = 0.0; f <= 0.25; f += 0.01)
            {
                double s = Growth.LinearScale(Species.Wolf, f);
                if (s < prev - 1e-12) { Check(false, "growth never goes backwards"); prev = -2; break; }
                prev = s;
            }
            if (prev > -2) Check(true, "growth never goes backwards");
            Check(Math.Abs(Growth.LinearScale(Species.Wolf, 1.0) - 1.0) < 1e-12,
                  "and a grown animal is exactly its own size, not 0.99 of it");
        }

        Console.WriteLine("--- near adult size by the time they travel ---");
        {
            // This is the whole reason the design works: the hard case, a
            // quarter-size animal walking with the pack, never arises.
            double atPupEnd = Growth.LinearScale(Species.Wolf, Lifecycle.PupShare);
            Console.WriteLine("        a wolf leaving the pup stage is " + atPupEnd.ToString("F2")
                              + " of adult length");
            // break: slow AdultBy down so they travel while tiny
            Check(atPupEnd > 0.80,
                  "by the age a pup stops being hidden it is nearly indistinguishable from an adult");
            double fawnAtPupEnd = Growth.LinearScale(Species.Deer, Lifecycle.PupShare);
            Check(fawnAtPupEnd > 0.80, "and so is a fawn: " + fawnAtPupEnd.ToString("F2"));
        }

        Console.WriteLine("--- hidden young are not out in the world ---");
        {
            var pup = At(Species.Wolf, 0.02, 1);
            var grown = At(Species.Wolf, 0.5, 2);
            Console.WriteLine("        pup stage " + pup.Stage + ", adult stage " + grown.Stage);
            // break: make Growth.Hidden always false
            Check(Growth.Hidden(pup), "a pup counts as hidden");
            Check(!Growth.Hidden(grown), "a grown wolf does not");

            // break: give a hidden animal the full 150 m reach
            Check(Presence.ReachFor(pup) < Presence.SpawnMetres,
                  "and it is only drawn from much closer than an adult: "
                  + Presence.ReachFor(pup).ToString("F0") + " m against "
                  + Presence.SpawnMetres.ToString("F0"));

            Check(Presence.Decide(false, 100.0, Presence.ReachFor(pup), true) == Presence.Verdict.Leave,
                  "a player a hundred metres off does not see pups");
            Check(Presence.Decide(false, 20.0, Presence.ReachFor(pup), true) == Presence.Verdict.GiveBody,
                  "but standing at the den, they do");
            // break: use DespawnMetres for hidden young too
            Check(Presence.Decide(true, 120.0, Presence.ReachFor(pup), true) == Presence.Verdict.TakeBody,
                  "and the pup goes away again as they step back, rather than following at range");
            Check(Presence.Decide(true, 120.0, Presence.SpawnMetres, false) == Presence.Verdict.Leave,
                  "while an adult at the same distance keeps its body");
        }

        Console.WriteLine("--- a den full of pups does not cost the pack its bodies ---");
        {
            var planet = new PlanetPopulation { PlanetId = 1, PlanetRadius = 60000.0 };
            var pack = new Pack { Id = 0 };
            // Six pups at the den, four adults ranging out to 140 m.
            for (int i = 0; i < 6; i++)
            {
                var p = At(Species.Wolf, 0.02, planet.NextAnimalId++);
                p.X = 300.0 + i; p.PackId = 0; pack.Members.Add(p);
            }
            for (int i = 0; i < 4; i++)
            {
                var a = At(Species.Wolf, 0.5, planet.NextAnimalId++);
                a.X = 80.0 + i * 15.0; a.PackId = 0; pack.Members.Add(a);
            }
            planet.Packs.Add(pack);

            var give = new List<Animal>(); var take = new List<Animal>();
            var player = new List<double[]> { new[] { 0.0, 0.0, 0.0 } };
            Presence.Plan(planet, player, 32, give, take);
            Console.WriteLine("        player 300 m from the den: " + give.Count + " bodies given");
            // break: ignore hidden-ness in Plan
            Check(give.Count == 4,
                  "the four adults get bodies and the six pups at the den do not");

            // Now walk to the den.
            player[0] = new[] { 300.0, 0.0, 0.0 };
            give.Clear(); take.Clear();
            Presence.Plan(planet, player, 32, give, take);
            int pups = 0;
            foreach (var a in give) if (Growth.Hidden(a)) pups++;
            Console.WriteLine("        player standing at the den: " + pups + " pups drawn");
            Check(pups == 6, "walk up to it and the whole litter is there");
        }

        Console.WriteLine("--- the engine can only scale the picture, so say so ---");
        {
            var g = Genome.Ancestral(Species.Wolf, 0);
            var s = Shape.For(g, 0.5);
            // break: drop Growth from AgentShape
            Check(Math.Abs(s.Growth - 0.5) < 1e-12,
                  "the shape carries what the entity has to be drawn at");
            Check(Math.Abs(Shape.For(g, 1.0).Growth - 1.0) < 1e-12,
                  "and an adult is drawn at its own size");
            // The navmesh agent is still a whole number of cells at any age.
            for (double f = 0.0; f <= 1.0; f += 0.03)
            {
                var y = Shape.For(g, Growth.LinearScale(Species.Wolf, f));
                if (Math.Abs(y.Height - y.HeightCells * Shape.CellMetres) > 1e-12)
                { Check(false, "a young animal's agent is still on the navmesh staircase"); break; }
                if (f > 0.99) Check(true, "a young animal's agent is still on the navmesh staircase");
            }
            // break: let Growth.Cells return 0
            Check(Growth.Cells(4, 0.01) >= 1 && Growth.Cells(1, 0.5) >= 1,
                  "and never zero cells, however small the animal");
            Check(Growth.Cells(4, 1.0) == 4, "a grown animal keeps every cell it had");
        }

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL CHECKS PASSED" : fails + " CHECK(S) FAILED");
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
