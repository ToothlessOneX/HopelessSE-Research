// CosmosManifest.cs (2026-11-07). HOPELESS COSMOS -> HOPELESS WATERS: a generated planet's water as Waters reads it (HHYD v4 + PREC), written
// the way Waters' own planet model writes it (HopelessWaters src/Water/model/PlanetModel.cs HydroManifest, source d398c35 of 2026-11-05),
// from this planet's plan: the sea at 0 m (its datum), the ocean mask, every lake and dry basin, the river graph, the climate. Waters reads it
// over its manifest bridge ("HopelessWorlds.Manifest/1"), which the plugin answers for its own planets and passes on for every other.
using System; using System.Collections.Generic; using System.IO; using VRageMath;

static class CosmosManifest
{
    public static byte[] Write(CosmosPlanet P, string subtype, double hillMin, int maskW = 1024, int maskH = 512)
    {
        var G = P.G; int n = G.Count; double R = P.R;
        // lakes and dry basins: connected groups of plan cells
        var lakeOf = new int[n]; for (int c = 0; c < n; c++) lakeOf[c] = -1;
        var groups = new List<List<int>>();
        for (int c0 = 0; c0 < n; c0++)
        {
            if ((P.Kind[c0] != 2 && P.Kind[c0] != 3) || lakeOf[c0] >= 0) continue;
            var cells = new List<int>(); var st = new Stack<int>(); st.Push(c0); lakeOf[c0] = groups.Count; byte k0 = P.Kind[c0];
            while (st.Count > 0) { int c = st.Pop(); cells.Add(c); for (int k = 0; k < 8; k++) { int m = G.Nb[c * 8 + k]; if (lakeOf[m] < 0 && P.Kind[m] == k0) { lakeOf[m] = groups.Count; st.Push(m); } } }
            groups.Add(cells);
        }
        // river nodes: one per river cell
        var node = new int[n]; for (int c = 0; c < n; c++) node[c] = -1; var nodes = new List<int>();
        for (int c = 0; c < n; c++) if (P.Kind[c] == 4) { node[c] = nodes.Count; nodes.Add(c); }
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        w.Write(new[] { 'H', 'H', 'Y', 'D' }); w.Write(4);
        var mark = System.Text.Encoding.UTF8.GetBytes(subtype + "/HopelessCosmos seed " + P.Seed);
        for (int i = 0; i < mark.Length; i++) mark[i] ^= 0x5A; w.Write(mark.Length); w.Write(mark);
        w.Write(R); w.Write(R * (1 + hillMin)); w.Write(R);                         // the sea's radius: the datum, 0 m
        // 2026-11-07 (game log 10:36-10:42: Waters lowered every lake 20-46 m "to its rim"; RiverCheck replays its test: 44 of 60 lowered): the
        // ground round a lake cell lies under its level for up to a cell (the shore follows the ground, CosmosPlanet.Surface), so the lake's water
        // reaches past an outline of its cells alone -- past the tile Waters sizes from the outline (+ 250 m) -- and Waters counts the tile's
        // edge as the way out. The outline is the lake's cells AND the ring round them (the cells whose ground can be under its level).
        var shoreOf = new int[n]; for (int c = 0; c < n; c++) shoreOf[c] = -1; var shoreLv = new float[n];
        for (int c = 0; c < n; c++) if (P.Kind[c] == 2 && lakeOf[c] >= 0) for (int k = 0; k < 8; k++)
        {
            int m = G.Nb[c * 8 + k]; if (P.Kind[m] == 2 || P.Kind[m] == 1) continue;
            if (shoreOf[m] < 0 || P.Fill[c] > shoreLv[m]) { shoreOf[m] = lakeOf[c]; shoreLv[m] = P.Fill[c]; }
        }
        var mask = new byte[(maskW * maskH + 7) / 8]; var lakeId = new ushort[maskW * maskH];
        for (int j = 0; j < maskH; j++) for (int i = 0; i < maskW; i++)
        {
            double lat = Math.PI / 2 - (j + 0.5) / maskH * Math.PI, lon = -Math.PI + (i + 0.5) / maskW * 2 * Math.PI;
            var d = new Vector3D(Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), -Math.Cos(lat) * Math.Cos(lon)); int c = G.CellOf(d);
            if (P.Kind[c] == 1) { long bit = (long)j * maskW + i; mask[bit >> 3] |= (byte)(1 << (int)(bit & 7)); }
            else if (lakeOf[c] >= 0 && P.Kind[c] == 2) lakeId[j * maskW + i] = (ushort)(lakeOf[c] + 1);
            else if (shoreOf[c] >= 0) lakeId[j * maskW + i] = (ushort)(shoreOf[c] + 1);   // the shore ring: the lake's water stands there too (2026-11-07)
        }
        w.Write(maskW); w.Write(maskH); w.Write(mask);
        w.Write(groups.Count);
        foreach (var cells in groups)
        {
            int deep = cells[0]; double area = 0; foreach (var c in cells) { if (P.H[c] < P.H[deep]) deep = c; area += G.Area[c]; }
            bool dry = P.Kind[deep] == 3; int outNode = -1;
            foreach (var c in cells) { int d = P.Rivers.Down[c]; if (d >= 0 && lakeOf[d] != lakeOf[c] && node[d] >= 0) { outNode = node[d]; break; } }
            var dd = G.Dir[deep]; w.Write((float)dd.X); w.Write((float)dd.Y); w.Write((float)dd.Z); w.Write(R + P.Fill[deep]); w.Write(dry ? 0f : (float)area);
            w.Write((byte)(dry || outNode < 0 ? 1 : 0)); w.Write(dry ? -1 : outNode);
        }
        w.Write(nodes.Count);
        foreach (int c in nodes)
        {
            var d = G.Dir[c]; double q = P.Rivers.Q[c]; int dn = P.Rivers.Down[c], down;
            if (dn < 0 || P.Kind[dn] == 1) down = -1; else if (node[dn] >= 0) down = node[dn]; else if (lakeOf[dn] >= 0) down = -2 - lakeOf[dn]; else down = -1;
            w.Write((float)d.X); w.Write((float)d.Y); w.Write((float)d.Z); w.Write(R + P.Fill[c]); w.Write((float)q);
            w.Write((float)CosmosPlanet.CutWidth(q));                                 // the carved channel's width (Moody & Troutman, 4 m at least), so water and bed agree
            w.Write(down); w.Write((byte)(q > 100 ? 3 : q > 20 ? 2 : 1));
        }
        w.Write(new[] { 'L', 'A', 'K', 'M' }); w.Write(maskW); w.Write(maskH);
        for (int j = 0; j < maskH; j++)
        {
            var runs = new List<int[]>();
            for (int i = 0; i < maskW;) { ushort id = lakeId[j * maskW + i]; if (id == 0) { i++; continue; } int s = i; while (i < maskW && lakeId[j * maskW + i] == id) i++; runs.Add(new[] { s, i - s, id }); }
            w.Write(runs.Count); foreach (var r in runs) { w.Write(r[0]); w.Write(r[1]); w.Write((ushort)r[2]); }
        }
        w.Write(new[] { 'L', 'I', 'Q', 'K' }); w.Write(groups.Count); foreach (var g in groups) w.Write((byte)0); w.Write((byte)0); w.Write((byte)1);   // all water; the sea is salt
        int cw = maskW / 2, ch = maskH / 2;
        Func<int, int, int> cellAt = (i, j) => { double la = Math.PI / 2 - (j + 0.5) / ch * Math.PI, lo = -Math.PI + (i + 0.5) / cw * 2 * Math.PI; return G.CellOf(new Vector3D(Math.Cos(la) * Math.Sin(lo), Math.Sin(la), -Math.Cos(la) * Math.Cos(lo))); };
        w.Write(new[] { 'C', 'L', 'I', 'M' }); w.Write(cw); w.Write(ch); w.Write((float)PlanClimate.LAPSE);
        for (int j = 0; j < ch; j++) for (int i = 0; i < cw; i++) { int c = cellAt(i, j); w.Write(P.Climate.MeanC[c]); w.Write((float)PlanClimate.DAY_RANGE); w.Write(Math.Max(0f, P.Plan.Elev[c])); }
        w.Write(new[] { 'O', 'W', 'N', 'R' }); w.Write(0f); w.Write(groups.Count); foreach (var g in groups) w.Write((byte)1); w.Write((byte)1);   // Waters draws them all
        w.Write(new[] { 'P', 'R', 'E', 'C' }); w.Write(0f); w.Write(cw); w.Write(ch);
        for (int j = 0; j < ch; j++) for (int i = 0; i < cw; i++) { int c = cellAt(i, j); w.Write(P.Climate.RainM[c]); w.Write(P.Climate.PetM[c]); w.Write(P.Climate.WarmC[c]); }
        w.Flush(); return ms.ToArray();
    }
}
