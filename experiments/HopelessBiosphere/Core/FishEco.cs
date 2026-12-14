// HopelessBiosphere - the fish ecosystem (stage 3), pure C# with no game types, so it runs and is tested off the game (Tests/FishEcoSim).
// One Patch = a piece of water with one habitat (reef, kelp, seagrass, open, deep, polar, lake), its depth, its water temperature
// and its area. Each species in a patch is a set of age classes (0 = this year's young .. tmax), each holding a number of fish.
// Every value per species comes from Data/fish_eco.csv (FishBase v24.07; derivations named in research/fish_eco_sources.json).
// The model, per time step dt (days):
//   growth      length at age from von Bertalanffy (Linf, K, t0), weight from W = a L^b (FishBase)
//   mortality   natural M per year from Pauly (1980) (in the table). Half of it is "other" deaths, applied always; the other half is
//               replaced by the predation the model computes (GAME CHOICE split: published M includes predation, which is explicit here)
//   predation   each predator age class needs a daily ration = R * its biomass * its fish share of the diet; it eats prey of length
//               Lpred/pp_max .. Lpred/pp_min (FishBase predator/prey length ratio), weighted by prey biomass, double for its known prey
//               (FishBase predator/diet records). A predator that gets less than it needs suffers (1 - fed) * M extra deaths.
//               R = 0.02 per day (GAME CHOICE inside the published 1-3 % body weight per day of fish daily rations, e.g. Jobling 1994)
//   spawning    in the species' spawning months (FishBase spawning table), each mature fish (length >= Lm) adds eggs = fecundity * (L/Linf)^3
//               per year of spawning season / 2 (half are females); eggs become age-0 recruits with Beverton-Holt survival whose
//               ceiling is the recruitment that fills the patch's capacity through the life table (capacity / biomass per recruit)
//   capacity    biomass the patch can hold for a species = area * suitability * B0 * 0.1^(trophic - 2) (10 % transfer between trophic
//               levels, Lindeman 1942); B0 = 100 g/m2 at trophic level 2 (GAME CHOICE from unfished coral-reef fish biomass about
//               1000 kg/ha, MacNeil et al. 2015 Nature 520)
//   suitability habitat match * water (fresh/brackish/marine) * depth (inside the usual range 1, inside the full range 0.3) *
//               temperature (1 at the preferred mean, 0 at the edges of the preferred range, FishBase TempPref)
// Game boost (owner: "Real ranges, game boost"): the ranges are FishBase's; TimeBoost = sim seconds per real second (setting).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace HopelessBiosphere.Core
{
    public sealed class FishSpecies
    {
        public int Row; public string Name, Habitat, Env, Role;
        public float Trophic, DepthMin, DepthMax, TempMin, TempMean, TempMax, Linf, K, T0, Lm, Tm, Tmax, M, Winf, A, B, Fecundity, PpMin, PpMax;
        public float DietZoo, DietBenthos, DietPlants, DietFish; public bool[] SpawnMonth = new bool[12]; public bool Schooling;
        public HashSet<int> Prey = new HashSet<int>();
        public int Ages => Math.Max(2, Math.Min(40, (int)Math.Ceiling(Math.Max(Tmax, Tm + 1))));   // at least one adult year past maturity (FishBase tmax and tm disagree for a few species)
        public float LengthAt(float ageY) => Math.Max(0.5f, Linf * (1 - (float)Math.Exp(-K * (ageY - T0))));   // cm
        public float WeightKg(float lenCm) => A * (float)Math.Pow(lenCm, B) / 1000f;

        public static List<FishSpecies> Load(TextReader r)
        {
            var list = new List<FishSpecies>(); string l; var ci = CultureInfo.InvariantCulture;
            while ((l = r.ReadLine()) != null)
            {
                if (l.Length == 0 || l[0] == '#') continue;
                var p = l.Split(','); Func<int, float> f = i => float.Parse(p[i], ci);
                var s = new FishSpecies { Row = int.Parse(p[0]), Name = p[1], Habitat = p[2], Env = p[3], Role = p[4], Trophic = f(5), DepthMin = f(6), DepthMax = f(7),
                    TempMin = f(8), TempMean = f(9), TempMax = f(10), Linf = f(11), K = f(12), T0 = f(13), Lm = f(14), Tm = f(15), Tmax = f(16), M = f(17), Winf = f(18),
                    A = f(19), B = f(20), Fecundity = f(21), PpMin = f(22), PpMax = f(23), DietZoo = f(24), DietBenthos = f(25), DietPlants = f(26), DietFish = f(27),
                    Schooling = p[29] == "1" };
                for (int m = 0; m < 12 && m < p[28].Length; m++) s.SpawnMonth[m] = p[28][m] == '1';
                foreach (var t in p[30].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) s.Prey.Add(int.Parse(t));
                list.Add(s);
            }
            return list;
        }
    }

    public sealed class FishPatch
    {
        public string Habitat; public bool Fresh; public float Depth, TempC, AreaM2;
        public Dictionary<int, double[]> Pop = new Dictionary<int, double[]>();     // species row -> number of fish per age class
        public Dictionary<int, float> Suit = new Dictionary<int, float>();
        public Dictionary<int, double> Fed = new Dictionary<int, double>();         // last step's fed fraction per predator species (probe)
        public Dictionary<int, double> BandSuit = new Dictionary<int, double>();    // sum of suitability per half-trophic band
        public double BgKg, BgCap;                                                  // the unmodelled forage fish pool (FishEco.Step)
        public double Day;                                                          // the sim day this cell is up to (v0.19: cells keep their own clock; a far cell catches up)
    }

    public sealed class FishEco
    {
        public readonly List<FishSpecies> Species; readonly Dictionary<int, FishSpecies> _byRow;
        public float B0 = 100f, Ration = 0.02f, OtherShare = 0.5f, BgFactor = 3f;                 // see header: GAME CHOICES with their sources
        public double SimDays;                                                     // days since the start (day 0 = 1 January)
        public FishEco(List<FishSpecies> sp) { Species = sp; _byRow = sp.ToDictionary(s => s.Row); }
        public FishSpecies Get(int row) => _byRow[row];

        static readonly string[][] Near = {                                        // habitats a species also uses at reduced suitability
            new[] { "reef", "seagrass" }, new[] { "kelp", "seagrass", "open" }, new[] { "seagrass", "kelp", "reef", "open" }, new[] { "open", "kelp", "seagrass", "deep" },
            new[] { "deep", "open" }, new[] { "polar", "deep", "open" }, new[] { "lake" } };
        public static float HabitatMatch(string speciesHab, string patchHab)
        {
            if (speciesHab == patchHab) return 1f;
            foreach (var n in Near) if (n[0] == speciesHab && Array.IndexOf(n, patchHab) > 0) return 0.3f;   // GAME CHOICE 0.3 for neighbouring habitats
            return 0f;
        }
        public static float Suitability(FishSpecies s, FishPatch p)
        {
            float h = HabitatMatch(s.Habitat, p.Habitat); if (h <= 0) return 0;
            bool fresh = s.Env.Contains("F"), salt = s.Env.Contains("M") || s.Env.Contains("B");
            if (p.Fresh ? !fresh : !salt) return 0;
            float d = p.Depth >= s.DepthMin && p.Depth <= s.DepthMax ? 1f : p.Depth <= s.DepthMax * 2f ? 0.3f : 0f;   // GAME CHOICE: twice the usual max = full range
            float t = p.TempC <= s.TempMin || p.TempC >= s.TempMax ? 0f
                : p.TempC < s.TempMean ? (p.TempC - s.TempMin) / Math.Max(0.1f, s.TempMean - s.TempMin) : (s.TempMax - p.TempC) / Math.Max(0.1f, s.TempMax - s.TempMean);
            return h * d * Math.Max(0, Math.Min(1, t));
        }
        // The trophic level's biomass is SHARED by the species on it in this patch, in proportion to suitability (v1 gave every species
        // the whole level: 30 fish-eaters each at full size ate the open-water and deep patches empty in 10 years, Tests/FishEcoSim)
        static int Band(FishSpecies s) => (int)Math.Floor(Math.Max(2f, s.Trophic) * 2);       // half-trophic-level bands
        public double CapacityKg(FishSpecies s, FishPatch p, float suit)
        {
            double sum; if (!p.BandSuit.TryGetValue(Band(s), out sum) || sum <= 0) sum = Math.Max(1e-6, suit);
            return p.AreaM2 * B0 / 1000.0 * Math.Pow(0.1, Math.Max(0, s.Trophic - 2)) * suit / sum;
        }

        /// <summary>Seed a patch at capacity with the stable age structure of mortality M (n_a = n_0 e^(-M a)).</summary>
        public void Seed(FishPatch p)
        {
            foreach (var s in Species) { float u0 = Suitability(s, p); p.Suit[s.Row] = u0; if (u0 > 0) { double v; p.BandSuit.TryGetValue(Band(s), out v); p.BandSuit[Band(s)] = v + u0; } }
            foreach (var s in Species)
            {
                float u = p.Suit[s.Row]; if (u <= 0) continue;
                var n = new double[s.Ages]; double kg = 0;
                for (int a = 0; a < n.Length; a++) { n[a] = Math.Exp(-s.M * a); kg += n[a] * s.WeightKg(s.LengthAt(a + 0.5f)); }
                double scale = CapacityKg(s, p, u) / Math.Max(1e-9, kg);
                for (int a = 0; a < n.Length; a++) n[a] *= scale;
                p.Pop[s.Row] = n;
                if (s.DietFish > 0.01f) p.BgCap += BgFactor * CapacityKg(s, p, u) * s.DietFish;
            }
            p.BgKg = p.BgCap; p.Day = SimDays;
        }

        // per species per age class: length (cm) and weight (kg) at mid-year, computed once (Pow and Exp were 90 % of the step)
        readonly Dictionary<int, float[]> _L = new Dictionary<int, float[]>(), _W = new Dictionary<int, float[]>();
        float[] Lens(FishSpecies s) { float[] v; if (!_L.TryGetValue(s.Row, out v)) { v = new float[s.Ages]; for (int a = 0; a < v.Length; a++) v[a] = s.LengthAt(a + 0.5f); _L[s.Row] = v; } return v; }
        float[] Wts(FishSpecies s) { float[] v; if (!_W.TryGetValue(s.Row, out v)) { var L = Lens(s); v = new float[L.Length]; for (int a = 0; a < v.Length; a++) v[a] = s.WeightKg(L[a]); _W[s.Row] = v; } return v; }
        readonly Dictionary<int, double> _bpr = new Dictionary<int, double>();
        double Bpr(FishSpecies s) { double v; if (!_bpr.TryGetValue(s.Row, out v)) { var W = Wts(s); for (int a = 0; a < W.Length; a++) v += Math.Exp(-s.M * a) * W[a]; _bpr[s.Row] = v = Math.Max(1e-9, v); } return v; }
        public double BiomassKg(int row, double[] n) { var w = Wts(Get(row)); double kg = 0; for (int a = 0; a < n.Length; a++) kg += n[a] * w[a]; return kg; }

        /// <summary>Advance one patch by dt days (dt at most 5); the calendar moves in Tick.</summary>
        public void Step(FishPatch p, double dt)
        {
            int month = (int)((p.Day % 365.0) / 365.0 * 12) % 12; double yr = dt / 365.0;
            var rows = p.Pop.Keys.ToList();
            // prey classes sorted by length, with running sums of biomass and of preferred biomass, so a predator's length window is two
            // binary searches; the eaten share per prey class accumulates through a difference array (no class-by-class pairing)
            var cls = new List<(float L, int r, int a, double kg)>();
            foreach (int r in rows) { var s = Get(r); var n = p.Pop[r]; var L = Lens(s); var W = Wts(s); for (int a = 0; a < n.Length; a++) if (n[a] > 1e-6) cls.Add((L[a], r, a, n[a] * W[a])); }
            cls.Sort((x, y) => x.L.CompareTo(y.L));
            int N = cls.Count; var keys = new float[N]; var cum = new double[N + 1];
            var cum2 = new double[N + 1];                                          // running sum of biomass squared: prey switching
            for (int i = 0; i < N; i++) { keys[i] = cls[i].L; cum[i + 1] = cum[i] + cls[i].kg; cum2[i + 1] = cum2[i] + cls[i].kg * cls[i].kg; }
            var coef = new double[N + 1];                                          // difference array of "fraction of this class's biomass eaten"
            // the fish we do not model: we keep 298 of about 35,000 fish species (FishBase). They are one shared pool of forage fish per
            // patch, eaten by every fish-eater and growing back logistically (r = 1 per year, GAME CHOICE near the natural mortality of small
            // forage fish in our own table). Its ceiling = BgFactor x the fish-eaters' combined capacity (GAME CHOICE 3, one trophic step
            // below them would be 10 x; part of that is our modelled prey). So predators compete for food, a predator boom thins the pool,
            // and a fish-eater that runs short starves (v3: a fixed, endless background fed every predator fully and removing them changed
            // nothing for their prey; v2 without it: rare deep-sea prey were eaten out, Tests/FishEcoSim).
            var bgReq = new Dictionary<int, double>(); double bgReqAll = 0;
            var gotM = new Dictionary<int, double>(); var needP = new Dictionary<int, double>();
            foreach (int pr in rows)
            {
                var P = Get(pr); if (P.DietFish <= 0.01f) { p.Fed[pr] = 1; continue; }
                var np = p.Pop[pr]; var Lp = Lens(P); var Wp = Wts(P); double need = 0, got = 0, req = 0;
                double predKg = 0; for (int a = 0; a < np.Length; a++) predKg += np[a] * Wp[a];
                for (int a = 0; a < np.Length; a++)
                {
                    if (np[a] < 1e-6) continue;
                    double demandKg = np[a] * Wp[a] * Ration * dt * P.DietFish; need += demandKg;
                    int i0 = Lower(keys, Lp[a] / P.PpMax), i1 = Lower(keys, Lp[a] / P.PpMin * 1.0001f);
                    double avail = cum[i1] - cum[i0];                              // (its own species in the window is eaten too: cannibalism happens in nature)
                    double total = avail + p.BgKg;
                    // Holling (1959) type III response on the predator species' whole biomass: half rate when the food it can reach weighs as
                    // much as the predator population (GAME CHOICE); less food, much less eaten, so rare prey find refuge
                    double X = total / Math.Max(1e-9, predKg); double eat = demandKg * X * X / (1 + X * X);
                    req += eat * p.BgKg / Math.Max(1e-12, total);
                    if (avail <= 0) continue;
                    double take = Math.Min(eat * avail / total, avail * 0.5);      // GAME CHOICE: at most half the reachable prey a step
                    // prey switching (Murdoch 1969): each prey class gives in proportion to its biomass SQUARED, so predators turn to what is
                    // plentiful and a rare species is left alone (v2 took from every class pro rata: rare deep-sea species were eaten out)
                    double s2 = cum2[i1] - cum2[i0]; if (s2 <= 0) continue;
                    coef[i0] += take / s2; coef[i1] -= take / s2; got += take;
                }
                bgReq[pr] = req; bgReqAll += req; gotM[pr] = got; needP[pr] = need;
            }
            double bgK = bgReqAll > 0 ? Math.Min(1.0, p.BgKg * 0.5 / bgReqAll) : 0;   // at most half the pool in one step
            foreach (var kv in bgReq) p.Fed[kv.Key] = needP[kv.Key] > 0 ? Math.Min(1, (gotM[kv.Key] + kv.Value * bgK) / needP[kv.Key]) : 1;
            p.BgKg = Math.Max(0, p.BgKg - bgReqAll * bgK);
            p.BgKg += 1.0 * p.BgKg * (1 - p.BgKg / Math.Max(1e-9, p.BgCap)) * yr + p.BgCap * 1e-4 * yr;   // logistic regrowth (+ a trickle from outside)
            var eatenN = rows.ToDictionary(r => r, r => new double[p.Pop[r].Length]);
            double run = 0;
            for (int i = 0; i < N; i++) { run += coef[i]; if (run <= 0) continue; var c = cls[i]; eatenN[c.r][c.a] += Math.Min(0.9, run * c.kg) * c.kg / Wts(Get(c.r))[c.a]; }
            foreach (int r in rows)
            {
                var s = Get(r); var n = p.Pop[r]; double fed = p.Fed.TryGetValue(r, out var fv) ? fv : 1;
                double mOther = s.M * OtherShare + (1 - fed) * s.M;                 // starving predators die faster
                double surv = Math.Exp(-mOther * yr);
                for (int a = 0; a < n.Length; a++) n[a] = Math.Max(0, n[a] * surv - eatenN[r][a]);
                // spawning: eggs over the spawning months, recruits capped by the capacity left (Beverton-Holt)
                int months = 0; for (int m = 0; m < 12; m++) if (s.SpawnMonth[m]) months++;
                if (months == 0 || !s.SpawnMonth[month]) continue;
                // mature: at the age at first maturity (FishBase tm) or the length (Lm), whichever comes first (v1 used length only; species
                // whose last age class stays under Lm, e.g. Pagothenia, Somniosus, never spawned)
                var L = Lens(s); double eggs = 0; for (int a = 0; a < n.Length; a++) if (L[a] >= s.Lm || a + 0.5f >= s.Tm) eggs += n[a] / 2 * s.Fecundity * Math.Pow(L[a] / s.Linf, 3);
                eggs *= dt / (months * 30.4);
                float u = p.Suit.TryGetValue(r, out var uv) ? uv : 0; double cap = CapacityKg(s, p, u), now = BiomassKg(r, n);
                // ceiling: the yearly recruits that, through the life table e^(-M a), fill the capacity at equilibrium (cap / biomass per
                // recruit), lowered as the stock nears capacity. (v1 used the free capacity / age-0 weight: recruits then grew 100x heavier
                // and the stock ran to 10x capacity in 2 years, Tests/FishEcoSim.)
                double rmax = cap / Bpr(s) * Math.Max(0, 1 - now / Math.Max(1e-9, cap)) * dt / (months * 30.4);
                n[0] += eggs * rmax / (rmax + eggs + 1e-12);                        // Beverton-Holt: few eggs -> nearly all, many -> rmax
            }
        }
        static int Lower(float[] k, float v) { int lo = 0, hi = k.Length; while (lo < hi) { int m = (lo + hi) >> 1; if (k[m] < v) lo = m + 1; else hi = m; } return lo; }
        /// <summary>Advance one cell by dt days on its own clock; on 1 January every fish is a year older.</summary>
        public void Advance(FishPatch p, double dt)
        {
            Step(p, dt);
            bool newYear = (int)(p.Day / 365.0) != (int)((p.Day + dt) / 365.0); p.Day += dt;
            // the last class is a plus group (it keeps its fish; natural mortality thins it): species older than the 40 classes kept
            if (newYear) foreach (var n in p.Pop.Values) { int z = n.Length - 1; if (z > 0) { double plus = n[z] + n[z - 1]; for (int a = z - 1; a > 0; a--) n[a] = n[a - 1]; n[z] = plus; } n[0] = 0; }
        }
        /// <summary>Advance all patches by dt days, then the world calendar.</summary>
        public void Tick(IList<FishPatch> patches, double dt) { foreach (var p in patches) Advance(p, dt); SimDays += dt; }

        // ---- catch-up (v0.19): a cell away from the player waits in the ledger; when it is read again it runs the days it missed in steps
        // of up to CatchStep days (3, measured in Tests/FishLedgerCheck against 1-day steps over 10 years: worst trophic band 0.9 %, deep
        // water; 5-day steps were 17.6 % off in deep water, 2-day 0.4 %). A lag over CatchYears (GAME CHOICE 20 years) skips whole years
        // first, so the calendar stays on its day of the year and the cost stays bounded (20 y = 2434 steps, under 1 s on a worker).
        public double CatchStep = 3, CatchYears = 20; public long Skipped;   // Skipped: days jumped over (probe)
        public int CatchUp(FishPatch p, double toDay, double maxMs = double.MaxValue)
        {
            double lag = toDay - p.Day; int steps = 0;
            if (lag > CatchYears * 365) { double skip = Math.Floor((lag - CatchYears * 365) / 365.0) * 365.0; p.Day += skip; Skipped += (long)skip; }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (p.Day < toDay - 1e-9 && sw.Elapsed.TotalMilliseconds < maxMs) { Advance(p, Math.Min(CatchStep, toDay - p.Day)); steps++; }
            return steps;
        }

        // ---- migration (v0.19) between two neighbouring cells held in memory: each age class from one year up moves toward the same
        // fill (fish per kg of the species' capacity) in both cells, MigrateRate of the difference per day (GAME CHOICE 0.01/day, a
        // half-life near 70 days; no single published rate fits 298 species). Only species both cells suit; numbers are kept (what
        // leaves one cell arrives in the other).
        public double MigrateRate = 0.01;
        public void Migrate(FishPatch a, FishPatch b, double dt)
        {
            double f = Math.Min(0.5, MigrateRate * dt);
            foreach (var kv in a.Pop)
            {
                double[] nb; if (!b.Pop.TryGetValue(kv.Key, out nb)) continue; var s = Get(kv.Key); var na = kv.Value;
                double ca = CapacityKg(s, a, a.Suit[kv.Key]), cb = CapacityKg(s, b, b.Suit[kv.Key]); if (ca <= 0 || cb <= 0) continue;
                int m = Math.Min(na.Length, nb.Length);
                for (int i = 1; i < m; i++)
                {
                    // equal fill: na/ca == nb/cb  ->  target na' = (na+nb) ca/(ca+cb)
                    double flow = f * (na[i] - (na[i] + nb[i]) * ca / (ca + cb));
                    na[i] -= flow; nb[i] += flow;
                }
            }
        }

        // ---- save and load (Game/FishWorld keeps one file per world). Format "HSFISH1": sim days, then per patch its key, description,
        // forage pool and every species' age classes. Suitability, bands and capacity are not saved: Seed recomputes them from the
        // description and the table, then the saved numbers replace the seeded ones (a table change keeps the saved fish it still knows).
        public void Save(BinaryWriter w, IDictionary<long, FishPatch> patches)
        {
            w.Write("HSFISH2"); w.Write(SimDays); w.Write(patches.Count);
            foreach (var kv in patches)
            {
                var p = kv.Value; w.Write(kv.Key); w.Write(p.Habitat ?? ""); w.Write(p.Fresh); w.Write(p.Depth); w.Write(p.TempC); w.Write(p.AreaM2); w.Write(p.BgKg); w.Write(p.Day);
                w.Write(p.Pop.Count);
                foreach (var sp in p.Pop) { w.Write(sp.Key); w.Write(sp.Value.Length); foreach (var n in sp.Value) w.Write(n); }
            }
        }
        public Dictionary<long, FishPatch> Load(BinaryReader r)
        {
            string fmt = r.ReadString(); if (fmt != "HSFISH1" && fmt != "HSFISH2") throw new InvalidDataException("not a HopelessBiosphere fish file");
            SimDays = r.ReadDouble(); int np = r.ReadInt32(); var res = new Dictionary<long, FishPatch>();
            for (int i = 0; i < np; i++)
            {
                long key = r.ReadInt64(); var p = new FishPatch { Habitat = r.ReadString(), Fresh = r.ReadBoolean(), Depth = r.ReadSingle(), TempC = r.ReadSingle(), AreaM2 = r.ReadSingle() };
                double bg = r.ReadDouble(); double day = fmt == "HSFISH2" ? r.ReadDouble() : SimDays; Seed(p); p.BgKg = Math.Min(bg, p.BgCap); p.Day = day;
                int ns = r.ReadInt32();
                for (int j = 0; j < ns; j++)
                {
                    int row = r.ReadInt32(), len = r.ReadInt32(); var n = new double[len]; for (int a = 0; a < len; a++) n[a] = r.ReadDouble();
                    double[] cur; if (p.Pop.TryGetValue(row, out cur)) Array.Copy(n, cur, Math.Min(len, cur.Length));   // only species this place still suits
                }
                res[key] = p;
            }
            return res;
        }
    }
}
