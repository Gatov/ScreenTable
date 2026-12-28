# rigged.blend -> weight cleanup, blend shapes, GLB export, npz for the checks.
# Usage: 3_morphs.py models/<name>.py rigged.blend outprefix. Everything specific to one model lives in its settings file.
import bpy, sys, runpy, numpy as np
from types import SimpleNamespace
MODEL, BLEND, OUT = sys.argv[1:4]
M = SimpleNamespace(**runpy.run_path(MODEL))
axis=lambda z:[np.interp(z,[r[0] for r in M.AXIS],[r[i] for r in M.AXIS]) for i in range(1,5)]   # right x, y, left x, y
ss=lambda t:(lambda t:t*t*(3-2*t))(np.clip(t,0,1))
zref=lambda z:np.interp(z,*M.HEIGHTS)                  # height on the reference body, where the maps are defined
bpy.ops.wm.open_mainfile(filepath=BLEND)
arm=bpy.data.objects['Skeleton']; body=bpy.data.objects['Body']; me=body.data; n=len(me.vertices)
def classify():
    global n,co,X,Y,Z,hair,hand,green,px,w,h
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
    e=np.empty(len(me.edges)*2,int); me.edges.foreach_get('vertices',e); e=e.reshape(-1,2); lab=np.arange(n)
    while True:
        mn_=np.minimum(lab[e[:,0]],lab[e[:,1]]); new=lab.copy(); np.minimum.at(new,e[:,0],mn_); np.minimum.at(new,e[:,1],mn_); new=new[new]
        if (new==lab).all(): break
        lab=new
    lo=np.full((n,3),9.); hi=-lo; np.minimum.at(lo,lab,co); np.maximum.at(hi,lab,co)       # bounds of the separate part each vertex belongs to
    part=me.attributes.get('_PART') or me.attributes.get('_part')     # from SEEDS in 1_convert.py, for models that have them
    if part: q=np.empty(n,np.float32); part.data.foreach_get('value',q); part=[np.round(q).astype(int)]
    else: part=[]
    hair,hand,green=(np.array(a) for a in M.classify(X,Y,Z,R,G,B,mx,sat,lo[lab],hi[lab],*part))   # green: the skirt or dress, whatever its colour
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
def region():
    l=M.legs(X,Y,Z,green)
    if M.LEGS_TOUCH:                                       # thighs press into each other: follow each surface in from its outer side
        e=np.empty(len(me.edges)*2,int); me.edges.foreach_get('vertices',e); e=e.reshape(-1,2); e=e[(l[e]>0).all(1)]; e=np.r_[e,e[:,::-1]]
        sure=np.abs(X)>.03; v=np.where(l==3,1.,np.where(l==4,-1.,0))*sure
        for _ in range(60): q=np.bincount(e[:,0],v[e[:,1]],n)/np.maximum(np.bincount(e[:,0],minlength=n),1); v=np.where(sure,v,q)
        l=np.where(l>0,np.where(v>0,3,4),0)
    return np.where(hair,1,np.where(hand,2,l))
sleeve=lambda z:M.SLEEVE_TOP is not None and z>M.SLEEVE_TOP-.012   # here arm region and upper arm are one piece of cloth
r=region(); bm=bmesh.new(); bm.from_mesh(me); fl=bm.faces.layers.int.new('reg')
contact=bm.edges.layers.int.new('contact')            # borders where a hand or forearm was fused to the clothes
bm.faces.ensure_lookup_table()
for f in bm.faces: q=[r[v.index] for v in f.verts]; f[fl]=int(max(q,key=q.count))
own=lambda e:{f[fl] for f in e.link_faces}
cut=[e for e in bm.edges if len(own(e))>1 and not own(e)<={0,3} and not own(e)<={0,4}
     and not (own(e)=={0,2} and sleeve(max(v.co.z for v in e.verts)) and abs(e.verts[0].co.x)>M.SLEEVE_X)]
for e in cut: e[contact]=int(own(e)=={0,2})
if getattr(M,'SKIN_CONTACT',False):                      # bare arm on bare skin: the border follows the triangles in zigzags, so straighten it
    line=[e for e in cut if own(e)=={0,2}]; nb={}
    for e in line:
        for v in e.verts: nb.setdefault(v,[]).append(e.other_vert(v))
    for _ in range(12):
        to={v:v.co*.5+sum((q.co for q in ns),v.co*0)/len(ns)*.5 for v,ns in nb.items() if len(ns)==2}
        for v,c in to.items(): v.co=c
before=len(bm.verts); bmesh.ops.split_edges(bm,edges=cut); print('SPLIT edges',len(cut),'verts added',len(bm.verts)-before)
def patch():
    '''Close both sides of every hand contact, so an arm can leave the body without showing a hole.'''
    uvl=bm.loops.layers.uv[0]; dl=bm.verts.layers.deform.verify(); after={}
    for e in bm.edges:                                     # walk each border so that the new faces keep the winding of the old
        if e[contact] and len(e.link_faces)==1: l=e.link_loops[0]; after.setdefault(l.link_loop_next.vert,[]).append(l.vert)
    rings=[]
    while after:
        ring=[next(iter(after))]
        while True:
            nx=after.pop(ring[-1],[None])[0]
            if nx is None or nx==ring[0]: break
            ring.append(nx)
        if nx is None or len(ring)<12: continue
        def side(a,b): e=bm.edges.get((a,b)); return e.link_faces[0][fl] if e and len(e.link_faces)==1 else None
        ks=[side(a,b) for a,b in zip(ring,ring[1:]+ring[:1])]; turn=[i for i in range(len(ring)) if ks[i]!=ks[i-1]]
        if not turn: rings.append((ring,ks[0],False)); continue
        if len(turn)!=2 or not getattr(M,'SKIN_CONTACT',False): continue   # slits where the sleeve runs on uncut
        # armpit: arm and torso stay joined above, so the rim is half arm, half torso. A fold across it closes both halves.
        i,j=turn; one=ring[i:j+1]; two=ring[j:]+ring[:i+1]; a,b=ring[i],ring[j]
        if min(len(one),len(two))<8: continue
        m=max(3,round((a.co-b.co).length/.008)); fold=[bm.verts.new(b.co.lerp(a.co,t/m)) for t in range(1,m)]
        for t,v in enumerate(fold,1):
            for q,s in ((b,1-t/m),(a,t/m)):
                for g,x in q[dl].items(): v[dl][g]=v[dl].get(g,0)+x*s
        rings+=[(one+fold,ks[i],True),(two+fold[::-1],ks[j],True)]
    for ring,kind,folded in rings:
        N=len(ring); K=max(3,round(N/10)) if folded else max(2,round(N/24)); near=set(ring)
        for _ in range(3): near|={e.other_vert(v) for v in near for e in v.link_edges}
        far={f for v in near for f in v.link_faces if f[fl]==kind and not any(v in near for v in f.verts)}   # the texture right at the border bleeds
        src=[(f.calc_center_median(),f) for f in (far or {f for v in ring for f in v.link_faces})]
        mid_uv=lambda f:sum((l[uvl].uv for l in f.loops),f.loops[0][uvl].uv*0)/len(f.loops)      # a corner may lie on a texture seam
        if folded:                                         # skin in the shade of a contact is painted dark: take only what is lit like the rest
            tone=np.array([px[min(int(u.y*len(px)),len(px)-1),min(int(u.x*px.shape[1]),px.shape[1]-1)].mean() for u in (mid_uv(f) for c,f in src)]); lit=np.percentile(tone,70); src=[q for q,t in zip(src,tone) if abs(t-lit)<.04]
        outer=list({e.other_vert(v) for v in ring for e in v.link_edges}-set(ring)); mid=sum((v.co for v in ring),start=ring[0].co*0)/N
        rows=[ring]+[[bm.verts.new(v.co.lerp(mid,k/K)) for v in ring] for k in range(1,K)]; tip=bm.verts.new(mid); faces=[]
        for a,b in zip(rows,rows[1:]):
            for q in range(N): r=(q+1)%N; faces+=[bm.faces.new((a[q],a[r],b[r])),bm.faces.new((a[q],b[r],b[q]))]
        faces+=[bm.faces.new((rows[-1][q],rows[-1][(q+1)%N],tip)) for q in range(N)]
        inner=[v for r in rows[1:] for v in r]+[tip]; use=inner+ring+outer; at={v:i for i,v in enumerate(use)}; m=len(inner); L=np.zeros((m+N,len(use)))
        for v in use[:m+N]:
            nb=[at[q] for q in (e.other_vert(v) for e in v.link_edges) if q in at]; L[at[v],at[v]]=1; L[at[v],nb]-=1/len(nb)
        # clothes keep the curve of the hip (bilaplacian), the palm is just flat
        pos=np.array([v.co[:] for v in use]); Q=L.T@L if kind==0 and not folded else L
        x=np.linalg.solve(Q[:m,:m],-Q[:m,m:]@pos[m:])
        w=np.zeros((N,len(body.vertex_groups)))
        for q,v in enumerate(ring):
            for g,t in v[dl].items(): w[q,g]=t
        w=np.linalg.solve(L[:m,:m],-L[:m,m:m+N]@w)
        for v,c,t in zip(inner,x,w):
            v.co=c
            for g in np.nonzero(t>1e-3)[0]: v[dl][int(g)]=float(t[g])
        for f in faces:
            c=f.calc_center_median(); s=min(src,key=lambda q:(q[0]-c).length_squared)[1]; f[fl]=kind; f.smooth=True; f.material_index=s.material_index
            for l in f.loops: l[uvl].uv=mid_uv(s) if folded else s.loops[0][uvl].uv   # one texel per face: corners from different texture islands would smear
        print('PATCH',('cloth','','arm')[kind],'rim',N,'rows',K)
patch()
if M.CLEAN:                                               # scraps of hand texture left on the clothes: give them the nearest clean texel
    uvl=bm.loops.layers.uv[0]
    def bright(f): return max(np.mean([px[min(int(l[uvl].uv.y*h),h-1),min(int(l[uvl].uv.x*w),w-1)] for l in f.loops],0))>.30
    box=[(f,f.calc_center_median()) for f in bm.faces if f[fl]==0]; box=[(f,c) for f,c in box if M.CLEAN(c.x,c.y,c.z)]
    lit=[bright(f) for f,c in box]; good=[(c,f) for (f,c),b in zip(box,lit) if not b]; gc=np.array([c[:] for c,f in good])
    for (f,c),b in zip(box,lit):
        if b:
            s=good[int(np.argmin(((gc-np.array(c[:]))**2).sum(1)))][1]
            for l in f.loops: l[uvl].uv=s.loops[0][uvl].uv
    print('CLEANED faces',sum(lit))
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
if not M.HAND_BONES_ONLY: other=[i for i in range(len(names)) if i not in armb]
sk=M.skirt(Z,green); lower=(M.torso_only(X,Y,Z)|sk)&~hand
print('ARM WEIGHT ON SKIRT before',(W[sk][:,armb].sum(1)>.05).sum())
W[np.ix_(sk,armb)]=0
W[np.ix_(hand,other)]=0
W[np.ix_(lower,armb)]=0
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
reg=np.where(hair,1,np.where(hand,2,0)); es=e[(reg[e[:,0]]==reg[e[:,1]])|(M.SLEEVE_TOP is not None and (Z[e].max(1)>(M.SLEEVE_TOP or 0)-.012))&(reg[e]!=1).all(1)&(np.abs(X[e[:,0]])>M.SLEEVE_X)]
for _ in range(3):
    s=np.zeros_like(W); k=np.zeros(n)
    np.add.at(s,es[:,0],W[es[:,1]]); np.add.at(s,es[:,1],W[es[:,0]]); np.add.at(k,es[:,0],1); np.add.at(k,es[:,1],1)
    m=k>0; W[m]=.5*W[m]+.5*s[m]/k[m,None]
if M.HEM_BLEND:                                           # dress and legs are one surface at the hem: let them share weights there
    band=ss((Z-M.HEM_BLEND[0])/.05)*ss((M.HEM_BLEND[1]-Z)/.08)*(~hair&~hand); _,pw=np.unique(np.round(co,6),axis=0,return_inverse=True); pw=pw.ravel(); m_=pw.max()+1; pe=pw[e]; pc=np.bincount(pw,minlength=m_)[:,None]
    V=np.zeros((m_,W.shape[1])); np.add.at(V,pw,W); V/=pc; b_=np.bincount(pw,band,m_)[:,None]/pc; k=np.maximum(np.bincount(pe.ravel(),minlength=m_),1)[:,None]
    for _ in range(M.HEM_BLEND[2]):
        t=np.zeros_like(V); np.add.at(t,pe[:,0],V[pe[:,1]]); np.add.at(t,pe[:,1],V[pe[:,0]]); V+=.8*b_*(t/k-V)
    W=np.where(band[:,None]>0,V[pw],W)
if getattr(M,'NECK',None):                                # a bare neck must not part from the head: near the jaw it turns with it
    x_,y_,r_,lo_,hi_=M.NECK; k=(ss((Z-lo_)/(hi_-lo_))*(np.hypot(X-x_,Y-y_)<r_*1.4)*(~hair&~hand))[:,None]; W*=1-k; W[:,ix['Head']]+=k[:,0]
# ---- soft bones for the physics: they only ever shift, and take over part of the weight of what they sit in
bx,by,bz=M.BUTT; vx,vy,vz=M.BELLY; w_=M.WIDE; lg=axis(np.interp(-.13,M.HEIGHTS[1],M.HEIGHTS[0])); tz=np.interp(-.13,M.HEIGHTS[1],M.HEIGHTS[0])
SOFT={'Belly':('Spine',(vx,vy*.8,vz),(.095*w_,.07,.075),.85),
      'LeftButt':('Hips',(.080*w_,by*.85,bz),(.070*w_,.070,.080),.85),'RightButt':('Hips',(-.080*w_,by*.85,bz),(.070*w_,.070,.080),.85),
      'LeftThigh':('LeftUpperLeg',(lg[2]+.03,lg[3],tz),(.055*w_,.085,.075),.6),'RightThigh':('RightUpperLeg',(lg[0]-.03,lg[1],tz),(.055*w_,.085,.075),.6)}
bpy.ops.object.mode_set(mode='OBJECT') if bpy.context.object and bpy.context.object.mode!='OBJECT' else None
bpy.context.view_layer.objects.active=arm; bpy.ops.object.mode_set(mode='EDIT')
for k,(par,c,r_,a_) in SOFT.items():
    b=arm.data.edit_bones.new(k); b.head=c; b.tail=(c[0],c[1],c[2]+.03); b.parent=arm.data.edit_bones[par]; body.vertex_groups.new(name=k)
bpy.ops.object.mode_set(mode='OBJECT'); bpy.context.view_layer.objects.active=body
soft=np.stack([a_*np.exp(-.5*(((co-np.array(c))/r_)**2).sum(1)) for par,c,r_,a_ in SOFT.values()],1)*(~hair&~hand)[:,None]*(1-W[:,armb].sum(1))[:,None]
soft[soft<.02]=0; soft/=np.maximum(soft.sum(1,keepdims=True)/.9,1); W=np.c_[W*(1-soft.sum(1,keepdims=True)),soft]; names+=list(SOFT); ix={k:i for i,k in enumerate(names)}
o=np.argsort(-W,1); W[np.arange(n)[:,None],o[:,4:]]=0; W/=W.sum(1,keepdims=True)
for g in body.vertex_groups: g.remove(range(n))
for i,j in zip(*np.nonzero(W>1e-4)): body.vertex_groups[int(j)].add([int(i)],float(W[i,j]),'REPLACE')

# ---- morph fields. Debug slider range: expand -0.10..0.10 == influence -1..1.
def band(z,lo,mid,hi): return np.where(z<mid,ss((z-lo)/(mid-lo)),ss((hi-z)/(hi-mid)))
def from_axis(x,y,z):   # vector to a point from the segment joining both leg (or torso) centres
    rx,ry,lx,ly=axis(z); ex,ey=lx-rx,ly-ry; t=np.clip(((x-rx)*ex+(y-ry)*ey)/np.maximum(ex*ex+ey*ey,1e-9),0,1); return x-(rx+t*ex),y-(ry+t*ey)
def field(p,g):
    x,y,zz=p.T; z=zref(zz); d=np.zeros_like(p); rx,ry,lx,ly=axis(zz); vx,vy=from_axis(x,y,zz)
    if g in('hips','thighs'):
        s=(.30*band(z,-.34,.02,.31) if g=='hips' else .40*band(z,-.40,-.17,.04))
        # hips scale from the body axis so width really grows; thighs from the leg axes
        d[:,0]=s*(x if g=='hips' else vx*1.3+np.sign(x)*.012*ss(np.abs(x)/.06))
        d[:,1]=s*vy*np.where(vy>0,.8,.35 if g=='hips' else .5)
    elif g=='calves':
        s=.45*band(z,-.76,-.50,-.33)
        if M.CALVES_BARE: vx=x-np.where(x>0,lx,rx); vx=vx*np.where(vx*np.sign(x)>0,1,.4)
        d[:,0]=s*vx; d[:,1]=s*vy
    elif g=='waist':
        s=.35*M.GAIN['waist']*band(z,.17,.30,.42); d[:,0]=s*x; d[:,1]=s*(y-waist_y)*.7
    elif g=='abs':
        q=np.exp(-.5*((x/(.085*M.WIDE))**2+((z-.20)/.085)**2))*ss((-y-.0)/.10); d[:,1]=-.045*q
    elif g=='butt':                                        # straight back, one bump per side; hips stay as wide as they are
        w=M.WIDE; q=np.exp(-.5*(((np.abs(x)-.075*w)/(.075*w))**2+((zz-M.BUTT[2])/.085)**2))*ss((y-ry*.5-ly*.5)/.09); d[:,1]=.055*q; d[:,0]=.014*q*np.sign(x)*ss(np.abs(x)/.06)
    elif g=='breast':
        b=M.BREAST; at=lambda c,sd:np.array([b['mid']+c[0]*sd,c[1],c[2]])
        for sd in(-1,1):
            q=np.exp(-.5*(((p-at(b['at'],sd))/b['size'])**2).sum(1)); d+=.35*q[:,None]*(p-at(b['grow'],sd))
    elif g=='breastSag':                                   # the fullest point sinks, the upper part flattens, the lower part rounds out
        b=M.BREAST; sx,sy,sz=b['size']
        for sd in(-1,1):
            u=(p-[b['mid']+b['at'][0]*sd,b['at'][1],b['at'][2]])/[sx,sy,sz]; bump=lambda up,tall:np.exp(-.5*(u[:,0]**2+u[:,1]**2+((u[:,2]-up)/tall)**2))
            d[:,2]-=.030*bump(-.2,1); d[:,1]+=.016*bump(.8,.8)-.010*bump(-.9,.7)
    elif g=='buttSag':                                     # the same at the back; the lower edge hangs over the thigh
        w=M.WIDE; back=ss((y-ry*.5-ly*.5)/.09); bump=lambda up,tall:np.exp(-.5*(((np.abs(x)-.075*w)/(.070*w))**2+((zz-M.BUTT[2]-up)/tall)**2))*back
        d[:,2]=-.026*bump(-.015,.065); d[:,1]=.012*bump(-.055,.045)-.014*bump(.055,.050)
    return d
waist_y=axis(np.interp(.30,M.HEIGHTS[1],M.HEIGHTS[0]))[1]
def follow(nm,sd):
    '''Body vertices a hand moves with: its seam, or the side of the hip when the arm hangs free.'''
    if len(sv): return sv[X[sv]*sd>0]
    q=(np.abs(Z-bones[nm+'LowerArm'][1][2])<.03)&~hand&~hair; return np.where(q&(X*sd>.9*(X*sd)[q].max()))[0]
GROUPS=['breast','waist','abs','hips','butt','thighs','calves','breastSag','buttSag']
A=W[:,armb].sum(1); A[hand]=1
for _ in range(12):                                    # soft arm mask on the sleeves; hand and skirt stay hard
    s=np.zeros(n); k=np.zeros(n); np.add.at(s,e[:,0],A[e[:,1]]); np.add.at(s,e[:,1],A[e[:,0]]); np.add.at(k,e.ravel(),1)
    A=np.where(hand,1,np.where(lower,0,.5*A+.5*s/np.maximum(k,1)))
# seam: skirt vertices sharing an edge with a hand vertex
hw=np.zeros(weld.max()+1,bool); hw[weld[hand]]=True; sv=np.where(~hand&hw[weld]&(Z<(M.SLEEVE_TOP or .33))&(W[:,armb].sum(1)<.05))[0]; seam=sv; print('SEAM',len(sv))
edge=lambda a:ss(6*a*(1-a))[:,None]                    # 1 where torso blends into arm, 0 inside either
D={}
for g in GROUPS:
    f=field(co,g); d=f*(1-A)[:,None]
    if not g.startswith('breast'):                                    # arms ride the hip: shoulder 0, elbow .4, wrist and hand 1
        for sd,nm in((1,'Left'),(-1,'Right')):
            m=X*sd>0; q_=follow(nm,sd); mv=f[q_].mean(0)
            (s0,e0),(e1,h1)=bones[nm+'UpperArm'],bones[nm+'LowerArm']
            up=np.clip((co-s0)@(e0-s0)/((e0-s0)@(e0-s0)),0,1); lo=np.clip((co-e1)@(h1-e1)/((h1-e1)@(h1-e1)),0,1)
            lw=W[:,[ix[nm+'LowerArm'],ix[nm+'Hand']]].sum(1);
            t=np.where(lw>.5,.4+.6*lo,.4*up)
            near=np.min(np.linalg.norm(co[:,None]-co[q_][None],axis=2),1) if len(sv) else 9
            k=np.exp(-(near/.030)**2)*hand*(1 if M.SLEEVE_TOP is None else ss((M.SLEEVE_TOP-Z)/.06))              # right at the seam follow the skirt exactly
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
      'arms':[(0,.04,.02),(.45,.17,.16),(.85,.12,.06),(1,.09,0),(1.3,.12,.02),(1.7,.05,0),(2,0,0),(2.6,0,0)],
      'lean':[(0,.06,0),(.45,.10,.04),(1,.02,0),(1.35,.06,0),(2,.01,0),(2.6,0,0)],
      'muscle':[(0,.10,0),(.4,.15,.06),(.85,.05,0),(1,.02,0),(1.3,.09,0),(1.8,.01,0),(2.6,0,0)]}
TMAX=.095                                              # peak thickness
def prof(tab,z,blur=0):                               # blur rounds off the kinks between table rows
    g=np.linspace(-3,3,13); w=np.exp(-.5*g*g); w/=w.sum()
    return [sum(q*np.interp(z+blur*t,[r[0] for r in tab],[r[i] for r in tab]) for q,t in zip(w,g)) for i in range(1,len(tab[0]))]
C=zref(Z)
if M.LEAN_MAP: MAPS['lean']=M.LEAN_MAP
MAPS={k:[(z,)+tuple(v*M.GAIN[k] for v in r) for z,*r in t] for k,t in MAPS.items()}
legm=M.bare(X,Y,Z,green).astype(float)                 # legs part hard, the skirt over them only stretches
for _ in range(10):
    s=np.zeros(n); k=np.zeros(n); np.add.at(s,e[:,0],legm[e[:,1]]); np.add.at(s,e[:,1],legm[e[:,0]]); np.add.at(k,e.ravel(),1); legm=np.where(Z<M.BARE_BELOW,1,.5*legm+.5*s/k)
side=np.where(vr==3,1.,np.where(vr==4,-1.,np.sign(X)))
sgn=(1-legm)*np.sign(X)*ss(np.abs(X)/.06)+legm*side
if M.LEGS_TOUCH:                                           # ease into the crotch, where both legs are one surface
    k=ss((M.BARE_BELOW-Z)/.12); soft_=np.sign(X)*ss(np.abs(X)/.06); sgn=np.where(vr>2,k*side+(1-k)*soft_,soft_)
def shell(name):
    '''Unit push direction from the body axis times the map thickness.'''
    h=1-legm*np.interp(Z,M.PART,[1,0])                 # below the hem each leg is its own cylinder; the skirt never splits
    rx,ry,lx,ly=axis(Z); L_=side>0; cx,cy=from_axis(X,Y,Z)
    vx=h*cx+(1-h)*(X-np.where(L_,lx,rx)); vy=h*cy+(1-h)*(Y-np.where(L_,ly,ry)); l=np.maximum(np.hypot(vx,vy),.05); ux,uy=vx/l,vy/l
    fr,sd,bk=prof(MAPS[name],C,.018); t=fr*np.maximum(-uy,0)**2+bk*np.maximum(uy,0)**2+sd*ux**2
    ox,oy=np.where(L_,rx-lx,lx-rx),np.where(L_,ry-ly,ly-ry); o=np.hypot(ox,oy); ox,oy=ox/o,oy/o   # towards the other leg
    c=np.maximum(ux*ox+uy*oy,0)*M.INWARD*(1 if M.LEGS_TOUCH else 1-h)               # thighs have little room to grow inward
    return np.stack([(ux-c*ox)*t,(uy-c*oy)*t,0*t],1)*TMAX
gauss=lambda c,r:np.exp(-.5*(((co-c)/r)**2).sum(1))[:,None]
STAGE=np.interp(C,[-.76,-.45,-.22,0,.32,.45,.60,.70],[.3,.33,.55,.62,.62,.42,.30,.25])[:,None]   # what fills first
# slivers of shirt between the hair strands carry stray arm weight: no arm is that close to the spine or that far back
room=ss((np.abs(X)-.09)/.07)*(1-ss((Y-.09)/.04)*(Z>M.STRANDS)*(1-ss((np.abs(X)-.20)/.03)))
AS=A*np.where(hand,1,room)                             # softer arm mask: these maps move the shoulder itself
for _ in range(30):
    s=np.zeros(n); k=np.zeros(n); np.add.at(s,e[:,0],AS[e[:,1]]); np.add.at(s,e[:,1],AS[e[:,0]]); np.add.at(k,e.ravel(),1)
    AS=np.where(hand,1,np.where(lower,0,.5*AS+.5*s/k))*np.where(hand,1,room)**.1
def ride(f,arm,shoulder):
    '''Torso field f plus the arms: own thickness, and the elbow and hand carried along by the hip.'''
    d=f*(1-AS)[:,None]
    for sd,nm in((1,'Left'),(-1,'Right')):
        m=X*sd>0; q=follow(nm,sd); mh=f[q].mean(0); ms=np.array([shoulder*sd,0,0])
        (s0,e0),(e1,h1)=bones[nm+'UpperArm'],bones[nm+'LowerArm']
        if M.ELBOW: me_=mh*[*M.ELBOW,0]
        else: w_=(np.abs(Z-e0[2])<.02)&m&lower; w_&=X*sd>.85*(X*sd)[w_].max(); me_=f[w_].mean(0)*[1,1,0]
        up=np.clip((co-s0)@(e0-s0)/((e0-s0)@(e0-s0)),0,1); lo=np.clip((co-e1)@(h1-e1)/((h1-e1)@(h1-e1)),0,1.6)
        lw=W[:,[ix[nm+'LowerArm'],ix[nm+'Hand']]].sum(1); fo=ss((lw-.3)/.4)
        u=(1-fo)*up+fo*(1+lo)
        mv=np.where((u<1)[:,None],ms+(me_-ms)*np.clip(u,0,1)[:,None],me_+(mh-me_)*np.clip(u-1,0,1)[:,None])
        r=(1-fo)[:,None]*(co-(s0+up[:,None]*(e0-s0)))+fo[:,None]*(co-(e1+np.clip(lo,0,1)[:,None]*(h1-e1))); r/=np.maximum(np.linalg.norm(r,axis=1),.05)[:,None]
        r*=(1-.85*ss(.4-r[:,0]*sd/.6)*(1-ss((u-.5)/.4)))[:,None]   # no room to grow into the armpit
        al,hang=prof(arm,u); al,hang=((q*np.where(hand,np.interp(Z,*M.TUCK),1) for q in(al,hang)) if M.TUCK else (al,hang)); t=al+hang*np.maximum(r@np.array([0,.6,-.8]),0)**2
        near=np.min(np.linalg.norm(co[:,None]-co[q][None],axis=2),1) if len(sv) else 9; k=(np.exp(-(near/.030)**2)*hand*(1 if M.SLEEVE_TOP is None else ss((M.SLEEVE_TOP-Z)/.06)))[:,None]
        d+=(AS*m)[:,None]*((1-k)*(mv+r*t[:,None]*TMAX)+k*f)
    return d
def finish(d,f):
    d=d-f                                              # as above: f is smooth already
    for _ in range(4):
        s=np.zeros_like(d); k=np.zeros(n); np.add.at(s,e[:,0],d[e[:,1]]); np.add.at(s,e[:,1],d[e[:,0]]); np.add.at(k,e.ravel(),1); d=d+.5*edge(AS)*(s/k[:,None]-d)
    d+=f; d[C>.80]=0; d[C<-.90]*=[1,0,0]                       # shoes only step sideways, the skull stays
    return same(d)
bust=field(co,'breast')
q_=M.FACE; ck=q_['cheek']
face=sum(gauss([q_['mid']+ck[0]*q,ck[1],ck[2]],[.026,.035,.026])*[.014*q,-.008,-.004] for q in(-1,1))+gauss(q_['chin'],[.045,.040,.020])*[0,-.007,-.015]
face*=ss((.80-C)/.06)[:,None]                                                       # the eyes stay as they are
step=np.interp(C,[-.95,-.34,.04],[1,1,0])*sgn*M.STANCE
sag=-.012*gauss(M.BUTT,[.12*M.WIDE,.05,.07])-.016*gauss(M.BELLY,[.10*M.WIDE,.05,.07])   # butt and lower belly hang
hem=.014*band(Z,*M.HEM)[:,None]                                                      # the skirt rides up
part=side*np.maximum(0,.005-side*X)*(Z<-.80)*M.SHOES_TOUCH                                     # smooth inner edge where the shoes were fused
extra=np.concatenate([step[:,None],0*sag,sag+hem],1)
hv=shell('heavy'); lv=shell('lean'); mv_=shell('muscle')+gauss(M.GLUTE,[.12*M.WIDE,.05,.05])*[0,0,.010]
def build(f,arm,shoulder,rest): D_=ride(f,arm,shoulder)+rest; return finish(D_,f+rest)
part=np.outer(part,[1,0,0]); scale=lambda a,q:[(u,x*q,y*q) for u,x,y in a]
D['heavy']=build(hv+.6*bust,ARMS['heavy'],.010,face+extra)+same(part)
D['heavy1']=build(hv*STAGE+.25*bust,scale(ARMS['heavy'],.35),.003,.3*face+extra*[.45,0,.35])+same(part)
D['lean']=build(-lv-M.LEAN_BUST*bust,scale(ARMS['lean'],-1),-.002,-.45*face)
D['muscle']=build(mv_,ARMS['muscle'],.010,0*face)
D['arms']=build(0*hv,ARMS['arms'],0,0*face)
GROUPS+=['arms','heavy1','heavy','lean','muscle']

body.shape_key_add(name='Basis',from_mix=False)
for g in GROUPS:
    k=body.shape_key_add(name=g,from_mix=False); k.slider_min=-1; k.value=0; k.data.foreach_set('co',(co+D[g]).ravel())
me.calc_loop_triangles(); T=np.empty(len(me.loop_triangles)*3,int); me.loop_triangles.foreach_get('vertices',T)
np.savez(OUT+'.npz',co=co,T=T.reshape(-1,3),W=W,names=names,hand=hand,hair=hair,green=green,seam=seam,weld=weld,vr=vr,heights=np.array(M.HEIGHTS),stride=M.STRIDE,bare=M.BARE_BELOW,arm=np.array([bones['LeftUpperArm'][0],bones['LeftUpperArm'][1],bones['LeftLowerArm'][1]]),**{'d_'+g:D[g] for g in GROUPS})
bpy.ops.wm.save_as_mainfile(filepath=OUT+'.blend')
for o in bpy.data.objects: o.select_set(o in(arm,body))
bpy.ops.export_scene.gltf(filepath=OUT+'.glb',export_format='GLB',use_selection=True,export_skins=True,export_morph=True,export_morph_normal=True,export_morph_tangent=False,export_animations=False,export_image_format='JPEG',export_image_quality=88)
import os; print('GLB MB',round(os.path.getsize(OUT+'.glb')/1e6,1),'verts',n,'tris',len(T)//3)
