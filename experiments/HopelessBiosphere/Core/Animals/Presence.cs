using System;
using System.Collections.Generic;

namespace HopelessBiosphere.Animals
{
    /// <summary>
    /// Which animals are PHYSICALLY in the world, and which are only
    /// simulated.
    ///
    /// The owner's point, and the reason the ledger exists: "We don't need
    /// physical entities in the world the whole time. We only need to
    /// physically represent the ones within a reasonable distance of the
    /// player."
    ///
    /// So there are three tiers, and an animal moves between them without
    /// ever being created or destroyed by the move:
    ///
    ///   a NUMBER            PlanetPopulation.PreyStock - most of the herd,
    ///                       six thousand deer nobody is looking at
    ///   a SIMULATED ANIMAL  an Animal with a genome, an age, a hunger and a
    ///                       pack. Ages, breeds, starves, is hunted
    ///   a BOT               an Animal whose BotId is set: a thing in the
    ///                       world with a body, that a player can see
    ///
    /// THE DISTANCES ARE KEEN'S OWN, MEASURED, not chosen. From
    /// SpaceEngineers.Game.AI.MySpaceFaunaComponent (ikdasm, 2026-10-22):
    ///
    ///   SPHERE_SPAWN_DIST = 150 m    where wildlife appears
    ///   DESPAWN_DIST      = 1000 m   where it is taken away
    ///   PROXIMITY_DIST    = 50 m     too close to put something new
    ///   TIMEOUT_DIST      = 150 m
    ///   ABANDON_DELAY     = 45000    CLEAN_DELAY = 2400
    ///   UPDATE_INTERVAL   = 120
    ///
    /// and the component takes the MINIMUM DistanceSquared over every
    /// player's position, not one player's. Using Keen's numbers rather
    /// than inventing a radius means wildlife this plugin spawns appears
    /// and vanishes at the same ranges as the game's own, which is the
    /// difference between wildlife and a bug report.
    ///
    /// The band is 150 to 1000 m - a factor of nearly seven. That is not
    /// slack, it is HYSTERESIS, and it is the whole reason a player walking
    /// along a boundary does not make animals flicker in and out. A single
    /// radius for both would do exactly that, and it is the obvious thing
    /// to write.
    /// </summary>
    public static class Presence
    {
        /// <summary>Keen's SPHERE_SPAWN_DIST: within this, give it a body.</summary>
        public const double SpawnMetres = 150.0;

        /// <summary>Keen's DESPAWN_DIST: past this, take the body away.</summary>
        public const double DespawnMetres = 1000.0;

        /// <summary>Keen's PROXIMITY_DIST: do not spawn one on top of anybody.</summary>
        public const double MinSpawnMetres = 50.0;

        /// <summary>
        /// Distance from the nearest player, or positive infinity when
        /// there are none. An empty world is not a world where everything
        /// is at distance zero.
        /// </summary>
        public static double NearestPlayer(double x, double y, double z,
                                           IList<double[]> players)
        {
            if (players == null || players.Count == 0) return double.PositiveInfinity;
            double best = double.PositiveInfinity;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null || p.Length < 3) continue;
                double dx = x - p[0], dy = y - p[1], dz = z - p[2];
                double d2 = dx * dx + dy * dy + dz * dz;
                if (d2 < best) best = d2;
            }
            return double.IsPositiveInfinity(best) ? best : Math.Sqrt(best);
        }

        /// <summary>What should happen to one animal this tick.</summary>
        public enum Verdict { Leave = 0, GiveBody = 1, TakeBody = 2 }

        /// <summary>
        /// Decide for one animal, given how far the nearest player is.
        ///
        /// Asymmetric on purpose, and the asymmetry is the point:
        ///   no body, inside  150 m and outside 50 m  -> give it one
        ///   has a body, past 1000 m                  -> take it away
        ///   anything else                            -> leave it alone
        ///
        /// Note what is NOT here: an animal with a body between 150 and
        /// 1000 m keeps it. That gap is the hysteresis band and nothing
        /// happens inside it.
        /// </summary>
        public static Verdict Decide(bool hasBody, double metresToPlayer)
        {
            return Decide(hasBody, metresToPlayer, SpawnMetres, false);
        }

        /// <summary>
        /// As above, for an animal with its own reach, and for young that
        /// are hidden.
        ///
        /// A hidden pup or fawn is NOT out in the world to be found at a
        /// hundred metres - it is in a den or bedded where its mother left
        /// it. It gets a body only when somebody is close enough to be
        /// standing at the den, and it is taken away again as soon as they
        /// step back, because a pup walking around at range is the one
        /// thing the animal never does.
        /// </summary>
        public static Verdict Decide(bool hasBody, double metresToPlayer,
                                     double spawnMetres, bool hidden)
        {
            double away = hidden ? spawnMetres * 2.0 : DespawnMetres;
            if (hasBody)
                return metresToPlayer > away ? Verdict.TakeBody : Verdict.Leave;

            double minimum = hidden ? 0.0 : MinSpawnMetres;
            if (metresToPlayer <= spawnMetres && metresToPlayer >= minimum)
                return Verdict.GiveBody;

            return Verdict.Leave;
        }

        /// <summary>How near a player has to be for THIS animal to appear.</summary>
        public static double ReachFor(Animal a)
        {
            return Growth.Hidden(a) ? Growth.DenMetres : SpawnMetres;
        }

        /// <summary>
        /// Work out, for a whole planet, which animals should gain a body
        /// and which should lose one - inside a budget.
        ///
        /// The budget matters because the engine will hold about thirty-two
        /// live bots in a world (Shape.DefaultBotLimit, measured) and a
        /// range can easily have more animals inside 150 m than that. When
        /// more are eligible than there is room for, THE NEAREST WIN: the
        /// player should see the animals closest to them, not whichever
        /// came first out of a list.
        ///
        /// Despawns are decided before spawns and counted against the same
        /// budget, so an animal walking out of range this tick frees a slot
        /// for one walking in.
        /// </summary>
        public static void Plan(PlanetPopulation planet, IList<double[]> players,
                                int budget,
                                List<Animal> giveBody, List<Animal> takeBody)
        {
            if (giveBody != null) giveBody.Clear();
            if (takeBody != null) takeBody.Clear();
            if (planet == null) return;

            var candidates = new List<Animal>();
            var distance = new List<double>();
            int embodied = 0;

            for (int p = 0; p < planet.Packs.Count; p++)
            {
                var group = planet.Packs[p];
                for (int i = 0; i < group.Members.Count; i++)
                {
                    var a = group.Members[i];
                    if (a == null || !a.Alive) continue;

                    double d = NearestPlayer(a.X, a.Y, a.Z, players);
                    bool hidden = Growth.Hidden(a);
                    var verdict = Decide(a.BotId != 0, d, ReachFor(a), hidden);

                    if (verdict == Verdict.TakeBody)
                    {
                        if (takeBody != null) takeBody.Add(a);
                        continue;
                    }
                    if (a.BotId != 0) { embodied++; continue; }
                    if (verdict != Verdict.GiveBody) continue;

                    candidates.Add(a);
                    distance.Add(d);
                }
            }

            // A dead animal still holding a body is a body to take back.
            for (int p = 0; p < planet.Packs.Count; p++)
            {
                var group = planet.Packs[p];
                for (int i = 0; i < group.Members.Count; i++)
                {
                    var a = group.Members[i];
                    if (a != null && !a.Alive && a.BotId != 0 && takeBody != null)
                        takeBody.Add(a);
                }
            }

            int room = budget - embodied;
            if (room <= 0 || giveBody == null) return;

            // Nearest first. A short insertion sort: the list is at most a
            // few dozen long, and this avoids a comparer allocation every
            // tick for the sake of a sort that is never the cost.
            for (int i = 1; i < candidates.Count; i++)
            {
                var a = candidates[i]; double d = distance[i];
                int j = i - 1;
                while (j >= 0 && distance[j] > d)
                {
                    candidates[j + 1] = candidates[j];
                    distance[j + 1] = distance[j];
                    j--;
                }
                candidates[j + 1] = a; distance[j + 1] = d;
            }

            for (int i = 0; i < candidates.Count && i < room; i++)
                giveBody.Add(candidates[i]);
        }

        /// <summary>
        /// How many animals of a planet currently have a body.
        /// </summary>
        public static int Embodied(PlanetPopulation planet)
        {
            if (planet == null) return 0;
            int n = 0;
            for (int p = 0; p < planet.Packs.Count; p++)
                for (int i = 0; i < planet.Packs[p].Members.Count; i++)
                {
                    var a = planet.Packs[p].Members[i];
                    if (a != null && a.BotId != 0) n++;
                }
            for (int i = 0; i < planet.Dispersers.Count; i++)
                if (planet.Dispersers[i] != null && planet.Dispersers[i].BotId != 0) n++;
            return n;
        }
    }
}
