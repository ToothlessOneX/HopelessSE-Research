using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessBiosphere.Animals
{
    /// <summary>
    /// A pack's ground, and the reason packs meet each other.
    ///
    /// SIZED FROM REAL WOLVES, not invented. Fuller 1989 measured winter
    /// territories averaging 78 to 153 km2 in a prey-rich Minnesota study
    /// area; Western Wildlife Outreach gives 200 to 500 square miles (about
    /// 518 to 1295 km2) as typical in the Northern Rockies, with a full
    /// range of 18 to 1000 square miles. The spread is not noise - territory
    /// size tracks prey density, and the literature is explicit that wolf
    /// numbers follow ungulate biomass.
    ///
    /// So territory here is a FUNCTION of how much food the ground holds,
    /// which is what makes a planet's barren regions genuinely hostile to
    /// wolves rather than uniformly populated.
    /// </summary>
    public sealed class Territory
    {
        public int PackId;

        /// <summary>Centre, in world metres. The den sits here.</summary>
        public double X, Y, Z;

        /// <summary>Radius in metres. Area follows from it.</summary>
        public double Radius;

        /// <summary>
        /// Prey available per square kilometre per year, in arbitrary
        /// units where 1.0 is the Minnesota study area. Drives territory
        /// size and how much the pack can eat.
        /// </summary>
        public double PreyDensity = 1.0;

        public double AreaKm2
        {
            get { return Math.PI * (Radius / 1000.0) * (Radius / 1000.0); }
        }

        /// <summary>
        /// The territory a pack of this size needs at this prey density.
        ///
        /// Anchored on the rich end of the real range: 100 km2 for a pack of
        /// seven where prey is as good as the Minnesota study, scaling
        /// inversely with prey density and with the square root of pack size
        /// - a pack of fourteen does not need twice the ground, it needs
        /// about 1.4 times, because a territory is a foraging radius and not
        /// a larder.
        ///
        /// At PreyDensity 0.15 - poor ground - a pack of seven needs about
        /// 670 km2, which lands inside the Rockies figures. The model
        /// reproduces both ends of the real range from one rule.
        /// </summary>
        public static double NeededKm2(int packSize, double preyDensity)
        {
            if (packSize < 1) packSize = 1;
            if (preyDensity < 0.05) preyDensity = 0.05;

            double baseline = 100.0;
            double bySize = Math.Sqrt(packSize / 7.0);
            return baseline * bySize / preyDensity;
        }

        public static double RadiusForKm2(double km2)
        {
            if (km2 <= 0.0) return 0.0;
            return Math.Sqrt(km2 / Math.PI) * 1000.0;
        }

        public double DistanceTo(double x, double y, double z)
        {
            double dx = x - X, dy = y - Y, dz = z - Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        public bool Contains(double x, double y, double z)
        {
            return DistanceTo(x, y, z) <= Radius;
        }

        /// <summary>
        /// How much two territories overlap, 0 to 1 of the smaller one.
        /// Overlap is where packs fight.
        /// </summary>
        public static double Overlap(Territory a, Territory b)
        {
            if (a == null || b == null) return 0.0;
            double d = a.DistanceTo(b.X, b.Y, b.Z);
            double sum = a.Radius + b.Radius;
            if (d >= sum) return 0.0;

            double smaller = Math.Min(a.Radius, b.Radius);
            if (smaller <= 0.0) return 0.0;
            if (d <= Math.Abs(a.Radius - b.Radius)) return 1.0;

            return (sum - d) / (2.0 * smaller);
        }
    }

    /// <summary>
    /// Every wolf on one planet, and the thing that keeps them there when
    /// nobody is looking.
    ///
    /// HOW MANY WOLVES A PLANET SHOULD HOLD is not a guess either. Fuller
    /// 1989 reports 39 to 59 wolves per 1000 km2 in early winter on good
    /// ground, falling to 29 to 40 by March. Take the planet's real surface
    /// area, multiply by that density and by how much of the surface is
    /// habitable, and the answer is a number with a source rather than a
    /// number that felt right.
    ///
    /// For scale: a 60 km radius planet has about 45,000 km2 of surface. At
    /// 1.5 wolves per 1000 km2 - a hundredth of the Minnesota figure, which
    /// is the right order for a world where most ground is hostile - that is
    /// around 68 wolves in roughly ten packs. A plausible planet, and one a
    /// player could actually come to know.
    /// </summary>
    public sealed class PlanetPopulation
    {
        public long PlanetId;
        public string PlanetName = "";

        /// <summary>Metres. Read from the planet at runtime, never assumed.</summary>
        public double PlanetRadius;

        /// <summary>
        /// Deer per km2 of habitable ground this planet can carry, where
        /// 12.68 is Bearville on 1 June. A planet poorer than Minnesota
        /// carries proportionally fewer, and its wolves follow.
        /// </summary>
        /// <summary>
        /// Deer per km2 this planet's ground would carry if every bit of it
        /// had water, where 12.68 is Bearville on 1 June.
        /// </summary>
        public double PreyPerKm2Dry = Species.Deer.DensityPerKm2;

        /// <summary>Where the animals can drink. See WaterMap.</summary>
        public WaterMap Water = new WaterMap();

        /// <summary>
        /// The share of the range that has water within a deer's reach.
        ///
        /// A planet nobody has surveyed is NOT a dry planet. Unknown and
        /// empty are different states and the map keeps them apart: a map
        /// that has never been refreshed reads as fully served, so a world
        /// loaded before Hydro has built its region does not quietly
        /// exterminate its own wildlife while the water is still loading.
        /// </summary>
        public double WaterShare
        {
            get
            {
                if (Water == null) return 1.0;
                if (double.IsNegativeInfinity(Water.RefreshedAt)) return 1.0;
                return Water.ServedShare(SimulatedKm2, Species.Deer.WaterReachMetres, true);
            }
        }

        /// <summary>
        /// How much of a herbivore's water its FOOD supplies on this
        /// planet, 0 to 1. The rest has to be drunk.
        ///
        /// THIS IS THE NUMBER THAT DECIDES WHETHER WATER MATTERS, and it
        /// belongs to the planet rather than to the animal. Deer forage is
        /// 50 to 90 percent water, and a Southeastern study found deer did
        /// not need surface water daily where rainfall, humidity and
        /// succulent plants were plentiful. 0.70 is the middle of that
        /// range and stands for an earthlike, temperate world.
        ///
        /// The first version left this out, and the arithmetic immediately
        /// said something false: a single river across 500 km2 reaches
        /// about 5% of it, so a temperate planet with a river through it
        /// became a desert carrying 27 deer. That contradicted the very
        /// source the 800 m figure came from. The geometry was right and
        /// the model around it was wrong - free water is a SUPPLEMENT in
        /// wet country and the binding constraint only in dry country.
        ///
        /// So on Gaian this is high and the water map barely moves the
        /// ecology, which is correct. Set it low for an arid world and the
        /// same map decides everything, which is also correct - and it is
        /// what gives a player something to change.
        /// </summary>
        public double ForageWaterShare = 0.70;

        /// <summary>
        /// What the ground actually carries: its dry-weather capacity
        /// scaled by how much of it an animal can live on.
        ///
        /// This is the whole of the water model's effect on the ecology,
        /// and it is deliberately the only one. Dry ground carries fewer
        /// deer; fewer deer carry fewer wolves through Fuller's regression;
        /// and no new per-animal meter was added anywhere. See the long
        /// note on WaterMap for why a thirst bar cannot work on this clock.
        /// </summary>
        public double PreyPerKm2
        {
            get
            {
                double forage = ForageWaterShare;
                if (forage < 0.0) forage = 0.0;
                if (forage > 1.0) forage = 1.0;
                return PreyPerKm2Dry * (forage + (1.0 - forage) * WaterShare);
            }
        }

        /// <summary>
        /// Deer alive on this planet that are NOT individually simulated.
        ///
        /// A planet carries millions of deer and the game can afford a few
        /// dozen Animals. So the herd is a NUMBER, and the individuals near
        /// the player are drawn out of that number and put back into it -
        /// never both, or the same deer is eaten twice. The number is what
        /// the wolves press on and what recovers while nobody is watching.
        /// </summary>
        public double PreyStock;

        /// <summary>
        /// What fraction of the surface wolves can actually live on. The
        /// rest is ocean, ice, bare rock or whatever else the planet put
        /// there.
        /// </summary>
        public double HabitableShare = 0.35;

        public readonly List<Pack> Packs = new List<Pack>();
        public readonly List<Territory> Territories = new List<Territory>();

        /// <summary>Lone dispersers looking for ground of their own.</summary>
        public readonly List<Animal> Dispersers = new List<Animal>();

        /// <summary>Next id for a newborn. Saved with the planet.</summary>
        public int NextAnimalId = 1000;

        /// <summary>Next id for a pack founded by dispersers.</summary>
        public int NextPackId = 100;

        public double SurfaceKm2
        {
            get
            {
                double r = PlanetRadius / 1000.0;
                return 4.0 * Math.PI * r * r;
            }
        }

        public double HabitableKm2 { get { return SurfaceKm2 * HabitableShare; } }

        /// <summary>
        /// The ground the simulation actually carries, in km2. CHOSEN, and
        /// the only invented number left on this class.
        ///
        /// A 60 km planet has about 15,800 km2 of habitable ground, which at
        /// Minnesota prey density supports roughly seven hundred wolves and
        /// a hundred and fifty territories. That is ecologically right and
        /// useless: no player meets seven hundred wolves, and no game
        /// simulates them. 500 km2 is about five wolf territories - a
        /// neighbourhood of packs that know each other's borders, which is
        /// the scale the player can actually experience.
        ///
        /// It scales the COUNTS and leaves the DENSITIES alone, so every
        /// measured relation below still holds: thin the deer and the wolves
        /// fall by exactly the ratio Fuller measured, whatever this is set
        /// to.
        /// </summary>
        public double SimulatedKm2 = 500.0;

        /// <summary>Deer the simulated range carries at its best.</summary>
        public double PreyCapacity { get { return SimulatedKm2 * PreyPerKm2; } }

        /// <summary>
        /// Every herbivore on the planet, counted whether it is a number or
        /// a simulated animal. This is the quantity the wolves eat.
        /// </summary>
        public double PreyTotal { get { return PreyStock + CountAlive(Diet.Herbivore); } }

        /// <summary>
        /// Ungulate biomass index: deer-equivalents per km2 of habitable
        /// ground. Fuller's weights are deer 1, elk 3, moose 6; only deer
        /// exist here, so the index is simply their density.
        /// </summary>
        /// <summary>The biomass index a given head count would give.</summary>
        public double UngulateBiomassIndexAt(double head)
        {
            return SimulatedKm2 <= 0.0 ? 0.0 : head / SimulatedKm2;
        }

        public double UngulateBiomassIndex
        {
            get { return SimulatedKm2 <= 0.0 ? 0.0 : PreyTotal / SimulatedKm2; }
        }

        /// <summary>
        /// How many wolves this planet carries. DERIVED FROM THE PREY, not
        /// typed in.
        ///
        /// Fuller et al. 2003: W = 3.5 + 3.3 x UB, where W is wolves per
        /// 1000 km2 and UB is the ungulate biomass index above. The whole
        /// point of the relation is that a wolf population is not a property
        /// of a place, it is a function of what the place feeds, so a planet
        /// whose deer are shot out loses its wolves without anyone touching
        /// a wolf.
        ///
        /// Checked against the same system it came from: Bearville's 1 June
        /// deer density of 12.68 per km2 gives 45 wolves per 1000 km2
        /// against a measured 45 in early winter, and its 15 January density
        /// of 6.16 gives 24 against a measured 33 in late winter. The
        /// regression is fitted across many study areas, so it is not
        /// expected to land on one of them exactly; what matters here is
        /// that it brackets the measured range from the measured prey.
        /// </summary>
        public int CarryingCapacity
        {
            get
            {
                double perThousand = 3.5 + 3.3 * UngulateBiomassIndex;
                return (int)Math.Floor(SimulatedKm2 * perThousand / 1000.0);
            }
        }

        /// <summary>
        /// How many prey the simulation keeps as actual animals rather than
        /// as a number. CHOSEN, and it is a budget, not an ecological fact:
        /// four herds of the deer's typical six.
        ///
        /// These are the deer the player can see, follow and shoot. They are
        /// drawn OUT of PreyStock and returned to it as the window moves, so
        /// changing this number changes what is rendered and nothing about
        /// how the herd behaves.
        /// </summary>
        public int VisibleHerbivores = 24;

        /// <summary>
        /// Start the herd at what the ground carries.
        ///
        /// A planet that has never been hunted is not empty of deer, and a
        /// fixture that forgets to say so starves its wolves for a reason
        /// that has nothing to do with what is being tested. Any planet the
        /// plugin builds calls this once, at creation.
        /// </summary>
        public void SeedPrey()
        {
            PreyStock = PreyCapacity - CountAlive(Diet.Herbivore);
            if (PreyStock < 0.0) PreyStock = 0.0;
        }

        /// <summary>Living animals of one diet, in packs and wandering.</summary>
        public int CountAlive(Diet diet)
        {
            int n = 0;
            for (int i = 0; i < Packs.Count; i++)
                for (int j = 0; j < Packs[i].Members.Count; j++)
                {
                    var a = Packs[i].Members[j];
                    if (a != null && a.Alive && a.Gene.Species.Diet == diet) n++;
                }
            for (int i = 0; i < Dispersers.Count; i++)
            {
                var a = Dispersers[i];
                if (a != null && a.Alive && a.Gene.Species.Diet == diet) n++;
            }
            return n;
        }

        /// <summary>The predators, which are what CarryingCapacity limits.</summary>
        public int Predators { get { return CountAlive(Diet.Carnivore); } }

        public int Living
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Packs.Count; i++)
                    for (int j = 0; j < Packs[i].Members.Count; j++)
                    {
                        var w = Packs[i].Members[j];
                        if (w != null && w.Alive) n++;
                    }
                for (int i = 0; i < Dispersers.Count; i++)
                    if (Dispersers[i] != null && Dispersers[i].Alive) n++;
                return n;
            }
        }

        /// <summary>
        /// How hard the population is being pressed, 0 to 1.
        ///
        /// WHY THIS NUMBER MATTERS MORE THAN IT LOOKS: Fuller 1989 found
        /// that harvests exceeding 28% OF THE WINTER POPULATION often led to
        /// declines. That is a real, measured threshold for how much killing
        /// a wolf population absorbs before it starts losing, and it is
        /// exactly the number a persistent planetary threat needs to be
        /// balanced against.
        ///
        /// Under the threshold the population recovers and the wolves stay a
        /// permanent feature. Over it, the player is exterminating them, and
        /// the simulation should say so rather than silently respawning.
        /// </summary>
        public const double SustainableHarvest = 0.28;

        /// <summary>Killed by players in the current wolf-year.</summary>
        public int KilledThisYear;

        /// <summary>Population at the start of the current wolf-year.</summary>
        public int PopulationAtYearStart;

        public double HarvestRate()
        {
            if (PopulationAtYearStart <= 0) return 0.0;
            return (double)KilledThisYear / PopulationAtYearStart;
        }

        public bool BeingExterminated()
        {
            return HarvestRate() > SustainableHarvest;
        }

        /// <summary>
        /// Can this planet take another pack, by area rather than by a
        /// made-up cap? A planet is full when its packs' territories have
        /// claimed the habitable ground.
        /// </summary>
        public bool HasRoomForAnotherPack(int packSize, double preyDensity)
        {
            double claimed = 0.0;
            for (int i = 0; i < Territories.Count; i++) claimed += Territories[i].AreaKm2;
            return claimed + Territory.NeededKm2(packSize, preyDensity) <= SimulatedKm2;
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append(PlanetName.Length > 0 ? PlanetName : ("planet " + PlanetId));
            sb.Append(": radius ").Append((PlanetRadius / 1000.0).ToString("F0")).Append("km");
            sb.Append(", habitable ").Append(HabitableKm2.ToString("F0")).Append("km2");
            sb.Append(", prey ").Append(PreyTotal.ToString("F0"));
            sb.Append("/").Append(PreyCapacity.ToString("F0"));
            sb.Append(" (UBI ").Append(UngulateBiomassIndex.ToString("F2")).Append("/km2)");
            sb.Append(", capacity ").Append(CarryingCapacity);
            sb.Append(", living ").Append(Living);
            sb.Append(" in ").Append(Packs.Count).Append(" pack(s)");
            sb.Append(", ").Append(Dispersers.Count).Append(" disperser(s)");
            sb.Append(", harvest ").Append((HarvestRate() * 100.0).ToString("F0")).Append("%");
            if (BeingExterminated()) sb.Append(" - BEING EXTERMINATED");
            return sb.ToString();
        }
    }
}
