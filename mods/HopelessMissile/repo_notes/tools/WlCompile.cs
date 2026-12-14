// Compile a mod's scripts with THE GAME'S OWN compiler and whitelist (VRage.Scripting.MyScriptCompiler, MyApiTarget.Mod, the
// whitelist filled by SpaceEngineers.Game's own MySpaceGameDefaultIlChecker) -- the same analyser the game runs at world load.
using System; using System.IO; using System.Linq; using System.Reflection; using System.Collections.Generic;
class W {
  static int Main(string[] a) {
    string bin = a[0], dir = a[1];
    AppDomain.CurrentDomain.AssemblyResolve += (s,e)=>{ var p=Path.Combine(bin,new AssemblyName(e.Name).Name+".dll"); return File.Exists(p)?Assembly.LoadFrom(p):null; };
    var vs = Assembly.LoadFrom(Path.Combine(bin,"VRage.Scripting.dll"));
    var vr = Assembly.LoadFrom(Path.Combine(bin,"VRage.dll"));
    var seg = Assembly.LoadFrom(Path.Combine(bin,"SpaceEngineers.Game.dll"));
    var scr = vs.GetType("VRage.Scripting.MyVRageScripting").GetMethod("Create").Invoke(null,null);
    var names = new[]{"Sandbox.Game.dll","Sandbox.Common.dll","Sandbox.Graphics.dll","VRage.dll","VRage.Library.dll","VRage.Math.dll","VRage.Game.dll","VRage.Render.dll","VRage.Input.dll","SpaceEngineers.ObjectBuilders.dll","SpaceEngineers.Game.dll","System.Collections.Immutable.dll","ProtoBuf.Net.Core.dll"};
    var refs = new List<string>(); refs.Add(typeof(object).Assembly.Location); refs.Add(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location),"Facades","netstandard.dll"));
    refs.Add(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location),"Facades","System.Runtime.dll"));
    refs.Add(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location),"Facades","System.Collections.dll"));
    refs.Add(typeof(System.Linq.Enumerable).Assembly.Location); refs.Add(typeof(System.Uri).Assembly.Location);
    foreach (var n in names) refs.Add(Path.Combine(bin,n));
    foreach (var n in names) Assembly.LoadFrom(Path.Combine(bin,n));
    var init = scr.GetType().GetMethod("Initialize");
    init.Invoke(scr, new object[]{ System.Threading.Thread.CurrentThread, refs, new Type[0], new string[]{"STABLE"}, null, false });
    var batch = scr.GetType().GetMethod("OpenWhitelistBatch").Invoke(scr,null);
    var chk = seg.GetType("SpaceEngineers.Game.MySpaceGameDefaultIlChecker");
    foreach (var m in new[]{"AllowDefaultNamespaces","AllowSandboxNamespaces","AllowSpaceEngineersNamespaces"})
      try { chk.GetMethod(m, BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new[]{batch}); }
      catch (TargetInvocationException ex) { Console.WriteLine("whitelist "+m+" threw: "+ex.InnerException); return 3; }
    ((IDisposable)batch).Dispose();
    var compT = vs.GetType("VRage.Scripting.MyScriptCompiler"); var comp = compT.GetField("Static").GetValue(null);
    var scriptT = vr.GetType("VRage.Scripting.Script"); var msgT = vr.GetType("VRage.Scripting.Message");
    var listT = typeof(List<>).MakeGenericType(scriptT); var scripts = (System.Collections.IList)Activator.CreateInstance(listT);
    foreach (var f in Directory.GetFiles(dir,"*.cs",SearchOption.AllDirectories)) scripts.Add(Activator.CreateInstance(scriptT, f, File.ReadAllText(f)));
    var msgs = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(msgT));
    var apiT = vr.GetType("VRage.Scripting.MyApiTarget"); var mod = Enum.Parse(apiT,"Mod");
    var cm = compT.GetMethod("Compile");
    Console.WriteLine("compile: " + string.Join(", ", cm.GetParameters().Select(p=>p.ParameterType.Name+" "+p.Name)));
    var task = cm.Invoke(comp, new object[]{ mod, "MissileCheck_"+DateTime.Now.Ticks, scripts, msgs, "Hopeless Missile", false, false });
    var asm = task.GetType().GetProperty("Result").GetValue(task);
    int errs=0; foreach (var m in msgs) { bool e=(bool)msgT.GetField("IsError").GetValue(m); if(e) errs++; Console.WriteLine((e?"ERROR ":"warn  ")+msgT.GetField("Text").GetValue(m)); }
    Console.WriteLine(asm!=null ? "OK: "+scripts.Count+" file(s) compiled by the game's compiler with the Mod whitelist, "+errs+" error(s)" : "FAILED: "+errs+" error(s)");
    return asm!=null && errs==0 ? 0 : 1;
  }
}
