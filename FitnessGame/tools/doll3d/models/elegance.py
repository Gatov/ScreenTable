# Elegance: long black dress, arms hanging against the hips, mid-step with one shoe behind the other.
# Sleeve and dress share one colour, so arms are cut out by position. Her sculpted build is already curvy:
# she has less to gain than Muse and far more to lose, hence the smaller heavy gain and her own lean map.
import numpy as np
HEIGHTS = ([-.955, -.80, -.48, -.36, -.22, -.02, .05, .14, .24, .29, .37, .46, .53, .58, .635, .69, .80, .95],
           [-.950, -.80, -.50, -.335, -.22, .02, .08, .19, .31, .37, .445, .50, .56, .61, .645, .69, .80, .95])
AXIS = [(-.95, -.010, -.04, .010, .17), (-.80, -.012, -.01, .012, .19), (-.66, -.050, -.01, .045, .14), (-.50, -.075, -.01, .070, .11),
        (-.36, -.075, -.01, .075, .03), (-.15, -.10, .01, .10, .02), (.0, -.13, .02, .13, .025), (.10, -.11, .015, .11, .015),
        (.17, -.07, -.005, .07, -.005), (.24, -.045, -.05, .045, -.05), (.30, -.06, -.05, .06, -.05), (.38, -.07, -.05, .07, -.05),
        (.46, -.08, .0, .08, .0), (.53, -.10, .03, .10, .03), (.59, -.02, .05, .04, .05), (.70, -.01, .05, .05, .05)]
SLEEVE_TOP = .235                                      # above the elbow, sleeve and arm region join without a cut
_crease = ([.0, .03, .06, .09, .12, .15, .18, .21, .24], [.281, .275, .260, .245, .230, .215, .195, .180, .168])
def classify(X, Y, Z, R, G, B, mx, sat):
    dark = mx < .35
    hair = (Z > .51) & (G > B * 1.2) & (R < G * 1.25) & (mx > .5) | (Z > .655)
    cloth = dark & (Z > -.64) & (Z < .62) & ~hair
    x = np.abs(X - .003)
    sleeve = (Z >= -.01) & (Z < SLEEVE_TOP) & (x > np.interp(Z, *_crease))
    hand = sleeve | ~dark & (Z < .02) & (Z > -.20) & (x > .20)
    return hair, hand, cloth & ~hand
def legs(X, Y, Z, cloth):
    ahead = Y - np.interp(Z, [-.90, -.85, -.80, -.75, -.70, -.60], [.072, .080, .092, .080, .060, .055]) + .9 * X * np.clip((Z + .70) / .10, 0, 1)
    return np.where((Z < -.55) & ~cloth, np.where(ahead > 0, 3, 4), 0)
def torso_only(X, Y, Z): return (Z < SLEEVE_TOP) | ((Z < .46) & (np.abs(X) < .15))
def skirt(Z, cloth): return cloth & (Z < SLEEVE_TOP)
def bare(X, Y, Z, cloth): return (Z < -.55) & ~cloth
BARE_BELOW = -.62; PART = (-.62, -.56)
ELBOW = None                                           # elbows hang beside the waist and follow it, not the hips
HAND_BONES_ONLY = False
CALVES_BARE = False
BREAST = dict(at=(.108, -.17, .38), size=(.075, .095, .075), grow=(.10, -.06, .40), mid=.007)
WIDE = 1.3
BUTT = (0, .19, .0); BELLY = (0, -.17, .10); GLUTE = (0, .19, .11)
HEM = (-.70, -.58, -.38)
STANCE = 0; SHOES_TOUCH = False                         # one foot is ahead of the other; stepping sideways tears the fused shoes apart
FACE = dict(cheek=(.048, -.055, .695), chin=(.018, -.050, .640), mid=.018)
INWARD = 1                                             # her legs touch already
GAIN = dict(heavy=.75, muscle=1, lean=1, waist=.8); LEAN_BUST = .60
LEAN_MAP = [(-.90, 0, 0, 0), (-.78, .01, .01, .01), (-.62, .04, .08, .08), (-.48, .07, .15, .18), (-.38, .04, .07, .07), (-.33, .03, .05, .05),
            (-.24, .18, .33, .24), (-.12, .28, .53, .44), (.02, .35, .68, .65), (.08, .40, .64, .75), (.14, .44, .54, .64), (.22, .42, .36, .36),
            (.30, .24, .24, .18), (.40, .14, .18, .14), (.50, .06, .10, .11), (.58, .04, .06, .06), (.68, 0, 0, 0)]
STRIDE = True  # one foot ahead of the other
