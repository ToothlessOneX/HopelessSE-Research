// EcoWeb (2026-11-01, v0.20): the whole food web of a water cell, from REAL published Ecopath models (Data/eco_templates.csv, built by
// tools/eco_templates.py: Kaloko-Honokohau reef, Floreana rocky reef, Port-Cros Posidonia, North Sea, Azores, Lesser Antilles, Deep
// Western Mediterranean, Barents Sea, Western Antarctic Peninsula, Lake Annecy). Owner (2026-11-01): "the preditors have a food source
// but the herbivoris fish do not ... for this to work we will need all of it to be simulated".
// Equations: Ecosim (Walters, Christensen & Pauly 1997; Christensen & Walters 2004), our own code from the papers (EwE is GPL; not copied).
//   consumer   dB/dt = g * sum(Q eaten) + A(autotrophy, corals) - sum(Q by predators) - M0 * B + migration
//   producer   P = PB0 * B * (1 + H) / (1 + H * B/B0) * fT * fSeason * fN     (H = 1: max P/B twice the base, the EwE default)
//   feeding    Q = K * Q0 * x * y / (K - 1 + y)   x = Bprey/B0prey, y = Bpred/B0pred, K = 2 (EwE default vulnerability):
//              the foraging-arena rate (Walters et al. 1997) in relative form; at the base state it gives exactly the published flows.
//   detritus   in = U * Q (unassimilated, U = 0.2, EwE default) + M0 * B (other deaths); out = eaten + decay; deep sea gets marine snow import
//   nutrients  one pool per cell: producers take it up, respiration and decay give it back; fN = (N / (N + Nk)) / (N0 / (N0 + Nk)), Nk = N0
//              (Michaelis-Menten; N0 = the producers' base biomass: GAME CHOICE, the Ecopath models carry no nutrient pool)
//   temperature producers only: fT = exp(0.0633 (T - Tdesign)) (Eppley 1972); season: daily insolation at the cell's latitude / its mean
// Base state: the published biomasses; M0 and detritus decay are solved from the published flows so the base is a steady state
// (Tests/EcoWebCheck measures it). Our species take their slot's biomass, split by habitat suitability; a slot none of ours can use stays
// as its "other fish" pool, so the web is always complete.
// Memory: links are shared by every cell of a template; a cell holds only its biomasses, weights and its nutrient pool.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace HopelessBiosphere.Core
{
    public sealed class EcoTemplate
    {
        public string Hab, Model, Name; public float TDesign;
        // pools: template groups (fish slots split into "other" + our species)
        public int N; public string[] PoolName; public int[] Kind;            // 0 consumer, 1 producer, 2 detritus, 3 partial producer, 4 fish (other), 5 our species
        public int[] SpeciesRow, Slot;                                       // species row (or -1); slot group index (or -1)
        public double[] Bt, PB, QB, M0, G, U, Auto, PP, Import;   // Import: biomass carried in from outside (Ecopath immigration), g/m2/y at w = 1                     // per pool: template biomass (full slot), rates, efficiency, autotrophy share
        public double[] DecayRate, DetImport; public int[] DetPools; public double[] DetShare;
        public int[] LPred, LPrey; public double[] LQ0;                      // links (predator pool -> prey GROUP), base flow at w = 1
        public int NG; public int[] PoolGroup, GroupStart, GroupPools; public double[] GroupBt;   // groups and their pools
        public double N0, NFix;                                              // nutrient base and constant correction (import/export)
        public Dictionary<int, int> PoolOfSpecies = new Dictionary<int, int>();
        public Dictionary<int, List<int>> SlotPools = new Dictionary<int, List<int>>();   // slot group -> pools in it (other first)
        public int Rebalanced; public List<string> Notes = new List<string>();
    }

    public sealed class EcoCell
    {
        public EcoTemplate T; public float[] B, W; public float Nut; public double Day; public float TempC, Lat, Depth; public bool Fresh; public string Hab;
        public long Planet; public int I, J;
    }

    public sealed class EcoWeb
    {
        public const double K = 2.0, H = 1.0, Ufrac = 0.2, Eppley = 0.0633;
        public readonly Dictionary<string, EcoTemplate> Templates = new Dictionary<string, EcoTemplate>();
        public double SimDays;

        public static EcoWeb Load(TextReader r)
        {
            var web = new EcoWeb(); var ci = CultureInfo.InvariantCulture;
            var groups = new Dictionary<string, List<string[]>>(); var diets = new Dictionary<string, List<string[]>>(); var sp = new Dictionary<string, List<string[]>>(); var head = new Dictionary<string, string[]>();
            string l; while ((l = r.ReadLine()) != null)
            {
                if (l.Length < 2 || l[0] == '#') continue; var c = l.Split(',');
                var d = c[0] == "T" ? null : c[0] == "G" ? groups : c[0] == "D" ? diets : c[0] == "S" ? sp : null;
                if (c[0] == "T") { head[c[1]] = c; groups[c[1]] = new List<string[]>(); diets[c[1]] = new List<string[]>(); sp[c[1]] = new List<string[]>(); }
                else if (d != null) d[c[1]].Add(c);
            }
            foreach (var hab in head.Keys) web.Templates[hab] = Build(head[hab], groups[hab], diets[hab], sp[hab]);
            return web;
        }

        static double P(string s) { double v; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN; }

        static EcoTemplate Build(string[] head, List<string[]> G, List<string[]> D, List<string[]> S)
        {
            var t = new EcoTemplate { Hab = head[1], TDesign = (float)P(head[2]), Model = head[3], Name = head[4] };
            var seqIx = new Dictionary<int, int>(); for (int i = 0; i < G.Count; i++) seqIx[int.Parse(G[i][2])] = i;
            var slotSpecies = new Dictionary<int, List<int>>();
            foreach (var s in S) { int slot = seqIx[int.Parse(s[3])]; List<int> l; if (!slotSpecies.TryGetValue(slot, out l)) slotSpecies[slot] = l = new List<int>(); l.Add(int.Parse(s[2])); }
            // pools
            var name = new List<string>(); var kind = new List<int>(); var row = new List<int>(); var slotOf = new List<int>(); var gOf = new List<int>();
            for (int gi = 0; gi < G.Count; gi++)
            {
                string k = G[gi][3];
                int kd = k == "fish" ? 4 : k == "producer" ? 1 : k == "detritus" ? 2 : k == "producer_part" ? 3 : 0;
                var pools = new List<int>();
                name.Add(G[gi][10]); kind.Add(kd); row.Add(-1); slotOf.Add(kd == 4 ? gi : -1); gOf.Add(gi); pools.Add(name.Count - 1);
                if (kd == 4 && slotSpecies.ContainsKey(gi))
                    foreach (int r in slotSpecies[gi]) { name.Add("species " + r); kind.Add(5); row.Add(r); slotOf.Add(gi); gOf.Add(gi); pools.Add(name.Count - 1); t.PoolOfSpecies[r] = name.Count - 1; }
                if (kd == 4) t.SlotPools[gi] = pools;
            }
            int n = t.N = name.Count; t.PoolName = name.ToArray(); t.Kind = kind.ToArray(); t.SpeciesRow = row.ToArray(); t.Slot = slotOf.ToArray();
            t.Import = new double[n]; t.Bt = new double[n]; t.PB = new double[n]; t.QB = new double[n]; t.M0 = new double[n]; t.G = new double[n]; t.U = new double[n]; t.Auto = new double[n]; t.PP = new double[n];
            for (int i = 0; i < n; i++)
            {
                var g = G[gOf[i]]; t.Bt[i] = Num(P(g[5])); t.PB[i] = Num(P(g[6])); t.QB[i] = Num(P(g[7])); t.PP[i] = Num(P(g[4]));
                t.U[i] = t.Kind[i] == 1 || t.Kind[i] == 2 ? 0 : Ufrac;
            }
            // links at w = 1: Q0 = QB * B * diet (diet shares of the predator group); prey slot expands to every pool in it
            var lp = new List<int>(); var lq = new List<int>(); var lq0 = new List<double>();
            var poolsOfGroup = new Dictionary<int, List<int>>(); for (int i = 0; i < n; i++) { List<int> l; if (!poolsOfGroup.TryGetValue(gOf[i], out l)) poolsOfGroup[gOf[i]] = l = new List<int>(); l.Add(i); }
            // a detritus group with no published biomass (a flow-only pool, e.g. Barents "Dead carcasses") is fed through the main detritus
            int mainDet = -1; for (int gi = 0; gi < G.Count; gi++) if (G[gi][3] == "detritus" && (mainDet < 0 || Num(P(G[gi][5])) > Num(P(G[mainDet][5])))) mainDet = gi;
            foreach (var d in D)
            {
                int pg = seqIx[int.Parse(d[2])]; int qs = int.Parse(d[3]); if (!seqIx.ContainsKey(qs)) continue; int qg = seqIx[qs]; double share = P(d[4]); if (!(share > 0)) continue;
                if (G[qg][3] == "detritus" && !(Num(P(G[qg][5])) > 0) && mainDet >= 0) qg = mainDet;
                foreach (int pi in poolsOfGroup[pg])
                {
                    double q0 = t.QB[pi] * t.Bt[pi] * share; if (!(q0 > 0)) continue;
                    lp.Add(pi); lq.Add(qg); lq0.Add(q0);
                }
            }
            t.NG = G.Count; t.PoolGroup = gOf.ToArray(); t.GroupBt = new double[t.NG]; t.GroupStart = new int[t.NG + 1]; var gp = new List<int>();
            for (int gi = 0; gi < t.NG; gi++) { t.GroupStart[gi] = gp.Count; gp.AddRange(poolsOfGroup[gi]); t.GroupBt[gi] = Num(P(G[gi][5])); }
            t.GroupStart[t.NG] = gp.Count; t.GroupPools = gp.ToArray();
            t.LPred = lp.ToArray(); t.LPrey = lq.ToArray(); t.LQ0 = lq0.ToArray();
            // base balance per pool, at w = 1 for every pool of a group but counting each slot ONCE (its pools share the slot biomass at
            // run time: the weights inside a slot sum to 1, so the flows of one pool at w = 1 are the slot's flows)
            var eatenBy = new double[n]; var eats = new double[n];
            // food of a predator pool: one prey pool per prey GROUP (the pools of a prey slot share its biomass, weights sum to 1)
            for (int k = 0; k < t.LPred.Length; k++) eats[t.LPred[k]] += t.LQ0[k];
            // predation on a prey pool at w = 1: sum over predator GROUPS (one pool per group is enough: all pools of a group carry the same Q0)
            var eatenG = new double[t.NG];
            for (int k = 0; k < t.LPred.Length; k++) { int pi = t.LPred[k]; if (t.Kind[pi] == 5) continue; eatenG[t.LPrey[k]] += t.LQ0[k]; }
            for (int i = 0; i < n; i++) eatenBy[i] = eatenG[t.PoolGroup[i]];      // each pool of a group, at w = 1, is the whole group
            for (int i = 0; i < n; i++)
            {
                double B = t.Bt[i]; if (B <= 0) continue; double P0 = t.PB[i] * B;
                if (t.Kind[i] == 2) continue;
                if (t.Kind[i] == 1)
                {
                    t.M0[i] = Math.Max(0, (P0 - eatenBy[i]) / B);
                    if (eatenBy[i] > P0 * 1.0001) { t.Import[i] = eatenBy[i] - P0; t.Rebalanced++; t.Notes.Add(t.PoolName[i] + " grazed " + (eatenBy[i] / P0).ToString("0.00", CultureInfo.InvariantCulture) + "x its production: the rest carried in"); }
                    continue;
                }
                double auto = t.Kind[i] == 3 ? t.PP[i] * P0 : 0; t.Auto[i] = B > 0 ? auto / B : 0;
                t.G[i] = eats[i] > 0 ? Math.Min(1 - t.U[i], (P0 - auto) / eats[i]) : 0;
                double gain = t.G[i] * eats[i] + auto;
                t.M0[i] = (gain - eatenBy[i]) / B;
                // eaten faster than it grows here: the rest is carried in from outside (Ecopath immigration; e.g. ocean plankton carried onto
                // a reef and eaten by the "wall of mouths", Hamner et al. 1988). Logged per template; Tests/EcoWebCheck lists them.
                if (t.M0[i] < 0) { t.Import[i] = eatenBy[i] - gain; t.M0[i] = 0; t.Rebalanced++; t.Notes.Add(t.PoolName[i] + " eaten " + (eatenBy[i] / Math.Max(1e-12, gain)).ToString("0.00", CultureInfo.InvariantCulture) + "x its production: the rest carried in"); }
            }
            // detritus: inflow (unassimilated food + other deaths) shared by the detritus pools in proportion to their biomass
            t.DetPools = Enumerable.Range(0, n).Where(i => t.Kind[i] == 2).ToArray(); double detB = t.DetPools.Sum(i => t.Bt[i]);
            t.DetShare = t.DetPools.Select(i => detB > 0 ? t.Bt[i] / detB : 1.0 / t.DetPools.Length).ToArray();
            double inflow = 0; for (int i = 0; i < n; i++) if (t.Kind[i] != 2 && !(t.Kind[i] == 5)) inflow += t.U[i] * eats[i] + t.M0[i] * t.Bt[i];
            t.DecayRate = new double[n]; t.DetImport = new double[n];
            for (int k = 0; k < t.DetPools.Length; k++)
            {
                int d = t.DetPools[k]; double inD = inflow * t.DetShare[k], outD = eatenBy[d];
                if (t.Bt[d] <= 0) continue;
                if (inD >= outD) t.DecayRate[d] = (inD - outD) / t.Bt[d]; else t.DetImport[d] = outD - inD;      // e.g. marine snow from above
            }
            // nutrients: N0 = producers' base biomass (GAME CHOICE); NFix balances the base exactly (imports and exports the model leaves out)
            double prodB = 0, uptake = 0, release = 0;
            for (int i = 0; i < n; i++)
            {
                if (t.Kind[i] == 5) continue;
                if (t.Kind[i] == 1) { prodB += t.Bt[i]; uptake += t.PB[i] * t.Bt[i]; }
                else if (t.Kind[i] == 2) release += t.DecayRate[i] * t.Bt[i];
                else { double resp = (1 - t.U[i]) * eats[i] - t.G[i] * eats[i]; release += Math.Max(0, resp); if (t.Kind[i] == 3) uptake += t.Auto[i] * t.Bt[i]; }
            }
            t.N0 = Math.Max(Math.Max(1e-6, prodB), uptake * 30 / 365.0); t.NFix = uptake - release;   // GAME CHOICE: at least 30 days of uptake (deep sea: tiny producer biomass)
            return t;
        }
        static double Num(double v) => double.IsNaN(v) || v < 0 ? 0 : v;

        /// <summary>A new cell at its base state. suit(row) = habitat suitability of our species in this cell (0..1).</summary>
        public EcoCell NewCell(EcoTemplate t, Func<int, float> suit, float tempC, float lat)
        {
            var c = new EcoCell { T = t, B = new float[t.N], W = new float[t.N], TempC = tempC, Lat = lat, Day = SimDays, Nut = (float)t.N0 };
            for (int i = 0; i < t.N; i++) c.W[i] = t.Bt[i] > 0 ? 1 : 0;   // a group with no published biomass is not in the web
            foreach (var kv in t.SlotPools)
            {
                var pools = kv.Value; double sum = 0; var s = new float[pools.Count];
                if (t.Bt[pools[0]] <= 0) continue;
                for (int k = 1; k < pools.Count; k++) { s[k] = Math.Max(0, suit(t.SpeciesRow[pools[k]])); sum += s[k]; }
                if (sum > 0) { c.W[pools[0]] = 0; for (int k = 1; k < pools.Count; k++) c.W[pools[k]] = (float)(s[k] / sum); }
                else { c.W[pools[0]] = 1; for (int k = 1; k < pools.Count; k++) c.W[pools[k]] = 0; }
            }
            for (int i = 0; i < t.N; i++) c.B[i] = (float)(t.Bt[i] * c.W[i]);
            return c;
        }

        /// <summary>Daily top-of-atmosphere insolation relative to its yearly mean at this latitude (standard solar geometry; 0 in polar night).</summary>
        public static double Season(double latDeg, double dayOfYear)
        {
            double phi = latDeg * Math.PI / 180, decl = 23.44 * Math.PI / 180 * Math.Sin(2 * Math.PI * (dayOfYear - 80) / 365.0);
            Func<double, double> Q = dl => { double x = -Math.Tan(phi) * Math.Tan(dl); double h0 = x >= 1 ? 0 : x <= -1 ? Math.PI : Math.Acos(x); return h0 * Math.Sin(phi) * Math.Sin(dl) + Math.Cos(phi) * Math.Cos(dl) * Math.Sin(h0); };
            double mean = 0; for (int d = 0; d < 365; d += 5) mean += Q(23.44 * Math.PI / 180 * Math.Sin(2 * Math.PI * (d - 80) / 365.0)); mean /= 73;
            return mean > 1e-9 ? Q(decl) / mean : 0;
        }

        // scratch per thread
        [ThreadStatic] static double[] _gain, _loss, _gB, _gLoss;

        [ThreadStatic] static float[] _b0; [ThreadStatic] static double[] _l1;
        /// <summary>Advance one cell by dt days: midpoint (second order) with the semi-implicit update, which stays positive and stable at
        /// any step. Measured in Tests/EcoWebCheck against 0.05-day steps (first-order 1-day steps were 11.7 % off in fast zooplankton).</summary>
        public void Step(EcoCell c, double dt, bool environment = true)
        {
            int n = c.T.N; if (_b0 == null || _b0.Length < n) { _b0 = new float[Math.Max(n, 256)]; }
            Array.Copy(c.B, _b0, n); float n0 = c.Nut; double day0 = c.Day;
            double nIn, nOut; Rates(c, environment); Apply(c, _b0, n0, dt * 0.5, out nIn, out nOut);       // half step
            Rates(c, environment, day0 + dt * 0.5);                                                       // rates at the midpoint
            Apply(c, _b0, n0, dt, out nIn, out nOut, true);                                               // full step from the start
            c.Day = day0 + dt;
            // v0.22.0 probe: a bad value (NaN, infinite, negative) would spread through the web and empty it without a word; it is put
            // back to the value before the step and counted (Game/Probe reports Steps, Repairs, RepairedCells)
            int bad = 0; for (int i = 0; i < n; i++) { float b = c.B[i]; if (float.IsNaN(b) || float.IsInfinity(b) || b < 0) { float b0 = _b0[i]; c.B[i] = float.IsNaN(b0) || float.IsInfinity(b0) || b0 < 0 ? 0f : b0; bad++; } }
            if (float.IsNaN(c.Nut) || float.IsInfinity(c.Nut) || c.Nut < 0) { c.Nut = n0; bad++; }
            System.Threading.Interlocked.Increment(ref Steps);
            if (bad > 0) { System.Threading.Interlocked.Add(ref Repairs, bad); System.Threading.Interlocked.Increment(ref RepairedCells); }
        }
        public static long Steps, Repairs, RepairedCells;
        [ThreadStatic] static double _nIn, _nOut;
        void Rates(EcoCell c, bool environment, double day = double.NaN)
        {
            var t = c.T; int n = t.N; if (double.IsNaN(day)) day = c.Day;
            if (_gain == null || _gain.Length < n) { _gain = new double[Math.Max(n, 256)]; _loss = new double[_gain.Length]; _gB = new double[_gain.Length]; _gLoss = new double[_gain.Length]; }
            var gain = _gain; var loss = _loss; var gB = _gB; var gLoss = _gLoss; Array.Clear(gain, 0, n); Array.Clear(loss, 0, n); Array.Clear(gLoss, 0, t.NG);
            for (int g = 0; g < t.NG; g++) { double sB = 0; for (int k = t.GroupStart[g]; k < t.GroupStart[g + 1]; k++) sB += c.B[t.GroupPools[k]]; gB[g] = sB; }
            double fEnv = 1;
            if (environment) fEnv = Math.Exp(Eppley * (c.TempC - t.TDesign)) * SeasonCached(c.Lat, day % 365.0);
            double fN = (c.Nut / (c.Nut + t.N0)) / 0.5;
            double detIn = 0, uptake = 0, release = 0;
            // feeding
            for (int k = 0; k < t.LPred.Length; k++)
            {
                int p = t.LPred[k], g = t.LPrey[k]; float wp = c.W[p]; if (wp <= 0) continue; double Bq = gB[g]; if (Bq <= 0) continue;
                // predation on a prey group depends on its total (Q is linear in x, and the weights of a slot's pools sum to 1)
                double y = c.B[p] / (t.Bt[p] * wp), x = Bq / t.GroupBt[g];
                double Q = K * t.LQ0[k] * wp * x * y / (K - 1 + y);
                gain[p] += t.G[p] * Q; gLoss[g] += Q;
                detIn += t.U[p] * Q; release += Math.Max(0, (1 - t.U[p] - t.G[p]) * Q);
            }
            for (int g = 0; g < t.NG; g++) if (gLoss[g] > 0 && gB[g] > 0) { double r = gLoss[g] / gB[g]; for (int k = t.GroupStart[g]; k < t.GroupStart[g + 1]; k++) { int q = t.GroupPools[k]; loss[q] += r * c.B[q]; } }
            for (int i = 0; i < n; i++)
            {
                double B = c.B[i]; if (c.W[i] <= 0) continue;
                switch (t.Kind[i])
                {
                    case 1:
                        { double B0 = t.Bt[i] * c.W[i]; double x = B / B0; double Pr = t.PB[i] * B * (1 + H) / (1 + H * x) * fEnv * fN; gain[i] += Pr; uptake += Pr; break; }
                    case 2:
                        { gain[i] += t.DetImport[i] * c.W[i]; double dec = t.DecayRate[i] * B; loss[i] += dec; release += dec; break; }
                    case 3:
                        { double a = t.Auto[i] * B * fEnv * fN; gain[i] += a; uptake += a; break; }
                }
                if (t.Kind[i] != 2) { double m = t.M0[i] * B; loss[i] += m; detIn += m; }
                gain[i] += t.Import[i] * c.W[i];
            }
            for (int k = 0; k < t.DetPools.Length; k++) gain[t.DetPools[k]] += detIn * t.DetShare[k];
            if (_l1 == null || _l1.Length < n) _l1 = new double[Math.Max(n, 256)];
            for (int i = 0; i < n; i++) _l1[i] = loss[i] / Math.Max(c.B[i], 1e-12);                     // per-biomass loss rate at this state
            _nIn = release + Math.Max(0, t.NFix); _nOut = (uptake + Math.Max(0, -t.NFix)) / Math.Max(c.Nut, 1e-9);
        }
        void Apply(EcoCell c, float[] from, float nutFrom, double dt, out double nIn, out double nOut, bool final = false)
        {
            var t = c.T; int n = t.N; double yr = dt / 365.0; var gain = _gain;
            for (int i = 0; i < n; i++)
            {
                if (c.W[i] <= 0) { c.B[i] = 0; continue; }
                // exact solution of dB/dt = G - l B with G and l held over the step (positive and stable at any step; with the midpoint
                // rates it is second order: Tests/EcoWebCheck)
                double l = _l1[i], x = l * yr, nb = x > 1e-9 ? from[i] * Math.Exp(-x) + gain[i] / l * (1 - Math.Exp(-x)) : from[i] + yr * gain[i];
                c.B[i] = (float)Math.Max(0, nb);
            }
            nIn = _nIn; nOut = _nOut;
            { double x = _nOut * yr; c.Nut = (float)Math.Max(0, x > 1e-9 ? nutFrom * Math.Exp(-x) + _nIn / _nOut * (1 - Math.Exp(-x)) : nutFrom + yr * _nIn); }   // semi-implicit like the groups (the pool can be small against a day of uptake)
        }
        // insolation factor per (latitude, day) is the same for every cell on a latitude band: cache it (1/10 degree, whole days)
        static readonly System.Collections.Concurrent.ConcurrentDictionary<long, double> _season = new System.Collections.Concurrent.ConcurrentDictionary<long, double>();
        public static double SeasonCached(double lat, double day) { long k = ((long)Math.Round(lat * 10) << 16) | (long)day; return _season.GetOrAdd(k, _ => Season(lat, Math.Floor(day) + 0.5)); }

        /// <summary>Fish of our species move between two neighbouring cells toward the same fill (B / base B), rate per day (GAME CHOICE).</summary>
        public static void Migrate(EcoCell a, EcoCell b, double dt, double ratePerDay)
        {
            double f = Math.Min(0.5, ratePerDay * dt);
            foreach (var kv in a.T.PoolOfSpecies)
            {
                int pb; if (!b.T.PoolOfSpecies.TryGetValue(kv.Key, out pb)) continue; int pa = kv.Value;
                double ba0 = a.T.Bt[pa] * a.W[pa], bb0 = b.T.Bt[pb] * b.W[pb]; if (ba0 <= 0 || bb0 <= 0) continue;
                double flow = f * (a.B[pa] * bb0 - b.B[pb] * ba0) / (ba0 + bb0);
                a.B[pa] -= (float)flow; b.B[pb] += (float)flow;
            }
        }

        /// <summary>Biomass (g/m2) of one of our species in the cell (0 if absent).</summary>
        public static double SpeciesB(EcoCell c, int row) { int p; return c.T.PoolOfSpecies.TryGetValue(row, out p) ? c.B[p] : 0; }
    }
}
