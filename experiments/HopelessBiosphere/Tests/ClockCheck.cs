// ClockCheck (v0.38.1): the fish follow ONE clock, Hopeless Water's season clock. WaterLink.SharedDays reads it by reflection from Water's
// assembly; here from a stand-in (Tests/ClockStub.cs) with Water's own constants (a year in 96 h, a season day 946.8 s).
// usage: mono ClockCheck.exe <stub HopelessWater.dll> <HopelessBiosphere.dll>
using System; using System.Reflection;
class ClockCheck { static int Main(string[] a) {
  var water = Assembly.LoadFrom(a[0]); var bio = Assembly.LoadFrom(a[1]); int fail = 0;
  var secs = water.GetType("HopelessWorlds.Net").GetField("Secs", BindingFlags.Static | BindingFlags.NonPublic);
  var sd = bio.GetType("HopelessBiosphere.WaterLink").GetMethod("SharedDays", BindingFlags.Static | BindingFlags.NonPublic);
  foreach (var s in new[] { 0.0, 946.8493150684932, 96 * 3600.0, 2 * 96 * 3600.0 + 946.8493150684932 * 10 }) {
    secs.SetValue(null, s); double d = (double)sd.Invoke(null, null), want = s / (96 * 3600.0 / 365);
    bool ok = Math.Abs(d - want) < 1e-6; if (!ok) fail++; Console.WriteLine((ok ? "PASS" : "FAIL") + " world " + s + " s -> shared day " + d.ToString("0.000") + " (want " + want.ToString("0.000") + ")"); }
  Console.WriteLine(fail == 0 ? "CLOCK PASS" : "CLOCK FAIL"); return fail; } }
