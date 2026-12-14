// Regress042.cs - the three faults 0.42.0 fixed stay fixed.
using System; using HopelessVolumetrics;
static class Regress042 {
  static int pass, fail;
  static void Ok(string l, bool ok, string d) { if (ok) pass++; else fail++; Console.WriteLine("  " + (ok ? "PASS" : "FAIL") + "  " + l + "   " + d); }
  static int Main() {
    Climatology.Open(60000, 7200, 15.0, 365, 23.44);
    // 1. a moment asked for every frame still finishes
    var z = new ZonalForcing(); int frames = 0;
    while (frames < 100) { z.Begin(0.25, 40.0); frames++; if (z.Advance(2)) break; }
    Ok("ZonalForcing: Begin each frame keeps the progress", z.Ready && frames <= (ZonalForcing.Bands + 1) / 2 + 1, frames + " frames for " + ZonalForcing.Bands + " bands at 2 a frame");
    // 2. a cold column with nothing falling is not snow
    var s = Sounding.Standard(-12.0, -13.0);
    var w = WeatherTypes.Assess(s, 0.9, 20.0, -15.0, 0.0, 3.0, 0.0, 0.0, 0.0);
    Ok("Assess: cold, foggy, 0 mm/h is not snow", w.Kind != WeatherKind.Snow && w.Kind != WeatherKind.HeavySnow, "kind " + w.Kind);
    var w2 = WeatherTypes.Assess(s, 0.9, 400.0, -15.0, 1.0, 3.0, 0.0, 0.0, 0.0);
    Ok("Assess: cold, 1 mm/h is snow", w2.Kind == WeatherKind.Snow || w2.Kind == WeatherKind.HeavySnow, "kind " + w2.Kind);
    // 3. the climatology rains outside the tropics (stratiform term)
    double r = 0; for (int m = 0; m < 12; m++) r += Climatology.At(55.0, 0.5, (m + 0.5) * 365 / 12.0, 0.0).RainMmPerHourAtFullCover;
    Ok("Climatology: 55 N land has precipitation over the year", r / 12 > 0.01, (r / 12 * 24).ToString("F2") + " mm/day at full cover");
    Console.WriteLine(fail == 0 ? "ALL " + pass + " 0.42.0 REGRESSION CHECKS PASSED" : fail + " FAILED");
    return fail; } }
