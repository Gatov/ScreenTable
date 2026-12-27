# rigged.blend -> colour-based weight cleanup, the game's six morph groups, GLB export, npz for the checks
import bpy, sys, numpy as np
BLEND, OUT = sys.argv[1:3]
bpy.ops.wm.open_mainfile(filepath=BLEND)
arm=bpy.data.objects['Skeleton']; body=bpy.data.objects['Body']; me=body.data; n=len(me.vertices)
def classify():
    global n,co,X,Y,Z,hair,hand,green
    n=len(me.vertices)
    co=np.empty(n*3); me.vertices.foreach_get('co',co); co=co.reshape(-1,3); X,Y,Z=co.T
    # ---- mean texture colour per vertex
    nl=len(me.loops); lv=np.empty(nl,int); me.loops.foreach_get('vertex_index',lv)
    uv=np.empty(nl*2); me.uv_layers[0].data.foreach_get('uv',uv); uv=uv.reshape(-1,2)
    img=[i for i in bpy.data.images if i.size[0]>100][0]; w,h=img.size
    px=np.empty(w*h*4,np.float32); img.pixels.foreach_get(px); px=px.reshape(h,w,4)[:,:,:3]
    c=px[np.clip((uv[:,1]*h).astype(int),0,h-1),np.clip((uv[:,0]*w).astype(int),0,w-1)]
    col=np.zeros((n,3)); cnt=np.zeros(n); np.add.at(col,lv,c); np.add.at(cnt,lv,1); col/=cnt[:,None]
    R,G,B=col.T; mx=col.max(1); mn=col.min(1); sat=(mx-mn)/np.maximum(mx,1e-6)
    green=(G>R*1.15); brown=(R>G*1.2)&(mx<.75)&(sat>.3)
    hair=(Z>.45)&brown|(Z>.66)
    hand=(~green)&(Z>.17)&(Z<.345)&(np.abs(X)>.05)&(R>G*1.03)&(mx>.6)&(sat>.08)
    print('CLASSES hair',hair.sum(),'hand/forearm',hand.sum(),'green',green.sum())
    # fill specks: majority vote over neighbours
    e=np.empty(len(me.edges)*2,int); me.edges.foreach_get('vertices',e); e=e.reshape(-1,2)
    for _ in range(4):
        for m in (hair,hand):
            k=np.zeros(n); q=np.zeros(n); np.add.at(k,e.ravel(),1); np.add.at(q,e[:,0],m[e[:,1]]); np.add.at(q,e[:,1],m[e[:,0]]); r=q/np.maximum(k,1)
            m[r>.6]=True; m[r<.3]=False
# ---- decimation leaves 6 cm triangles on flat cloth, which crease once it has to curve: split long edges
import bmesh
bm=bmesh.new(); bm.from_mesh(me); t0=len(bm.faces)
for _ in range(4):
    long=[e for e in bm.edges if e.calc_length()>.020 and e.verts[0].co.z<.66]
    if not long: break
    bmesh.ops.subdivide_edges(bm,edges=long,cuts=1); bmesh.ops.triangulate(bm,faces=[f for f in bm.faces if len(f.verts)>3])
print('REFINE triangles',t0,'->',len(bm.faces)); bm.to_mesh(me); bm.free(); me.update()
classify()
# ---- split the fused shell where different parts meet (hair/clothes, hand/skirt, left/right leg)
def region(): return np.where(hair,1,np.where(hand,2,np.where((Z<-.23)&(X>0),3,np.where(Z<-.23,4,0))))
r=region(); bm=bmesh.new(); bm.from_mesh(me); bm.faces.ensure_lookup_table(); fl=bm.faces.layers.int.new('reg')
for f in bm.faces: q=[r[v.index] for v in f.verts]; f[fl]=int(max(q,key=q.count))
own=lambda e:{f[fl] for f in e.link_faces}
cut=[e for e in bm.edges if len(own(e))>1 and not own(e)<={0,3} and not own(e)<={0,4}]
before=len(bm.verts); bmesh.ops.split_edges(bm,edges=cut); print('SPLIT edges',len(cut),'verts added',len(bm.verts)-before)
bm.verts.index_update(); vr=np.array([max((f[fl] for f in v.link_faces),default=0) for v in bm.verts]); bm.to_mesh(me); bm.free(); me.validate(); me.update()
bpy.context.view_layer.objects.active=body
if me.has_custom_normals: bpy.ops.mesh.customdata_custom_splitnormals_clear()
me.shade_smooth()
classify(); hair=vr==1; hand=vr==2
_,weld=np.unique(np.c_[np.round(co,6),vr==4],axis=0,return_inverse=True); weld=weld.ravel()   # feet touch but must be able to part
def same(d):   # coincident copies move together, so splits never open under a morph
    s=np.zeros((weld.max()+1,)+d.shape[1:]); np.add.at(s,weld,d); return (s/np.bincount(weld)[:,None])[weld]
# ---- weights
names=[g.name for g in body.vertex_groups]; ix={k:i for i,k in enumerate(names)}
W=np.zeros((n,len(names)))
for v in me.vertices:
    for g in v.groups: W[v.index,g.group]=g.weight
armb=[i for i,k in enumerate(names) if any(s in k for s in('UpperArm','LowerArm','Hand'))]
fore=[i for i,k in enumerate(names) if 'LowerArm' in k or 'Hand' in k]
other=[i for i in range(len(names)) if i not in fore]
legs=[i for i,k in enumerate(names) if 'Leg' in k or 'Foot' in k or 'Toes' in k]
print('ARM WEIGHT ON SKIRT before',(W[green&(Z>-.3)][:,armb].sum(1)>.05).sum())
sk=green&(Z>-.3)
W[np.ix_(sk,armb)]=0
W[np.ix_(hand,other)]=0
lower=((Z<.30)|((Z<.40)&(np.abs(X)<.157)))&~hand; W[np.ix_(lower,armb)]=0
W[hair]=0; W[hair,ix['Head']]=1
W[(Z>.2)[:,None]&np.isin(np.arange(len(names)),legs)[None]]=0
for r_,c_ in((3,'Right'),(4,'Left')): W[np.ix_(vr==r_,[i for i in legs if names[i].startswith(c_)])]=0
# whoever lost everything: nearest eligible bone
bones={b.name:(np.array(b.head_local),np.array(b.tail_local)) for b in arm.data.bones}
def segd(p,k):
    a,b=bones[k]; ab=b-a; t=np.clip((p-a)@ab/(ab@ab),0,1); return np.linalg.norm(p-(a+t[:,None]*ab),axis=1)
lost=W.sum(1)<1e-4
for i in np.where(lost)[0]:
    cand=[names[j] for j in fore if (names[j][0]=='L')==(X[i]>0)] if hand[i] else (['LeftUpperLeg','LeftLowerLeg','LeftFoot','LeftToes'] if vr[i]==3 else ['RightUpperLeg','RightLowerLeg','RightFoot','RightToes'] if vr[i]==4 else ['Hips','Spine','Chest'])
    W[i,ix[min(cand,key=lambda k:segd(co[i:i+1],k)[0])]]=1
print('REASSIGNED',lost.sum())
# light smoothing inside each region only, so the hand/skirt seam and hairline stay crisp
e=np.empty(len(me.edges)*2,int); me.edges.foreach_get('vertices',e); e=e.reshape(-1,2)
reg=np.where(hair,1,np.where(hand,2,0)); es=e[reg[e[:,0]]==reg[e[:,1]]]
for _ in range(3):
    s=np.zeros_like(W); k=np.zeros(n)
    np.add.at(s,es[:,0],W[es[:,1]]); np.add.at(s,es[:,1],W[es[:,0]]); np.add.at(k,es[:,0],1); np.add.at(k,es[:,1],1)
    m=k>0; W[m]=.5*W[m]+.5*s[m]/k[m,None]
o=np.argsort(-W,1); W[np.arange(n)[:,None],o[:,4:]]=0; W/=W.sum(1,keepdims=True)
for g in body.vertex_groups: g.remove(range(n))
for i,j in zip(*np.nonzero(W>1e-4)): body.vertex_groups[int(j)].add([int(i)],float(W[i,j]),'REPLACE')

# ---- morph fields. Debug slider range: expand -0.10..0.10 == influence -1..1.
ss=lambda t:(lambda t:t*t*(3-2*t))(np.clip(t,0,1))
def band(z,lo,mid,hi): return np.where(z<mid,ss((z-lo)/(mid-lo)),ss((hi-z)/(hi-mid)))
def legaxis(z):   # x offset and y of each leg's centre by height
    zz=[-.95,-.80,-.50,-.34,-.15,.10,.30]; return np.interp(z,zz,[.05,.055,.085,.080,.085,.085,.06]),np.interp(z,zz,[.02,.03,.03,.01,-.01,-.005,-.04])
def field(p,g):
    x,y,z=p.T; d=np.zeros_like(p)
    if g in('hips','thighs'):
        ax,ay=legaxis(z); cx=np.clip(x,-ax,ax)          # capsule: push away from the segment joining both legs
        s=(.30*band(z,-.34,.02,.31) if g=='hips' else .40*band(z,-.40,-.17,.04))
        # hips scale from the body axis so width really grows; thighs from the leg axes
        d[:,0]=s*(x if g=='hips' else (x-cx)*1.3+np.sign(x)*.012*ss(np.abs(x)/.06))
        d[:,1]=s*(y-ay)*np.where(y>ay,.8,.35 if g=='hips' else .5)
    elif g=='calves':
        ax,ay=legaxis(z); rx=x-np.sign(x)*ax; s=.45*band(z,-.76,-.50,-.33)
        d[:,0]=s*rx*np.where(rx*np.sign(x)>0,1,.4); d[:,1]=s*(y-ay)
    elif g=='waist':
        s=.35*band(z,.17,.30,.42); d[:,0]=s*x; d[:,1]=s*(y+.045)*.7
    elif g=='abs':
        q=np.exp(-.5*((x/.085)**2+((z-.20)/.085)**2))*ss((-y-.0)/.10); d[:,1]=-.045*q
    elif g=='breast':
        for sd in(-1,1):
            a=np.array([.072*sd,-.115,.445]); q=np.exp(-.5*(((p-a)/[.062,.075,.065])**2).sum(1)); d+=.35*q[:,None]*(p-[.066*sd,-.03,.46])
    return d
GROUPS=['breast','waist','abs','hips','thighs','calves']
A=W[:,armb].sum(1); A[hand]=1
for _ in range(12):                                    # soft arm mask on the sleeves; hand and skirt stay hard
    s=np.zeros(n); k=np.zeros(n); np.add.at(s,e[:,0],A[e[:,1]]); np.add.at(s,e[:,1],A[e[:,0]]); np.add.at(k,e.ravel(),1)
    A=np.where(hand,1,np.where(green|lower,0,.5*A+.5*s/np.maximum(k,1)))
# seam: skirt vertices sharing an edge with a hand vertex
hw=np.zeros(weld.max()+1,bool); hw[weld[hand]]=True; sv=np.where(~hand&hw[weld]&(Z<.33)&(W[:,armb].sum(1)<.05))[0]; seam=sv; print('SEAM',len(sv))
edge=lambda a:ss(6*a*(1-a))[:,None]                    # 1 where torso blends into arm, 0 inside either
D={}
for g in GROUPS:
    f=field(co,g); d=f*(1-A)[:,None]
    if g!='breast':                                    # arms ride the hip: shoulder 0, elbow .4, wrist and hand 1
        for sd,nm in((1,'Left'),(-1,'Right')):
            m=X*sd>0; mv=f[sv[X[sv]*sd>0]].mean(0)
            (s0,e0),(e1,h1)=bones[nm+'UpperArm'],bones[nm+'LowerArm']
            up=np.clip((co-s0)@(e0-s0)/((e0-s0)@(e0-s0)),0,1); lo=np.clip((co-e1)@(h1-e1)/((h1-e1)@(h1-e1)),0,1)
            lw=W[:,[ix[nm+'LowerArm'],ix[nm+'Hand']]].sum(1); lw[hand]=1
            t=np.where(lw>.5,.4+.6*lo,.4*up)
            near=np.min(np.linalg.norm(co[:,None]-co[sv[X[sv]*sd>0]][None],axis=2),1)
            k=np.exp(-(near/.030)**2)*hand              # right at the seam follow the skirt exactly
            d+=(A*m)[:,None]*((1-k)[:,None]*t[:,None]*mv+k[:,None]*f)
    else: d*=(1-hair)[:,None]
    d[hair]=0
    f=f*(1-hair)[:,None]; d-=f                         # relax mask edges only: averaging uneven neighbours would ripple the smooth field
    for _ in range(4):
        s=np.zeros_like(d); k=np.zeros(n); np.add.at(s,e[:,0],d[e[:,1]]); np.add.at(s,e[:,1],d[e[:,0]]); np.add.at(k,e.ravel(),1)
        d=np.where((np.linalg.norm(d,axis=1)>1e-5)[:,None]&~hair[:,None],d+.5*edge(A)*(s/k[:,None]-d),d)
    D[g]=same(d+f)

# ---- whole-body composition maps. Offsets are thickness in metres pushed away from the body axis, by height
# and by direction (front, side, back). They depend only on position, so skirt, tights and hair move as layers.
MAPS={
 # z:      front side  back        joints keep a little fat; the butt is the peak
 'heavy':[(-.90,.00,.00,.00),(-.78,.10,.10,.10),(-.66,.12,.18,.20),(-.48,.15,.33,.42),(-.38,.20,.28,.32),(-.33,.24,.28,.30),(-.26,.38,.44,.44),
          (-.12,.42,.63,.68),(.02,.56,.74,1.0),(.08,.74,.74,1.1),(.14,.92,.70,1.0),(.22,.98,.62,.60),(.29,.80,.56,.36),(.335,.86,.66,.40),
          (.40,.50,.46,.34),(.48,.22,.32,.32),(.55,.14,.18,.28),(.61,.10,.12,.18),(.65,.04,.06,.08),(.72,0,0,0)],
 'lean': [(-.90,0,0,0),(-.78,.00,.00,.00),(-.60,.03,.06,.07),(-.48,.04,.08,.11),(-.38,.02,.03,.04),(-.33,.01,.02,.02),(-.24,.09,.12,.12),
          (-.12,.12,.16,.17),(.05,.14,.17,.24),(.12,.18,.18,.22),(.22,.24,.20,.14),(.30,.20,.20,.10),(.40,.10,.14,.10),(.50,.04,.06,.08),(.58,.03,.04,.05),(.68,0,0,0)],
 'muscle':[(-.70,0,0,0),(-.60,.02,.04,.06),(-.45,.03,.11,.17),(-.36,.02,.03,.04),(-.32,.01,.01,.01),(-.22,.10,.11,.07),(-.10,.12,.13,.10),
          (.02,.05,.08,.16),(.12,.01,.05,.27),(.19,.00,.01,.10),(.26,0,0,0),(.33,0,0,0),(.42,.03,.12,.10),(.50,.06,.16,.18),(.57,.04,.12,.14),(.62,.02,.05,.06),(.68,0,0,0)]}
# along the arm (0 shoulder, 1 elbow, 2 wrist, 2.6 fingers): all round, extra on the hanging side
ARMS={'heavy':[(0,.13,.04),(.45,.30,.22),(.85,.18,.08),(1,.15,.02),(1.3,.20,.04),(1.7,.13,0),(2,.09,0),(2.6,.03,0)],
      'lean':[(0,.06,0),(.45,.10,.04),(1,.02,0),(1.35,.06,0),(2,.01,0),(2.6,0,0)],
      'muscle':[(0,.10,0),(.4,.15,.06),(.85,.05,0),(1,.02,0),(1.3,.09,0),(1.8,.01,0),(2.6,0,0)]}
TMAX=.095; STANCE=.026                                 # peak thickness; how far each knee and foot steps outward
def prof(tab,z,blur=0):                               # blur rounds off the kinks between table rows
    g=np.linspace(-3,3,13); w=np.exp(-.5*g*g); w/=w.sum()
    return [sum(q*np.interp(z+blur*t,[r[0] for r in tab],[r[i] for r in tab]) for q,t in zip(w,g)) for i in range(1,len(tab[0]))]
legm=((Z<-.10)&~green).astype(float)                   # legs part hard at x=0, the skirt over them only stretches
for _ in range(10):
    s=np.zeros(n); k=np.zeros(n); np.add.at(s,e[:,0],legm[e[:,1]]); np.add.at(s,e[:,1],legm[e[:,0]]); np.add.at(k,e.ravel(),1); legm=np.where(Z<-.23,1,.5*legm+.5*s/k)
side=np.where(vr==3,1.,np.where(vr==4,-1.,np.sign(X)))
sgn=(1-legm)*np.sign(X)*ss(np.abs(X)/.06)+legm*side
def shell(name,z_of=lambda z:z):
    '''Unit push direction from the body axis times the map thickness.'''
    h=1-legm*np.interp(Z,[-.23,-.10],[1,0])            # below the hem each leg is its own cylinder; the skirt never splits
    ax,ay=legaxis(Z); up=[.10,.20,.30,.40,.48,.56,.62,.70]
    ax=np.where(Z>.10,np.interp(Z,up,[.085,.065,.045,.050,.065,.080,.030,.03]),ax); ay=np.where(Z>.10,np.interp(Z,up,[-.005,-.02,-.045,-.05,-.02,.02,.03,.03]),ay)
    vx=h*(X-np.clip(X,-ax,ax))+(1-h)*(X-side*ax); vy=Y-ay; l=np.maximum(np.hypot(vx,vy),.05); ux,uy=vx/l,vy/l
    fr,sd,bk=prof(MAPS[name],Z,.018); t=fr*np.maximum(-uy,0)**2+bk*np.maximum(uy,0)**2+sd*ux**2
    inner=(1-h)*(ux*side<0); ux=ux*np.where(inner>0,1-.7*inner,1)   # thighs have little room to grow inward
    return np.stack([ux*t,uy*t,0*t],1)*TMAX
gauss=lambda c,r:np.exp(-.5*(((co-c)/r)**2).sum(1))[:,None]
STAGE=np.interp(Z,[-.76,-.45,-.22,0,.32,.45,.60,.70],[.3,.33,.55,.62,.62,.42,.30,.25])[:,None]   # what fills first
# slivers of shirt between the hair strands carry stray arm weight: no arm is that close to the spine or that far back
room=ss((np.abs(X)-.09)/.07)*(1-ss((Y-.09)/.04)*(Z>.47)*(1-ss((np.abs(X)-.20)/.03)))
AS=A*np.where(hand,1,room)                             # softer arm mask: these maps move the shoulder itself
for _ in range(30):
    s=np.zeros(n); k=np.zeros(n); np.add.at(s,e[:,0],AS[e[:,1]]); np.add.at(s,e[:,1],AS[e[:,0]]); np.add.at(k,e.ravel(),1)
    AS=np.where(hand,1,np.where(green|lower,0,.5*AS+.5*s/k))*np.where(hand,1,room)**.1
def ride(f,arm,shoulder):
    '''Torso field f plus the arms: own thickness, and the elbow and hand carried along by the hip.'''
    d=f*(1-AS)[:,None]
    for sd,nm in((1,'Left'),(-1,'Right')):
        m=X*sd>0; q=sv[X[sv]*sd>0]; mh=f[q].mean(0); me_=mh*[.85,.5,0]; ms=np.array([shoulder*sd,0,0])
        (s0,e0),(e1,h1)=bones[nm+'UpperArm'],bones[nm+'LowerArm']
        up=np.clip((co-s0)@(e0-s0)/((e0-s0)@(e0-s0)),0,1); lo=np.clip((co-e1)@(h1-e1)/((h1-e1)@(h1-e1)),0,1.6)
        lw=W[:,[ix[nm+'LowerArm'],ix[nm+'Hand']]].sum(1); lw[hand]=1; fo=ss((lw-.3)/.4)
        u=(1-fo)*up+fo*(1+lo)
        mv=np.where((u<1)[:,None],ms+(me_-ms)*np.clip(u,0,1)[:,None],me_+(mh-me_)*np.clip(u-1,0,1)[:,None])
        r=(1-fo)[:,None]*(co-(s0+up[:,None]*(e0-s0)))+fo[:,None]*(co-(e1+np.clip(lo,0,1)[:,None]*(h1-e1))); r/=np.maximum(np.linalg.norm(r,axis=1),.05)[:,None]
        r*=(1-.85*ss(.4-r[:,0]*sd/.6)*(1-ss((u-.5)/.4)))[:,None]   # no room to grow into the armpit
        al,hang=prof(arm,u); t=al+hang*np.maximum(r@np.array([0,.6,-.8]),0)**2
        near=np.min(np.linalg.norm(co[:,None]-co[q][None],axis=2),1); k=(np.exp(-(near/.030)**2)*hand)[:,None]
        d+=(AS*m)[:,None]*((1-k)*(mv+r*t[:,None]*TMAX)+k*f)
    return d
def finish(d,f):
    d=d-f                                              # as above: f is smooth already
    for _ in range(4):
        s=np.zeros_like(d); k=np.zeros(n); np.add.at(s,e[:,0],d[e[:,1]]); np.add.at(s,e[:,1],d[e[:,0]]); np.add.at(k,e.ravel(),1); d=d+.5*edge(AS)*(s/k[:,None]-d)
    d+=f; d[(Z>.80)|(Z<-.90)]*=[1,0,0]                       # shoes only step sideways, the skull stays
    return same(d)
bust=field(co,'breast')
face=sum(gauss([.052*q,-.055,.690],[.026,.035,.026])*[.014*q,-.008,-.004] for q in(-1,1))+gauss([0,-.055,.645],[.045,.040,.020])*[0,-.007,-.015]
step=np.interp(Z,[-.95,-.34,.04],[1,1,0])*sgn*STANCE
sag=-.012*gauss([0,.11,.03],[.12,.05,.07])-.016*gauss([0,-.13,.13],[.10,.05,.07])   # butt and lower belly hang
hem=.014*band(Z,-.32,-.20,.0)[:,None]                                                # the skirt rides up
part=side*np.maximum(0,.005-side*X)*(Z<-.80)                                     # smooth inner edge where the shoes were fused
extra=np.concatenate([step[:,None],0*sag,sag+hem],1)
hv=shell('heavy'); lv=shell('lean'); mv_=shell('muscle')+gauss([0,.11,.14],[.12,.05,.05])*[0,0,.010]
def build(f,arm,shoulder,rest): D_=ride(f,arm,shoulder)+rest; return finish(D_,f+rest)
part=np.outer(part,[1,0,0]); scale=lambda a,q:[(u,x*q,y*q) for u,x,y in a]
D['heavy']=build(hv+.6*bust,ARMS['heavy'],.010,face+extra)+same(part)
D['heavy1']=build(hv*STAGE+.25*bust,scale(ARMS['heavy'],.35),.003,.3*face+extra*[.45,0,.35])+same(part)
D['lean']=build(-lv-.40*bust,scale(ARMS['lean'],-1),-.002,-.45*face)
D['muscle']=build(mv_,ARMS['muscle'],.010,0*face)
GROUPS+=['heavy1','heavy','lean','muscle']

body.shape_key_add(name='Basis',from_mix=False)
for g in GROUPS:
    k=body.shape_key_add(name=g,from_mix=False); k.slider_min=-1; k.data.foreach_set('co',(co+D[g]).ravel())
me.calc_loop_triangles(); T=np.empty(len(me.loop_triangles)*3,int); me.loop_triangles.foreach_get('vertices',T)
np.savez(OUT+'.npz',co=co,T=T.reshape(-1,3),W=W,names=names,hand=hand,hair=hair,green=green,seam=seam,weld=weld,vr=vr,arm=np.array([bones['LeftUpperArm'][0],bones['LeftUpperArm'][1],bones['LeftLowerArm'][1]]),**{'d_'+g:D[g] for g in GROUPS})
bpy.ops.wm.save_as_mainfile(filepath=OUT+'.blend')
for o in bpy.data.objects: o.select_set(o in(arm,body))
bpy.ops.export_scene.gltf(filepath=OUT+'.glb',export_format='GLB',use_selection=True,export_skins=True,export_morph=True,export_morph_normal=True,export_morph_tangent=False,export_animations=False,export_image_format='JPEG',export_image_quality=88)
import os; print('GLB MB',round(os.path.getsize(OUT+'.glb')/1e6,1),'verts',n,'tris',len(T)//3)
