// CosmosLab.cs (2026-11-07): AsteroidLab --cosmos (offline only).
using System; using System.Collections.Generic; using System.IO; using VRage.Voxels; using VRageMath;

/// <summary>AsteroidLab --cosmos: a generated planet through the game's own storage, measured.</summary>
static class CosmosLab
{
    const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
    public static int Run(double diamKm, string outDir, int seed, string landcover, string defs)
    {
        Directory.CreateDirectory(outDir); var sw = System.Diagnostics.Stopwatch.StartNew();
        var P = CosmosPlanet.Make(diamKm, seed);
        Console.WriteLine("COSMOS PLANET " + diamKm + " km, seed " + seed + ": plan + climate + rivers in " + P.BuildMs + " ms; river segments " + P.Segs.Count + ", lakes " + P.Rivers.Lakes + ", dry basins " + P.Rivers.Dry + " (ms at plan/climate/rivers/segments: " + P.TPlan + "/" + P.TClimate + "/" + P.TRivers + "/" + P.BuildMs + ")");
        var M = new PlanetMaterials(File.ReadAllText(landcover), P.ClimateGrid(), File.ReadAllText(defs), P.R, 0, 0, PlanetMaterials.EarthLikeSeaUp);
        Console.WriteLine("  materials: " + (M.Ok ? "OK" : "FAILED") + "; " + M.Note);
        double hi = -1e9, lo = 1e9; foreach (var v in P.H) { hi = Math.Max(hi, v); lo = Math.Min(lo, v); }
        int size = 32; while (size < 2 * (P.R + hi + 200)) size *= 2;
        var V = new CosmosVoxels(P, M, new Vector3D(size / 2.0)); V.Stone = M.Ix("Stone");
        var sg = System.Reflection.Assembly.Load("Sandbox.Game"); var octT = sg.GetType("Sandbox.Engine.Voxels.MyOctreeStorage");
        var st = Activator.CreateInstance(octT, Any, null, new object[] { new CosmosProvider { V = V }, new Vector3I(size) }, null);
        var rd = octT.GetMethod("ReadRange", Any, null, new[] { typeof(MyStorageData), typeof(MyStorageDataTypeFlags), typeof(int), typeof(Vector3I), typeof(Vector3I) }, null);
        var fl = MyStorageDataTypeFlags.ContentAndMaterial;
        Func<Vector3D, byte[]> Read1 = pp => { var v = new Vector3I((int)Math.Floor(pp.X), (int)Math.Floor(pp.Y), (int)Math.Floor(pp.Z)); var d = new MyStorageData(fl); d.Resize(v, v); rd.Invoke(st, new object[] { d, fl, 0, v, v }); return new[] { d.Content(0), d.Material(0) }; };
        Console.WriteLine("  storage " + size + " m (the game's MyOctreeStorage over our provider); ground " + lo.ToString("0") + " .. " + hi.ToString("0") + " m over R");
        // 1. surface agreement
        var rnd = new Random(5); int ok = 0, bad = 0; var notes = new List<string>();
        for (int i = 0; i < 300; i++)
        {
            var d = BodyShape.RandomDir(rnd); double w; int k; double h = P.Surface(d, 1, out w, out k);
            var up = V.C + d * (P.R + h + 2); var dn = V.C + d * (P.R + h - 2);
            byte a = Read1(up)[0], b = Read1(dn)[0]; if (a < 128 && b >= 128) ok++; else { bad++; if (notes.Count < 3) notes.Add("air " + a + " rock " + b + " at h " + h.ToString("0")); }
        }
        Console.WriteLine("  ground vs the game's voxels (300 places, 2 m over = air, 2 m under = rock): agree " + ok + ", WRONG " + bad + (bad > 0 ? " (" + string.Join("; ", notes) + ")" : ""));
        // 2. rivers: the deepest point across 200 segments' middles, read back: water there, bed under it
        int open = 0, shut = 0, n2 = 0; var segs = P.Segs; var pick = new Random(9);
        for (int i = 0; i < 200 && segs.Count > 0; i++)
        {
            var g = segs[pick.Next(segs.Count)]; var mid = Vector3D.Normalize(g.Pa + g.Pb); var acr = Vector3D.Normalize(Vector3D.Cross(g.Pb - g.Pa, mid));
            double best = 1e9, bw = double.NaN; Vector3D bd = mid; double span = 0.17 * 12.7 * g.W + 0.08 * g.Len + g.W;
            for (double s = -span; s <= span; s += 0.5) { var dd = Vector3D.Normalize(mid + acr * (s / P.R)); double w; int k; double h = P.Surface(dd, 1, out w, out k); if (k == 4 && h < best) { best = h; bd = dd; bw = w; } }
            if (double.IsNaN(bw)) continue; n2++;
            if (bw - best < 0.6) continue;                                     // too shallow to hold a voxel of water
            byte air = Read1(V.C + bd * (P.R + best + 0.5))[0], rock = Read1(V.C + bd * (P.R + best - 1.5))[0];
            if (air < 128 && rock >= 128) open++; else shut++;
        }
        Console.WriteLine("  river channels (200 segments' middles, deepest point across): found " + n2 + "; open over the bed in the game's voxels " + open + ", NOT " + shut);
        // 2a. CAVES by process: counts, then every mouth/spring/sink/skylight read back from the game's voxels, then cross-sections
        {
            var cv = P.Caves; Func<Vector3D, bool> isOpen = q => Read1(V.C + q)[0] < 128;
            Func<List<Vector3D>, Func<Vector3D, Vector3D>, string> count = (pts, at) => { int o = 0; foreach (var q in pts) if (isOpen(at(q))) o++; return o + " of " + pts.Count; };
            Console.WriteLine("  CAVES (" + (P.TCaves - P.TRivers) + " ms): carbonate country " + (100 * cv.KarstShare).ToString("0.0") + "% of the land (Goldscheider 2020: 15.2 %); karst systems " + cv.Trees + " (branch junctions " + cv.Junctions + "), springs " + cv.Springs + ", sinks " + cv.Sinks
                + "; lava tubes " + cv.LavaTubes + " (arc land cells " + cv.ArcCells + ")" + " (skylights " + cv.Skylights + "); sea caves " + cv.SeaCaves + "; passages " + cv.List.Count + " pieces, " + cv.PassageKm.ToString("0.0") + " km");
            Console.WriteLine("    open in the game's voxels: springs " + count(cv.SpringPts, q => q) + ", sink shafts (1 m under the ground) " + count(cv.SinkPts, q => q - Vector3D.Normalize(q) * 1) + ", skylights " + count(cv.SkylightPts, q => q - Vector3D.Normalize(q) * 1) + ", sea-cave mouths " + count(cv.SeaMouthPts, q => q + Vector3D.Normalize(q) * 1));
            // cross-sections: the biggest tube, a canyon, a lava tube, a sea cave; 0.1 m from the real cave + ground code, and 1 m from the game's storage
            var picks = new List<KeyValuePair<string, CosmosCaves.Passage>>();
            CosmosCaves.Passage big = null, can = null, lav = null, sea = null;
            CosmosCaves.Passage wetBig = null; foreach (var q in cv.List) { if (q.K == CosmosCaves.Kind.Tube && q.Wet > 0.6f && (wetBig == null || q.Ra > wetBig.Ra)) wetBig = q; if (q.K == CosmosCaves.Kind.Tube && (big == null || q.Ra > big.Ra)) big = q; if (q.K == CosmosCaves.Kind.Canyon && (can == null || (q.B - q.A).Length() > (can.B - can.A).Length())) can = q; if (q.K == CosmosCaves.Kind.Lava && lav == null) lav = q; if (q.K == CosmosCaves.Kind.Sea && sea == null) sea = q; }
            foreach (var kv in new[] { new KeyValuePair<string, CosmosCaves.Passage>("trunk tube", big), new KeyValuePair<string, CosmosCaves.Passage>("wet tube ALONG (beds, rubble, dripstone)", wetBig), new KeyValuePair<string, CosmosCaves.Passage>("vadose canyon", can), new KeyValuePair<string, CosmosCaves.Passage>("lava tube", lav), new KeyValuePair<string, CosmosCaves.Passage>("sea cave", sea) }) if (kv.Value != null) picks.Add(kv);
            var sb = new BinaryWriter(File.Create(Path.Combine(outDir, "cave_sections.bin"))); sb.Write(picks.Count);
            foreach (var kv in picks)
            {
                var q = kv.Value; var mid = (q.A + q.B) * 0.5; var up = Vector3D.Normalize(mid); var ax = Vector3D.Normalize(q.B - q.A); var side = Vector3D.Normalize(Vector3D.Cross(ax, up)); var vup = Vector3D.Normalize(up - ax * Vector3D.Dot(up, ax));
                if (kv.Key.Contains("ALONG")) side = ax;   // the plane along the passage
                double span = Math.Max(30, q.Ra * 5); int N = 300; sb.Write(kv.Key + " r " + q.Ra.ToString("0.0") + " m"); sb.Write(span); sb.Write(N);
                for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
                {
                    var pp = mid + side * ((x + 0.5) / N - 0.5) * span + vup * (0.5 - (y + 0.5) / N) * span; double w; int k;
                    double g = P.R + P.Surface(Vector3D.Normalize(pp), 0.1, out w, out k) - pp.Length(); double cs = cv.Sdf(pp); sb.Write((float)Math.Min(g, cs));
                }
                int MM = (int)Math.Ceiling(span); sb.Write(MM);
                for (int y = 0; y < MM; y++) for (int x = 0; x < MM; x++) { var pp = mid + side * (x + 0.5 - MM / 2.0) + vup * (MM / 2.0 - y - 0.5); sb.Write(Read1(V.C + pp)[0]); }
            }
            sb.Close();
        }
        // 2b. the Waters hand-over: write the manifest, read it back with Waters' OWN reader (src/Worlds/Manifest.cs, d398c35)
        {
            var bytes = CosmosManifest.Write(P, "HopelessCosmos", -0.01); File.WriteAllBytes(Path.Combine(outDir, "HopelessCosmos.hhyd"), bytes);
            HopelessWorlds.Manifest mf; using (var ms = new MemoryStream(bytes)) mf = HopelessWorlds.Manifest.Read(ms);
            int agreeO = 0, wrongO = 0, lakeHit = 0, lakeCells = 0; var rr = new Random(3);
            for (int i = 0; i < 4000; i++) { var d = BodyShape.RandomDir(rr); int c = P.G.CellOf(d); bool sea = P.Kind[c] == 1; if (mf.Ocean(d) == sea) agreeO++; else wrongO++; if (P.Kind[c] == 2) { lakeCells++; if (mf.LiquidAt(d) == 0 && mf.LakeIds != null) { double la9 = Math.Asin(d.Y), lo9 = Math.Atan2(d.X, -d.Z); int j = Math.Max(0, Math.Min(mf.LakeH - 1, (int)((0.5 - la9 / Math.PI) * mf.LakeH))), ii = Math.Max(0, Math.Min(mf.LakeW - 1, (int)((lo9 + Math.PI) / (2 * Math.PI) * mf.LakeW))); if (mf.LakeIds[j * mf.LakeW + ii] > 0) lakeHit++; } } }
            Console.WriteLine("  Waters manifest " + bytes.Length + " bytes, read back by Waters' own reader: planet '" + mf.Planet + "', v" + mf.Version + ", sea radius " + mf.SeaRadius.ToString("0.0") + ", " + mf.Lakes.Length + " lakes, " + mf.Nodes.Length + " river nodes, sea inflow " + mf.SeaInflow.ToString("0.0") + " m3/s, climate " + mf.ClimW + " x " + mf.ClimH + (mf.ClimPrecip != null ? " + PREC" : " (NO PREC)"));
            Console.WriteLine("    ocean mask vs the plan (4000 places): agree " + agreeO + ", differ " + wrongO + " (the mask is 1024 x 512, the plan 368 m); lake cells found in the lake outlines " + lakeHit + " of " + lakeCells);
        }
        // 3. time per 32^3 read
        Console.Write("  ms per 32^3 read at the surface, LOD 0..6:");
        for (int lod = 0; lod <= 6; lod++)
        {
            double tot = 0; for (int i = 0; i < 4; i++) { var d = BodyShape.RandomDir(rnd); double w; int k; double h = P.Surface(d, 1, out w, out k); var pp = V.C + d * (P.R + h); var c0 = new Vector3I((int)(pp.X / (1 << lod)), (int)(pp.Y / (1 << lod)), (int)(pp.Z / (1 << lod))) - new Vector3I(16);
                var data = new MyStorageData(fl); data.Resize(c0, c0 + new Vector3I(31)); var t = System.Diagnostics.Stopwatch.StartNew(); rd.Invoke(st, new object[] { data, fl, lod, c0, c0 + new Vector3I(31) }); tot += t.Elapsed.TotalMilliseconds; }
            Console.Write(" " + (tot / 4).ToString("0"));
        }
        Console.WriteLine();
        // 4. pictures: top-down patches read from the game's storage around the biggest river's mouth region and a lake
        var bin = new BinaryWriter(File.Create(Path.Combine(outDir, "cosmos_patches.bin")));
        var targets = new List<KeyValuePair<string, Vector3D>>();
        if (segs.Count > 0) { CosmosPlanet.Seg big = segs[0]; foreach (var g in segs) if (g.Q > big.Q) big = g; targets.Add(new KeyValuePair<string, Vector3D>("largest river (" + big.Q.ToString("0.0") + " m3/s, " + big.W.ToString("0") + " m wide)", Vector3D.Normalize(big.Pa + big.Pb))); }
        var med = new List<CosmosPlanet.Seg>(segs); med.Sort((a, b) => a.Q.CompareTo(b.Q)); if (med.Count > 0) { var m2 = med[med.Count * 3 / 4]; targets.Add(new KeyValuePair<string, Vector3D>("stream (" + m2.Q.ToString("0.00") + " m3/s, " + m2.W.ToString("0.0") + " m wide)", Vector3D.Normalize(m2.Pa + m2.Pb))); }
        for (int c = 0; c < P.G.Count; c++) if (P.Kind[c] == 2) { int nb = 0; for (int k = 0; k < 8; k++) if (P.Kind[P.G.Nb[c * 8 + k]] == 2) nb++; if (nb == 8) { targets.Add(new KeyValuePair<string, Vector3D>("lake shore", P.G.Dir[P.G.Nb[c * 8]])); break; } }
        if (targets.Count > 0)
        {
            var t0 = targets[0].Value; Console.WriteLine("  segments within 400 m of the first patch's centre:");
            foreach (var g in segs) { var mid = Vector3D.Normalize(g.Pa + g.Pb); double dm = Math.Acos(MathHelper.Clamp(Vector3D.Dot(mid, t0), -1, 1)) * P.R; if (dm < 400) Console.WriteLine("    seg " + g.A + "->" + g.B + " Q " + g.Q.ToString("0.00") + " W " + g.W.ToString("0.0") + " len " + g.Len.ToString("0") + " La " + g.La.ToString("0.0") + " Lb " + g.Lb.ToString("0.0") + " kindB " + P.Kind[g.B] + " mid " + dm.ToString("0") + " m"); }
        }
        int PS = 256; bin.Write(targets.Count);
        foreach (var tg in targets)
        {
            var up = tg.Value; var east = Vector3D.Normalize(Vector3D.Cross(Vector3D.Up, up)); var north = Vector3D.Cross(up, east);
            bin.Write(tg.Key); bin.Write(PS);
            for (int y = 0; y < PS; y++) for (int x = 0; x < PS; x++)
            {
                var dd = Vector3D.Normalize(up * P.R + east * (x - PS / 2) + north * (PS / 2 - y)); double w; int k; double h = P.Surface(dd, 1, out w, out k);
                byte mat = 0; for (double dz = 0.5; dz < 3; dz += 1) { var got = Read1(V.C + dd * (P.R + h - dz)); if (got[0] >= 128) { mat = got[1]; break; } }
                bin.Write(mat); bin.Write((float)h); bin.Write((float)(double.IsNaN(w) ? -1e9 : w));
            }
        }
        bin.Close(); File.WriteAllText(Path.Combine(outDir, "cosmos_materials.txt"), string.Join("\n", M.Names));
        Console.WriteLine("  patches written: " + targets.Count + " (256 x 256 m, 1 m, materials from the game's storage); provider: " + V.Reads + " reads, " + V.Voxels + " voxels, " + V.MatCalls + " material calls; total " + sw.ElapsedMilliseconds + " ms");
        GC.KeepAlive(st);
        return bad;
    }
}
