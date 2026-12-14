using System;
using System.Collections.Generic;

namespace HopelessBiosphere.Animals
{
    /// <summary>
    /// Running the population while nobody is watching.
    ///
    /// THE PROBLEM. Space Engineers only simulates what is loaded. Bots far
    /// from a player are culled, and a world that is closed simulates
    /// nothing at all. But a population that only exists where the player is
    /// standing is not a population - it is a spawn radius, and the player
    /// will feel the difference immediately: wolves that have clearly been
    /// waiting for them.
    ///
    /// So the animals live as RECORDS and are embodied as bots only near a
    /// player. The records have to advance on their own, including across a
    /// gap of hours or days, and that is what this class does.
    ///
    /// THE TRAP, WHICH IS WHY THIS IS NOT A LOOP OVER SECONDS. Catching up
    /// eight hours one second at a time is 28,800 steps per animal, on the
    /// game thread, while the player waits at a loading screen. Stepping
    /// coarsely instead is correct ONLY if the rates are converted properly:
    /// a death chance of p per second is NOT p*dt over dt seconds, it is
    /// 1-(1-p)^dt. Multiplying instead is the classic version of this bug
    /// and it has one unmistakable symptom - the longer the player stays
    /// away, the more of the population is dead when they come back, until a
    /// long enough absence kills everything. Probabilities above 1 simply
    /// become certainties and nobody notices until the planet is empty.
    ///
    /// Everything below therefore converts rates per step, and the coarse
    /// path is checked against a fine one in the tests.
    /// </summary>
    public static class Offline
    {
        /// <summary>
        /// The most steps a catch-up will ever take, however long the gap.
        /// Bounds the work so returning after a fortnight costs the same as
        /// returning after an hour.
        /// </summary>
        public const int MaxSteps = 400;

        /// <summary>
        /// Shortest step worth taking. Below this, catching up finely is
        /// cheap enough that there is no reason to approximate.
        /// </summary>
        public const double MinStepSeconds = 5.0;

        /// <summary>
        /// LONGEST step the model stays honest at.
        ///
        /// A step has to be shorter than the fastest process it is meant to
        /// resolve. The fastest here is gestation, at 62 seconds for a wolf,
        /// so a step of several hundred seconds does not approximate the
        /// population - it steps straight over birth, growing up and
        /// breeding, and the population cannot sustain itself however well
        /// the rates are converted.
        ///
        /// That is what a two-day absence did: 172,800 seconds over 400
        /// steps is 432 seconds a step, nearly seven gestations each, and
        /// the planet came back empty every time.
        /// </summary>
        public const double MaxStepSeconds = 40.0;

        /// <summary>
        /// The longest span actually simulated, however long the player was
        /// away.
        ///
        /// Forty wolf-years. Past that the population is at whatever its
        /// carrying capacity and pressures dictate regardless of the path it
        /// took, so simulating five hundred years step by step would buy
        /// false precision at real cost. The remainder is reported rather
        /// than silently dropped - CatchUp says how much it skipped, and the
        /// ledger records the gap, so nobody later mistakes a clamped
        /// catch-up for a simulated one.
        /// </summary>
        public const double MaxCatchUpSeconds = 40.0 * 360.0;

        /// <summary>
        /// Convert a per-second probability to the probability over dt.
        ///
        /// Correct for a ONE-SHOT event - something that either happens in
        /// the interval or does not, like dying.
        /// </summary>
        public static double OverInterval(double perSecond, double dt)
        {
            if (perSecond <= 0.0) return 0.0;
            if (perSecond >= 1.0) return 1.0;
            if (dt <= 0.0) return 0.0;
            return 1.0 - Math.Pow(1.0 - perSecond, dt);
        }

        /// <summary>
        /// How many times a REPEATABLE event happened in dt seconds.
        ///
        /// THE SECOND HALF OF COARSE STEPPING, and I got it wrong first.
        /// OverInterval answers "did it happen at all", which is right for
        /// death and wrong for anything that can happen twice. Rolling a
        /// single Bernoulli per step caps the event at once per step, so a
        /// 72-second step could only ever yield ONE kill however hungry the
        /// pack was. The rate quietly fell by a quarter, the pack ran a
        /// permanent food deficit, every wolf sat at the hunger cap, none
        /// of them was ever fed enough to breed, and the planet emptied in
        /// twelve steps with "0 born" in the ledger.
        ///
        /// Nothing about that failure pointed at the arithmetic. It looked
        /// like a starvation balance problem, and tuning the food rate
        /// would have buried it rather than fixed it.
        ///
        /// So: take the expected count, keep the whole part, and roll once
        /// for the fraction. Over many steps that reproduces the fine-step
        /// rate regardless of how coarse the step is, which is the property
        /// that makes a long absence equivalent to a short one.
        /// </summary>
        /// <summary>
        /// The longest slice the hunt is integrated over, whatever the
        /// step. Short enough that a pack's hunger and strength barely move
        /// inside one, cheap enough that a forty-second step costs four
        /// evaluations per pack rather than one.
        /// </summary>
        public const double HuntSliceSeconds = 10.0;

        public static int Occurrences(double perSecond, double dt, Rng rng)
        {
            if (perSecond <= 0.0 || dt <= 0.0 || rng == null) return 0;

            double expected = perSecond * dt;

            // Guard against an absurd rate producing an unbounded loop.
            if (expected > 1000.0) expected = 1000.0;

            int whole = (int)Math.Floor(expected);
            double remainder = expected - whole;
            if (rng.NextDouble() < remainder) whole++;
            return whole;
        }

        /// <summary>
        /// Advance a planet by elapsed seconds, with no player present.
        ///
        /// Returns the number of steps actually taken, so a probe can show
        /// that a long absence was handled in bounded work rather than
        /// silently skipped.
        /// </summary>
        public static int CatchUp(PlanetPopulation planet, Ledger ledger,
                                  Rng rng, double elapsedSeconds, double nowSeconds)
        {
            double skipped;
            return CatchUp(planet, ledger, rng, elapsedSeconds, nowSeconds, out skipped);
        }

        /// <summary>
        /// As above, and reports how much of the elapsed time was NOT
        /// simulated because it exceeded MaxCatchUpSeconds.
        /// </summary>
        public static int CatchUp(PlanetPopulation planet, Ledger ledger,
                                  Rng rng, double elapsedSeconds, double nowSeconds,
                                  out double skippedSeconds)
        {
            skippedSeconds = 0.0;
            if (planet == null || rng == null || elapsedSeconds <= 0.0) return 0;

            double span = elapsedSeconds;
            if (span > MaxCatchUpSeconds)
            {
                skippedSeconds = span - MaxCatchUpSeconds;
                span = MaxCatchUpSeconds;
            }

            // Enough steps to keep each one under MaxStepSeconds, and never
            // more than MaxSteps. With the constants above these two agree:
            // forty wolf-years in 360 steps is 40 seconds a step.
            int steps = (int)Math.Ceiling(span / MaxStepSeconds);
            if (steps > MaxSteps) steps = MaxSteps;
            if (steps < 1) steps = 1;

            double dt = span / steps;
            double clock = nowSeconds - span;

            for (int s = 0; s < steps; s++)
            {
                clock += dt;
                Step(planet, ledger, rng, dt, clock);
            }
            return steps;
        }

        /// <summary>One coarse step. Everything here is rate-correct for dt.</summary>
        public static void Step(PlanetPopulation planet, Ledger ledger,
                                Rng rng, double dt, double clock)
        {
            if (planet == null) return;

            // ---- the herd, growing back
            //
            // Before the wolves eat, not after: a step that killed and then
            // grew would hand the herd its losses back inside the same
            // instant, and the pressure the player is supposed to be able to
            // apply would never show.
            GrowPrey(planet, dt);
            Restock(planet, rng, clock);

            // ---- the animals themselves
            for (int p = planet.Packs.Count - 1; p >= 0; p--)
            {
                var pack = planet.Packs[p];
                for (int i = pack.Members.Count - 1; i >= 0; i--)
                {
                    var a = pack.Members[i];
                    if (a == null) continue;

                    if (!Lifecycle.Tick(a, dt))
                    {
                        Record(ledger, clock, a, pack.Id);
                        ReturnNaturalPreyDeath(planet, a);
                        pack.Forget(a, false);
                        continue;
                    }

                    // Grazers feed themselves, one mouthful at a time.
                    if (a.Gene.Species.Diet == Diet.Herbivore)
                    {
                        double graze = MealChancePerSecond(pack, planet, a);
                        int mouthfuls = Occurrences(graze, dt, rng);
                        for (int k = 0; k < mouthfuls && a.Hunger > 0.0; k++)
                            Lifecycle.Eat(a, 1.0, false, true);
                    }
                }

                // Hunting is a PACK event, and getting that wrong is what
                // emptied the planet first time round. The original version
                // rolled per animal and a success produced one meal unit -
                // enough to fill exactly one stomach. A pack of six
                // therefore needed six separate successes per feeding cycle
                // and got about one, so eight of eighteen wolves starved,
                // the survivors were permanently too hungry to breed, and
                // the ledger read "0 born" while every death was legitimate.
                //
                // A carcass does not feed one wolf. One kill is shared, and
                // it lasts the pack about two feeding cycles - which is the
                // real shape of it: wolves kill rarely and eat a lot.
                if (pack.Count > 0 && pack.Members[0].Gene.Species.Diet == Diet.Carnivore)
                {
                    var hunterSp = pack.Members[0].Gene.Species;

                    // HUNT IN SLICES, however long the step is.
                    //
                    // The rate depends on how hungry and how strong the pack
                    // is, both of which a kill changes immediately. Sampling
                    // that once and applying it across forty seconds is not
                    // the same system as sampling it eight times across five,
                    // and the difference was 18% of the herd's whole annual
                    // offtake - the simulation quietly pressing the deer
                    // harder, or softer, depending on whether a player was
                    // there to watch.
                    //
                    // Correcting the hunger term alone fixed the sign and
                    // left the size; correcting the strength term as well
                    // overshot it the other way. Both were patches on the
                    // same mistake. A pack is a handful of objects and there
                    // are a handful of packs, so slicing the cheap part of
                    // the step is affordable and removes the whole class of
                    // error instead of two instances of it.
                    double left = dt;
                    while (left > 1e-9)
                    {
                    double slice = left > HuntSliceSeconds ? HuntSliceSeconds : left;
                    left -= slice;
                    double hunt = HuntChancePerSecond(pack, planet, slice);
                    int kills = Occurrences(hunt, slice, rng);
                    for (int k = 0; k < kills; k++)
                    {
                        // A kill is a DEER, and it comes off the planet. The
                        // pack cannot eat an animal that is not there, so a
                        // herd that has been pressed down starves the wolves
                        // that pressed it - which is the loop the whole
                        // simulation exists to close.
                        if (!TakePrey(planet, ledger, clock)) break;
                        pack.ShareOut(Ecology.CarcassUnits(hunterSp, Species.Deer,
                                                          planet.PreyPerKm2), true);
                    }
                    }
                }

                // EAT FIRST, THEN LET IT SPOIL. The other order made the
                // whole simulation depend on step size: a pack stepped
                // finely took many small meals, each capped by how much a
                // wolf can hold, and the remainder sat in the larder being
                // spoiled once per step - so fine stepping threw away far
                // more food than coarse stepping and starved wolves that
                // the coarse path kept alive. Wolves eat what they have in
                // hand before it goes off, and then what is left goes off
                // at a rate, which is both true and step-size neutral.
                if (pack.Larder > 0.0) pack.ShareOut(0.0, false);
                pack.SpoilLarder(dt);

                if (pack.Count == 0)
                {
                    if (ledger != null)
                        ledger.Write(clock, Event.PackLost, Species.Wolf, 0, 0, pack.Id, 0.0);

                    // THE GROUND GOES BACK. A dead pack held its territory
                    // for ever, so the claimed area only ever grew and
                    // HasRoomForAnotherPack eventually refused every new
                    // pack on a range that was actually empty. Harmless
                    // while the test compared against a whole planet's
                    // 15,800 km2; fatal the moment the simulation was
                    // honest about running on 500.
                    for (int t = planet.Territories.Count - 1; t >= 0; t--)
                        if (planet.Territories[t].PackId == pack.Id)
                            planet.Territories.RemoveAt(t);

                    planet.Packs.RemoveAt(p);
                }
            }

            // ---- dispersers, who have no group to feed them
            for (int i = planet.Dispersers.Count - 1; i >= 0; i--)
            {
                var a = planet.Dispersers[i];
                if (a == null) { planet.Dispersers.RemoveAt(i); continue; }

                if (!Lifecycle.Tick(a, dt))
                {
                    Record(ledger, clock, a, -1);
                    ReturnNaturalPreyDeath(planet, a);
                    planet.Dispersers.RemoveAt(i);
                    continue;
                }

                // A lone animal eats badly. Measured justification: Fuller
                // 1989 found lone wolves were about 16% of the population,
                // so they survive - but not well. Half a solitary animal's
                // break-even, which is enough to live on and not enough to
                // raise young.
                double lone = 0.5 / a.Gene.Species.FeedingCycleSeconds;
                int meals = Occurrences(lone, dt, rng);
                for (int k = 0; k < meals && a.Hunger > 0.0; k++)
                    Lifecycle.Eat(a, 1.0, true, false);
            }

            // ---- births. WITHOUT THIS THE PLANET EMPTIES, and the first
            //      version of this file proved it: eighteen wolves went to
            //      zero in half an hour with "0 born" in the ledger, and
            //      every death was legitimate. A population that only ages
            //      is not a population.
            Breed(planet, ledger, rng, dt, clock);

            // ---- rivals. 10% of all wolf deaths are caused by other
            //      wolves (Fuller 1989), and the place that happens is
            //      where two territories overlap.
            RivalPressure(planet, ledger, rng, dt, clock);

            // ---- yearlings leaving to found packs of their own.
            Disperse(planet, ledger, rng, dt, clock);

            // ---- and actually founding them. WITHOUT THIS, DISPERSAL IS A
            //      PURE SINK. The diagnostic was unambiguous: wolves left
            //      the pack at the measured yearling rate of 0.49 a year,
            //      the pack emptied, and eight lone animals wandered until
            //      they starved - because a lone animal eats at half
            //      break-even by design. Dispersal without founding is just
            //      a slower way of killing the population, and the ledger
            //      showed it as "0 group(s) founded".
            FoundPacks(planet, ledger, rng, dt, clock);
        }

        /// <summary>
        /// Chance per second that this animal gets a meal.
        ///
        /// Herbivores eat the ground, so they nearly always succeed and
        /// their limit is how much ground there is. Carnivores have to catch
        /// something, so their chance comes from the group.
        /// </summary>
        /// <summary>
        /// Conception, gestation and birth.
        ///
        /// A real wolf pack has one litter a year, so the per-second chance
        /// is set to give about one conception per year for whoever is
        /// allowed to breed - and who is allowed comes from the species:
        /// the alpha pair only for wolves, every adult female for deer.
        /// That one flag is most of why prey recover faster than predators.
        ///
        /// Births are suppressed at carrying capacity. That is not a cap
        /// bolted on to stop an explosion; density dependence is how real
        /// populations level off, and it is what makes the planet settle at
        /// a number instead of growing without bound or dying out.
        /// </summary>
        public static void Breed(PlanetPopulation planet, Ledger ledger,
                                 Rng rng, double dt, double clock)
        {
            if (planet == null) return;

            // DENSITY DEPENDENCE, GRADUAL RATHER THAN A SWITCH.
            //
            // The first version blocked all births at carrying capacity and
            // allowed them freely below it. That is a hard switch, and a
            // hard switch pulses: the population shoots past the cap, every
            // birth stops, the whole boom cohort then ages and dies
            // TOGETHER, and too few are left to recover. The diagnostic
            // showed it plainly - thirty-one of forty-eight deaths were old
            // age, in waves, and the planet went extinct at sixteen years.
            //
            // Real crowding does not work like that. Fertility falls off
            // progressively as range fills, which is the logistic form, and
            // it keeps births continuous instead of pulsed. One line, and
            // the cohort problem goes with it.
            // Two populations, two ceilings. Counting every animal against
            // the WOLF capacity made a planet's deer crowd out its wolves
            // and the other way about, which is not density dependence, it
            // is a bookkeeping error with a plausible shape.
            double room = 1.0;
            if (planet.CarryingCapacity > 0)
            {
                room = 1.0 - (double)planet.Predators / planet.CarryingCapacity;
                if (room < 0.0) room = 0.0;
                if (room > 1.0) room = 1.0;
            }
            double preyRoom = 1.0;
            if (planet.PreyCapacity > 0.0)
            {
                preyRoom = 1.0 - planet.PreyTotal / planet.PreyCapacity;
                if (preyRoom < 0.0) preyRoom = 0.0;
                if (preyRoom > 1.0) preyRoom = 1.0;
            }

            for (int p = 0; p < planet.Packs.Count; p++)
            {
                var pack = planet.Packs[p];

                for (int i = pack.Members.Count - 1; i >= 0; i--)
                {
                    var a = pack.Members[i];
                    if (a == null || !a.Alive) continue;

                    var sp = a.Gene.Species;

                    // A litter that was carried to term arrives.
                    if (a.Expecting && a.GestationLeft <= 0.0)
                    {
                        a.Expecting = false;
                        Deliver(planet, pack, a, ledger, rng, clock);
                        continue;
                    }

                    // Each animal is held back by ITS OWN ceiling: a wolf
                    // by how many wolves the prey supports, a deer by how
                    // many deer the ground does.
                    double ownRoom = sp.Diet == Diet.Herbivore ? preyRoom : room;
                    if (ownRoom <= 0.0) continue;
                    if (!pack.MayBreed(a)) continue;

                    // About one conception a year for an eligible animal,
                    // scaled by its own Fertility gene.
                    double perYear = 0.9 * a.Gene.Get("Fertility") / 0.5;

                    // Crowding suppresses fertility smoothly. A floor keeps
                    // a saturated planet from freezing entirely, so a
                    // population at capacity still turns over.
                    double floor = sp.CrowdingFertilityFloor;
                    perYear *= floor + (1.0 - floor) * ownRoom;
                    if (perYear > 1.0) perYear = 1.0;
                    double perSecond = 1.0 - Math.Pow(1.0 - perYear, 1.0 / sp.YearSeconds);

                    if (rng.NextDouble() < OverInterval(perSecond, dt))
                    {
                        a.Expecting = true;
                        a.GestationLeft = sp.GestationSeconds;
                    }
                }
            }
        }

        /// <summary>
        /// A litter is born. The mother's mate is whoever else was allowed
        /// to breed, so the pups are the pair's and not a clone of one.
        /// </summary>
        private static void Deliver(PlanetPopulation planet, Pack pack, Animal mother,
                                    Ledger ledger, Rng rng, double clock)
        {
            var sp = mother.Gene.Species;

            Animal father = null;
            var alpha = pack.Alpha();
            if (alpha != null) father = alpha == mother ? pack.Consort(alpha) : alpha;
            // A group that somehow holds two species does not interbreed.
            if (father != null && !ReferenceEquals(father.Gene.Species, sp)) father = null;

            double size = sp.LitterMean + rng.NextGaussian() * sp.LitterSpread;
            int born = (int)Math.Round(size);
            if (born < 1) born = 1;

            for (int k = 0; k < born; k++)
            {
                // Most of a litter dies young. Rolled here rather than
                // birthing only the survivors, so the ledger records the
                // litter that actually existed.
                //
                // On a full range the young are where crowding lands: a doe
                // conceives anyway and loses the fawn to condition and
                // winter. The surviving share is squeezed toward a third of
                // normal as the range fills, which is the same density
                // dependence the fertility floor declines to apply.
                double loss = sp.JuvenileMortality;
                if (sp.Diet == Diet.Herbivore && planet != null && planet.PreyCapacity > 0.0)
                {
                    double fill = planet.PreyTotal / planet.PreyCapacity;
                    if (fill > 1.0) fill = 1.0;
                    if (fill < 0.0) fill = 0.0;
                    loss = loss + (1.0 - loss) * 0.67 * fill;
                }
                if (rng.NextDouble() < loss) continue;

                var g = father != null
                      ? Breeding.Breed(mother.Gene, father.Gene, rng)
                      : mother.Gene.Clone();
                g.Generation = mother.Gene.Generation + 1;
                Breeding.Mutate(g, rng, 0.25);

                bool changed = Speciation.Advance(g);

                var pup = new Animal(g, planet.NextAnimalId++);
                pup.PackId = pack.Id;
                pack.Members.Add(pup);
                mother.Offspring++;

                // A simulated herbivore is DRAWN FROM the herd, not added to
                // it. Without this the window onto the herd and the herd
                // itself both grow, and the same deer is counted twice -
                // once as a number and once as an animal.
                if (sp.Diet == Diet.Herbivore && planet.PreyStock >= 1.0)
                    planet.PreyStock -= 1.0;

                if (ledger != null)
                {
                    ledger.Write(clock, Event.Born, sp, g.Lineage, pup.Id, pack.Id, g.Generation);
                    if (changed)
                        ledger.Write(clock, Event.MorphStep, sp, g.Lineage, pup.Id, pack.Id,
                                     g.Divergence());
                }
            }
        }

        /// <summary>
        /// Yearlings leaving. Measured annual rates: 0.17 of adults, 0.49 of
        /// yearlings, 0.10 of pups (Fuller 1989). Yearlings are the ones
        /// that go, and that is how a lineage spreads across a planet - and
        /// how two populations end up far enough apart to diverge.
        /// </summary>
        public static void Disperse(PlanetPopulation planet, Ledger ledger,
                                    Rng rng, double dt, double clock)
        {
            if (planet == null) return;

            for (int p = 0; p < planet.Packs.Count; p++)
            {
                var pack = planet.Packs[p];
                if (pack.Count <= 2) continue;   // a pair does not shed members

                for (int i = pack.Members.Count - 1; i >= 0; i--)
                {
                    var a = pack.Members[i];
                    if (a == null || !a.Alive) continue;

                    double perYear;
                    switch (a.Stage)
                    {
                        case Stage.Pup:      perYear = 0.10; break;
                        case Stage.Juvenile: perYear = 0.49; break;
                        default:             perYear = 0.17; break;
                    }

                    double year = a.Gene.Species.YearSeconds;
                    double perSecond = 1.0 - Math.Pow(1.0 - perYear, 1.0 / year);

                    if (rng.NextDouble() < OverInterval(perSecond, dt))
                    {
                        pack.Members.RemoveAt(i);
                        a.PackId = -1;
                        planet.Dispersers.Add(a);
                        if (ledger != null)
                            ledger.Write(clock, Event.Dispersed, a.Gene.Species,
                                         a.Gene.Lineage, a.Id, pack.Id, a.AgeYears);
                    }
                }
            }
        }

        public static double MealChancePerSecond(Pack pack, PlanetPopulation planet, Animal a)
        {
            if (a == null) return 0.0;

            if (a.Gene.Species.Diet == Diet.Herbivore)
            {
                // Grazing is easy and gets harder as the herd grows past
                // what the ground carries.
                double crowding = planet == null || planet.PreyCapacity <= 0.0
                                ? 1.0
                                : planet.PreyTotal / planet.PreyCapacity;
                double ease = crowding <= 1.0 ? 1.0 : 1.0 / crowding;
                return (1.0 / a.Gene.Species.FeedingCycleSeconds) * ease;
            }

            return 0.0005;
        }

        /// <summary>
        /// Chance per second that a pack brings something down.
        ///
        /// MEASURED, and this replaces a number that was merely consistent.
        ///
        /// The old version reasoned from hunger alone: a pack of N needs N
        /// units a feeding cycle, a kill was written to yield 2N units, so
        /// half a kill a cycle breaks even. Internally consistent, and about
        /// 0.64 kills per wolf per year - against a measured 19 in the
        /// Bearville study area. THIRTY TIMES TOO FEW. It never showed up
        /// because prey were an abstract number that could not run out: the
        /// wolves ate correctly and the herd never noticed. The moment deer
        /// became a finite stock, the error became the whole behaviour of
        /// the loop.
        ///
        /// The rate is now the measured per-head kill rate times the number
        /// of hunters, scaled by how well this pack actually hunts, by how
        /// hungry it is, and by whether there is anything left to catch.
        /// </summary>
        public static double HuntChancePerSecond(Pack pack, PlanetPopulation planet)
        {
            return HuntChancePerSecond(pack, planet, 0.0);
        }

        /// <summary>
        /// As above, but for a step of dt seconds.
        ///
        /// WHY dt BELONGS HERE. Hunger drives desperation, desperation
        /// drives the hunt rate, and hunger has just been raised by a whole
        /// step before the rate is read. A short step reads a pack that is
        /// barely hungrier than it was; a long one reads it at the peak and
        /// then applies that peak rate across the entire interval. The pack
        /// was only that hungry at the very end of it.
        ///
        /// Measured: at five-second steps a range held about 13 wolves and
        /// at forty-second steps about 18, from nothing but this. The whole
        /// point of the coarse path is that a player's absence costs
        /// nothing, so a bias of that size is not a rounding error, it is
        /// the simulation rewarding not being watched.
        ///
        /// Using the hunger halfway through the step instead of at its end
        /// is the trapezoid rule and costs one subtraction.
        /// </summary>
        public static double HuntChancePerSecond(Pack pack, PlanetPopulation planet, double dt)
        {
            if (pack == null || pack.Count == 0) return 0.0;

            var sp = pack.Members[0].Gene.Species;
            if (sp.KillsPerHeadPerYear <= 0.0) return 0.0;

            // What a pack of this size takes when everything is normal.
            double expected = sp.KillsPerHeadPerSecond * pack.Count;

            // How well THIS pack hunts, against a pack of its size at full
            // vigour. A fragmented or injured pack falls below the measured
            // rate; that is the point of carrying individuals at all.
            double power = pack.HuntingPower();
            double reference = 12.0 * pack.Count;
            if (reference <= 0.0) return 0.0;
            double scaled = expected * (power / reference);


            // DESPERATION. A hungry predator hunts harder and takes risks
            // it would refuse when fed - which is both true of real wolves
            // and the other half of breaking the starvation spiral. Without
            // it the only effect of hunger is weakness, and a pack that dips
            // never climbs back out.
            double hunger = 0.0; int counted = 0;
            double accrued = sp.FeedingCycleSeconds > 0.0 ? dt / sp.FeedingCycleSeconds : 0.0;
            for (int i = 0; i < pack.Members.Count; i++)
            {
                var m = pack.Members[i];
                if (m == null || !m.Alive) continue;
                double h = m.Hunger - 0.5 * accrued;      // halfway through the step
                if (h < 0.0) h = 0.0;
                hunger += Math.Min(h, 1.0); counted++;
            }
            if (counted > 0) scaled *= 1.0 + 0.5 * (hunger / counted);

            // Prey has to exist. A planet with nothing on it starves its
            // predators, which is the whole reason prey are being built.
            double prey = planet == null ? 1.0 : PreyAvailability(planet);
            scaled *= prey;

            // A good year is better than an average one, but no pack takes
            // three times the measured rate however hungry it is.
            double ceiling = expected * 2.5;
            if (scaled > ceiling) scaled = ceiling;
            return scaled;
        }

        /// <summary>
        /// Two dispersers that meet, found a pack.
        ///
        /// This is how a lineage crosses a planet, and it is the reason
        /// territory matters: a new pack has to find ground nobody is
        /// holding. A planet with no room left keeps its dispersers
        /// wandering, which is exactly what real saturated range does.
        /// </summary>
        public static void FoundPacks(PlanetPopulation planet, Ledger ledger,
                                      Rng rng, double dt, double clock)
        {
            if (planet == null || planet.Dispersers.Count < 2) return;

            // Chance that any two wandering animals cross paths. Scaled by
            // how many there are: a crowded planet pairs them up quickly.
            double perYear = 0.6;
            double year = planet.Dispersers[0].Gene.Species.YearSeconds;
            double perSecond = 1.0 - Math.Pow(1.0 - perYear, 1.0 / year);

            int attempts = Occurrences(perSecond, dt, rng);

            for (int n = 0; n < attempts && planet.Dispersers.Count >= 2; n++)
            {
                // Breeding-age animals pair first; a pup cannot found a pack.
                // Same species only. Before prey existed every disperser on
                // a planet was a wolf, so this loop never had to ask - and
                // the first pairing after deer arrived put a wolf and a doe
                // in a pack together and crashed on their litter.
                int ai = -1, bi = -1;
                Species want = null;
                for (int i = 0; i < planet.Dispersers.Count; i++)
                {
                    var d = planet.Dispersers[i];
                    if (d == null || !d.Alive) continue;
                    if (d.Age < d.Lifespan * d.Gene.Species.BreedingShare) continue;
                    if (ai < 0) { ai = i; want = d.Gene.Species; continue; }
                    if (!ReferenceEquals(d.Gene.Species, want)) continue;
                    bi = i; break;
                }
                if (ai < 0 || bi < 0) return;

                var one = planet.Dispersers[ai];
                var two = planet.Dispersers[bi];

                double prey = 1.0;
                if (!planet.HasRoomForAnotherPack(2, prey))
                {
                    // No ground to be had. They stay single, which is a
                    // real outcome and not a failure.
                    return;
                }

                int id = planet.NextPackId++;
                var pack = new Pack { Id = id };
                pack.Members.Add(one); pack.Members.Add(two);
                one.PackId = id; two.PackId = id;

                // Trust starts low between strangers and has to be earned
                // by hunting together, which is what Personality is for.
                one.Mind.PackTrust *= 0.5;
                two.Mind.PackTrust *= 0.5;

                planet.Packs.Add(pack);

                double km2 = Territory.NeededKm2(2, prey);
                planet.Territories.Add(new Territory
                {
                    PackId = id,
                    X = one.Gene.Lineage * 30000.0 + id * 7000.0,
                    Y = 0.0, Z = 0.0,
                    Radius = Territory.RadiusForKm2(km2),
                    PreyDensity = prey
                });

                // Remove the higher index first so the other stays valid.
                planet.Dispersers.RemoveAt(Math.Max(ai, bi));
                planet.Dispersers.RemoveAt(Math.Min(ai, bi));

                if (ledger != null)
                    ledger.Write(clock, Event.PackFounded, one.Gene.Species,
                                 one.Gene.Lineage, one.Id, id, km2);
            }
        }

        /// <summary>
        /// How much prey there is for predators to find, 0 to 1.
        ///
        /// Counts the herbivores actually alive on the planet against what
        /// the ground could carry. Until prey exist this returns a stand-in
        /// of 1.0 so wolves are not starved by a species that has not been
        /// built yet - and the day prey land, predator numbers start
        /// following prey numbers without another line of code.
        /// </summary>
        /// <summary>
        /// Take one head of prey off the planet for a kill. False if there
        /// was nothing to take.
        ///
        /// A simulated animal is killed in preference to the stock, because
        /// a deer the player can see being taken is worth more than a
        /// decrement - but the two are the same deer either way, and only
        /// one of them is removed, which is what keeps the herd honest.
        /// </summary>
        public static bool TakePrey(PlanetPopulation planet, Ledger ledger, double clock)
        {
            if (planet == null) return true;   // no planet: nothing to deplete

            for (int i = 0; i < planet.Packs.Count; i++)
            {
                var herd = planet.Packs[i];
                for (int j = herd.Members.Count - 1; j >= 0; j--)
                {
                    var d = herd.Members[j];
                    if (d == null || !d.Alive) continue;
                    if (d.Gene.Species.Diet != Diet.Herbivore) break;   // not a herd
                    d.Alive = false;
                    d.CauseOfDeath = "eaten";
                    if (ledger != null)
                        ledger.Write(clock, Event.Eaten, d.Gene.Species,
                                     d.Gene.Lineage, d.Id, herd.Id, 0.0);
                    return true;
                }
            }

            if (planet.PreyStock >= 1.0)
            {
                planet.PreyStock -= 1.0;
                if (ledger != null)
                    ledger.Write(clock, Event.Eaten, Species.Deer, 0, 0, 0, 0.0);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Keep the window of individually simulated prey filled from the
        /// herd behind it.
        ///
        /// WHY THIS IS NOT A CHEAT. Without it the simulated deer were the
        /// only part of the herd that could die of old age, while the stock
        /// behind them grew on a net rate with mortality already inside it.
        /// The two halves of one species then ran at different rates, the
        /// stock filled the range, and the visible deer were squeezed out of
        /// existence by their own abstraction - a herd at full capacity with
        /// no deer in it anywhere the player could stand.
        ///
        /// A deer moved from the stock into the window is the SAME deer. The
        /// total never changes here; only how it is represented does.
        /// </summary>
        public static void Restock(PlanetPopulation planet, Rng rng, double clock)
        {
            if (planet == null || rng == null) return;

            int want = planet.VisibleHerbivores;
            if (want <= 0) return;
            int have = planet.CountAlive(Diet.Herbivore);
            if (have >= want) return;

            var sp = Species.Deer;
            int group = sp.TypicalGroup < 1 ? 1 : sp.TypicalGroup;

            while (have < want && planet.PreyStock >= 1.0)
            {
                Pack herd = null;
                for (int i = 0; i < planet.Packs.Count; i++)
                {
                    var c = planet.Packs[i];
                    if (c.Count == 0) continue;
                    var first = c.Members[0];
                    if (first == null || first.Gene.Species.Diet != Diet.Herbivore) continue;
                    if (c.Count >= group) continue;
                    herd = c; break;
                }
                if (herd == null)
                {
                    herd = new Pack { Id = planet.NextPackId++ };
                    planet.Packs.Add(herd);
                }

                var a = new Animal(Genome.Ancestral(sp, 0), planet.NextAnimalId++);
                // Drawn from the herd at large, so it arrives at whatever age
                // the herd holds rather than always as a newborn.
                a.Age = a.Lifespan * (0.1 + 0.7 * rng.NextDouble());
                a.Hunger = 0.2;
                a.PackId = herd.Id;
                herd.Members.Add(a);

                planet.PreyStock -= 1.0;
                have++;
            }
        }

        /// <summary>
        /// The herd growing back while nobody watches.
        ///
        /// Logistic, at the deer's own measured annual growth (1.27 a year
        /// unchecked), toward what the ground carries. This is the other
        /// half of the loop: without it the wolves grind the planet down
        /// once and it stays down, which is not what happens and not what a
        /// persistent threat needs.
        /// </summary>
        public static void GrowPrey(PlanetPopulation planet, double dt)
        {
            if (planet == null || dt <= 0.0) return;
            double capacity = planet.PreyCapacity;
            if (capacity <= 0.0) return;

            double n = planet.PreyStock;
            if (n <= 0.0) return;             // nothing left to breed from

            double year = Species.Deer.YearSeconds;
            if (year <= 0.0) return;
            double r = Math.Log(Species.Deer.AnnualGrowth) / year;   // per second
            double room = 1.0 - planet.PreyTotal / capacity;
            if (room < 0.0) room = 0.0;

            n += n * r * room * dt;
            if (n > capacity) n = capacity;
            planet.PreyStock = n;
        }

        public static double PreyAvailability(PlanetPopulation planet)
        {
            if (planet == null) return 1.0;
            double capacity = planet.PreyCapacity;
            if (capacity <= 0.0) return 1.0;

            // How easy it is to find something to kill, against ground
            // carrying its full complement. Hunting success falls as the
            // herd thins, so a pressed planet feeds its wolves worse and
            // worse rather than switching off at zero.
            double ratio = planet.PreyTotal / capacity;
            if (ratio < 0.0) ratio = 0.0;
            return ratio > 1.0 ? 1.0 : ratio;
        }

        private static void RivalPressure(PlanetPopulation planet, Ledger ledger,
                                          Rng rng, double dt, double clock)
        {
            if (planet.Territories.Count < 2) return;

            for (int i = 0; i < planet.Territories.Count; i++)
                for (int j = i + 1; j < planet.Territories.Count; j++)
                {
                    double overlap = Territory.Overlap(planet.Territories[i], planet.Territories[j]);
                    if (overlap <= 0.0) continue;

                    var a = FindPack(planet, planet.Territories[i].PackId);
                    var b = FindPack(planet, planet.Territories[j].PackId);
                    if (a == null || b == null) continue;

                    // The weaker pack loses members at the border. Rate is
                    // small per second and scaled by how much ground they
                    // are actually arguing over.
                    double pa = a.HuntingPower(), pb = b.HuntingPower();
                    var loser = pa < pb ? a : b;
                    double rate = 0.000015 * overlap;

                    if (rng.NextDouble() < OverInterval(rate, dt))
                    {
                        var victim = Weakest(loser);
                        if (victim != null)
                        {
                            victim.Alive = false;
                            victim.CauseOfDeath = "killed by rivals";
                            if (ledger != null)
                                ledger.Write(clock, Event.KilledByRival,
                                             victim.Gene.Species, victim.Gene.Lineage,
                                             victim.Id, loser.Id, victim.AgeYears);
                            loser.Forget(victim, false);
                        }
                    }
                }
        }

        private static Pack FindPack(PlanetPopulation planet, int id)
        {
            for (int i = 0; i < planet.Packs.Count; i++)
                if (planet.Packs[i].Id == id) return planet.Packs[i];
            return null;
        }

        private static Animal Weakest(Pack pack)
        {
            Animal worst = null; double worstV = double.MaxValue;
            for (int i = 0; i < pack.Members.Count; i++)
            {
                var w = pack.Members[i];
                if (w == null || !w.Alive) continue;
                double v = w.Vigour();
                if (v < worstV) { worstV = v; worst = w; }
            }
            return worst;
        }

        /// <summary>
        /// A windowed prey animal that died of something the herd's own
        /// growth rate already accounts for goes back into the herd.
        ///
        /// THIS IS NOT A CHEAT, IT IS AVOIDING DOUBLE COUNTING. The deer's
        /// 1.27 a year is a NET rate: births minus the deaths of old age,
        /// winter and disease. Letting the handful of deer the simulation
        /// carries as animals also die of old age charges the herd twice
        /// for the same mortality, and the more often the window is topped
        /// up the heavier the second charge - which showed up as the herd
        /// ending smaller the more finely the simulation was stepped.
        ///
        /// Predation is the exception, and the whole point: a wolf kill is
        /// NOT in the deer's net rate, so it is a real loss and stays one.
        /// </summary>
        private static void ReturnNaturalPreyDeath(PlanetPopulation planet, Animal a)
        {
            if (planet == null || a == null) return;
            if (a.Gene.Species.Diet != Diet.Herbivore) return;
            if (a.CauseOfDeath == "eaten" || a.CauseOfDeath == "killed by player") return;
            planet.PreyStock += 1.0;
        }

        private static void Record(Ledger ledger, double clock, Animal a, int packId)
        {
            if (ledger == null || a == null) return;

            Event what;
            switch (a.CauseOfDeath)
            {
                case "starved":          what = Event.Starved; break;
                case "old age":          what = Event.OldAge; break;
                case "killed by player": what = Event.Killed; break;
                case "killed by rivals": what = Event.KilledByRival; break;
                default:                 what = Event.Died; break;
            }
            ledger.Write(clock, what, a.Gene.Species, a.Gene.Lineage, a.Id, packId, a.AgeYears);
        }
    }
}
