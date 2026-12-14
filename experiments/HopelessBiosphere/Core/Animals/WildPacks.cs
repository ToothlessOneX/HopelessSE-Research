// WildPacks (v0.60.0, 2026-11-04): THE WOLVES THE PLAYER SEES ARE THE SIMULATION'S WOLVES. Owner, 2026-11-04: "Did this destroy the
// generational taming we built" -- it had stopped running at the 0.56.0 merge (the core came over, HopelessWolves' game loop did not).
// This joins them again:
//   * the wild layer (Game/Wild.cs) asks Bind(cell) for the pack that lives in a boreal cell. The same cell gets the same pack back
//     while it lives; a cell with none takes a pack the simulation founded by dispersal and nobody holds yet (that is how a lineage
//     crosses the planet); only then are founders made (measured pack size from the draw, ancestral genome with a 10 % spread).
//   * the simulation (Offline.Step: hunting, hunger, ageing, breeding, dispersal; Taming.Forget) runs on the shared season clock.
//   * a wolf the player kills is the simulation's wolf (Lifecycle.Wound, from the player: the packmates see it and fear players more).
//   * meat the player leaves is eaten by the pack (Taming.Feed: worth more to a hungry wolf, nothing to a full one).
//   * the response to the player (Response.cs) reads the pack: Taming.PackAffinity shortens the distances; Taming.Tolerates lets the
//     pack come in to look (Mood.Approach) -- a hungry tame pack does not tolerate (Taming.Tolerates: hunger wins).
// Tameness is a gene: it only moves when the fed, tolerant wolves breed and the ones that come at the player are shot.
// Save/Load: a plain text file in the world folder. Pure C#, no game types. Checks: Tests/WildPacksCheck.cs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace HopelessBiosphere.Animals
{
    public sealed class WildPacks
    {
        public PlanetPopulation Planet; public Ledger Book = new Ledger(); public Rng Dice; public double Clock;
        public readonly Dictionary<string, int> Bound = new Dictionary<string, int>();   // cell key -> pack id
        public int Founded, Adopted, Rebound, Fed, Killed; public double FedWorth;

        /// <summary>A wolf eats up to about 9 kg at one meal (Mech 1970, "The Wolf": up to 20 lb); hunger 1 = an empty stomach. So one
        /// kg of meat is 1/9 of a full meal.</summary>
        public const double MealKg = 9.0;
        /// <summary>Founders' spread around the ancestral genome (the HopelessWolves value).</summary>
        public const double FounderSpread = 0.10;

        public WildPacks(string planetName, double radiusM, ulong seed)
        {
            Planet = new PlanetPopulation { PlanetId = 1, PlanetName = planetName ?? "", PlanetRadius = radiusM };
            Planet.SeedPrey(); Dice = new Rng(seed == 0 ? 0x5713A2C1UL : seed);
        }

        public Pack PackOf(int id) { foreach (var p in Planet.Packs) if (p.Id == id) return p; return null; }
        static bool IsWolfPack(Pack p) { foreach (var a in p.Members) if (a != null && a.Alive) return a.Gene.Species.Diet == Diet.Carnivore; return false; }
        public static List<Animal> Living(Pack p) { var l = new List<Animal>(); if (p != null) foreach (var a in p.Members) if (a != null && a.Alive) l.Add(a); return l; }

        /// <summary>The wolf pack of this cell: the one bound to it, else an unheld pack the simulation founded, else founders.
        /// n = the pack size the wild layer drew. x, y, z = where the cell is (the pack's den and territory centre).</summary>
        public Pack Bind(string key, int n, double x, double y, double z)
        {
            int id; Pack p;
            if (Bound.TryGetValue(key, out id) && (p = PackOf(id)) != null && Living(p).Count > 0) { Rebound++; return p; }
            Bound.Remove(key);
            var held = new HashSet<int>(Bound.Values);
            foreach (var q in Planet.Packs)
                if (!held.Contains(q.Id) && IsWolfPack(q) && Living(q).Count > 0) { Bound[key] = q.Id; Place(q, x, y, z); Adopted++; return q; }
            p = new Pack { Id = Planet.NextPackId++ }; int lineage = p.Id;
            for (int i = 0; i < Math.Max(1, n); i++)
            {
                var a = new Animal(Genome.Founder(Species.Wolf, lineage, Dice, FounderSpread), Planet.NextAnimalId++) { PackId = p.Id };
                a.Age = a.Lifespan * (Species.Wolf.BreedingShare + (0.7 - Species.Wolf.BreedingShare) * Dice.NextDouble());   // adults (GAME CHOICE spread)
                a.Hunger = 0.3 + 0.4 * Dice.NextDouble();
                p.Members.Add(a);
            }
            Planet.Packs.Add(p);
            Planet.Territories.Add(new Territory { PackId = p.Id, X = x, Y = y, Z = z, Radius = Territory.RadiusForKm2(Territory.NeededKm2(n, 1.0)), PreyDensity = 1.0 });
            Place(p, x, y, z); Bound[key] = p.Id; Founded++;
            if (Book != null) Book.Write(Clock, Event.PackFounded, Species.Wolf, lineage, p.Members[0].Id, p.Id, n);
            return p;
        }
        void Place(Pack p, double x, double y, double z)
        {
            p.DenX = x; p.DenY = y; p.DenZ = z;
            foreach (var t in Planet.Territories) if (t.PackId == p.Id) { t.X = x; t.Y = y; t.Z = z; }
            foreach (var a in p.Members) if (a != null) { a.X = x; a.Y = y; a.Z = z; }
        }

        /// <summary>Simulated time passes (species seconds: a wolf year is Species.Wolf.YearSeconds). Steps of at most
        /// Offline.MaxStepSeconds, as HopelessWolves' Session.Tick did.</summary>
        public int Advance(double simSeconds)
        {
            int steps = 0;
            while (simSeconds > 1e-9 && steps < Offline.MaxSteps)
            {
                double dt = Math.Min(simSeconds, Offline.MaxStepSeconds);
                Offline.Step(Planet, Book, Dice, dt, Clock); Taming.Forget(Planet, dt);
                Clock += dt; simSeconds -= dt; steps++;
            }
            return steps;
        }

        /// <summary>The player killed this wolf.</summary>
        public void Kill(Animal a)
        {
            if (a == null || !a.Alive) return;
            Lifecycle.Wound(a, 10.0, true); a.Alive = false; a.CauseOfDeath = "killed by player";
            var p = PackOf(a.PackId); if (p != null) p.Forget(a, true);
            Killed++;
        }
        /// <summary>The player hurt this wolf (a hit that did not kill): it fears players more.</summary>
        public void Hurt(Animal a, double fraction) { if (a != null && a.Alive) Lifecycle.Wound(a, Math.Max(0, Math.Min(0.99, fraction)), true); }

        /// <summary>The pack ate kg of meat the player left. The wolves least afraid of people eat first (highest affinity, then the
        /// hungriest), each up to a full meal: food left by people goes to the animals that dare take it -- the self-domestication
        /// route (Coppinger & Coppinger 2001; the "bold", food-conditioned wolves of the European records, Linnell et al. 2021). Order:
        /// GAME CHOICE on that basis. Returns the summed worth (Taming.Feed). Meat a full pack cannot eat is left (returned kg).</summary>
        public double Feed(Pack p, double kg, out double leftKg)
        {
            leftKg = kg; double worth = 0; var l = Living(p); l.Sort((a, b) => a.Mind.Affinity != b.Mind.Affinity ? b.Mind.Affinity.CompareTo(a.Mind.Affinity) : b.Hunger.CompareTo(a.Hunger));
            foreach (var a in l)
            {
                if (leftKg <= 1e-9) break;
                double room = Math.Max(0, a.Hunger - Lifecycle.HungerFloor); if (room <= 1e-6) continue;
                double meal = Math.Min(room, leftKg / MealKg);
                worth += Taming.Feed(a, meal, Book, Clock); leftKg -= meal * MealKg;
            }
            if (worth > 0) { Fed++; FedWorth += worth; }
            return worth;
        }

        /// <summary>How the pack's tameness changes its answer to the player: distances x (1 - affinity) (GAME CHOICE: the simulation's
        /// affinity is 0-1; a pack at affinity 1 does not run), and whether it tolerates the player close.</summary>
        public static double DistanceFactor(Pack p) { return p == null ? 1.0 : Math.Max(0.0, 1.0 - Taming.PackAffinity(p)); }

        // ---------------------------------------------------------------- save / load (text, invariant culture)
        static readonly CultureInfo I = CultureInfo.InvariantCulture;
        static string D(double v) { return v.ToString("R", I); }
        public void Save(TextWriter w)
        {
            w.WriteLine("HBWOLVES 1"); w.WriteLine("clock " + D(Clock) + " rng " + Dice.State.ToString(I) + " prey " + D(Planet.PreyStock) + " nextAnimal " + Planet.NextAnimalId + " nextPack " + Planet.NextPackId);
            w.WriteLine("stats " + Founded + " " + Adopted + " " + Fed + " " + D(FedWorth) + " " + Killed);
            foreach (var kv in Bound) w.WriteLine("bind " + kv.Value + " " + kv.Key);
            foreach (var t in Planet.Territories) w.WriteLine("terr " + t.PackId + " " + D(t.X) + " " + D(t.Y) + " " + D(t.Z) + " " + D(t.Radius) + " " + D(t.PreyDensity));
            foreach (var p in Planet.Packs)
            {
                w.WriteLine("pack " + p.Id + " " + D(p.DenX) + " " + D(p.DenY) + " " + D(p.DenZ) + " " + D(p.Larder) + " " + p.JointKills + " " + p.Losses);
                foreach (var a in p.Members) if (a != null) WriteAnimal(w, a);
            }
            w.WriteLine("dispersers");
            foreach (var a in Planet.Dispersers) if (a != null) WriteAnimal(w, a);
            w.WriteLine("end");
        }
        static void WriteAnimal(TextWriter w, Animal a)
        {
            var m = a.Mind; var g = a.Gene; var v = new string[g.V.Length]; for (int i = 0; i < v.Length; i++) v[i] = D(g.V[i]);
            w.WriteLine("animal " + g.Species.Name + " " + a.Id + " " + a.PackId + " " + D(a.Age) + " " + D(a.Hunger) + " " + D(a.Condition) + " " + (a.Alive ? 1 : 0) + " " + a.Offspring + " " + D(a.GestationLeft) + " " + (a.Expecting ? 1 : 0)
                + " " + D(a.X) + " " + D(a.Y) + " " + D(a.Z) + " " + D(m.Boldness) + " " + D(m.FearOfPlayers) + " " + D(m.PackTrust) + " " + D(m.Affinity) + " " + D(m.HuntPreference) + " " + m.Lessons
                + " " + g.Lineage + " " + g.Generation + " " + string.Join(",", v) + " " + Uri.EscapeDataString(a.CauseOfDeath ?? ""));
        }
        static Animal ReadAnimal(string[] f)
        {
            Species sp = null; foreach (var s in Species.All) if (s.Name == f[1]) sp = s; if (sp == null) return null;
            var vs = f[22].Split(','); var v = new double[vs.Length]; for (int i = 0; i < v.Length; i++) v[i] = double.Parse(vs[i], I);
            var g = Genome.Restore(sp, v, int.Parse(f[20], I), int.Parse(f[21], I)); if (g == null) return null;
            var a = new Animal(g, int.Parse(f[2], I))
            {
                PackId = int.Parse(f[3], I), Age = P(f[4]), Hunger = P(f[5]), Condition = P(f[6]), Alive = f[7] == "1", Offspring = int.Parse(f[8], I), GestationLeft = P(f[9]), Expecting = f[10] == "1",
                X = P(f[11]), Y = P(f[12]), Z = P(f[13]), CauseOfDeath = f.Length > 23 ? Uri.UnescapeDataString(f[23]) : ""
            };
            a.Mind.Boldness = P(f[14]); a.Mind.FearOfPlayers = P(f[15]); a.Mind.PackTrust = P(f[16]); a.Mind.Affinity = P(f[17]); a.Mind.HuntPreference = P(f[18]); a.Mind.Lessons = int.Parse(f[19], I);
            return a;
        }
        static double P(string s) { return double.Parse(s, I); }

        /// <summary>Reads a saved file back. Returns null if it is not ours (the caller starts a new one).</summary>
        public static WildPacks Load(TextReader r, string planetName, double radiusM)
        {
            string line = r.ReadLine(); if (line != "HBWOLVES 1") return null;
            var wp = new WildPacks(planetName, radiusM, 1); Pack cur = null; bool disp = false;
            wp.Planet.Territories.Clear(); wp.Planet.Packs.Clear();
            while ((line = r.ReadLine()) != null && line != "end")
            {
                var f = line.Split(' ');
                switch (f[0])
                {
                    case "clock": wp.Clock = P(f[1]); wp.Dice = new Rng(ulong.Parse(f[3], I)); wp.Planet.PreyStock = P(f[5]); wp.Planet.NextAnimalId = int.Parse(f[7], I); wp.Planet.NextPackId = int.Parse(f[9], I); break;
                    case "stats": wp.Founded = int.Parse(f[1], I); wp.Adopted = int.Parse(f[2], I); wp.Fed = int.Parse(f[3], I); wp.FedWorth = P(f[4]); wp.Killed = int.Parse(f[5], I); break;
                    case "bind": wp.Bound[line.Substring(f[0].Length + f[1].Length + 2)] = int.Parse(f[1], I); break;
                    case "terr": wp.Planet.Territories.Add(new Territory { PackId = int.Parse(f[1], I), X = P(f[2]), Y = P(f[3]), Z = P(f[4]), Radius = P(f[5]), PreyDensity = P(f[6]) }); break;
                    case "pack": cur = new Pack { Id = int.Parse(f[1], I), DenX = P(f[2]), DenY = P(f[3]), DenZ = P(f[4]), Larder = P(f[5]), JointKills = int.Parse(f[6], I), Losses = int.Parse(f[7], I) }; wp.Planet.Packs.Add(cur); break;
                    case "dispersers": disp = true; cur = null; break;
                    case "animal": var a = ReadAnimal(f); if (a == null) break; if (disp) wp.Planet.Dispersers.Add(a); else if (cur != null) cur.Members.Add(a); break;
                }
            }
            return wp;
        }

        public string Describe()
        {
            int wolves = 0, packs = 0; double aff = 0, tame = 0; int n = 0;
            foreach (var p in Planet.Packs) if (IsWolfPack(p)) { packs++; foreach (var a in Living(p)) { wolves++; aff += a.Mind.Affinity; tame += a.Gene.Get("Tameness"); n++; } }
            return wolves + " wolves in " + packs + " packs (" + Bound.Count + " seen by the player), " + Planet.Dispersers.Count + " wandering; mean affinity " + (n > 0 ? aff / n : 0).ToString("F3")
                + ", mean tameness gene " + (n > 0 ? tame / n : 0).ToString("F3") + "; year " + (Clock / Species.Wolf.YearSeconds).ToString("F2") + "; founded " + Founded + ", adopted " + Adopted + ", fed " + Fed + ", killed " + Killed;
        }
    }
}
