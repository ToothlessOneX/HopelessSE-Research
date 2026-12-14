using System; using HopelessVolumetrics;
class B { static void Main() {
  // THE MODEL'S OWN PLANETARY ALBEDO, area-weighted over its own climatology,
  // rather than against an optical depth I assumed.
  Climatology.Open(60000.0, 1200.0, 15.0, 365.0, 23.44);
  // no FillAll: At() fills what it is asked for, and this probe touches a
  // few thousand cells rather than the whole table.
  Console.WriteLine("climatology ready: " + Climatology.Ready
                    + ", " + Climatology.Cells + " cells");

  double sumA = 0.0, sumW = 0.0, sumTau = 0.0, sumCover = 0.0;
  double thick = 0.0, thin = 0.0;
  double cover = Defines.LowShare * CloudField.IsccpCloudAmount;
  int n = 0;
  for (int li = 0; li < 37; li++) {
    double lat = -90.0 + li * 5.0;
    double w = Math.Cos(lat * Math.PI / 180.0);
    for (int m = 0; m < 12; m++) {
      double doy = (m + 0.5) * 365.0 / 12.0;
      double decl = DayCycle.SolarDeclinationDeg(doy, 365.0, 23.44);
      for (int h = 0; h < 24; h += 3) {
        var c = Climatology.At(lat, h / 24.0, doy, 0.71);
        if (!c.Filled) continue;
        double mu = DayCycle.SinElevation(lat, decl, h / 24.0);
        if (mu <= 0.0) continue;             // albedo is a daylight quantity
        double sa = Overturning.SurfaceAlbedo(0.71, 0.0);
        double a = Overturning.PlanetaryAlbedo(cover, c.OpticalDepth, mu, sa);
        // weight by the sunlight actually arriving: an albedo is a ratio of
        // fluxes, so a dark polar winter must not count as much as noon
        double wt = w * mu;
        sumA += a * wt; sumW += wt;
        sumTau += c.OpticalDepth * wt; sumCover += cover * wt; n++;
        if (c.OpticalDepth > 25.0) thick += wt;
        if (c.OpticalDepth < 4.0) thin += wt;
      }
    }
  }
  Console.WriteLine();
  Console.WriteLine("insolation-weighted over {0} filled cell-hours:", n);
  Console.WriteLine("  cloud cover        {0:F3}   (Earth 0.67)", sumCover/sumW);
  Console.WriteLine("  cloud optical depth {0:F2}   (Earth low-cloud mean 8 to 12)",
                    sumTau/sumW);
  Console.WriteLine("  optically THICK (tau>25) over {0:F1} per cent of the"
                    + " sunlit planet", 100.0*thick/sumW);
  Console.WriteLine("  optically thin  (tau<4)  over {0:F1} per cent",
                    100.0*thin/sumW);
  Console.WriteLine("  PLANETARY ALBEDO   {0:F3}   (Earth 0.29-0.30, CERES)",
                    sumA/sumW);
} }
