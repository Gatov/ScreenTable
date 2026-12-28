# Muscle upkeep and fat/muscle per body part: design

## Intent
Make the body in the fitness game react more like a real one. A big muscle needs
regular work just to stay. The balance of fat and muscle in each part decides
its form and how much it moves, not one number for the whole body.

## Goals
- Every muscle has an upkeep: minutes a day that hold it. More muscle, more upkeep.
- Holding costs a third of building. Between the two, a muscle stays as it is.
- The upkeep is visible next to each muscle.
- Bust and butt sag when they are large and soft, and lift when trained.
- Breasts, belly, butt and thighs jiggle by their own fat and muscle.

## Non-goals
- Jiggle for arms and calves. They have no soft bones; they only change size.
- Skin stretch, age, or sag that stays after losing weight.
- Upkeep for strength, endurance and flexibility.

## Constraints
- The starting body must look exactly as it does now, so both new shapes are 0 there.
- Clothes are part of the mesh. The new shapes must not tear or fold them.
- `checks.py` and `motion_checks.mjs` must pass for both dolls.

## Approaches
- **A. New blend shapes for sag (chosen).** The form really changes. Both GLBs
  have to be rebuilt.
- **B. Move the existing soft bones down.** No rebuild, but the part slides
  down instead of changing form.

## Design

### Upkeep (`GameEngine`)
- Building curve as today: `10 + 90 * (1 - exp(-minutes / 40))`, scaled by energy and protein.
- Holding curve: the same with three times the minutes.
- Tone below the building level grows towards it. Tone above the holding level
  shrinks towards it, faster the further it is above. In between it does not change.
- Upkeep of tone 25 / 50 / 75 / 90 at normal protein: about 2 / 8 / 17 / 29 minutes.

### Fat and muscle per part (`MorphDrive`)
- `muscle = tone / 100`
- `fat = (body fat - 4) / 46 + 0.5 * fat the food sent there`, 0 to 1.5
- `softness = fat / (fat + muscle)`
- `size = fat + 0.3 * muscle`, at most 1. Muscle counts for less because it is dense.
  With equal weights `softness * size` would be fat alone and muscle would not matter.
- Sag: how far softness is above or below that of the starting body, times size.
  So the starting body has 0, and a small soft part barely sags.
- Jiggle: `softness * size`. Trained muscle also makes the part stiffer.
- Chest training adds twice as much to bust size as before.

| Part | Muscle | Food region | Sag shape | Jiggle |
|---|---|---|---|---|
| Breasts | Chest | Bust | `breastSag` | yes |
| Belly | Abs | Belly | no | yes |
| Butt | Glutes | Butt | `buttSag` | yes |
| Thighs | Legs | Thighs | no | yes |

Real breasts hold no muscle; the chest muscle lies under them and lifts only a
little. The game exaggerates this on purpose, like the food rumours.

### Shapes (`3_morphs.py`)
- `breastSag`: upper part flattens, the fullest point moves down.
- `buttSag`: the same at the back, with the lower edge hanging over the thigh.
- Range -0.5 (lifted) to 1.

## Builder's calls
- The rigged sources are kept in `tools/doll3d/rigged/`. They existed only in a temp folder.
- The muscle bars turn the upkeep red when the plan gives less than it.

## Verification
- Simulation: 51 min builds chest to about 75, 17 min then holds it, 5 min lets it shrink.
- Both check scripts pass for both dolls.
- Renders from front and side: start, untrained heavy, strong heavy.
- The game runs in a browser without console errors.
