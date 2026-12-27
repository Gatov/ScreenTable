# 3D doll pipeline

Builds the bodies in `wwwroot/assets` (skeleton + ten blend shapes each) from Meshy OBJ exports.
Needs Python 3.13 with `bpy==5.2.3 numpy pillow`, and the rig script from the
`GameExperiments/body_editor_test/scripts` folder (`RIG` below). Use absolute paths:
Blender resolves relative output paths against the drive root.

```
python -I 1_convert.py model.obj W/muse.glb texture.png        # also copy models/muse_hints.json to W/
python -I RIG/build_rig.py RIG W/muse.glb W/rigged.blend       # skeleton and skin weights
python -I 3_morphs.py models/muse.py W/rigged.blend W/doll     # weight cleanup, blend shapes, doll.glb
python -I checks.py W/doll.npz
```

To add a body: write `models/<name>_hints.json` and `models/<name>.py`, run the steps above, copy `doll.glb` to
`wwwroot/assets/<Name>.glb` and list it in `Models/DollModel.cs`.

- `models/<name>_hints.json` holds hand-placed joints; the automatic detection cannot handle hands on hips.
- `models/<name>.py` holds everything specific to one body: how to find hair, hands and clothes, the leg and torso
  centre lines, and how much it gains. `HEIGHTS` maps its heights to Muse's, where the shared maps are defined.
- A body that starts out curvy needs a smaller `GAIN` and its own `LEAN_MAP`, as in `elegance.py`.
- `heavy1`, `heavy`, `lean` and `muscle` are whole-body maps: the `MAPS` and `ARMS` tables give thickness by
  height and direction. Tune looks there. `heavy1` is the first stage (about 35% body fat), `heavy` the full 50%.
- The other six shapes are single regions, positive means larger.
- Only smooth offsets at the arm borders. Averaging across the uneven mesh ripples flat cloth by 2-3 mm.
- The clothes have no surface under the hands, so lifting an arm off the hip shows a hole.
