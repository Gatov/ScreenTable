# Renders: sheet.py <rig scripts dir> doll.blend outdir 'base@front,hips=1@side,all=-1@front,pose@front,weights@back'
import bpy, sys, math
from mathutils import Vector, Euler
S,BLEND,OUT,JOBS=sys.argv[1:5]; sys.path.insert(0,S)
from render_util import setup_scene, render_view
bpy.ops.wm.open_mainfile(filepath=BLEND)
sc=bpy.context.scene; body=bpy.data.objects['Body']; kb=body.data.shape_keys.key_blocks; pb=bpy.data.objects['Skeleton'].pose.bones
cam=setup_scene(res=(330,640),samples=8); sc.render.threads_mode='FIXED'; sc.render.threads=4
if 'weights' in JOBS:
    import colorsys
    ca=body.data.color_attributes.new('dom','FLOAT_COLOR','POINT'); nm=[g.name for g in body.vertex_groups]
    for v in body.data.vertices:
        c=[0,0,0]
        for g in v.groups:
            q=colorsys.hsv_to_rgb((g.group*.381)%1,.75,.95); c=[a+g.weight*b for a,b in zip(c,q)]
        ca.data[v.index].color=(*c,1)
for job in JOBS.split(','):
    tag,view=job.split('@')
    for k in kb[1:]: k.value=0
    for p in pb: p.rotation_mode='XYZ'; p.matrix_basis.identity()
    mat0=body.data.materials[0]
    if tag=='weights':
        m=bpy.data.materials.new('w'); m.use_nodes=True; nt=m.node_tree; nt.nodes.clear(); a=nt.nodes.new('ShaderNodeVertexColor'); a.layer_name='dom'; e=nt.nodes.new('ShaderNodeEmission'); o=nt.nodes.new('ShaderNodeOutputMaterial'); nt.links.new(a.outputs[0],e.inputs[0]); nt.links.new(e.outputs[0],o.inputs[0]); body.data.materials[0]=m
    elif tag=='pose':
        from mathutils import Matrix
        A=bpy.data.objects['Skeleton']
        def rot(b,ax,deg):
            bpy.context.view_layer.update(); p=pb[b]; h=p.head.copy(); p.matrix=Matrix.Translation(h)@Matrix.Rotation(math.radians(deg),4,ax)@Matrix.Translation(-h)@p.matrix
        rot('Head','Z',25); rot('LeftUpperArm','Y',-45); rot('RightUpperLeg','X',-35); rot('RightLowerLeg','X',60); bpy.context.view_layer.update()
    elif tag!='base':
        for part in tag.split('+'):
            g,v=part.split('=')
            for k in (kb[1:] if g=='all' else [kb[g]]): k.value=float(v)
    render_view(cam,Vector((0,0,0)),1.85,view,f"{OUT}/{tag}@{view}.png"); body.data.materials[0]=mat0
