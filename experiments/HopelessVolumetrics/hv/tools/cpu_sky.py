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
ERO=float(sys.argv[2]) if len(sys.argv)>2 else 0.35
BIAS=float(sys.argv[3]) if len(sys.argv)>3 else -0.10
CAM=float(sys.argv[4]) if len(sys.argv)>4 else 200.0

# THE PHYSICS IS NOT RETYPED HERE.
#
# These come from the same emitter the plugin uses, which calls the same
# CloudProfile the test suite checks. If this file disagreed with the game,
# every hour spent iterating here would be wasted - which is exactly what
# happened when the shader and this model each carried their own constants.
import subprocess
D={}
for line in subprocess.check_output(
        ["mono","/tmp/hv/tools/emit.exe","60000","22","14","11","0.7","maritime"]
        ).decode().split("\n"):
    if line.startswith("#define "):
        k,v=line[8:].split(" ",1); D[k]=float(v)
SEA=D["HV_SEA_RADIUS"]
BASE=D["HV_CLOUD_BASE"]; TOP=D["HV_CLOUD_TOP"]
SLOPE=D["HV_LWC_SLOPE"]; ENT=D["HV_ENTRAIN"]; ENTS=D["HV_ENTRAIN_SCALE"]
REFF=D["HV_EFF_RADIUS"]; RHOW=1000.0
DN=D["HV_DROPLET_N"]; LWCAP=D["HV_LWC_CAP"]; FRZ=D["HV_FREEZING"]
ICER=D["HV_ICE_RADIUS"]; RRATIO=D["HV_R_EFF_RATIO"]
WSPD=D["HV_WIND_SPEED"]; WDIR=D["HV_WIND_DIR"]
WVEER=D["HV_WIND_VEER"]; EKD=D["HV_EKMAN_DEPTH"]
rLo=SEA+BASE; rHi=SEA+TOP
TIME=float(sys.argv[5]) if len(sys.argv)>5 else 0.0
OUT=sys.argv[6] if len(sys.argv)>6 else '/tmp/hv/cpu_alpha.png' 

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

DETAIL=1.0      # set per march step from the pixel footprint

def density(rel):
    """Returns EXTINCTION PER METRE, the same as the shader. Not a 0..1 dial."""
    r=np.linalg.norm(rel,axis=-1); n=rel/np.maximum(r,1e-5)[...,None]
    w0,w1=weather(n); cov=sat(w0+BIAS)
    alt=r-SEA
    dd=alt-BASE
    inside=(dd>0.0)&(alt<TOP)
    adiabatic=SLOPE*np.maximum(dd,0.0)
    mixed=1.0-ENT*(1.0-np.exp(-np.maximum(dd,0.0)/ENTS))
    lwc=np.minimum(adiabatic*np.maximum(mixed,0.0),LWCAP)
    h=sat(np.maximum(dd,0.0)/max(TOP-BASE,1.0))
    # advection, with the Ekman shear the simulation produces
    east=np.cross(np.array([0.0,1.0,0.0]),n)
    east/=np.maximum(np.linalg.norm(east,axis=-1,keepdims=True),1e-9)
    north=np.cross(n,east)
    ek=np.exp(-np.maximum(alt,0.0)/EKD)
    wdir=WDIR-WVEER*ek; wspd=WSPD*(1.0-(1.0-np.cos(WVEER))*ek)
    wind=(east*np.cos(wdir)[...,None]+north*np.sin(wdir)[...,None])*wspd[...,None]
    q=(rel-wind*TIME)*(1.0/TILE)
    base,_=vol(q)
    shape=remap(base,1.0-cov,1.0)
    _,ero=vol(q*3.0)
    shape=remap(shape,ero*ERO*h*DETAIL,1.0)
    m=cov*0.5                           # measured mean of the shape field
    shape=m+(shape-m)*DETAIL            # converge to it as the footprint grows
    lwcHere=np.maximum(lwc*shape,0.0)
    # droplet radius derived from the water present, ice above the freezing level
    rv=np.cbrt(3.0*np.maximum(lwcHere,1e-12)/(4.0*np.pi*RHOW*DN))
    reff=np.where((FRZ>0.0)&(alt>=FRZ), ICER, rv*RRATIO)
    sigma=np.where(lwcHere>0.0, 3.0*lwcHere/(2.0*RHOW*np.maximum(reff,1e-12)), 0.0)
    return np.where(inside&(cov>0.001),sigma,0.0)

import os
W,H=(int(os.environ.get("HV_W",640)),int(os.environ.get("HV_H",360)))
Rc=SEA+CAM
centre=np.array([0.0,-Rc,0.0],dtype=np.float64)
ro=np.zeros(3)
px=(np.arange(W)+0.5)/W*2-1; py=(np.arange(H)+0.5)/H*2-1
PX,PY=np.meshgrid(px,py)
fov=np.radians(100.0); t=np.tan(fov/2); asp=W/H
# WHERE THE CAMERA LOOKS HAS TO FOLLOW WHERE IT IS.
#
# This was fixed at 35 degrees above the horizon. From orbit that points at
# empty space, the render came back 0.000 everywhere, and it looked exactly
# like the clouds failing to draw. A test that lies in the same shape as the
# bug is worse than no test. Inside the atmosphere, look up; from outside it,
# look at the planet.
if CAM > 20000.0:
    fw = (centre - ro); fw = fw / np.linalg.norm(fw)       # straight at the planet
else:
    fw = np.array([0, np.sin(np.radians(35)), np.cos(np.radians(35))])
    fw /= np.linalg.norm(fw)
ref=[0,0,1] if abs(float(np.dot(fw,[0,1,0])))>0.9 else [0,1,0]
rt=np.cross(fw,ref); rt/=np.linalg.norm(rt); up=np.cross(rt,fw)
rd=fw+rt*(PX*t*asp)[...,None]+up*(-PY*t)[...,None]
rd/=np.linalg.norm(rd,axis=-1,keepdims=True)

oc=ro-centre; b=np.sum(oc*rd,-1); cc=float(np.dot(oc,oc))

# SLAB TRAVERSAL, ported line for line from HvShell in the shader.
#
# This model used to march from entering the outer sphere to LEAVING it on the
# far side - the whole chord, straight through the planet. From orbit that is
# about 123 km, so with 64 steps the stride was 1,920 m and a 700 m deck was
# stepped clean over: the space view came back at 0.056 and looked like the
# clouds failing to draw. The shader was always right; the model I was
# iterating against was not, which is the worse of the two failures.
dHi=b*b-(cc-rHi*rHi); okH=dHi>=0
sHi=np.sqrt(np.maximum(dHi,0)); hiA=-b-sHi; hiB=-b+sHi
dLo=b*b-(cc-rLo*rLo); okL=dLo>=0
sLo=np.sqrt(np.maximum(dLo,0)); loA=-b-sLo; loB=-b+sLo

below = cc < rLo*rLo
within = (cc >= rLo*rLo) & (cc <= rHi*rHi)

t0=np.where(below, loB, np.where(within, 0.0, np.maximum(hiA,0.0)))
# above or within the deck, the segment ends where the ray meets the INNER
# sphere, if it does ahead of us; otherwise where it leaves the outer one.
tEnd=np.where(okL & (loA>t0), loA, hiB)
t1=np.where(below, hiB, tEnd)
valid=okH&(hiB>0)&(t1>t0)
span=np.where(valid,t1-t0,0.0)

# MEAN-FREE-PATH STEPPING.
#
# A fixed stride cannot serve both cases: a ray straight down through the deck
# crosses 700 m, one along it crosses tens of km. Stepping the long one coarsely
# puts an optical depth of 49 in a single sample, which draws the cloud edge as
# a hard step. So the stride follows the medium: long where there is nothing,
# and about half a mean free path where there is cloud.
MAXIT=192
trans=np.ones((H,W)); nsamp=np.zeros((H,W))
tt=t0.copy()
coarse=np.maximum(span/28.0, 1.0)
for i in range(MAXIT):
    act=valid&(tt<t1)&(trans>0.01)
    if not act.any(): break
    rel=(ro+rd*tt[...,None])-centre
    globals()['DETAIL']=np.clip(1.0-(tt*(2.0/W))/(TILE*0.08),0,1)
    d=np.where(act,density(rel),0.0)
    step=np.minimum(coarse, 0.5/np.maximum(d,1e-6))
    step=np.minimum(step, np.maximum(t1-tt,1e-3))
    nsamp+=act&(d>1e-6)
    a=1-np.exp(-d*step)
    trans=np.where(act, trans*(1-a), trans)
    tt=np.where(act, tt+step, tt)
alpha=1-trans

# --- LIGHT. Sun transmittance per sample, three octaves of multiple
# scattering, Henyey-Greenstein phase. Same recipe as the shader so the GIF
# shows what the game will show.
up0=np.array([0.0,1.0,0.0])
sun=up0*np.sin(np.radians(38.0))+np.array([1.0,0.0,0.0])*np.cos(np.radians(38.0))
sun/=np.linalg.norm(sun)
def hg(g,c):
    return (1-g*g)/(4*np.pi*np.power(np.maximum(1+g*g-2*g*c,1e-4),1.5))
cosT=np.sum(rd*sun[None,None,:],axis=-1)
scatter=np.zeros((H,W)); trans2=np.ones((H,W)); tt=t0.copy()
coarse2=np.maximum(span/28.0,1.0)
for i in range(96):
    act=valid&(tt<t1)&(trans2>0.02)
    if not act.any(): break
    p3=(ro+rd*tt[...,None])-centre
    globals()['DETAIL']=np.clip(1.0-(tt*(2.0/W))/(TILE*0.08),0,1)
    d=np.where(act,density(p3),0.0)
    step=np.minimum(coarse2,0.5/np.maximum(d,1e-6))
    step=np.minimum(step,np.maximum(t1-tt,1e-3))
    lit=act&(d>1e-6)
    if lit.any():
        ltau=np.zeros((H,W)); ld=90.0
        for k in range(6):
            lp=p3+sun[None,None,:]*ld
            ltau+=np.where(lit,density(lp),0.0)*ld*0.6
            ld*=1.75
        # three octaves: each is a wider, dimmer, more isotropic bounce
        contrib=np.zeros((H,W))
        for a_,b_,c_ in ((1.0,1.0,1.0),(0.5,0.46,0.5),(0.25,0.2116,0.25)):
            contrib+=a_*np.exp(-ltau*b_)*(0.52+5.2*hg(0.72*c_,cosT))
        a=1-np.exp(-d*step)
        scatter+=np.where(lit,trans2*a*contrib,0.0)
        trans2=np.where(act,trans2*(1-a),trans2)
    else:
        trans2=np.where(act,trans2*(1-(1-np.exp(-d*step))),trans2)
    tt=np.where(act,tt+step,tt)

sky=np.stack([np.full((H,W),0.38),np.full((H,W),0.55),np.full((H,W),0.86)],-1)
if CAM>20000.0: sky[:]=0.02
col=np.clip(scatter,0,6)[...,None]*np.array([1.0,0.98,0.95])
# Shading balance for the PREVIEW only. The shader has its own lighting path
# (HV_AMBIENT, HV_GROUND_BOUNCE, the three scattering octaves); this is a
# cheaper stand-in whose job is to make the structure and the motion legible.
amb=np.array([0.60,0.66,0.76])*0.30     # sky light on the shadowed side
img=sky*trans2[...,None]+(col*0.22+amb[None,None,:]*(1.0-trans2)[...,None])
img=np.clip(img,0,1)**(1/2.2)
Image.fromarray((img*255).astype(np.uint8)).save(OUT)
print("   geometry: valid %.3f of frame, mean span %.0f m, max span %.0f m"
      %(valid.mean(), span[valid].mean() if valid.any() else 0,
        span.max() if valid.any() else 0))
print("TILE=%.0f ERO=%.2f BIAS=%+.2f cam=%.0fm t=%.0fs  deck %.0f..%.0f m"
      %(TILE,ERO,BIAS,CAM,TIME,BASE,TOP))
print("   alpha: mean %.3f  frac>0.1 %.3f  frac>0.5 %.3f   mean samples/px %.1f"
      %(alpha.mean(),(alpha>0.1).mean(),(alpha>0.5).mean(),nsamp.mean()))

