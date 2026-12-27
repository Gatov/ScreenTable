# Kitty: t-shirt and jeans, arms hanging free, legs apart, built from separate parts. The body to use for exercises.
import numpy as np
HEIGHTS = ([-.95, -.80, -.58, -.42, -.25, .0, .06, .15, .24, .29, .36, .41, .46, .50, .56, .64, .80, .95],
           [-.95, -.80, -.50, -.335, -.17, .02, .08, .19, .31, .37, .445, .50, .56, .61, .645, .69, .80, .95])
AXIS = [(z, -x, y, x, y) for z, x, y in [
    (-.95, .10, -.02), (-.80, .092, .025), (-.58, .125, .02), (-.42, .10, -.015), (-.22, .115, -.03), (.0, .115, -.02), (.10, .10, -.025),
    (.16, .08, -.04), (.26, .06, -.035), (.36, .07, -.03), (.44, .09, .0), (.50, .03, .02), (.70, .03, .02)]]
def classify(X, Y, Z, R, G, B, mx, sat, lo, hi):
    hair = lo[:, 2] > .30                              # head, hair and headphones: one rigid piece
    hand = (hi[:, 2] < .42) & (lo[:, 2] > -.20)        # whole arms, tucked into the sleeves
    return hair, hand, np.zeros(len(X), bool)          # no skirt
def legs(X, Y, Z, cloth): return np.where(Z < -.078, np.where(X > 0, 3, 4), 0)
def torso_only(X, Y, Z): return (Z < .33) | (np.abs(X) < .13)
def skirt(Z, cloth): return cloth
def bare(X, Y, Z, cloth): return Z < -.05
BARE_BELOW = -.078; PART = (-.12, -.02)             # the crotch is at -.07
SLEEVE_TOP = None; SLEEVE_X = 0
ELBOW = None; HAND_BONES_ONLY = False
CALVES_BARE = True
BREAST = dict(at=(.085, -.11, .36), size=(.060, .070, .060), grow=(.078, -.03, .37), mid=0)
WIDE = 1.15
BUTT = (0, .11, .03); BELLY = (0, -.15, .13); GLUTE = (0, .11, .11)
HEM = (-3, -2.9, -2.8); STANCE = .020; SHOES_TOUCH = False
FACE = dict(cheek=(.060, -.10, .640), chin=(0, -.09, .565), mid=0)
INWARD = 1
GAIN = dict(heavy=.9, muscle=1, lean=1.7, waist=.9); LEAN_MAP = None; LEAN_BUST = .55
STRIDE = False  # feet side by side
LEGS_TOUCH = True                                      # inner thighs press together: tell them apart by surface, not by x
TUCK = ([.28, .36], [1, .35])                          # the arm grows less where it sits inside the sleeve
CLEAN = None; HEM_BLEND = None
STRANDS = 9  # height above which shirt slivers between hair strands may carry arm weight; 9: none
