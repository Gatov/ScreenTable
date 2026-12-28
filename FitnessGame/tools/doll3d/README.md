# 3D doll pipeline

Builds the bodies in `wwwroot/assets` (skeleton + fourteen blend shapes each) from Meshy OBJ exports.
Needs Python 3.13 with `bpy==5.2.3 numpy pillow`, and the rig script from the
`GameExperiments/body_editor_test/scripts` folder (`RIG` below). Use absolute paths:
Blender resolves relative output paths against the drive root.

```
python -I 1_convert.py model.obj W/kitty.glb texture.png       # also copy models/kitty_hints.json to W/
python -I 1_convert.py model.obj W/gyaru.glb texture.png models/gyaru.py   # with settings, for models that have SEEDS
python -I RIG/build_rig.py RIG W/kitty.glb W/rigged.blend       # skeleton and skin weights
python -I 3_morphs.py models/kitty.py W/rigged.blend W/doll     # weight cleanup, blend shapes, doll.glb
python -I checks.py W/doll.npz
node motion_checks.mjs [Name]                                   # idle, walk, springs and moves on the shipped models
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
- Eight shapes are single regions, positive means larger. Training and the food rumours drive them.
- `breastSag` and `buttSag` change the form at the same size: 1 hangs, 0 is the form at the start, -0.5 is lifted.
  `MorphDrive.cs` works them out from the fat and muscle of that part.
- `rigged/` keeps the output of the second step for every body, so shapes can be rebuilt from the third.
- Only smooth offsets at the arm borders. Averaging across the uneven mesh ripples flat cloth by 2-3 mm.
- `SEEDS` tells parts of one fused surface apart: each part grows from its boxes and stops at creases. `classify` then gets
  the part number of every vertex, in the order of `SEEDS`.
- `BASE` cuts off a pedestal. `DROP` removes parts, and `MIRROR` rebuilds the left body from the right one, which is how
  Gyaru lost the handbag that was fused to her arm and hip. Her head, hair and left hand stay as they were.
- `SKIN_CONTACT` is for bare arms that touch a bare torso: it closes the armpit with a fold. `NECK` lets a bare neck turn
  with the head instead of parting from it.
- Where a hand was fused to the clothes, `patch()` closes both sides, so arms can leave the body.
- `Belly`, `*Butt` and `*Thigh` are soft bones: they only shift, driven by the springs in `wwwroot/js/doll-motion.js`.

Motion is computed in the browser (`doll-motion.js`), there are no animation clips. Stride, foot width, how low the
arms hang and where the mouth is are set per body in `Models/DollModel.cs`; spring softness per body part is the `SOFT` table,
and how soft each part is at the moment comes from `MorphDrive.cs`.

Exercises and eating are in `doll-moves.js`, one entry each: it says where hips, feet and hands go, and `doll-motion.js`
solves arms and legs. A hand can also say where its thumb points; forearm and wrist roll to it, and whatever she holds
is fixed to the hand (`HOLD` in `doll-motion.js` says where). Food is `Drink`, `Bowl` or neither in `Food.cs`: sipped,
spooned or bitten. Adding an exercise takes an entry there and one in `Models/Exercise.cs` with the same key.
`/doll3d` has a button for every move, and `motion_checks.mjs` checks them all. `Services/Routine.cs` picks what she does.

Pick models in an A-pose with arms off the body and legs apart. A long tight dress or hands on the hips can be built
(`HEM_BLEND`, `CLEAN`, `SLEEVE_TOP`), but they barely move.
