// FishShader (2026-11-01, stage 2 of the fish): fish swim with a body wave drawn on the GPU, in every pass the game draws a mesh in
// (G-buffer, shadow depth, forward), so it shows the same in first and third person and in the fish's own shadow.
// HOW (measured from the game's own shader, Content/Shaders/Geometry/VertexTemplateBase.hlsli, 2026-11-01):
//   every mesh vertex goes through __prepare_interface; after instancing it does
//     if (windScale > 0) { position_instance.xyz += windScale*10*|wind|*sin(frameTime*windFrequency + x + centerOffset)*__normal; }
//   windScale/windFrequency are the model material's WindScaleAndFreq, copied unchanged into the object constants
//   (MyMeshMaterials1.ConvertImportDescToMeshMaterialInfo -> MyRenderableComponent.CreateRenderableProxyForPart, IL 2026-11-01: no clamp).
//   Our fish models carry a NEGATIVE WindScale: -(species row + 1) and WindFrequency = tail beats per second (a negative scale is never
//   used by the game). Each fish ENTITY gives its own phase and beat rate through its key colour (Render.ColorMaskHsv): x = phase in
//   beats, y = log2 of the rate multiplier (0 = the model's rate). Our fish materials carry an add-map whose alpha (colouring) is 0, so the
//   key colour never tints them (PixelUtilsMaterials.FeedOutputInternal: ColorizeGray(..., coloring = add.a)).
//   We add one branch in front of the game's: if (windScale < 0) bend the body sideways (local x) by
//     z(s,t) = L * A(s) * sin(2 pi (s/lambda - f t) + 2 pi k/4),  A(s) = a0 + a1 s + a2 s^2,  s = (z_local - z_snout)/L  (0 snout .. 1 tail)
//   and turn the normal with the slope, so the light follows the bend. L, lambda, z_snout, a0..a2 per species are a constant table in
//   the shader (Data/fish_waves.csv, from research: Di Santo et al. 2021 PNAS amplitude envelopes, wavelengths; see the ledger).
// ROUTE: the same as Hopeless Hydro's (Pixels.CompilePrefix / FogShader): a Harmony prefix on MyShaderCompiler.Compile(5) sees every
//   compile; a VERTEX shader whose include closure reaches Geometry/VertexTemplateBase.hlsli is written as ONE file with every include
//   pasted in and the template changed, and compiled through Compile(11). If ours fails, the game compiles its own: nothing loses its
//   shader, and fish are then stiff. Pixel shaders are never touched here (Hydro owns those it changes).
// What else this changes: nothing for any model without a negative WindScale (the game's branch is kept, byte for byte).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace HopelessBiosphere
{
    static class FishShader
    {
        internal const string Template = "Geometry/VertexTemplateBase.hlsli";
        internal const string Anchor = "\tif (windScale > 0)\n\t{\n\t\twindScale *= 10 * length(frame_.Foliage.wind_vec);";
        internal const string Marker = "HOPELESS SEABED FISH";
        // CROWD (2026-11-03, the GPU animal layer): a second branch where the game first copies the loaded vertex, BEFORE the instance
        // transform: a material with WindScale <= -1000 takes its position and normal from the vertex-animation texture (VAT) HS_Vat
        // (VS t45, bound by Game/Crowd.cs in a postfix on MyRenderingPass.Begin). code = -WindScale - 1000 picks the block; the table
        // HS_VatB[code] = (code, column, row, vertex count) is read from the VAT file's header (Mod/Models/HS_Crowd.vat). Phase: under the
        // game's generic instancing the per-instance colour mask (x = phase offset in cycles, y = log2 rate multiplier, w = vertex id
        // offset knob, 0 by default); for a single entity its key colour (x, y). Rate = the material's WindFrequency (cycles per second).
        internal const string CrowdDeclAnchor = "VertexShaderInterface __prepare_interface(";
        internal const string CrowdAnchor = "\tfloat4 position_object = __position_object;\n";
        internal const string CrowdMarker = "HOPELESS BIOSPHERE CROWD";
        internal const int VatSlot = 45;
        internal static int VatFrames = 30; internal static List<int[]> VatBlocks = new List<int[]>();   // (code, column, row, count)

        /// <summary>Reads the VAT header (magic "HSVAT1", W, H, F, n, n x (code, col, row, count)). Returns W, H.</summary>
        internal static int[] LoadVatHeader(Stream st)
        {
            var r = new BinaryReader(st); var magic = r.ReadBytes(8);
            if (magic[0] != (byte)'H' || magic[4] != (byte)'T' || magic[5] != (byte)'1') throw new InvalidDataException("not an HSVAT1 file");
            int w = r.ReadInt32(), h = r.ReadInt32(), f = r.ReadInt32(), n = r.ReadInt32(); var b = new List<int[]>();
            for (int i = 0; i < n; i++) b.Add(new[] { r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32() });
            VatFrames = f; VatBlocks = b; return new[] { w, h };
        }

        internal static string CrowdDecl()
        {
            var sb = new StringBuilder(); int n = 1; foreach (var b in VatBlocks) n = Math.Max(n, b[0] + 1);
            var t = new int[n][]; foreach (var b in VatBlocks) t[b[0]] = b;
            sb.Append("// ").Append(CrowdMarker).Append(": the vertex-animation texture and its block table (HopelessBiosphere FishShader.cs)\n");
            sb.Append("Texture2D<float4> HS_Vat : register(t").Append(VatSlot).Append(");\n");
            sb.Append("static const int HS_VatF = ").Append(VatFrames).Append(";\n");
            sb.Append("static const int4 HS_VatB[").Append(n).Append("] = {");
            for (int i = 0; i < n; i++) { var b = t[i] ?? new[] { i, 0, 0, 1 }; sb.Append(i == 0 ? "" : ",").Append("int4(").Append(b[0]).Append(',').Append(b[1]).Append(',').Append(b[2]).Append(',').Append(b[3]).Append(')'); }
            sb.Append("};\n");
            return sb.ToString();
        }

        internal static string CrowdBranch()
        {
            int n = 1; foreach (var b in VatBlocks) n = Math.Max(n, b[0] + 1);
            var sb = new StringBuilder();
            sb.Append("#if !defined(USE_MERGE_INSTANCING) && !defined(USE_VOXEL_DATA)\n");
            sb.Append("\tif (windScale < -999)   // ").Append(CrowdMarker).Append(": pose from the VAT\n\t{\n");
            sb.Append("\t\tuint hsC = min((uint)(-windScale - 1000 + 0.5), ").Append(n - 1).Append(");\n");
            sb.Append("\t\tint4 hsB = HS_VatB[hsC];\n");
            sb.Append("\t\tfloat4 hsK = 0;\n");
            sb.Append("#if defined(USE_GENERIC_INSTANCING)\n\t\thsK = __colormask;\n#elif !defined(USE_SIMPLE_INSTANCING)\n\t\thsK.xy = object_.key_color.xy;\n#endif\n");
            sb.Append("\t\tint hsV = clamp((int)sv_vertex_id - (int)round(hsK.w), 0, hsB.w - 1) + hsB.y;\n");
            sb.Append("\t\tfloat hsT = frac(frame_.frameTime * windFrequency * exp2(clamp(hsK.y, -3, 3)) + hsK.x) * HS_VatF;\n");
            sb.Append("\t\tint hsF0 = min((int)hsT, HS_VatF - 1); int hsF1 = (hsF0 + 1) % HS_VatF; float hsA = hsT - hsF0;\n");
            sb.Append("\t\tfloat3 hsP = lerp(HS_Vat.Load(int3(hsV, hsB.z + hsF0, 0)).xyz, HS_Vat.Load(int3(hsV, hsB.z + hsF1, 0)).xyz, hsA);\n");
            sb.Append("\t\tfloat3 hsN = lerp(HS_Vat.Load(int3(hsV, hsB.z + HS_VatF + hsF0, 0)).xyz, HS_Vat.Load(int3(hsV, hsB.z + HS_VatF + hsF1, 0)).xyz, hsA);\n");
            sb.Append("\t\tposition_object = float4(hsP, 1);\n");
            sb.Append("\t\t__normal = normalize(hsN + float3(0, 1e-6, 0));\n");
            sb.Append("\t}\n#endif\n");
            return sb.ToString();
        }
        internal static int Compiles, Failures, Skipped, Retries; internal static string LastError = "", Note = "not started", CrowdNote = "not patched yet";
        static MethodInfo _compile11; static string _root, _out;
        static readonly Dictionary<string, bool> _reaches = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        static readonly object _lock = new object();
        internal static List<float[]> Table = new List<float[]>();     // per species row: L, lambda, zSnout, a0, a1, a2

        /// <summary>The HLSL put in front of the game's sway branch. Pure: the tests call it with the same table.</summary>
        internal static string Branch(IList<float[]> rows)
        {
            var c = CultureInfo.InvariantCulture; var sb = new StringBuilder();
            int n = Math.Max(1, rows.Count);
            sb.Append("\t// ").Append(Marker).Append(": body wave (see HopelessBiosphere FishShader.cs)\n");
            sb.Append("\tstatic const float4 HS_FishP[").Append(n).Append("] = {");
            for (int i = 0; i < n; i++) { var r = i < rows.Count ? rows[i] : new float[] { 1, 1, 0, 0, 0, 0 }; sb.Append(i == 0 ? "" : ",").AppendFormat(c, "float4({0:R},{1:R},{2:R},{3:R})", r[0], r[1], r[2], r[3]); }
            sb.Append("};\n\tstatic const float2 HS_FishQ[").Append(n).Append("] = {");
            for (int i = 0; i < n; i++) { var r = i < rows.Count ? rows[i] : new float[] { 1, 1, 0, 0, 0, 0 }; sb.Append(i == 0 ? "" : ",").AppendFormat(c, "float2({0:R},{1:R})", r[4], r[5]); }
            sb.Append("};\n");
            sb.Append("\tif (windScale < 0 && windScale > -999)   // -999 and below: the crowd (VAT) codes, handled at the top\n\t{\n");
            sb.Append("\t\tfloat hsCode = -windScale - 1;\n");
            sb.Append("\t\tuint hsI = min((uint)floor(hsCode + 0.01), ").Append(n - 1).Append(");\n");
            sb.Append("\t\tfloat2 hsKey = 0;   // per fish: key colour x = phase (beats), y = log2 of the beat-rate multiplier (FishTest/ecosystem set it)\n");
            // the key colour is read only for single entities (our fish are MyEntity: object constants). Under simple instancing the game
            // fills __instance_keyColor only in some vertex layouts (its TRANSFER_VERTEX_COMPONENTS macro); reading it elsewhere was X4000
            // "used without having been completely initialized" (v0.18.0 in game: 10 variants fell back to the game's shader). Instanced
            // meshes are never our fish, so they get key 0.
            sb.Append("#if !defined(USE_SIMPLE_INSTANCING) && !defined(USE_MERGE_INSTANCING)\n\t\thsKey = object_.key_color.xy;\n#endif\n");
            sb.Append("\t\tfloat hsPhase = (frac(hsCode + 0.01) + hsKey.x) * 6.2831853;\n");
            sb.Append("\t\tfloat hsF = windFrequency * exp2(clamp(hsKey.y, -2, 2));\n");
            sb.Append("\t\tfloat4 hsP = HS_FishP[hsI]; float2 hsQ = HS_FishQ[hsI];\n");
            sb.Append("\t\tfloat hsS = saturate((position_instance.z - hsP.z) / hsP.x);\n");
            sb.Append("\t\tfloat hsA = hsP.w + hsQ.x * hsS + hsQ.y * hsS * hsS;\n");
            sb.Append("\t\tfloat hsArg = 6.2831853 * (hsS / hsP.y - hsF * frame_.frameTime) + hsPhase;\n");
            sb.Append("\t\tposition_instance.x += hsP.x * hsA * sin(hsArg);\n");
            sb.Append("\t\tfloat hsSlope = hsA * cos(hsArg) * 6.2831853 / hsP.y + (hsQ.x + 2 * hsQ.y * hsS) * sin(hsArg);   // d(lateral)/d(z)\n");
            sb.Append("\t\t__normal = normalize(float3(__normal.x - hsSlope * __normal.z, __normal.y, __normal.z + hsSlope * __normal.x));\n");
            sb.Append("\t}\n\telse\n");
            return sb.ToString();
        }

        /// <summary>The template with our branch in front of the game's. null when the anchor is not there (game changed).</summary>
        internal static string PatchTemplate(string src, IList<float[]> rows, out string why)
        {
            string s = src.Replace("\r\n", "\n");
            int i = s.IndexOf(Anchor, StringComparison.Ordinal);
            if (i < 0) { why = "the wind sway block is not where it was measured (game update?)"; return null; }
            if (s.IndexOf(Anchor, i + 1, StringComparison.Ordinal) >= 0) { why = "the wind sway block is there twice"; return null; }
            s = s.Substring(0, i) + Branch(rows) + s.Substring(i);
            if (Plugin.Settings != null && !Plugin.Settings.CrowdOn) { CrowdNote = "crowd.on = 0: no crowd branch"; why = null; return s; }
            int d = s.IndexOf(CrowdDeclAnchor, StringComparison.Ordinal), c = s.IndexOf(CrowdAnchor, StringComparison.Ordinal);
            if (d < 0 || c < 0 || s.IndexOf(CrowdAnchor, c + 1, StringComparison.Ordinal) >= 0 || s.IndexOf(CrowdDeclAnchor, d + 1, StringComparison.Ordinal) >= 0)
            { why = null; CrowdNote = "the crowd anchors are not where they were measured (game update?): crowd animals do not move"; return s; }
            c += CrowdAnchor.Length;
            s = s.Substring(0, c) + CrowdBranch() + s.Substring(c);
            s = s.Substring(0, d) + CrowdDecl() + s.Substring(d);
            CrowdNote = "crowd branch in (" + VatBlocks.Count + " VAT blocks)";
            why = null; return s;
        }

        static readonly Regex Inc = new Regex("^\\s*#\\s*include\\s*([\"<])([^\">]+)[\">]", RegexOptions.Multiline);
        static string Resolve(string name, string dir, bool system, string root)
        {
            string a = Path.Combine(dir, name), b = Path.Combine(root, name);
            if (!system && File.Exists(a)) return a; if (File.Exists(b)) return b; if (File.Exists(a)) return a; return null;
        }
        static string Rel(string full, string root) { return full.Substring(root.Length).TrimStart('/', '\\').Replace('\\', '/'); }

        /// <summary>Whether a file's include closure reaches the template.</summary>
        internal static bool Reaches(string file, string root, HashSet<string> seen = null)
        {
            seen = seen ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!seen.Add(file)) return false;
            if (string.Equals(Rel(file, root), Template, StringComparison.OrdinalIgnoreCase)) return true;
            string text; try { text = File.ReadAllText(file); } catch { return false; }
            foreach (Match m in Inc.Matches(text))
            {
                var r = Resolve(m.Groups[2].Value, Path.GetDirectoryName(file), m.Groups[1].Value == "<", root);
                if (r != null && Reaches(r, root, seen)) return true;
            }
            return false;
        }

        /// <summary>One file with every include pasted in (fxc order: "" next to the including file then the root; <> the root),
        /// the template replaced by ours. Includes it cannot find stay as they are.</summary>
        internal static string Paste(string file, string root, string patchedTemplate, int depth = 0)
        {
            if (depth > 40) throw new InvalidOperationException("include depth over 40 at " + file);
            string text = File.ReadAllText(file).Replace("\r\n", "\n");
            if (string.Equals(Rel(file, root), Template, StringComparison.OrdinalIgnoreCase)) text = patchedTemplate;
            return Inc.Replace(text, m =>
            {
                var r = Resolve(m.Groups[2].Value, Path.GetDirectoryName(file), m.Groups[1].Value == "<", root);
                if (r == null) return m.Value;
                return "\n// ---- " + Rel(r, root) + "\n" + Paste(r, root, patchedTemplate, depth + 1) + "\n// ---- end " + Rel(r, root) + "\n";
            });
        }

        internal static void LoadTable(Stream csv)
        {
            var rows = new List<float[]>();
            using (var rd = new StreamReader(csv))
            {
                string line;
                while ((line = rd.ReadLine()) != null)
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    var p = line.Split(new[] { ',' }); if (p.Length < 8) continue;          // row,species,L,lambda,zSnout,a0,a1,a2
                    rows.Add(new[] { 2, 3, 4, 5, 6, 7 }.Select(k => float.Parse(p[k], CultureInfo.InvariantCulture)).ToArray());
                }
            }
            Table = rows;
        }

        static bool IsVertex(object profile) { var s = profile == null ? "" : profile.ToString().ToLowerInvariant(); return s.Contains("vs") || s.Contains("vertex"); }

        [HarmonyPatch]
        static class CompilePatch
        {
            static bool Prepare()
            {
                var t = AccessTools.TypeByName("VRageRender.MyShaderCompiler");
                if (t == null) { Note = "MyShaderCompiler not found: fish do not bend"; Plugin.Log("fish shader: " + Note); return false; }
                var all = t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _compile11 = all.FirstOrDefault(x => x.Name == "Compile" && x.GetParameters().Length == 11 && x.ReturnType == typeof(byte[]));
                if (_compile11 == null) { Note = "MyShaderCompiler.Compile(11) not found: fish do not bend"; Plugin.Log("fish shader: " + Note); return false; }
                try
                {
                    var res = typeof(FishShader).Assembly.GetManifestResourceStream("HS/Data/fish_waves.csv");
                    if (res != null) LoadTable(res);
                }
                catch (Exception ex) { Plugin.Log("fish shader: wave table not read: " + ex.Message); }
                try
                {
                    var vat = Path.Combine(Plugin.Folder, "Mod", "Models", "HS_Crowd.vat");
                    if (File.Exists(vat)) using (var st = File.OpenRead(vat)) LoadVatHeader(st);
                    Plugin.Log("crowd shader: VAT header " + (File.Exists(vat) ? VatBlocks.Count + " blocks, " + VatFrames + " frames" : "MISSING (" + vat + "): crowd animals stand still"));
                }
                catch (Exception ex) { Plugin.Log("crowd shader: VAT header not read: " + ex.Message); Probe.Error("crowd.vat_header", ex); }
                Note = "waiting for the first mesh vertex shader (" + Table.Count + " species rows)";
                return true;
            }
            static MethodBase TargetMethod()
            {
                var t = AccessTools.TypeByName("VRageRender.MyShaderCompiler");
                return t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    .First(x => x.Name == "Compile" && x.GetParameters().Length == 5 && x.GetParameters()[0].ParameterType == typeof(string) && x.ReturnType == typeof(byte[]));
            }
            // parameter names as in the game (measured by Hopeless Hydro's Pixels.CompilePrefix on the same method)
            static bool Prefix(string filepath, object macros, object profile, string sourceDescriptor, bool invalidateCache, ref byte[] __result)
            {
                try
                {
                    if ((!Plugin.Settings.FishSwim && !Plugin.Settings.CrowdOn) || !IsVertex(profile) || string.IsNullOrEmpty(filepath)) return true;
                    string full = Path.GetFullPath(filepath);
                    if (_root == null)
                    {
                        int k = full.Replace('\\', '/').LastIndexOf("/Shaders/", StringComparison.OrdinalIgnoreCase);
                        if (k < 0) return true;
                        _root = full.Substring(0, k + 8);
                        _out = Path.Combine(Plugin.Folder, "shaders"); Directory.CreateDirectory(_out);
                    }
                    bool reach;
                    lock (_lock) if (!_reaches.TryGetValue(full, out reach)) _reaches[full] = reach = Reaches(full, _root);
                    if (!reach) { Skipped++; return true; }
                    string why; var tpl = PatchTemplate(File.ReadAllText(Path.Combine(_root, Template)), Table, out why);
                    if (tpl == null) { Note = why + ": fish do not bend"; return true; }
                    string pasted = "// HopelessBiosphere: " + Rel(full, _root) + " with " + Template + " carrying the fish body wave\n" + Paste(full, _root, tpl);
                    string ours = Path.Combine(_out, Rel(full, _root).Replace('/', '_'));
                    lock (_lock) { if (!File.Exists(ours) || File.ReadAllText(ours) != pasted) File.WriteAllText(ours, pasted); }
                    var args = new object[] { ours, macros, profile, "HopelessBiosphere/" + Rel(full, _root), true, invalidateCache, false, null, null, false, false };
                    byte[] bytes;
                    try { bytes = (byte[])_compile11.Invoke(null, args); }
                    catch (TargetInvocationException)            // v0.16 in game: 10 of 92 threw (not seen offline); try once more, one at a time,
                    {                                            // in case two render threads met on the same file; a second throw is logged below
                        Retries++; args = new object[] { ours, macros, profile, "HopelessBiosphere/" + Rel(full, _root), true, invalidateCache, false, null, null, false, false };
                        lock (_lock) bytes = (byte[])_compile11.Invoke(null, args);
                    }
                    if (bytes == null)
                    {
                        Failures++; LastError = Rel(full, _root) + ": " + (args[7] as string);
                        if (Failures <= 5) Plugin.Log("fish shader: FAILED for " + LastError + " -- the game's own is used");
                        return true;
                    }
                    Compiles++; __result = bytes;
                    Note = Compiles + " mesh vertex shaders carry the fish wave, " + Failures + " failed (game's own used), " + Retries + " retried";
                    if (Compiles <= 2) Plugin.Log("fish shader: " + Rel(full, _root) + " compiled with the fish wave (" + bytes.Length + " B)");
                    return false;
                }
                catch (Exception ex)
                {
                    var e = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                    Failures++; LastError = Path.GetFileName(filepath ?? "") + ": " + e.GetType().Name + ": " + e.Message;
                    if (Failures <= 5) Plugin.Log("fish shader: FAILED (exception) for " + LastError + " -- the game's own is used");   // probe: name every failure
                    Probe.Error("fish_shader.compile", e);
                    return true;
                }
            }
        }
    }
}
