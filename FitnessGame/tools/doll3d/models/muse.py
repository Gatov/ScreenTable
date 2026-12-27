# Muse: hands on hips, white shirt, green skirt, bare lower legs. The reference body: maps use her heights as they are.
import numpy as np
HEIGHTS = ([-1, 1], [-1, 1])                           # model height -> reference height, for the maps
# centre line of each leg, then of the torso as a flat pair: z, right x, right y, left x, left y
AXIS = [(z, -x, y, x, y) for z, x, y in [
    (-.95, .05, .02), (-.80, .055, .03), (-.50, .085, .03), (-.34, .080, .01), (-.15, .085, -.01), (.10, .085, -.005),
    (.20, .065, -.02), (.30, .045, -.045), (.40, .050, -.05), (.48, .065, -.02), (.56, .080, .02), (.62, .030, .03), (.70, .030, .03)]]
def classify(X, Y, Z, R, G, B, mx, sat):
    cloth = G > R * 1.15                               # skirt and shoes
    brown = (R > G * 1.2) & (mx < .75) & (sat > .3)
    hair = (Z > .45) & brown | (Z > .66)
    hand = ~cloth & (Z > .17) & (Z < .345) & (np.abs(X) > .05) & (R > G * 1.03) & (mx > .6) & (sat > .08)
    return hair, hand, cloth
def legs(X, Y, Z, cloth): return np.where((Z < -.23) & (X > 0), 3, np.where(Z < -.23, 4, 0))   # 3 left, 4 right
def torso_only(X, Y, Z): return (Z < .30) | ((Z < .40) & (np.abs(X) < .157))                  # can hold no arm weight
def skirt(Z, cloth): return cloth & (Z > -.3)
def bare(X, Y, Z, cloth): return (Z < -.10) & ~cloth   # legs that show, or sit just inside the hem
BARE_BELOW = -.23; PART = (-.23, -.10)                 # all leg below this; legs fade from one body to two cylinders
SLEEVE_TOP = None                                      # the hand region ends at the cuff
ELBOW = (.85, .5); HAND_BONES_ONLY = True
CALVES_BARE = True
BREAST = dict(at=(.072, -.115, .445), size=(.062, .075, .065), grow=(.066, -.03, .46), mid=0)
WIDE = 1.0                                             # belly spread
BUTT = (0, .11, .03); BELLY = (0, -.13, .13); GLUTE = (0, .11, .14)
HEM = (-.32, -.20, .0); STANCE = .026; SHOES_TOUCH = True
FACE = dict(cheek=(.052, -.055, .690), chin=(0, -.055, .645), mid=0)
INWARD = .7                                            # how much of the growth towards the other leg is held back
GAIN = dict(heavy=1, muscle=1, lean=1, waist=1); LEAN_MAP = None; LEAN_BUST = .40
STRIDE = False  # one foot ahead of the other
