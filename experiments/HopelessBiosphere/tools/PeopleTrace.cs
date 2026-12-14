// PeopleTrace (v0.67.0, saved tool): runs the REAL residents simulation (Core/People) on a generated city and writes, every N game
// minutes, every resident's cell position and activity, plus the city's building footprints, to JSON for tools/people_preview.py.
// usage: mono PeopleTrace.exe <buildings> <seed> <days> <every_min> <out.json>
using System; using System.IO; using System.Linq; using System.Text; using HopelessBiosphere.Settlement; using HopelessBiosphere.People;
class PeopleTrace { static void Main(string[] a){
  Func<int,int,double> g=(x,z)=>2.0*Math.Sin(x*0.13)+1.5*Math.Cos(z*0.21+x*0.04)+6.0*Math.Sin(x*0.02)+4.0*Math.Cos(z*0.025);
  var c=CityGen.Make(int.Parse(a[1]),int.Parse(a[0]),g); var n=Nav.Build(c,g); var r=new Residents(c,n,int.Parse(a[1])); int days=int.Parse(a[2]), every=int.Parse(a[3]);
  var sb=new StringBuilder("{\"buildings\":["); sb.Append(string.Join(",",c.Buildings.Select(b=>"["+b.X0+","+b.Z0+","+b.W+","+b.D+",\""+b.Kind+"\","+b.Floors+"]")));
  sb.Append("],\"walks\":["); sb.Append(string.Join(",",c.Walks.Select(w=>"["+string.Join(",",w.Path.Select(p=>"["+p[0]+","+p[1]+"]"))+"]"))); sb.Append("],\"frames\":[");
  bool first=true; for(int i=0;i<days*1440;i++){ r.Step(1.0/60); if((i+1)%every!=0) continue;
    sb.Append(first?"":",").Append("{\"t\":"+((i+1)/60.0).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+",\"p\":["); first=false;
    sb.Append(string.Join(",",r.People.Select(p=>"["+((int)p.Pos[0])+","+((int)p.Pos[1])+","+((int)p.Pos[2])+","+(int)p.Doing+"]"))); sb.Append("]}"); }
  File.WriteAllText(a[4],sb.Append("]}").ToString()); Console.WriteLine("wrote "+a[4]+": "+r.People.Count+" residents"); } }
