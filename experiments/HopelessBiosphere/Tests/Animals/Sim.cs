using System;
using HopelessBiosphere.Animals;

// Does this design actually evolve anything?
//
// Run before any of it reaches the game, because a design that does not
// produce divergence offline will not produce it in game either - it will
// just produce wolves with jittered numbers and a log that says
// "generation 400".
//
// The world here is a STAND-IN, not a claim about Space Engineers. It
// models the three pressures with simple rules so the question being asked
// is about the selection machinery, not about the engine. What it can prove:
// that fitness tracks the pressure, that the population means move, that two
// lineages under different pressure separate, and that nothing runs away to
// its ceiling. What it cannot prove is any number about real wolves.
public static class Sim
{
    static int fails = 0;
    static void Check(bool ok, string label)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + label);
        if (!ok) fails++;
    }

    // ---- the stand-in world -------------------------------------------
    //
    // A "player" who fights in a particular way, and terrain of a given
    // steepness. A wolf's life is resolved against both.
    sealed class World
    {
        public double PlayerRange;      // how far out the player kills from
        public double PlayerDps;        // how fast they kill
        public double Steepness;        // the ground it has to cross
        public string Name = "";
    }

    static LifeRecord Live(Genome g, World w, Rng rng)
    {
        var r = new LifeRecord();

        double speed  = g.Get("SprintSpeed");
        double health = g.Get("Health");
        double dmg    = g.Get("Damage");
        double reach  = g.Get("AttackRadius");
        double slope  = g.Get("AgentSlope");
        double climb  = Engine.CellsToMetres(g.Get("ClimbCells"));

        // Crossing the ground. Too little slope tolerance or too short a
        // climb and it never arrives.
        double terrainFactor = slope >= w.Steepness ? 1.0 : slope / w.Steepness;
        if (climb < 0.3) terrainFactor *= 0.6;
        r.SteepestWalked = w.Steepness;

        // Closing the distance under fire. Faster wolves spend less time
        // being shot at.
        double exposure = w.PlayerRange / Math.Max(1.0, speed);
        double takenClosing = exposure * w.PlayerDps;

        bool arrived = terrainFactor > 0.5 && takenClosing < health;
        r.ReachedAPlayer = arrived;
        r.MetresTravelled = 400.0 * terrainFactor + rng.NextDouble() * 200.0;

        // How far it got before it died. This is what gives selection a
        // gradient where arriving is impossible: survive time under fire,
        // times speed, is distance closed.
        r.StartingDistance = w.PlayerRange;
        double survivedSeconds = health / Math.Max(0.1, w.PlayerDps);
        double closedMetres = Math.Min(w.PlayerRange, speed * survivedSeconds * terrainFactor);
        r.ClosestApproach = arrived ? 0.0 : Math.Max(0.0, w.PlayerRange - closedMetres);

        if (arrived)
        {
            // A melee. Damage per second it can land, against what is left
            // of its health.
            double left = health - takenClosing;
            double seconds = left / Math.Max(0.1, w.PlayerDps);
            r.SecondsLived = exposure + seconds;
            r.DamageDealt = dmg * (1.0 + reach) * Math.Min(seconds, 8.0) * 0.5;
            r.KilledByPlayer = true;
        }
        else
        {
            r.SecondsLived = 60.0 + 240.0 * terrainFactor;
            r.KilledByWorld = terrainFactor <= 0.5;
            r.DamageDealt = 0.0;
        }

        return r;
    }

    static void Run(Population p, Lineage l, World w, int lives)
    {
        for (int i = 0; i < lives; i++)
        {
            var g = p.NextIndividual(l);
            var r = Live(g, w, p.Random);
            p.Record(l, g, r);
        }
    }

    public static void Main()
    {
        Console.WriteLine("=== HopelessWolves: does the design evolve? ===\n");

        // ---- 1. mutation stays inside every gene's range
        Console.WriteLine("--- 1. mutation never leaves the rails ---");
        {
            var rng = new Rng(12345UL);
            var g = Genome.Ancestral(Species.Wolf, 0);
            for (int i = 0; i < 200000; i++) Breeding.Mutate(g, rng, 1.0);

            bool inRange = true, grainOk = true;
            for (int i = 0; i < g.V.Length; i++)
            {
                var d = Species.Wolf.Table[i];
                if (g.V[i] < d.Min - 1e-9 || g.V[i] > d.Max + 1e-9) inRange = false;
                if (d.Kind == GeneKind.Cells || d.Kind == GeneKind.Choice)
                    if (Math.Abs(g.V[i] - Math.Floor(g.V[i] + 0.5)) > 1e-9) grainOk = false;
                if (d.Kind == GeneKind.Switch)
                    if (g.V[i] != 0.0 && g.V[i] != 1.0) grainOk = false;
            }
            Check(inRange, "200k mutations and every gene is still inside its range");
            Check(grainOk, "cell genes are still whole cells and switches still 0 or 1");
        }

        // ---- 2. the same seed gives the same run
        Console.WriteLine("--- 2. a run is reproducible ---");
        {
            var a = new Population(999UL); var la = a.Found(Species.Wolf, 0, "A");
            var b = new Population(999UL); var lb = b.Found(Species.Wolf, 0, "B");
            var w = new World { PlayerRange = 120.0, PlayerDps = 22.0, Steepness = 40.0 };
            Run(a, la, w, 240); Run(b, lb, w, 240);
            bool same = Math.Abs(la.MeanScore - lb.MeanScore) < 1e-12
                     && la.Generation == lb.Generation;
            Check(same, "two populations on seed 999 ended identical - a report can be replayed");
        }

        // ---- 3. selection actually moves the population
        Console.WriteLine("--- 3. the pressure moves the animal ---");
        {
            // A sniper: kills from far off. Speed should matter most.
            var sniper = new World { Name = "sniper", PlayerRange = 300.0, PlayerDps = 30.0, Steepness = 30.0 };
            var p = new Population(7UL); var l = p.Found(Species.Wolf, 0, "vs sniper");
            int gi = Species.Wolf.IndexOf("SprintSpeed");
            double before = Population.Mean(l, gi);
            Run(p, l, sniper, 3000);
            double after = Population.Mean(l, gi);
            Console.WriteLine("        sprint speed " + before.ToString("F2") + " -> " + after.ToString("F2")
                              + " over " + l.Generation + " generations");
            Check(after > before + 0.5, "against a sniper the wolves got faster");

            // A brawler: kills at arm's length, hard. Health should matter.
            var brawler = new World { Name = "brawler", PlayerRange = 15.0, PlayerDps = 55.0, Steepness = 30.0 };
            var p2 = new Population(7UL); var l2 = p2.Found(Species.Wolf, 0, "vs brawler");
            int hi = Species.Wolf.IndexOf("Health");
            double hb = Population.Mean(l2, hi);
            Run(p2, l2, brawler, 3000);
            double ha = Population.Mean(l2, hi);
            Console.WriteLine("        health       " + hb.ToString("F1") + " -> " + ha.ToString("F1"));
            Check(ha > hb + 5.0, "against a brawler the wolves got tougher");
        }

        // ---- 4. the world selects on its own
        Console.WriteLine("--- 4. the planet selects too ---");
        {
            var flat  = new World { PlayerRange = 150.0, PlayerDps = 25.0, Steepness = 15.0 };
            var alpine= new World { PlayerRange = 150.0, PlayerDps = 25.0, Steepness = 75.0 };
            var pf = new Population(21UL); var lf = pf.Found(Species.Wolf, 0, "lowland");
            var pa = new Population(21UL); var la = pa.Found(Species.Wolf, 0, "alpine");
            Run(pf, lf, flat, 3000); Run(pa, la, alpine, 3000);
            int si = Species.Wolf.IndexOf("AgentSlope");
            double mf = Population.Mean(lf, si), ma = Population.Mean(la, si);
            Console.WriteLine("        slope tolerance lowland " + mf.ToString("F1")
                              + " vs alpine " + ma.ToString("F1"));
            Check(ma > mf + 2.0, "wolves on steep ground kept more slope tolerance than wolves on flat");
        }

        // ---- 5. two lineages under different pressure SEPARATE
        Console.WriteLine("--- 5. different pressure, different animal ---");
        {
            var sniper  = new World { PlayerRange = 320.0, PlayerDps = 30.0, Steepness = 20.0 };
            var brawler = new World { PlayerRange = 12.0,  PlayerDps = 60.0, Steepness = 20.0 };
            var p = new Population(55UL);
            var a = p.Found(Species.Wolf, 0, "runners"); var b = p.Found(Species.Wolf, 1, "bruisers");
            double sep0 = Population.Separation(a, b);
            for (int round = 0; round < 60; round++)
            {
                Run(p, a, sniper, 50);
                Run(p, b, brawler, 50);
                p.Share(24);
            }
            double sep1 = Population.Separation(a, b);
            Console.WriteLine("        separation " + (sep0*100).ToString("F2") + "% -> "
                              + (sep1*100).ToString("F2") + "%");
            Console.WriteLine(p.Report().TrimEnd());
            Check(sep1 > sep0 + 0.02, "the two lineages drifted measurably apart");
            Check(a.Slots >= 1 && b.Slots >= 1, "neither lineage was starved out of existence");
            Check(a.Slots + b.Slots == 24, "every spawn slot was handed out, none invented");
        }

        // ---- 6. nothing runs away to its ceiling
        Console.WriteLine("--- 6. upkeep stops the sliders pegging right ---");
        {
            var easy = new World { PlayerRange = 10.0, PlayerDps = 1.0, Steepness = 5.0 };
            var p = new Population(3UL); var l = p.Found(Species.Wolf, 0, "unopposed");
            Run(p, l, easy, 6000);
            int pegged = 0;
            var sb = new System.Text.StringBuilder();
            for (int gi = 0; gi < Species.Wolf.Count; gi++)
            {
                var d = Species.Wolf.Table[gi];
                if (d.Kind != GeneKind.Continuous) continue;
                double m = Population.Mean(l, gi);
                double frac = (m - d.Min) / (d.Max - d.Min);
                if (frac > 0.95) { pegged++; sb.Append(' ').Append(d.Name); }
            }
            Console.WriteLine("        generations " + l.Generation + ", genes pegged at ceiling: " + pegged + sb);
            Check(pegged == 0, "6000 lives with almost no threat and nothing maxed out");
        }

        // ---- 7. a new shape has to be earned
        Console.WriteLine("--- 7. the body changes last ---");
        {
            Check(Speciation.EarnedMorph(0.0, Species.Wolf) == 0, "no divergence, no new shape");
            Check(Speciation.EarnedMorph(Speciation.DivergencePerMorph * 0.99, Species.Wolf) == 0,
                  "just short of the threshold is still the ancestral shape");
            Check(Speciation.EarnedMorph(Speciation.DivergencePerMorph, Species.Wolf) == 1,
                  "crossing one threshold earns exactly one step");
            Check(Speciation.EarnedMorph(10.0, Species.Wolf) == Speciation.MorphCountFor(Species.Wolf) - 1,
                  "and it never runs past the last shape anyone authored");

            var g = Genome.Ancestral(Species.Wolf, 0);
            Check(!Speciation.Advance(g), "a vanilla wolf is not handed a new body");

            // Push the genome a long way, then check the body follows ONE
            // step at a time rather than jumping to the end.
            for (int i = 0; i < Species.Wolf.Count; i++)
                if (Species.Wolf.Table[i].Kind == GeneKind.Continuous)
                    g.V[i] = Species.Wolf.Table[i].Max;
            int steps = 0;
            while (Speciation.Advance(g)) steps++;
            Console.WriteLine("        a fully diverged genome walked " + steps + " morph steps, ending at #"
                              + g.Get("Morph").ToString("F0"));
            Check(steps >= 1, "a far-diverged lineage does eventually change shape");
            Check(g.Get("Morph") == Speciation.MorphCountFor(Species.Wolf) - 1, "and arrives at the last authored morph");

            // And never backwards.
            double held = g.Get("Morph");
            for (int i = 0; i < Species.Wolf.Count; i++) g.V[i] = Species.Wolf.Table[i].Ancestral;
            g.V[Species.Wolf.IndexOf("Morph")] = held;
            Speciation.Advance(g);
            Check(g.Get("Morph") == held, "a lineage that regresses genetically keeps its shape - no flicker");
        }

        // ---- 8. the quantisation is respected end to end
        Console.WriteLine("--- 8. the 0.2m navmesh staircase ---");
        {
            Check(Math.Abs(Engine.CellSizeMetres - 0.2) < 1e-12,
                  "the cell size matches MyPlatformGameSettings.NAVMESH_CELL_SIZE as measured");
            Check(Math.Abs(Engine.CellsToMetres(3.0) - 0.6) < 1e-12,
                  "3 cells is 0.60m - the wolf's shipped 0.48 rounded up");
            int ri = Species.Wolf.IndexOf("RadiusCells");
            Check(Species.Wolf.Table[ri].Kind == GeneKind.Cells,
                  "agent radius is a cell gene, so it cannot drift by amounts the engine ignores");
            Check(Species.Wolf.Clamp(ri, 3.4) == 3.0 && Species.Wolf.Clamp(ri, 3.6) == 4.0,
                  "and it rounds to whole cells");
        }

        // ---- 9. the three things a break test caught me not testing
        //
        // Each of these guards a behaviour that a deliberate fault was able
        // to remove while every check above still passed. A check that
        // cannot see the fault it is supposed to guard is not a check.
        Console.WriteLine("--- 9. what the break test said I was not checking ---");
        {
            // (a) The morph must not feed its own divergence. Otherwise one
            // lucky shape change raises divergence, which unlocks the next
            // shape, which raises it again - a ratchet from one mutation to
            // a whole new animal.
            var plain = Genome.Ancestral(Species.Wolf, 0);
            double d0 = plain.Divergence();
            plain.V[Species.Wolf.IndexOf("Morph")] = Speciation.MorphCountFor(Species.Wolf) - 1;
            Check(Math.Abs(plain.Divergence() - d0) < 1e-12,
                  "changing the body does NOT change divergence - no speciation ratchet");

            // (b) Upkeep has to actually bite. Same life, two bodies: the
            // cheap one must come out ahead, or there is no price on being
            // enormous and every gene drifts upward unopposed.
            var cheap = Genome.Ancestral(Species.Wolf, 0);
            var dear  = Genome.Ancestral(Species.Wolf, 0);
            foreach (var n in new[] { "Mass", "Health", "Damage", "SprintSpeed", "BodyScale" })
            {
                int i = Species.Wolf.IndexOf(n);
                cheap.V[i] = Species.Wolf.Table[i].Min;
                dear.V[i]  = Species.Wolf.Table[i].Max;
            }
            var sameLife = new LifeRecord
            {
                SecondsLived = 300.0, MetresTravelled = 500.0, DamageDealt = 50.0,
                ReachedAPlayer = true, StartingDistance = 100.0, ClosestApproach = 0.0,
                SteepestWalked = 30.0
            };
            double sc = Fitness.Score(cheap, sameLife);
            double sd = Fitness.Score(dear, sameLife);
            Console.WriteLine("        identical life: cheap body " + sc.ToString("F3")
                              + " vs expensive body " + sd.ToString("F3"));
            Check(sc > sd, "for the same achievement, the cheaper animal scores higher");
            Check(Fitness.Upkeep(dear) > Fitness.Upkeep(cheap) + 0.5,
                  "and the upkeep bill itself separates them clearly");

            // (c) The founder must die. An invented score that outranks
            // every real animal keeps an unmutated ancestor breeding forever.
            var p9 = new Population(4242UL);
            var l9 = p9.Found(Species.Wolf, 0, "founder test");
            Check(l9.HasFounder, "a new lineage starts with a founder to breed from");
            var w9 = new World { PlayerRange = 100.0, PlayerDps = 20.0, Steepness = 30.0 };
            Run(p9, l9, w9, p9.GenerationSize + 4);
            Check(!l9.HasFounder, "once there are real lives the founder is dropped");
            bool anyAncestral = false;
            for (int i = 0; i < l9.Pool.Count; i++)
                if (l9.Pool[i].Generation == 0) anyAncestral = true;
            Check(!anyAncestral, "and no generation-zero genome is still in the breeding pool");
        }

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL CHECKS PASSED" : fails + " CHECK(S) FAILED");
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
