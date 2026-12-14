// CosmosCaves.cs (2026-11-07). HOPELESS COSMOS: CAVES MADE BY THE PROCESSES THAT MAKE REAL CAVES. Game-free; one source with the plugin.
// Overlord 2026-11-07: "a hole in the ground may be the definition of a cave, but it is not realistic until we apply the factors that create the
// details" ... "we wont be able to use the placement from caverns because it was pretty random, but you should be able to pick correct placement
// of caverns by tying them to the real cave forming process like we used for everything else".
//
// WHERE (the planet's own plan decides):
//   SOLUTION CAVES (karst). Only in soluble rock: carbonate rock crops out on 15.2 % of Earth's ice-free land (Goldscheider et al. 2020,
//     Hydrogeology Journal 28, "Global distribution of carbonate rocks and karst water resources"). Carbonates are sedimentary platform rock,
//     so the carbonate country is chosen on the continents away from the high mountain cores (GAME CHOICE weighting: lowlands to 1,500 m).
//     Water sinks into the karst and drains UNDERGROUND to a spring at the local base level -- a river, a lake or the sea (or the contact
//     where the karst ends). The passages follow the plan's own drainage toward that spring and form a BRANCHWORK tree: tributaries join a
//     trunk that grows downstream (Palmer 1991, GSA Bulletin 103, "Origin and morphology of limestone caves": branchwork is the most common
//     pattern). A passage exists where the recharge gathered from upstream karst passes QK_MIN; its size grows with that recharge.
//     The WATER TABLE is a subdued replica of the topography (Toth 1963, JGR 68): over a spring at level Ls it stands at Ls + K_WT (ground - Ls).
//     Phreatic tubes form just under it (round, a little wider than tall, along the beds); where the water first sinks, a VADOSE canyon (tall,
//     narrow) runs down from a shaft at the sink to the tube -- where they meet, the keyhole section of real caves.
//   LAVA TUBES. On the volcanic island arcs the plates made (land on oceanic crust): from the high ground down the slope, roofs a few metres
//     thick, flat floors of solidified lava, SKYLIGHTS where the roof fell in (Greeley 1971; Kempe 2019, "Volcanic rock caves", Encyclopedia of
//     Caves: tubes 1-30 m across, roofs ~1-10 m).
//   SEA CAVES. Where the sea meets high rocky ground, waves cut caves at sea level into the cliff (wave erosion acts within a few metres of sea
//     level): tens of metres deep, flat-floored.
// THE DETAIL (Hopeless Caverns' approved look, its numbers and its Beds code, applied to these planned passages):
//   BEDS (Caverns Beds.cs, ported unchanged): beds 0.5-20 m thick with hashed hardness; soft beds wear back into grooves (up to BED_RECESS),
//   hard beds stand as ledges, a hard bed over a tube makes its flat roof. ROUGH walls (two noise octaves). FLAT FLOORS with BREAKDOWN rubble
//   piles up to 2.9 m (Caverns RubbleTopM, measured from its approved look) in large passages. SPELEOTHEMS (stalactites from the roof,
//   stalagmites under them, up to 4 m: Caverns SpeleothemLength) where dripping water is: karst passages in a wet, unfrozen climate.
using System; using System.Collections.Generic; using System.Linq; using VRageMath;

sealed class CosmosCaves
{
    public enum Kind : byte { Tube, Canyon, Shaft, Lava, Skylight, Sea, River, Room }
    public sealed class Passage { public Vector3D A, B; public double Ra, Rb; public Kind K; public float Wet; public bool Mouth; public int Tree; public bool River; public double H; }
    public sealed class Room { public Vector3D C, Up, Ax; public double L, W, H, Roof; public bool Route; public double RouteM; public int Tree; }
    public readonly List<Room> Rooms = new List<Room>(); public int RiverSinks; public List<double> RiverSinkQ = new List<double>();
    public readonly List<Passage> List = new List<Passage>();
    readonly Dictionary<long, Passage[]> _grid = new Dictionary<long, Passage[]>();
    public double CR; public int Seed, ArcCells; public double KarstShare, PassageKm; public int Trees, Springs, Sinks, LavaTubes, Skylights, SeaCaves, Junctions;
    public List<Vector3D> SpringPts = new List<Vector3D>(), SinkPts = new List<Vector3D>(), SkylightPts = new List<Vector3D>(), SeaMouthPts = new List<Vector3D>();
    public bool[] Karst;
    public const double CARBONATE_SHARE = 0.152, K_WT = 0.10, INFILTRATION = 0.5, QK_MIN = 0.0008, ROOF_MIN = 8, CELL = 128;
    public const double SHIP_M = 20, ROOF_PER_SPAN = 0.5;
    // PASSAGE SIZE (2026-11-09; was 2.5-12 m by the place in the tree). Once a passage has broken through, its walls retreat at a nearly
    // constant rate set by the water's chemistry, "typically about 0.01-0.1 cm/yr ... nearly unaffected by further increase in discharge"
    // (Palmer 1991, GSA Bulletin 103), so its size is 2 x rate x the time the water table stayed at its level -- not the size of its river.
    // RATE: the water's CO2 sets it; soil CO2 from actual evapotranspiration, log PCO2 = -3.47 + 2.09 (1 - e^(-0.00172 AET)) (Brook, Folkoff &
    // Box 1983), AET ~ min(rain, PET); the rate 0.1 cm/yr at the tropical PCO2 (AET 1500 mm) and down as PCO2^(1/3) (calcite's saturation
    // grows as the cube root of PCO2), never under 0.01 cm/yr; frozen ground 0.01. TIME at the level: lognormal, median T_MED, spread T_SIG
    // (GAME CHOICE inside Palmer's "10^4 - 10^5 yr to reach traversable size"): most passages stay small, a few in warm wet karst grow huge,
    // as on Earth (Mulu, Son Doong, Gebihe). Capped at the largest measured passage (Deer Cave 174 m wide).
    public const double S_MAX = 0.001, S_MIN = 0.0001, T_MED = 1.0e4, T_SIG = 1.0;
    public static double RateM(PlanClimate cl, int c)
    {
        if (cl.MeanC[c] <= 0) return S_MIN;
        double aet = 1000 * Math.Min(cl.RainM[c], cl.PetM[c]); Func<double, double> pco2 = a => Math.Pow(10, -3.47 + 2.09 * (1 - Math.Exp(-0.00172 * a)));
        return MathHelper.Clamp(S_MAX * Math.Pow(pco2(aet) / pco2(1500), 1.0 / 3), S_MIN, S_MAX);
    }
    // RIVER CAVES. Where a surface river from non-karst ground flows onto the karst it sinks (an ALLOGENIC river) and runs underground to its
    // spring (the Reka at Skocjan: an underground canyon 10-60 m wide, up to 146 m high, 2.6 km long -- Skocjan Caves Park). Width by the rule
    // above; HEIGHT RIVER_H_K x the width, between Son Doong's 1.33 (~150 x 200 m) and Skocjan's ~2 (GAME CHOICE 1.6), at most 200 m.
    public const double RIVER_H_K = 1.6, RIVER_W_MIN = 8, RIVER_W_MAX = 174, RIVER_H_MAX = 200;
    // ROOMS (breakdown chambers). Big chambers grow where large passages carry rivers and the roof breaks down over long times (Trebiciano,
    // Lindner hall: 130 x 80 m, span 60 m, over a river; EGU 2008). Sizes from the table of the largest measured chambers (showcaves.com:
    // Miao Room 824 x 336 x 177 m, Sarawak 641 x 429 x 113, Majlis al Jinn 320 x 225 x 120, La Verna 255 x 245 x 199, Martel 300 x 120 x 146
    // over a 10-60 m canyon): room width = the passage's width x lognormal (median ROOM_W_K, Martel 120 / 35), length / width median 1.6,
    // height / width median 0.67 (the table's medians), each capped at the table's largest (824, 429, 199 m). GAME CHOICE: the chance of a room
    // at a river-cave node or a junction of big karst tubes ROOM_P, at a junction of two underground rivers ROOM_PJ; the roof keeps rock >= ROOF_PER_SPAN x the span over it.
    public const double ROOM_W_K = 3.4, ROOM_P = 0.15, ROOM_PJ = 0.6, ROOM_L_MAX = 824, ROOM_W_MAX = 429, ROOM_H_MAX = 199;
    public const double BED_RECESS = 0.8, RUBBLE_TOP = 2.9, SPELEO_LEN = 4.0, SPELEO_SPACING = 2.5;

    static double Smooth(double a, double b, double x) { double t = MathHelper.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }

    public static CosmosCaves Plan(CosmosPlanet P, int seed)
    {
        var cv = new CosmosCaves { Seed = seed, CR = P.R }; var G = P.G; int C = G.Count; var nz = new Noise3(seed * 7 + 41); var rnd = new Random(seed * 101 + 17);
        Func<Vector3D, double> ground = d => { double w; int k; return P.Surface(d, 1, out w, out k); };
        // ---- 1. carbonate country: a smooth field on dry land, cut at 15.2 % of the land, weighted to lowland continents
        var land = new List<int>(); double landA = 0; for (int c = 0; c < C; c++) if (P.Kind[c] != 1 && P.Plan.Elev[c] >= -50) { land.Add(c); landA += G.Area[c]; }
        var f = new double[C];
        foreach (var c in land) { var d = G.Dir[c]; double e = P.H[c]; f[c] = 0.5 * Fbm(nz, d * 4, 4) + 0.5 * Smooth(-100, 200, e) * (1 - Smooth(1500, 3000, e)) * (P.Plan.Cont[c] >= 0.5 ? 1 : 0.2); }
        var sorted = new List<int>(land); sorted.Sort((a, b) => f[b].CompareTo(f[a]));
        cv.Karst = new bool[C]; double acc = 0;
        foreach (var c in sorted) { if (acc >= CARBONATE_SHARE * landA) break; cv.Karst[c] = true; acc += G.Area[c]; }
        cv.KarstShare = acc / landA;
        // ---- 2. karst drainage: each karst land cell drains (the plan's Down) to its spring; recharge gathers downstream
        var down = P.Rivers.Down; var order = P.Rivers.Order; var qk = new double[C];
        for (int c = 0; c < C; c++) if (cv.Karst[c] && P.Kind[c] == 0) qk[c] = INFILTRATION * P.Climate.RunoffM[c] * G.Area[c] / 3.15576e7;   // m3/s
        var upCells = new double[C]; for (int c = 0; c < C; c++) if (cv.Karst[c] && P.Kind[c] == 0) upCells[c] = 0;
        for (int k = order.Length - 1; k >= 0; k--) { int c = order[k], d = down[c]; if (d >= 0 && cv.Karst[c] && P.Kind[c] == 0 && cv.Karst[d] && P.Kind[d] == 0) { qk[d] += qk[c]; upCells[d] += upCells[c] + 1; } }
        // the spring of each karst cell: follow Down while karst dry land
        var spring = new int[C]; var outlet = new int[C]; for (int c = 0; c < C; c++) { spring[c] = -1; outlet[c] = -1; }
        foreach (var c0 in land)
        {
            if (!cv.Karst[c0] || P.Kind[c0] != 0 || spring[c0] >= 0) continue;
            var path = new List<int>(); int c = c0;
            while (c >= 0 && cv.Karst[c] && P.Kind[c] == 0 && spring[c] < 0 && path.Count < 4000) { path.Add(c); c = down[c]; }
            int s = c >= 0 && spring[c] >= 0 ? spring[c] : path[path.Count - 1], o = c >= 0 && spring[c] >= 0 ? outlet[c] : c;
            foreach (var x in path) { spring[x] = s; outlet[x] = o; }
        }
        // the water table over each karst cell (Toth 1963): Ls + K_WT (ground - Ls); the spring level is the water there (river, lake, sea) or the contact's ground
        Func<int, double> springLevel = s => { int o = outlet[s]; if (o < 0) return Math.Max(0, P.H[s] - 30); if (P.Kind[o] == 1) return 0; if (P.Kind[o] == 2 || P.Kind[o] == 4) return P.Fill[o]; return Math.Min(P.H[s], P.H[o]); };
        var wt = new double[C]; var centreZ = new double[C]; var rad = new double[C];
        // each system (spring) its time at the level, and its biggest place (the most karst cells upstream)
        var tOf = new Dictionary<int, double>(); var upMax = new Dictionary<int, double>(); var rt = new Random(seed * 173 + 3);
        foreach (var c in land) { if (!cv.Karst[c] || P.Kind[c] != 0 || qk[c] < QK_MIN) continue; int s = spring[c]; double m; upMax[s] = upMax.TryGetValue(s, out m) ? Math.Max(m, upCells[c]) : upCells[c]; }
        foreach (var s in upMax.Keys.OrderBy(x => x)) tOf[s] = T_MED * Math.Exp(T_SIG * Gauss(rt));
        foreach (var c in land)
        {
            if (!cv.Karst[c] || P.Kind[c] != 0 || qk[c] < QK_MIN) continue;
            int s = spring[c]; double Ls = springLevel(s), gnd = P.H[c]; wt[c] = Ls + K_WT * Math.Max(0, gnd - Ls);
            // the trunk (at the spring) 2 x rate x time wide; tributaries smaller by their place in the tree (fewer cells upstream), at least 2.5 m
            double wTrunk = Math.Min(RIVER_W_MAX, 2 * RateM(P.Climate, s) * tOf[s]), place = Math.Log(1 + upCells[c]) / Math.Log(2 + upMax[s]);
            double r = Math.Max(2.5, wTrunk / 2.5 * (0.3 + 0.7 * place));
            Func<double, double> cz = rr0 => Math.Min(wt[c] - 0.5 * rr0, gnd - 0.85 * rr0 - Math.Max(ROOF_MIN, ROOF_PER_SPAN * 2.5 * rr0));
            while (r > 2.5 && cz(r) < Ls - 2 * r) r = Math.Max(2.5, r * 0.9);   // thin rock over the spring: the passage stays smaller
            rad[c] = r; centreZ[c] = cz(r);
        }
        // ---- 3. the passages: each karst cell over the threshold to its drain cell; heads get a sink shaft and a vadose canyon; the spring an outlet
        var treeOf = new Dictionary<int, int>(); var tmp = new Dictionary<long, List<Passage>>();
        var nIn = new int[C]; foreach (var c in land) if (rad[c] > 0 && down[c] >= 0 && rad[down[c]] > 0) nIn[down[c]]++;
        foreach (var c in land)
        {
            if (rad[c] <= 0) continue; int s = spring[c]; int tree; if (!treeOf.TryGetValue(s, out tree)) { tree = treeOf.Count; treeOf[s] = tree; }
            if (nIn[c] >= 2) cv.Junctions += nIn[c] - 1;
            float wet = (float)(Smooth(0.3, 1.5, P.Climate.RainM[c]) * (P.Climate.MeanC[c] > 0 ? 1 : 0));
            var a = G.Dir[c] * (P.R + centreZ[c]); int d = down[c];
            Vector3D b; double rb;
            if (d >= 0 && rad[d] > 0) { b = G.Dir[d] * (P.R + centreZ[d]); rb = rad[d]; }
            else
            {
                // the spring: out to the water (or the contact) at the spring level, into the valley side
                double Ls = springLevel(s); var dd = d >= 0 ? G.Dir[d] : G.Dir[c];
                b = Breakout(P, ground, G.Dir[c], dd, Ls + 0.4 * rad[c], 0.85 * rad[c]); rb = rad[c]; cv.Springs++; cv.SpringPts.Add(b);
            }
            cv.AddSinuous(tmp, a, b, rad[c], rb, Kind.Tube, wet, tree, rnd);
            if (nIn[c] >= 2 && 2.5 * rad[c] >= 15 && rnd.NextDouble() < ROOM_P) cv.MakeRoom(tmp, a - G.Dir[c] * (0.47 * rad[c]), b - a, 2.5 * rad[c], 1.32 * rad[c], P.H[c], tree, rnd);
            if (nIn[c] == 0)
            {
                // a head: the stream sinks here. A shaft from the ground, then a vadose canyon down to the tube.
                double g0 = ground(G.Dir[c]); var top = G.Dir[c] * (P.R + g0 + 3); var foot = G.Dir[c] * (P.R + Math.Max(centreZ[c] + rad[c], g0 - 25));
                cv.Add(tmp, new Passage { A = top, B = foot, Ra = 0.7 * rad[c] + 1, Rb = 0.7 * rad[c] + 1, K = Kind.Shaft, Wet = wet, Mouth = true, Tree = tree });
                // the vadose canyon runs DOWNSTREAM from the shaft's foot, cutting down to the tube under the next cell (where they meet: the keyhole)
                var cEnd = (d >= 0 && rad[d] > 0) ? G.Dir[d] * (P.R + centreZ[d] + rad[d]) : a;
                cv.Add(tmp, new Passage { A = foot, B = cEnd, Ra = 0.5 * rad[c] + 0.8, Rb = 0.5 * rad[c] + 0.8, K = Kind.Canyon, Wet = wet, Tree = tree });
                cv.Sinks++; cv.SinkPts.Add(G.Dir[c] * (P.R + g0));
            }
        }
        cv.Trees = treeOf.Count;
        // ---- 3b. river caves: a river from non-karst ground onto the karst sinks and runs underground down the plan's drainage to its spring
        var Q = P.Rivers.Q; var riverAt = new Dictionary<int, double[]>();   // cell -> {floor level over R, width, height, tree}
        var rr = new Random(seed * 131 + 7); int riverTree = cv.Trees;
        foreach (var c0 in land)
        {
            if (!cv.Karst[c0] || P.Kind[c0] != 4) continue;
            bool allo = false; for (int k8 = 0; k8 < 8; k8++) { int u = G.Nb[c0 * 8 + k8]; if (u >= 0 && down[u] == c0 && P.Kind[u] == 4 && !cv.Karst[u]) { allo = true; break; } }
            if (!allo) continue;
            // the path underground: karst land or river cells, until the karst ends, the water (sea, lake) or a river cave already made
            var path = new List<int>(); int c = c0, join = -1;
            while (c >= 0 && cv.Karst[c] && (P.Kind[c] == 0 || P.Kind[c] == 4) && path.Count < 4000) { if (riverAt.ContainsKey(c)) { join = c; break; } path.Add(c); c = down[c]; }
            if (path.Count < 2) continue;
            int tree = join >= 0 ? (int)riverAt[join][3] : riverTree++; cv.RiverSinks++; cv.RiverSinkQ.Add(Q[c0]); double tRiver = T_MED * Math.Exp(T_SIG * Gauss(rr));
            // the floor: the river's bed at the sink, falling evenly (by path length) to the spring's level, and always under its roof
            double Ls = join >= 0 ? riverAt[join][0] : (c < 0 ? Math.Max(0, P.H[path[path.Count - 1]] - 30) : P.Kind[c] == 1 ? 0 : (P.Kind[c] == 2 ? P.Fill[c] : Math.Min(P.H[path[path.Count - 1]], P.H[c])));
            var dist = new double[path.Count + 1]; for (int i = 1; i < path.Count; i++) dist[i] = dist[i - 1] + (G.Dir[path[i]] - G.Dir[path[i - 1]]).Length() * P.R;
            dist[path.Count] = dist[path.Count - 1] + (c >= 0 ? (G.Dir[c] - G.Dir[path[path.Count - 1]]).Length() * P.R : 0);
            double top = P.H[c0] - 2, total = Math.Max(1, dist[path.Count]);
            var floors = new double[path.Count]; var ws = new double[path.Count]; var hs = new double[path.Count];
            for (int i = 0; i < path.Count; i++)
            {
                int x = path[i]; double w = MathHelper.Clamp(2 * RateM(P.Climate, x) * tRiver, RIVER_W_MIN, RIVER_W_MAX), h = Math.Min(RIVER_H_MAX, RIVER_H_K * w), roof = Math.Max(ROOF_MIN, ROOF_PER_SPAN * w);
                double lin = top + (Ls - top) * dist[i] / total, fz = i == 0 ? lin : Math.Min(lin, P.H[x] - h - roof);
                if (i > 0 && fz < Ls) { fz = Ls; h = Math.Max(RIVER_W_MIN, Math.Min(h, P.H[x] - roof - fz)); w = Math.Min(w, h / RIVER_H_K * 1.6); }   // a low roof near the spring: the passage is lower
                floors[i] = fz; ws[i] = w; hs[i] = h; riverAt[x] = new double[] { fz, w, h, tree };
            }
            // the passages: the portal at the sink (the river's own bed, open to the sky over it), then cell to cell, then out at the spring
            for (int i = 0; i < path.Count; i++)
            {
                var a = G.Dir[path[i]] * (P.R + floors[i]); Vector3D b; double wb, hb;
                if (i + 1 < path.Count) { b = G.Dir[path[i + 1]] * (P.R + floors[i + 1]); wb = ws[i + 1]; hb = hs[i + 1]; }
                else if (join >= 0) { b = G.Dir[join] * (P.R + riverAt[join][0]); wb = riverAt[join][1]; hb = riverAt[join][2]; }
                else { var dd = c >= 0 ? G.Dir[c] : G.Dir[path[i]]; b = Breakout(P, ground, G.Dir[path[i]], dd, Ls, hs[i]); wb = ws[i]; hb = hs[i]; cv.Springs++; cv.SpringPts.Add(b + Vector3D.Normalize(b) * (0.3 * hb)); }
                cv.AddRiver(tmp, a, b, ws[i] / 2, wb / 2, hs[i], hb, tree, rnd, i == 0);
                // a room here: at a junction (where this river meets one already underground) or by chance at a node
                bool atJoin = i + 1 == path.Count && join >= 0; if (i < 2 && !atJoin) continue;
                if (rr.NextDouble() > (atJoin ? ROOM_PJ : ROOM_P)) continue;
                var at = atJoin ? b : a; int cell = atJoin ? join : path[i]; double pw = atJoin ? Math.Max(ws[i], wb) : ws[i], ph = atJoin ? Math.Max(hs[i], hb) : hs[i];
                cv.MakeRoom(tmp, at, b - a, pw, ph, P.H[cell], tree, rr);
            }
        }
        // ---- 4. lava tubes on the volcanic islands (land on oceanic crust): from the highest arc ground down the slope
        var used = new bool[C];
        var arcs = new List<int>(); foreach (var c in land) if (P.Plan.Cont[c] < 0.5 && (P.Kind[c] == 0 || P.Kind[c] == 4) && P.H[c] > 5) arcs.Add(c);
        cv.ArcCells = arcs.Count;
        arcs.Sort((x, y) => P.H[y].CompareTo(P.H[x]));
        foreach (var c0 in arcs)
        {
            if (used[c0]) continue; int c = c0, n = 0; double r = 3 + 3 * rnd.NextDouble(), roof = 3 + 5 * rnd.NextDouble();
            while (n < 8 && c >= 0 && (P.Kind[c] == 0 || P.Kind[c] == 4) && down[c] >= 0)
            {
                int d = down[c]; used[c] = true; bool toSea = !(P.Kind[d] == 0 || P.Kind[d] == 4);
                var a = G.Dir[c] * (P.R + P.H[c] - roof - r);
                // the flow reaches the sea: the tube runs out at the coast just over the water (lava tubes open at sea cliffs)
                var b = toSea ? Vector3D.Normalize(G.Dir[c] + G.Dir[d]) * (P.R + 1 + r) : G.Dir[d] * (P.R + P.H[d] - roof - r);
                cv.AddSinuous(tmp, a, b, r, r, Kind.Lava, 0, -1, rnd);
                if (rnd.NextDouble() < 0.35) { var sk = Vector3D.Normalize(G.Dir[c] + (toSea ? Vector3D.Zero : G.Dir[d])); double g0 = ground(sk); if (g0 > roof + 2 * r) { cv.Add(tmp, new Passage { A = sk * (P.R + g0 + 2), B = sk * (P.R + g0 - roof - r), Ra = r * 0.8, Rb = r * 0.8, K = Kind.Skylight, Mouth = true, Tree = -1 }); cv.Skylights++; cv.SkylightPts.Add(sk * (P.R + g0)); } }
                n++; if (toSea) break; c = d;
            }
            if (n > 0) cv.LavaTubes++;
            for (int k = 0; k < 8; k++) used[G.Nb[c0 * 8 + k]] = true;
        }
        // ---- 5. sea caves: dry land touching the sea, standing at least 15 m over it
        int coast = 0;
        foreach (var c in land)
        {
            if (P.Kind[c] != 0 || P.H[c] < 15) continue; int sea = -1; for (int k = 0; k < 8; k++) if (P.Kind[G.Nb[c * 8 + k]] == 1) { sea = G.Nb[c * 8 + k]; break; }
            if (sea < 0) continue; coast++; if (rnd.NextDouble() > 0.25) continue;                      // GAME CHOICE: one coast cell in four
            var toSea = Vector3D.Normalize(G.Dir[sea] - G.Dir[c]); var mouthDir = Vector3D.Normalize(G.Dir[c] + (G.Dir[sea] - G.Dir[c]) * 0.6);
            double r = 2 + 4 * rnd.NextDouble(), deep = 20 + 40 * rnd.NextDouble();
            var a = mouthDir * (P.R + 1.0 + 0.6 * r); var b = Vector3D.Normalize(mouthDir - toSea * (deep / P.R)) * (P.R + 1.0 + 0.6 * r);
            cv.Add(tmp, new Passage { A = a, B = b, Ra = r, Rb = r * 0.6, K = Kind.Sea, Mouth = true, Tree = -1 }); cv.SeaCaves++; cv.SeaMouthPts.Add(mouthDir * (P.R + 1));
        }
        foreach (var kv in tmp) cv._grid[kv.Key] = kv.Value.ToArray();
        foreach (var pa in cv.List) cv.PassageKm += (pa.B - pa.A).Length() / 1000;
        return cv;
    }

    void Add(Dictionary<long, List<Passage>> g, Passage p)
    {
        List.Add(p); double pad = Math.Max(Math.Max(p.Ra, p.Rb) * 1.6, p.H * 1.1) + SPELEO_LEN + 3;
        var mn = Vector3D.Min(p.A, p.B) - pad; var mx = Vector3D.Max(p.A, p.B) + pad;
        for (long x = (long)Math.Floor(mn.X / CELL); x <= (long)Math.Floor(mx.X / CELL); x++)
        for (long y = (long)Math.Floor(mn.Y / CELL); y <= (long)Math.Floor(mx.Y / CELL); y++)
        for (long z = (long)Math.Floor(mn.Z / CELL); z <= (long)Math.Floor(mx.Z / CELL); z++)
        { long k = Key(x, y, z); List<Passage> l; if (!g.TryGetValue(k, out l)) g[k] = l = new List<Passage>(); l.Add(p); }
    }
    /// <summary>A plan-cell passage (~368 m) as 4 pieces with sideways bends (passages follow joints and bedding, not straight lines).</summary>
    void AddSinuous(Dictionary<long, List<Passage>> g, Vector3D a, Vector3D b, double ra, double rb, Kind k, float wet, int tree, Random rnd)
    {
        var ab = b - a; double len = ab.Length(); var up = Vector3D.Normalize(a + b); var side = Vector3D.Cross(ab, up); if (side.LengthSquared() < 1e-9) side = Vector3D.CalculatePerpendicularVector(up); side.Normalize();
        var prev = a; int n = len > 60 ? 4 : 1;
        for (int i = 1; i <= n; i++)
        {
            double t = (double)i / n; var q = a + ab * t + (i < n ? side * ((rnd.NextDouble() - 0.5) * 0.3 * len) : Vector3D.Zero);
            Add(g, new Passage { A = prev, B = q, Ra = ra + (rb - ra) * (t - 1.0 / n), Rb = ra + (rb - ra) * t, K = k, Wet = wet, Tree = tree });
            prev = q;
        }
    }
    /// <summary>Where a passage at 'level' (over R; its top 'top' over that) running from cell direction 'a' toward 'b' meets the valley side: the
    /// first point (10 m steps, out to 3 cell spacings past a) where the ground is lower than the passage's top -- the spring's portal. A
    /// spring is where the passage's level meets the surface (base level); none found: the old point between the cells.</summary>
    static Vector3D Breakout(CosmosPlanet P, Func<Vector3D, double> ground, Vector3D a, Vector3D b, double level, double top)
    {
        var t = b - a * Vector3D.Dot(b, a); double tl = t.Length(); if (tl < 1e-9) return Vector3D.Normalize(a + b * 1.2) * (P.R + level); t /= tl;
        double span = 3 * (b - a).Length() * P.R;
        for (double s = 10; s <= span; s += 10) { var d = Vector3D.Normalize(a + t * (s / P.R)); if (ground(d) < level + top - 1) return d * (P.R + level); }
        return Vector3D.Normalize(a + b * 1.2) * (P.R + level);
    }
    /// <summary>A breakdown room with its floor centre at 'at' (planet-centred), its long axis along 'dir' (made level), grown from a passage
    /// pw wide and ph high under ground level gnd (over R); sizes by the chamber table (see ROOM_*), kept under ROOF_PER_SPAN x span of rock.</summary>
    void MakeRoom(Dictionary<long, List<Passage>> g, Vector3D at, Vector3D dir, double pw, double ph, double gnd, int tree, Random r)
    {
        Func<double, double, double> logn = (med, sg) => med * Math.Exp(sg * Gauss(r));
        double fl = at.Length() - CR;
        double W = Math.Min(ROOM_W_MAX, Math.Max(1.2 * pw, pw * logn(ROOM_W_K, 0.45))), L = Math.Min(ROOM_L_MAX, Math.Max(W + 2, W * logn(1.6, 0.4))), H = Math.Min(ROOM_H_MAX, Math.Max(ph, W * logn(0.67, 0.4)));
        Func<double, double> roofOk = ww => gnd - fl - Math.Max(ROOF_MIN, ROOF_PER_SPAN * ww);   // the most height the rock over it allows
        if (roofOk(W) < H) { H = Math.Max(ph, roofOk(W)); while (W > 1.2 * pw && roofOk(W) < H) W *= 0.9; L = Math.Max(W + 2, Math.Min(L, ROOM_L_MAX)); }
        if (W < 1.2 * pw || roofOk(W) < H) return;
        var up = Vector3D.Normalize(at); var ax = dir - up * Vector3D.Dot(dir, up); if (ax.LengthSquared() < 1e-6) ax = Vector3D.CalculatePerpendicularVector(up); ax.Normalize();
        Add(g, new Passage { A = at - ax * (0.5 * (L - W)), B = at + ax * (0.5 * (L - W)), Ra = W / 2, Rb = W / 2, H = H, K = Kind.Room, Tree = tree, River = true });
        Rooms.Add(new Room { C = at + up * (0.5 * H), Up = up, Ax = ax, L = L, W = W, H = H, Roof = gnd - fl - H, Tree = tree });
    }
    /// <summary>A river-cave cell passage as 4 pieces with sideways bends; A and B are the FLOOR's centre (the river's bed), h the height.</summary>
    void AddRiver(Dictionary<long, List<Passage>> g, Vector3D a, Vector3D b, double ra, double rb, double ha, double hb, int tree, Random rnd, bool mouth)
    {
        var ab = b - a; double len = ab.Length(); var up = Vector3D.Normalize(a + b); var side = Vector3D.Cross(ab, up); if (side.LengthSquared() < 1e-9) side = Vector3D.CalculatePerpendicularVector(up); side.Normalize();
        var prev = a; int n = len > 60 ? 4 : 1;
        for (int i = 1; i <= n; i++)
        {
            double t = (double)i / n, t0 = (double)(i - 1) / n; var q = a + ab * t + (i < n ? side * ((rnd.NextDouble() - 0.5) * 0.3 * len) : Vector3D.Zero);
            Add(g, new Passage { A = prev, B = q, Ra = ra + (rb - ra) * t0, Rb = ra + (rb - ra) * t, H = Math.Max(ha + (hb - ha) * t0, ha + (hb - ha) * t), K = Kind.River, Tree = tree, River = true, Mouth = mouth && i == 1 });
            prev = q;
        }
    }
    static double Gauss(Random r) { double u = 1 - r.NextDouble(), v = r.NextDouble(); return Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v); }
    static long Key(long x, long y, long z) { return ((x & 0x1FFFFF) << 42) | ((y & 0x1FFFFF) << 21) | (z & 0x1FFFFF); }
    static double Fbm(Noise3 n, Vector3D p, int oct) { double s = 0, a = 1, norm = 0, f = 1; for (int o = 0; o < oct; o++) { s += a * n.At(p.X * f + o * 7.1, p.Y * f - o * 3.3, p.Z * f + o * 5.9); norm += a; a *= 0.5; f *= 2.03; } return s / norm; }

    /// <summary>Signed distance outside every cave (less than 0: inside a cave). p: planet-centred metres.</summary>
    /// <summary>Any passage within reach of a box (centre-relative metres)? (CosmosBounds' all-rock answer must not hide a cave.)</summary>
    public bool Near(BoundingBoxD b)
    {
        long x0 = (long)Math.Floor(b.Min.X / CELL), x1 = (long)Math.Floor(b.Max.X / CELL), y0 = (long)Math.Floor(b.Min.Y / CELL), y1 = (long)Math.Floor(b.Max.Y / CELL), z0 = (long)Math.Floor(b.Min.Z / CELL), z1 = (long)Math.Floor(b.Max.Z / CELL);
        if ((x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1) > 4096) return true;   // too big to look through: say yes
        for (long z = z0; z <= z1; z++) for (long y = y0; y <= y1; y++) for (long x = x0; x <= x1; x++) if (_grid.ContainsKey(Key(x, y, z))) return true;
        return false;
    }

    public double Sdf(Vector3D p)
    {
        Passage[] list; if (!_grid.TryGetValue(Key((long)Math.Floor(p.X / CELL), (long)Math.Floor(p.Y / CELL), (long)Math.Floor(p.Z / CELL)), out list)) return 1e9;
        double best = 1e9;
        foreach (var q in list) { double d = Shape(q, p); if (d < best) best = d; }
        return best;
    }

    double Shape(Passage q, Vector3D p)
    {
        var ab = q.B - q.A; double L2 = ab.LengthSquared(); if (L2 < 1e-6) return 1e9;
        double t = MathHelper.Clamp(Vector3D.Dot(p - q.A, ab) / L2, 0, 1); var c = q.A + ab * t; double r = q.Ra + (q.Rb - q.Ra) * t;
        var v = p - c; double vl2 = v.LengthSquared(), reach = Math.Max(r * 2.2, q.H * 1.1) + SPELEO_LEN + 2; if (vl2 > reach * reach) return 1e9;   // far: no detail work
        double rc = c.Length(); var up = c / rc; var axis = ab / Math.Sqrt(L2);
        if (q.K == Kind.Shaft || q.K == Kind.Skylight)
        {
            double d0 = Math.Sqrt(vl2) - r;                                             // a round shaft (its axis is radial)
            return d0 + Rough(p, 0.35);
        }
        var side = Vector3D.Cross(axis, up); if (side.LengthSquared() < 1e-9) side = Vector3D.CalculatePerpendicularVector(axis); side.Normalize();
        var vup0 = up - axis * Vector3D.Dot(up, axis); vup0.Normalize();
        double vs = Vector3D.Dot(v, side), vu = Vector3D.Dot(v, vup0), d, roofU = 0.85 * r, floorU = -0.55 * 0.85 * r;
        switch (q.K)
        {
            case Kind.River:
            {
                // river passage: a tall vault over a flat floor (the river's bed and its gravel) -- A/B are the floor's centre; an ellipse centred
                // at 0.35 h, 0.65 h tall (floor 0.84 of the full width), breakdown blocks on the floor of the big ones (GAME CHOICE: up to 6 % of h,
                // at most 8 m: Son Doong's floor is boulder piles), walls rougher as the passage grows (0.3 m + 1 % of the width, at most 2 m)
                double h = q.H; d = Ell(vs, vu - 0.35 * h, r, 0.65 * h);
                double rub = Math.Min(8, 0.06 * h); double nn = 0.5 + 0.5 * _rub.At(p.X / (2 + r * 0.3), p.Y / (2 + r * 0.3), p.Z / (2 + r * 0.3));
                d = Math.Max(d, rub * Math.Max(0, (nn - 0.55) / 0.45) - vu);
                return d + RoughAt(p, Math.Min(3, 0.3 + 0.01 * 2 * r), Math.Max(1, 0.03 * 2 * r));
            }
            case Kind.Room:
            {
                // BREAKDOWN CHAMBER: a dome over its floor, round in plan with its long axis along the flow (A..B), height h.
                // ROOF: big chambers stop growing upward at a strong bed and keep it as a flat roof (Trebiciano's Lindner hall: "flat roof" 30-60 m
                // over the floor, EGU 2008) -- the dome is cut at the first bed boundary over 0.7 h (Caverns' Beds, as the tubes' flat roofs).
                // FLOOR: the fallen roof lies on it as BLOCKS (Lindner hall: blocks of 2-3 m3 on average; GAME CHOICE: block cells 0.025 x the span,
                // 3-12 m -- bigger chambers drop bigger slabs --, each a box 0.35-1 x its size high, at most 15 % of h) and banks up against the walls as TALUS (GAME CHOICE: up to
                // 15 % of h at the wall, from 0.6 of the way out).
                var hz = ab - up * Vector3D.Dot(ab, up); double hl = Math.Max(1e-6, hz.Length()); hz /= hl; var sd = Vector3D.Cross(hz, up);
                double tt = MathHelper.Clamp(Vector3D.Dot(p - q.A, hz) / hl, 0, 1); var cl = q.A + ab * tt; var w = p - cl; double wu = Vector3D.Dot(w, up);
                double dh = Math.Sqrt(Math.Max(0, w.LengthSquared() - wu * wu)), h = q.H; d = Ell(dh, wu, r, h);
                float blo, bhi; double floorR = cl.Length(); Beds.At(Seed, (float)(floorR + 0.7 * h), out blo, out bhi);
                if (blo > floorR + Math.Max(0.6 * h, 0.7 * h - 12) && blo < floorR + h) d = Math.Max(d, p.Length() - blo);   // the strong bed's underside
                double bs = MathHelper.Clamp(0.025 * 2 * r, 3, 12), u0 = Vector3D.Dot(p - q.A, hz) / bs, v0 = Vector3D.Dot(w, sd) / bs;
                int iu = (int)Math.Floor(u0), iv = (int)Math.Floor(v0); double blockTop = 0;
                // each cell's slab (two in three cells): its centre jittered, its half sizes 0.3-0.75 of a cell, its top tilted up to 0.4 -- the
                // fallen blocks lie at random, overlapping, not in rows
                for (int du = -1; du <= 1; du++) for (int dv = -1; dv <= 1; dv++)
                {
                    int cu = iu + du, cvv = iv + dv; if (CaveNoise.Hash(Seed ^ 0x3b1f, cu, cvv, q.Tree) > 0.33f) continue;
                    double ju = cu + 0.5 + 0.4 * CaveNoise.Hash(Seed ^ 0x3b20, cu, cvv, 1), jv = cvv + 0.5 + 0.4 * CaveNoise.Hash(Seed ^ 0x3b20, cu, cvv, 2);
                    double hu = 0.525 + 0.225 * CaveNoise.Hash(Seed ^ 0x3b21, cu, cvv, 3), hv = 0.525 + 0.225 * CaveNoise.Hash(Seed ^ 0x3b21, cu, cvv, 4);
                    double du0 = u0 - ju, dv0 = v0 - jv; if (Math.Abs(du0) > hu || Math.Abs(dv0) > hv) continue;
                    double bh = Math.Min(0.15 * h, bs * (0.35 + 0.65 * (0.5 + 0.5 * CaveNoise.Hash(Seed ^ 0x3b1d, cu, cvv, q.Tree))));
                    double top = bh + bs * 0.4 * (CaveNoise.Hash(Seed ^ 0x3b22, cu, cvv, 5) * du0 + CaveNoise.Hash(Seed ^ 0x3b22, cu, cvv, 6) * dv0);
                    if (top > blockTop) blockTop = top;
                }
                double talus = 0.15 * h * Smooth(0.6, 1.0, dh / r);
                d = Math.Max(d, Math.Max(blockTop, talus) - wu);
                // walls and roof: rough at the room's own scale (bigger rooms have bigger steps along joints and beds), GAME CHOICE 1 % of the span
                return d + RoughAt(p, Math.Min(3, 0.3 + 0.01 * 2 * r), Math.Max(1, 0.03 * 2 * r));
            }
            case Kind.Canyon:
            {
                // vadose canyon: a VERTICAL slot (water cuts straight down), floor along the passage's line, walls up 6 r; measured in the
                // horizontal frame of the passage (2026-11-07: measured across its steep axis, the slot leaned over and forked)
                var hz = ab - up * Vector3D.Dot(ab, up); double hl = hz.Length(); if (hl < 1e-6) { d = Math.Sqrt(vl2) - r; break; }
                hz /= hl; var sd = Vector3D.Normalize(Vector3D.Cross(hz, up)); double th = MathHelper.Clamp(Vector3D.Dot(p - q.A, hz) / hl, 0, 1);
                var cl = q.A + ab * th; double rcl = cl.Length(), rr0 = p.Length(), lateral = Vector3D.Dot(p - cl, sd), along2 = Vector3D.Dot(p - cl, hz);
                double a = r * (1 - 0.25 * Smooth(rcl, rcl + 6 * r, rr0));
                d = Math.Max(Math.Max(Math.Abs(lateral) - a, Math.Abs(along2) - r), Math.Max(rr0 - (rcl + 6 * r), (rcl - r) - rr0));
                break;
            }
            case Kind.Lava: { double a = r * 1.25, b = r * 0.8; d = Ell(vs, vu, a, b); d = Math.Max(d, -0.45 * b - vu); break; }     // flat lava floor
            case Kind.Sea: { double a = r, b = r * 1.3; d = Ell(vs, vu, a, b); d = Math.Max(d, -0.7 * b - vu); break; }
            default:
            {
                // phreatic tube: wider than tall, along the beds; a flat floor (sediment) with breakdown piles in big passages
                double a = r * 1.25, b = r * 0.85; d = Ell(vs, vu, a, b);
                double floor = -0.55 * b; roofU = b * Math.Sqrt(Math.Max(0, 1 - (vs / a) * (vs / a)));
                if (r > 4) { double n = 0.5 + 0.5 * _rub.At(p.X / 3.1, p.Y / 3.1, p.Z / 3.1); floor += RUBBLE_TOP * Math.Max(0, (n - 0.6) / 0.4); }
                d = Math.Max(d, floor - vu); floorU = floor;
                // BEDS: a hard bed over the tube's centre is its flat roof; soft beds wear back as grooves along the wall
                float lo, hi; float rr = (float)p.Length(); Beds.At(Seed, (float)rc, out lo, out hi);
                if (r > 3 && hi - rc < 0.9 * b && hi - rc > 0.45 * b) { var P3 = (Vector3)(up * 1000); if (Beds.Hardness(Seed, lo, ref P3) > 0.55f) { d = Math.Max(d, rr - hi); roofU = Math.Min(roofU, hi - rc); } }
                float lo2, hi2; Beds.At(Seed, rr, out lo2, out hi2); var P4 = (Vector3)(up * 1000); float hard = Beds.Hardness(Seed, lo2, ref P4);
                d -= BED_RECESS * (1 - hard) * Smooth(-1.5, 0, -Math.Abs(d));          // near the wall only
                break;
            }
        }
        d += Rough(p, q.K == Kind.Lava ? 0.15 : 0.3);
        // SPELEOTHEMS in wet karst passages: stalactites from the roof, stalagmites under them, on a jittered lattice along the passage
        if (q.Wet > 0 && (q.K == Kind.Tube || q.K == Kind.Canyon) && d < 0 && r > 1.5)
        {
            double along = Vector3D.Dot(p - q.A, axis);
            int ia = (int)Math.Floor(along / SPELEO_SPACING), is0 = (int)Math.Floor(vs / SPELEO_SPACING);
            for (int da = -1; da <= 1; da++) for (int ds = -1; ds <= 1; ds++)
            {
                int ga = ia + da, gs = is0 + ds; float h = CaveNoise.Hash(Seed ^ 0x51e1, ga, gs, q.Tree);
                if (h * 0.5 + 0.5 > 0.35 * q.Wet) continue;                            // Caverns' 0.35 of the roof and floor at full wetness
                double ca = (ga + 0.5 + 0.35 * CaveNoise.Hash(Seed ^ 0x77a1, ga, gs, 1)) * SPELEO_SPACING, cs = (gs + 0.5 + 0.35 * CaveNoise.Hash(Seed ^ 0x77a1, ga, gs, 2)) * SPELEO_SPACING;
                double len = SPELEO_LEN * (0.45 + 0.55 * (0.5 + 0.5 * CaveNoise.Hash(Seed ^ 0x9a3, ga, gs, 3)));
                double dl = Math.Sqrt((along - ca) * (along - ca) + (vs - cs) * (vs - cs));
                // stalactite: a cone hanging from THIS point's roof (the ellipse or the hard bed), base radius 0.25 x its length but at least
                // 0.6 m (a game voxel is 1 m: thinner ones vanish); stalagmite: a lower, blunter cone on the floor under it
                double tipU = roofU - len, w = Math.Max(0.6, 0.25 * len) * MathHelper.Clamp((vu - tipU) / len, 0, 1);
                if (vu > tipU && dl < w) d = Math.Max(d, w - dl);
                double gTop = floorU + 0.55 * len, wg = Math.Max(0.7, 0.3 * len) * MathHelper.Clamp((gTop - vu) / (0.55 * len), 0, 1);
                if (vu < gTop && dl < wg) d = Math.Max(d, wg - dl);
            }
        }
        return d;
    }
    static double Ell(double x, double y, double a, double b) { double k = Math.Sqrt((x / a) * (x / a) + (y / b) * (y / b)); return (k - 1) * Math.Min(a, b); }
    readonly Noise3 _rub = new Noise3(913), _r1 = new Noise3(914), _r2 = new Noise3(915);
    double RoughAt(Vector3D p, double amp, double k) { return amp * (0.6 * _r1.At(p.X / (1.7 * k), p.Y / (1.7 * k), p.Z / (1.7 * k)) + 0.25 * _r1.At(p.X / (0.5 * k), p.Y / (0.5 * k), p.Z / (0.5 * k)) + 0.15 * _r2.At(p.X / 0.6, p.Y / 0.6, p.Z / 0.6)); }
    double Rough(Vector3D p, double amp) { return amp * (0.7 * _r1.At(p.X / 1.7, p.Y / 1.7, p.Z / 1.7) + 0.3 * _r2.At(p.X / 0.6, p.Y / 0.6, p.Z / 0.6)); }
}

// ---- Hopeless Caverns 1.14.1, src/Beds.cs and CaveNoise (src/CaveField.cs), ported unchanged (pure code): the bed sequence of the walls.
static class CaveNoise
{
    public static float Hash(int seed, int x, int y, int z)
    {
        unchecked { uint h = (uint)seed; h ^= (uint)x * 0x8da6b343u; h ^= (uint)y * 0xd8163841u; h ^= (uint)z * 0xcb1ab31fu; h *= 0x9E3779B1u; h ^= h >> 15; h *= 0x85EBCA77u; h ^= h >> 13; return (h & 0xFFFFFF) / 8388607.5f - 1f; }
    }
    public static float Smooth(float t) { return t * t * (3f - 2f * t); }
    public static float Lerp3(float c000, float c100, float c010, float c110, float c001, float c101, float c011, float c111, float fx, float fy, float fz)
    {
        float x00 = c000 + (c100 - c000) * fx, x10 = c010 + (c110 - c010) * fx, x01 = c001 + (c101 - c001) * fx, x11 = c011 + (c111 - c011) * fx;
        float y0v = x00 + (x10 - x00) * fy, y1v = x01 + (x11 - x01) * fy; return y0v + (y1v - y0v) * fz;
    }
    public static float Noise3(int seed, float x, float y, float z)
    {
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y), z0 = (int)Math.Floor(z);
        return Lerp3(Hash(seed, x0, y0, z0), Hash(seed, x0 + 1, y0, z0), Hash(seed, x0, y0 + 1, z0), Hash(seed, x0 + 1, y0 + 1, z0), Hash(seed, x0, y0, z0 + 1), Hash(seed, x0 + 1, y0, z0 + 1), Hash(seed, x0, y0 + 1, z0 + 1), Hash(seed, x0 + 1, y0 + 1, z0 + 1), Smooth(x - x0), Smooth(y - y0), Smooth(z - z0));
    }
}
static class Beds
{
    const float CellM = 12f; const int SB = 0x2b9e1c37, SH = 0x51d0a7f3, SL = 0x6a5f3c21;
    static float H01(int seed, int a, int b) { return CaveNoise.Hash(seed, a, b, 0x55) * 0.5f + 0.5f; }
    static int Bounds(int seed, int k, float[] outB) { int n = 1 + (int)(H01(seed ^ SB, k, 0) * 3.999f); for (int i = 0; i < n; i++) outB[i] = (k + H01(seed ^ SB, k, i + 1)) * CellM; Array.Sort(outB, 0, n); return n; }
    [ThreadStatic] static float[] _b; [ThreadStatic] static float[] _cache; [ThreadStatic] static int[] _cacheN; [ThreadStatic] static int _cacheK, _cacheSeed; [ThreadStatic] static bool _cacheOk;
    public static void At(int seed, float r, out float lo, out float hi)
    {
        int k = (int)Math.Floor(r / CellM); var cb = _cache; var cn = _cacheN;
        if (cb == null) { cb = _cache = new float[12]; cn = _cacheN = new int[3]; }
        if (!_cacheOk || k != _cacheK || seed != _cacheSeed)
        {
            var b = _b ?? (_b = new float[4]);
            for (int j = 0; j < 3; j++) { int n = Bounds(seed, k - 1 + j, b); cn[j] = n; for (int i = 0; i < n; i++) cb[j * 4 + i] = b[i]; }
            _cacheK = k; _cacheSeed = seed; _cacheOk = true;
        }
        lo = float.MinValue; hi = float.MaxValue;
        for (int j = 0; j < 3; j++) for (int i = 0; i < cn[j]; i++) { float v = cb[j * 4 + i]; if (v <= r && v > lo) lo = v; if (v > r && v < hi) hi = v; }
        if (lo == float.MinValue) lo = k * CellM - CellM; if (hi == float.MaxValue) hi = (k + 2) * CellM;
    }
    public static float Hardness(int seed, float lo, ref Vector3 P)
    {
        float h = CaveNoise.Hash(seed ^ SH, (int)Math.Floor(lo * 8f), 3, 9) * 0.5f + 0.5f; float lat = CaveNoise.Noise3(seed ^ SL, P.X / 260f, P.Y / 260f, P.Z / 260f);
        h = h + 0.35f * lat; return MathHelper.Clamp((h - 0.5f) * 1.8f + 0.5f, 0f, 1f);
    }
}
