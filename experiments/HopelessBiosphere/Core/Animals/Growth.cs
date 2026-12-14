using System;

namespace HopelessBiosphere.Animals
{
    /// <summary>
    /// How big a young animal is, and whether it is anywhere a player could
    /// see it.
    ///
    /// The owner: "we are supposed to be running the full life cycle of
    /// wolves and deer. have you figured out how we will physically
    /// represent their young?"
    ///
    /// No, and the simulation would have spawned newborns at full adult
    /// size, because Shape.For read a genome and nothing else. The genome
    /// describes the animal a lineage grows into, not the animal that is
    /// standing there.
    ///
    /// WHAT THE ENGINE ALLOWS, measured 2026-10-22:
    ///   - MyCharacterDefinition has NO model scale. Only
    ///     CharacterCollisionScale and CharacterCollisionHeight, which are
    ///     physics, not rendering.
    ///   - An .mwm keyframe carries rotation and translation and NOTHING
    ///     ELSE, so an animation cannot scale an animal either.
    ///   - MyPositionComponentBase.Scale is a Nullable&lt;float&gt; whose
    ///     setter normalises the world matrix and multiplies in
    ///     Matrix.CreateScale, so it bakes a UNIFORM scale into the matrix
    ///     the renderer draws from. That is the one lever that exists, and
    ///     it moves the picture, not the Havok shape.
    ///
    /// So size comes from three places, each doing only what it can:
    ///   the navmesh agent  <- MyAgentDefinition.AgentHeight/Radius, per stage
    ///   the collision      <- CharacterCollisionScale/Height, per stage
    ///   the picture        <- PositionComp.Scale on the spawned entity
    ///
    /// AND THE BIGGEST LEVER IS FREE, because it is what the animals do.
    ///
    /// Wolf pups first appear outside the den at about 24 days, are moved
    /// to a rendezvous site at 8 to 16 weeks, and only travel with the pack
    /// at 27 to 51 weeks - by which time, at 14 to 27 weeks, they are
    /// already "nearly indistinguishable from adults". White-tailed fawns
    /// are hiders: the doe leaves them bedded alone for hours at a time for
    /// the first few weeks, and they are 60 to 70 lb by their first winter
    /// against an adult's hundred.
    ///
    /// **The young of both species are hidden while they are small, and are
    /// near adult size by the time they travel.** That is not a performance
    /// dodge, it is the biology, and it means the hard case - a convincing
    /// quarter-size model walking with the pack - does not arise. The only
    /// place a genuinely small animal is ever seen is at the den, and a
    /// player finding a den full of pups is worth having.
    /// </summary>
    public static class Growth
    {
        /// <summary>
        /// Linear size as a share of the adult's, from the animal's age as
        /// a share of its lifespan.
        ///
        /// DERIVED FROM WEIGHT TABLES, not drawn by hand. Linear dimension
        /// goes as the cube root of mass, and both species' measured weight
        /// curves then give the same shape:
        ///
        ///   wolf  3.5 lb at two weeks, 22-30 lb at 8-16 weeks, 28-70 lb at
        ///         14-27 weeks, 60-100 lb grown
        ///         -> 0.35 newborn, 0.69 at 8-16 wk, 0.85 at 14-27 wk
        ///   deer  6-8 lb at birth, 60-70 lb by the first winter, ~100 lb grown
        ///         -> 0.41 newborn, 0.87 at six months
        ///
        /// Both reach ~0.85 of adult length at about the age their own
        /// literature calls near-adult. The curve below reproduces that from
        /// the two endpoints and the cube root, with nothing fitted.
        /// </summary>
        public static double LinearScale(Species sp, double ageFraction)
        {
            if (sp == null) return 1.0;
            if (ageFraction < 0.0) ageFraction = 0.0;
            if (ageFraction >= AdultBy(sp)) return 1.0;

            double newborn = NewbornMassShare(sp);
            // Mass grows close to linearly in time over the juvenile period
            // on both species' tables; the cube root does the rest.
            double t = ageFraction / AdultBy(sp);
            double massShare = newborn + (1.0 - newborn) * t;
            return Math.Pow(massShare, 1.0 / 3.0);
        }

        /// <summary>
        /// A newborn's mass as a share of the adult's. Measured: a wolf pup
        /// is about 3.5 lb against 80, a fawn 7 lb against 100.
        /// </summary>
        public static double NewbornMassShare(Species sp)
        {
            if (sp != null && sp.Diet == Diet.Herbivore) return 0.07;
            return 0.044;
        }

        /// <summary>
        /// The age, as a share of lifespan, by which an animal is full
        /// grown. Both species are at adult SIZE well before they are at
        /// breeding age, which is why this is not BreedingShare.
        ///
        /// Wolf: full skeletal growth at 1 to 3 years against a lifespan
        /// here of about five, so a fifth of it. Deer reach adult size
        /// faster, as everything about a deer is faster.
        /// </summary>
        public static double AdultBy(Species sp)
        {
            if (sp != null && sp.Diet == Diet.Herbivore) return 0.16;
            return 0.20;
        }

        /// <summary>
        /// Is this animal still hidden - in the den, or bedded where its
        /// mother left it - rather than out with the adults?
        ///
        /// Wolf pups are at the den or a rendezvous site until 27 to 51
        /// weeks; fawns are bedded alone for their first weeks. Measured as
        /// a share of lifespan: 51 weeks of a five-year wolf is about a
        /// fifth, and the model's own PupShare of 0.12 sits inside that, so
        /// the stage the simulation already has is the right boundary.
        ///
        /// A hidden animal is simulated in full - it ages, it starves, it
        /// can be killed at the den - but it is not given a body out in the
        /// world. See Presence.
        /// </summary>
        public static bool Hidden(Animal a)
        {
            if (a == null || !a.Alive) return false;
            return a.Stage == Stage.Pup;
        }

        /// <summary>
        /// How close a player has to be before a hidden young animal is
        /// worth drawing at all: the den, and not a metre further.
        ///
        /// Keen's own wildlife appears at 150 m. A pup at the back of a den
        /// seen from 150 m is a waste of one of the thirty-two bodies the
        /// engine will hold, so hidden young use a much shorter leash and
        /// the pack's adults get the budget.
        /// </summary>
        public const double DenMetres = 35.0;

        /// <summary>
        /// The size a young animal's NAVMESH agent should be, in whole
        /// 0.2 m cells, given the adult's.
        ///
        /// Rounded up rather than down, and never below one cell. An agent
        /// smaller than the body it carries walks into things; an agent
        /// slightly larger only keeps it a little further from walls, which
        /// for an animal that is supposed to be hiding is the right error.
        /// </summary>
        public static int Cells(int adultCells, double scale)
        {
            if (adultCells < 1) adultCells = 1;
            if (scale >= 1.0) return adultCells;
            int n = (int)Math.Ceiling(adultCells * scale - 1e-9);
            return n < 1 ? 1 : n;
        }
    }
}
