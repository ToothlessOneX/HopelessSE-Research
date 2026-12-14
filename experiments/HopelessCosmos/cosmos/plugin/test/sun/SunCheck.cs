// SunCheck: Hopeless Sun's physics from the BUILT DLL, and its shader on a real Direct3D 11 device (gpu/sunps.exe under wine, the game's
// own d3dcompiler_47.dll). Every expected value is worked out here from the formula it cites.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using VRageMath;
using HopelessCosmos;

static class SunCheck
{
    static int fails;
    // "to a pixel" at Hopeless Sun's 34 px disc radius is 3 % of the radius; Cosmos keeps that share for any disc size
    static int Tol(double rPx) { return Math.Max(1, (int)Math.Round(rPx * 0.03)); }
    static void Check(string name, bool ok, string detail) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + "  " + detail); if (!ok) fails++; }

    static Atmo EarthLike(Vector3D centre, double R)
    {
        var a = new Atmo { Centre = centre, PlanetR = R, AtmoR = R * 1.75, Name = "EarthLike" };
        SunPhysics.EarthLikeSettings(a); a.MieG = 0.9998;
        return a;
    }

    static int Main(string[] args)
    {
        // Hopeless Cosmos: COSMOS_DISC_DEG=<disc diameter> runs every check with the physical sun's size (SunPhysics.AngularRadius is set per frame in game)
        { var e = Environment.GetEnvironmentVariable("COSMOS_DISC_DEG"); double dd; if (e != null && double.TryParse(e, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out dd)) { SunPhysics.AngularRadius = dd / 2 * Math.PI / 180; Console.WriteLine("disc " + dd + " deg across (Hopeless Cosmos)"); } }
        // ---------------------------------------------------------------- the physics
        var rgb = SunPhysics.SunRgb; double Y = 0.2126 * rgb.X + 0.7152 * rgb.Y + 0.0722 * rgb.Z;
        Check("the Sun's colour: a 5772 K blackbody in linear sRGB, luminance 1, warmer than white (R > G > B)", Math.Abs(Y - 1) < 0.02 && rgb.X > rgb.Y && rgb.Y > rgb.Z && rgb.Z > 0.8,
              rgb.X.ToString("0.000") + ", " + rgb.Y.ToString("0.000") + ", " + rgb.Z.ToString("0.000") + " (Y " + Y.ToString("0.000") + ")");
        var d65 = SunPhysics.BlackbodyRgb(6504);
        Check("control: a 6504 K blackbody (near D65) comes out nearly white", Math.Abs(d65.X / d65.Z - 1) < 0.08 && Math.Abs(d65.Y / d65.Z - 1) < 0.05, d65.X.ToString("0.000") + ", " + d65.Y.ToString("0.000") + ", " + d65.Z.ToString("0.000"));
        double l465 = SunPhysics.Ld(465, 0), l611 = SunPhysics.Ld(611, 0);
        Check("limb darkening: 1 at the centre, the blue limb darker than the red (quadratic law)", SunPhysics.Ld(549, 1) == 1 && l465 < l611 && l611 < 0.35 && l465 > 0.1, "limb 465 nm " + l465.ToString("0.000") + ", 611 nm " + l611.ToString("0.000"));
        // Spencer's PSF is per steradian and integrates to 1 over the field (theta in degrees: 1 sr = (180/pi)^2 deg^2)
        double sum = 0; for (double t = 1e-5; t < 90; ) { double dt = 1e-5 * Math.Max(1, t * 100); sum += (0.384 * 2.61e6 * Math.Exp(-(t / 0.02) * (t / 0.02)) + SunPhysics.SpencerHalo(t)) * 2 * Math.PI * t * dt; t += dt; }
        double sr = sum / Math.Pow(180 / Math.PI, 2);
        Check("the glare's PSF (Spencer et al. 1995) integrates to 1 over the field (per steradian)", Math.Abs(sr - 1) < 0.01, "integral " + sr.ToString("0.0000"));
        Check("Kasten & Young's air mass: 1 overhead, 2 at 60 degrees from the zenith, 38 at the horizon", Math.Abs(SunPhysics.AirMass(90) - 1) < 0.002 && Math.Abs(SunPhysics.AirMass(30) - 1.995) < 0.01 && Math.Abs(SunPhysics.AirMass(0) - 37.9) < 0.5,
              SunPhysics.AirMass(90).ToString("0.000") + ", " + SunPhysics.AirMass(30).ToString("0.000") + ", " + SunPhysics.AirMass(0).ToString("0.0"));
        Check("the real air's zenith optical depth (Rayleigh + aerosol + ozone): blue over twice red", SunPhysics.EarthTau(465) > 1.6 * SunPhysics.EarthTau(611) && SunPhysics.EarthTau(549) > 0.15 && SunPhysics.EarthTau(549) < 0.3,
              SunPhysics.EarthTau(611).ToString("0.000") + ", " + SunPhysics.EarthTau(549).ToString("0.000") + ", " + SunPhysics.EarthTau(465).ToString("0.000"));

        // the game's own atmosphere, integrated: a ray straight up from the ground in a pure exponential atmosphere has the closed form
        // tau = ASF H (1 - exp(-(RA - RG)/(ASF H))) in the scaled space (the density exp(-h/H), h = (r - RG)/ASF, from RG to RA)
        {
            var a = EarthLike(Vector3D.Zero, 60000); var cam = new Vector3D(0, 60000 * 1.01 * 1.0 + 1, 0);   // just over RadiusGround (scaled 1.01 R)
            a.Prepare(cam);
            bool g; var tau = a.OpticalDepth(cam, Vector3D.Up, 4096, out g);
            double rs = (cam.Length()) / a.PSF;               // the camera's scaled radius
            double top = a.RA, h0 = (rs - a.RG) / a.ASF;
            double wantR = a.ASF * a.HR * (Math.Exp(-h0 / a.HR) - Math.Exp(-((top - a.RG) / a.ASF) / a.HR));
            double wantM = a.ASF * a.HM * (Math.Exp(-h0 / a.HM) - Math.Exp(-((top - a.RG) / a.ASF) / a.HM));
            Check("the game's atmosphere integrated straight up equals the closed form (the renderer's scaling: ASF, RG, RA, H)", Math.Abs(tau.X / wantR - 1) < 1e-3 && Math.Abs(tau.Y / wantM - 1) < 1e-3,
                  "Rayleigh " + tau.X.ToString("0") + " / " + wantR.ToString("0") + ", Mie " + tau.Y.ToString("0") + " / " + wantM.ToString("0") + " (scaled m)");
        }

        // the light over a day on EarthLike's sea level: 1 at noon, falling and reddening as the sun sinks, 0 below the horizon
        {
            var a = EarthLike(Vector3D.Zero, 60000); var atm = new List<Atmo> { a };
            var bodies = new List<Occluder> { new Occluder { Centre = Vector3D.Zero, Radius = 60000, Name = "EarthLike" } };
            var cam = new Vector3D(0, 60002, 0);
            double prevG = 2; bool mono = true; Vector3D at5 = Vector3D.Zero, at90 = Vector3D.Zero, below = Vector3D.One;
            double under = -Math.Max(3.0, SunPhysics.AngularRadius * 180 / Math.PI + 0.5);   // Cosmos: a big disc still shows its top 3 degrees under; "under" = the whole disc below
            foreach (var el in new[] { 90.0, 60, 30, 15, 5, 2, 0.5, -1.0, under })
            {
                double r = el * Math.PI / 180; var sun = new Vector3D(Math.Cos(r), Math.Sin(r), 0); double vis; Vector3D T, Tz; SunPhysics.Air air;
                var F = SunPhysics.LightFactor(cam, sun, atm, bodies, out vis, out T, out Tz, out air);
                if (F.Y > prevG + 1e-9) { mono = false; Console.WriteLine("      not falling at " + el + ": " + F.Y + " after " + prevG); } prevG = F.Y;
                if (el == 90) at90 = F; if (el == 5) at5 = F; if (el == under) below = F;
            }
            Console.WriteLine("      noon (" + at90.X.ToString("R") + ", " + at90.Y.ToString("R") + ", " + at90.Z.ToString("R") + "), under " + below.ToString());
            Check("the light at sea level: the game's own at noon, dimmer and redder as the sun sinks, none once it is below the horizon", Math.Abs(at90.X - 1) < 1e-6 && Math.Abs(at90.Z - 1) < 1e-6 && mono && at5.X > at5.Z * 2 && at5.Y < 0.3 && below.Length() == 0,
                  "noon " + at90.X.ToString("0.000") + "; 5 degrees (" + at5.X.ToString("0.000") + ", " + at5.Y.ToString("0.000") + ", " + at5.Z.ToString("0.000") + "); 3 degrees under: " + below.Length().ToString("0"));
            // high up the air thins: the same low sun is brighter from 10 km than from the sea
            double v1, v2; Vector3D T1, T2, z1, z2; SunPhysics.Air a1, a2; var s5 = new Vector3D(Math.Cos(0.0873), Math.Sin(0.0873), 0);
            var Fsea = SunPhysics.LightFactor(cam, s5, atm, bodies, out v1, out T1, out z1, out a1);
            var Fhigh = SunPhysics.LightFactor(new Vector3D(0, 70000, 0), s5, atm, bodies, out v2, out T2, out z2, out a2);
            Check("higher up there is less air on the same low sun", T2.Y > T1.Y && T2.Z > T1.Z, "transmittance at 5 degrees: sea " + T1.Y.ToString("0.000") + ", 10 km " + T2.Y.ToString("0.000"));
            // Mars' air is the game's own Mars: k from its settings over EarthLike's
            var mars = new Atmo { Centre = Vector3D.Zero, PlanetR = 60000, AtmoR = 105000, RayleighScattering = new Vector3D(2.51488018, 16.398098, 100), MieColorScattering = new Vector3D(31, 48, 112), RayleighHeight = 10, RayleighHeightSpace = 6, RayleighTransitionModifier = 0.415, MieHeight = 200, SeaLevelModifier = 0.982, AtmosphereTopModifier = 1.1 };
            Vector3D up; var tm = SunPhysics.ZenithTau(mars, new Vector3D(0, 60000 * 0.982 + 2, 0), out up); var te = SunPhysics.ZenithTau(a, cam, out up);
            Check("another planet's air keeps its own colour (Mars: its settings over EarthLike's, per channel)", Math.Abs(tm.X / te.X - tm.Z / te.Z) > 0.05, "zenith tau Mars (" + tm.X.ToString("0.000") + ", " + tm.Y.ToString("0.000") + ", " + tm.Z.ToString("0.000") + "), EarthLike (" + te.X.ToString("0.000") + ", " + te.Y.ToString("0.000") + ", " + te.Z.ToString("0.000") + ")");
        }

        // eclipses: a moon of the sun's own apparent size moved across it
        {
            double alpha = SunPhysics.AngularRadius; var cam = Vector3D.Zero; var sun = new Vector3D(0, 0, -1);
            double d = 3.8e8, R = d * Math.Tan(alpha);                 // the same angular radius
            double worst = 0; int n = 0;
            foreach (var sep in new[] { 0.0, 0.25, 0.5, 1.0, 1.5, 1.9, 2.1 })
            {
                double s = sep * alpha; var c = new Vector3D(Math.Sin(s), 0, -Math.Cos(s)) * d;
                Vector3D lit; double vis = SunPhysics.Visible(cam, sun, alpha, new List<Occluder> { new Occluder { Centre = c, Radius = R } }, out lit);
                // the limb-darkened uncovered share, worked out on a fine grid here (independent of the plugin's spiral)
                double num = 0, den = 0; int N = 400;
                for (int i = 0; i < N; i++) for (int j = 0; j < N; j++)
                {
                    double x = (i + 0.5) / N * 2 - 1, y = (j + 0.5) / N * 2 - 1, r2 = x * x + y * y; if (r2 > 1) continue;
                    double w = SunPhysics.Ld(549, Math.Sqrt(1 - r2)); den += w;
                    double dx = x - sep, cover = dx * dx + y * y; if (cover > 1) num += w;
                }
                worst = Math.Max(worst, Math.Abs(vis - num / den)); n++;
            }
            Check("an eclipse: the moon's disc against the limb-darkened sun, its uncovered share at every stage (to 2 %)", worst < 0.02, n + " stages, worst " + worst.ToString("0.0000"));
            Vector3D l2; double total = SunPhysics.Visible(cam, sun, alpha, new List<Occluder> { new Occluder { Centre = sun * d, Radius = R * 1.03 } }, out l2);
            Check("totality: a moon a little bigger than the sun leaves none of it", total == 0, "uncovered " + total);
        }

        // ---------------------------------------------------------------- the game's members, resolved against its own assemblies
        {
            var dir = Environment.GetEnvironmentVariable("G") ?? "/home/claude/gamebin";
            var r11 = System.Reflection.Assembly.LoadFrom(Path.Combine(dir, "VRage.Render11.dll"));
            List<string> miss;
            try { miss = SunRender.Resolve(n => r11.GetType(n)); } catch (Exception ex) { miss = new List<string> { ex.GetType().Name + ": " + ex.Message }; }
            Check("every member of the game's renderer the sun's pass uses is there (VRage.Render11, by reflection as in the game)", miss.Count == 0, miss.Count == 0 ? "all resolved" : string.Join(", ", miss));
            var env = typeof(VRageRender.MyRenderProxy).GetMethod("UpdateRenderEnvironment");
            var sg = System.Reflection.Assembly.LoadFrom(Path.Combine(dir, "Sandbox.Game.dll"));
            var sector = sg.GetType("Sandbox.Game.World.MySector"); var flare = sector == null ? null : sector.GetField("m_sunFlare", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var glareOn = flare == null ? null : flare.FieldType.GetProperty("GlareOn"); var upd = flare == null ? null : flare.FieldType.GetMethod("UpdateLight", Type.EmptyTypes);
            Check("the game thread's hooks are there (UpdateRenderEnvironment(ref data, ...), MySector.m_sunFlare, MyLight.GlareOn, MyLight.UpdateLight())",
                  env != null && env.GetParameters()[0].Name == "data" && env.GetParameters()[0].ParameterType.IsByRef && flare != null && glareOn != null && upd != null,
                  "UpdateRenderEnvironment " + (env != null) + ", m_sunFlare " + (flare != null) + ", GlareOn " + (glareOn != null) + ", UpdateLight " + (upd != null));
        }

        // ---------------------------------------------------------------- the shader on a real device
        Gpu();
        Console.WriteLine(fails == 0 ? "SUN CHECK PASS" : "SUN CHECK: " + fails + " FAILED");
        return fails == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ GPU scenes
    const int Wd = 512, Ht = 512;
    static int _scene, _img; static bool _imgColour;
    static string _dir, _dll = "/mnt/user-data/uploads/Bin64/d3dcompiler_47.dll";

    const string FakeCommon = @"#ifndef FAKE_COMMON
#define FAKE_COMMON
SamplerState LinearSampler : register(s2);
bool IsDepthForeground(float x) { return x > 0; }
#endif
";
    const string FakeFrame = @"#ifndef FAKE_FRAME
#define FAKE_FRAME
struct EnvironmentSettings { row_major float4x4 projection_matrix; row_major float4x4 view_matrix; row_major float4x4 inv_view_matrix; };
struct ScreenSettings { float2 resolution; float2 offset; };
struct FrameConstants { EnvironmentSettings Environment; ScreenSettings Screen; };
cbuffer Frame : register(b0) { FrameConstants frame_; };
float3 view_to_world(float3 v) { return mul(v, (float3x3)frame_.Environment.inv_view_matrix); }
float3 world_to_view(float3 w) { return mul(w, (float3x3)frame_.Environment.view_matrix); }
float2 screen_to_uv(float2 s) { const float2 ir = 1 / frame_.Screen.resolution; return (s - frame_.Screen.offset) * ir + ir / 2; }
float3 compute_screen_ray(float2 uv)
{
    const float rx = 1. / frame_.Environment.projection_matrix._11, ry = 1. / frame_.Environment.projection_matrix._22;
    float3 o = float3(frame_.Environment.projection_matrix._31 / frame_.Environment.projection_matrix._11, frame_.Environment.projection_matrix._32 / frame_.Environment.projection_matrix._22, 0);
    return o + float3(lerp(-rx, rx, uv.x), -lerp(-ry, ry, uv.y), -1.);
}
#endif
";

    /// <summary>One scene: the sun straight ahead (world -Z, the camera at rest), vertical field fovDeg, the state, the depth.</summary>
    static float[] Render(SunState s, double fovDeg, Func<int, int, float> depth)
    {
        double f = 1 / Math.Tan(fovDeg * Math.PI / 360);
        var fr = new List<float>();
        float[] P = { (float)f, 0, 0, 0, 0, (float)f, 0, 0, 0, 0, 0, -1, 0, 0, 1, 0 };
        float[] I = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
        fr.AddRange(P); fr.AddRange(I); fr.AddRange(I); fr.AddRange(new float[] { Wd, Ht, 0, 0 });
        Write("frame.bin", fr.ToArray());
        SunRender.Fill(s); Write("cb.bin", SunRender.Cb);
        var dep = new float[Wd * Ht]; for (int y = 0; y < Ht; y++) for (int x = 0; x < Wd; x++) dep[y * Wd + x] = depth(x, y);
        Write("depth.bin", dep);
        File.WriteAllText(Path.Combine(_dir, "meta.txt"), "w " + Wd + " h " + Ht + "\n" + (_img > 0 ? (_imgColour ? "imgc " : "img ") + _img + "\n" : ""));
        var exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gpu", "sunps.exe");
        Func<string, string> win = u => "Z:" + u.Replace('/', '\\');
        var psi = new ProcessStartInfo("wine", "\"" + win(exe) + "\" \"" + win(_dll) + "\" \"" + win(_dir) + "\"") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.EnvironmentVariables["WINEDEBUG"] = "-all";
        var pr = Process.Start(psi); string o = pr.StandardOutput.ReadToEnd(); pr.StandardError.ReadToEnd(); pr.WaitForExit();
        if (!o.Contains("rendered")) { Console.WriteLine("sunps: " + o.Trim()); return null; }
        var b = File.ReadAllBytes(Path.Combine(_dir, "out.bin")); var px = new float[b.Length / 4]; Buffer.BlockCopy(b, 0, px, 0, b.Length);
        var keep = Environment.GetEnvironmentVariable("SUN_PREVIEW"); if (!string.IsNullOrEmpty(keep)) File.WriteAllBytes(Path.Combine(keep, "scene" + (++_scene) + ".bin"), b);
        return px;
    }
    static void Write(string name, float[] f) { var b = new byte[f.Length * 4]; Buffer.BlockCopy(f, 0, b, 0, b.Length); File.WriteAllBytes(Path.Combine(_dir, name), b); }
    static Vector3 Px(float[] im, int x, int y) { int i = 4 * (y * Wd + x); return new Vector3(im[i], im[i + 1], im[i + 2]); }

    static SunState State(Vector3 glare, float vis, float boost, bool disc = true)
    {
        var sun = new Vector3D(0, 0, -1); Vector3D e1 = Vector3D.Cross(sun, Vector3D.UnitX); e1.Normalize(); var e2 = Vector3D.Cross(sun, e1);
        return new SunState { Sun = sun, Frame1 = e1, Frame2 = e2, Alpha = (float)SunPhysics.AngularRadius, Disc = SunPhysics.SunRgb * SunGame.DiscLuminance * (disc ? 1 : 0),
                              Glare = glare, Visible = vis, TOut = Vector3.One, CoronaBoost = boost, InAir = false };
    }

    static void Gpu()
    {
        if (!File.Exists(_dll) || !File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gpu", "sunps.exe"))) { Console.WriteLine("GPU SCENES NOT RUN (needs the game's d3dcompiler_47.dll and gpu/sunps.exe)"); fails++; return; }
        _dir = Path.Combine(Path.GetTempPath(), "suncheck-" + Process.GetCurrentProcess().Id); Directory.CreateDirectory(Path.Combine(_dir, "inc"));
        File.WriteAllText(Path.Combine(_dir, "sun.hlsl"), SunShader.Source);
        File.WriteAllText(Path.Combine(_dir, "inc", "Common.hlsli"), FakeCommon); File.WriteAllText(Path.Combine(_dir, "inc", "Frame.hlsli"), FakeFrame);
        double fov = Math.Max(4.0, 8 * SunPhysics.AngularRadius * 180 / Math.PI) /* Cosmos: 3 radii must stay in the picture for any disc size */, pxPerRad = (Ht / 2.0) / Math.Tan(fov * Math.PI / 360), rPx = Math.Tan(SunPhysics.AngularRadius) * pxPerRad;
        int cx = Wd / 2, cy = Ht / 2;

        // 1. the disc alone (no glare), all background, no air: its size, its centre, its limb
        var im = Render(State(Vector3.Zero, 1, 1), fov, (x, y) => 0);
        if (im == null) { Check("the shader renders on a real device", false, "it did not"); return; }
        int area = 0; for (int y = 0; y < Ht; y++) for (int x = 0; x < Wd; x++) if (Px(im, x, y).Y > 1) area++;
        double rMeasured = Math.Sqrt(area / Math.PI);
        Check("the disc is 0.533 degrees across (its radius on screen)", Math.Abs(rMeasured - rPx) < 1.0, "radius " + rMeasured.ToString("0.00") + " px, want " + rPx.ToString("0.00") + " px");
        var centre = Px(im, cx, cy); var want = SunPhysics.SunRgb * SunGame.DiscLuminance;
        Check("the disc's centre is the Sun's colour at the chosen luminance (outside the air)", (centre - (Vector3)want).Length() < 0.02 * want.Length(), "centre (" + centre.X.ToString("0.0") + ", " + centre.Y.ToString("0.0") + ", " + centre.Z.ToString("0.0") + "), want (" + want.X.ToString("0.0") + ", " + want.Y.ToString("0.0") + ", " + want.Z.ToString("0.0") + ")");
        int lx = cx + (int)Math.Floor(rPx * 0.95) - 1; var limb = Px(im, lx, cy);
        double rho = (lx + 0.5 - cx) / rPx, mu = Math.Sqrt(Math.Max(0, 1 - rho * rho));
        Check("toward the limb the disc darkens per channel as the quadratic law (blue most)", limb.Z / centre.Z < limb.X / centre.X && Math.Abs(limb.Y / centre.Y - SunPhysics.Ld(549, mu)) < 0.06,
              "at r = " + rho.ToString("0.00") + ": red " + (limb.X / centre.X).ToString("0.000") + ", green " + (limb.Y / centre.Y).ToString("0.000") + " (law " + SunPhysics.Ld(549, mu).ToString("0.000") + "), blue " + (limb.Z / centre.Z).ToString("0.000"));
        var cor = Px(im, cx + (int)(rPx * 1.5), cy);
        Check("the corona's true brightness is a millionth of the disc (invisible while the disc shows)", cor.Y > 0 && cor.Y < 1e-3 * centre.Y, "at 1.5 radii " + cor.Y.ToString("0.0e0"));

        // 2. a moon covering the left half of the disc (in the depth): no disc there, the glare halved
        float[] g1 = Render(State(new Vector3(1, 1, 1), 1, 1, false), fov, (x, y) => 0);
        float[] g2 = Render(State(new Vector3(1, 1, 1), 1, 1, true), fov, (x, y) => (x < cx && (x - cx) * (x - cx) + (y - cy) * (y - cy) < (rPx + 4) * (rPx + 4)) ? 0.5f : 0);
        // (g3 below: the same moon, the disc off -- behind the moon the two must be equal: only the glare is there)
        float[] g3 = Render(State(new Vector3(1, 1, 1), 1, 1, false), fov, (x, y) => (x < cx && (x - cx) * (x - cx) + (y - cy) * (y - cy) < (rPx + 4) * (rPx + 4)) ? 0.5f : 0);
        int lit = 0; for (int y = cy - 20; y < cy + 20; y++) for (int x = cx - (int)rPx; x < cx - 2; x++) if (Math.Abs(Px(g2, x, y).Y - Px(g3, x, y).Y) > 1e-4 * Math.Max(1, Px(g3, x, y).Y)) lit++;
        double gA = Px(g1, cx + (int)(rPx * 3), cy).Y;     // glare alone at 3 radii, nothing covered (disc off)
        double gB = Px(g3, cx + (int)(rPx * 3), cy).Y;
        // the soft cap bends it a little near the sun: compare the uncapped values g = c x / (c - x)
        double cap = SunRender.GlareCap, uA = cap * gA / (cap - gA), uB = cap * gB / (cap - gB);
        Check("a moon in front: no disc behind it, and the glare scaled by the share of the disc still seen (half)", lit == 0 && Math.Abs(uB / uA - 0.5) < 0.06, lit + " lit pixels behind it; glare " + (uB / uA).ToString("0.000") + " of the uncovered");

        // 3. the glare falls as Spencer's PSF (f1 and f2) with the angle, wavelength-dependent streaks aside: compare at 10 and 20 degrees
        double fovW = 60, ppr = (Ht / 2.0) / Math.Tan(fovW * Math.PI / 360);
        var gw = Render(State(new Vector3(1, 1, 1), 1, 1, false), fovW, (x, y) => 0);
        Func<double, double> at = deg => { int x = cx + (int)Math.Round(Math.Tan(deg * Math.PI / 180) * ppr); double v = Px(gw, x, cy).Y; return cap * v / (cap - v); };
        double r1020 = at(10) / at(20), want1020 = SunPhysics.SpencerHalo(10) / SunPhysics.SpencerHalo(20);
        Check("the glare falls with the angle as the eye's PSF (10 against 20 degrees)", Math.Abs(r1020 / want1020 - 1) < 0.05, "ratio " + r1020.ToString("0.000") + ", Spencer's " + want1020.ToString("0.000"));

        // 4. totality: the disc covered exactly, the corona raised by the eye's adaptation, streamers round it
        var tot = Render(State(Vector3.Zero, 0, SunGame.CoronaBoostMax), fov, (x, y) => ((x - cx + 0.5) * (x - cx + 0.5) + (y - cy + 0.5) * (y - cy + 0.5) < rPx * rPx * 1.0) ? 0.5f : 0);
        double c15 = Px(tot, cx + (int)(rPx * 1.5), cy).Y, c3 = Px(tot, cx + (int)(rPx * 3), cy).Y, inner = Px(tot, cx, cy).Y;
        Check("totality: the corona shows round the moon (raised by the eye's adaptation), fading outward, nothing on the moon", inner == 0 && c15 > 0.02 && c3 < c15 && c3 > 0, "1.5 radii " + c15.ToString("0.000") + ", 3 radii " + c3.ToString("0.0000"));

        // 5. the sun at the horizon through the air: reddened, the lower limb redder than the upper, as the CPU's own formula
        {
            var s = State(Vector3.Zero, 1, 1);
            var tau = new Vector3D(SunPhysics.EarthTau(611), SunPhysics.EarthTau(549), SunPhysics.EarthTau(465));
            double el = 1.0 * Math.PI / 180; var up = new Vector3D(0, Math.Cos(el), -Math.Sin(el));   // the sun (world -Z) 1 degree over the horizon
            s.InAir = true; s.Tau = tau; s.Up = up;
            var sim = Render(s, 4.0, (x, y) => 0);   // Cosmos: the centre pixel at the original 4-degree view (a wide view puts 0.03 deg of slope in one pixel)
            double r4 = Math.Tan(SunPhysics.AngularRadius) * (Ht / 2.0) / Math.Tan(4.0 * Math.PI / 360); var c = Px(sim, cx, cy); var top = Px(sim, cx, cy - (int)(Math.Min(r4, Ht / 2 - 2) * 0.7)); var bot = Px(sim, cx, cy + (int)(Math.Min(r4, Ht / 2 - 2) * 0.7));
            var tc = SunPhysics.Slant(tau, up, new Vector3D(0, 0, -1));
            var wc = new Vector3D(want.X * tc.X, want.Y * tc.Y, want.Z * tc.Z);
            Check("the sun at the horizon: reddened by the air exactly as the CPU's formula (the disc's centre)", Math.Abs(c.X / wc.X - 1) < 0.03 && Math.Abs(c.Y / wc.Y - 1) < 0.03 && c.X > 2.5 * c.Y && c.Y > 5 * c.Z,
                  "centre (" + c.X.ToString("0.000") + ", " + c.Y.ToString("0.0000") + ", " + c.Z.ToString("0.00000") + "), CPU (" + wc.X.ToString("0.000") + ", " + wc.Y.ToString("0.0000") + ", " + wc.Z.ToString("0.00000") + ")");
            Check("the lower limb is dimmer and redder than the upper (more air under it)", bot.X < top.X && bot.Y / bot.X < top.Y / top.X, "upper " + top.X.ToString("0.000") + " (g/r " + (top.Y / top.X).ToString("0.000") + "), lower " + bot.X.ToString("0.000") + " (g/r " + (bot.Y / bot.X).ToString("0.000") + ")");
        }
        // 6. the image on the disc (a synthetic HMI frame through tools/sunimage.py: a spot at (+0.22, +0.125) of the radius, a caption
        // burnt into a corner): the loader reads it, the spot shows where it is and as dark, the rest of the disc keeps the law
        {
            int size; byte[][] lv;
            using (var f = File.OpenRead(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "synthetic.hsun"))) lv = SunImage.Read(f, out size);
            Check("the disc image's file reads back (size, levels, scale)", lv != null && size == 256 && lv.Length == 9 && Math.Abs(SunImage.Scale - 1.25f) < 1e-6, lv == null ? "unreadable" : size + " x " + size + ", " + lv.Length + " levels, scale " + SunImage.Scale);
            if (lv != null)
            {
                File.WriteAllBytes(Path.Combine(_dir, "image.bin"), lv[0]); _img = size; SunRender.TestImage = true;
                var si = Render(State(Vector3.Zero, 1, 1), fov, (x, y) => 0);
                _img = 0; SunRender.TestImage = false;
                int sx = cx - (int)Math.Round(0.125 * rPx), sy = cy + (int)Math.Round(0.22 * rPx);
                double best = 9; int bx = 0, by = 0;
                for (int yy = sy - 4; yy <= sy + 4; yy++) for (int xx = sx - 4; xx <= sx + 4; xx++) { double v = Px(si, xx, yy).Y / Px(si, 2 * cx - xx, yy).Y; if (v < best) { best = v; bx = xx - sx; by = yy - sy; } }
                var spot = Px(si, sx, sy); var mirror = Px(si, cx + (int)Math.Round(0.125 * rPx), sy); var c0 = Px(si, cx, cy);
                Check("the image on the disc: the spot where it was put (to a pixel) and as dark (0.3), the disc elsewhere as the law", best < 0.35 && Math.Abs(bx) <= Tol(rPx) && Math.Abs(by) <= Tol(rPx) && Math.Abs(c0.Y / want.Y - 1) < 0.05,
                      "darkest " + best.ToString("0.000") + " of the mirrored point, " + bx + ", " + by + " px off; centre " + (c0.Y / want.Y).ToString("0.000") + " of the law's");
            }
        }
        // 7. the overlord's colour photograph (tools/suncolour.py of his NASA SDO picture, 256 px here): read back as colour, the disc's mean
        // luminance the disc's, its colours its own (orange: red over green over blue), and the flare's plume past the limb where it is in
        // the picture (left of the disc, 0.3 radii below the centre, out to 1.28 radii), the picture's top toward the sky's up
        {
            int size; byte[][] lv;
            using (var f = File.OpenRead(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "owner256.hsun"))) lv = SunImage.Read(f, out size);
            Check("the owner's photograph reads back as a colour image (size, levels, scale, its square 1.3 radii a side)", lv != null && SunImage.Mode == 2 && size == 256 && lv[0].Length == 256 * 256 * 4 && Math.Abs(SunImage.Extent - 1.3f) < 1e-6,
                  lv == null ? "unreadable" : "mode " + SunImage.Mode + ", " + size + " x " + size + ", " + lv.Length + " levels, scale " + SunImage.Scale.ToString("0.00") + ", extent " + SunImage.Extent);
            if (lv != null)
            {
                File.WriteAllBytes(Path.Combine(_dir, "image.bin"), lv[0]); _img = size; _imgColour = true; SunRender.TestImage = true;
                // the frame as SunGame stands it: the picture's top toward the sky's up (here the screen's up, world +Y), e1 = sun x e2
                var st = State(Vector3.Zero, 1, 1); st.Frame2 = new Vector3(0, 1, 0); st.Frame1 = Vector3.Cross(st.Sun, st.Frame2);
                var si = Render(st, fov, (x, y) => 0);
                _img = 0; _imgColour = false; SunRender.TestImage = false;
                double sumY = 0; int nIn = 0; Vector3 sumC = Vector3.Zero;
                for (int y = 0; y < Ht; y++) for (int x = 0; x < Wd; x++)
                {
                    double rr = Math.Sqrt((x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy)) / rPx; if (rr >= 0.9) continue;
                    var p = Px(si, x, y); sumY += 0.2126 * p.X + 0.7152 * p.Y + 0.0722 * p.Z; sumC += p; nIn++;
                }
                double meanY = sumY / nIn;
                Check("the photograph on the disc: its mean luminance is the disc's (inside 0.9 of the radius), its colours its own (orange)", Math.Abs(meanY / SunGame.DiscLuminance - 1) < 0.08 && sumC.X > 1.5 * sumC.Y && sumC.Y > 1.5 * sumC.Z,
                      "mean " + meanY.ToString("0.0") + " against " + SunGame.DiscLuminance + "; colour (" + (sumC.X / nIn).ToString("0") + ", " + (sumC.Y / nIn).ToString("0") + ", " + (sumC.Z / nIn).ToString("0") + ")");
                // the plume: upright, as in the picture: left of the disc (screen left), 0.3 radii under its centre (screen down)
                int px = cx - (int)Math.Round(1.15 * rPx), py = cy + (int)Math.Round(0.30 * rPx);
                double plume = 0; for (int yy = py - 2; yy <= py + 2; yy++) for (int xx = px - 2; xx <= px + 2; xx++) plume = Math.Max(plume, Px(si, xx, yy).X);
                double mirror = 0; for (int yy = py - 2; yy <= py + 2; yy++) for (int xx = cx + (int)Math.Round(1.15 * rPx) - 2; xx <= cx + (int)Math.Round(1.15 * rPx) + 2; xx++) mirror = Math.Max(mirror, Px(si, xx, yy).X);
                Check("the photograph stands upright against the sky: the flare's plume left of the disc as in the picture (the right limb there, quiet in the picture, dark)", plume > 0.1 * SunGame.DiscLuminance && plume > 5 * mirror,
                      "plume red " + plume.ToString("0.0") + ", opposite " + mirror.ToString("0.00"));
            }
        }
        try { Directory.Delete(_dir, true); } catch { }
    }
}
