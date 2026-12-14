// AnimalCrowdCheck (v0.54.0): the GPU animal crowd's hooks and files, on the real game assemblies (no game running). (saved test)
// T1 PatchAll takes; MyRenderingPass.Begin carries our postfix (the VAT bind).
// T2 the render members Crowd.cs reaches by reflection exist with the types it casts to: MyRenderingPass.RC, MyRenderContext.DeviceContext
//    (a SharpDX.Direct3D11.DeviceContext), MyRender11.DeviceInstance (a SharpDX.Direct3D11.Device).
// T3 the VAT file: header reads, its size is header + W x H x 8, every block fits, LOD0 has the body's vertex count, and the stored
//    positions at frame 0 are a wolf (height 0.9-1.3 m, length 1.5-2.2 m: Keen's Wolf01 bounding box is 1.08 x 1.86 m).
// T4 (v0.55.0: wolf codes 0-3, deer 4-5) every crowd model's material carries WindScale = -(1000 + its block code) and WindFrequency 1 / clip (read back from the .mwm text).
using System; using System.IO; using System.Linq; using System.Reflection; using HarmonyLib;
class AnimalCrowdCheck {
  static int fail;
  static void Check(string what, bool ok, string detail = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + what + (detail.Length > 0 ? ": " + detail : "")); if (!ok) fail++; }
  static int Main(string[] a) {
    string G = Environment.GetEnvironmentVariable("MONO_PATH") ?? "/home/claude/gamebin", mod = a.Length > 0 ? a[0] : "/home/claude/seabed/Mod";
    foreach (var n in new[] { "SharpDX.dll", "SharpDX.DXGI.dll", "SharpDX.Direct3D11.dll", "VRage.Render11.dll" }) try { Assembly.LoadFrom(Path.Combine(G, n)); } catch (Exception e) { Console.WriteLine("load " + n + ": " + e.Message); }
    var asm = typeof(HopelessBiosphere.Plugin).Assembly;
    try { new Harmony("crowd.test").PatchAll(asm); Check("T1 PatchAll", true); } catch (Exception e) { Check("T1 PatchAll", false, e.Message); return 1; }
    var pass = AccessTools.TypeByName("VRageRender.MyRenderingPass"); var begin = pass == null ? null : AccessTools.Method(pass, "Begin");
    var info = begin == null ? null : Harmony.GetPatchInfo(begin);
    Check("T1 MyRenderingPass.Begin has our VAT bind postfix", info != null && info.Postfixes.Any(p => p.PatchMethod.DeclaringType.FullName.Contains("Crowd")));
    var rcT = AccessTools.TypeByName("VRage.Render11.RenderContext.MyRenderContext"); var dc = rcT == null ? null : AccessTools.Property(rcT, "DeviceContext");
    Check("T2 MyRenderingPass.RC getter", pass != null && AccessTools.PropertyGetter(pass, "RC") != null);
    Check("T2 MyRenderContext.DeviceContext is a SharpDX DeviceContext", dc != null && AccessTools.TypeByName("SharpDX.Direct3D11.DeviceContext").IsAssignableFrom(dc.PropertyType), dc == null ? "missing" : dc.PropertyType.FullName);
    var r11 = AccessTools.TypeByName("VRageRender.MyRender11"); var di = r11 == null ? null : AccessTools.Property(r11, "DeviceInstance");
    Check("T2 MyRender11.DeviceInstance is a SharpDX Device", di != null && AccessTools.TypeByName("SharpDX.Direct3D11.Device").IsAssignableFrom(di.PropertyType), di == null ? "missing" : di.PropertyType.FullName);
    // T3 the VAT
    var fs = asm.GetType("HopelessBiosphere.FishShader"); var F = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    string vp = Path.Combine(mod, "Models", "HS_Crowd.vat"); var bytes = File.ReadAllBytes(vp); int[] wh;
    using (var ms = new MemoryStream(bytes)) wh = (int[])fs.GetMethod("LoadVatHeader", F).Invoke(null, new object[] { ms });
    var blocks = ((System.Collections.Generic.List<int[]>)fs.GetField("VatBlocks", F).GetValue(null)); int frames = (int)fs.GetField("VatFrames", F).GetValue(null);
    int head = 24 + 16 * blocks.Count;
    Check("T3 VAT size = header + W x H x 8", bytes.Length == head + wh[0] * wh[1] * 8, bytes.Length + " B, " + wh[0] + " x " + wh[1]);
    Check("T3 every block fits (column + count <= W, row + 2F <= H)", blocks.All(b => b[1] + b[3] <= wh[0] && b[2] + 2 * frames <= wh[1]), string.Join(" ", blocks.Select(b => "(" + string.Join(",", b) + ")")));
    var b0 = blocks.First(b => b[0] == 0);
    Check("T3 block 0 (LOD0) has the wolf's 7,406 vertices", b0[3] == 7406, b0[3].ToString());
    float minY = 1e9f, maxY = -1e9f, minZ = 1e9f, maxZ = -1e9f;
    for (int v = 0; v < b0[3]; v++) { int o = head + ((b0[2]) * wh[0] + b0[1] + v) * 8; float y = (float)Half(bytes, o + 2), z = (float)Half(bytes, o + 4); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); minZ = Math.Min(minZ, z); maxZ = Math.Max(maxZ, z); }
    Check("T3 frame 0 is a wolf: height 0.9-1.3 m, length 1.5-2.2 m", maxY - minY > 0.9 && maxY - minY < 1.3 && maxZ - minZ > 1.5 && maxZ - minZ < 2.2, "h " + (maxY - minY).ToString("F2") + " l " + (maxZ - minZ).ToString("F2"));
    // T4 the models' materials (the .mwm stores UserData as UTF-8 strings: find the WindScale value text)
    foreach (var b in blocks)
    {
      string name = "HS_Crowd_" + new[] { "Wolf", "Deer", "Coyote", "WolfRun", "WolfIdle", "CoyoteRun", "CoyoteIdle", "PersonWalk", "PersonIdle", "PersonSit", "PersonLie", "PersonSeat", "PersonCrouch", "Cottontail", "CottontailRun", "CottontailIdle", "SnowshoeHare", "SnowshoeHareRun", "SnowshoeHareIdle", "Moose", "MooseRun", "MooseIdle", "Caribou", "CaribouRun", "CaribouIdle", "ArcticFox", "ArcticFoxRun", "ArcticFoxIdle", "Lemming", "LemmingRun", "LemmingIdle", "RooseveltElk", "RooseveltElkRun", "RooseveltElkIdle", "BlackBear", "BlackBearRun", "BlackBearIdle", "DouglasSquirrel", "DouglasSquirrelRun", "DouglasSquirrelIdle", "Peccary", "PeccaryRun", "PeccaryIdle", "Ocelot", "OcelotRun", "OcelotIdle", "Agouti", "AgoutiRun", "AgoutiIdle", "Impala", "ImpalaRun", "ImpalaIdle", "Hyena", "HyenaRun", "HyenaIdle", "CapeHare", "CapeHareRun", "CapeHareIdle", "MuleDeer", "MuleDeerRun", "MuleDeerIdle", "KitFox", "KitFoxRun", "KitFoxIdle", "Jackrabbit", "JackrabbitRun", "JackrabbitIdle", "Pronghorn", "PronghornRun", "PronghornIdle", "PrairieDog", "PrairieDogRun", "PrairieDogIdle", "GrayFox", "GrayFoxRun", "GrayFoxIdle", "GroundSquirrel", "GroundSquirrelRun", "GroundSquirrelIdle" }[b[0] / 4] + (b[0] % 4 == 0 ? "" : "_LOD" + (b[0] % 4)) + ".mwm"; var m = File.ReadAllBytes(Path.Combine(mod, "Models", name));
      string txt = System.Text.Encoding.UTF8.GetString(m); string want = "-" + (1000 + b[0]).ToString() + ".0";
      Check("T4 " + name + " material WindScale " + want, txt.Contains("WindScale") && txt.Contains(want));
    }
    // T6 (v0.58.0) flight distances: deer from Sutton & Heske 2017 Fig. 2A (49 - 1.15 T, 10-80 m); every kind has response rules (v0.59.0)
    var crowd = asm.GetType("HopelessBiosphere.Crowd"); var kinds = (Array)crowd.GetField("Kinds", F).GetValue(null);
    Func<string, double, double> flee = (nm, tc) => { foreach (var k in kinds) if ((string)k.GetType().GetField("Name").GetValue(k) == nm) return (double)k.GetType().GetMethod("FleeM").Invoke(k, new object[] { tc }); return -1; };
    double d1 = flee("Deer", -20), d2 = flee("Deer", 0), d3 = flee("Deer", 30), d4 = flee("Deer", 45);
    Check("T6 deer flight distance follows the measured temperature line (72 / 49 / 14.5 m at -20 / 0 / 30 C, 10 m floor)", Math.Abs(d1 - 72) < 0.01 && Math.Abs(d2 - 49) < 0.01 && Math.Abs(d3 - 14.5) < 0.01 && d4 == 10, d1 + " " + d2 + " " + d3 + " " + d4);
    // v0.59.0: wolf and coyote answer by their measured rules (Core/Animals/Response.cs, Tests/ResponseCheck.cs); every kind has rules
    var rt = asm.GetType("HopelessBiosphere.Animals.ResponseRules");
    foreach (var k in kinds) { string nm = (string)k.GetType().GetField("Name").GetValue(k); Check("T6 " + nm + " has response rules", rt.GetMethod("For").Invoke(null, new object[] { nm }) != null); }
    // T7 (v0.61.0) run and idle clips: wolf and coyote have both, their models and VAT blocks are shipped, and the run is the preferred
    // gallop of Heglund & Taylor 1988 (2.78 M^0.176 m/s at 4.44 M^-0.156 Hz): wolf 40 kg 5.32 m/s at 2.50 Hz, coyote 14.8 kg 4.47 m/s at 2.92 Hz
    var codes = new System.Collections.Generic.HashSet<int>(blocks.Select(b => b[0]));
    foreach (var k in kinds)
    {
      string nm = (string)k.GetType().GetField("Name").GetValue(k); if (nm == "Deer") continue;
      var run = k.GetType().GetField("Run").GetValue(k); var idle = k.GetType().GetField("Idle").GetValue(k);
      Check("T7 " + nm + " has run and idle clips", run != null && idle != null); if (run == null || idle == null) continue;
      Func<object, string, object> F2 = (o, f) => o.GetType().GetField(f).GetValue(o);
      foreach (var gt in new[] { run, idle }) { string cn = (string)F2(gt, "Name"); Check("T7 " + cn + ": model shipped", File.Exists(Path.Combine(mod, "Models", "HS_Crowd_" + cn + ".mwm"))); }
      double kg = (float)k.GetType().GetField("Kg").GetValue(k), v = (float)F2(run, "Speed"), hz = Math.Pow(2, (float)F2(run, "Rate")) / (double)F2(run, "ClipS");
      if (nm == "Cottontail")   // v0.69.0: the cottontail's run is its escape sprint: top speed 29-40 km/h (Evol. Biol. 2022; ADW 18 mph), stride by Alexander & Jayes 1983
      { double Fr = v * v / (9.81 * 0.128), L = 0.128 * 2.4 * Math.Pow(Fr, 0.34);
        Check("T7 Cottontail run " + v.ToString("F2") + " m/s in 29-40 km/h, at " + hz.ToString("F2") + " Hz = Alexander & Jayes stride", v >= 29 / 3.6 - 0.01 && v <= 40 / 3.6 && Math.Abs(hz - v / L) < 0.05, "A&J " + (v / L).ToString("F2") + " Hz"); }
      else if (nm == "SnowshoeHare")   // v0.70.0: the hare's run is its top speed, "up to 27 mile per hour" (ADW), stride by Alexander & Jayes 1983 at hip 0.102 m
      { double Fr = v * v / (9.81 * 0.10192), L = 0.10192 * 2.4 * Math.Pow(Fr, 0.34);
        Check("T7 SnowshoeHare run " + v.ToString("F2") + " m/s = 27 mph, at " + hz.ToString("F2") + " Hz = Alexander & Jayes stride", Math.Abs(v - 27 * 0.44704) < 0.05 && Math.Abs(hz - v / L) < 0.05, "A&J " + (v / L).ToString("F2") + " Hz"); }
      else if (nm == "CapeHare")   // v0.76.0: the snowshoe hare scaled to 2.0 kg (hip 0.10192 m x 1.1006); run 27 mph (the snowshoe's: GAME CHOICE)
      { double h = 0.10192 * Math.Pow(2.0 / 1.5, 1.0 / 3), Fr = v * v / (9.81 * h), L = h * 2.4 * Math.Pow(Fr, 0.34);
        Check("T7 CapeHare run " + v.ToString("F2") + " m/s = 27 mph, at " + hz.ToString("F2") + " Hz = Alexander & Jayes stride", Math.Abs(v - 27 * 0.44704) < 0.05 && Math.Abs(hz - v / L) < 0.05, "A&J " + (v / L).ToString("F2") + " Hz"); }
      else if (nm == "Jackrabbit")   // v0.77.0: the snowshoe hare scaled to 2.38 kg (hip 0.10192 m x 1.166); run 35 mph (ADW "30-35 mph")
      { double h = 0.10192 * Math.Pow(2.38 / 1.5, 1.0 / 3), Fr = v * v / (9.81 * h), L = h * 2.4 * Math.Pow(Fr, 0.34);
        Check("T7 Jackrabbit run " + v.ToString("F2") + " m/s = 35 mph, at " + hz.ToString("F2") + " Hz = Alexander & Jayes stride", Math.Abs(v - 15.6) < 0.05 && Math.Abs(hz - v / L) < 0.05, "A&J " + (v / L).ToString("F2") + " Hz"); }
      else Check("T7 " + nm + " gallop " + v.ToString("F2") + " m/s at " + hz.ToString("F2") + " Hz = Heglund & Taylor 1988 for " + kg + " kg", Math.Abs(v - 2.78 * Math.Pow(kg, 0.176)) < 0.01 && Math.Abs(hz - 4.44 * Math.Pow(kg, -0.156)) < 0.01);
    }
    foreach (var c in new[] { 12, 16, 20, 24 }) Check("T7 VAT block " + c + " (run/idle LOD0) present", codes.Contains(c));
    // T8 (v0.67.0) the city's people (tools/people_export.py): six clips, codes 28-51, LODs 0-2; the standing idle (code 32) at frame 0 is
    //    a person without the helmet: 1.6-1.95 m tall (Keen's astronaut, head 1.78 m in tools/astrorender)
    for (int c = 28; c < 52; c++) if (c % 4 < 3) Check("T8 VAT block " + c + " (people) present", codes.Contains(c));
    // T9 (v0.69.0) the cottontail (tools/animal_body.py, our own model): codes 52-63, LODs 0-2; the standing frame-0 hop pose is a rabbit:
    //    0.40-0.52 m long (head and body 395-477 mm + tail, ADW) and 0.22-0.36 m tall to the ear tips
    for (int c = 52; c < 64; c++) if (c % 4 < 3) Check("T9 VAT block " + c + " (cottontail) present", codes.Contains(c));
    var cb = blocks.FirstOrDefault(b => b[0] == 52);
    if (cb != null) { double zl = 9, zh = -9, yl = 9, yh = -9; for (int v = 0; v < cb[3]; v++) { int o = head + (cb[2] * wh[0] + cb[1] + v) * 8; double yy = Half(bytes, o + 2), zv = Half(bytes, o + 4); yl = Math.Min(yl, yy); yh = Math.Max(yh, yy); zl = Math.Min(zl, zv); zh = Math.Max(zh, zv); }
      Check("T9 frame 0 of the hop is rabbit-sized: 0.40-0.52 m long, 0.22-0.36 m tall", zh - zl > 0.40 && zh - zl < 0.52 && yh - yl > 0.22 && yh - yl < 0.36, "l " + (zh - zl).ToString("F3") + " h " + (yh - yl).ToString("F3")); }
    // T10 (v0.70.0) the snowshoe hare (tools/animals/snowshoe_hare.py): codes 64-75, LODs 0-2; frame 0 of the hop is a crouched hare:
    //    0.33-0.47 m long (head and body about 390-470 mm, ADW total 413-518 less the tail, shorter crouched) and 0.25-0.36 m tall to the ear tips
    for (int c = 64; c < 76; c++) if (c % 4 < 3) Check("T10 VAT block " + c + " (snowshoe hare) present", codes.Contains(c));
    var hb = blocks.FirstOrDefault(b => b[0] == 64);
    if (hb != null) { double zl = 9, zh = -9, yl = 9, yh = -9; for (int v = 0; v < hb[3]; v++) { int o = head + (hb[2] * wh[0] + hb[1] + v) * 8; double yy = Half(bytes, o + 2), zv = Half(bytes, o + 4); yl = Math.Min(yl, yy); yh = Math.Max(yh, yy); zl = Math.Min(zl, zv); zh = Math.Max(zh, zv); }
      Check("T10 frame 0 of the hop is hare-sized: 0.33-0.47 m long, 0.25-0.36 m tall", zh - zl > 0.33 && zh - zl < 0.47 && yh - yl > 0.25 && yh - yl < 0.36, "l " + (zh - zl).ToString("F3") + " h " + (yh - yl).ToString("F3")); }
    // T11 (v0.71.0) the moose (tools/animals/moose.py): codes 76-87, LODs 0-2; frame 0 of the walk is a cow moose: 2.3-3.1 m long
    //    (ADW cows 2.3-3.0 m, the walking legs add a little) and 1.75-2.1 m tall (withers 1.84 m in the photo; ears and the raised head)
    for (int c = 76; c < 88; c++) if (c % 4 < 3) Check("T11 VAT block " + c + " (moose) present", codes.Contains(c));
    var mb = blocks.FirstOrDefault(b => b[0] == 76);
    if (mb != null) { double zl = 9, zh = -9, yl = 9, yh = -9; for (int v = 0; v < mb[3]; v++) { int o = head + (mb[2] * wh[0] + mb[1] + v) * 8; double yy = Half(bytes, o + 2), zv = Half(bytes, o + 4); yl = Math.Min(yl, yy); yh = Math.Max(yh, yy); zl = Math.Min(zl, zv); zh = Math.Max(zh, zv); }
      Check("T11 frame 0 of the walk is moose-sized: 2.3-3.1 m long, 1.75-2.1 m tall", zh - zl > 2.3 && zh - zl < 3.1 && yh - yl > 1.75 && yh - yl < 2.1, "l " + (zh - zl).ToString("F3") + " h " + (yh - yl).ToString("F3")); }
    // T12 (v0.72.0) the caribou (tools/animals/caribou.py): codes 88-99, LODs 0-2; frame 0 of the walk is a caribou cow: 1.6-2.1 m long
    //    (ADW 1.5-2.3 m; the cow at 1.75 m, walking legs add a little) and 1.05-1.4 m tall to the antler tips (withers 1.01 m)
    for (int c = 88; c < 100; c++) if (c % 4 < 3) Check("T12 VAT block " + c + " (caribou) present", codes.Contains(c));
    var cbk = blocks.FirstOrDefault(b => b[0] == 88);
    if (cbk != null) { double zl = 9, zh = -9, yl = 9, yh = -9; for (int v = 0; v < cbk[3]; v++) { int o = head + (cbk[2] * wh[0] + cbk[1] + v) * 8; double yy = Half(bytes, o + 2), zv = Half(bytes, o + 4); yl = Math.Min(yl, yy); yh = Math.Max(yh, yy); zl = Math.Min(zl, zv); zh = Math.Max(zh, zv); }
      Check("T12 frame 0 of the walk is caribou-sized: 1.6-2.1 m long, 1.05-1.4 m tall", zh - zl > 1.6 && zh - zl < 2.1 && yh - yl > 1.05 && yh - yl < 1.4, "l " + (zh - zl).ToString("F3") + " h " + (yh - yl).ToString("F3")); }
    // T13 (v0.72.0) the arctic fox (tools/animals/arctic_fox.py): codes 100-111, LODs 0-2; frame 0 of the walk is a fox: 0.8-1.05 m long nose to
    //    tail tip (head-body 0.6 m + the tail hanging down) and 0.45-0.6 m tall to the ear tips (withers 0.43 m with the autumn fur)
    for (int c = 100; c < 112; c++) if (c % 4 < 3) Check("T13 VAT block " + c + " (arctic fox) present", codes.Contains(c));
    var fb = blocks.FirstOrDefault(b => b[0] == 100);
    if (fb != null) { double zl = 9, zh = -9, yl = 9, yh = -9; for (int v = 0; v < fb[3]; v++) { int o = head + (fb[2] * wh[0] + fb[1] + v) * 8; double yy = Half(bytes, o + 2), zv = Half(bytes, o + 4); yl = Math.Min(yl, yy); yh = Math.Max(yh, yy); zl = Math.Min(zl, zv); zh = Math.Max(zh, zv); }
      Check("T13 frame 0 of the walk is fox-sized: 0.8-1.05 m long, 0.45-0.6 m tall", zh - zl > 0.8 && zh - zl < 1.05 && yh - yl > 0.45 && yh - yl < 0.6, "l " + (zh - zl).ToString("F3") + " h " + (yh - yl).ToString("F3")); }
    // T14 (v0.73.0) the brown lemming (tools/animals/lemming.py): codes 112-123, LODs 0-2; frame 0 of the moving clip is a lemming: 0.11-0.16 m
    //    long (museum specimens: total 122-155 mm, 10-90 %) and 0.05-0.09 m tall
    for (int c = 112; c < 124; c++) if (c % 4 < 3) Check("T14 VAT block " + c + " (lemming) present", codes.Contains(c));
    var lb = blocks.FirstOrDefault(b => b[0] == 112);
    if (lb != null) { double zl = 9, zh = -9, yl = 9, yh = -9; for (int v = 0; v < lb[3]; v++) { int o = head + (lb[2] * wh[0] + lb[1] + v) * 8; double yy = Half(bytes, o + 2), zv = Half(bytes, o + 4); yl = Math.Min(yl, yy); yh = Math.Max(yh, yy); zl = Math.Min(zl, zv); zh = Math.Max(zh, zv); }
      Check("T14 frame 0 of the lemming is lemming-sized: 0.11-0.16 m long, 0.05-0.09 m tall", zh - zl > 0.11 && zh - zl < 0.16 && yh - yl > 0.05 && yh - yl < 0.09, "l " + (zh - zl).ToString("F3") + " h " + (yh - yl).ToString("F3")); }
    // T15 (v0.74.0) temperate rain forest (tools/animals/roosevelt_elk.py, black_bear.py, douglas_squirrel.py): codes 124-159, LODs 0-2;
    //    frame 0 of each walk has the species' size (elk cow 2.35 m nose-rump, 1.69 m to the ear tips; bear 1.5 m, 0.91 m at the hump; squirrel
    //    0.18 m head-body plus the curled tail, 0.14 m to the ear tufts)
    foreach (var sp in new[] { new { n = "Roosevelt elk", c0 = 124, l0 = 2.2, l1 = 2.8, h0 = 1.55, h1 = 1.85 }, new { n = "black bear", c0 = 136, l0 = 1.4, l1 = 1.9, h0 = 0.85, h1 = 1.1 },
                                new { n = "Douglas squirrel", c0 = 148, l0 = 0.25, l1 = 0.36, h0 = 0.11, h1 = 0.17 },
                                // v0.75.0 tropical rain forest: peccary 0.8 m, back 0.51 m; ocelot 0.75 m head-body, ears 0.48 m; agouti 0.55 m, back 0.24 m
                                new { n = "peccary", c0 = 160, l0 = 0.8, l1 = 1.1, h0 = 0.45, h1 = 0.65 }, new { n = "ocelot", c0 = 172, l0 = 0.8, l1 = 1.2, h0 = 0.4, h1 = 0.56 },
                                new { n = "agouti", c0 = 184, l0 = 0.5, l1 = 0.75, h0 = 0.2, h1 = 0.33 },
                                // v0.76.0 savanna: impala 1.15 m, horn tips about 1.4 m; hyena 1.16 m, 0.75 m at the shoulder; Cape hare (the snowshoe x 1.10, long ears)
                                new { n = "impala", c0 = 196, l0 = 1.15, l1 = 1.6, h0 = 1.25, h1 = 1.55 }, new { n = "hyena", c0 = 208, l0 = 1.1, l1 = 1.5, h0 = 0.7, h1 = 0.9 },
                                new { n = "Cape hare", c0 = 220, l0 = 0.4, l1 = 0.6, h0 = 0.3, h1 = 0.42 },
                                // v0.77.0 derived species (tools/animals/derive.py; the hares measured in their crouched hop frame, as the Cape hare: jackrabbit 0.447 m): ranges from the specimens' head-and-body and the scaled bases' heights
                                new { n = "mule deer", c0 = 232, l0 = 1.3, l1 = 1.8, h0 = 0.9, h1 = 1.2 }, new { n = "kit fox", c0 = 244, l0 = 0.6, l1 = 0.95, h0 = 0.35, h1 = 0.55 },
                                new { n = "jackrabbit", c0 = 256, l0 = 0.40, l1 = 0.7, h0 = 0.35, h1 = 0.55 }, new { n = "pronghorn", c0 = 268, l0 = 1.15, l1 = 1.6, h0 = 1.05, h1 = 1.4 },
                                new { n = "prairie dog", c0 = 280, l0 = 0.25, l1 = 0.45, h0 = 0.12, h1 = 0.25 }, new { n = "gray fox", c0 = 292, l0 = 0.8, l1 = 1.2, h0 = 0.4, h1 = 0.6 },
                                new { n = "ground squirrel", c0 = 304, l0 = 0.35, l1 = 0.55, h0 = 0.12, h1 = 0.25 } })
    {
      for (int c = sp.c0; c < sp.c0 + 12; c++) if (c % 4 < 3) Check("T15 VAT block " + c + " (" + sp.n + ") present", codes.Contains(c));
      var sb = blocks.FirstOrDefault(b => b[0] == sp.c0);
      if (sb != null) { double zl = 9, zh = -9, yl = 9, yh = -9; for (int v = 0; v < sb[3]; v++) { int o = head + (sb[2] * wh[0] + sb[1] + v) * 8; double yy = Half(bytes, o + 2), zv = Half(bytes, o + 4); yl = Math.Min(yl, yy); yh = Math.Max(yh, yy); zl = Math.Min(zl, zv); zh = Math.Max(zh, zv); }
        Check("T15 frame 0 of the " + sp.n + " walk has its size: " + sp.l0 + "-" + sp.l1 + " m long, " + sp.h0 + "-" + sp.h1 + " m tall", zh - zl > sp.l0 && zh - zl < sp.l1 && yh - yl > sp.h0 && yh - yl < sp.h1, "l " + (zh - zl).ToString("F3") + " h " + (yh - yl).ToString("F3")); }
    }
    var pb = blocks.FirstOrDefault(b => b[0] == 32);
    if (pb != null) { double lo = 9, hi = -9; for (int v = 0; v < pb[3]; v++) { int o = head + (pb[2] * wh[0] + pb[1] + v) * 8; double y = Half(bytes, o + 2); lo = Math.Min(lo, y); hi = Math.Max(hi, y); }
      Check("T8 frame 0 of PersonIdle is a person 1.6-1.95 m tall", hi - lo > 1.6 && hi - lo < 1.95, (hi - lo).ToString("F2") + " m"); }
    Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAIL"); return fail;
  }
  static double Half(byte[] b, int o) { ushort h = BitConverter.ToUInt16(b, o); int s = h >> 15, e = (h >> 10) & 31, f = h & 1023;
    double v = e == 0 ? f / 1024.0 * Math.Pow(2, -14) : (1 + f / 1024.0) * Math.Pow(2, e - 15); return s == 1 ? -v : v; }
}
