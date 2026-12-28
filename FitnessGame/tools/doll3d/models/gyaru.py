# Gyaru: bikini top, denim shorts, long loose hair, arms free. Came with a pedestal and a handbag fused to arm and hip:
# the pedestal is cut off and her left side is rebuilt from her right, which leaves the bag out.
import numpy as np
BASE = -.897
_skin = lambda r, g, b, off: (g < r * .725) & (r > .55) & (off < .006)
_same = lambda r, g, b, off: off < .005                # like on her other side, so neither bag nor loose hair
_lock = lambda r, g, b, off: (off > .012) & (r > .45) & (b < r * .8)
_bag = lambda r, g, b, off: off > .016
SEEDS = {
    'hair': [(-.10, .14, .13, .30, .42, .96), (-.2, .25, -.2, .3, .73, .96), (.04, .2, -.2, -.05, .47, .66, _lock), (.19, .28, .08, .3, .36, .50)],
    'body': [(-.12, .08, -.3, .12, -.95, .36), (-.12, .06, -.3, -.10, .34, .52), (-.19, .14, -.2, .13, .0, .16), (-.10, -.03, .0, .13, .42, .52), (-.12, .05, -.13, .0, .50, .60),
             (.04, .19, -.3, -.05, .36, .54, _skin), (.05, .205, -.2, .2, .0, .34, _same), (.0, .22, -.2, .2, -.3, .04)],
    'arm': [(.29, .6, -.2, .2, -.2, .15), (-.6, -.23, -.2, .2, -.2, .30), (.20, .32, -.05, .06, .13, .40, _same), (.18, .24, -.05, .02, .44, .52), (-.25, -.2, -.05, .06, .30, .44)],
    'bag': [(.13, .30, .03, .22, .04, .34, _bag)],
}
DROP = ('bag',); MIRROR = dict(neck=.655, hand=(.27, .135), crotch=-.03)   # above hand[1] and left of hand[0] the left hand with its bracelets stays
HEIGHTS = ([-.95, -.80, -.50, -.377, -.19, -.01, .06, .17, .30, .35, .435, .50, .55, .595, .63, .665, .80, .95],
           [-.95, -.80, -.50, -.335, -.17, .02, .08, .19, .31, .37, .445, .50, .56, .61, .645, .69, .80, .95])
AXIS = [(z, -x, y, x, y) for z, x, y in [
    (-.95, .062, -.02), (-.80, .065, .045), (-.72, .069, .044), (-.60, .080, .042), (-.50, .091, .042), (-.38, .077, .012), (-.30, .075, .0),
    (-.19, .093, -.008), (-.07, .100, -.012), (.0, .100, .0), (.08, .100, .01), (.16, .085, -.008), (.24, .070, -.045), (.30, .060, -.05),
    (.36, .060, -.055), (.44, .080, -.05), (.52, .090, -.02), (.58, .060, .02), (.66, .020, .02)]]
SLEEVE_TOP = .50; SLEEVE_X = .13                       # armpit height: above it, arm and torso are joined and stay so
NECK = (0, .02, .07, .625, .685)                       # x, y, radius, and the heights between which it starts to turn with the head
def classify(X, Y, Z, R, G, B, mx, sat, lo, hi, part):   # part: numbered in the order of SEEDS
    neck = (np.hypot(X - NECK[0], Y - NECK[1]) < NECK[2]) & (Z < .695)
    return ((part == 0) | (Z > .69)) & ~neck, (part == 2) & (Z < SLEEVE_TOP), np.zeros(len(X), bool)   # no skirt
def legs(X, Y, Z, cloth): return np.where(Z < -.045, np.where(X > 0, 3, 4), 0)
def torso_only(X, Y, Z): return (Z < SLEEVE_TOP) | ((Z < .54) & (np.abs(X) < .13))
def skirt(Z, cloth): return cloth
def bare(X, Y, Z, cloth): return Z < .0
BARE_BELOW = -.045; PART = (-.07, .03)
ELBOW = None; HAND_BONES_ONLY = False
CALVES_BARE = True
BREAST = dict(at=(.095, -.135, .435), size=(.068, .078, .065), grow=(.085, -.04, .44), mid=0)
WIDE = 1.1
BUTT = (0, .115, .06); BELLY = (0, -.145, .19); GLUTE = (0, .11, .13)
HEM = (-3, -2.9, -2.8); STANCE = .015; SHOES_TOUCH = False
FACE = dict(cheek=(.052, -.075, .735), chin=(0, -.085, .672), mid=0)
INWARD = 1
GAIN = dict(heavy=.8, muscle=1, lean=1.4, waist=.9); LEAN_MAP = None; LEAN_BUST = .50
SKIN_CONTACT = True  # bare arms against bare skin
STRIDE = False  # feet side by side
LEGS_TOUCH = True; TUCK = None; CLEAN = None; HEM_BLEND = None
STRANDS = 9  # height above which shirt slivers between hair strands may carry arm weight; 9: none
