// ClockStub: a stand-in for Hopeless Water's clock (HopelessWorlds.Net.WorldSeconds, IceSeason.DaySeconds, read from Water's source 2026-11-02) for ClockCheck.
namespace HopelessWater { internal static class PlanetWater { internal static object For(VRageMath.Vector3D p) { return null; } internal static double Shift(object a, object b) { return 0; } static System.Collections.Hashtable _by = new System.Collections.Hashtable(); } }
namespace HopelessWorlds {
  internal static class Net { internal static double Secs; internal static double WorldSeconds() { return Secs; } }
  internal static class IceSeason { internal const double YearDays = 365; internal const double YearSeconds = 96 * 3600.0; internal const double DaySeconds = YearSeconds / YearDays; } }
