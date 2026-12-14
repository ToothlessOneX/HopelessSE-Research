// HydroPlaceCheck (2026-11-07): the plugin's Hydro river placement (CosmosWorld.HydroPlace, the Harmony postfix's work, done by reflection
// on Hopeless Waters' internal types) run OFFLINE against the INSTALLED HopelessWaters.dll: our planet, Waters' own Region and HydrationPlan
// (rivers on) for the region round a given direction, then HydroPlace. It must reach what AsteroidLab's WaterScene reached there with the
// same shared code (CosmosHydro.Place): the source kinds and counts are printed for the comparison. Exit 1 on a throw.
// usage: mono HydroPlaceCheck.exe <HopelessCosmos.dll> <HopelessWaters.dll> <game bin> <x,y,z>
using System; using System.IO; using System.Linq; using System.Reflection; using System.Collections;
static class HydroPlaceCheck
{
    static int Main(string[] a)
    {
        string bin = a[2]; AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var p = Path.Combine(bin, new AssemblyName(e.Name).Name + ".dll"); return File.Exists(p) ? Assembly.LoadFrom(p) : null; };
        var cos = Assembly.LoadFrom(a[0]); var wat = Assembly.LoadFrom(a[1]); var vm = Assembly.Load("VRage.Math"); var v3 = vm.GetType("VRageMath.Vector3D");
        var fl = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        try
        {
            var pT = cos.GetType("CosmosPlanet"); var mk = pT.GetMethod("Make"); var P = mk.Invoke(null, mk.GetParameters().Select((q, i) => i == 0 ? (object)120.0 : i == 1 ? (object)1 : q.DefaultValue).ToArray());
            double R = (double)pT.GetField("R").GetValue(P);
            var bytes = (byte[])cos.GetType("CosmosManifest").GetMethod("Write").Invoke(null, new object[] { P, "HopelessCosmos", -0.01, 1024, 512 });
            var mT = wat.GetType("HopelessWorlds.Manifest"); object man; using (var ms = new MemoryStream(bytes)) man = mT.GetMethod("Read", fl).Invoke(null, new object[] { ms });
            var p3 = a[3].Split(',').Select(double.Parse).ToArray(); var d0 = Activator.CreateInstance(v3, new object[] { p3[0], p3[1], p3[2] }); d0 = v3.GetMethod("Normalize", new[] { v3 }).Invoke(null, new[] { d0 });
            var surf = pT.GetMethod("Surface");
            // the ground as Hydro asks it: a direction -> its distance from the centre
            var dT = typeof(Func<,>).MakeGenericType(v3, typeof(double));
            var helper = typeof(HydroPlaceCheck).GetMethod("Ground", BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(v3);
            _P = P; _surf = surf; _R = R;
            var ground = Delegate.CreateDelegate(dT, helper);
            double r0 = (double)ground.DynamicInvoke(d0);
            var regT = wat.GetType("HopelessHydro.Region"); var zero = Activator.CreateInstance(v3, new object[] { 0.0, 0.0, 0.0 });
            var point = v3.GetMethod("op_Multiply", new[] { v3, typeof(double) }).Invoke(null, new object[] { d0, r0 });
            var region = Activator.CreateInstance(regT, fl, null, new object[] { zero, point, 1024, 2.0 }, null);
            var planT = wat.GetType("HopelessHydro.HydrationPlan"); var fr = planT.GetField("Rivers", fl); if (fr != null) fr.SetValue(null, true);
            var plan = planT.GetMethod("Make", fl).Invoke(null, new object[] { region, man, 1.0, ground });
            var srcF = planT.GetField("Sources", fl); var kind = wat.GetType("HopelessHydro.Source").GetField("Kind", fl);
            Func<string> kinds = () => string.Join(", ", ((IEnumerable)srcF.GetValue(plan)).Cast<object>().GroupBy(o => (string)kind.GetValue(o)).Select(g => g.Key + " x" + g.Count()));
            Console.WriteLine("Hydro's own plan: " + kinds());
            var hp = cos.GetType("HopelessCosmos.CosmosWorld").GetMethod("HydroPlace");
            var note = (string)hp.Invoke(null, new object[] { plan, region, ground, P, zero });
            Console.WriteLine("HydroPlace: " + note);
            Console.WriteLine("after: " + kinds());
            return 0;
        }
        catch (Exception e) { Console.WriteLine("THREW: " + e); return 1; }
    }
    static object _P, _surf; static double _R;
    static double Ground<T>(T d) { var args = new object[] { d, 1.0, 0.0, 0 }; return _R + (double)((MethodInfo)_surf).Invoke(_P, args); }
}
