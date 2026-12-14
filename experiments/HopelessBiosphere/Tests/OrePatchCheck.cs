using System; using System.Reflection; using System.Runtime.InteropServices;
// OrePatchCheck (v0.40.0): the ore layout's patch target and every game field it writes exist in the game's own Sandbox.Game.dll, and the
// hash of a bordered face (the game's MyCubemapData layout) equals the file's plain-face hash.
// usage: mono OrePatchCheck.exe <HopelessBiosphere.dll> <Sandbox.Game.dll>
class OrePatchCheck { static unsafe int Main(string[] a) {
  var bio = Assembly.LoadFrom(a[0]); var t = bio.GetType("HopelessBiosphere.OreLayout");
  var tm = (MethodBase)t.GetMethod("TargetMethod", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
  if (tm == null) Fail(); Console.WriteLine("target: " + (tm == null ? "NOT FOUND" : tm.DeclaringType.FullName + "(" + string.Join(", ", Array.ConvertAll(tm.GetParameters(), p => p.ParameterType.Name)) + ")"));
  var cd = Assembly.LoadFrom(a[1]).GetType("Sandbox.Engine.Voxels.Planet.MyCubemapData`1").MakeGenericType(typeof(byte));
  foreach (var n in new[] { "Data", "m_realResolution" }) { if (cd.GetField(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) == null) Fail(); Console.WriteLine("field " + n + ": " + (cd.GetField(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null)); }
  if (cd.GetProperty("Resolution") == null) Fail();
  Console.WriteLine("Resolution property: " + (cd.GetProperty("Resolution") != null));
  var wc = Assembly.LoadFrom(a[1]).GetType("Sandbox.Engine.Voxels.Planet.MyCubemap");
  if (wc.GetProperty("Faces") == null || HarmonyLib.AccessTools.Method(wc, "PrepareSides") == null) Fail();
  Console.WriteLine("Faces: " + (wc.GetProperty("Faces") != null) + ", PrepareSides: " + (HarmonyLib.AccessTools.Method(wc, "PrepareSides") != null));
  // pointer hash = array hash on a bordered buffer
  int res = 64, real = res + 2; var face = new byte[res * res]; var r = new Random(3); r.NextBytes(face);
  var buf = new byte[real * real]; for (int y = 0; y < res; y++) for (int x = 0; x < res; x++) buf[(y + 1) * real + x + 1] = face[y * res + x];
  var hp = t.GetMethod("HashBordered", BindingFlags.Static | BindingFlags.NonPublic);
  var ha = t.GetMethod("Hash", BindingFlags.Static | BindingFlags.NonPublic, null, new[] { typeof(byte[]), typeof(int) }, null);
  { ulong h1 = (ulong)hp.Invoke(null, new object[] { buf, res, real }); ulong h2 = (ulong)ha.Invoke(null, new object[] { face, res }); if (h1 != h2) Fail(); Console.WriteLine("bordered hash = plain hash: " + (h1 == h2)); }
  Console.WriteLine(_f == 0 ? "ORE PATCH PASS" : "ORE PATCH FAIL");
  return _f; }
  static int _f; static void Fail() { _f++; } }
