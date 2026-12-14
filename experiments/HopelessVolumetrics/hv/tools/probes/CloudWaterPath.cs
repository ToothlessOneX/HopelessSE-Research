using System; using HopelessVolumetrics;
class T { static void Main() {
  Console.WriteLine("airmass       sea?  base    top    LWP g/m2  r_e um   tau  frac of adiabatic");
  var cases = new double[][] {
    new double[]{15,13,1}, new double[]{22,14,0},
    new double[]{28,22,1}, new double[]{5,2,0} };
  foreach (var c in cases) {
    var s = Sounding.Standard(c[0], c[1]);
    bool mar = c[2] > 0.5;
    var p = CloudProfile.FromSounding(s, mar);
    double tau = p.VerticalOpticalDepth();
    // Liquid water path by integrating the profile's own liquid water content
    int N = 400; double lwp = 0.0;
    if (p.TopM > p.BaseM) {
      double dz = (p.TopM - p.BaseM) / N;
      for (int i = 0; i < N; i++) lwp += p.LwcAt(p.BaseM + dz*(i+0.5)) * dz;
    }
    double re = p.EffRadiusM;
    // An adiabatic cloud condenses LwcSlope per metre, so its water path is
    // half the slope times the depth squared. Real stratocumulus entrains dry
    // air and comes out at 0.3 to 0.7 of that; a cloud sitting AT adiabatic
    // is one whose entrainment is not biting.
    double depth = p.TopM - p.BaseM;
    double adiabatic = 0.5 * p.LwcSlope * depth * depth;
    Console.WriteLine("{0,3:F0}/{1,-3:F0} C  {2,5}  {3,6:F0} {4,6:F0} {5,9:F1} {6,8:F2} {7,6:F1} {8,8:F2}",
      c[0], c[1], mar ? "sea" : "land", p.BaseM, p.TopM, lwp*1000.0, re*1e6, tau,
      adiabatic > 0 ? lwp/adiabatic : 0.0);
  }
  Console.WriteLine();
  Console.WriteLine("Measured marine stratocumulus: LWP 40-150 g/m2,");
  Console.WriteLine("effective radius 8-15 um, optical depth 8-20.");
  Console.WriteLine("tau = 3 LWP / (2 rho_w r_e), so a radius half as big");
  Console.WriteLine("doubles the optical depth for the same water.");
} }
