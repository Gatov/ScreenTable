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
classify()
# ---- split the fused shell where different parts meet (hair/clothes, hand/skirt, left/right leg)
def region(): return np.where(hair,1,np.where(hand,2,np.where((Z<-.23)&(X>0),3,np.where(Z<-.23,4,0))))
import bmesh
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
_,weld=np.unique(np.round(co,6),axis=0,return_inverse=True); weld=weld.ravel()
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

# ---- morph fields. Sliders keep the raster range: expand -0.10..0.10 == influence -1..1.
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
    for _ in range(4):                                 # relax mask edges
        s=np.zeros_like(d); k=np.zeros(n); np.add.at(s,e[:,0],d[e[:,1]]); np.add.at(s,e[:,1],d[e[:,0]]); np.add.at(k,e.ravel(),1)
        d=np.where((np.linalg.norm(d,axis=1)>1e-5)[:,None]&~hair[:,None],.5*d+.5*s/k[:,None],d)
    D[g]=same(d)
body.shape_key_add(name='Basis',from_mix=False)
for g in GROUPS:
    k=body.shape_key_add(name=g,from_mix=False); k.slider_min=-1; k.data.foreach_set('co',(co+D[g]).ravel())
me.calc_loop_triangles(); T=np.empty(len(me.loop_triangles)*3,int); me.loop_triangles.foreach_get('vertices',T)
np.savez(OUT+'.npz',co=co,T=T.reshape(-1,3),W=W,names=names,hand=hand,hair=hair,green=green,seam=seam,weld=weld,vr=vr,**{'d_'+g:D[g] for g in GROUPS})
bpy.ops.wm.save_as_mainfile(filepath=OUT+'.blend')
for o in bpy.data.objects: o.select_set(o in(arm,body))
bpy.ops.export_scene.gltf(filepath=OUT+'.glb',export_format='GLB',use_selection=True,export_skins=True,export_morph=True,export_morph_normal=True,export_morph_tangent=False,export_animations=False,export_image_format='JPEG',export_image_quality=88)
import os; print('GLB MB',round(os.path.getsize(OUT+'.glb')/1e6,1),'verts',n,'tris',len(T)//3)
