# Noir: short black dress, long gloves and boots, wide stance, arms well away from the body. One surface throughout.
import numpy as np
HEIGHTS = ([-.95, -.84, -.54, -.31, -.15, .10, .16, .24, .38, .43, .49, .56, .61, .66, .72, .765, .80, .95],
           [-.95, -.80, -.50, -.335, -.17, .02, .08, .19, .31, .37, .445, .50, .56, .61, .645, .69, .80, .95])
AXIS = [(z, -x, y, x, y) for z, x, y in [
    (-.95, .265, -.02), (-.84, .267, .035), (-.72, .265, .045), (-.60, .240, .05), (-.48, .220, .035), (-.36, .170, .015), (-.30, .155, .005),
    (-.18, .140, -.005), (-.06, .120, -.01), (.04, .115, .0), (.12, .100, .01), (.24, .080, -.025), (.36, .055, -.035), (.48, .080, -.035),
    (.56, .100, .0), (.62, .050, .03), (.70, .020, .04)]]
SLEEVE_TOP = .43; SLEEVE_X = .13                       # armpit height: above it, arm and torso are joined and stay so
_gap = ([-.06, .0, .06, .12, .18, .24, .30, .36, .42], [.27, .255, .24, .235, .215, .195, .155, .145, .137])   # between arm and body
def classify(X, Y, Z, R, G, B, mx, sat, lo, hi):   # lo, hi: bounds of the separate part a vertex belongs to
    hair = (Z > .715) | (Z > .69) & ((np.abs(X) > .085) | (Y > .115))
    hand = (Z > -.06) & (Z < SLEEVE_TOP) & (np.abs(X) > np.interp(Z, *_gap))
    cloth = (mx < .35) & (Z > .01) & (Z < .46) & ~hand
    return hair, hand, cloth
def legs(X, Y, Z, cloth): return np.where((Z < .02) & ~cloth, np.where(X > 0, 3, 4), 0)   # 3 left, 4 right
def torso_only(X, Y, Z): return (Z < SLEEVE_TOP) | ((Z < .52) & (np.abs(X) < .14))
def skirt(Z, cloth): return cloth & (Z < .30)
def bare(X, Y, Z, cloth): return (Z < .03) & ~cloth
BARE_BELOW = -.02; PART = (-.04, .05)
ELBOW = None; HAND_BONES_ONLY = False
CALVES_BARE = True
BREAST = dict(at=(.085, -.11, .49), size=(.062, .070, .060), grow=(.078, -.03, .50), mid=0)
WIDE = 1.0
BUTT = (0, .10, .11); BELLY = (0, -.12, .21); GLUTE = (0, .10, .18)
HEM = (.0, .06, .20); STANCE = .008; SHOES_TOUCH = False
FACE = dict(cheek=(.050, -.06, .752), chin=(0, -.06, .715), mid=0)
INWARD = 1                                             # thighs meet right below the skirt
GAIN = dict(heavy=1, muscle=1.2, lean=.75, waist=1); LEAN_MAP = None; LEAN_BUST = .40   # slim to begin with
STRIDE = False  # feet side by side
LEGS_TOUCH = True; TUCK = None; CLEAN = None; HEM_BLEND = None
STRANDS = 9  # height above which shirt slivers between hair strands may carry arm weight; 9: none
