using System;

namespace HopelessBiosphere.Animals
{
    /// <summary>
    /// A genome, turned into the numbers an engine agent is made of - with
    /// no engine types anywhere in it.
    ///
    /// This is the line the whole plugin is built on. Everything that
    /// DECIDES a number lives here and is testable without the game;
    /// GameBridge only writes those numbers onto Keen's objects. The same
    /// split that Hopeless Encounters settled on, for the same reason: the
    /// half that can be wrong is the half that can be checked.
    ///
    /// MEASURED FROM THE INSTALLED GAME (ikdasm over Sandbox.Game.dll and
    /// VRage.Game.dll, 2026-10-22), not from notes:
    ///
    ///   MyPlatformGameSettings.NAVMESH_CELL_SIZE = 0.2f   (ldc.r4 in the
    ///       .cctor). Agent dimensions are quantised to this, so a genome
    ///       that asks for 0.83 m gets 0.8 and the 0.03 does nothing.
    ///
    ///   MyAgentDefinition's own defaults: DEFAULT_AGENT_HEIGHT 1.6,
    ///       DEFAULT_AGENT_RADIUS 0.8, DEFAULT_AGENT_MAX_CLIMB 0.6,
    ///       DEFAULT_AGENT_MAX_SLOPE 85, DEFAULT_PATH_ARRIVAL_RADIUS 0.8.
    ///       These are Keen's defaults for a PERSON. The wolf's own are set
    ///       in Bots.sbc at 0.8 and 0.48, which is why a genome that
    ///       defaults to the class literals would produce a wolf the size
    ///       of an astronaut.
    ///
    ///   MyObjectBuilder_SessionSettings.TotalBotLimit defaults to 32,
    ///       carries Range(2, 100), is described as "Maximum number of
    ///       organic bots in the world", and raising it is flagged as an
    ///       experimental setting.
    ///
    ///   MyAIComponent.CanSpawnMoreBots returns FALSE unless Sync.IsServer,
    ///       and otherwise compares Bots.GetGeneratedBotCount() against
    ///       Session.TotalBotLimit.
    ///
    /// THE LAST TWO SETTLE THE WHOLE DESIGN. The engine will hold about
    /// THIRTY-TWO live animals in a world, not a herd and not a planet. The
    /// simulation's window-and-stock split was arrived at from the clock
    /// and from what a game can afford; it turns out the engine would have
    /// forced it anyway. Anything that assumes it can spawn a population is
    /// wrong before it starts.
    /// </summary>
    public struct AgentShape
    {
        /// <summary>Metres, already on the navmesh staircase.</summary>
        public double Height, Radius, MaxClimb;

        /// <summary>Degrees.</summary>
        public double MaxSlope;

        /// <summary>What the engine will actually store: whole cells.</summary>
        public int HeightCells, RadiusCells, ClimbCells;

        /// <summary>Damage per hit, attack reach in metres, swing in ms.</summary>
        public double Damage, AttackRadius;
        public int AttackLength;

        /// <summary>Kilograms, and metres per second.</summary>
        public double Mass, RunSpeed, SprintSpeed;

        /// <summary>Does this animal attack built things, and open doors?</summary>
        public bool TargetsGrids, OpensDoors;

        /// <summary>
        /// Share of adult linear size. 1 for a grown animal. This is what
        /// the plugin writes to PositionComp.Scale - the only lever the
        /// engine offers for the PICTURE, since neither the character
        /// definition nor an animation keyframe can scale anything.
        /// </summary>
        public double Growth;
    }

    public static class Shape
    {
        /// <summary>
        /// The navmesh cell, in metres. MEASURED: NAVMESH_CELL_SIZE = 0.2f.
        /// Named here so the simulation can be checked against it without
        /// referencing the game.
        /// </summary>
        public const double CellMetres = 0.2;

        /// <summary>
        /// Keen's default cap on live organic bots, and the range the
        /// setting allows before it is called experimental.
        /// </summary>
        public const int DefaultBotLimit = 32;
        public const int MinBotLimit = 2, MaxBotLimit = 100;

        /// <summary>Round metres onto the navmesh staircase, never to zero.</summary>
        public static int Cells(double metres)
        {
            int n = (int)Math.Round(metres / CellMetres, MidpointRounding.AwayFromZero);
            return n < 1 ? 1 : n;
        }

        public static double FromCells(int cells)
        {
            return (cells < 1 ? 1 : cells) * CellMetres;
        }

        /// <summary>
        /// The agent a genome describes.
        ///
        /// Genes of kind Cells are ALREADY whole cells - that is what the
        /// kind means - so they are used as counts and not re-rounded. The
        /// rest are plain quantities. Nothing here reads a gene that the
        /// species does not have, so a prey animal with no HuntsGrids gene
        /// simply does not hunt grids.
        /// </summary>
        public static AgentShape For(Genome g)
        {
            return For(g, 1.0);
        }

        /// <summary>
        /// The agent a genome describes, at a given share of adult size.
        ///
        /// Shape used to read a genome and nothing else, so a newborn came
        /// out the size of its parents. The genome describes the animal a
        /// lineage grows INTO; how much of that animal is standing there is
        /// a matter of age. See Growth.
        /// </summary>
        public static AgentShape For(Genome g, double growth)
        {
            var s = new AgentShape();
            if (g == null) return s;
            if (growth <= 0.0) growth = 0.01;
            if (growth > 1.0) growth = 1.0;
            s.Growth = growth;

            s.HeightCells = (int)Math.Round(Get(g, "HeightCells", 4.0));
            s.RadiusCells = (int)Math.Round(Get(g, "RadiusCells", 2.0));
            s.ClimbCells = (int)Math.Round(Get(g, "ClimbCells", 2.0));
            if (s.HeightCells < 1) s.HeightCells = 1;
            if (s.RadiusCells < 1) s.RadiusCells = 1;
            if (s.ClimbCells < 1) s.ClimbCells = 1;

            // A climb higher than the animal is tall is not a climb, it is
            // a jump the pathfinder will plan and the body cannot make.
            if (s.ClimbCells > s.HeightCells) s.ClimbCells = s.HeightCells;

            // The agent shrinks with the animal, in whole cells.
            if (growth < 1.0)
            {
                s.HeightCells = Growth.Cells(s.HeightCells, growth);
                s.RadiusCells = Growth.Cells(s.RadiusCells, growth);
                s.ClimbCells = Growth.Cells(s.ClimbCells, growth);
                if (s.ClimbCells > s.HeightCells) s.ClimbCells = s.HeightCells;
            }

            s.Height = FromCells(s.HeightCells);
            s.Radius = FromCells(s.RadiusCells);
            s.MaxClimb = FromCells(s.ClimbCells);

            s.MaxSlope = Clamp(Get(g, "AgentSlope", 55.0), 5.0, 85.0);

            s.Damage = Math.Max(0.0, Get(g, "Damage", 0.0));
            s.AttackRadius = Math.Max(0.0, Get(g, "AttackRadius", 0.0));
            s.AttackLength = (int)Math.Round(Math.Max(0.0, Get(g, "AttackLength", 0.0)));

            // Mass goes as the cube of linear size, which is where the
            // growth curve came from in the first place.
            s.Mass = Math.Max(0.5, Get(g, "Mass", 20.0) * growth * growth * growth);
            s.RunSpeed = Math.Max(0.1, Get(g, "RunSpeed", 5.0));
            s.SprintSpeed = Math.Max(s.RunSpeed, Get(g, "SprintSpeed", s.RunSpeed));

            s.TargetsGrids = Get(g, "HuntsGrids", 0.0) >= 0.5;
            s.OpensDoors = Get(g, "OpensDoors", 0.0) >= 0.5;
            return s;
        }

        static double Get(Genome g, string gene, double fallback)
        {
            return g.Species.Has(gene) ? g.Get(gene) : fallback;
        }

        static double Clamp(double v, double lo, double hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        /// <summary>
        /// How many live animals of each kind to hold, inside the engine's
        /// cap.
        ///
        /// Predators first, and deliberately. A player who meets the window
        /// should meet the thing the plugin is about; a range with its
        /// whole budget spent on deer is a nature documentary. Prey get
        /// what is left, and whatever neither can hold stays a number in
        /// PlanetPopulation.PreyStock, which is where the overwhelming
        /// majority of the animals live anyway.
        ///
        /// A head of room is kept back, because the limit counts EVERY
        /// generated bot in the world and HopelessWolves is not the only
        /// thing that may want one.
        /// </summary>
        public static void Budget(int totalBotLimit, int wolvesWanted, int preyWanted,
                                  out int wolves, out int prey)
        {
            int limit = totalBotLimit;
            if (limit < MinBotLimit) limit = MinBotLimit;
            if (limit > MaxBotLimit) limit = MaxBotLimit;

            int spare = limit / 8;              // a head of room, at least 0
            int usable = limit - spare;
            if (usable < 1) usable = 1;

            wolves = wolvesWanted < 0 ? 0 : wolvesWanted;
            if (wolves > usable) wolves = usable;

            prey = preyWanted < 0 ? 0 : preyWanted;
            int left = usable - wolves;
            if (prey > left) prey = left;
        }
    }
}
