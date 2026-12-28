# Body Composition Implementation Plan

**Goal:** Muscle upkeep, and form and jiggle driven by fat and muscle per body part.

**Spec:** `docs/superpowers/specs/2026-12-28-body-composition-design.md`

**Architecture:** `GameEngine` owns upkeep. `MorphDrive` turns stats into blend shape
influences plus two spring numbers per part. The browser eases both the same way and
gives the spring numbers to `doll-motion.js`. The two new shapes are built by `3_morphs.py`.

## Global constraints
- Both sag shapes are exactly 0 for the starting body.
- Formulas in `MorphDrive.cs` and `tools/doll3d/checks.py` stay in step.
- All checks pass for Kitty and Noir.

## Review focus
- No protein or no energy: upkeep can become unreachable. Show that, never NaN.
- No fat and no muscle: softness must not divide by zero.
- Fat pushed to its limits by food: influences stay inside -0.5..1.
- Changing dolls while the shape is moving: the new doll takes over all values.
- Result must not depend on the speed of the clock.

## Tasks
- [x] **1. Upkeep** (`Services/GameEngine.cs`). `double HoldMinutes(Muscle)` (infinity when out of
  reach) and `double PlanMinutes(Muscle)`. Test by simulation: 51 min builds chest to about 75;
  17 then holds it; 5 lets it shrink; same result at 1 and 10 days a second.
- [x] **2. Tissue** (`Models/MorphDrive.cs`). Shapes `breastSag`, `buttSag` (-0.5..1), and keys
  `jiggle.<part>`, `firm.<part>` for breast, belly, butt, thighs. Test: start gives 0 sag; at equal
  fat, more tone gives less sag and less jiggle; small and soft stays near 0.
- [x] **3. Shapes** (`tools/doll3d/3_morphs.py`, `checks.py`). Add both shapes, extend the checks,
  rebuild both GLBs, look at renders before copying them to `wwwroot/assets`.
- [x] **4. Springs** (`wwwroot/js/doll-motion.js`, `doll3d.js`, `motion_checks.mjs`). Each spring reads
  its own part. Test: each part moves more with its own fat and less with its own muscle.
- [x] **5. Show upkeep** (`Components/StatBar.razor`, `Pages/Game.razor`, `app.css`) and check the game
  in a browser. Update `tools/doll3d/README.md`.
