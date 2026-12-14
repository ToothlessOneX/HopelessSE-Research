// FlapSim.cs - does the forecast's "now" flip between weather kinds from one
// 15 s build to the next? Real src code, same call as plugin/Weather.Frame.
using System; using HopelessVolumetrics;
static class FlapSim { static void Main(string[] a) {
  const double R=60000, DL=7200, Y=365, T=23.44;
  var wind = WindProfile.Default(9.0, 0.7);
  Climatology.Open(R, DL, 15.0, Y, T);
  if (a.Length > 0) { byte[] pl; string why; long k = Convert.ToInt64(System.IO.Path.GetFileNameWithoutExtension(a[0]).Split('-')[2], 16);
    if (Store.Unwrap(System.IO.File.ReadAllBytes(a[0]), HeightField.Kind, k, out pl, out why)) { Climatology.SetTerrain(new FieldTerrain(HeightField.FromBytes(pl))); Console.WriteLine("terrain on"); } }
  for (double lat=-80; lat<=80; lat+=4) for (double lon=-3; lon<=3; lon+=0.75) {
    int flips=0; WeatherKind last=WeatherKind.Clear; bool first=true; string seq="";
    double dn = 40.3;
    for (int i=0;i<40;i++) {
      var o = Forecast.At(0.0, lat, lon, dn, 0.0, double.NaN, Y, T, wind, Climatology.Context);
      if (!first && o.Kind!=last) { flips++; if (seq.Length<200) seq += " "+i+":"+o.Kind+"(vis "+o.VisibilityM.ToString("F0")+" rain "+o.RainMmPerHour.ToString("F2")+")"; }
      last=o.Kind; first=false; dn += 15.0/DL;
    }
    if (flips>3) Console.WriteLine(string.Format("lat {0,4} lon {1,4}: {2} flips in 40 builds (10 min) {3}", lat, lon, flips, seq));
  }
}}
