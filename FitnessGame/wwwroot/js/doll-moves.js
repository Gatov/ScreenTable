// What the doll does besides standing and walking: one entry per exercise, plus eating.
// A move only says where things should be; doll-motion.js blends it over the idle pose and solves arms and legs.
//
// period: seconds per cycle on a light body. facing: degrees she turns, so the move reads well from the front view.
// zoom: below 1 for moves wider than the picture. She is kept in the middle by doll-motion.js.
// weights: she holds dumbbells. steps: she walks meanwhile. jolts: points of the cycle where a foot lands.
// pose(p, m, { drink, bowl, step, drunk }): p is the count of cycles so far, step the point in the walk (0 = left heel lands),
// drunk 0..1. The swaying is added by doll-motion.js; a move only says what else goes wrong.
// Fill in m, see blank():
//   hip, feet  offsets in model units (feet: x outward, y up, z forward, pitch = heel up, yaw = toes out,
//              open = knee out, back = degrees the whole leg swings back without bending)
//   turn, spine, chest, head  degrees around x (forward), y (to her left), z
//   hands  at: wrist from the shoulder joint, in arm lengths: outward, up, forward. pole: where the elbow points.
//          thumb: where the thumb points, which rolls the forearm; left out, the hand just follows the forearm.
//          on: a bone whose axes all three go by, instead of those of the world.
//          brings: what the hand takes to the mouth, a key of HOLD in doll-motion.js; "at" is then the place of its tip,
//          and near how close that is to the lips, 0..1
const TAU = Math.PI * 2, DEG = Math.PI / 180;
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
const smooth = t => (t = clamp(t, 0, 1), t * t * (3 - 2 * t));
const hold = (p, a = 0.3, b = 0.7) => smooth(p / a) * (1 - smooth((p - b) / (1 - b)));   // stays at 1 from a to b
const mix = (a, b, t) => a.map((v, i) => v + (b[i] - v) * t);
/** One repetition: up with some force, a short stop, slowly down again, a breath. late: cycles this part follows behind. */
const rep = (p, late = 0) => { const u = (p - late + 1) % 1; return u < 0.5 ? smooth(u / 0.32) : 1 - smooth((u - 0.44) / 0.46); };

/** -1..1, a different number for every n. */
const odd = n => { const v = Math.sin(n * 127.1 + 3) * 43758.5453; return 2 * (v - Math.floor(v)) - 1; };

const SIDES = ["Left", "Right"];
const HANG = [0.2, -0.95, 0.12], FORWARD = [0, 0.1, 1];

export const blank = () => ({
    hip: [0, 0, 0], turn: [0, 0, 0], spine: [0, 0, 0], chest: [0, 0, 0], head: [0, 0, 0],
    feet: Object.fromEntries(SIDES.map(s => [s, { x: 0, y: 0, z: 0, pitch: 0, yaw: 0, open: 0, back: 0 }])),
    hands: {},      // a side left out keeps its idle arm
    stride: 1,      // length of a step against her usual one
    lift: 0.045,    // how high the feet come while walking
    left: 1,        // size of the food, 0 when it is all gone
    bites: 0,       // how many bites are missing
    miss: 0,        // how far beside the mouth the hand goes, 0..1
});
/** Same for both hands. */
const both = (m, hand) => { for (const s of SIDES) m.hands[s] = hand; };
/** Two mirrored halves per cycle: her side (1 left, -1 right) and the point within the half. */
const sides = p => [p % 1 < 0.5 ? 1 : -1, (p % 1) * 2 % 1];
/** Swings a leg back from the hip without bending it. */
const swingBack = (foot, degrees, leg = 0.84) => {
    foot.back = degrees;
    foot.z = -leg * Math.sin(degrees * DEG);
    foot.y = leg * (1 - Math.cos(degrees * DEG));
};

export const MOVES = {
    hike: {
        period: 2, facing: 28, zoom: 0.88, steps: true,
        pose(p, m, { step }) {
            const lead = Math.cos(TAU * step), push = Math.cos(2 * TAU * (step - 0.1));
            m.stride = 1.2; m.lift = 0.1;
            m.turn[0] = 7 + push; m.spine[0] = 4; m.chest = [1, 5 * lead, 0]; m.head = [-8 - push, -4 * lead, 0];
            SIDES.forEach((side, i) => {
                const swing = i ? lead : -lead;   // against the leg of the same side
                m.hands[side] = { at: [0.1 - 0.06 * swing, -0.6 + 0.16 * Math.max(0, swing), 0.2 + 0.42 * swing], pole: [0.25, -0.5, -1], thumb: [-0.25, 0.6, 0.8] };
            });
        },
    },
    cardio: {   // jogging on the spot
        period: 0.72, facing: 30, zoom: 0.92, jolts: [0, 0.5],
        pose(p, m, { drunk }) {
            const s = Math.sin(TAU * p), up = 0.045 * Math.max(0, Math.abs(s) - 0.3);
            m.hip[1] = -0.045 + 0.04 * Math.abs(s) + up;
            m.turn = [8, -7 * s, 0]; m.spine[1] = 4 * s; m.chest = [2, 13 * s, 0]; m.head = [-7 + 2 * Math.abs(s), -9 * s, 0];
            SIDES.forEach((side, i) => {
                // The heel comes up behind, then the knee comes through
                const u = clamp(((p + i / 2) % 1) * 2, 0, 1), lift = Math.sin(Math.PI * u) ** 1.3, swing = i ? s : -s;
                const n = 2 * Math.floor(p + i / 2) + i, x = drunk * 0.035 * mix([odd(n - 2)], [odd(n)], smooth(u))[0];   // lands somewhere else each time
                Object.assign(m.feet[side], { x: x + 0.02 * drunk, y: 0.25 * lift + up, z: lift * (-0.17 + 0.36 * u), pitch: lift * (75 - 60 * u) });
                m.hands[side] = { at: [0.06 - 0.1 * Math.max(0, swing), -0.38 + 0.2 * swing, 0.3 + 0.36 * swing], pole: [0.25, -0.6, -1], thumb: [-0.35, 0.9, 0.4] };
            });
        },
    },
    dance: {   // step and touch, four bars of four beats, each with other arms. Drunk, it falls apart into a dance of its own
        period: 8.8, facing: 12, zoom: 0.78,
        pose(p, m, { drunk }) {
            const b = p * 16, bar = b / 4, d = smooth(drunk * 1.3), sober = 1 - d;
            const side = Math.cos(TAU * (b - 1.2) / 4), half = Math.sin(TAU * b / 2), dip = Math.cos(TAU * b);   // side: 1 over her right foot
            const low = d * Math.sin(Math.PI * clamp((p % 1 - 0.5) / 0.24, 0, 1)) ** 2;                       // once a round she goes down too far
            m.hip = [-0.055 * side, -0.035 - 0.014 * dip - 0.17 * low, -0.08 * low];
            m.turn = [3 + 20 * low, sober * 7 * half, -(8 + 2 * d) * side];
            m.spine = [2 - 3 * low, 0, 4 * side];
            // Drunk: the upper body goes round, the head follows
            const round = TAU * bar;
            m.chest = [-2 + d * 9 * Math.cos(round) - 8 * low, sober * -9 * half, (3 + 7 * d) * side];
            m.head = [sober * 2.5 * dip + d * (4 + 13 * Math.cos(round - 0.8)) - 10 * low, 6 * side, sober * 4 * side - d * 11 * Math.sin(round - 0.8)];
            SIDES.forEach((s, i) => {
                // Each foot steps out on one beat, stays, and closes three beats later
                const q = b - (i ? 0 : 2), n = Math.floor(q / 4), r = q - 4 * n, out = k => 0.1 + d * 0.035 * odd(2 * k + i), shut = k => -0.015 + d * 0.03 * (1 + odd(2 * k + i + 40));
                const u = clamp((r < 1 ? r : r - 3) / 0.7, 0, 1), air = r < 1 || r >= 3 ? Math.sin(Math.PI * u) ** 2 : 0;
                const x = r < 1 ? mix([shut(n - 1)], [out(n)], smooth(u))[0] : r < 3 ? out(n) : mix([out(n)], [shut(n)], smooth(u))[0];
                Object.assign(m.feet[s], { x, y: (0.045 + 0.04 * d) * air, pitch: 16 * air, yaw: 8, open: 4 + 10 * low });
                const own = i ? side : -side, beat = i ? half : -half;
                const poses = [
                    { at: [0.2, -0.42 + 0.13 * beat, 0.5 + 0.1 * beat], pole: [0.9, -0.7, -0.4], thumb: [-0.4, 0.9, 0.35] },              // pumping
                    { at: [0.32 + 0.12 * own, -0.3 + 0.16 * own, 0.44], pole: [0.8, -0.8, -0.4], thumb: [0, 0.9, 0.4] },                // swinging with the hips
                    { at: [0.12 + 0.16 * own, 0.84, 0.2], pole: [1, 0.1, 0.1], thumb: [-1, 0, 0.2] },                                   // up in the air
                    { at: [0.02, -0.4 + 0.12 * Math.sin(TAU * b + i * Math.PI), 0.7 + 0.1 * Math.cos(TAU * b + i * Math.PI)], pole: [1, -0.35, 0], thumb: [0, 1, 0.2] },   // rolling round each other
                ];
                const c = Math.floor(bar), f = smooth((bar - c - 0.78) / 0.22), from = poses[(c % 4 + 4) % 4], to = poses[((c + 1) % 4 + 4) % 4];
                // Drunk: one arm waves above her, the other dangles; they change over every two bars
                const up = smooth(0.5 + 1.6 * Math.sin(TAU * bar / 4 + (i ? Math.PI : 0)));
                const sloppy = {
                    at: mix([0.42 + 0.14 * Math.sin(round + i), -0.72, 0.3 + 0.2 * Math.cos(round + i)], [0.2 + 0.26 * Math.sin(round * 1.5 + i), 0.82, 0.24], up),
                    pole: mix([0.5, -0.6, -1], [1, 0, 0.1], up), thumb: mix([-0.1, 0.1, 1], [-1, 0, 0.2], up),
                };
                m.hands[s] = Object.fromEntries(["at", "pole", "thumb"].map(k => [k, mix(mix(from[k], to[k], f), sloppy[k], d)]));
            });
        },
    },
    yoga: {   // the airplane: balancing on one leg, everything else in one line
        period: 9, facing: 38, zoom: 0.65,
        pose(p, m, { drunk }) {
            // Drunk: half way she loses her balance, the leg comes down, the arms go round, and she just saves it
            const [s, u] = sides(p), slip = drunk * Math.sin(Math.PI * clamp((u - 0.36) / 0.32, 0, 1)) ** 2, round = TAU * p * 9;
            const e = hold(u, 0.34, 0.68) * (1 - 0.62 * slip), arms = hold(u - 0.02, 0.24, 0.72), sway = (Math.sin(TAU * p * 5) + 0.5 * Math.sin(TAU * p * 8.3)) * e * (1 + 2.5 * drunk);
            m.hip = [s * 0.078 * e, -0.015 * e, -0.03 * e];
            m.turn = [48 * e, 0, 1.2 * sway]; m.spine[0] = -4 * e; m.chest = [-8 * e, 0, -0.8 * sway]; m.head[0] = -26 * e;
            m.chest[2] += 9 * slip * Math.sin(round); m.chest[1] += 8 * slip * Math.cos(round); m.head[2] = -8 * slip * Math.sin(round);
            const foot = m.feet[s > 0 ? "Right" : "Left"], ankle = m.feet[s > 0 ? "Left" : "Right"];
            swingBack(foot, 52 * e); foot.x = -0.04 * e; foot.pitch = 78 * e; foot.y += 0.04 * hold(u, 0.14, 0.86); ankle.open = 3 * sway;
            SIDES.forEach((side, i) => { m.hands[side] = { at: mix(mix(HANG, [0.56, 0.06 + (i ? 0.04 : -0.04) * sway, -0.68], arms), [0.62, 0.1 + 0.42 * Math.sin(round + i * 2.4), 0.42 * Math.cos(round + i * 2.4)], slip), pole: [0.1, -0.4, -1], thumb: mix(FORWARD, [0, 0.1, 1], arms) }; });
        },
    },
    chest: {   // dumbbell press, straight ahead
        period: 2.6, facing: 38, zoom: 0.87, weights: true,
        pose(p, m) {
            const e = rep(p), body = rep(p, 0.04);
            m.hip = [0, -0.012, 0.01 - 0.02 * body]; m.turn[0] = -3 + 5 * body; m.chest[0] = -8 + 9 * body; m.head[0] = 3 - 5 * body;
            both(m, { at: mix([0.5, -0.12, 0.34], [-0.02, 0, 0.98], e), pole: [1, -0.35, -0.3], thumb: [-1, 0, 0.12] });
        },
    },
    back: {   // bent-over row
        period: 2.4, facing: 55, weights: true,
        pose(p, m) {
            const e = rep(p), body = rep(p, 0.05);
            m.hip = [0, -0.08, -0.14]; m.turn[0] = 46 - 5 * body; m.spine[0] = 5; m.chest[0] = 5 - 11 * body; m.head[0] = -30 + 4 * body;
            for (const s of SIDES) Object.assign(m.feet[s], { x: 0.02, open: 5, yaw: 5 });
            both(m, { at: mix([0.06, -0.97, 0.12], [0.26, -0.36, -0.22], e), pole: [0.35, 0.5, -1], thumb: mix([-0.5, 0, 1], [-0.1, 0.1, 1], e) });
        },
    },
    arms: {   // curls, one arm after the other; the palm turns up on the way
        period: 3.2, facing: 25, weights: true,
        pose(p, m) {
            SIDES.forEach((side, i) => {
                const u = (p + i / 2) % 1, e = u < 0.5 ? hold(u * 2, 0.36, 0.48) : 0, t = smooth(e * 1.5), sx = i ? -1 : 1;
                m.hands[side] = { at: [0.2 - 0.02 * e, -0.95 + 0.8 * (1 - Math.cos(e * Math.PI / 2)) + 0.03 * e, 0.1 + 0.42 * Math.sin(e * Math.PI * 0.62)], pole: [0.25, -1, -0.5], thumb: mix([-0.2, 0, 1], [1, 0.1, 0.25], t) };
                m.turn[2] += sx * 1.5 * e; m.chest[0] -= 2.5 * e; m.head[1] += sx * 7 * e; m.head[0] += 4 * e; m.hip[0] -= sx * 0.008 * e;
            });
        },
    },
    abs: {   // standing crunch, elbow to the opposite knee
        period: 2.8, facing: 22, zoom: 0.95,
        pose(p, m) {
            const [s, u] = sides(p), e = rep(u), body = rep(u, 0.03), foot = m.feet[s > 0 ? "Left" : "Right"];
            m.hip = [-s * 0.075 * e, -0.01 * e, 0];
            m.turn = [-3 * e, 0, -s * 2 * e]; m.spine = [17 * body, s * 10 * body, 0]; m.chest = [17 * body, s * 22 * body, 0]; m.head = [6 * body, -s * 10 * body, 0];
            foot.y = 0.4 * e; foot.z = 0.17 * e; foot.x = -0.03 * e; foot.pitch = 15 * e;
            both(m, { on: "Chest", at: mix([0.22, 0.5, 0.08], [0.14, 0.46, 0.2], body), pole: mix([1, 0.05, 0.05], [0.6, -0.6, 1], body), thumb: [0.2, -0.6, -1] });
        },
    },
    legs: {   // squat
        period: 2.9, facing: 42, zoom: 0.80,
        pose(p, m) {
            const u = p % 1, e = smooth(u / 0.45) * (1 - smooth((u - 0.52) / 0.33)), arms = smooth(u / 0.4) * (1 - smooth((u - 0.58) / 0.34));   // slowly down, faster up
            m.hip = [0, -0.3 * e, -0.17 * e]; m.turn[0] = 34 * e; m.spine[0] = 3 * e; m.chest[0] = -9 * e; m.head[0] = -22 * e;
            for (const s of SIDES) Object.assign(m.feet[s], { x: 0.045, yaw: 14, open: 6 + 12 * e });
            both(m, { at: mix(HANG, [-0.08, -0.02, 0.92], arms), pole: [0.7, -0.8, 0], thumb: mix(FORWARD, [-0.3, 1, 0.1], arms) });
        },
    },
    glutes: {   // standing kickback with a straight leg
        period: 3.4, facing: 52, zoom: 0.63,
        pose(p, m) {
            const [s, u] = sides(p), e = rep(u), body = rep(u, 0.03), over = hold(u, 0.2, 0.75), foot = m.feet[s > 0 ? "Left" : "Right"];
            m.hip = [-s * 0.07 * over, -0.02, -0.02]; m.turn[0] = 12 + 16 * body; m.spine[0] = 2; m.chest[0] = -4 - 3 * body; m.head[0] = -10 - 9 * body;
            swingBack(foot, 42 * e); foot.pitch = 48 * e; foot.y += 0.015 * over;
            both(m, { at: [0.02, -0.26 + 0.05 * body, 0.5], pole: [1, -0.7, 0], thumb: [-0.35, 1, 0.1] });
        },
    },
    eat: {   // three bites, sips or spoonfuls
        period: 1.9, facing: 14,
        pose(p, m, { drink, bowl, drunk }) {
            const u = p % 1, near = hold(clamp((u - 0.04) / 0.82, 0, 1), 0.42, 0.6), n = Math.floor(p) % 3, after = Math.max(0, u - 0.62) / 0.38;
            m.miss = drunk * (0.75 + 0.25 * odd(Math.floor(p))) * (1 - smooth((u - 0.35) / 0.12));   // finds the mouth late
            // Chewing, once the hand is on its way down
            m.head[0] = (drink ? -15 : 7) * near + (drink ? 0 : 1.3 * Math.sin(TAU * p * 5) * Math.sin(Math.PI * Math.max(after, 0)));
            m.chest[0] = (drink ? -4 : 3) * near;
            if (bowl) {
                // The left hand is under the bowl and comes up to meet the spoon
                m.head[0] += 7 * (1 - near); m.chest[0] += 1;
                m.hands.Left = { at: [-0.3, -0.42 + 0.05 * near, 0.6], pole: [0.8, -1, -0.2], thumb: [1, 0, 0.1] };
                m.hands.Right = { brings: "spoon", near, at: [-0.66, -0.12, 0.74], pole: mix([1, -0.3, 0.1], [0.6, -1, -0.1], near), thumb: mix([-0.2, 0.6, -0.8], [-0.3, 0.2, -1], near) };
            } else if (drink) {
                m.hands.Right = { brings: "drink", near, at: [-0.15, -0.12, 0.72], pole: mix([1, -0.8, 0], [1, -0.25, 0.25], near), thumb: mix([0, 1, 0], [0, 0.6, -0.8], near) };
            } else {
                m.bites = n + (u > 0.42 + 0.06 * drunk ? 1 : 0);
                m.left = n === 0 ? smooth(u / 0.1) : 1;
                m.hands.Right = { brings: "bite", near, at: [-0.15, -0.14, 0.72], pole: mix([1, -0.8, 0], [1, -0.5, 0.2], near), thumb: mix([0, 1, 0.05], [-0.1, 0.85, -0.5], near) };
            }
        },
    },
};
