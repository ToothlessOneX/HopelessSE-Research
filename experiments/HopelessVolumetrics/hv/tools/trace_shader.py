"""Faithful CPU transcription of the SHIPPED HvDensity/HvShell, run against the
real textures and the real Color the plugin logged. Not the earlier preview -
that one worked, so it is useless as a reference. This is the shader as written."""
import struct, sys
import numpy as np

TEX="/mnt/user-data/uploads/Roaming--SpaceEngineers/HopelessVolumetrics/textures/"
def load(p):
    f=open(p,'rb'); f.read(148)
    d=f.read(2048*1024*4)
    return np.frombuffer(d,dtype='<u2').reshape(1024,2048,2).astype(np.float32)/65535.0
WM=load(TEX+"hv_clouds_cm.dds")
AT=load(TEX+"hv_clouds_alphamask.dds")

HV_N=128.0; HV_TILES_X=16.0; HV_ATLAS_W=2048.0; HV_ATLAS_H=1024.0
HV_TILE_METRES=7000.0; HV_EROSION_FREQ=3.0; HV_EROSION_AMT=0.35
PI=3.14159265358979

def sat(x): return np.clip(x,0.0,1.0)
def HvRemap(v,lo,hi): return sat((v-lo)/max(hi-lo,1e-5))

def HvSlice(fx,fy,sl):
    tx=sl%HV_TILES_X; ty=np.floor(sl/HV_TILES_X)
    gx=np.clip(fx%1.0,0.5/HV_N,1.0-0.5/HV_N); gy=np.clip(fy%1.0,0.5/HV_N,1.0-0.5/HV_N)
    u=(tx*HV_N+gx*HV_N)/HV_ATLAS_W; v=(ty*HV_N+gy*HV_N)/HV_ATLAS_H
    xi=int(np.clip(u*HV_ATLAS_W,0,HV_ATLAS_W-1)); yi=int(np.clip(v*HV_ATLAS_H,0,HV_ATLAS_H-1))
    return AT[yi,xi,0],AT[yi,xi,1]

def HvVolume(q):
    f=np.mod(q,1.0)
    z=f[2]*HV_N; z0=np.floor(z); wz=z-z0
    a=HvSlice(f[0],f[1],z0%HV_N); b=HvSlice(f[0],f[1],(z0+1)%HV_N)
    return (a[0]*(1-wz)+b[0]*wz, a[1]*(1-wz)+b[1]*wz)

def HvWeather(n):
    lon=np.arctan2(n[2],n[0]); lat=np.arcsin(np.clip(n[1],-1,1))
    u=lon*(0.5/PI)+0.5; v=0.5-lat*(1.0/PI)
    xi=int(np.clip(u*2048,0,2047)); yi=int(np.clip(v*1024,0,1023))
    return WM[yi,xi,0],WM[yi,xi,1]

def HvDensity(rel,rLo,rHi,coverBias,verbose=False):
    r=np.linalg.norm(rel); n=rel/max(r,1e-5)
    w=HvWeather(n); cov=sat(w[0]+coverBias)
    if verbose: print("    r=%.1f cov=%.4f (map %.4f)"%(r,cov,w[0]), end="")
    if cov<=0.001:
        if verbose: print("  -> 0  [cov]")
        return 0.0
    h=sat((r-rLo)/max(rHi-rLo,1.0))
    top=0.55+(0.95-0.55)*w[1]
    grad=sat(h/0.10)*HvRemap(top-h,0.0,max(top*0.35,1e-3))
    if verbose: print(" h=%.4f top=%.3f grad=%.4f"%(h,top,grad), end="")
    if grad<=0.0:
        if verbose: print("  -> 0  [grad]")
        return 0.0
    q=rel*(1.0/HV_TILE_METRES)
    base=HvVolume(q)[0]
    shape=HvRemap(base,1.0-cov,1.0)
    if verbose: print(" base=%.4f shape=%.4f"%(base,shape), end="")
    if shape<=0.0:
        if verbose: print("  -> 0  [base]")
        return 0.0
    ero=HvVolume(q*HV_EROSION_FREQ)[1]
    eroAmt=HV_EROSION_AMT*sat(h/max(top,1e-3))
    shape=HvRemap(shape,ero*eroAmt,1.0)
    d=shape*grad
    if verbose: print(" ero=%.3f -> dens=%.4f"%(ero,d))
    return d

def HvShell(ro,rd,c,rLo,rHi):
    oc=ro-c; b=float(np.dot(oc,rd)); cc=float(np.dot(oc,oc))
    dHi=b*b-(cc-rHi*rHi)
    if dHi<0: return None
    sHi=np.sqrt(dHi); hiA=-b-sHi; hiB=-b+sHi
    if hiB<=0: return None
    dLo=b*b-(cc-rLo*rLo)
    if dLo<0: return (max(hiA,0.0),hiB)
    sLo=np.sqrt(dLo); loA=-b-sLo; loB=-b+sLo
    if cc<rLo*rLo: return (loB,hiB)
    if cc<=rHi*rHi:  return (0.0, loA if loA>0 else hiB)
    t0=max(hiA,0.0); return (t0, loA if loA>t0 else hiB)

# ---- the real case: logged Color, camera close to the ground ----
rLo,rHi,coverBias = 60800.0, 62600.0, -0.10
SEA=60000.0
for camAlt in (200.0, 1000.0):
    Rc=SEA+camAlt
    centre=np.array([0.0,-Rc,0.0])          # planet centre, camera-relative
    ro=np.zeros(3)
    print("\n=== camera %.0f m above sea level (R=%.0f) ==="%(camAlt,Rc))
    for name,rd in (("straight up",np.array([0.0,1.0,0.0])),
                    ("30 deg up",np.array([np.cos(np.radians(30)),np.sin(np.radians(30)),0.0]))):
        seg=HvShell(ro,rd,centre,rLo,rHi)
        if seg is None: print("  %-12s shell MISS"%name); continue
        t0,t1=seg; span=t1-t0
        steps=float(np.clip(span/150.0,28,64)); dt=span/steps
        print("  %-12s t0=%.0f t1=%.0f span=%.0f steps=%d"%(name,t0,t1,span,int(steps)))
        tot=0.0; nz=0
        for i in range(int(steps)):
            t=t0+dt*(i+0.5)
            rel=ro+rd*t-centre
            d=HvDensity(rel,rLo,rHi,coverBias, verbose=(i<4))
            tot+=d
            if d>0.001: nz+=1
        print("     -> %d/%d samples with density, total %.3f"%(nz,int(steps),tot))
