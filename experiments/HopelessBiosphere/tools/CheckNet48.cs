// CheckNet48: every call/field a built plugin makes into mscorlib/System/System.Core/netstandard must exist in the .NET Framework 4.8
// API (mono's 4.8-api reference assemblies, which list exactly 4.8's surface). Exit 1 on any miss. (saved tool)
// usage: mono CheckNet48.exe <plugin.dll> [4.8-api folder]
using System; using System.IO; using System.Linq; using Mono.Cecil;
class CheckNet48 { static int Main(string[] a) {
  string api = a.Length > 1 ? a[1] : "/usr/lib/mono/4.8-api";
  var res = new DefaultAssemblyResolver(); res.AddSearchDirectory(api); res.AddSearchDirectory(Path.Combine(api, "Facades"));
  var m = ModuleDefinition.ReadModule(a[0], new ReaderParameters { AssemblyResolver = res });
  var sys = new[] { "mscorlib", "System", "System.Core", "netstandard" };
  int n = 0, miss = 0;
  foreach (var r in m.GetMemberReferences())
  {
    var scope = r.DeclaringType.Scope.Name; if (!sys.Contains(scope)) continue;
    n++; IMemberDefinition d = null;
    try { d = r is MethodReference mr ? (IMemberDefinition)mr.Resolve() : r is FieldReference fr ? fr.Resolve() : null; } catch { }
    if (d == null) { Console.WriteLine("MISSING in .NET 4.8: " + r.FullName); miss++; }
  }
  Console.WriteLine(n + " runtime references checked, " + miss + " missing"); return miss == 0 ? 0 : 1; } }
