using System;
using HopelessBiosphere.Animals;

// The genome, as the engine will actually store it.
//
// MEASURED from the installed game with ikdasm, 2026-10-22:
//   MyPlatformGameSettings.NAVMESH_CELL_SIZE = 0.2f
//   MyAgentDefinition defaults 1.6 / 0.8 / 0.6 / 85 (a PERSON's)
//   MyObjectBuilder_SessionSettings.TotalBotLimit = 32, Range(2, 100)
//   MyAIComponent.CanSpawnMoreBots: false unless server, else
//     GetGeneratedBotCount() < Session.TotalBotLimit
//
// The point of this suite is that a genome which cannot survive the trip
// into the engine fails HERE, offline, rather than producing an animal the
// size of an astronaut in a world nobody can reproduce.
public static class Body
{
    static int fails = 0;
    static void Check(bool ok, string label)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + label);
        if (!ok) fails++;
    }

    public static void Main()
    {
        Console.WriteLine("=== HopelessWolves: the body the engine will build ===\n");

        Console.WriteLine("--- the navmesh staircase is real and it is 0.2 m ---");
        {
            // break: change CellMetres to 0.1
            Check(Math.Abs(Shape.CellMetres - 0.2) < 1e-12,
                  "the cell is the measured NAVMESH_CELL_SIZE, not a convenient round number");

            // break: use Math.Round without AwayFromZero (banker's rounding)
            Check(Shape.Cells(0.5) == 3, "0.5 m is three cells, not two - the engine rounds away from zero");
            Check(Shape.Cells(0.83) == 4 && Math.Abs(Shape.FromCells(4) - 0.8) < 1e-12,
                  "and a genome asking for 0.83 m gets 0.8: the remainder does nothing");
            // break: let Cells return 0
            Check(Shape.Cells(0.0) == 1 && Shape.Cells(-5.0) == 1,
                  "nothing is ever zero cells tall, whatever the genome says");
        }

        Console.WriteLine("--- a wolf comes out wolf-sized ---");
        {
            var w = Shape.For(Genome.Ancestral(Species.Wolf, 0));
            Console.WriteLine("        " + w.Height.ToString("F1") + " m tall, "
                              + w.Radius.ToString("F1") + " m across, climbs "
                              + w.MaxClimb.ToString("F1") + " m, slope "
                              + w.MaxSlope.ToString("F0") + " deg, "
                              + w.Mass.ToString("F0") + " kg");

            // break: fall back to the MyAgentDefinition class defaults
            Check(w.Height < 1.6 - 1e-9,
                  "and not Keen's DEFAULT_AGENT_HEIGHT of 1.6, which is a person");
            Check(w.Radius < 0.8 - 1e-9,
                  "nor DEFAULT_AGENT_RADIUS of 0.8, for the same reason");
            Check(w.Height > 0.5 && w.Height < 1.2, "it is about shoulder height for a wolf");
            Check(w.Mass > 15.0 && w.Mass < 60.0, "and about the mass of one: " + w.Mass.ToString("F0") + " kg");

            // break: drop the Height/Radius staircase and pass metres through
            Check(Math.Abs(w.Height - w.HeightCells * Shape.CellMetres) < 1e-12
                  && Math.Abs(w.Radius - w.RadiusCells * Shape.CellMetres) < 1e-12,
                  "every dimension is a whole number of cells, because that is all the engine stores");
        }

        Console.WriteLine("--- a deer is built by the same code and is not a wolf ---");
        {
            var w = Shape.For(Genome.Ancestral(Species.Wolf, 0));
            var d = Shape.For(Genome.Ancestral(Species.Deer, 0));
            Console.WriteLine("        deer " + d.Height.ToString("F1") + " m, "
                              + d.Mass.ToString("F0") + " kg, damage " + d.Damage.ToString("F1"));
            Check(d.Mass > w.Mass, "the deer is the heavier animal");
            // break: give the deer the wolf's gene table
            Check(d.Damage < w.Damage, "and the weaker one in a fight");
            Check(!d.TargetsGrids, "a deer does not hunt built things");
        }

        Console.WriteLine("--- a climb the body cannot make is not a climb ---");
        {
            var g = Genome.Ancestral(Species.Wolf, 0);
            g.Set("HeightCells", 2.0);
            g.Set("ClimbCells", 6.0);
            var s = Shape.For(g);
            // break: remove the ClimbCells > HeightCells clamp
            Check(s.ClimbCells <= s.HeightCells,
                  "a half-metre animal does not step over a metre-and-a-bit, however the gene drifts");
            Check(s.MaxClimb <= s.Height + 1e-12,
                  "or the pathfinder plans a route the body cannot walk");
        }

        Console.WriteLine("--- morphology moves the body, and only in whole cells ---");
        {
            var small = Genome.Ancestral(Species.Wolf, 0);
            var large = Genome.Ancestral(Species.Wolf, 0);
            small.Set("HeightCells", 3.0);
            large.Set("HeightCells", 6.0);
            var a = Shape.For(small); var b = Shape.For(large);
            Check(b.Height > a.Height, "a lineage that grows taller is taller");
            // break: make FromCells return the raw gene value
            Check(Math.Abs((b.Height - a.Height) / Shape.CellMetres
                           - Math.Round((b.Height - a.Height) / Shape.CellMetres)) < 1e-9,
                  "and the difference is a whole number of cells, never a fraction of one");

            // Between two neighbouring cells there is nothing at all. The
            // guarantee lives in TWO places and both are checked, because
            // the first alone was not enough: Species.Clamp snaps a Cells
            // gene to a whole number, so a genome built through Set can
            // never be fractional and a broken Shape looked correct.
            var mid = Genome.Ancestral(Species.Wolf, 0);
            mid.Set("HeightCells", 3.4);
            // break: drop the Cells snap from Species.Clamp
            Check(Math.Abs(mid.Get("HeightCells") - 3.0) < 1e-12,
                  "a gene of kind Cells is snapped whole when it is written: "
                  + mid.Get("HeightCells").ToString("F2"));

            // And a genome that did NOT come through Set - loaded from a
            // save, hand-edited, written by an older version - must still
            // produce a body on the staircase.
            var raw = Genome.Ancestral(Species.Wolf, 0);
            raw.V[Species.Wolf.IndexOf("HeightCells")] = 3.4;
            var m = Shape.For(raw);
            // break: multiply the raw gene by CellMetres instead of FromCells
            Check(Math.Abs(m.Height - 0.6) < 1e-12 || Math.Abs(m.Height - 0.8) < 1e-12,
                  "and a genome from outside still lands on a cell, not between: "
                  + m.Height.ToString("F2") + " m");
            Check(Math.Abs(m.Height - m.HeightCells * Shape.CellMetres) < 1e-12,
                  "with the metres and the cell count agreeing, whatever it was handed");
        }

        Console.WriteLine("--- the engine's own cap on live animals ---");
        {
            // break: change DefaultBotLimit to something invented
            Check(Shape.DefaultBotLimit == 32,
                  "TotalBotLimit's measured default is 32, not a number I liked");
            Check(Shape.MinBotLimit == 2 && Shape.MaxBotLimit == 100,
                  "and its measured Range is 2 to 100");

            int wolves, prey;
            Shape.Budget(Shape.DefaultBotLimit, 18, 24, out wolves, out prey);
            Console.WriteLine("        at the default limit of " + Shape.DefaultBotLimit
                              + ": " + wolves + " wolves and " + prey + " prey live, the rest are numbers");
            // break: let Budget return what was asked for
            Check(wolves + prey < Shape.DefaultBotLimit,
                  "the budget stays inside the cap with room to spare");
            Check(wolves == 18, "the predators are held first, because they are what the plugin is about");
            Check(prey > 0, "but prey still get a share, or there is nothing to hunt where anyone can see");

            // Asked for more than exists.
            Shape.Budget(Shape.DefaultBotLimit, 500, 500, out wolves, out prey);
            Check(wolves + prey <= Shape.DefaultBotLimit,
                  "asking for five hundred does not get five hundred");
            Check(prey == 0,
                  "and when the predators fill the budget the prey are all numbers, which is honest");

            // A silly limit.
            Shape.Budget(2, 10, 10, out wolves, out prey);
            Check(wolves + prey <= 2, "a world set to the minimum holds almost nothing live");
            Shape.Budget(100000, 10, 10, out wolves, out prey);
            Check(wolves == 10 && prey == 10,
                  "and a world set past the maximum is still only asked for what is wanted");
        }

        Console.WriteLine("--- what the simulation wants against what the engine allows ---");
        {
            var p = new PlanetPopulation { PlanetId = 1, PlanetRadius = 60000.0 };
            p.SeedPrey();
            Console.WriteLine("        the range holds " + p.PreyCapacity.ToString("F0")
                              + " deer and about " + p.CarryingCapacity + " wolves");
            Console.WriteLine("        the engine will hold " + Shape.DefaultBotLimit + " animals in total");
            // break: raise VisibleHerbivores past the cap
            Check(p.VisibleHerbivores < Shape.DefaultBotLimit,
                  "so the visible herd budget alone stays under the engine's cap");
            Check(p.PreyCapacity > Shape.MaxBotLimit * 10,
                  "and the herd is orders of magnitude larger than anything that can be spawned - "
                  + "which is why it is a number");
        }

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL CHECKS PASSED" : fails + " CHECK(S) FAILED");
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
