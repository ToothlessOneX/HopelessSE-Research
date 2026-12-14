using System;

namespace HopelessBiosphere.Animals
{
    public enum GeneKind
    {
        Continuous = 0,
        /// <summary>
        /// An integer count of navmesh cells. A staircase, not a slope.
        /// MEASURED: MyPlatformGameSettings.NAVMESH_CELL_SIZE is 0.2f,
        /// assigned in that class's static constructor, and Keen's comment
        /// in Bots.sbc says AgentRadius snaps to integer multiples of it.
        /// Storing these in metres would let the simulation report drift the
        /// engine cannot express.
        /// </summary>
        Cells = 1,
        Switch = 2,
        /// <summary>An index into an authored list. Cannot be interpolated.</summary>
        Choice = 3
    }

    public enum Diet
    {
        /// <summary>Eats animals. Food moves, and fights back.</summary>
        Carnivore = 0,
        /// <summary>Eats plants. Food is everywhere, and varies by season.</summary>
        Herbivore = 1
    }

    public enum Social
    {
        /// <summary>
        /// A pack. Cooperative, one breeding pair, feeds its young.
        /// </summary>
        Pack = 0,
        /// <summary>
        /// A herd. Safety in numbers, most adult females breed, no
        /// cooperative hunting because there is nothing to hunt.
        /// </summary>
        Herd = 1
    }

    public sealed class Gene
    {
        public readonly string Name;
        public readonly GeneKind Kind;
        public readonly double Min, Max, Step, Ancestral;
        public readonly string AppliesTo;

        public Gene(string name, GeneKind kind, double min, double max,
                    double step, double ancestral, string appliesTo)
        {
            Name = name; Kind = kind; Min = min; Max = max;
            Step = step; Ancestral = ancestral; AppliesTo = appliesTo;
        }
    }

    /// <summary>Engine facts, true of every species.</summary>
    public static class Engine
    {
        public const double CellSizeMetres = 0.2;
        public static double CellsToMetres(double cells) { return cells * CellSizeMetres; }
    }

    /// <summary>
    /// One species: its genes, what it eats, how it lives together, and the
    /// numbers its real counterpart was measured to have.
    ///
    /// WHY THIS CLASS EXISTS AT ALL. The first version of this simulation had
    /// one static gene table and a class called Wolf. The moment prey were
    /// added that shape had two futures and both were bad: a second parallel
    /// table that drifts out of step with the first, or a deer carrying genes
    /// for whether it hunts grids. Making the species DATA means the
    /// lifecycle, breeding, mutation, fitness and group code are written once
    /// and a new animal is a table entry.
    ///
    /// It also forces the differences into the open, which is where they
    /// belong - a wolf and a deer differ by about ten numbers, and every one
    /// of those numbers below came out of a source.
    /// </summary>
    public sealed class Species
    {
        public readonly string Name;
        public readonly Gene[] Table;
        public readonly Diet Diet;
        public readonly Social Social;

        /// <summary>Game seconds in one year of this animal's life.</summary>
        public readonly double YearSeconds;

        /// <summary>Real gestation, in days. Converted on use.</summary>
        public readonly double GestationDays;

        /// <summary>Young per litter at birth, and its spread.</summary>
        public readonly double LitterMean, LitterSpread;

        /// <summary>Share of each litter that dies before independence.</summary>
        public readonly double JuvenileMortality;

        /// <summary>Fraction of lifespan before it can breed.</summary>
        public readonly double BreedingShare;

        /// <summary>
        /// True where only the dominant pair breeds. Wolves: yes, measured.
        /// Deer: no - most adult does breed every year, which is most of why
        /// prey recover faster than predators.
        /// </summary>
        public readonly bool OnlyDominantPairBreeds;

        /// <summary>How long a fed animal takes to get hungry, in play time.</summary>
        public readonly double FeedingCycleSeconds;

        /// <summary>Feeding cycles survived with no food at all.</summary>
        public readonly double StarvationCycles;

        /// <summary>Typical group size, for founding and for splitting.</summary>
        public readonly int TypicalGroup;

        /// <summary>Observed annual population growth where unchecked.</summary>
        public readonly double AnnualGrowth;

        /// <summary>
        /// Prey this animal kills in a year, per head. MEASURED, not chosen.
        ///
        /// The Bearville study area in north-central Minnesota - the same
        /// system Fuller worked - gives about 19 deer per wolf per year:
        /// roughly 11 fawns and 8 adults. Zero for anything that does not
        /// hunt.
        ///
        /// This number is load-bearing. Without it the only anchor for how
        /// often a pack eats was how often it needed to, which says nothing
        /// about how hard the pack presses the herd. A model calibrated on
        /// hunger alone can starve its wolves correctly and still leave the
        /// deer untouched, which is the one thing a player would notice.
        /// </summary>
        public readonly double KillsPerHeadPerYear;

        /// <summary>
        /// How many of this species a square kilometre of good ground
        /// carries. MEASURED where it is known, zero where it is derived.
        ///
        /// Bearville again: about 12.68 deer per km2 on 1 June including
        /// that year's fawns, falling to about 6.16 per km2 by 15 January.
        /// The June figure is the one the ground actually produced, so it is
        /// what the range carries; the January figure is what is left after
        /// a winter of wolves, hunters and weather, and the simulation
        /// should arrive at something like it rather than be told it.
        ///
        /// Zero for predators: their density is NOT a property of the
        /// ground, it is a function of how much prey the ground holds, and
        /// PlanetPopulation derives it (Fuller et al. 2003).
        /// </summary>
        public readonly double DensityPerKm2;

        /// <summary>
        /// How much fertility survives a range that is completely full,
        /// as a share of the uncrowded rate.
        ///
        /// Not one number for both, because crowding does not act in the
        /// same place in the two life histories:
        ///  - a wolf pack with nowhere to disperse to simply does not raise
        ///    a litter. Only the dominant pair breeds at all, and on full
        ///    range it often does not. 0.15.
        ///  - a doe on crowded range still conceives. What crowding takes is
        ///    the FAWN, through condition and winter, so the floor is high
        ///    and the pressure is applied to juvenile mortality instead,
        ///    which is where it is actually observed. 0.55.
        ///
        /// Not a tuning matter: with one floor for both, a full range ran
        /// the simulated deer down to nothing while the herd they were drawn
        /// from sat at capacity.
        /// </summary>
        public readonly double CrowdingFertilityFloor;

        /// <summary>
        /// How far from water this animal will live, in metres. MEASURED
        /// for the deer, reasoned for the wolf, and both are written down
        /// as what they are.
        ///
        /// Deer: 800 m. Management practice puts at least one permanent
        /// water source per square mile and spaces them about a mile apart
        /// so that no deer is more than half a mile from water, and notes
        /// that dry ridges without it are avoided. That is a real number
        /// from people who manage real herds.
        ///
        /// Wolf: 5000 m, which is reasoned rather than measured. A wolf
        /// territory of 100 km2 has a radius of about 5.6 km and a pack
        /// crosses its own ground routinely, so water anywhere inside the
        /// territory serves it. This number exists to keep the shape of the
        /// rule the same for both species; it is the DEER figure that does
        /// the work, because deer are what the wolves are made of.
        /// </summary>
        public readonly double WaterReachMetres;

        public Species(string name, Gene[] table, Diet diet, Social social,
                       double yearSeconds, double gestationDays,
                       double litterMean, double litterSpread, double juvenileMortality,
                       double breedingShare, bool onlyDominantPairBreeds,
                       double feedingCycleSeconds, double starvationCycles,
                       int typicalGroup, double annualGrowth,
                       double killsPerHeadPerYear, double densityPerKm2,
                       double crowdingFertilityFloor, double waterReachMetres)
        {
            Name = name; Table = table; Diet = diet; Social = social;
            YearSeconds = yearSeconds; GestationDays = gestationDays;
            LitterMean = litterMean; LitterSpread = litterSpread;
            JuvenileMortality = juvenileMortality;
            BreedingShare = breedingShare;
            OnlyDominantPairBreeds = onlyDominantPairBreeds;
            FeedingCycleSeconds = feedingCycleSeconds;
            StarvationCycles = starvationCycles;
            TypicalGroup = typicalGroup; AnnualGrowth = annualGrowth;
            KillsPerHeadPerYear = killsPerHeadPerYear;
            DensityPerKm2 = densityPerKm2;
            CrowdingFertilityFloor = crowdingFertilityFloor;
            WaterReachMetres = waterReachMetres;
        }

        /// <summary>Kills a head of this species makes per game second.</summary>
        public double KillsPerHeadPerSecond
        {
            get { return YearSeconds <= 0.0 ? 0.0 : KillsPerHeadPerYear / YearSeconds; }
        }

        /// <summary>Feeds a head of this species needs in a year.</summary>
        public double MealsPerYear
        {
            get { return FeedingCycleSeconds <= 0.0 ? 0.0 : YearSeconds / FeedingCycleSeconds; }
        }

        public int Count { get { return Table.Length; } }

        /// <summary>Gestation in game seconds, from the real figure in days.</summary>
        public double GestationSeconds
        {
            get { return GestationDays / 365.0 * YearSeconds; }
        }

        public int IndexOf(string name)
        {
            for (int i = 0; i < Table.Length; i++)
                if (string.Equals(Table[i].Name, name, StringComparison.Ordinal)) return i;
            return -1;
        }

        public bool Has(string name) { return IndexOf(name) >= 0; }

        public double Clamp(int gene, double v)
        {
            var g = Table[gene];
            if (v < g.Min) v = g.Min;
            if (v > g.Max) v = g.Max;

            if (g.Kind == GeneKind.Cells || g.Kind == GeneKind.Choice)
                v = Math.Floor(v + 0.5);
            else if (g.Kind == GeneKind.Switch)
                v = v >= 0.5 ? 1.0 : 0.0;

            return v;
        }

        // =============================================================
        //  THE WOLF
        //
        //  Bot numbers from Bots.sbc's AnimalBot/Wolf and the field list of
        //  Sandbox.Definitions.MyAgentDefinition; body numbers from the
        //  Space_Wolf character definition in Characters_Npc.sbc.
        //
        //  Biology from Fuller 1989 (radio-collar study, north-central
        //  Minnesota) and Western Wildlife Outreach's gray wolf summary:
        //  gestation 63 days, litter 6.6 at birth falling to 3.2 by
        //  mid-November (52% lost), breeding at 2-3 years, pack of 5-9,
        //  annual rate of increase 1.02.
        // =============================================================
        public static readonly Species Wolf = new Species(
            "Wolf",
            new[]
            {
                new Gene("Damage",        GeneKind.Continuous,  1.0,   60.0,  1.2,   12.0,  "MyAgentDefinition.CharacterDamage"),
                new Gene("AttackRadius",  GeneKind.Continuous,  0.25,   3.0,  0.08,   0.5,  "MyAgentDefinition.AttackRadius"),
                new Gene("AttackLength",  GeneKind.Continuous, 200.0, 4000.0, 90.0, 1000.0, "MyAgentDefinition.AttackLength"),
                new Gene("RunSpeed",      GeneKind.Continuous,  3.0,   22.0,  0.5,   11.0,  "MyCharacterDefinition.MaxRunSpeed"),
                new Gene("SprintSpeed",   GeneKind.Continuous,  4.0,   28.0,  0.6,   14.0,  "MyCharacterDefinition.MaxSprintSpeed"),
                new Gene("Mass",          GeneKind.Continuous,  6.0,  140.0,  2.0,   20.0,  "MyCharacterDefinition.Mass"),
                new Gene("BodyScale",     GeneKind.Continuous,  0.45,   2.2,  0.04,   0.8,  "MyCharacterDefinition.CharacterCollisionScale"),
                new Gene("Health",        GeneKind.Continuous, 20.0,  600.0, 12.0,  100.0,  "WolfHealth stat"),
                new Gene("ClimbSlope",    GeneKind.Continuous, 20.0,   85.0,  2.5,   65.0,  "MyCharacterDefinition.MaxSlope"),
                new Gene("RadiusCells",   GeneKind.Cells,       1.0,    8.0,  1.0,    3.0,  "MyAgentDefinition.AgentRadius"),
                new Gene("HeightCells",   GeneKind.Cells,       2.0,   12.0,  1.0,    4.0,  "MyAgentDefinition.AgentHeight"),
                new Gene("ClimbCells",    GeneKind.Cells,       1.0,    6.0,  1.0,    2.0,  "MyAgentDefinition.AgentMaxClimb"),
                new Gene("AgentSlope",    GeneKind.Continuous, 20.0,   85.0,  3.0,   55.0,  "MyAgentDefinition.AgentMaxSlope"),
                new Gene("HuntsGrids",    GeneKind.Switch,      0.0,    1.0,  0.010,  0.0,  "MyAgentDefinition.TargetGrids"),
                new Gene("OpensDoors",    GeneKind.Switch,      0.0,    1.0,  0.008,  0.0,  "MyAgentDefinition.CanOpenDoors"),
                new Gene("PacksUp",       GeneKind.Switch,      0.0,    1.0,  0.015,  1.0,  "MyAgentDefinition.JoinSpawnerFaction"),
                new Gene("Instinct",      GeneKind.Choice,      0.0,    3.0,  0.012,  0.0,  "MyBotDefinition.BotBehaviorTree"),
                // TAMENESS, and it is a gene rather than a flag on purpose.
                //
                // Belyaev's farm-fox experiment is the measured case: fewer
                // than 20% of foxes bred each generation, selected on
                // tolerance of human contact ALONE, and the tameness score
                // rose from the second generation. By generation six a new
                // top class had to be added for the tamest; 35% were in it
                // by generation twenty and 70-80% by generation thirty.
                // Tameness is heritable and it responds fast to selection.
                //
                // So it inherits, it mutates, and it is what Affinity
                // starts from. A player does not tame a wolf by filling a
                // bar; a player becomes a selection pressure, and the
                // lineage changes over generations. Ancestral 0.05, because
                // a wild wolf is not slightly tame.
                new Gene("Tameness",      GeneKind.Continuous,  0.0,    1.0,  0.02 ,  0.05,  "learned: Personality.Affinity"),
                new Gene("BornBold",      GeneKind.Continuous,  0.0,    1.0,  0.05,   0.5,  "Personality.Boldness at birth"),
                new Gene("Plasticity",    GeneKind.Continuous,  0.0,    1.0,  0.05,   0.3,  "how fast experience moves it"),
                new Gene("Sociability",   GeneKind.Continuous,  0.0,    1.0,  0.05,   0.4,  "group cohesion drive"),
                new Gene("Metabolism",    GeneKind.Continuous,  0.4,    2.5,  0.08,   1.0,  "hunger per minute multiplier"),
                new Gene("Lifespan",      GeneKind.Continuous, 300.0, 5400.0, 180.0, 1800.0, "seconds of natural life"),
                new Gene("Fertility",     GeneKind.Continuous,  0.0,    1.0,  0.05,   0.5,  "chance of a litter when able"),
                new Gene("Thirst",        GeneKind.Continuous,  0.4,    2.5,  0.08,   1.0,  "water need multiplier"),
                new Gene("Morph",         GeneKind.Choice,      0.0,    3.0,  0.000,  0.0,  "MyCharacterDefinition.Model"),
            },
            Diet.Carnivore, Social.Pack,
            yearSeconds: 360.0,
            gestationDays: 63.0,
            litterMean: 6.6, litterSpread: 1.5, juvenileMortality: 0.52,
            breedingShare: 0.40,          // 2 years at the default lifespan
            onlyDominantPairBreeds: true,
            feedingCycleSeconds: 40.0, starvationCycles: 12.0,
            typicalGroup: 7, annualGrowth: 1.02,
            // Bearville study area, north-central Minnesota: about 19 deer
            // per wolf per year (roughly 11 fawns and 8 adults). A predator
            // does not carry a density of its own - see DensityPerKm2.
            killsPerHeadPerYear: 19.0, densityPerKm2: 0.0,
            crowdingFertilityFloor: 0.15, waterReachMetres: 5000.0);

        // =============================================================
        //  THE DEER - the prey the wolf literature is actually about
        //
        //  Fuller's Minnesota wolves ate white-tailed deer, so pairing the
        //  two keeps predator and prey on consistent data rather than one
        //  measured animal hunting an invented one.
        //
        //  From Montana State's white-tailed deer management guide:
        //  gestation about 202 days, twins the normal litter with triplets
        //  not uncommon, most does first breed at one and a half years,
        //  herd increase 20-35% a year, daily intake 2-4% of body weight,
        //  and one study attributing 82% of fawn mortality to coyotes -
        //  which is to say predation is what kills fawns, not hunger.
        //
        //  EVERY DIFFERENCE FROM THE WOLF IS LOAD-BEARING. Gestation more
        //  than three times as long, a litter a third the size, breeding
        //  from a younger age, every adult female breeding rather than one
        //  pair, and growth of 20-35% against the wolf's 2%. That last
        //  asymmetry is what makes a predator-prey system recover instead
        //  of spiralling: prey rebound an order of magnitude faster than
        //  the thing eating them.
        // =============================================================
        public static readonly Species Deer = new Species(
            "Deer",
            new[]
            {
                // A deer's "damage" is defence - hooves and antlers. It is
                // kept because a big male auroch-sized animal injuring a
                // wolf is how large prey stays dangerous to hunt.
                new Gene("Damage",        GeneKind.Continuous,  0.0,   25.0,  0.8,    4.0,  "MyAgentDefinition.CharacterDamage"),
                new Gene("AttackRadius",  GeneKind.Continuous,  0.25,   2.0,  0.06,   0.6,  "MyAgentDefinition.AttackRadius"),
                new Gene("RunSpeed",      GeneKind.Continuous,  4.0,   24.0,  0.6,   13.0,  "MyCharacterDefinition.MaxRunSpeed"),
                new Gene("SprintSpeed",   GeneKind.Continuous,  6.0,   34.0,  0.8,   18.0,  "MyCharacterDefinition.MaxSprintSpeed"),
                new Gene("Mass",          GeneKind.Continuous, 20.0,  400.0,  6.0,   70.0,  "MyCharacterDefinition.Mass"),
                new Gene("BodyScale",     GeneKind.Continuous,  0.5,    2.6,  0.05,   1.0,  "MyCharacterDefinition.CharacterCollisionScale"),
                new Gene("Health",        GeneKind.Continuous, 30.0,  500.0, 10.0,  120.0,  "stat component"),
                new Gene("ClimbSlope",    GeneKind.Continuous, 20.0,   85.0,  2.5,   60.0,  "MyCharacterDefinition.MaxSlope"),
                new Gene("RadiusCells",   GeneKind.Cells,       1.0,    8.0,  1.0,    3.0,  "MyAgentDefinition.AgentRadius"),
                new Gene("HeightCells",   GeneKind.Cells,       2.0,   12.0,  1.0,    5.0,  "MyAgentDefinition.AgentHeight"),
                new Gene("ClimbCells",    GeneKind.Cells,       1.0,    6.0,  1.0,    3.0,  "MyAgentDefinition.AgentMaxClimb"),
                new Gene("AgentSlope",    GeneKind.Continuous, 20.0,   85.0,  3.0,   50.0,  "MyAgentDefinition.AgentMaxSlope"),
                // Prey do not hunt grids and do not open doors, so those
                // genes simply do not exist for them rather than sitting at
                // zero pretending to be heritable.
                new Gene("BornBold",      GeneKind.Continuous,  0.0,    1.0,  0.05,   0.25, "Personality.Boldness at birth"),
                new Gene("Plasticity",    GeneKind.Continuous,  0.0,    1.0,  0.05,   0.4,  "how fast experience moves it"),
                new Gene("Sociability",   GeneKind.Continuous,  0.0,    1.0,  0.05,   0.7,  "herd cohesion drive"),
                new Gene("Vigilance",     GeneKind.Continuous,  0.0,    1.0,  0.05,   0.6,  "how early it spots a predator"),
                new Gene("Metabolism",    GeneKind.Continuous,  0.4,    2.5,  0.08,   1.0,  "hunger per minute multiplier"),
                new Gene("Lifespan",      GeneKind.Continuous, 300.0, 4000.0, 150.0, 1400.0, "seconds of natural life"),
                new Gene("Fertility",     GeneKind.Continuous,  0.0,    1.0,  0.05,   0.7,  "chance of a litter when able"),
                new Gene("Thirst",        GeneKind.Continuous,  0.4,    2.5,  0.08,   1.3,  "water need multiplier"),
                new Gene("Morph",         GeneKind.Choice,      0.0,    3.0,  0.000,  0.0,  "MyCharacterDefinition.Model"),
            },
            Diet.Herbivore, Social.Herd,
            yearSeconds: 360.0,           // the same clock as the wolf
            gestationDays: 202.0,
            litterMean: 2.0, litterSpread: 0.6, juvenileMortality: 0.45,
            breedingShare: 0.25,          // 1.5 years at the default lifespan
            onlyDominantPairBreeds: false,
            // A grazer eats near-continuously, so its feeding cycle is
            // shorter than a predator's and starvation is slower - it is
            // rarely the thing that kills a deer. Predation is.
            feedingCycleSeconds: 30.0, starvationCycles: 16.0,
            typicalGroup: 6, annualGrowth: 1.27,
            // Deer do not hunt. 12.68 per km2 is the Bearville figure for
            // 1 June including that year's fawns: what the ground produced
            // before the winter took it back.
            killsPerHeadPerYear: 0.0, densityPerKm2: 12.68,
            crowdingFertilityFloor: 0.55, waterReachMetres: 800.0);

        public static readonly Species[] All = { Wolf, Deer };
    }

    /// <summary>
    /// Where the two species meet. Nothing in here is chosen.
    ///
    /// Three measured things have to hold at once:
    ///   1. Fuller et al. 2003:  W = 3.5 + 3.3 * UB, wolves per 1000 km2
    ///      against deer-equivalents per km2.
    ///   2. The deer's own growth, 1.27 a year unchecked, logistic toward
    ///      what the ground carries.
    ///   3. The Bearville kill rate: 19 deer per wolf per year, observed at
    ///      about 12.68 deer per km2.
    ///
    /// Taken together those three FIX the one quantity the simulation was
    /// otherwise free to invent - what a carcass is worth to the pack that
    /// ate it. Solve for the state where the herd's growth exactly feeds the
    /// wolves that the herd supports, and both the equilibrium and the food
    /// value fall out. See EquilibriumPreyShare.
    ///
    /// This matters because the first version simply set a carcass to the
    /// pack's bare maintenance at full prey. That has no equilibrium at all:
    /// any thinning of the herd starves the wolves to nothing, because the
    /// state the kill rate was measured in was also the only state they
    /// could survive. The model has to let the observed state be a
    /// SUSTAINABLE one, and that requirement is what sets the number.
    /// </summary>
    public static class Ecology
    {
        /// <summary>Fuller et al. 2003 intercept, wolves per 1000 km2.</summary>
        public const double WolfIntercept = 3.5;

        /// <summary>Fuller et al. 2003 slope, per deer-equivalent per km2.</summary>
        public const double WolfPerBiomass = 3.3;

        /// <summary>Wolves per 1000 km2 at a given ungulate biomass index.</summary>
        public static double WolvesPer1000Km2(double ungulateBiomassIndex)
        {
            if (ungulateBiomassIndex < 0.0) ungulateBiomassIndex = 0.0;
            return WolfIntercept + WolfPerBiomass * ungulateBiomassIndex;
        }

        /// <summary>
        /// The share of carrying capacity a hunted herd settles at.
        ///
        /// At equilibrium the herd's logistic growth equals what the wolves
        /// take, and the number of wolves is what the herd supports:
        ///
        ///   r * K * (1 - a)  =  W * kills          (herd growth = offtake)
        ///   W = A * (i + s*D*a) / 1000             (Fuller, over A km2)
        ///   K = A * D
        ///
        /// Cancel A and solve the linear equation in a:
        ///
        ///   a = (r*D - kills*i/1000) / (r*D + kills*s*D/1000)
        ///
        /// For white-tailed deer at 12.68 per km2 this gives 0.775 - so a
        /// wolf-held range carries about three quarters of the deer that
        /// ground without wolves would, which is the classic result and was
        /// not put in anywhere.
        /// </summary>
        public static double EquilibriumPreyShare(Species predator, Species prey,
                                                  double preyPerKm2)
        {
            if (predator == null || prey == null) return 1.0;
            if (preyPerKm2 <= 0.0 || prey.AnnualGrowth <= 1.0) return 1.0;

            double r = Math.Log(prey.AnnualGrowth);
            double kills = predator.KillsPerHeadPerYear;
            if (kills <= 0.0) return 1.0;

            double top = r * preyPerKm2 - kills * WolfIntercept / 1000.0;
            double bottom = r * preyPerKm2 + kills * WolfPerBiomass * preyPerKm2 / 1000.0;
            if (bottom <= 0.0) return 1.0;

            double a = top / bottom;
            if (a < 0.05) a = 0.05;
            if (a > 1.0) a = 1.0;
            return a;
        }

        /// <summary>
        /// What one carcass is worth to the pack, in the feeding units an
        /// animal's hunger is counted in.
        ///
        /// A predator needs MealsPerYear feeds a year. At the equilibrium
        /// above it is taking kills * a of them, so each one has to carry
        /// MealsPerYear / (kills * a). For wolf and deer that is 0.61: a
        /// deer is worth rather more than half a wolf's feeding cycle, and
        /// the margin over bare maintenance at full prey is exactly what
        /// lets the population sit below capacity instead of collapsing.
        /// </summary>
        public static double CarcassUnits(Species predator, Species prey, double preyPerKm2)
        {
            if (predator == null || predator.KillsPerHeadPerYear <= 0.0) return 0.0;
            double a = EquilibriumPreyShare(predator, prey, preyPerKm2);
            if (a <= 0.0) return 0.0;
            return predator.MealsPerYear / (predator.KillsPerHeadPerYear * a);
        }
    }
}
