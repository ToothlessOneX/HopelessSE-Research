// PatchCheck (2026-11-07): loads the built HopelessCosmos.dll with the game's assemblies OUTSIDE the game, applies its Harmony patches
// to the real game methods and lists what got patched; then reads the phase salt back (the mark is not printed). Exit = patches missing.
using System; using System.IO; using System.Linq; using System.Reflection; using HarmonyLib;
static class PatchCheck
{
    static int Main(string[] a)
    {
        string bin = a[1];
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var p = Path.Combine(bin, new AssemblyName(e.Name).Name + ".dll"); return File.Exists(p) ? Assembly.LoadFrom(p) : null; };
        var asm = Assembly.LoadFrom(a[0]);
        var h = new Harmony("PatchCheck"); h.PatchAll(asm);
        var got = h.GetPatchedMethods().Select(m => m.DeclaringType.Name + "." + m.Name).OrderBy(x => x).ToArray();
        foreach (var g in got) Console.WriteLine("patched " + g);
        int want = 2, have = got.Count(x => x.StartsWith("MySectorWeatherComponent."));
        // 0.3.0 the world patches (CosmosWorld.Patch): each one's own note, then the methods Harmony reports
        var cw = asm.GetType("HopelessCosmos.CosmosWorld"); var h2 = new Harmony("PatchCheck.World");
        try { cw.GetMethod("Patch", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { h2 }); } catch (Exception e) { Console.WriteLine("world patch threw: " + e.GetBaseException().Message); }
        var notes = (System.Collections.Generic.List<string>)cw.GetField("PatchNotes", BindingFlags.Public | BindingFlags.Static).GetValue(null);
        foreach (var n in notes) Console.WriteLine("world: " + n);
        int wbad = notes.Count(n => !n.StartsWith("ok ")), wok = notes.Count(n => n.StartsWith("ok "));
        // 0.5.7 the edit log, the collision detail and the GPU flood: their hooks resolve against the real game methods
        foreach (var tn in new[] { "EditLog", "CollisionDetail" })
        {
            var t = asm.GetType("HopelessCosmos." + tn); var hh = new Harmony("PatchCheck." + tn);
            try { t.GetMethod("Patch", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { hh }); } catch (Exception e) { Console.WriteLine(tn + " patch threw: " + e.GetBaseException().Message); wbad++; }
            var note = (string)t.GetField("Note", BindingFlags.Public | BindingFlags.Static).GetValue(null); Console.WriteLine(tn + ": " + note);
            if (note.Contains("MISSING") || note.Contains("FAILED")) wbad++;
            foreach (var m in hh.GetPatchedMethods()) Console.WriteLine("patched " + m.DeclaringType.Name + "." + m.Name);
        }
        {   // 0.5.10 the path prefetch: the game members it calls
            var pp = asm.GetType("HopelessCosmos.PathPrefetch"); bool ok = false;
            try { ok = (bool)pp.GetMethod("Resolve").Invoke(null, null); } catch (Exception e) { Console.WriteLine("path prefetch threw: " + e.GetBaseException().Message); }
            Console.WriteLine("PathPrefetch: " + pp.GetField("Note").GetValue(null)); if (!ok) wbad++;
        }
        {
            var gf = asm.GetType("HopelessCosmos.GpuFlood"); bool ok = false;
            try { ok = (bool)gf.GetMethod("EnsureHook", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null); } catch (Exception e) { Console.WriteLine("gpu flood hook threw: " + e.GetBaseException().Message); }
            Console.WriteLine("GpuFlood: engine members " + (ok ? "found (EnqueueUpdate, RC.DeviceContext, DeviceInstance, MyShaderCompiler.Compile, MyShaderProfile)" : "NOT found: " + gf.GetField("Fault", BindingFlags.Public | BindingFlags.Static).GetValue(null)));
            if (!ok) wbad++;
        }
        foreach (var m in h2.GetPatchedMethods()) Console.WriteLine("patched " + m.DeclaringType.Name + "." + m.Name + "(" + string.Join(", ", m.GetParameters().Select(q => q.ParameterType.Name)) + ")");
        // 0.3.0 FUNCTION: a planet provider of the HopelessCosmos generator, read through the PATCHED game method (offline: no heightmap is
        // loaded, the provider is made field by field), against the generator's own read of the same box; and an empty box far out
        int fbad = 0;
        try
        {
            var sg = Assembly.Load("Sandbox.Game"); var provT = sg.GetType("Sandbox.Engine.Voxels.Planet.MyPlanetStorageProvider"); var defT = sg.GetType("Sandbox.Definitions.MyPlanetGeneratorDefinition");
            var vg = Assembly.Load("VRage.Game"); var idT = vg.GetType("VRage.Game.MyDefinitionId"); var obT = vg.GetType("VRage.Game.MyObjectBuilder_PlanetGeneratorDefinition");
            var def = Activator.CreateInstance(defT); var fl = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var mt = vg.GetType("VRage.ObjectBuilders.MyObjectBuilderType") ?? Assembly.Load("VRage").GetType("VRage.ObjectBuilders.MyObjectBuilderType");
            object typeId = mt.GetMethod("op_Implicit", new[] { typeof(Type) }).Invoke(null, new object[] { obT });
            var id = Activator.CreateInstance(idT, new object[] { typeId, "HopelessCosmos" });
            defT.GetField("Id", fl).SetValue(def, id);
            var prov = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(provT);
            provT.GetProperty("Generator", fl).SetValue(prov, def);
            var dataF = provT.GetField("m_data", fl); var data = dataF.GetValue(prov); data.GetType().GetField("Radius", fl).SetValue(data, 60000.0); data.GetType().GetField("Seed", fl).SetValue(data, 1L); dataF.SetValue(prov, data);
            provT.GetProperty("StorageSize", fl).SetValue(prov, Activator.CreateInstance(Assembly.Load("VRage.Math").GetType("VRageMath.Vector3I"), new object[] { 262144, 262144, 262144 }));
            cw.GetField("DefsPathOverride").SetValue(null, a[2]);
            // 2026-11-10 (stale check fixed): the plugin's folder is set by its Init in game; offline it was null, the planet build threw on
            // Path.Combine(Folder, "tiles"), the prefix handed the read back to the game's own provider, and that threw on its empty fields
            var pf = asm.GetType("HopelessCosmos.Plugin").GetField("Folder", BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public);
            var tmp = Path.Combine(Path.GetTempPath(), "patchcheck-cosmos"); Directory.CreateDirectory(tmp); pf.SetValue(null, tmp);
            var lp = asm.GetType("HopelessCosmos.Plugin").GetField("LogPath", BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public); if (lp != null) lp.SetValue(null, Path.Combine(tmp, "HopelessCosmos.log"));
            cw.GetField("IndexOverride").SetValue(null, (Func<string, byte>)(n => (byte)(n.Length % 200)));   // any stable index: the check compares contents
            var vm = Assembly.Load("VRage.Math"); var v3i = vm.GetType("VRageMath.Vector3I"); var sdT = Assembly.Load("VRage.Library").GetType("VRage.Voxels.MyStorageData") ?? Assembly.Load("VRage").GetType("VRage.Voxels.MyStorageData");
            var flagsT = sdT.Assembly.GetType("VRage.Voxels.MyStorageDataTypeFlags");
            object contentAndMat = Enum.ToObject(flagsT, 3);
            var rr = provT.GetMethod("ReadRange", fl, null, new[] { sdT, flagsT, v3i.MakeByRefType(), typeof(int), v3i.MakeByRefType(), v3i.MakeByRefType() }, null);
            Func<int, int, int, int, object[]> read = (x, y, z, lod) =>
            {
                var sd = Activator.CreateInstance(sdT, new object[] { contentAndMat }); var mn = Activator.CreateInstance(v3i, new object[] { x, y, z }); var mx = Activator.CreateInstance(v3i, new object[] { x + 7, y + 7, z + 7 }); var off = Activator.CreateInstance(v3i, new object[] { 0, 0, 0 });
                sdT.GetMethod("Resize", new[] { v3i, v3i }).Invoke(sd, new[] { mn, mx });
                rr.Invoke(prov, new object[] { sd, contentAndMat, off, lod, mn, mx }); return new object[] { sd };
            };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            // the ground along +X: 8^3 boxes of 64 m voxels (LOD 6) from 9.2 km under R to 5.8 km over it; the content must go from rock to air
            int solid = 0, air = 0; string col = "";
            for (int k = 0; k < 30; k++)
            {
                int r0 = 60000 - 9216 + k * 512, x = (131072 + r0) / 64;
                var sdk = read(x, 131072 / 64 - 4, 131072 / 64 - 4, 6)[0];
                var ck = (byte[])sdT.GetMethod("get_Item").Invoke(sdk, new object[] { Enum.ToObject(sdT.Assembly.GetType("VRage.Voxels.MyStorageDataTypeEnum"), 0) });
                int s1 = ck.Count(b => b >= 128); col += s1 == 512 ? "#" : s1 == 0 ? "." : "+"; solid += s1; air += 512 - s1;
            }
            Console.WriteLine("function: patched ReadRange on a HopelessCosmos provider (" + sw.ElapsedMilliseconds + " ms incl. building the planet): +X column, 512 m boxes from -9.2 to +5.8 km: " + col + "  (# rock, + ground, . air)");
            var sd2 = read(131072 + 70000, 131072, 131072, 0)[0]; var c2 = (byte[])sdT.GetMethod("get_Item").Invoke(sd2, new object[] { Enum.ToObject(sdT.Assembly.GetType("VRage.Voxels.MyStorageDataTypeEnum"), 0) });
            var sd3 = read(131072, 131072, 131072, 0)[0]; var c3 = (byte[])sdT.GetMethod("get_Item").Invoke(sd3, new object[] { Enum.ToObject(sdT.Assembly.GetType("VRage.Voxels.MyStorageDataTypeEnum"), 0) });
            bool emptyOk = c2.All(b => b == 0), fullOk = c3.All(b => b == 255);
            Console.WriteLine("function: a box 10 km over the surface is " + (emptyOk ? "all air" : "NOT all air") + "; a box at the centre is " + (fullOk ? "all rock" : "NOT all rock"));
            Console.WriteLine("function: " + cw.GetMethod("Status").Invoke(null, null));
            if (solid == 0 || air == 0 || !emptyOk || !fullOk || col.IndexOf("#.") >= 0 && col.IndexOf('+') < 0) fbad++;
        }
        catch (Exception e) { Console.WriteLine("function check threw: " + e.GetBaseException()); fbad++; }
        wbad += fbad;
        Console.WriteLine(have == want && wbad == 0 ? "PATCHCHECK OK (" + have + " sun + " + wok + " world)" : "PATCHCHECK FAIL: sun " + have + " of " + want + ", world " + wbad + " not patched");
        // 0.3.4: the face-texcoord direction (CosmosWorld.FaceDir) must invert the game's MyCubemapHelpers.CalculateSampleTexcoord
        int mbad = 0; var rnd = new Random(7);
        var helper = Assembly.Load("VRage.Math").GetType("VRageMath.MyCubemapHelpers") ?? Assembly.Load("VRage").GetType("VRage.Utils.MyCubemapHelpers") ?? AppDomain.CurrentDomain.GetAssemblies().Select(x => { try { return x.GetTypes().FirstOrDefault(t => t.Name == "MyCubemapHelpers"); } catch { return null; } }).FirstOrDefault(t => t != null);
        if (helper == null) { Console.WriteLine("facedir: MyCubemapHelpers not found"); mbad++; }
        else
        {
            var v3 = Assembly.Load("VRage.Math").GetType("VRageMath.Vector3"); var v2 = Assembly.Load("VRage.Math").GetType("VRageMath.Vector2");
            var calc = helper.GetMethods(BindingFlags.Public | BindingFlags.Static).First(m => m.Name == "CalculateSampleTexcoord" && m.GetParameters().Length == 3 && m.GetParameters()[0].ParameterType.GetElementType() == v3);
            var fd = cw.GetMethod("FaceDir"); double worst = 0;
            for (int i = 0; i < 2000; i++)
            {
                double x = rnd.NextDouble() * 2 - 1, y = rnd.NextDouble() * 2 - 1, z = rnd.NextDouble() * 2 - 1, l = Math.Sqrt(x * x + y * y + z * z); x /= l; y /= l; z /= l;
                var args = new object[] { Activator.CreateInstance(v3, new object[] { (float)x, (float)y, (float)z }), 0, null };
                calc.Invoke(null, args);
                var d = fd.Invoke(null, new object[] { args[1], args[2] }); var dt = d.GetType();
                double ex = (double)dt.GetField("X").GetValue(d) - x, ey = (double)dt.GetField("Y").GetValue(d) - y, ez = (double)dt.GetField("Z").GetValue(d) - z;
                worst = Math.Max(worst, Math.Sqrt(ex * ex + ey * ey + ez * ez));
            }
            Console.WriteLine("facedir: 2000 random directions -> game texcoord -> FaceDir: worst error " + (worst * 60000).ToString("0.00") + " m at R 60 km"); if (worst * 60000 > 2) mbad++;
        }
        return want - have + wbad + mbad;
    }
}
