# Numeric checks for the morphs. Usage: checks.py doll.npz
import sys,numpy as np
z=np.load(sys.argv[1],allow_pickle=False); co=z['co'];T=z['T'];W=z['W'];hair=z['hair'];hand=z['hand'];weld=z['weld'];seam=z['seam']; names=list(z['names'])
G=['breast','waist','abs','hips','butt','thighs','calves','breastSag','buttSag']; D={g:z['d_'+g] for g in G}; X,Y,Z=co.T; bad=0
HT=z['heights']; at=lambda c:float(np.interp(c,HT[1],HT[0])); C_=np.interp(Z,*HT)   # heights below are the reference body's; at() gives this model's
def ok(c,m):
    global bad; bad+=not c; print(('PASS ' if c else 'FAIL ')+m)
def nrm(p): return np.cross(p[T[:,1]]-p[T[:,0]],p[T[:,2]]-p[T[:,0]])
n0=nrm(co); a0=np.linalg.norm(n0,axis=1); good=a0>1e-9
def flips(p): n1=nrm(p); return int((((n0*n1).sum(1)<0)&good).sum())
ok(np.allclose(W.sum(1),1,atol=1e-5) and ((W>0).sum(1)<=4).all(),'weights: sum 1, max 4 bones per vertex')
R={'breast':(.445,.12),'waist':(.31,.12),'abs':(.21,.15),'hips':(.02,.34),'butt':(.02,.30),'thighs':(-.17,.25),'calves':(-.50,.28),'breastSag':(.43,.17),'buttSag':(.0,.26)}
LO={'breastSag':-.5,'buttSag':-.5}                         # lifted is half as far as hanging
torso=~hand&~hair&(W[:,[i for i,k in enumerate(names) if 'Arm' in k or 'Hand' in k]].sum(1)<.3)
print('group     peak mm  outside%  head  feet | width/depth at centre for slider -.10 -.05 0 .05 .10')
for g in G:
    d=np.linalg.norm(D[g],axis=1); c,h=R[g]; out=d[torso&(abs(C_-c)>h)]
    ws=[]
    for s in(-1,-.5,0,.5,1):
        p=co+s*D[g]; m=torso&(abs(Z-at(c))<.012)&((X>0)|(g not in('calves','thighs')))
        ws.append((np.ptp(p[m,0]),np.ptp(p[m,1])))
    ws=np.array(ws)*1000; r=ws[:,1] if g in('breast','abs','butt') else ws[:,0]
    print(f"{g:8s} {d.max()*1000:7.0f} {100*out.max()/d.max() if len(out) else 0:8.1f} {d[C_>.68].max()*1000:6.2f} {d[C_<-.80].max()*1000:5.2f} | "+' '.join(f'{a:.0f}x{b:.0f}' for a,b in ws))
    if g in LO:                                        # height of the fullest point, front or back
        side=1 if g=='buttSag' else -1; m=np.where(torso&(abs(C_-c)<(.16 if side>0 else .09))&(Y*side>0))[0]; hs=[]
        for s in(-.5,0,.5,1): p=(co+s*D[g])[m]; hs.append(p[np.argsort(p[:,1]*side)[-25:],2].mean()*1000)
        print('         fullest point at -.5 0 .5 1:',np.round(hs,1),'mm'); mono=(np.diff(hs)<0).all()
    else: df=np.diff(r); mono=(df>0).all()
    ok(mono,f'{g}: '+('the fullest point sinks' if g in LO else 'size changes monotonically')); ok(d[C_>.68].max()<1e-4 and d[C_<-.80].max()<1e-4,f'{g}: head and feet do not move')
    f=[flips(co+s*D[g]) for s in(LO.get(g,-1),1)]; ok(max(f)<=len(T)//1000,f'{g}: flipped triangles {f} of {len(T)} (limit 0.1%)')
    _,cn=np.unique(weld,return_counts=True); sp=np.zeros((weld.max()+1,3)); np.add.at(sp,weld,D[g]); ok(np.abs(sp[weld]/cn[weld][:,None]-D[g]).max()<1e-6,f'{g}: split borders stay closed')
# mirrored nearest-vertex symmetry
rng=np.random.default_rng(0); I=rng.choice(np.where(torso&(C_>-.30))[0] if z['stride'] else np.where(torso)[0],1500,replace=False); mp=co[I]*[-1,1,1]
nn=np.array([np.argmin(((co[torso]-q)**2).sum(1)) for q in mp]); near=np.linalg.norm(co[torso][nn]-mp,axis=1)<.01
for g in G:
    a=D[g][I][near]*[-1,1,1]; b=D[g][torso][nn][near]; e=np.linalg.norm(a-b,axis=1); ok(np.percentile(e,95)<.12*np.linalg.norm(D[g],axis=1).max(),f'{g}: left/right symmetry, 95th pct error {np.percentile(e,95)*1000:.1f} mm')
# ---- whole-body composition shapes
B=['heavy1','heavy','lean','muscle','arms']; C={g:z['d_'+g] for g in B}; vr=z['vr']; LIM=len(T)//1000
armw=W[:,[i for i,k in enumerate(names) if 'Arm' in k or 'Hand' in k]].sum(1)
def width(p,c,leg=False):                              # x and y extent of the slice whose vertices started at height c
    m=torso&(abs(Z-at(c))<.012); m&=(vr==3) if leg and (m&(vr==3)).sum()>20 else True   # under a long dress: both legs together
    return np.array([np.ptp(p[m,0]),np.ptp(p[m,1])])
for g in B:
    f=flips(co+C[g]); ok(f<=LIM,f'{g}: flipped triangles {f} of {len(T)} (limit 0.1%)')
    _,cn=np.unique(weld,return_counts=True); sp=np.zeros((weld.max()+1,3)); np.add.at(sp,weld,C[g]); ok(np.abs(sp[weld]/cn[weld][:,None]-C[g]).max()<1e-6,f'{g}: split borders stay closed')
    ok(np.abs(C[g][Z>.80]).max()<1e-5 and np.abs(C[g][C_<-.90][:,1:]).max()<1e-5,f'{g}: skull still, shoes stay on the floor')
H=co+C['heavy']; L=co+C['lean']; M=co+C['muscle']
grow=lambda p,c,leg=False:(width(p,c,leg)-width(co,c,leg))*1000
print('growth mm (width, depth)   heavy        lean        muscle')
for n_,c,l in(('waist',.31,0),('belly',.20,0),('hips',.06,0),('thigh',-.26,1),('knee',-.34,1),('calf',-.48,1),('ankle',-.74,1)): print(f'  {n_:6s}',*(np.round(grow(p,c,l)).astype(int) for p in(H,L,M)))
t,k,q=(grow(H,c,True).mean() for c in(-.26,-.34,-.48)); ok(k>.5*(t+q)/2,f'heavy: knee grows {k:.0f} mm, thigh {t:.0f}, calf {q:.0f} (at least half their mean)')
t,k,q=(-grow(L,c,True).mean() for c in(-.26,-.34,-.48)); ok(k<.35*t,f'lean: knee shrinks {k:.1f} mm, thigh {t:.1f} (bone does not shrink)')
def girth(p,u):                                        # mean distance from the left arm's bone line at u (0 shoulder, 1 elbow, 2 wrist)
    a,b=(z['arm'][0],z['arm'][1]) if u<=1 else (z['arm'][1],z['arm'][2]); v=u if u<=1 else u-1; ab=b-a; t=(co-a)@ab/(ab@ab)
    m=(armw>.9)&(X>0)&(abs(t-v)<.08); q=p[m]; q=q-q.mean(0); return np.linalg.norm(q-np.outer(q@ab/(ab@ab),ab),axis=1).mean()*1000
gu,ge,gf=(girth(H,u)-girth(co,u) for u in(.55,.97,1.35)); ok(ge>.35*(gu+gf)/2,f'heavy: elbow radius grows {ge:.1f} mm, upper arm {gu:.1f}, forearm {gf:.1f} (no pinch)')
bw=torso&(abs(Z-at(.06))<.04); back=C['heavy'][bw&(Y>.7*Y[bw].max()),1].mean()*1000; out=(np.abs(C['heavy'][bw&(np.abs(X)>.85*X[bw].max()),0]).mean())*1000; ok(back>1.15*out,f'heavy: butt grows back {back:.0f} mm, hips out {out:.0f} mm per side')
ok(np.abs(grow(M,.31)).max()<3,'muscle: waist unchanged')
def leggap(p):                                         # by height, along the line from the right leg's centre to the left's
    o=[]
    for h in np.arange(-.90,z['bare']+.005,.02):       # only where the legs show; higher up they may be one surface
        l,r=((vr==q)&(abs(Z-h)<.012) for q in(3,4))
        if min(l.sum(),r.sum())<8: continue
        u=(co[l].mean(0)-co[r].mean(0))*[1,z['stride'],0]; u/=np.linalg.norm(u); o.append((p[l]@u).min()-(p[r]@u).max())
    return np.array(o)
gap0=leggap(co)
for g,p in(('heavy1',co+C['heavy1']),('heavy',H),('lean',L),('muscle',M)):
    gap=leggap(p); loss=(np.minimum(gap0,0)-gap).max(); ok(loss<.0005,f'{g}: legs do not intersect, narrowest gap {gap.min()*1000:.1f} mm (at rest {gap0.min()*1000:.1f}), worst overlap added {max(loss,0)*1000:.1f} mm')
ok(np.linalg.norm(C['arms'][torso&(C_<.40)],axis=1).max()<1e-4,'arms: the body below the armpits does not move'); f=flips(co-.5*C['arms']); ok(f<=LIM,f'arms: flipped triangles at -0.5: {f}')
# ---- game stats -> influences, same formulas as MorphDrive.cs. The last seven arguments are the local fat stores (Stats.Store), -0.7..1
def stats(fat=24,mass=22,chest=25,back=25,arms=25,abs_=25,legs=25,glute=30,Bust=0,Belly=0,Hips=0,Butt=0,Thighs=0,Calves=0,Arms=0):
    cl=lambda v:min(1,max(0,v)); tone=(chest+back+arms+abs_+legs+glute)/6
    h=cl((fat-24)/11) if fat<=35 else cl((50-fat)/15)
    part=lambda f,store,tone:(min(1.5,max(0,(f-4)/46+.5*store)),tone/100)
    def sag(store,tone,tone0):
        (f,m),(f0,m0)=part(fat,store,tone),part(24,0,tone0); s=f/(f+m) if f+m else 0; s0=f0/(f0+m0); return min(1,max(-.5,(s-s0)/(1-s0 if s>s0 else s0)*min(1,f+.3*m)))
    return dict(breastSag=sag(Bust,chest,25),buttSag=sag(Butt,glute,30),heavy1=h,heavy=cl((fat-35)/15),lean=cl((24-fat)/18)**.8,muscle=min(1.2,max(0,(mass-22)/14*.6+(tone-26)/74*.6)),
        **{k:min(1,max(-1,v)) for k,v in dict(breast=(chest-25)*.004+Bust,waist=-(abs_-25)*.004+.7*Belly,abs=-(abs_-25)*.006+Belly,hips=(glute-30)*.002+.9*Hips,
            butt=(glute-30)*.006+Butt,thighs=(legs-25)*.003+Thighs,calves=(legs-25)*.003+Calves,arms=(arms-25)*.004+Arms).items()})
A_={**D,**C}; pose=lambda v:co+sum(v[g]*A_[g] for g in v)
S={'start':stats(),'lean 6% fat':stats(6),'35% fat':stats(35),'50% fat':stats(50),'athlete':stats(14,36,95,95,95,95,95,95),'strong and heavy':stats(45,45,100,100,100,100,100,100),'untrained heavy':stats(50,10,0,0,0,0,0,0),'untrained lean':stats(6,10,0,0,0,0,0,0)}
LOC=['Bust','Belly','Hips','Butt','Thighs','Calves','Arms']
for q in LOC: S['all to '+q]=stats(30,**{q:1}); S['heavy, all to '+q]=stats(50,**{q:1})
S.update({'everything stored':stats(35,**{q:.9 for q in LOC}),'heavy, everything stored':stats(50,**{q:.9 for q in LOC}),'lean, nothing stored':stats(8,**{q:-.7 for q in LOC}),'heavy, all slimmed':stats(50,**{q:-.7 for q in LOC})})
for k_,v in S.items(): f=flips(pose(v)); ok(f<=LIM,f'stats "{k_}": flipped triangles {f}')
fs=np.arange(6,51,2); w=np.array([np.r_[width(pose(stats(f)),.31)[0],width(pose(stats(f)),.06)] for f in fs]); ok((np.diff(w,axis=0)>0).all(),'waist, hips and butt grow at every step from 6% to 50% fat')
b0=width(pose(stats()),.31)[0]; h0=width(pose(stats()),.06); e_=width(pose(stats(50)),.06); print(f'50% fat vs start: waist {100*(width(pose(stats(50)),.31)[0]/b0-1):+.0f}%, hips {100*(e_[0]/h0[0]-1):+.0f}%, butt depth {100*(e_[1]/h0[1]-1):+.0f}%; 28% fat: waist {100*(width(pose(stats(28)),.31)[0]/b0-1):+.1f}%')
print('FAILED',bad)
