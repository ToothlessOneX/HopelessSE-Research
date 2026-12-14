using System; using System.Linq; using System.Reflection; using System.IO;
class D { static void Main(string[] a) {
  string bin="/home/claude/gamebin/";
  AppDomain.CurrentDomain.AssemblyResolve += (s,e)=>{ var p=bin+new AssemblyName(e.Name).Name+".dll"; return File.Exists(p)?Assembly.LoadFrom(p):null; };
  var asms = new[]{"Sandbox.Common","SpaceEngineers.Game","VRage.Game","Sandbox.Game","VRage","VRage.Math","VRage.Scripting","SpaceEngineers.ObjectBuilders"}.Select(n=>Assembly.LoadFrom(bin+n+".dll")).ToArray();
  foreach (var q in a) {
    foreach (var asm in asms) { Type[] ts; try { ts=asm.GetTypes(); } catch(ReflectionTypeLoadException ex){ ts=ex.Types.Where(t=>t!=null).ToArray(); }
      foreach (var t in ts.Where(t=>t.FullName==q || t.Name==q)) {
        Console.WriteLine("== "+t.FullName+" ["+asm.GetName().Name+"] : "+string.Join(",",t.GetInterfaces().Select(i=>i.Name)));
        var fl=BindingFlags.Public|BindingFlags.Instance|BindingFlags.Static|BindingFlags.DeclaredOnly;
        foreach (var m in t.GetMembers(fl)) {
          if (m is MethodInfo && ((MethodInfo)m).IsSpecialName) continue;
          string s=m.ToString(); if (m is PropertyInfo) { var pi=(PropertyInfo)m; s+= " {"+(pi.CanRead?"get;":"")+(pi.CanWrite&&pi.GetSetMethod()!=null?"set;":"")+"}"; }
          Console.WriteLine("   "+m.MemberType+" "+s); }
      } } } } }
