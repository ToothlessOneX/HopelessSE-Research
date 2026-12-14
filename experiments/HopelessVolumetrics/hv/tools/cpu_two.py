"""Ground-looking-up and space-looking-down, with the shipped parameters."""
import numpy as np, sys
from PIL import Image
sys.path.insert(0,'/tmp/hv/tools')
TEX="/mnt/user-data/uploads/Roaming--SpaceEngineers/HopelessVolumetrics/textures/"
def load(p):
    f=open(p,'rb'); f.read(148)
    return np.frombuffer(f.read(2048*1024*4),dtype='<u2').reshape(1024,2048,2).astype(np.float32)/65535.0
WM=load(TEX+"hv_clouds_cm.dds"); AT=load(TEX+"hv_clouds_alphamask.dds")
N=128.0;TX=16.0;AW=2048.0;AH=1024.0;PI=np.pi
TILE=7000.0; TOPLO=0.55; ERO=0.35; BIAS=-0.28; DENS=0.006
SEA=60000.0; MAXH=67200.0
SHELL=(SEA+0.45*(MAXH-SEA))/0.93
rLo=SHELL*0.93; rHi=SHELL*0.97
print("shell %.0f  deck %.0f..%.0f  (%.0f..%.0f m asl)  thickness %.0f"
      %(SHELL,rLo,rHi,rLo-SEA,rHi-SEA,rHi-rLo))
def sat(x): return np.clip(x,0,1)
def remap(v,lo,hi): return sat((v-lo)/np.maximum(hi-lo,1e-5))
def slice_(fx,fy,sl):
    tx=np.mod(sl,TX); ty=np.floor(sl/TX)
    gx=np.clip(np.mod(fx,1.),.5/N,1-.5/N); gy=np.clip(np.mod(fy,1.),.5/N,1-.5/N)
    xi=np.clip(((tx*N+gx*N)).astype(np.int32),0,int(AW)-1)
    yi=np.clip(((ty*N+gy*N)).astype(np.int32),0,int(AH)-1)
    return AT[yi,xi,0],AT[yi,xi,1]
def vol(q):
    f=np.mod(q,1.); z=f[...,2]*N; z0=np.floor(z); wz=z-z0
    a0,a1=slice_(f[...,0],f[...,1],np.mod(z0,N)); b0,b1=slice_(f[...,0],f[...,1],np.mod(z0+1,N))
    return a0*(1-wz)+b0*wz, a1*(1-wz)+b1*wz
def weather(n, mip=0.0):
    lon=np.arctan2(n[...,2],n[...,0]); lat=np.arcsin(np.clip(n[...,1],-1,1))
    k=int(max(0,round(float(np.mean(mip)))))
    sx=max(1,2**k)
    w2=int(AW)//sx; h2=int(AH)//sx
    xi=np.clip(((lon*(.5/PI)+.5)*w2).astype(np.int32),0,w2-1)
    yi=np.clip(((.5-lat/PI)*h2).astype(np.int32),0,h2-1)
    # box-filter stand-in for the real mip chain
    W2=WM[:h2*sx,:w2*sx].reshape(h2,sx,w2,sx,2).mean(axis=(1,3))
    return W2[yi,xi,0],W2[yi,xi,1]
def density(rel, detail=1.0, wmip=0.0):
    r=np.linalg.norm(rel,axis=-1); n=rel/np.maximum(r,1e-5)[...,None]
    w0,w1=weather(n,wmip); cov=sat(w0+BIAS)
    h=sat((r-rLo)/max(rHi-rLo,1.0)); top=TOPLO+(0.95-TOPLO)*w1
    grad=sat(h/0.10)*remap(top-h,0.,np.maximum(top*0.35,1e-3))
    q=rel*(1.0/TILE); base,_=vol(q)
    base=0.5+(base-0.5)*detail
    shape=remap(base,1.0-cov,1.0); _,ero=vol(q*3.0)
    shape=remap(shape,ero*ERO*sat(h/np.maximum(top,1e-3))*detail,1.0)
    return np.where((cov>0.001)&(grad>0.),shape*grad,0.)
def render(camR, pitch_deg, fov_deg, name, look_at_planet=False):
    W,H=560,320
    centre=np.array([0.,-camR,0.])
    px=(np.arange(W)+.5)/W*2-1; py=(np.arange(H)+.5)/H*2-1
    PX,PY=np.meshgrid(px,py); t=np.tan(np.radians(fov_deg)/2); asp=W/H
    if look_at_planet:
        # the planet is at `centre` relative to the camera; look straight at it
        fw=centre/np.linalg.norm(centre)
        rt=np.cross(fw,[0,0,1]); rt/=np.linalg.norm(rt); up=np.cross(rt,fw)
    else:
        fw=np.array([0,np.sin(np.radians(pitch_deg)),np.cos(np.radians(pitch_deg))]); fw/=np.linalg.norm(fw)
        rt=np.cross(fw,[0,1,0]); rt/=np.linalg.norm(rt); up=np.cross(rt,fw)
    rd=fw+rt*(PX*t*asp)[...,None]+up*(-PY*t)[...,None]; rd/=np.linalg.norm(rd,axis=-1,keepdims=True)
    ro=np.zeros(3); oc=ro-centre; b=np.sum(oc*rd,-1); cc=float(np.dot(oc,oc))
    def rt_(R):
        d=b*b-(cc-R*R); return d>=0, -b-np.sqrt(np.maximum(d,0)), -b+np.sqrt(np.maximum(d,0))
    okH,hiA,hiB=rt_(rHi); okL,loA,loB=rt_(rLo)
    below=cc<rLo*rLo; inside=(not below) and (cc<=rHi*rHi)
    t0=np.where(below,loB,np.where(inside,0.0,np.maximum(hiA,0)))
    t1=np.where(below,hiB,np.where(inside,np.where(loA>0,loA,hiB),np.where(loA>np.maximum(hiA,0),loA,hiB)))
    valid=okH&(hiB>0)&(t1>t0)
    span=np.where(valid,t1-t0,0); steps=np.clip(span/150.,28,64); seg=span/np.maximum(steps,1)
    pixAng=2.0*t/H
    foot=np.maximum(0.5*(t0+t1)*pixAng,0.01)
    wTexel=(2*PI*rHi)/AW
    wmip=np.maximum(0.0,np.log2(np.maximum(foot/wTexel,1.0)))
    detail=sat(1.0-foot/(TILE*0.08))
    print("     foot %.0f m/px  wmip %.2f  detail %.2f"%(np.median(foot[valid]) if valid.any() else 0,
          np.median(wmip[valid]) if valid.any() else 0, np.median(detail[valid]) if valid.any() else 0))
    trans=np.ones((H,W))
    for i in range(64):
        act=valid&(i<steps)&(trans>0.01)
        if not act.any(): continue
        rel=(ro+rd*(t0+seg*(i+0.5))[...,None])-centre
        d=np.where(act,density(rel,detail,wmip),0.)
        trans*=(1-(1-np.exp(-d*seg*DENS)))
    a=1-trans
    print("  %-22s alpha mean %.3f  frac>0.1 %.3f  rays hitting deck %.3f  median span %.0f m"
          %(name,a.mean(),(a>0.1).mean(),valid.mean(),np.median(span[valid]) if valid.any() else 0))
    Image.fromarray((np.clip(a,0,1)*255).astype(np.uint8)).save('/tmp/hv/%s.png'%name)
render(SEA+200, 40, 100, "ground_up")
render(SEA+200000, 0, 34, "space_down", look_at_planet=True)
render(SEA+4500, -20, 90, "inside_deck")
