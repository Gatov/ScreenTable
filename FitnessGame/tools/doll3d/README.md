# 3D doll pipeline

Builds `wwwroot/assets/Muse.glb` (skeleton + six blend shapes) from a Meshy OBJ export.
Needs Python 3.13 with `bpy==5.2.3 numpy pillow`, and the rig script from the
`GameExperiments/body_editor_test/scripts` folder (`RIG` below). Use absolute paths:
Blender resolves relative output paths against the drive root.

```
python -I 1_convert.py model.obj W/muse.glb texture.png     # also copy muse_hints.json to W/
python -I RIG/build_rig.py RIG W/muse.glb W/rigged.blend    # skeleton and skin weights
python -I 3_morphs.py W/rigged.blend W/doll                 # weight cleanup, blend shapes, doll.glb
python -I checks.py W/doll.npz ../../wwwroot/assets/Alice.data.json
```

- `muse_hints.json` holds hand-placed joints; the automatic detection cannot handle hands on hips.
- `3_morphs.py` finds hair, hands and skirt by texture colour. Those rules are specific to this model.
- Influence 1 equals the raster slider's 0.10. Positive always means larger.
- The skirt has no surface under the hands, so lifting an arm off the hip shows a hole.
