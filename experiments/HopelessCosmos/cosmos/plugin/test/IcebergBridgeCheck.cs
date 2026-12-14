// usage: MONO_PATH=<game bin>:<dir> mono IcebergBridgeCheck.exe HopelessCosmos.dll  (mcs IcebergBridgeCheck.cs). Expects seed 3: 1,971 bergs.
// BridgeCheck: the plugin's iceberg bridge, offline -- a body made as the plugin makes it, the bridge published, then asked as Waters will ask
using System; using System.Reflection; using System.Collections;
class B { static int Main(string[] a) {
  var asm = Assembly.LoadFrom(a[0]); var cw = asm.GetType("HopelessCosmos.CosmosWorld"); const BindingFlags Any = (BindingFlags)60;
  var bodyT = cw.GetNestedType("Body", Any); var body = Activator.CreateInstance(bodyT, true);
  var planetT = asm.GetType("CosmosPlanet"); var P = planetT.GetMethod("Make", Any).Invoke(null, new object[] { 120.0, 3, -1.0, 20 });
  bodyT.GetField("P").SetValue(body, P); bodyT.GetField("Seed").SetValue(body, 3);
  ((IDictionary)cw.GetField("_bodies", Any).GetValue(null))["3@60000"] = body;
  cw.GetMethod("PublishBridge", Any).Invoke(null, null);
  var f = AppDomain.CurrentDomain.GetData("HopelessCosmos.Icebergs/1") as Func<string, double, double[]>;
  if (f == null) { Console.WriteLine("BRIDGE NOT PUBLISHED"); return 1; }
  var arr = f("HopelessCosmos", 60000); var other = f("EarthLike", 60000);
  Console.WriteLine("BRIDGECHECK: " + (arr == null ? "null" : (arr.Length / 9) + " bergs, first: dir " + arr[0].ToString("0.0000") + "," + arr[1].ToString("0.0000") + "," + arr[2].ToString("0.0000") + " seed " + arr[3] + " size " + arr[4] + " shape " + arr[5] + " giant " + arr[6] + " grounded " + arr[7]) + "; another planet: " + (other == null ? "null (right)" : "NOT NULL"));
  return arr != null && other == null ? 0 : 1; } }
