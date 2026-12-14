// EnergyPack (v0.57.0, 2026-11-03): OUR OWN population model for a territorial pack predator, built from measured parts because no
// published density equation exists for it (owner's rule, 2026-11-03: "use this logic for every animal you can't find enough published
// information" -- put the measured parts together and build the model). First user: the coyote of the deciduous biome.
// Parts (research/deciduous_animals.md; every value carries its source in Coyote() below):
//   energy need per animal (field metabolic rate) and energy each prey supplies -> food ratio q = supply taken / need;
//   territory size and pack size -> how many residents the range holds; one litter a year of measured size; measured survival.
// The year (census in late winter, before the pups):
//   1. territories T = A / territory km2; breeding pairs P = min(T, residents / 2) (only the pack's dominant pair breeds).
//   2. pups = P x litter; the food ratio q is computed with the pups counted at half need (GAME CHOICE).
//   3. survivals: residents sR, transients sT, pups sP; each times min(1, q) (starvation only when food is short).
//   4. the survivors: residents fill their packs up to PackMax, vacant pair places are taken first by transients;
//      the rest (yearlings without a place) become transients.
// Pure C#, no game types. Checks: Tests/CoyoteCheck.cs.
using System;
using System.Collections.Generic;

namespace HopelessBiosphere.Animals
{
    public sealed class PreyFood
    {
        public string Name; public double KcalPerKm2Year; public string Source;
    }

    public sealed class EnergyPack
    {
        public string Name;
        public double NeedKcalPerDay;          // field metabolic rate, mean adult
        public double TerritoryKm2, PackMax, Litter;
        public double SurvResident, SurvTransient, SurvPup;
        public double TakeShare;               // share of the prey food that this predator gets (other predators take the rest)
        public List<PreyFood> Food = new List<PreyFood>();

        public double SupplyKcalPerKm2Year { get { double s = 0; foreach (var f in Food) s += f.KcalPerKm2Year; return s * TakeShare; } }

        public struct Year { public int Index; public double Residents, Transients, Pairs, Pups, Q, PerKm2, Emigrants; }

        /// <summary>Territory size from food (km2): a territory must feed its full pack (PackMax adults) and a litter at half need
        /// for the year (GAME CHOICE: pups eat half an adult's year). Larger when food is scarce, smaller when it is rich.</summary>
        public double TerritoryFromFoodKm2 { get { double f = SupplyKcalPerKm2Year; return f <= 0 ? 1e9 : (PackMax + 0.5 * Litter) * NeedKcalPerDay * 365.0 / f; } }

        /// <summary>Runs the model on one range of areaKm2 inside a larger landscape of the same kind (v2, 2026-11-03).
        /// Measured facts it uses (research/deciduous_animals.md; FEIS Canis latrans review):
        ///  - juveniles disperse at 6-9 months, up to 160 km (Bekoff 1977): a yearling with no place in its home pack LEAVES the range;
        ///  - so a range also RECEIVES dispersers from its neighbours: in an undisturbed landscape as many arrive as leave. ImmigrantsPerKm2
        ///    is that flow, measured from the model's own undisturbed steady state (SteadyEmigrationPerKm2), not chosen;
        ///  - litter size falls with density: 6.9 at low, 4.3 at high coyote density (Knowlton 1972): litter = 6.9 - 2.6 x fill, fill =
        ///    residents / the territories' room;
        ///  - places in packs go first to the pack's own surviving pups, then to arriving dispersers (GAME CHOICE of order).
        /// No floaters stay on the range (GAME CHOICE: no measured share of transients found), so the census counts residents.</summary>
        public double ImmigrantsPerKm2;
        public List<Year> Run(double areaKm2, double residents, double transients, int years, int cullYear = -1, double cull = 0)
        {
            var o = new List<Year>(); double R = residents + transients, T = areaKm2 / TerritoryFromFoodKm2, need = NeedKcalPerDay * 365.0, cap = T * PackMax;
            for (int y = 0; y < years; y++)
            {
                if (y == cullYear) R *= 1 - cull;
                double P = Math.Min(T, Math.Floor(R / 2));
                double fill = Math.Min(1, R / Math.Max(1e-9, cap));
                double litter = 6.9 - 2.6 * fill;
                double pups = P * litter;
                double q = SupplyKcalPerKm2Year * areaKm2 / Math.Max(1e-9, (R + 0.5 * pups) * need);
                double f = Math.Min(1, q);
                double r = R * SurvResident * f, home = pups * SurvPup * f, arrive = ImmigrantsPerKm2 * areaKm2;
                double join = Math.Max(0, Math.Min(home, cap - r)); r += join; double leave = home - join;
                double settle = Math.Max(0, Math.Min(arrive, cap - r)); r += settle;
                o.Add(new Year { Index = y, Residents = R, Transients = 0, Pairs = P, Pups = pups, Q = q, PerKm2 = R / areaKm2, Emigrants = leave + (arrive - settle) });
                R = r;
            }
            return o;
        }

        /// <summary>Emigrants per km2 per year of an undisturbed range at steady state (no immigration counted in): the landscape's flow.</summary>
        public double SteadyEmigrationPerKm2()
        {
            double keep = ImmigrantsPerKm2; ImmigrantsPerKm2 = 0; var r = Run(1000, 20, 0, 60); ImmigrantsPerKm2 = keep;
            double e = 0; for (int k = 40; k < 60; k++) e += r[k].Emigrants; return e / 20 / 1000;
        }

        /// <summary>Sets TakeShare (bisection) so that the settled RESIDENT density equals residentsPer100Km2. Returns the share.</summary>
        public double CalibrateTake(double residentsPer100Km2)
        {
            double lo = 1e-4, hi = 1.0;
            for (int i = 0; i < 50; i++)
            {
                TakeShare = 0.5 * (lo + hi); var r = Run(1000, 20, 0, 60); double res = 0; for (int k = 40; k < 60; k++) res += r[k].Residents; res = res / 20 / 1000 * 100;
                if (res < residentsPer100Km2) lo = TakeShare; else hi = TakeShare;
            }
            return TakeShare;
        }

        /// <summary>The coyote of the eastern deciduous forest. Every number from research/deciduous_animals.md; GAME CHOICE marked.</summary>
        public static EnergyPack Coyote(bool hunted)
        {
            var c = new EnergyPack
            {
                Name = "Coyote",
                // free-ranging field metabolic rate: males 1170, females 989 kcal/day (Laundre & Hernandez 2003, Great Basin) -> mean 1080
                NeedKcalPerDay = (1170 + 989) / 2.0,
                // home range 13.46 km2 mean (Morin 2015, Bath County VA, Appalachian forest); winter packs 3-4 (Way et al. 2009): 4 = the top
                TerritoryKm2 = 13.46, PackMax = 4,   // TerritoryKm2 is NOT used by Run (territories come from food): it is the CHECK value (K6)
                // litter 4-8, model value 6 (Knowlton, Gese & Jaeger 1999); one litter a year
                Litter = 6,
                // survival. Unhunted: adults 0.80-0.98 where harvest is low (Chamberlain & Leopold 2001, Mississippi) -> 0.89 the middle;
                // pups to 1 year 4-50 % (Morin 2015 review) -> 0.50 the top for an unhunted range (GAME CHOICE within the range);
                // transients: no measured value found -> 0.7 x resident (GAME CHOICE).
                // Hunted (Morin 2015, Bath County: monthly survival 0.91 under heavy human kill -> 0.91^12 = 0.32 a year);
                // pups 0.04, the bottom of the measured range (GAME CHOICE for a heavily hunted range).
                SurvResident = hunted ? 0.32 : 0.89, SurvTransient = hunted ? 0.32 * 0.7 : 0.89 * 0.7, SurvPup = hunted ? 0.04 : 0.50,
                // the coyote's share of the prey food: NOT MEASURED (owls, foxes, hawks, weasels, bobcats and snakes eat the same prey).
                // It is CALIBRATED once, here, to the one measured density of resident coyote packs (0.15-0.20/km2, Cape Cod, Way, Timm &
                // Strauss 2009 -> 17.5 per 100 km2), by CalibrateTake(); the other checks in CoyoteCheck are not used to set it.
                TakeShare = 0.10,
            };
            // prey food per km2 per year = the prey's yearly deaths (production at a steady state) x mass x usable energy per fresh gram
            // white-footed mouse: 32/ha (minimum alive, Wengert 2009 NW Ohio woodlot), mean life ~10 weeks (Rintamaa et al. 1976) -> 5.2
            // turnovers a year; 22 g; 1.5 kcal/g (field rodents 1.4-1.6, Kaufman & Kaufman 1975)
            c.Food.Add(new PreyFood { Name = "white-footed mouse", KcalPerKm2Year = 3200 * (52.0 / 10) * 22 * 1.5, Source = "Wengert 2009; Rintamaa 1976; Kaufman & Kaufman 1975" });
            // pine vole (deciduous forest vole): <1-44/ha natural habitat (COSEWIC 2010) -> 5/ha GAME CHOICE low; 2.5 litters of 3.11; 25.6 g
            c.Food.Add(new PreyFood { Name = "pine vole", KcalPerKm2Year = 500 * 0.5 * 2.5 * 3.11 * 25.6 * 1.5, Source = "COSEWIC 2010 (secondary values)" });
            // cottontail: about 1/ha at forest edges, none measured inside forest -> 0.25/ha GAME CHOICE; 35 young per female a year
            // (Conaway et al. 1963); young taken at about 0.6 kg (GAME CHOICE); 1.41 kcal/g (hare, Litvaitis & Mautz 1980)
            c.Food.Add(new PreyFood { Name = "cottontail", KcalPerKm2Year = 25 * 0.5 * 35 * 600 * 1.41, Source = "Conaway et al. 1963; Litvaitis & Mautz 1980" });
            // deer: 3.6/km2 in winter (McCabe & McCabe 1984); half are does, 1.75 fawns each (1.62-1.88 on file); a fawn taken at about 4 kg
            // (GAME CHOICE); and carrion: adults die at 0.2 a year (doe survival 0.80, Chitwood et al. 2015) x 50 kg eaten (GAME CHOICE);
            // 1.40 kcal per fresh gram (deer meat and organs, Litvaitis & Mautz 1980)
            c.Food.Add(new PreyFood { Name = "deer fawns", KcalPerKm2Year = 3.6 * 0.5 * 1.75 * 4000 * 1.40, Source = "McCabe 1984; Litvaitis & Mautz 1980" });
            c.Food.Add(new PreyFood { Name = "deer carrion", KcalPerKm2Year = 3.6 * 0.2 * 50000 * 1.40, Source = "Chitwood et al. 2015; Litvaitis & Mautz 1980" });
            return c;
        }
    }
}
