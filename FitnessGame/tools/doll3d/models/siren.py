# Siren: short silver dress with a bare back, bob, wide uneven stance (her left foot is further back), arms well away from the body.
import numpy as np
SEEDS = {
    'hair': [(-.2, .2, -.2, .3, .74, .96), (-.06, .06, .10, .2, .70, .96)],
    'body': [(-.12, .12, -.3, .3, -.03, .34), (-.4, .4, -.3, .3, -.95, -.05), (-.19, .16, -.25, -.08, .36, .50), (-.12, .12, .07, .2, .34, .60)],
    'arm': [(-.6, -.28, -.1, .2, .0, .24), (.28, .6, -.1, .2, .0, .24), (-.32, -.24, .06, .13, .24, .36), (.22, .32, .01, .09, .24, .38), (-.27, -.21, .05, .13, .40, .50), (.19, .26, .02, .10, .40, .50)],
}
HEIGHTS = ([-.95, -.82, -.47, -.35, -.17, .02, .08, .19, .32, .36, .45, .51, .57, .62, .66, .71, .80, .95],
           [-.95, -.80, -.50, -.335, -.17, .02, .08, .19, .31, .37, .445, .50, .56, .61, .645, .69, .80, .95])
AXIS = [                                               # right x, y, left x, y
    (-.95, -.360, .010, .297, .070), (-.84, -.320, .050, .285, .120), (-.72, -.307, .048, .275, .103), (-.60, -.277, .053, .258, .100),
    (-.48, -.240, .058, .234, .098), (-.36, -.187, .028, .200, .065), (-.30, -.163, .016, .176, .047), (-.18, -.135, .018, .158, .032),
    (-.06, -.120, .030, .152, .035), (.04, -.100, .045, .135, .045), (.12, -.090, .045, .125, .045), (.22, -.080, .020, .100, .020),
    (.32, -.060, -.01, .065, -.01), (.44, -.080, -.02, .080, -.02), (.54, -.100, .020, .090, .020), (.62, -.060, .045, .050, .045), (.70, -.030, .040, .010, .040)]
SLEEVE_TOP = .48; SLEEVE_X = .13                       # armpit height: above it, arm and torso are joined and stay so
NECK = (-.012, .05, .08, .665, .725)                    # x, y, radius, and the heights between which it starts to turn with the head
def classify(X, Y, Z, R, G, B, mx, sat, lo, hi, part):   # part: numbered in the order of SEEDS
    neck = (np.hypot(X - NECK[0], Y - NECK[1]) < NECK[2]) & (Z < .73) & (mx > .45)
    hair = ((Z > .72) | (part == 0) & (mx < .45) | (part == 0) & (Z > .70)) & ~neck
    hand = (part == 2) & (Z < SLEEVE_TOP)
    return hair, hand, (sat < .17) & (Z > -.045) & (Z < .36) & ~hand
def legs(X, Y, Z, cloth): return np.where((Z < -.01) & ~cloth, np.where(X > .015, 3, 4), 0)   # 3 left, 4 right
def torso_only(X, Y, Z): return (Z < SLEEVE_TOP) | ((Z < .54) & (np.abs(X) < .13))
def skirt(Z, cloth): return cloth & (Z < .30)
def bare(X, Y, Z, cloth): return (Z < -.01) & ~cloth
BARE_BELOW = -.045; PART = (-.06, .03)
ELBOW = None; HAND_BONES_ONLY = False
CALVES_BARE = True
BREAST = dict(at=(.115, -.130, .455), size=(.075, .085, .075), grow=(.095, -.03, .46), mid=-.015)
WIDE = 1.25
BUTT = (0, .150, .10); BELLY = (0, -.12, .17); GLUTE = (0, .14, .18)
HEM = (-.045, .015, .16); STANCE = .008; SHOES_TOUCH = False
FACE = dict(cheek=(.045, -.050, .775), chin=(-.015, -.055, .715), mid=-.012)
INWARD = 1
GAIN = dict(heavy=.8, muscle=1, lean=1.35, waist=.9); LEAN_MAP = None; LEAN_BUST = .55   # curvy to begin with
SKIN_CONTACT = True  # bare arms against bare skin
STRIDE = True   # one foot further back: the checks compare left and right only above the knee
LEGS_TOUCH = False; TUCK = None; CLEAN = None; HEM_BLEND = None
STRANDS = 9  # height above which shirt slivers between hair strands may carry arm weight; 9: none
