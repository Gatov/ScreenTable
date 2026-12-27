# Meshy OBJ -> GLB: scale to 1.9 units tall, bind texture (2048), decimate to 80k triangles. Usage: convert.py model.obj out.glb texture.png
import bpy, sys, numpy as np, glob, os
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
z=[v.co.z for v in o.data.vertices]; k=1.9/(max(z)-min(z))
if abs(k-1)>.1: o.scale=(k,)*3; bpy.ops.object.transform_apply(scale=True); print('SCALED by',round(k,3))
tris=sum(len(p.vertices)-2 for p in o.data.polygons)
if tris>80000:
    dm=o.modifiers.new('D','DECIMATE'); dm.ratio=80000/tris; dm.use_symmetry=False
    bpy.ops.object.modifier_apply(modifier='D')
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
bpy.ops.export_scene.gltf(filepath=sys.argv[2],export_format='GLB')
