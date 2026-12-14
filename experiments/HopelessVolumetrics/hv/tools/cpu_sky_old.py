"""Full-sky render using the SHIPPED shader recipe, vectorised. Iterate here,
not in the game. Every constant below mirrors Clouds_HV.hlsl exactly."""
import sys, numpy as np
from PIL import Image

TEX="/mnt/user-data/uploads/Roaming--SpaceEngineers/HopelessVolumetrics/textures/"
def load(p):
    f=open(p,'rb'); f.read(148)
    return np.frombuffer(f.read(2048*1024*4),dtype='<u2').reshape(1024,2048,2).astype(np.float32)/65535.0
WM=load(TEX+"hv_clouds_cm.dds"); AT=load(TEX+"hv_clouds_alphamask.dds")

N=128.0; TX=16.0; AW=2048.0; AH=1024.0; PI=np.pi
TILE=float(sys.argv[1]) if len(sys.argv)>1 else 7000.0
TOP_LO=float(sys.argv[2]) if len(sys.argv)>2 else 0.55
ERO=float(sys.argv[3]) if len(sys.argv)>3 else 0.35
BIAS=float(sys.argv[4]) if len(sys.argv)>4 else -0.10
DENS=float(sys.argv[5]) if len(sys.argv)>5 else 0.055
rLo,rHi,SEA=60800.0,62600.0,60000.0
CAM=200.0

def sat(x): return np.clip(x,0,1)
def remap(v,lo,hi): return sat((v-lo)/np.maximum(hi-lo,1e-5))

def slice_(fx,fy,sl):
    tx=np.mod(sl,TX); ty=np.floor(sl/TX)
    gx=np.clip(np.mod(fx,1.0),0.5/N,1-0.5/N); gy=np.clip(np.mod(fy,1.0),0.5/N,1-0.5/N)
    xi=np.clip(((tx*N+gx*N)).astype(np.int32),0,int(AW)-1)
    yi=np.clip(((ty*N+gy*N)).astype(np.int32),0,int(AH)-1)
    return AT[yi,xi,0],AT[yi,xi,1]

def vol(q):
    f=np.mod(q,1.0); z=f[...,2]*N; z0=np.floor(z); wz=z-z0
    a0,a1=slice_(f[...,0],f[...,1],np.mod(z0,N)); b0,b1=slice_(f[...,0],f[...,1],np.mod(z0+1,N))
    return a0*(1-wz)+b0*wz, a1*(1-wz)+b1*wz

def weather(n):
    lon=np.arctan2(n[...,2],n[...,0]); lat=np.arcsin(np.clip(n[...,1],-1,1))
    xi=np.clip(((lon*(0.5/PI)+0.5)*AW).astype(np.int32),0,int(AW)-1)
    yi=np.clip(((0.5-lat/PI)*AH).astype(np.int32),0,int(AH)-1)
    return WM[yi,xi,0],WM[yi,xi,1]

def density(rel):
    r=np.linalg.norm(rel,axis=-1); n=rel/np.maximum(r,1e-5)[...,None]
    w0,w1=weather(n); cov=sat(w0+BIAS)
    h=sat((r-rLo)/max(rHi-rLo,1.0))
    top=TOP_LO+(0.95-TOP_LO)*w1
    grad=sat(h/0.10)*remap(top-h,0.0,np.maximum(top*0.35,1e-3))
    q=rel*(1.0/TILE)
    base,_=vol(q)
    _,ero=vol(q*3.0)
    d=remap(base,1.0-cov,1.0)*grad
    d=remap(d,ero*ERO,1.0)
    return np.where((cov>0.001)&(grad>0.0),d,0.0)

W,H=640,360
Rc=SEA+CAM
centre=np.array([0.0,-Rc,0.0],dtype=np.float64)
px=(np.arange(W)+0.5)/W*2-1; py=(np.arange(H)+0.5)/H*2-1
PX,PY=np.meshgrid(px,py)
fov=np.radians(100.0); t=np.tan(fov/2); asp=W/H
# look 35 degrees up
fw=np.array([0,np.sin(np.radians(35)),np.cos(np.radians(35))]); fw/=np.linalg.norm(fw)
rt=np.cross(fw,[0,1,0]); rt/=np.linalg.norm(rt); up=np.cross(rt,fw)
rd=fw+rt*(PX*t*asp)[...,None]+up*(-PY*t)[...,None]
rd/=np.linalg.norm(rd,axis=-1,keepdims=True)
ro=np.zeros(3)

oc=ro-centre; b=np.sum(oc*rd,-1); cc=float(np.dot(oc,oc))
def roots(R):
    d=b*b-(cc-R*R); ok=d>=0; s=np.sqrt(np.maximum(d,0)); return ok,-b-s,-b+s
okH,hiA,hiB=roots(rHi); okL,loA,loB=roots(rLo)
inside = cc < rLo*rLo
t0=np.where(okL&inside,loB,np.maximum(hiA,0)); t1=hiB
valid=okH&(hiB>0)&(t1>t0)
span=np.where(valid,t1-t0,0); steps=np.clip(span/150.0,28,64); seg=span/np.maximum(steps,1)

trans=np.ones((H,W)); nsamp=np.zeros((H,W))
for i in range(64):
    act=valid&(i<steps)&(trans>0.01)
    if not act.any(): continue
    tt=t0+seg*(i+0.5)
    rel=(ro+rd*tt[...,None])-centre
    d=np.where(act,density(rel),0.0)
    nsamp+=(d>0.001)
    a=1-np.exp(-d*seg*DENS)
    trans*=(1-a)
alpha=1-trans
print("TILE=%.0f TOP_LO=%.2f ERO=%.2f BIAS=%+.2f DENS=%.3f"%(TILE,TOP_LO,ERO,BIAS,DENS))
print("   alpha: mean %.3f  frac>0.1 %.3f  frac>0.5 %.3f   mean samples/px %.1f"
      %(alpha.mean(),(alpha>0.1).mean(),(alpha>0.5).mean(),nsamp.mean()))
Image.fromarray((np.clip(alpha,0,1)*255).astype(np.uint8)).resize((760,428)).save('/tmp/hv/cpu_alpha.png')
