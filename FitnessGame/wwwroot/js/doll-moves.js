// What the doll does besides standing and walking: one entry per exercise, plus eating.
// A move only says where things should be; doll-motion.js blends it over the idle pose and solves arms and legs.
//
// period: seconds per cycle on a light body. facing: degrees she turns, so the move reads well from the front view.
// shift: how far the whole scene then moves to her front (negative) or back, to stay in the picture.
// weights: she holds dumbbells. steps: she walks meanwhile. jolts: points of the cycle where a foot lands.
// pose(p, m, { drink, step }): p is the count of cycles so far, step the point in the walk (0 = left heel lands).
// Fill in m, see blank():
//   hip, feet  offsets in model units (feet: x outward, y up, z forward, pitch = heel up)
//   turn, spine, chest, head  degrees around x (forward), y (to her left), z
//   hands  wrist from the shoulder joint, in arm lengths: outward, up, forward. pole: where the elbow points
const TAU = Math.PI * 2;
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
const smooth = t => (t = clamp(t, 0, 1), t * t * (3 - 2 * t));
const wave = p => (1 - Math.cos(TAU * p)) / 2;                                   // 0 at rest, 1 half way
const hold = (p, a = 0.3, b = 0.7) => smooth(p / a) * (1 - smooth((p - b) / (1 - b)));   // stays at 1 from a to b
const mix = (a, b, t) => a.map((v, i) => v + (b[i] - v) * t);

const SIDES = ["Left", "Right"];
const HANG = [0.2, -0.95, 0.12];

export const blank = () => ({
    hip: [0, 0, 0], turn: [0, 0, 0], spine: [0, 0, 0], chest: [0, 0, 0], head: [0, 0, 0],
    feet: { Left: { x: 0, y: 0, z: 0, pitch: 0 }, Right: { x: 0, y: 0, z: 0, pitch: 0 } },
    hands: {},      // a side left out keeps its idle arm
    bite: null,     // how close the right hand is to the mouth, 0..1
    food: 1,        // how much of the food is left
});
/** Same for both hands. */
const both = (m, at, pole) => { for (const s of SIDES) m.hands[s] = { at, pole }; };
/** Two mirrored halves per cycle: her side (1 left, -1 right) and the point within the half. */
const sides = p => [p % 1 < 0.5 ? 1 : -1, (p % 1) * 2 % 1];

export const MOVES = {
    hike: {
        period: 2, facing: 15, steps: true,
        pose(p, m, { step }) {
            const lead = Math.cos(TAU * step);
            m.turn[0] = 5; m.spine[0] = 3; m.head[0] = -5;
            SIDES.forEach((side, i) => { m.hands[side] = { at: [0.1, -0.76, 0.22 + (i ? 0.26 : -0.26) * lead], pole: [0.15, -0.6, -1] }; });
        },
    },
    cardio: {   // jogging on the spot
        period: 0.72, facing: 20, jolts: [0, 0.5],
        pose(p, m) {
            const s = Math.sin(TAU * p), up = 0.03 * Math.max(0, Math.abs(s) - 0.3);
            m.hip[1] = -0.03 + 0.03 * Math.abs(s) + up;
            m.turn = [6, -6 * s, 0]; m.chest[1] = 12 * s; m.head = [-4, -5 * s, 0];
            SIDES.forEach((side, i) => {
                const lift = Math.max(0, i ? -s : s) ** 1.4, swing = i ? s : -s;
                Object.assign(m.feet[side], { y: 0.17 * lift + up, z: 0.05 * lift, pitch: 30 * lift });
                m.hands[side] = { at: [0.02, -0.42 + 0.16 * swing, 0.38 + 0.3 * swing], pole: [0.2, -0.6, -1] };
            });
        },
    },
    yoga: {   // the airplane: balancing on one leg
        period: 9, facing: 68,
        pose(p, m) {
            const [s, u] = sides(p), e = hold(u, 0.35, 0.7), sway = Math.sin(TAU * p * 5) * e;
            m.hip = [s * 0.075 * e, -0.02 * e, -0.05 * e];
            m.turn = [38 * e, 0, 1.2 * sway]; m.chest[0] = -8 * e; m.head[0] = -22 * e;
            const foot = m.feet[s > 0 ? "Right" : "Left"];
            foot.y = 0.3 * e; foot.z = -0.44 * e; foot.x = -0.03 * e; foot.pitch = 60 * e;
            both(m, mix(HANG, [0.9, 0.02 + 0.03 * sway, -0.3], e), [0.1, -0.5, -1]);
        },
    },
    chest: {   // dumbbell press, straight ahead
        period: 2.4, facing: 38, shift: -0.08, weights: true,
        pose(p, m) {
            const e = wave(p);
            m.turn[0] = -2 + 3 * e; m.chest[0] = -4 + 3 * e;
            both(m, mix([0.42, -0.2, 0.52], [-0.12, -0.02, 0.96], e), [1, -0.45, -0.2]);
        },
    },
    back: {   // bent-over row
        period: 2.2, facing: 52, shift: -0.08, weights: true,
        pose(p, m) {
            const e = wave(p);
            m.hip = [0, -0.05, -0.1]; m.turn[0] = 34 - 3 * e; m.spine[0] = 7; m.chest[0] = 4 - 5 * e; m.head[0] = -28;
            both(m, mix([0.12, -0.95, 0.16], [0.42, -0.42, 0.02], e), [0.45, 0.5, -1]);
        },
    },
    arms: {   // curls, one arm after the other
        period: 2.8, facing: 25, weights: true,
        pose(p, m) {
            SIDES.forEach((side, i) => {
                const e = hold((p + i / 2) % 1, 0.35, 0.42);
                m.hands[side] = { at: mix([0.24, -0.94, 0.14], [0.22, -0.2, 0.44], Math.sin(e * Math.PI / 2)), pole: [0.35, -1, -0.45] };
                m.turn[2] += (i ? -1 : 1) * 1.2 * e;
            });
        },
    },
    abs: {   // standing crunch, elbow to the opposite knee
        period: 2.6, facing: 25,
        pose(p, m) {
            const [s, u] = sides(p), e = wave(u), foot = m.feet[s > 0 ? "Left" : "Right"];
            m.hip = [-s * 0.07 * e, -0.01 * e, 0];
            m.turn[2] = -s * 2 * e; m.spine = [12 * e, s * 8 * e, 0]; m.chest = [10 * e, s * 14 * e, 0]; m.head = [2 * e, -s * 8 * e, 0];
            foot.y = 0.3 * e; foot.z = 0.1 * e; foot.pitch = 20 * e;
            both(m, [0.04, -0.12, 0.48], [0.3, -1, 0.1]);
        },
    },
    legs: {   // squat
        period: 2.6, facing: 42, shift: -0.12,
        pose(p, m) {
            const e = wave(p);
            m.hip = [0, -0.21 * e, -0.13 * e]; m.turn[0] = 26 * e; m.spine[0] = 4 * e; m.chest[0] = -5 * e; m.head[0] = -18 * e;
            for (const s of SIDES) m.feet[s].x = 0.025;
            both(m, mix(HANG, [-0.06, -0.12, 0.9], e), [0.7, -0.8, 0]);
        },
    },
    glutes: {   // standing kickback
        period: 3, facing: 60, shift: -0.03,
        pose(p, m) {
            const [s, u] = sides(p), e = wave(u), foot = m.feet[s > 0 ? "Left" : "Right"];
            m.hip = [-s * 0.07 * Math.sqrt(e), -0.03, -0.03]; m.turn[0] = 14 + 10 * e; m.spine[0] = 3; m.chest[0] = -4; m.head[0] = -12 - 6 * e;
            foot.y = 0.16 * e; foot.z = -0.36 * e; foot.pitch = 45 * e;
            both(m, [0.0, -0.3, 0.5], [1, -0.7, 0]);
        },
    },
    eat: {   // three bites
        period: 1.7, facing: 20,
        pose(p, m, { drink }) {
            const u = p % 1, near = hold(clamp((u - 0.05) / 0.8, 0, 1), 0.42, 0.58), n = Math.floor(p) % 3, bitten = n + (u > 0.45 ? 1 : 0);
            m.bite = near;
            m.food = drink ? 1 : [1, 0.82, 0.62, 0][bitten];
            m.head[0] = drink ? -11 * near : 5 * near + (near < 0.3 ? 1.1 * Math.sin(TAU * p * 3.6) : 0);
            m.chest[0] = drink ? -2 * near : 2 * near;
        },
    },
};
