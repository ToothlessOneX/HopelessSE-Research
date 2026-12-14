using System; using HopelessVolumetrics;
class I { static void Main() {
  Console.WriteLine("airmass    inversion  strength  cloud base  cloud TOP  punched?");
  var cases = new double[][] { new double[]{15,13,1}, new double[]{22,14,0},
                               new double[]{28,22,1}, new double[]{5,2,0} };
  foreach (var c in cases) {
    var s = Sounding.Standard(c[0], c[1]);
    var p = CloudProfile.FromSounding(s, c[2] > 0.5);
    bool through = p.TopM > s.InversionHeight + 50.0;
    Console.WriteLine("{0,3:F0}/{1,-3:F0} C {2,9:F0} {3,9:F2} {4,11:F0} {5,10:F0}   {6}",
      c[0], c[1], s.InversionHeight, s.InversionStrength, p.BaseM, p.TopM,
      through ? "YES - straight through it" : "no");
  }
  Console.WriteLine();
  Console.WriteLine("Marine stratocumulus is capped by the subsidence inversion:");
  Console.WriteLine("base about 500-600 m, top 800-900, so 300 m thick.");
} }
