using System; using UnityEngine; using RaymarchedPlumeTrails;
class P {
  static PuffPhysics.Ambient Amb(float z, Vector3 wind){
    float T=288.15f-6.5e-3f*Math.Min(z,11000f); float Pr=101325f*(float)Math.Pow(T/288.15f,5.2559f);
    return new PuffPhysics.Ambient{T=T,P=Pr,rho=Pr/(PuffPhysics.RAir*T),wind=wind};
  }
  static void Run(string name, float z0, float xs, float d, Vector3 u0, float wind10, float groundZ, float tmax, float thrustN=1.6e7f, float dtSlice=0.03f){
    var up=new Vector3(0,1,0); var p=PuffPhysics.Defaults();
    var a0=Amb(z0, Vector3.zero);
    float Te=2000f; float rhoE=a0.P/(PuffPhysics.RExhaust*Te);
    float D0=PuffPhysics.JetDilution(xs,d,a0.rho,rhoE,60f);
    float T0=(Te+(D0-1)*a0.T)/D0; float r0=0.1f*xs;
    float ve=2500f; float mdot0=thrustN/ve; float M0=D0*mdot0*dtSlice;
    float rho0=PuffPhysics.Density(a0.P,T0,M0/D0,M0); r0=PuffPhysics.RadiusFromMass(M0,rho0);
    var s=new PuffPhysics.State{vel=u0/D0,M=M0,Me=M0/D0,T=T0,M0=M0,radius=r0};
    Console.WriteLine($"== {name}: z0={z0} xs={xs} d={d} D0={D0:F1} T0={T0:F0}K v0={s.vel.magnitude:F0}m/s r0={r0:F1}m");
    float z=z0, t=0f, x=0f; float dt=0.02f; float next=0f; float zmax=z;
    while(t<tmax){
      float h=z-groundZ;
      float wind=PuffPhysics.WindAt(wind10,Math.Max(h,1f),0.1f);
      var amb=Amb(z,new Vector3(wind,0,0));
      float g=PuffPhysics.G0;
      PuffPhysics.Step(ref s,dt,amb,up,g,p);
      z+=s.vel.y*dt; x+=s.vel.x*dt;
      if(groundZ>-1e8f){ float hh=z-groundZ; float nh=PuffPhysics.Ground(ref s,hh,up,new Vector3(1,0,0),dt,p); z=groundZ+nh; }
      t+=dt; zmax=Math.Max(zmax,z);
      if(t>=next){ Console.WriteLine($" t={t,5:F1}s  h={z-groundZ,7:F1}m x={x,7:F0}m  |v|={s.vel.magnitude,6:F1} vz={s.vel.y,6:F1}  r={s.radius,6:F1}m  T={s.T,6:F0}K  dilution={s.M/s.Me,7:F0}"); next+=(t<10?1f:(t<60?10f:30f)); }
    }
    Console.WriteLine($"   max height reached: {zmax-groundZ:F0} m");
  }
  static void Main(){
    // 1) pad: jet pointing down, 20 m above ground, vessel at rest
    Run("pad, no wind", 20f, 30f, 3.7f, new Vector3(0,-2500f,0), 0f, 0f, 120f);
    Run("pad, wind 5 m/s", 20f, 30f, 3.7f, new Vector3(0,-2500f,0), 5f, 0f, 120f);
    // 2) free flight at 3 km altitude, vessel climbing 200 m/s: air-frame jet = -(2500-200)
    Run("flight 3km", 3000f, 30f, 3.7f, new Vector3(0,-(2500f-200f),0), 0f, -1e9f, 60f);
    // 3) high altitude 30 km (low density)
    Run("flight 30km", 30000f, 100f, 3.7f, new Vector3(0,-(2500f-800f),0), 0f, -1e9f, 60f);
  }
}
