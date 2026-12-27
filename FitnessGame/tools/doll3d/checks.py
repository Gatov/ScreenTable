# Numeric checks for the morphs. Usage: checks.py doll.npz Alice.data.json
import sys,json,numpy as np
z=np.load(sys.argv[1],allow_pickle=False); co=z['co'];T=z['T'];W=z['W'];hair=z['hair'];hand=z['hand'];weld=z['weld'];seam=z['seam']; names=list(z['names'])
G=['breast','waist','abs','hips','thighs','calves']; D={g:z['d_'+g] for g in G}; X,Y,Z=co.T; bad=0
def ok(c,m):
    global bad; bad+=not c; print(('PASS ' if c else 'FAIL ')+m)
def nrm(p): return np.cross(p[T[:,1]]-p[T[:,0]],p[T[:,2]]-p[T[:,0]])
n0=nrm(co); a0=np.linalg.norm(n0,axis=1); good=a0>1e-9
def flips(p): n1=nrm(p); return int((((n0*n1).sum(1)<0)&good).sum())
ok(np.allclose(W.sum(1),1,atol=1e-5) and ((W>0).sum(1)<=4).all(),'weights: sum 1, max 4 bones per vertex')
R={'breast':(.445,.12),'waist':(.31,.12),'abs':(.21,.15),'hips':(.02,.34),'thighs':(-.17,.25),'calves':(-.50,.28)}
torso=~hand&~hair&(W[:,[i for i,k in enumerate(names) if 'Arm' in k or 'Hand' in k]].sum(1)<.3)
print('group     peak mm  outside%  head  feet | width/depth at centre for slider -.10 -.05 0 .05 .10')
for g in G:
    d=np.linalg.norm(D[g],axis=1); c,h=R[g]; out=d[torso&(abs(Z-c)>h)]
    ws=[]
    for s in(-1,-.5,0,.5,1):
        p=co+s*D[g]; m=torso&(abs(Z-c)<.012)&((X>0)|(g not in('calves','thighs')))
        ws.append((np.ptp(p[m,0]),np.ptp(p[m,1])))
    ws=np.array(ws)*1000; r=ws[:,1] if g in('breast','abs') else ws[:,0]
    print(f"{g:8s} {d.max()*1000:7.0f} {100*out.max()/d.max() if len(out) else 0:8.1f} {d[Z>.68].max()*1000:6.2f} {d[Z<-.80].max()*1000:5.2f} | "+' '.join(f'{a:.0f}x{b:.0f}' for a,b in ws))
    df=np.diff(r); mono=(df>0).all()
    ok(mono,f'{g}: size changes monotonically'); ok(d[Z>.68].max()<1e-4 and d[Z<-.80].max()<1e-4,f'{g}: head and feet do not move')
    f=[flips(co+s*D[g]) for s in(-1,1)]; ok(max(f)<=80,f'{g}: flipped triangles {f} of {len(T)} (limit 0.1%)')
    _,cn=np.unique(weld,return_counts=True); sp=np.zeros((weld.max()+1,3)); np.add.at(sp,weld,D[g]); ok(np.abs(sp[weld]/cn[weld][:,None]-D[g]).max()<1e-6,f'{g}: split borders stay closed')
# mirrored nearest-vertex symmetry
rng=np.random.default_rng(0); I=rng.choice(np.where(torso)[0],1500,replace=False); mp=co[I]*[-1,1,1]
nn=np.array([np.argmin(((co[torso]-q)**2).sum(1)) for q in mp]); near=np.linalg.norm(co[torso][nn]-mp,axis=1)<.01
for g in G:
    a=D[g][I][near]*[-1,1,1]; b=D[g][torso][nn][near]; e=np.linalg.norm(a-b,axis=1); ok(np.percentile(e,95)<.12*np.linalg.norm(D[g],axis=1).max(),f'{g}: left/right symmetry, 95th pct error {np.percentile(e,95)*1000:.1f} mm')
# game stats -> sliders, same formulas as WarpedDoll.razor
def stats(fat=24,abs_=25,legs=25,glute=30,chest=25):
    bust=min(100,max(0,12+fat*1.1+(chest-25)*.2))
    return dict(breast=(bust-45)*.001,waist=(fat-24)*.0018-(abs_-25)*.0008,abs=-(abs_-25)*.0008,hips=(fat-24)*.002+(glute-30)*.0014,thighs=(fat-24)*.002+(legs-25)*.0008,calves=(fat-24)*.001+(legs-25)*.0006)
S={'start':stats(),'lean 6% fat':stats(6),'50% fat':stats(50),'athlete':stats(14,95,95,95,90),'worst corner':stats(50,0,100,100,100)}
for k,v in S.items():
    p=co+sum(v[g]/.10*D[g] for g in G); f=flips(p); print(k,{a:round(b,3) for a,b in v.items()}); ok(f<=80,f'stats "{k}": flipped triangles {f}, max |slider| {max(map(abs,v.values())):.3f}')
for s in(-1,1): f=flips(co+s*sum(D.values())); ok(f<=160,f'all sliders {s*.1:+.2f}: flipped triangles {f} (limit 0.2%)')
# raster reference: same sliders through the WarpedDoll warp
M=json.load(open(sys.argv[2])); N=120; u,v=np.meshgrid(np.arange(N+1)/N,np.arange(N+1)/N)
def warp(ex):
    cp=[(c['x'],c['y'],ex.get(g['id'],0),c['base_weight'],c['influence_radius']) for g in M['morph_groups'] for c in g['control_points']]+[(a['x'],a['y'],0,1.5,.18) for a in M['static_anchors']]
    wx=np.zeros_like(u);wy=np.zeros_like(u);ws=np.zeros_like(u)
    for x,y,e,w,r in cp:
        dx,dy=u-x,v-y;d=np.hypot(dx,dy);t=np.clip(d/r,0,1);q=np.where(d<r,w*(1-t*t*(3-2*t)),0);i=np.where(d>1e-6,1/np.maximum(d,1e-6),0);wx+=q*e*dx*i;wy+=q*e*dy*i;ws+=q
    k=ws>1e-6;return u+np.where(k,wx/np.where(k,ws,1),0),v+np.where(k,wy/np.where(k,ws,1),0)
print('raster warp, folded grid quads (of',N*N,') at slider -.10/+.10:')
for g in G:
    o=[]
    for s in(-.1,.1):
        x,y=warp({g:s}); j=(x[:-1,1:]-x[:-1,:-1])*(y[1:,:-1]-y[:-1,:-1])-(x[1:,:-1]-x[:-1,:-1])*(y[:-1,1:]-y[:-1,:-1]); o.append(int((j<0).sum()))
    print('  ',g,o)
print('FAILED',bad)
