using System;
using System.Collections.Generic;
using HopelessBiosphere.Animals;

// The debug overlay: what the simulation looks like, drawn in the world.
//
// It exists because this project has run blind. The thing it must show
// above all is the part of the population the ENGINE has never heard of -
// animals the simulation believes in that have no body - because that is
// exactly where a fault hides.
public static class Seen
{
    static int fails = 0;
    static void Check(bool ok, string label)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + label);
        if (!ok) fails++;
    }

    static readonly double[] Up = { 0.0, 1.0, 0.0 };

    static PlanetPopulation Range()
    {
        return new PlanetPopulation { PlanetId = 1, PlanetRadius = 60000.0 };
    }

    static Animal Wolf(PlanetPopulation p, double x, double ageFraction)
    {
        var a = new Animal(Genome.Ancestral(Species.Wolf, 0), p.NextAnimalId++);
        a.Age = a.Lifespan * ageFraction; a.X = x;
        return a;
    }

    static int Count(List<Mark> m, string why)
    {
        int n = 0;
        for (int i = 0; i < m.Count; i++) if (m[i].Why != null && m[i].Why.Contains(why)) n++;
        return n;
    }

    /// <summary>
    /// Exactly this label, not a substring of it.
    ///
    /// "despawn band" CONTAINS "spawn band", so the substring count found
    /// ninety-six of a band there are forty-eight of and the check failed.
    /// The model was right and the test was wrong, which is the usual way
    /// round and worth leaving a note about.
    /// </summary>
    static int Exactly(List<Mark> m, string why)
    {
        int n = 0;
        for (int i = 0; i < m.Count; i++) if (m[i].Why == why) n++;
        return n;
    }

    public static void Main()
    {
        Console.WriteLine("=== HopelessWolves: the overlay ===\n");
        var marks = new List<Mark>();

        Console.WriteLine("--- a ring lies flat, and is a ring ---");
        {
            var p = Range();
            p.Territories.Add(new Territory { PackId = 1, X = 0, Y = 0, Z = 0, Radius = 100.0 });
            Overlay.Build(p, null, Up, marks);
            int ring = Count(marks, "territory");
            Console.WriteLine("        one territory -> " + ring + " segments");
            // break: emit one segment per ring
            Check(ring == Overlay.RingSegments, "it is drawn as a closed ring of segments");

            // Every point must sit in the plane through the centre at right
            // angles to up, and at the right radius.
            double worstPlane = 0, worstRadius = 0;
            for (int i = 0; i < marks.Count; i++)
            {
                var m = marks[i];
                if (m.Dot) continue;
                worstPlane = Math.Max(worstPlane, Math.Abs(m.AX * Up[0] + m.AY * Up[1] + m.AZ * Up[2]));
                double r = Math.Sqrt(m.AX * m.AX + m.AY * m.AY + m.AZ * m.AZ);
                worstRadius = Math.Max(worstRadius, Math.Abs(r - 100.0));
            }
            // break: build the basis from a fixed axis, so it tilts with up
            Check(worstPlane < 1e-9, "every point is flat against up: worst " + worstPlane.ToString("E1"));
            Check(worstRadius < 1e-9, "and at the radius asked for: worst " + worstRadius.ToString("E1"));

            // The ring must CLOSE - the last segment ends where the first began.
            Mark first = default(Mark), last = default(Mark);
            bool got = false;
            for (int i = 0; i < marks.Count; i++)
                if (!marks[i].Dot) { if (!got) { first = marks[i]; got = true; } last = marks[i]; }
            double gap = Math.Sqrt(Math.Pow(last.BX - first.AX, 2)
                                 + Math.Pow(last.BY - first.AY, 2)
                                 + Math.Pow(last.BZ - first.AZ, 2));
            // break: loop i < RingSegments instead of <=
            Check(gap < 1e-9, "and the ring closes rather than leaving a gap: " + gap.ToString("E1"));
        }

        Console.WriteLine("--- a ring stays a ring whatever up is ---");
        {
            // break: use a seed axis without checking it is clear of up
            foreach (var up in new[] { new[] { 0.0, 1.0, 0.0 }, new[] { 1.0, 0.0, 0.0 },
                                       new[] { 0.0, 0.0, 1.0 }, new[] { 0.577, 0.577, 0.577 } })
            {
                var p = Range();
                p.Territories.Add(new Territory { PackId = 1, Radius = 50.0 });
                Overlay.Build(p, null, up, marks);
                double lo = double.MaxValue, hi = 0;
                for (int i = 0; i < marks.Count; i++)
                {
                    if (marks[i].Dot) continue;
                    double r = Math.Sqrt(marks[i].AX * marks[i].AX + marks[i].AY * marks[i].AY
                                       + marks[i].AZ * marks[i].AZ);
                    lo = Math.Min(lo, r); hi = Math.Max(hi, r);
                }
                if (hi - lo > 1e-9)
                { Check(false, "a ring with up " + up[0] + "," + up[1] + "," + up[2] + " collapsed"); break; }
                if (up[0] > 0.5 && up[1] > 0.5) Check(true, "including an up that is not a world axis");
            }
        }

        Console.WriteLine("--- the animals with NO BODY are the point ---");
        {
            var p = Range();
            var pack = new Pack { Id = 0 };
            for (int i = 0; i < 6; i++)
            {
                var a = Wolf(p, i * 10.0, 0.5);
                if (i < 2) a.BotId = 900 + i;        // two of six are real
                pack.Members.Add(a);
            }
            p.Packs.Add(pack);
            Overlay.Build(p, null, Up, marks);

            int noBody = Count(marks, "NO BODY");
            Console.WriteLine("        six wolves, two with bodies -> " + noBody + " marked NO BODY");
            // break: skip animals whose BotId is zero
            Check(noBody == 4, "every animal the engine has never heard of is drawn");

            // The ones without bodies must be the LOUDER marks, or the eye
            // goes to the wrong half of the population.
            double solid = 0, hollow = 0;
            for (int i = 0; i < marks.Count; i++)
            {
                if (!marks[i].Dot) continue;
                if (marks[i].Why.Contains("NO BODY")) solid = Math.Max(solid, marks[i].A);
                else hollow = Math.Max(hollow, marks[i].A);
            }
            // break: give both the same alpha
            Check(solid > hollow * 1.5,
                  "and drawn more strongly than the ones that are already there: "
                  + solid.ToString("F2") + " against " + hollow.ToString("F2"));
        }

        Console.WriteLine("--- hidden young are told apart from the rest ---");
        {
            var p = Range();
            var pack = new Pack { Id = 0 };
            pack.Members.Add(Wolf(p, 0, 0.02));     // a pup
            pack.Members.Add(Wolf(p, 5, 0.50));     // an adult
            p.Packs.Add(pack);
            Overlay.Build(p, null, Up, marks);
            Check(Count(marks, "hidden") == 1, "a pup at the den is labelled hidden");
            Check(Count(marks, "wolf") == 2, "and both are drawn");

            // THE LABEL IS FOR THE LOG. What a human sees is the colour, and
            // a check that only read Why passed happily with the pup drawn
            // identically to its parents.
            Mark pup = default(Mark), adult = default(Mark);
            for (int i = 0; i < marks.Count; i++)
            {
                if (!marks[i].Dot) continue;
                if (marks[i].Why.Contains("hidden")) pup = marks[i]; else adult = marks[i];
            }
            // break: drop the hidden colour shift in Build
            Check(Math.Abs(pup.B - adult.B) > 0.1f || Math.Abs(pup.R - adult.R) > 0.1f,
                  "and it is drawn a different colour, not just labelled one: "
                  + pup.R.ToString("F2") + "," + pup.G.ToString("F2") + "," + pup.B.ToString("F2")
                  + " against " + adult.R.ToString("F2") + "," + adult.G.ToString("F2") + "," + adult.B.ToString("F2"));
            Check(pup.Size < adult.Size, "and smaller, because it is smaller");
        }

        Console.WriteLine("--- the presence bands, which are the easiest thing to get wrong ---");
        {
            var p = Range();
            var players = new List<double[]> { new[] { 0.0, 0.0, 0.0 } };
            Overlay.Build(p, players, Up, marks);
            // break: draw one band
            Check(Exactly(marks, "spawn band") == Overlay.RingSegments, "the 150 m spawn band is drawn");
            Check(Exactly(marks, "despawn band") == Overlay.RingSegments, "and the 1000 m despawn band");

            double spawnR = 0, despawnR = 0;
            for (int i = 0; i < marks.Count; i++)
            {
                double r = Math.Sqrt(marks[i].AX * marks[i].AX + marks[i].AZ * marks[i].AZ
                                   + marks[i].AY * marks[i].AY);
                if (marks[i].Why == "spawn band") spawnR = r;
                if (marks[i].Why == "despawn band") despawnR = r;
            }
            // break: swap the two radii
            Check(Math.Abs(spawnR - Presence.SpawnMetres) < 1e-6,
                  "at Keen's own 150 m");
            Check(Math.Abs(despawnR - Presence.DespawnMetres) < 1e-6, "and 1000 m");
        }

        Console.WriteLine("--- water, and whether it can be relied on ---");
        {
            var p = Range();
            p.Water.RefreshedAt = 0.0;
            p.Water.Add(0, 0, 0, 20.0, true, 0.0);
            p.Water.Add(500, 0, 0, 5.0, false, 0.0);
            Overlay.Build(p, null, Up, marks);
            // break: draw permanent water only
            Check(Count(marks, "water") == Overlay.RingSegments * 2, "both drinking places are drawn");
            Check(Count(marks, "seasonal") == Overlay.RingSegments,
                  "and the one that can dry up is labelled as such");

            // Again: the label is not the drawing.
            float permAlpha = 0, seasonalAlpha = 0;
            for (int i = 0; i < marks.Count; i++)
            {
                if (marks[i].Why == "water") permAlpha = marks[i].A;
                if (marks[i].Why == "water (seasonal)") seasonalAlpha = marks[i].A;
            }
            // break: give both kinds of water the same alpha
            Check(seasonalAlpha < permAlpha * 0.75f,
                  "and drawn fainter, so a range cannot be read as well-watered on puddles: "
                  + seasonalAlpha.ToString("F2") + " against " + permAlpha.ToString("F2"));
        }

        Console.WriteLine("--- it cannot tank the frame ---");
        {
            var p = Range();
            var pack = new Pack { Id = 0 };
            for (int i = 0; i < 20000; i++) pack.Members.Add(Wolf(p, i, 0.5));
            p.Packs.Add(pack);
            for (int i = 0; i < 200; i++)
                p.Territories.Add(new Territory { PackId = i, Radius = 100.0 });
            Overlay.Build(p, null, Up, marks);
            Console.WriteLine("        twenty thousand animals and two hundred territories -> "
                              + marks.Count + " marks");
            // break: remove the MaxMarks guard
            Check(marks.Count <= Overlay.MaxMarks,
                  "the overlay is capped at " + Overlay.MaxMarks + ", whatever the planet holds");
        }

        Console.WriteLine("--- and it says nothing when there is nothing ---");
        {
            Overlay.Build(null, null, Up, marks);
            Check(marks.Count == 0, "no planet, no marks");
            Overlay.Build(Range(), null, null, marks);
            // break: let a null up through to Normalise
            Check(marks.Count == 0, "and a missing up does not throw");
        }

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL CHECKS PASSED" : fails + " CHECK(S) FAILED");
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
