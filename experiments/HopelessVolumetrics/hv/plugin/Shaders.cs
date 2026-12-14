// The one place HopelessVolumetrics touches the renderer.
//
// WHY THIS SPLICES INSTEAD OF SWAPPING THE PATH
// The first version simply pointed MyShaderCompiler.Compile at our own copy of
// Clouds.hlsl. That lost a fight: HopelessWater ALSO rewrites that compile,
// flattening the whole include closure of Transparent/Clouds/Clouds.hlsl into a
// 284 KB file with its own fog pasted in, and redirecting to that. Whichever
// prefix ran last won, and when Water won, KEEN'S pixel shader compiled while
// our cloud-layer patch had already replaced Color with (slabLo, slabHi,
// coverBias, density). Keen's shader reads Color.xyz as an RGB tint, so
// (60800, 62600, -0.1) saturated red and green and clamped blue to zero.
// That is why the clouds came out yellow: our slab radii painted as a colour.
//
// So we do not fight for the path. We take whatever source the chain has
// settled on and replace only its __pixel_shader, which means Water's fog
// survives and composes with our march.
//
// WHERE WE PATCH
// The ELEVEN-argument Compile overload, not the five-argument one. The chain is
//   Compile(ref MyShaderCompilationInfo, bool)      builds the path
//     -> Compile(string path, ShaderMacro[], profile, name, bool)
//       -> Compile(string path, ..., 11 args)       normalizes, caches, compiles
// Water redirects at the five-arg level. Patching the eleven-arg puts us
// strictly downstream of any path rewriting, so we see the final source and
// nobody can overwrite us afterwards.
//
// The precompiled cache is keyed off the path inside the eleven-arg, after our
// prefix, so our file misses the cache and really gets compiled.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;

namespace HopelessVolumetrics.Plugin
{
    internal static class Shaders
    {
        internal const string PayloadBegin = "// ===================== HV PAYLOAD BEGIN =====================";
        internal const string PayloadEnd   = "// ====================== HV PAYLOAD END ======================";
        internal const string Marker       = "HOPELESS VOLUMETRICS SPLICE";

        const string AnchorAlpha = "Texture2D<float> AlphamaskTexture : register(t1);";
        const string AnchorAlphaNew = "Texture2D<float4> AlphamaskTexture : register(t1);";
        const string AnchorPs = "void __pixel_shader(PsInput input, out float4 output : SV_Target0)";

        /// <summary>The one line in the engine's deferred directional-light
        /// pass that adds the sun to every lit surface in the scene. Multiply
        /// it and clouds shadow the ground - and the ships, and everything else
        /// the sun lights, which is correct.</summary>
        const string AnchorSun =
            "shaded += MainDirectionalLight(input) * shadow * lightAO;";

        static bool s_patched;
        static bool s_warnedShadow;
        static int s_hits, s_skipped, s_failed;
        static string s_lastSeen, s_lastError, s_dir;
        static readonly Dictionary<string, string> s_cache = new Dictionary<string, string>();

        internal static int Hits { get { return s_hits; } }
        internal static int Skipped { get { return s_skipped; } }
        internal static int Failed { get { return s_failed; } }
        internal static bool Patched { get { return s_patched; } }
        internal static string LastSeen { get { return s_lastSeen; } }
        internal static string LastError { get { return s_lastError; } }
        internal static string Dir { get { return s_dir; } }

        /// <summary>The part of our HLSL that gets spliced in. Kept as one
        /// contiguous block so it can drop into anyone's copy of the file.</summary>
        internal static string Payload()
        {
            var src = ShaderSource.CloudsHlsl;
            int a = src.IndexOf(PayloadBegin, StringComparison.Ordinal);
            int b = src.IndexOf(PayloadEnd, StringComparison.Ordinal);
            if (a < 0 || b <= a) return null;
            return src.Substring(a, b - a);
        }

        /// <summary>True when this path is the cloud shader, in anyone's copy.
        /// HopelessWater flattens the name to Transparent_Clouds_Clouds.hlsl,
        /// so matching only the original directory layout misses it.</summary>
        internal static bool IsCloudShader(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            var p = path.Replace('/', '\\');
            if (p.EndsWith(@"Transparent\Clouds\Clouds.hlsl", StringComparison.OrdinalIgnoreCase)) return true;
            var leaf = Path.GetFileName(p);
            return leaf.Equals("Transparent_Clouds_Clouds.hlsl", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True when this path is the engine's deferred directional
        /// light shader, in anyone's copy. HopelessWater flattens shader names,
        /// so the flattened spelling is matched too - the same lesson as
        /// IsCloudShader, learned once and applied here without having to
        /// learn it again.</summary>
        internal static bool IsLightShader(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            var p = path.Replace('/', '\\');
            if (p.EndsWith(@"Lighting\LightDir.hlsl",
                           StringComparison.OrdinalIgnoreCase)) return true;
            var leaf = Path.GetFileName(p);
            return leaf.Equals("Lighting_LightDir.hlsl",
                               StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The shadow payload, from the embedded Shadow_HV.hlsl.
        /// Whole file, because unlike the cloud payload it has no engine code
        /// around it to splice between.</summary>
        internal static string ShadowPayload()
        {
            return ShaderSource.ShadowHlsl;
        }

        /// <summary>Splice cloud shadows into the light pass.
        ///
        /// Two edits, and it refuses rather than guessing if either anchor is
        /// not found exactly once. A light pass that compiled but shadowed the
        /// wrong thing would be far worse than one that was left alone: the
        /// sun is the brightest thing in the frame.
        ///
        /// The albedo goes in as a luminance, because the transmittance's
        /// surface-albedo term is a broadband quantity - light bouncing between
        /// the ground and the cloud base, which is why snow shadows so much
        /// less than bare rock.</summary>
        internal static string SpliceLight(string src, out string error)
        {
            error = null;
            if (src == null) { error = "source was null"; return null; }
            if (src.IndexOf(Marker, StringComparison.Ordinal) >= 0)
            { error = "already spliced"; return null; }
            var payload = ShadowPayload();
            if (string.IsNullOrEmpty(payload))
            { error = "shadow payload is empty"; return null; }

            int sunCount = Count(src, AnchorSun);
            if (sunCount != 1)
            { error = "expected 1 directional-light line, found " + sunCount;
              return null; }
            int psCount = Count(src, "void __pixel_shader(");
            if (psCount != 1)
            { error = "expected 1 __pixel_shader, found " + psCount;
              return null; }

            // THE ANCHOR IS REPLACED BEFORE THE PAYLOAD GOES IN, and the
            // order is not a style choice. Shadow_HV.hlsl's own header quotes
            // this very line to explain what it attaches to, so a replace run
            // over the spliced text matches the comment as well and rewrites
            // the documentation into something that reads like code. Caught by
            // splicing the engine's real file and finding the edit had landed
            // twice. Edit first, then append: the payload can then say
            // whatever it likes about the line it hooks.
            src = src.Replace(AnchorSun,
                "shaded += MainDirectionalLight(input) * shadow * lightAO"
                + " * HvCloudShadow(input.position,"
                + " -frame_.Light.directionalLightVec,"
                + " dot(input.albedo, float3(0.2126, 0.7152, 0.0722)));");

            int sig = src.IndexOf("void __pixel_shader(",
                                   StringComparison.Ordinal);
            var sb = new StringBuilder(src.Length + payload.Length + 512);
            sb.Append(src, 0, sig);
            sb.Append("// ").Append(Marker).Append(" - ")
              .Append(Brand.Credit).Append('\n');
            sb.Append(ShadowDefines());
            sb.Append(payload);
            sb.Append('\n');
            sb.Append(src, sig, src.Length - sig);
            return sb.ToString();
        }

        static int EndOfFunction(string s, int sigStart)
        {
            int open = s.IndexOf('{', sigStart);
            if (open < 0) return -1;
            int depth = 0;
            for (int i = open; i < s.Length; i++)
            {
                if (s[i] == '{') depth++;
                else if (s[i] == '}') { depth--; if (depth == 0) return i + 1; }
            }
            return -1;
        }

        /// <summary>Returns the spliced source, or null with a reason set.
        /// Deliberately refuses rather than guessing if an anchor is missing or
        /// ambiguous - a half-spliced shader is worse than no change at all.</summary>
        internal static string Splice(string src, out string error)
        {
            error = null;
            if (src == null) { error = "source was null"; return null; }
            if (src.IndexOf(Marker, StringComparison.Ordinal) >= 0) { error = "already spliced"; return null; }

            var payload = Payload();
            if (payload == null) { error = "payload markers missing from the embedded shader"; return null; }

            int alphaCount = Count(src, AnchorAlpha);
            if (alphaCount != 1) { error = "expected 1 alphamask declaration, found " + alphaCount; return null; }
            int psCount = Count(src, AnchorPs);
            if (psCount != 1) { error = "expected 1 __pixel_shader, found " + psCount; return null; }

            // Our atlas is R16G16; the stock declaration is single channel.
            src = src.Replace(AnchorAlpha, AnchorAlphaNew);

            int sig = src.IndexOf(AnchorPs, StringComparison.Ordinal);
            int end = EndOfFunction(src, sig);
            if (end < 0) { error = "could not find the end of __pixel_shader"; return null; }

            var sb = new StringBuilder(src.Length + payload.Length + 512);
            sb.Append(src, 0, sig);
            sb.Append("// ").Append(Marker).Append(" - ").Append(Brand.Credit).Append('\n');
            sb.Append("// The pixel shader below replaces the one that was here.\n");
            // Parameters are injected here, NOT passed through the layer's Color.
            // MyCloudRenderer::Render multiplies Color by the fade and by
            // CloudsIntensityMultiplier before the shader sees it, which silently
            // scaled our coverage bias until saturate() clamped the coverage to
            // zero and every ray came back empty. Layers.cs stays the one source
            // of truth for these numbers.
            sb.Append(Defines());
            sb.Append(payload);
            sb.Append('\n');
            sb.Append(src, end, src.Length - end);
            return sb.ToString();
        }

        /// <summary>The numbers the shader needs, as #defines. Invariant
        /// culture so a comma never arrives where HLSL expects a point.</summary>
        internal static string Defines()
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("#define HV_COVER_SCALE ").Append(Layers.CoverScale.ToString("F4", c)).Append('\n');

            // EVERYTHING ELSE COMES OUT OF THE SIMULATION.
            //
            // The shader used to carry its own cloud: a hand-made vertical
            // gradient, a cloud top chosen by a lerp, and an extinction constant
            // of 0.055 that I tuned until a screenshot looked acceptable. All
            // three are gone. What goes in now is the liquid water profile a
            // lifted parcel actually produces, the droplet population the air
            // carries, the freezing level, and the wind.
            //
            // Formatted by HopelessVolumetrics.Defines - the same method the
            // CPU reference renderer reads, so the game and the preview cannot
            // disagree about what the sky is.
            sb.Append(HopelessVolumetrics.Defines.ToHlsl(
                Layers.NominalSeaLevel, Layers.Profile, Layers.NightProfile,
                Layers.Wind, Layers.MidDeck, Layers.HighDeck, Layers.Storm,
                Layers.Flash));
            return sb.ToString();
        }

        /// <summary>The numbers the shadow needs, as #defines.
        ///
        /// ONE OF THESE IS NOT YET REAL and it is the one that matters:
        /// HV_PLANET_CENTRE. The light pass is a fullscreen pass with no entity
        /// behind it, so unlike the cloud pass it is handed no planet
        /// transform, and the engine's frame constants carry no planet position
        /// either - checked, there is nothing of the sort in Frame.hlsli. Until
        /// Layers captures the centre of the planet the camera is near and
        /// forces a recompile when it changes, this emits the origin, and a
        /// shadow computed about the origin is a shadow in the wrong place. So
        /// Layers.ShadowReady gates the splice: with no centre, the light pass
        /// is left exactly as the engine wrote it.</summary>
        internal static string ShadowDefines()
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            var p = Layers.PlanetCentre;
            sb.Append("#define HV_PLANET_CENTRE float3(")
              .Append(p.X.ToString("F1", c)).Append(", ")
              .Append(p.Y.ToString("F1", c)).Append(", ")
              .Append(p.Z.ToString("F1", c)).Append(")\n");
            double sea = Layers.SeaLevel > 1000.0 ? Layers.SeaLevel
                                                   : Layers.NominalSeaLevel;
            sb.Append("#define HV_SHADOW_SHELL ")
              .Append((sea + Layers.Profile.TopM).ToString("F1", c))
              .Append('\n');
            sb.Append("#define HV_SHADOW_TAU ")
              .Append(Layers.Profile.VerticalOpticalDepth().ToString("F4", c))
              .Append('\n');
            sb.Append("#define HV_SHADOW_THICK ")
              .Append(Math.Max(Layers.Profile.TopM - Layers.Profile.BaseM, 1.0)
                          .ToString("F1", c)).Append('\n');
            sb.Append("#define HV_SHADOW_WIDTH ")
              .Append(HopelessVolumetrics.CloudSize.ModeWidthM
                          .ToString("F1", c)).Append('\n');
            sb.Append("#define HV_SHADOW_FIELD_COVER ")
              .Append((HopelessVolumetrics.Defines.LowShare
                       * HopelessVolumetrics.CloudField.IsccpCloudAmount)
                          .ToString("F4", c)).Append('\n');
            sb.Append("#define HV_COVER_OFFSET ")
              .Append(Layers.CoverOffset.ToString("F4", c)).Append('\n');
            sb.Append("#define HV_CLEAR_DIFFUSE ")
              .Append(HopelessVolumetrics.CloudShadow.ClearSkyDiffuseFraction
                          .ToString("F4", c)).Append('\n');
            return sb.ToString();
        }

        /// <summary>Drop the spliced-file cache, so the next compile of
        /// anything re-splices with current defines. Called when the planet
        /// changes, because the shadow's planet centre is baked in as a define.
        ///
        /// IT ONLY HELPS A LATER COMPILE. Shaders are compiled once, so if the
        /// light pass was already built this does not rebuild it - the engine
        /// has to ask again. Said rather than implied.</summary>
        internal static void Forget()
        {
            s_cache.Clear();
            s_warnedShadow = false;
        }

        static int Count(string hay, string needle)
        {
            int n = 0, i = 0;
            while ((i = hay.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        static string Sha8(string s)
        {
            using (var h = SHA256.Create())
            {
                var b = h.ComputeHash(Encoding.UTF8.GetBytes(s));
                var sb = new StringBuilder();
                for (int i = 0; i < 4; i++) sb.Append(b[i].ToString("x2"));
                return sb.ToString();
            }
        }

        internal static string Folder
        {
            get
            {
                if (s_dir == null)
                {
                    s_dir = Path.Combine(Log.Folder, "shaders");
                    try { Directory.CreateDirectory(s_dir); } catch { }
                }
                return s_dir;
            }
        }

        internal static bool Apply(Harmony harmony)
        {
            if (s_patched) return true;
            try
            {
                var target = FindCompile11();
                if (target == null)
                {
                    Log.Line("ERROR: could not resolve the 11-argument MyShaderCompiler.Compile. Nothing patched.");
                    return false;
                }
                var prefix = new HarmonyMethod(
                    typeof(Shaders).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic));
                // Run last: another plugin may rewrite the path before us, and we
                // want to see whatever it settled on.
                prefix.priority = Priority.Last;
                harmony.Patch(target, prefix);
                s_patched = true;
                Log.Line("patched the 11-argument " + target.DeclaringType.FullName + ".Compile (priority Last)");
                Log.Line("spliced shaders are written to " + Folder);
                return true;
            }
            catch (Exception e) { Log.Ex("Shaders.Apply", e); return false; }
        }

        internal static MethodBase FindCompile11()
        {
            var t = AccessTools.TypeByName("VRageRender.MyShaderCompiler");
            var profile = AccessTools.TypeByName("VRageRender.MyShaderProfile");
            var macro = AccessTools.TypeByName("SharpDX.Direct3D.ShaderMacro");
            if (t == null || profile == null || macro == null) return null;
            return AccessTools.Method(t, "Compile", new Type[]
            {
                typeof(string), macro.MakeArrayType(), profile, typeof(string),
                typeof(bool), typeof(bool),
                typeof(bool).MakeByRefType(), typeof(string).MakeByRefType(),
                typeof(string).MakeByRefType(),
                typeof(bool), typeof(bool)
            });
        }

        static void Prefix(ref string __0)
        {
            try
            {
                bool cloud = IsCloudShader(__0);
                bool light = !cloud && IsLightShader(__0);
                if (!cloud && !light) return;
                // THE LIGHT PASS IS LEFT ALONE UNTIL THE SHADOW HAS A PLANET
                // CENTRE. A shadow computed about the origin would darken the
                // wrong half of every lit surface in the scene, which is a far
                // worse failure than no shadow at all, so this is a refusal and
                // not a fallback.
                if (light && !Layers.ShadowReady)
                {
                    s_lastSeen = __0;
                    s_skipped++;
                    if (!s_warnedShadow)
                    {
                        s_warnedShadow = true;
                        Log.Line("cloud shadows: light pass seen at " + __0
                                 + " but skipped - no planet centre yet"
                                 + " (Layers.PlanetCentre is unset)");
                    }
                    return;
                }
                s_lastSeen = __0;

                string outPath;
                if (s_cache.TryGetValue(__0, out outPath))
                {
                    if (outPath == null) { s_skipped++; return; }
                    __0 = outPath; s_hits++; return;
                }

                string src;
                try { src = File.ReadAllText(__0); }
                catch (Exception e)
                {
                    s_cache[__0] = null; s_failed++; s_lastError = "read failed: " + e.Message;
                    Log.Line("ERROR: could not read " + __0 + ": " + e.Message);
                    return;
                }

                string err;
                var spliced = light ? SpliceLight(src, out err)
                                    : Splice(src, out err);
                if (spliced == null)
                {
                    s_cache[__0] = null;
                    if (err == "already spliced") { s_skipped++; return; }
                    s_failed++; s_lastError = err;
                    Log.Line("ERROR: splice refused for " + __0 + ": " + err);
                    return;
                }

                // Name the file after the SPLICED CONTENT, not the source path.
                // Keying on the path meant a new plugin version reused the old
                // filename, which lets a path-keyed shader cache hand back the
                // previous build and makes every diagnostic ambiguous.
                var dest = Path.Combine(Folder,
                    (light ? "LightDir_HV_" : "Clouds_HV_")
                    + Sha8(spliced) + ".hlsl");
                File.WriteAllText(dest, spliced);
                s_cache[__0] = dest;
                __0 = dest;
                s_hits++;
                Log.Line("spliced " + src.Length + " chars -> " + spliced.Length + " chars; source was "
                         + __0 + "; built from " + s_lastSeen);
            }
            catch (Exception e)
            {
                s_failed++; s_lastError = e.Message;
                try { Log.Ex("Shaders.Prefix", e); } catch { }
            }
        }
    }
}
