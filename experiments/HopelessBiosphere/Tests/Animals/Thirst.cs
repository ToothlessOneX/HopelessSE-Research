using System;
using HopelessBiosphere.Animals;

// Water, and the reason it is not an appetite.
//
// Measured, and quoted in src/Water.cs with the reasoning:
//   Hopeless Hydro 0.12.2's own source - WaterAt is internal, point-wise,
//   and misses unread ground or columns under SurfaceMesh.DrawMin = 0.02 m.
//   Deer management - one permanent source per square mile, spaced so no
//   deer is more than about half a mile (800 m) from water; dry ridges
//   without it are avoided; most of a deer's water comes from forage that
//   is 50-90% water.
//   A wolf-sized canid needs 50-80 mL/kg/day, most of it inside its prey.
//
// The suite exists so that a later session cannot quietly add the thirst
// meter this file explains cannot work, and cannot quietly make a planet
// nobody has surveyed into a desert.
public static class Thirst
{
    static int fails = 0;
    static void Check(bool ok, string label)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + label);
        if (!ok) fails++;
    }

    static PlanetPopulation Range()
    {
        return new PlanetPopulation { PlanetId = 1, PlanetName = "range", PlanetRadius = 60000.0 };
    }

    public static void Main()
    {
        Console.WriteLine("=== HopelessWolves: water as ground, not as an appetite ===\n");

        // ------------------------------------------------- the clock first
        Console.WriteLine("--- why there is no thirst meter ---");
        {
            double year = Species.Wolf.YearSeconds;
            double daysPerSecond = 365.0 / year;
            double dayInSeconds = year / 365.0;
            Console.WriteLine("        one game second is " + daysPerSecond.ToString("F2")
                              + " days; a real day is " + dayInSeconds.ToString("F3") + " game seconds");
            Console.WriteLine("        the simulation steps " + Offline.MinStepSeconds + " to "
                              + Offline.MaxStepSeconds + " game seconds at a time");
            // break: shorten YearSeconds so a day stops being sub-step
            Check(dayInSeconds < Offline.MinStepSeconds,
                  "a day is finer than the smallest step, so a daily need cannot be resolved at all");
            Check(Species.Wolf.FeedingCycleSeconds > dayInSeconds * 10.0,
                  "even eating is modelled on a cycle of tens of days, which is why food is counted in feeds");
        }

        // ------------------------------------------------- the map itself
        Console.WriteLine("--- a map of drinking places, not a query per animal ---");
        {
            var map = new WaterMap();
            map.RefreshedAt = 0.0;
            map.Add(0, 0, 0, 40.0, true, 0.0);
            map.Add(3000, 0, 0, 10.0, false, 0.0);

            Console.WriteLine("        " + map.Describe());
            // break: ignore RadiusMetres in DistanceTo
            Check(map.NearestMetres(40, 0, 0, true) < 1e-9,
                  "standing at the water's edge is standing at the water");
            Check(Math.Abs(map.NearestMetres(140, 0, 0, true) - 100.0) < 1e-9,
                  "and a hundred metres out is a hundred metres from it");

            // break: drop the permanentOnly filter
            Check(map.NearestMetres(3000, 0, 0, false) < 1e-9,
                  "a rain pool is water when anything is");
            Check(map.NearestMetres(3000, 0, 0, true) > 2900.0,
                  "but a range cannot be planned on one, so permanent-only ignores it");

            var empty = new WaterMap();
            empty.RefreshedAt = 0.0;
            Check(double.IsPositiveInfinity(empty.NearestMetres(0, 0, 0, true)),
                  "ground with no water on it has no nearest water, rather than a zero");
        }

        // --------------------------------------------- unknown is not dry
        Console.WriteLine("--- a planet nobody has looked at is not a desert ---");
        {
            var p = Range();
            // break: default WaterShare to the served share of an empty map
            Check(Math.Abs(p.WaterShare - 1.0) < 1e-9,
                  "an unsurveyed planet carries its full complement while the water loads");
            Check(p.PreyPerKm2 > 12.0,
                  "so its deer are still there: " + p.PreyPerKm2.ToString("F2") + " per km2");

            p.ForageWaterShare = 0.0;      // an arid world: nothing comes from the forage
            p.Water.RefreshedAt = 0.0;     // surveyed, and genuinely dry
            Console.WriteLine("        surveyed and dry: share " + p.WaterShare.ToString("F3"));
            // break: make WaterShare ignore whether the map was refreshed
            Check(p.WaterShare < 1e-9,
                  "but ground that HAS been looked at and has no water carries nothing");
            Check(p.PreyPerKm2 < 1e-9, "and no deer");
            Check(p.CarryingCapacity * 1000.0 / p.SimulatedKm2 < 4.0,
                  "which leaves only Fuller's intercept for wolves, not a population");
        }

        // ---------------------------------------------- dry ground is poor
        Console.WriteLine("--- how much water matters is a property of the PLANET ---");
        {
            // The same two ranges on a temperate world and on an arid one.
            // Nothing differs but how much water the forage carries.
            for (int arid = 0; arid < 2; arid++)
            {
                double forage = arid == 1 ? 0.10 : 0.70;
                string what = arid == 1 ? "arid     " : "temperate";

                var wet = Range(); wet.ForageWaterShare = forage; wet.Water.RefreshedAt = 0.0;
                for (int i = 0; i < 12; i++) wet.Water.Add(i * 2000.0, 0, 0, 30.0, true, 0.0);

                var dry = Range(); dry.ForageWaterShare = forage; dry.Water.RefreshedAt = 0.0;
                dry.Water.Add(0, 0, 0, 30.0, true, 0.0);

                double wetW = Ecology.WolvesPer1000Km2(wet.UngulateBiomassIndexAt(wet.PreyCapacity));
                double dryW = Ecology.WolvesPer1000Km2(dry.UngulateBiomassIndexAt(dry.PreyCapacity));
                Console.WriteLine("        " + what + "  river " + wet.PreyCapacity.ToString("F0")
                                  + " deer / " + wetW.ToString("F1") + " wolves per 1000km2"
                                  + "   one spring " + dry.PreyCapacity.ToString("F0")
                                  + " deer / " + dryW.ToString("F1"));

                if (arid == 1)
                {
                    // break: stop scaling PreyPerKm2 by WaterShare
                    Check(wet.PreyCapacity > dry.PreyCapacity * 1.3,
                          "on a dry world a river is worth far more than one spring");
                    Check(wetW > dryW + 1.0,
                          "and the wolves follow it, with nothing said about wolves anywhere");
                }
                else
                {
                    // break: remove ForageWaterShare from PreyPerKm2
                    Check(dry.PreyCapacity > wet.PreyCapacity * 0.9,
                          "on a wet world one spring is nearly as good as a river, because the forage carries the water");
                    Check(dry.PreyCapacity > 3000.0,
                          "and a temperate range with one spring is still a range, not a desert: "
                          + dry.PreyCapacity.ToString("F0") + " deer");
                }
            }

            // The share is capped, because overlapping discs are counted twice.
            var many = Range(); many.Water.RefreshedAt = 0.0;
            for (int i = 0; i < 400; i++) many.Water.Add(i * 10.0, 0, 0, 30.0, true, 0.0);
            // break: remove the cap in ServedShare
            Check(many.WaterShare <= 1.0 + 1e-12,
                  "and no amount of water makes a range better than entirely served");
            Check(many.PreyPerKm2 <= many.PreyPerKm2Dry + 1e-12,
                  "nor richer than the dry-weather figure it started from");
        }

        // -------------------------------------------- reach is per species
        Console.WriteLine("--- the deer figure is the one that does the work ---");
        {
            // break: give the deer the wolf's reach
            Check(Species.Deer.WaterReachMetres < Species.Wolf.WaterReachMetres,
                  "a deer lives nearer water than a wolf does");
            Check(Math.Abs(Species.Deer.WaterReachMetres - 800.0) < 1e-9,
                  "and its figure is the measured half-mile, not a round number");

            var p = Range(); p.Water.RefreshedAt = 0.0;
            p.Water.Add(0, 0, 0, 0.0, true, 0.0);
            double deerServed = p.Water.ServedShare(p.SimulatedKm2, Species.Deer.WaterReachMetres, true);
            double wolfServed = p.Water.ServedShare(p.SimulatedKm2, Species.Wolf.WaterReachMetres, true);
            Console.WriteLine("        one waterhole on 500 km2 serves " + (deerServed * 100).ToString("F1")
                              + "% of it for deer, " + (wolfServed * 100).ToString("F1") + "% for wolves");
            Check(wolfServed > deerServed,
                  "the same water serves a wider range for the animal that travels further");
        }

        // ----------------------------------------------- it has to persist
        Console.WriteLine("--- the map survives the player leaving ---");
        {
            var map = new WaterMap();
            map.RefreshedAt = 1234.5;
            map.Add(100.25, -200.5, 300.75, 42.0, true, 10.0);
            map.Add(-1.5, 2.5, -3.5, 7.5, false, 20.0);

            var back = WaterMap.Parse(map.Serialise());
            // break: drop RefreshedAt from Serialise
            Check(Math.Abs(back.RefreshedAt - 1234.5) < 1e-9,
                  "a saved map remembers when it was last looked at");
            Check(back.Count == map.Count, "and how many drinking places there were");
            Check(Math.Abs(back.Holes[0].X - 100.25) < 1e-9
                  && Math.Abs(back.Holes[0].RadiusMetres - 42.0) < 1e-9,
                  "to the bit, because a river moved by a rounding error is a river in the wrong place");
            // break: write Permanent as the wrong field
            Check(back.Holes[0].Permanent && !back.Holes[1].Permanent,
                  "and which of them can be relied on");
            Check(back.Serialise().StartsWith("HopelessWolves water"),
                  "the file says what it is, in plain text a human can read");

            Check(WaterMap.Parse(null).Count == 0 && WaterMap.Parse("rubbish").Count == 0,
                  "and nonsense parses to no water rather than throwing");
        }

        // ------------------------------------------- the Hydro contract
        Console.WriteLine("--- what Hydro has to hand over, and nothing more ---");
        {
            var p = Range();
            var world = new Pretend();
            bool ok = world.Survey(0, 0, 0, 20000.0, 100.0, p.Water);
            Check(ok && p.Water.Count == 2, "a survey fills the map in one call for the whole range");
            Check(Math.Abs(p.Water.RefreshedAt - 100.0) < 1e-9, "and stamps when it was done");

            // The region is not built: the old map must SURVIVE, not clear.
            var blind = new Pretend { CanSee = false };
            bool ok2 = blind.Survey(0, 0, 0, 20000.0, 200.0, p.Water);
            // break: clear the map before checking whether the water is visible
            Check(!ok2, "a survey with no region built says so");
            Check(p.Water.Count == 2,
                  "and leaves the map alone - a planet does not lose its rivers because nobody was looking");
            Check(Math.Abs(p.Water.RefreshedAt - 100.0) < 1e-9,
                  "nor pretend it was looked at");
        }

        Console.WriteLine();
        Console.WriteLine(fails == 0 ? "ALL CHECKS PASSED" : fails + " CHECK(S) FAILED");
        Environment.Exit(fails == 0 ? 0 : 1);
    }

    /// <summary>A stand-in for Hydro: the test's whole dependency on it.</summary>
    sealed class Pretend : IWaterWorld
    {
        public bool CanSee = true;

        public bool Survey(double x, double y, double z, double radiusMetres,
                           double now, WaterMap into)
        {
            if (!CanSee) return false;
            into.Clear();
            into.Add(0, 0, 0, 60.0, true, now);
            into.Add(4000, 0, 0, 15.0, false, now);
            into.RefreshedAt = now;
            return true;
        }
    }
}
