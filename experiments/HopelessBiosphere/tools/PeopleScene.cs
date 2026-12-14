// PeopleScene (v0.67.0, saved tool): the REAL city (CityGen), walk graph (Nav), simulation (Residents, GOAP) and poses (Poses.Of, the
// code Game/People.cs draws from), stepped to a clock time, written as station_preview JSON plus every resident's pose, for
// tools/people_scene.py. usage: mono PeopleScene.exe <buildings> <seed> <day> <hour> <out.json>
using System; using System.IO; using System.Linq; using System.Text; using HopelessBiosphere.Settlement; using HopelessBiosphere.People;
class PeopleScene { static void Main(string[] a) {
  Func<int,int,double> g=(x,z)=>2.0*Math.Sin(x*0.13)+1.5*Math.Cos(z*0.21+x*0.04)+6.0*Math.Sin(x*0.02)+4.0*Math.Cos(z*0.025);
  int size=int.Parse(a[0]), seed=int.Parse(a[1]); double until=int.Parse(a[2])*24+double.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture);
  var c=CityGen.Make(seed,size,g); var n=Nav.Build(c,g); var r=new Residents(c,n,seed);
  while (r.Clock < until - 1e-9) r.Step(Math.Min(1.0/60, until - r.Clock));
  Func<int,int,double> gUp=(x,z)=>g(x,z)-c.OriginUpM; var I=System.Globalization.CultureInfo.InvariantCulture;
  var sb=new StringBuilder("{\"report\":\""+c.Report.Replace("\"","'")+"\",\"origin_up\":"+c.OriginUpM.ToString("R",I)+",\"clock\":"+r.Clock.ToString("R",I)+",\"ground\":[");
  bool first=true; for(int x=c.X0-4;x<=c.X1+4;x++) for(int z=c.Z0-4;z<=c.Z1+4;z++){ sb.Append(first?"":",").Append("["+x+","+z+","+g(x,z).ToString("R",I)+"]"); first=false; }
  sb.Append("],\"blocks\":["); first=true;
  foreach(var p in c.Blocks){ int mx=p.Cells.Min(q=>q[0]),my=p.Cells.Min(q=>q[1]),mz=p.Cells.Min(q=>q[2]); int sx=p.Cells.Max(q=>q[0])-mx+1,sy=p.Cells.Max(q=>q[1])-my+1,sz=p.Cells.Max(q=>q[2])-mz+1;
    sb.Append(first?"":",").Append("{\"s\":\""+p.Subtype+"\",\"r\":\""+p.Role+"\",\"x\":"+mx+",\"y\":"+my+",\"z\":"+mz+",\"sx\":"+sx+",\"sy\":"+sy+",\"sz\":"+sz+",\"f\":\""+p.Fwd+"\",\"b\":"+p.Building+"}"); first=false; }
  sb.Append("],\"buildings\":["+string.Join(",",c.Buildings.Select(b=>"["+b.Id+",\""+b.Kind+"\","+b.X0+","+b.Z0+","+b.W+","+b.D+","+b.Floors+"]"))+"],\"people\":["); first=true;
  foreach(var p in r.People){ var po=Poses.Of(r,p,gUp); uint h=(uint)p.Id*2654435761u;
    sb.Append(first?"":",").Append("["+po.Clip+","+po.X.ToString("R",I)+","+po.Y.ToString("R",I)+","+po.Z.ToString("R",I)+","+po.Fx.ToString("R",I)+","+po.Fz.ToString("R",I)+","+((h>>8)/16777216.0).ToString("R",I)+",\""+p.Doing+"\","+p.Home+"]"); first=false; }
  File.WriteAllText(a[4], sb.Append("]}").ToString());
  Console.WriteLine("day "+(int)(r.Clock/24)+" "+(r.Clock%24).ToString("F2")+" h: "+r.People.Count+" residents; "+string.Join(", ",r.People.GroupBy(p=>p.Doing).Select(q=>q.Key+" "+q.Count())));
} }
