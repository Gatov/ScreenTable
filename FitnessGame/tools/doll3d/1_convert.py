# Meshy OBJ -> GLB: scale to 1.9 units tall, bind texture (2048), decimate to 80k triangles. Usage: 1_convert.py model.obj out.glb texture.png [models/<name>.py]
# With settings it also cuts off a pedestal (BASE) and tells fused parts apart (SEEDS), removes those in DROP,
# and can rebuild her left side from her right (MIRROR), for when something was hanging on the left.
import bpy, sys, numpy as np, glob, os, runpy, heapq, bmesh
M=runpy.run_path(sys.argv[4]) if len(sys.argv)>4 else {}
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.wm.obj_import(filepath=sys.argv[1])
o=[o for o in bpy.data.objects if o.type=='MESH'][0]
bpy.context.view_layer.objects.active=o; o.select_set(True)
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
print('MATS',[m and m.name for m in o.data.materials],'IMGS',[(i.name,tuple(i.size)) for i in bpy.data.images])
img=bpy.data.images.load(sys.argv[3]); img.scale(2048,2048); img.pack()
m=bpy.data.materials.new('Body'); m.use_nodes=True; nt=m.node_tree
b=next(n for n in nt.nodes if n.type=='BSDF_PRINCIPLED'); t=nt.nodes.new('ShaderNodeTexImage'); t.image=img
nt.links.new(t.outputs[0],b.inputs['Base Color']); b.inputs['Roughness'].default_value=.8; b.inputs['Metallic'].default_value=0
o.data.materials.clear(); o.data.materials.append(m)
if 'BASE' in M:                                           # everything below this height is pedestal; close the soles
    bm=bmesh.new(); bm.from_mesh(o.data); bmesh.ops.remove_doubles(bm,verts=bm.verts,dist=1e-6)
    res=bmesh.ops.bisect_plane(bm,geom=bm.verts[:]+bm.edges[:]+bm.faces[:],plane_co=(0,0,M['BASE']),plane_no=(0,0,1),clear_inner=True)
    rim=[e for e in bm.edges if e.is_boundary and max(v.co.z for v in e.verts)<M['BASE']+1e-4]; bmesh.ops.holes_fill(bm,edges=rim,sides=0)
    bmesh.ops.triangulate(bm,faces=[f for f in bm.faces if len(f.verts)>3]); bm.to_mesh(o.data); bm.free(); print('PEDESTAL cut at',M['BASE'],'rim edges',len(rim))
z=[v.co.z for v in o.data.vertices]; k=1.9/(max(z)-min(z))
if 'BASE' in M: o.location.z=-.95-min(z)*k; o.scale=(k,)*3; bpy.ops.object.transform_apply(location=True,scale=True); print('SCALED by',round(k,4),'floor from',min(z))
elif abs(k-1)>.1: o.scale=(k,)*3; bpy.ops.object.transform_apply(scale=True); print('SCALED by',round(k,3))
tris=sum(len(p.vertices)-2 for p in o.data.polygons)
if tris>80000:
    dm=o.modifiers.new('D','DECIMATE'); dm.ratio=80000/tris; dm.use_symmetry=False
    bpy.ops.object.modifier_apply(modifier='D')
def uv_from(faces,src,uvl,sl,flip=1):                    # texture new faces like the nearest source face
    oc=np.array([f.calc_center_median()[:] for f in src])
    for f in faces:
        c=np.array(f.calc_center_median()[:])*(flip,1,1); g=src[int(np.argmin(((oc-c)**2).sum(1)))]; f.smooth=True; f.material_index=g.material_index
        A=np.array([l.vert.co[:] for l in g.loops]); U=np.array([l[sl].uv[:] for l in g.loops]); E=(A[1:]-A[0]).T; F=(U[1:]-U[0]).T
        for l in f.loops: t=np.clip(np.linalg.lstsq(E,np.array(l.vert.co[:])*(flip,1,1)-A[0],rcond=None)[0],0,1); l[uvl].uv=U[0]+F@(t/max(1,t.sum()))   # never leaves the source face
def close_holes(bm,skip=lambda ring:False):
    layer=bm.verts.layers.float['_part']; uvl=bm.loops.layers.uv[0]
    bm.faces.ensure_lookup_table(); bm.normal_update(); after={}
    for e in bm.edges:                                 # walk each rim so that new faces keep the winding of the old
        if e.is_boundary: l=e.link_loops[0]; after.setdefault(l.link_loop_next.vert,[]).append(l.vert)
    rings=[]
    while after:
        path=[next(iter(after))]
        while path[-1] in after:
            q=after[path[-1]]; v=q.pop()
            if not q: del after[path[-1]]
            if v in path: i=path.index(v); rings.append(path[i:]); path=path[:i+1]   # a figure of eight gives two rings
            else: path.append(v)
    old=[(f,{round(v[layer]) for v in f.verts}) for f in bm.faces]
    for ring in rings:                                 # rows shrinking to a point, then relaxed to the curve of what is around
        N=len(ring); mid=sum((v.co for v in ring),ring[0].co*0)/N; where=[round(t,3) for t in mid]; lab=max({round(v[layer]) for v in ring},key=[round(v[layer]) for v in ring].count)
        if N<3 or skip(ring): continue
        if N<8: tip=bm.verts.new(mid); tip[layer]=lab; faces=[bm.faces.new((ring[i],ring[(i+1)%N],tip)) for i in range(N)]; inner=[]
        else:
            K=min(max(2,round(N/9)),10); rows=[ring]+[[bm.verts.new(v.co.lerp(mid,k/K)) for v in ring] for k in range(1,K)]; tip=bm.verts.new(mid); faces=[]
            for r0,r1 in zip(rows,rows[1:]):
                for i in range(N): j=(i+1)%N; faces+=[bm.faces.new((r0[i],r0[j],r1[j])),bm.faces.new((r0[i],r1[j],r1[i]))]
            faces+=[bm.faces.new((rows[-1][i],rows[-1][(i+1)%N],tip)) for i in range(N)]
            inner=[v for r in rows[1:] for v in r]+[tip]
            outer=list({e.other_vert(v) for v in ring for e in v.link_edges}-set(ring)-set(inner)); use=inner+ring+outer; at={v:i for i,v in enumerate(use)}; m=len(inner)
            L=np.zeros((m+N,len(use)))
            for v in use[:m+N]: nb=[at[q] for q in (e.other_vert(v) for e in v.link_edges) if q in at]; L[at[v],at[v]]=1; L[at[v],nb]-=1/len(nb)
            pos=np.array([v.co[:] for v in use]); Q=L.T@L; x=np.linalg.solve(Q[:m,:m],-Q[:m,m:]@pos[m:])
            for v,c in zip(inner,x): v.co=c; v[layer]=lab
        uv_from(faces,[f for f,q in old if lab in q],uvl,uvl,-1)   # her other side is bare, so read it there, mirrored
        print('HOLE closed, rim',N,'part',names[lab],'at',where,'off the mirrored side by up to',round(max(tree.find_nearest(f.calc_center_median())[3] for f in faces),3))
def mirrored(bm):
    # Her right half twice. Head, hair and whatever else is to stay of the left come from the original; rims get bridged.
    K=M['MIRROR']; zn=K['neck']; hand=K['hand']; gap=.004; hair=names.index('hair'); lay=lambda b:b.verts.layers.float['_part']
    part_=lambda f,L:round(max((v[L] for v in f.verts),key=[v[L] for v in f.verts].count))
    def cut(b,co,no):
        bmesh.ops.bisect_plane(b,geom=b.verts[:]+b.edges[:]+b.faces[:],plane_co=co,plane_no=no); bmesh.ops.triangulate(b,faces=[f for f in b.faces if len(f.verts)>3])
    def only(b,keep):
        bmesh.ops.delete(b,geom=[f for f in b.faces if not keep(f,f.calc_center_median())],context='FACES')
        bmesh.ops.delete(b,geom=[v for v in b.verts if not v.link_faces],context='VERTS')
    for z in (zn,hand[1]-gap): cut(bm,(0,0,z),(0,0,1))
    L=lay(bm); rest=bm.copy(); R=lay(rest); isarm=names.index('arm')
    only(rest,lambda f,c:part_(f,R)==hair or c.z>zn or (c.x>hand[0] and c.z<hand[1]-gap and part_(f,R)==isarm))
    half=bm.copy(); H=lay(half)
    cut(half,(0,0,0),(1,0,0)); only(half,lambda f,c:c.x<0 and c.z<zn and part_(f,H)!=hair)
    for v in half.verts:
        if abs(v.co.x)<1e-5: v.co.x=0
        if round(v[H])==hair: v[H]=float(names.index('body'))   # rims left by the hair
    half.normal_update()                                   # where the thighs pressed together: close each leg by itself, a hair apart
    touch=[v for v in half.verts if v.co.x==0 and v.co.z<K['crotch']]; inner=lambda ring:max(v.co.z for v in ring)<K['crotch']+.01 and max(abs(v.co.x) for v in ring)<.05
    if touch:                                              # the texture around the contact is stained: take that away as well
        from mathutils.kdtree import KDTree
        tree_=KDTree(len(touch)); [tree_.insert(v.co,i) for i,v in enumerate(touch)]; tree_.balance()
        bmesh.ops.delete(half,geom=[f for f in half.faces if f.calc_center_median().z<K['crotch']-.005 and tree_.find(f.calc_center_median())[2]<.012],context='FACES'); bmesh.ops.delete(half,geom=[v for v in half.verts if not v.link_faces],context='VERTS'); half.normal_update()
    keep=set(half.verts); close_holes(half,lambda ring:not inner(ring))
    for v in half.verts:
        if v not in keep: v.co.x=min(v.co.x,-4e-4)
        if v.co.x==0 and v.co.z<K['crotch']: v.co.x=-4e-4
    twin=half.copy()
    for v in twin.verts: v.co.x*=-1
    bmesh.ops.reverse_faces(twin,faces=twin.faces[:])
    cut(twin,(0,0,hand[1]+gap),(0,0,1)); only(twin,lambda f,c:not (c.x>hand[0] and c.z<hand[1]+gap))
    out=bmesh.new(); t=bpy.data.meshes.new('t')
    for b in (half,twin): b.to_mesh(t); out.from_mesh(t); b.free()
    bmesh.ops.remove_doubles(out,verts=[v for v in out.verts if abs(v.co.x)<1e-5],dist=1e-5)
    rim=lambda z:lambda ring:all(abs(v.co.z-z)<1e-4 for v in ring)
    close_holes(out,lambda ring:rim(zn)(ring) or rim(hand[1]+gap)(ring))
    rest.to_mesh(t); out.from_mesh(t); rest.free(); src=[f for f in bm.faces]; uvl=out.loops.layers.uv[0]; O=lay(out); sl=bm.loops.layers.uv[0]
    # neck: same vertices on the right, so weld; the mirrored left moves onto the original rim, fading out below
    ring=lambda v:abs(v.co.z-zn)<1e-5 and abs(v.co.x)<.12
    up=[e for e in out.edges if e.is_boundary and all(ring(v) for v in e.verts) and e.link_faces[0].calc_center_median().z>zn]; top={v for e in up for v in e.verts}
    down=[e for e in out.edges if all(ring(v) and v not in top for v in e.verts) and any(any(v.co.z<zn-1e-5 for v in f.verts) for f in e.link_faces)]
    bmesh.ops.split_edges(out,edges=[e for e in down if len(e.link_faces)>1])       # the patch under the hair must not shade the rim
    low=[v for v in out.verts if ring(v) and v not in top and any(q.co.z<zn-1e-5 for f in v.link_faces for q in f.verts)]; move={}
    for v in low:
        def on(e): a,d=e.verts[0].co,e.verts[1].co-e.verts[0].co; return a+d*min(1,max(0,(v.co-a).dot(d)/max(d.length_squared,1e-12)))
        q=min((on(e) for e in up),key=lambda q:(q-v.co).length_squared)
        if (q-v.co).length<.02: move[v]=q-v.co
    was={v:v.co.copy() for v in move}
    for v in out.verts:
        if v.co.x>0 and zn-.06<v.co.z<zn-1e-5 and abs(v.co.x)<.12 and v not in top and move:
            k=min(was,key=lambda q:(was[q]-v.co).length_squared); t=max(0,1-(was[k]-v.co).length/.05); v.co+=move[k]*t*t*(3-2*t)
    for v,d in move.items(): v.co+=d
    near={v:min(top,key=lambda q:(q.co-v.co).length_squared) for v in move}; near={v:q for v,q in near.items() if (q.co-v.co).length<8e-4}
    print('NECK rim',len(up),'below',len(low),'moved up to',round(max(d.length for d in move.values()),4),'welded',len(near)); bmesh.ops.weld_verts(out,targetmap=near)
    for z,where in ((hand[1],lambda v:v.co.x>hand[0]),):
        e=[e for e in out.edges if e.is_boundary and all(abs(abs(v.co.z-z)-gap)<1e-4 and where(v) for v in e.verts)]
        lo=[q for q in e if q.verts[0].co.z<z]; new=bmesh.ops.bridge_loops(out,edges=e)['faces']; new=bmesh.ops.triangulate(out,faces=new)['faces']
        near=[f for f in src if abs(f.calc_center_median().z-z)<.03 and part_(f,L)!=hair]
        uv_from(new,near,uvl,sl)
        print('BRIDGE at',z,'edges below',len(lo),'above',len(e)-len(lo),'faces',len(new))
    was={v:round(v[O]) for v in out.verts}                 # a cut across a border gives in-between numbers
    for v in out.verts: q=[was[v]]+[was[e.other_vert(v)] for e in v.link_edges]; v[O]=float(max(q,key=q.count))
    bm.free(); print('MIRRORED faces',len(out.faces),'open edges',sum(e.is_boundary for e in out.edges)); return out
if 'SEEDS' in M:
    # Parts of a fused surface: grow each from its seed boxes over the faces. Going through a crease is expensive, so
    # they meet where one thing touches another. The part of every vertex is kept as attribute _part, for 3_morphs.py.
    me=o.data; bm=bmesh.new(); bm.from_mesh(me); bmesh.ops.remove_doubles(bm,verts=bm.verts,dist=1e-6); bm.faces.ensure_lookup_table(); bm.normal_update()
    C=np.array([f.calc_center_median()[:] for f in bm.faces]); names=list(M['SEEDS']); part=np.full(len(C),-1); cost=np.full(len(C),np.inf); heap=[]
    uvl=bm.loops.layers.uv[0]; px=np.empty(2048*2048*4,np.float32); img.pixels.foreach_get(px); px=px.reshape(2048,2048,4)[:,:,:3]
    col=np.array([np.mean([px[min(int(l[uvl].uv.y*2048),2047),min(int(l[uvl].uv.x*2048),2047)] for l in f.loops],0) for f in bm.faces])
    from mathutils.bvhtree import BVHTree                    # off: how far a face lies from her mirrored right side, so what only the left has stands out
    vs=[(-v.co.x,v.co.y,v.co.z) for v in bm.verts]; bm.verts.index_update(); tree=BVHTree.FromPolygons(vs,[[v.index for v in f.verts] for f in bm.faces if C[f.index][0]<.02])
    off=np.array([tree.find_nearest(c.tolist())[3] for c in C])
    for i,k in enumerate(names):
        for b in M['SEEDS'][k]:
            m=np.all([(C[:,a]>b[2*a])&(C[:,a]<b[2*a+1]) for a in range(3)],0)
            if len(b)>6: m&=b[6](*col.T,off)
            print('SEED',k,m.sum())
            for j in np.where(m)[0]: part[j]=i; cost[j]=0; heapq.heappush(heap,(0.,int(j)))
    done=np.zeros(len(C),bool)
    while heap:
        c,j=heapq.heappop(heap)
        if done[j]: continue
        done[j]=True; f=bm.faces[j]
        for e in f.edges:
            for g in e.link_faces:
                if done[g.index]: continue
                t=C[g.index]-C[j]; l=np.linalg.norm(t)+1e-9; bend=max(0.,float(np.dot(t/l,f.normal[:]))-float(np.dot(t/l,g.normal[:])))   # >0 in a crease
                q=c+l*(1+M.get('CREASE',60)*bend**2)+M.get('COLOUR',.05)*float(np.abs(col[g.index]-col[j]).max())
                if q<cost[g.index]: cost[g.index]=q; part[g.index]=part[j]; heapq.heappush(heap,(q,g.index))
    for _ in range(3):                                     # straighten the borders
        part=np.array([max(q,key=q.count) for q in ([part[j]]+[part[g.index] for e in f.edges for g in e.link_faces if g is not f] for j,f in enumerate(bm.faces))])
    print('PARTS',{k:int((part==i).sum()) for i,k in enumerate(names)})
    drop=[f for j,f in enumerate(bm.faces) if part[j]>=0 and names[part[j]] in M.get('DROP',())]; layer=bm.verts.layers.float.new('_part')
    for v in bm.verts:
        q=[part[f.index] for f in v.link_faces if f not in drop]; v[layer]=float(max(q,key=q.count)) if q else 0.
    if drop:
        bmesh.ops.delete(bm,geom=list(set(drop)),context='FACES')
        left={v for v in bm.verts}; small=[]                  # crumbs that hung on what was removed
        while left:
            q=[left.pop()]; s=set(q)
            while q:
                for e in q.pop().link_edges:
                    for v in e.verts:
                        if v not in s: s.add(v); q.append(v)
            left-=s
            if len(s)<300: small+=s
        bmesh.ops.delete(bm,geom=small,context='VERTS'); print('DROPPED faces',len(drop),'crumbs',len(small))
        close_holes(bm)
    if 'MIRROR' in M: bm=mirrored(bm)
    bm.to_mesh(me); bm.free(); me.update()
co=np.empty(len(o.data.vertices)*3); o.data.vertices.foreach_get('co',co); co=co.reshape(-1,3)
print('BBOX',co.min(0),co.max(0),len(co)); np.save(sys.argv[2].replace('.glb','_co.npy'),co)
# connected components
n=len(co); e=np.empty(len(o.data.edges)*2,int); o.data.edges.foreach_get('vertices',e); e=e.reshape(-1,2)
lab=np.arange(n)
while True:
    mn=np.minimum(lab[e[:,0]],lab[e[:,1]]); new=lab.copy(); np.minimum.at(new,e[:,0],mn); np.minimum.at(new,e[:,1],mn); new=new[new]
    if (new==lab).all(): break
    lab=new
u,c=np.unique(lab,return_counts=True); idx=np.argsort(-c)
print('ISLANDS',len(u))
for i in idx[:12]:
    p=co[lab==u[i]]; print('ISL',c[i],p.min(0).round(3),p.max(0).round(3))
np.save(sys.argv[2].replace('.glb','_lab.npy'),lab)
bpy.ops.export_scene.gltf(filepath=sys.argv[2],export_format='GLB',export_attributes=True)
