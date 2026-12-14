// PrecipZonal.cs - the climatology's zonal-mean precipitation (land and sea),
// mm/day, at full cover x the snow model's 0.6 cover, to set beside GPCP.
using System; using HopelessVolumetrics;
static class PrecipZonal { static void Main() {
  Climatology.Open(60000, 7200, 15.0, 365, 23.44);
  Console.WriteLine(" lat   land mm/d  sea mm/d   (conv+strat at full cover x 0.6)");
  for (int lat=-90; lat<=90; lat+=10) {
    double land=0, sea=0; int n=0;
    for (int m=0;m<12;m++) for (int h=0;h<24;h+=3) {
      double doy=(m+0.5)*365/12.0;
      land += Climatology.At(lat, h/24.0+0.001, doy, 0.0).RainMmPerHourAtFullCover;
      sea  += Climatology.At(lat, h/24.0+0.001, doy, 1.0).RainMmPerHourAtFullCover; n++; }
    Console.WriteLine(string.Format("{0,4}  {1,9:F2}  {2,8:F2}", lat, land/n*24*0.6, sea/n*24*0.6));
  } } }
