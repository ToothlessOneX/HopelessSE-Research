using System;
using System.Collections.Generic;
using HopelessBiosphere.Animals;

// Which animals are physically in the world.
//
// The owner: "We don't need physical entities in the world the whole time.
// We only need to physically represent the ones within a reasonable
// distance of the player."
//
// MEASURED from SpaceEngineers.Game.AI.MySpaceFaunaComponent (ikdasm,
// 2026-10-22) - Keen's own wildlife presence rule:
//   SPHERE_SPAWN_DIST = 150 m, DESPAWN_DIST = 1000 m,
//   PROXIMITY_DIST = 50 m, TIMEOUT_DIST = 150 m,
//   ABANDON_DELAY = 45000, CLEAN_DELAY = 2400, UPDATE_INTERVAL = 120,
// and the component takes the MINIMUM DistanceSquared over every player.
public static class Near
{
    static int fails = 0;
    static void Check(bool ok, string label)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + label);
        if (!ok) fails++;
    }

    static List<double[]> At(params double[][] p) { return new List<double[]>(p); }

    public static void Main()
    {
        Console.WriteLine("=== HopelessWolves: only the ones near a player have bodies ===\n");

        Console.WriteLine("--- the distances are Keen's own ---");
        {
            // break: change SpawnMetres to a round number of my own
            Check(Math.Abs(Presence.SpawnMetres - 150.0) < 1e-9,
                  "wildlife appears at Keen's SPHERE_SPAWN_DIST of 150 m");
            Check(Math.Abs(Presence.DespawnMetres - 1000.0) < 1e-9,
                  "and goes away at its DESPAWN_DIST of 1000 m");
            Check(Math.Abs(Presence.MinSpawnMetres - 50.0) < 1e-9,
                  "and is never put inside PROXIMITY_DIST of somebody");
            // break: make the two distances equal
            Check(Presence.DespawnMetres > Presence.SpawnMetres * 3.0,
                  "the band between them is wide, which is what stops animals flickering");
        }

        Console.WriteLine("--- hysteresis, which is the whole point of two numbers ---");
        {
            // break: use one radius for both verdicts
            Check(Presence.Decide(false, 100.0) == Presence.Verdict.GiveBody,
                  "an animal with no body, inside 150 m, gets one");
            Check(Presence.Decide(false, 400.0) == Presence.Verdict.Leave,
                  "an animal with no body at 400 m is left alone");
            Check(Presence.Decide(true, 400.0) == Presence.Verdict.Leave,
                  "and an animal that ALREADY has one at 400 m keeps it");
            Check(Presence.Decide(true, 1200.0) == Presence.Verdict.TakeBody,
                  "only past 1000 m is the body taken away");

            // Walk a player back and forth across 150 m and count the changes.
            int changes = 0; bool body = false;
            for (int pass = 0; pass < 6; pass++)
                for (int step = 0; step < 40; step++)
                {
                    double d = 150.0 + (pass % 2 == 0 ? -1 : 1) * (step - 20) * 2.0;
                    var v = Presence.Decide(body, Math.Abs(d));
                    if (v == Presence.Verdict.GiveBody) { if (!body) changes++; body = true; }
                    else if (v == Presence.Verdict.TakeBody) { if (body) changes++; body = false; }
                }
            Console.WriteLine("        a player pacing across the 150 m line six times caused "
                              + changes + " spawn(s)/despawn(s)");
            Check(changes <= 2,
                  "loitering on the boundary does not make an animal flicker in and out");
        }

        Console.WriteLine("--- the nearest of ALL players, not the first ---");
        {
            // Both orders, because either one alone passes a broken
            // minimum: with the near player last, "keep the last" works;
            // with it first, "keep the first" does.
            var nearLast = At(new[] { 5000.0, 0, 0 }, new[] { 80.0, 0, 0 });
            var nearFirst = At(new[] { 80.0, 0, 0 }, new[] { 5000.0, 0, 0 });
            // break: assign best unconditionally instead of taking the minimum
            Check(Math.Abs(Presence.NearestPlayer(0, 0, 0, nearLast) - 80.0) < 1e-9,
                  "an animal is as near as the CLOSEST player when that one is last in the list");
            Check(Math.Abs(Presence.NearestPlayer(0, 0, 0, nearFirst) - 80.0) < 1e-9,
                  "and when that one is first");
            Check(double.IsPositiveInfinity(Presence.NearestPlayer(0, 0, 0, At())),
                  "and a world with nobody in it is not a world where everyone is at zero");
            Check(double.IsPositiveInfinity(Presence.NearestPlayer(0, 0, 0, null)),
                  "nor is a missing list");
        }

        Console.WriteLine("--- nothing is created or destroyed by moving tiers ---");
        {
            var planet = new PlanetPopulation { PlanetId = 1, PlanetRadius = 60000.0 };
            planet.SeedPrey();
            var pack = new Pack { Id = 0 };
            for (int i = 0; i < 10; i++)
            {
                var a = new Animal(Genome.Ancestral(Species.Wolf, 0), planet.NextAnimalId++);
                a.Age = a.Lifespan * 0.4;
                a.X = i * 60.0; a.Y = 0; a.Z = 0;     // a line out from the origin
                a.PackId = 0; pack.Members.Add(a);
            }
            planet.Packs.Add(pack);

            double before = planet.PreyTotal + planet.Predators;
            var give = new List<Animal>(); var take = new List<Animal>();
            Presence.Plan(planet, At(new[] { 0.0, 0.0, 0.0 }), 32, give, take);
            Console.WriteLine("        ten wolves strung out to 540 m: " + give.Count
                              + " get bodies, " + take.Count + " lose one");

            foreach (var a in give) a.BotId = 1000 + a.Id;
            double after = planet.PreyTotal + planet.Predators;
            // break: make Plan add or remove animals
            Check(Math.Abs(before - after) < 1e-9,
                  "giving animals bodies changed the population by nothing at all");
            // 50..150 m inclusive: at 60, 120 only (0 is inside PROXIMITY_DIST)
            Check(give.Count == 2,
                  "only the ones inside 150 m and outside 50 m were chosen: " + give.Count);
            // break: drop the MinSpawnMetres test
            Check(!give.Contains(pack.Members[0]),
                  "and the one standing on the player was not spawned on top of them");
        }

        Console.WriteLine("--- the budget, and who wins it ---");
        {
            var planet = new PlanetPopulation { PlanetId = 1, PlanetRadius = 60000.0 };
            var pack = new Pack { Id = 0 };
            for (int i = 0; i < 40; i++)
            {
                var a = new Animal(Genome.Ancestral(Species.Wolf, 0), planet.NextAnimalId++);
                a.Age = a.Lifespan * 0.4;
                a.X = 149.0 - i * 2.0; a.PackId = 0;   // all inside 150 m, nearest last
                pack.Members.Add(a);
            }
            planet.Packs.Add(pack);

            var give = new List<Animal>(); var take = new List<Animal>();
            Presence.Plan(planet, At(new[] { 0.0, 0.0, 0.0 }), 8, give, take);
            // break: let Plan ignore the budget
            Check(give.Count == 8, "no more animals get bodies than the budget allows");

            double worst = 0.0;
            foreach (var a in give) worst = Math.Max(worst, Math.Abs(a.X));
            double nearestLeftOut = double.MaxValue;
            foreach (var a in pack.Members)
                if (!give.Contains(a) && Math.Abs(a.X) >= Presence.MinSpawnMetres)
                    nearestLeftOut = Math.Min(nearestLeftOut, Math.Abs(a.X));
            Console.WriteLine("        furthest one given a body " + worst.ToString("F0")
                              + " m, nearest one left out " + nearestLeftOut.ToString("F0") + " m");
            // break: take candidates in list order instead of by distance
            Check(worst <= nearestLeftOut,
                  "and when there is not room for everyone, the NEAREST win");
        }

        Console.WriteLine("--- a body already held is not re-counted ---");
        {
            var planet = new PlanetPopulation { PlanetId = 1, PlanetRadius = 60000.0 };
            var pack = new Pack { Id = 0 };
            for (int i = 0; i < 6; i++)
            {
                var a = new Animal(Genome.Ancestral(Species.Wolf, 0), planet.NextAnimalId++);
                a.Age = a.Lifespan * 0.4; a.X = 100.0; a.PackId = 0;
                if (i < 4) a.BotId = 500 + i;
                pack.Members.Add(a);
            }
            planet.Packs.Add(pack);
            Check(Presence.Embodied(planet) == 4, "the planet knows how many bodies are out");

            var give = new List<Animal>(); var take = new List<Animal>();
            Presence.Plan(planet, At(new[] { 0.0, 0.0, 0.0 }), 5, give, take);
            // break: count embodied animals as candidates again
            Check(give.Count == 1,
                  "with four bodies already out and a budget of five, exactly one more is given");
            Check(take.Count == 0, "and nobody near the player is taken away");
        }

        Console.WriteLine("--- a dead animal does not keep its body ---");
        {
            var planet = new PlanetPopulation { PlanetId = 1, PlanetRadius = 60000.0 };
            var pack = new Pack { Id = 0 };
            var a1 = new Animal(Genome.Ancestral(Species.Wolf, 0), 1);
            a1.X = 100.0; a1.BotId = 77; a1.Alive = false; a1.CauseOfDeath = "old age";
            pack.Members.Add(a1);
            planet.Packs.Add(pack);

            var give = new List<Animal>(); var take = new List<Animal>();
            Presence.Plan(planet, At(new[] { 0.0, 0.0, 0.0 }), 32, give, take);
            // break: skip dead animals entirely in Plan
            Check(take.Contains(a1),
                  "a dead animal still holding a body is a body to take back");
            Check(!give.Contains(a1), "and it is certainly not given a new one");
        }

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL CHECKS PASSED" : fails + " CHECK(S) FAILED");
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
