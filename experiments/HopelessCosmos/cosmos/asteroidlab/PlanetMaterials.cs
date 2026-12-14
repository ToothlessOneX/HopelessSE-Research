// PlanetMaterials.cs (2026-11-07). AsteroidLab part 3: the test planet's GROUND MATERIALS, from Hopeless Biosphere's own proven code.
// Overlord 2026-11-07: "I would like to use the materials we have been creating for hopelessbiosphere. They are way higher quality and proven in game".
//
// WHAT RUNS (compiled in UNCHANGED, the same files the plugin ships):
//   Biosphere Core/LandCover.cs + Core/WhittakerTable.cs  -- biome from climate (Whittaker) and the biome's ground mix (Data/landcover.csv)
//   Biosphere Core/SeabedPlan.cs                          -- the sea floor (beach, shingle, salt marsh, seagrass, kelp bands, coral, ooze, rock)
//   Hopeless Water src/worlds/Manifest.cs                 -- the climate grid (EarthLike v7 manifest: real Earth climate on EarthLike's map)
// WHAT IS COPIED (from Game/*.cs, which needs the game; marked where it is):
//   LandSwap: the soft materials Biosphere may replace and its 40 deg slope limit; SeabedSwap.Kind: coral in warm water, kelp only in kelp water;
//   SeabedSwap.Names / Index: kind -> material name.
// WHAT STANDS IN FOR THE GAME (no heightmap and no material map on our body):
//   the game's EarthLike rules (PlanetGeneratorDefinitions.sbc, group "DefaultSetUp" = map value 0), read from the file at run time, matched
//   the way the game does (ILDump 2026-11-07: PlanetMaterialRule.Check = Height, |Latitude|, Longitude, Slope ranges; rules sorted by their file
//   index; first match). Height 0..1 = over the body's relief range (the game: over its hill range). No rule: DefaultSurfaceMaterial, below the
//   layers DefaultSubSurfaceMaterial. Then Biosphere's swap runs on that answer, exactly as it does on the game's own answer in game.
// The sea: one level, Water's EarthLike sea height over R (manifest datum), salt. Lakes: none yet.
using System; using System.Collections.Generic; using System.Globalization; using System.IO; using System.Text.RegularExpressions;
using HopelessBiosphere.Core; using VRageMath;
#if !COSMOS_PLUGIN
using HopelessWorlds;
#endif

class GameRule
{
    public string[] Mat; public double[] Depth; public double H0, H1, La0, La1, S0, S1;
    public bool Check(double h, double absLat, double slopeDeg) { return h >= H0 && h <= H1 && absLat >= La0 && absLat <= La1 && slopeDeg >= S0 && slopeDeg <= S1; }
}

class PlanetMaterials
{
    public readonly List<string> Names = new List<string> { "(none)" };        // index 0 = unused (the game's 0 is a real material; ours is a table)
    readonly Dictionary<string, byte> _ix = new Dictionary<string, byte>();
    public byte Ix(string n) { byte b; if (_ix.TryGetValue(n, out b)) return b; lock (_ix) { if (_ix.TryGetValue(n, out b)) return b; b = (byte)Names.Count; Names.Add(n); _ix[n] = b; return b; } }

    readonly List<GameRule> _rules = new List<GameRule>();
    string _defSurf, _defSub; double _defSurfDepth;
    ClimateGrid _g; SeabedPlan _plan; byte[] _landIx;
    public double R, Amp, SeaUp, GameSeaUp, HillMin, HillMax; public bool Ok; public string Note = "";
    // copied from Game/LandSwap.cs (v0.41.0)
    static readonly HashSet<string> Soft = new HashSet<string> { "Grass", "Grass_old", "Woods_grass", "Rocks_grass", "Soil", "Sand_02" };
    const double MaxSlopeDeg = 40;
    // copied from Game/SeabedSwap.cs Names (index = SeabedSwap.Index)
    static readonly string[] SeaNames = { null, "HS_Seagrass", "HS_KelpReef", "HS_SeabedSand", "HS_LakeBed", "HS_KelpReefMid", "HS_KelpReefDeep", "HS_Beach", "HS_Shingle", "HS_SaltMarsh", "HS_SaltMarshLow", "HS_IceShore", "HS_CoralReef", "HS_DeepOoze",
        "HS_CoralReefMid", "HS_CoralReefDeep", "HS_KelpCanopy06", "HS_KelpCanopy08", "HS_KelpCanopy10", "HS_KelpCanopy12", "HS_KelpCanopy14", "HS_KelpCanopy16", "HS_KelpCanopy18", "HS_KelpCanopy20", "HS_KelpCanopy22", "HS_KelpCanopy24", "HS_KelpCanopy26", "HS_KelpCanopy28", "HS_SubtidalRock", "HS_LakeRock" };
    public long[] Count = new long[256]; public long Swapped, Sea, GameKept, Calls;

#if !COSMOS_PLUGIN
    public PlanetMaterials(string landcoverCsv, string manifest, string planetDefs, double r, double amp)
    {
        R = r; Amp = amp;
        Manifest mf; using (var s = File.OpenRead(manifest)) mf = Manifest.Read(s);
        var g = new ClimateGrid { W = mf.ClimW, H = mf.ClimH, Lapse = mf.Lapse, Mean = mf.ClimMean, Elev = mf.ClimElev, Rain = mf.ClimPrecip, Warm = mf.ClimWarm };
        Init(File.ReadAllText(landcoverCsv), g, File.ReadAllText(planetDefs), mf.SeaRadius - mf.R, mf.SeaRadius - mf.R);
    }
#endif
    /// <summary>A generated planet: its own climate grid, its sea at seaUp m over R; gameSeaUp = EarthLike's sea over its R (Water's datum,
    /// 1039.7 m measured from the v7 manifest 2026-11-07), so the game's rule heights sit at EarthLike's heights over the sea.</summary>
    public PlanetMaterials(string landcoverText, ClimateGrid climate, string planetDefsText, double r, double amp, double seaUp, double gameSeaUp)
    { R = r; Amp = amp; Init(landcoverText, climate, planetDefsText, seaUp, gameSeaUp); }
    public const double EarthLikeSeaUp = 1039.7;

    void Init(string landcoverText, ClimateGrid g0, string defsText, double seaUp, double gameSeaUp)
    {
        var err = LandCover.Load(landcoverText); if (err != null) { Note = "landcover.csv: " + err; return; }
        _landIx = new byte[LandCover.Materials.Length]; for (int i = 0; i < _landIx.Length; i++) _landIx[i] = Ix(LandCover.Materials[i]);
        _g = g0; if (!_g.Ok) { Note = "no climate"; return; }
        SeaUp = seaUp; GameSeaUp = gameSeaUp;
        _plan = new SeabedPlan(new SeabedSettings());
        // the game's EarthLike rules
        var gen = defsText; int i0 = gen.IndexOf("<SubtypeId>EarthLike</SubtypeId>"); var e = gen.Substring(i0, gen.IndexOf("</Definition>", i0) - i0);
        var m1 = Regex.Match(e, "<DefaultSurfaceMaterial Material=\"([^\"]+)\" MaxDepth=\"([^\"]+)\""); _defSurf = m1.Groups[1].Value; _defSurfDepth = D(m1.Groups[2].Value);
        var hp = Regex.Match(e, "<HillParams Min\\s*=\\s*\"([^\"]+)\"\\s*Max\\s*=\\s*\"([^\"]+)\""); HillMin = D(hp.Groups[1].Value); HillMax = D(hp.Groups[2].Value);
        _defSub = Regex.Match(e, "<DefaultSubSurfaceMaterial Material=\"([^\"]+)\"").Groups[1].Value;
        var grp = Regex.Match(e, "<MaterialGroup Name=\"[^\"]*\" Value=\"0\">(.*?)</MaterialGroup>", RegexOptions.Singleline).Groups[1].Value;
        foreach (Match rm in Regex.Matches(grp, "<Rule>(.*?)</Rule>", RegexOptions.Singleline))
        {
            var b = rm.Groups[1].Value; var ls = Regex.Matches(b, "Material=\"([^\"]+)\" Depth=\"([^\"]+)\"");
            var g = new GameRule { Mat = new string[ls.Count], Depth = new double[ls.Count] };
            for (int k = 0; k < ls.Count; k++) { g.Mat[k] = ls[k].Groups[1].Value; g.Depth[k] = D(ls[k].Groups[2].Value); }
            Func<string, double[]> rg = t => { var mm = Regex.Match(b, "<" + t + " Min=\"([^\"]+)\" Max=\"([^\"]+)\""); return mm.Success ? new[] { D(mm.Groups[1].Value), D(mm.Groups[2].Value) } : new[] { -1e9, 1e9 }; };
            var h = rg("Height"); var la = rg("Latitude"); var sl = rg("Slope");
            g.H0 = h[0]; g.H1 = h[1]; g.La0 = la[0]; g.La1 = la[1]; g.S0 = sl[0]; g.S1 = sl[1]; _rules.Add(g);
        }
        // 2026-11-08: EVERY name this table can give is numbered here, once, in a fixed order. Ix used to number a name the first time a read met
        // it: the numbers then depended on which ground was read first (Bench: one read round the planet's centre changed every later read's
        // materials), and the plugin's Remap -- built from Names when the planet is made -- sent each name first met later to Stone.
        Ix("Stone"); Ix(_defSurf); Ix(_defSub); foreach (var rr in _rules) foreach (var mn in rr.Mat) Ix(mn); foreach (var sn in SeaNames) if (sn != null) Ix(sn);
        Ok = true;
        Note = "EarthLike rules (map value 0): " + _rules.Count + ", default surface " + _defSurf + " (" + _defSurfDepth + " m), under it " + _defSub
             + "; HillParams " + HillMin + ".." + HillMax + "; Biosphere land mixes " + LandCover.Materials.Length + " materials; climate " + _g.W + " x " + _g.H + "; sea " + SeaUp.ToString("0.0") + " m over R (Water's EarthLike datum)";
    }
    static double D(string s) { return double.Parse(s, CultureInfo.InvariantCulture); }

    /// <summary>The material at a point. local = metres from the body's centre; surf = the ground's radius over this point (m from the centre);
    /// depth = metres under the ground (>= 0); up = unit radial; normal = the ground's unit normal there.</summary>
    public byte At(Vector3D local, double surf, double depth, Vector3D up, Vector3D normal) { return At(local, surf, depth, up, normal, double.NaN); }
    /// <summary>2026-11-07 (plants): the game's rule height at this surface (m from the centre) -- the same EarthLike scale the materials use
    /// (see At), so the environment's plant rules (their Height ranges) sit at the same heights over the sea as the ground's materials.</summary>
    public double HeightNorm(double surf) { return ((surf - R) - SeaUp + GameSeaUp - HillMin * R) / ((HillMax - HillMin) * R); }
    /// <summary>2026-11-07 (plants): Biosphere's land biome (LandCover) at a surface point (up: unit direction; surf: m from the centre).</summary>
    public int Biome(Vector3D up, double surf) { var p = up * surf; return LandCover.BiomeAt(_g, p.X, p.Y, p.Z, surf - R); }
    /// <summary>lakeLevel: the level (m over R) of a lake or river standing over this ground (NaN none): its bed gets Biosphere's lake floor
    /// (LakeBed / LakeRock by slope), as the plugin gives a lake's floor.</summary>
    public byte At(Vector3D local, double surf, double depth, Vector3D up, Vector3D normal, double lakeLevel)
    {
        System.Threading.Interlocked.Increment(ref Calls);
        double cosSlope = MathHelper.Clamp(Vector3D.Dot(up, normal), -1, 1), slope = MathHelper.ToDegrees(Math.Acos(cosSlope));
        double lat = MathHelper.ToDegrees(Math.Asin(MathHelper.Clamp(up.Y, -1, 1)));
        // the game's rule height (ILDump 2026-11-07, GetLayeredMaterialForPosition): (sampled height - HillParams.Min x R) / ((Max - Min) x R).
        // Our ground is put on EarthLike's metre scale with the SAME HEIGHT OVER THE SEA (our sea -> EarthLike's sea, Water's datum), so the
        // rules' snow lines and forest bands sit at EarthLike's heights over the sea. (2026-11-07: relative to our own relief, all land above
        // 0.51 turned to snow: 61 % of the land.)
        double hNorm = ((surf - R) - SeaUp + GameSeaUp - HillMin * R) / ((HillMax - HillMin) * R);
        // 1. the game's answer (EarthLike rules, first match by file order)
        string game = null; bool ruled = false, isTop = false;   // isTop: in the rule's first layer (Biosphere swaps only the top layer)
        foreach (var r in _rules) if (r.Check(hNorm, Math.Abs(lat), slope))
        {
            ruled = true; double acc = 0;
            for (int k = 0; k < r.Mat.Length; k++) { acc += r.Depth[k]; if (depth < acc) { game = r.Mat[k]; isTop = k == 0; break; } }
            if (game == null) game = _defSub;
            break;
        }
        if (!ruled) { if (depth < _defSurfDepth) { game = _defSurf; isTop = true; } else game = _defSub; }
        double sea = R + SeaUp, ground = surf - R;
        if (depth < 2 && !double.IsNaN(lakeLevel) && lakeLevel > ground && surf >= sea)
        {
            var lk = _plan.Classify(WaterKind.Lake, (float)(lakeLevel - ground), (float)cosSlope);
            if (lk != SeabedKind.None) { System.Threading.Interlocked.Increment(ref Sea); return Tally(Ix(SeaNames[(int)lk])); }
        }
        // 2. Biosphere's sea floor (SeabedSwap.Kind + Index), on every point whose ground is under the sea, top layer only (2 m, as the plugin)
        if (depth < 2)
        {
            float wdepth = (float)(sea - surf);
            var kind = _plan.Classify(WaterKind.SaltSea, wdepth, (float)cosSlope);
            if (kind != SeabedKind.None)
            {
                double mean, warm, rain; _g.At(up.X, up.Y, up.Z, SeaUp, out mean, out warm, out rain);   // the sea surface's air (as the plugin)
                if (_plan.CoralBand(wdepth, (float)cosSlope) && _plan.CoralWater(mean)) kind = SeabedKind.CoralReef;
                else if (kind == SeabedKind.Kelp && !_plan.KelpWater(mean)) kind = SeabedKind.SubtidalRock;
                int ix = kind == SeabedKind.Kelp ? KelpIx(wdepth) : kind == SeabedKind.CoralReef ? (_plan.CoralZone(wdepth) == 0 ? 12 : _plan.CoralZone(wdepth) == 1 ? 14 : 15)
                       : kind == SeabedKind.SaltMarsh ? (_plan.MarshLow(wdepth) ? 10 : 9) : (int)kind;
                var b = Ix(SeaNames[ix]); System.Threading.Interlocked.Increment(ref Sea); return Tally(b);
            }
        }
        // 3. Biosphere's land swap: the game's soft top layer on dry ground, not steeper than 40 deg, not frost
        if (isTop && surf > sea && Soft.Contains(game) && slope <= MaxSlopeDeg)
        {
            var p = up * surf; int biome = LandCover.BiomeAt(_g, p.X, p.Y, p.Z, ground);
            if (biome != LandCover.Frost) { System.Threading.Interlocked.Increment(ref Swapped); return Tally(_landIx[LandCover.Pick(biome, p.X, p.Y, p.Z)]); }
        }
        System.Threading.Interlocked.Increment(ref GameKept); return Tally(Ix(game));
    }
    /// <summary>2026-11-07 (game log 14:53: 200 M material asks, 80 s of the reads; the mesher's time was 95 % our reads): everything At decides
    /// for ONE surface point (its rule, lake bed, sea floor, land swap) once; then any depth below that point is a lookup. For every depth
    /// Stack(...).At(depth) == At(local, surf, depth, up, normal, lakeLevel) (StreamSim --stackcheck compares them).</summary>
    public sealed class Column
    {
        public byte Wet = 0, Swap = 0; public byte[] LayerMat; public double[] LayerEnd; public byte Sub; public double TopEnd;
        public byte At(double depth)
        {
            if (depth < 2 && Wet != 0) return Wet;
            if (Swap != 0 && depth < TopEnd) return Swap;
            for (int k = 0; k < LayerEnd.Length; k++) if (depth < LayerEnd[k]) return LayerMat[k];
            return Sub;
        }
    }
    public Column Stack(double surf, Vector3D up, Vector3D normal, double lakeLevel)
    {
        System.Threading.Interlocked.Increment(ref Calls);
        var c = new Column();
        double cosSlope = MathHelper.Clamp(Vector3D.Dot(up, normal), -1, 1), slope = MathHelper.ToDegrees(Math.Acos(cosSlope));
        double lat = MathHelper.ToDegrees(Math.Asin(MathHelper.Clamp(up.Y, -1, 1)));
        double hNorm = ((surf - R) - SeaUp + GameSeaUp - HillMin * R) / ((HillMax - HillMin) * R);
        bool ruled = false; string firstMat = null;
        foreach (var r in _rules) if (r.Check(hNorm, Math.Abs(lat), slope))
        {
            ruled = true; double acc = 0; c.LayerMat = new byte[r.Mat.Length]; c.LayerEnd = new double[r.Mat.Length];
            for (int k = 0; k < r.Mat.Length; k++) { acc += r.Depth[k]; c.LayerEnd[k] = acc; c.LayerMat[k] = Ix(r.Mat[k]); }
            c.Sub = Ix(_defSub); c.TopEnd = r.Mat.Length > 0 ? r.Depth[0] : 0; firstMat = r.Mat.Length > 0 ? r.Mat[0] : null;
            break;
        }
        if (!ruled) { c.LayerMat = new[] { Ix(_defSurf) }; c.LayerEnd = new[] { _defSurfDepth }; c.Sub = Ix(_defSub); c.TopEnd = _defSurfDepth; firstMat = _defSurf; }
        double sea = R + SeaUp, ground = surf - R;
        // depth < 2: the lake bed, else the sea floor (At's order)
        if (!double.IsNaN(lakeLevel) && lakeLevel > ground && surf >= sea)
        {
            var lk = _plan.Classify(WaterKind.Lake, (float)(lakeLevel - ground), (float)cosSlope);
            if (lk != SeabedKind.None) c.Wet = Ix(SeaNames[(int)lk]);
        }
        if (c.Wet == 0)
        {
            float wdepth = (float)(sea - surf);
            var kind = _plan.Classify(WaterKind.SaltSea, wdepth, (float)cosSlope);
            if (kind != SeabedKind.None)
            {
                double mean, warm, rain; _g.At(up.X, up.Y, up.Z, SeaUp, out mean, out warm, out rain);
                if (_plan.CoralBand(wdepth, (float)cosSlope) && _plan.CoralWater(mean)) kind = SeabedKind.CoralReef;
                else if (kind == SeabedKind.Kelp && !_plan.KelpWater(mean)) kind = SeabedKind.SubtidalRock;
                int ix = kind == SeabedKind.Kelp ? KelpIx(wdepth) : kind == SeabedKind.CoralReef ? (_plan.CoralZone(wdepth) == 0 ? 12 : _plan.CoralZone(wdepth) == 1 ? 14 : 15)
                       : kind == SeabedKind.SaltMarsh ? (_plan.MarshLow(wdepth) ? 10 : 9) : (int)kind;
                c.Wet = Ix(SeaNames[ix]);
            }
        }
        // the land swap on the top layer
        if (surf > sea && firstMat != null && Soft.Contains(firstMat) && slope <= MaxSlopeDeg)
        {
            var p = up * surf; int biome = LandCover.BiomeAt(_g, p.X, p.Y, p.Z, ground);
            if (biome != LandCover.Frost) c.Swap = _landIx[LandCover.Pick(biome, p.X, p.Y, p.Z)];
        }
        return c;
    }

    int KelpIx(float depth) { int b = _plan.KelpBand(depth); return b == 0 ? 2 : b == 1 ? 5 : b == 14 ? 6 : 14 + b; }   // SeabedSwap.Index
    byte Tally(byte b) { System.Threading.Interlocked.Increment(ref Count[b]); return b; }
}
