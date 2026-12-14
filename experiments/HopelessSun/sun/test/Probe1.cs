using System; using VRageMath; using HopelessSun; using System.Collections.Generic;
static class P { static void Main() {
  Console.WriteLine("sun rgb " + SunPhysics.SunRgb);
  foreach (var nm in new[]{465.0,549,611,617.3}) Console.WriteLine(nm + " LD limb " + SunPhysics.Ld(nm,0).ToString("0.000") + " mean " + SunPhysics.LdMean(nm).ToString("0.000"));
  // Spencer normalisation: integral over the field of P (theta deg) 2 pi theta dtheta
  double f0=0,f1=0,f2=0; for(double t=0.00001;t<90;t+=0.00001*Math.Max(1,t*100)){ double dt=0.00001*Math.Max(1,t*100); f0+=2.61e6*Math.Exp(-(t/0.02)*(t/0.02))*2*Math.PI*t*dt; f1+=SunPhysics.SpencerF1(t)*2*Math.PI*t*dt; f2+=SunPhysics.SpencerF2(t)*2*Math.PI*t*dt;}
  Console.WriteLine("spencer int f0 "+f0.ToString("0.000")+" f1 "+f1.ToString("0.000")+" f2 "+f2.ToString("0.000")+" P "+(0.384*f0+0.478*f1+0.138*f2).ToString("0.000"));
  var a = new Atmo{ Centre=Vector3D.Zero, PlanetR=60000, AtmoR=60000*1.75, RayleighScattering=new Vector3D(100,84,63), MieColorScattering=new Vector3D(44,62,150), RayleighHeight=36, RayleighHeightSpace=15, RayleighTransitionModifier=0.4, MieHeight=200, SeaLevelModifier=1, AtmosphereTopModifier=1.1 };
  var cam = new Vector3D(0, 60010, 0);
  var at = new List<Atmo>{a}; var bodies = new List<Occluder>{ new Occluder{Centre=Vector3D.Zero, Radius=60000} };
  foreach (var el in new[]{90.0,45,20,10,5,2,1,0.5,0.2,0,-0.1,-0.2,-0.3,-0.5}) {
    double r=el*Math.PI/180; var sun=new Vector3D(Math.Cos(r),Math.Sin(r),0); double vis; Vector3D T,Tz;
    SunPhysics.Air air; var F=SunPhysics.LightFactor(cam,sun,at,bodies,out vis,out T,out Tz,out air);
    Console.WriteLine("elev "+el.ToString("0.0").PadLeft(5)+"  vis "+vis.ToString("0.000")+"  T "+T.X.ToString("0.000")+" "+T.Y.ToString("0.000")+" "+T.Z.ToString("0.000")+"  Tz "+Tz.X.ToString("0.000")+" "+Tz.Y.ToString("0.000")+" "+Tz.Z.ToString("0.000")+"  F "+F.X.ToString("0.000")+" "+F.Y.ToString("0.000")+" "+F.Z.ToString("0.000"));
  }
}}
