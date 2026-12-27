# 3D doll pipeline

Builds the bodies in `wwwroot/assets` (skeleton + twelve blend shapes each) from Meshy OBJ exports.
Needs Python 3.13 with `bpy==5.2.3 numpy pillow`, and the rig script from the
`GameExperiments/body_editor_test/scripts` folder (`RIG` below). Use absolute paths:
Blender resolves relative output paths against the drive root.

```
python -I 1_convert.py model.obj W/kitty.glb texture.png       # also copy models/kitty_hints.json to W/
python -I RIG/build_rig.py RIG W/kitty.glb W/rigged.blend       # skeleton and skin weights
python -I 3_morphs.py models/kitty.py W/rigged.blend W/doll     # weight cleanup, blend shapes, doll.glb
python -I checks.py W/doll.npz
node motion_checks.mjs [Name]                                   # idle, walk and springs on the shipped models
```

To add a body: write `models/<name>_hints.json` and `models/<name>.py`, run the steps above, copy `doll.glb` to
`wwwroot/assets/<Name>.glb` and list it in `Models/DollModel.cs`.

- `models/<name>_hints.json` holds hand-placed joints; the automatic detection cannot handle hands on hips.
- `models/<name>.py` holds everything specific to one body: how to find hair, hands and clothes, the leg and torso
  centre lines, and how much it gains. `HEIGHTS` maps its heights to those of
  the reference body (the first model, since removed), where the shared maps are defined.
- A body that starts out curvy needs a smaller heavy `GAIN` and a larger lean one. `LEAN_MAP` replaces the lean map.
- `heavy1`, `heavy`, `lean` and `muscle` are whole-body maps: the `MAPS` and `ARMS` tables give thickness by
  height and direction. Tune looks there. `heavy1` is the first stage (about 35% body fat), `heavy` the full 50%.
- The other eight shapes are single regions, positive means larger. Training and the food rumours drive them.
- Only smooth offsets at the arm borders. Averaging across the uneven mesh ripples flat cloth by 2-3 mm.
- Where a hand was fused to the clothes, `patch()` closes both sides, so arms can leave the body.
- `Belly`, `*Butt` and `*Thigh` are soft bones: they only shift, driven by the springs in `wwwroot/js/doll-motion.js`.

Motion is computed in the browser (`doll-motion.js`), there are no animation clips. Stride, foot width and how low the
arms hang are set per body in `Models/DollModel.cs`; spring softness per body part is the `SOFT` table.

Pick models in an A-pose with arms off the body and legs apart. A long tight dress or hands on the hips can be built
(`HEM_BLEND`, `CLEAN`, `SLEEVE_TOP`), but they barely move.
