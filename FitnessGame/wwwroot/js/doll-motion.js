// Procedural motion for the dolls: standing, walking on the spot, the moves of doll-moves.js, and soft-body springs.
// Everything is computed as rotations relative to the rest pose, in model axes: +x the doll's left, +y up, +z forward.
import { Quaternion, Vector3 } from "./three.bundle.js";
import { MOVES, blank } from "./doll-moves.js";

const SIDES = [["Left", 1], ["Right", -1]];
const STANCE = 0.62;   // share of a step cycle a foot spends on the ground
const DEG = Math.PI / 180, TAU = Math.PI * 2;
const FOOD = { x: 0, y: 0.045, z: 0.045 };   // the food sits on the palm
const X = new Vector3(1, 0, 0), Y = new Vector3(0, 1, 0), Z = new Vector3(0, 0, 1);

// Springs, one per soft bone. Each goes by the fat and muscle of its own part, see MorphDrive.cs.
// Frequency in Hz when the part is small and firm and when it is large and soft, damping ratio, share of the movement
// shown on each, limit in metres, and how much stiffer training makes it.
const SOFT = {
    LeftBreast:  { part: "breast", hz: [3.6, 2.7], damp: 0.17, show: [0.6, 1],    max: 0.035, firm: 0.3 },
    RightBreast: { part: "breast", hz: [3.6, 2.7], damp: 0.17, show: [0.6, 1],    max: 0.035, firm: 0.3 },
    Belly:       { part: "belly",  hz: [5.5, 2.8], damp: 0.2,  show: [0.25, 1],   max: 0.035, firm: 0.4 },
    LeftButt:    { part: "butt",   hz: [5.0, 3.1], damp: 0.2,  show: [0.5, 1],    max: 0.03,  firm: 0.4 },
    RightButt:   { part: "butt",   hz: [5.0, 3.1], damp: 0.2,  show: [0.5, 1],    max: 0.03,  firm: 0.4 },
    LeftThigh:   { part: "thighs", hz: [5.8, 3.6], damp: 0.25, show: [0.35, 1],   max: 0.02,  firm: 0.4 },
    RightThigh:  { part: "thighs", hz: [5.8, 3.6], damp: 0.25, show: [0.35, 1],   max: 0.02,  firm: 0.4 },
};

const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
const mix = (a, b, t) => a + (b - a) * t;
const smooth = t => (t = clamp(t, 0, 1), t * t * (3 - 2 * t));
const turn = (axis, degrees) => new Quaternion().setFromAxisAngle(axis, degrees * DEG);
const euler = (x = 0, y = 0, z = 0) => turn(Y, y).multiply(turn(X, x)).multiply(turn(Z, z));

/** Body composition as the springs and the gait see it, from the blend shape influences. */
export function build(influences) {
    const fat = clamp(0.6 * (influences.heavy1 ?? 0) + (influences.heavy ?? 0), 0, 1);
    return {
        fat,
        muscle: clamp((influences.muscle ?? 0) / 1.2, 0, 1),
        // What the starting body has, where nothing else is given
        jiggle: part => influences[`jiggle.${part}`] ?? 0.32,
        firm: part => influences[`firm.${part}`] ?? 0,
    };
}

/** One foot of the walk at phase p (0 = heel strike): place of the ball of the foot, and pitch (heel up is positive). */
function gaitFoot(p, stride, toeUp, lift) {
    if (p < STANCE) {
        const u = p / STANCE;
        return { z: stride * (1 - 2 * u), y: 0, pitch: 28 * smooth((u - 0.6) / 0.4) - toeUp * (1 - smooth(u / 0.18)), flat: 1 };
    }
    // Forward through the air, leaving and meeting the ground at the ground's own speed
    const v = (p - STANCE) / (1 - STANCE), slope = -(1 - STANCE) / STANCE;
    return {
        z: stride * (2 * smooth(v) - 1 + 2 * slope * (v * (1 - v) ** 2 - v * v * (1 - v))), y: lift * Math.sin(Math.PI * v) ** 2,
        pitch: 28 * (1 - smooth(v / 0.65)) - toeUp * smooth((v - 0.5) / 0.5), flat: 1 - smooth(v * 3),
    };
}

/**
 * root: scene of a doll GLB. gait: { stride, toeUp, stand, walk, armDrop, mouthY, mouthZ }, see DollModel.cs.
 */
export function createMotion(root, gait) {
    // ---- rest pose
    const bones = {}, order = [];
    root.traverse(o => { if (o.isBone) { bones[o.name] = o; order.push(o.name); } });
    const rest = {};
    for (const name of order) {
        const b = bones[name], q = b.quaternion.clone(), p = b.position.clone();
        let above = new Quaternion();
        for (let a = b.parent; a; a = a.parent) {
            p.applyQuaternion(a.quaternion).add(a.position);
            q.premultiply(a.quaternion);
            above.premultiply(a.quaternion);
        }
        rest[name] = { p, q, unparent: above.invert(), local: b.position.clone(), parent: b.parent?.isBone ? b.parent.name : null };
    }
    const at = name => rest[name].p, between = (a, b) => at(b).clone().sub(at(a));

    const limbs = {};
    for (const [side] of SIDES) {
        const names = [`${side}UpperLeg`, `${side}LowerLeg`, `${side}Foot`], a = between(names[0], names[1]), b = between(names[1], names[2]);
        limbs[side] = { names, a, b, whole: a.clone().add(b) };
    }
    const ballZ = (at("LeftToes").z + at("RightToes").z) / 2;

    const arms = {};
    for (const [side] of SIDES) {
        const a = between(`${side}UpperArm`, `${side}LowerArm`), b = between(`${side}LowerArm`, `${side}Hand`);
        // The elbow bends the forearm forward, so its axis is square to the arm and to the front
        arms[side] = { a, b, axis: a.clone().cross(Z).normalize(), palm: b.clone().normalize().multiplyScalar(0.075) };
    }
    const mouth = new Vector3(0, gait.mouthY, gait.mouthZ).sub(at("Head"));

    // ---- state
    let phase = 0, time = 0, walk = 0, life = 0, travelled = 0;
    let act = null, play = 0, beat = 0, move = blank();   // what she does, how far it is blended in, cycles done
    const springs = {};
    const P = {}, D = {}, d = {};   // place and turn of every bone in the world; turn relative to its parent

    /** Turns of thigh and knee that put the ankle on target. */
    function reach({ a, b, names }, target) {
        const n = X, up = rest[names[0]].parent;
        const want = target.clone().sub(P[names[0]]).applyQuaternion(D[up].clone().invert());
        const along = n.clone().multiplyScalar(b.dot(n)), flat = b.clone().sub(along);
        const c = a.dot(flat), s = a.dot(n.clone().cross(b)), r = Math.hypot(c, s);
        const k = (want.lengthSq() - a.lengthSq() - b.lengthSq()) / 2 - a.dot(along);
        const bend = Math.atan2(s, c) + Math.acos(clamp(k / r, -1, 1));
        const knee = new Quaternion().setFromAxisAngle(n, bend), tip = a.clone().add(b.clone().applyQuaternion(knee));
        return { root: new Quaternion().setFromUnitVectors(tip.normalize(), want.normalize()), knee };
    }
    /** The turn that brings direction u0 to u1 and, as far as that allows, n0 to n1. */
    function aim(u0, n0, u1, n1) {
        const q = new Quaternion().setFromUnitVectors(u0, u1), n = n0.clone().applyQuaternion(q);
        const twist = Math.atan2(n.clone().cross(n1).dot(u1), n.dot(n1) - n.dot(u1) * n1.dot(u1));
        return q.premultiply(new Quaternion().setFromAxisAngle(u1, twist));
    }
    /** Turns of upper arm and forearm, in the world, that put the wrist on target with the elbow towards pole. */
    function reachArm(side, target, pole) {
        const { a, b, axis } = arms[side], la = a.length(), lb = b.length(), v = target.clone().sub(P[`${side}UpperArm`]);
        const len = clamp(v.length(), Math.abs(la - lb) + 0.03, (la + lb) * 0.995), dir = v.normalize();
        const out = pole.clone().addScaledVector(dir, -pole.dot(dir)).normalize(), c = (la * la + len * len - lb * lb) / (2 * la * len);
        const upper = dir.clone().multiplyScalar(c).addScaledVector(out, Math.sqrt(Math.max(0, 1 - c * c)));
        const lower = dir.clone().multiplyScalar(len).addScaledVector(upper, -la).normalize(), hinge = out.clone().cross(dir);
        return { upper: aim(a.clone().normalize(), axis, upper, hinge), lower: aim(b.clone().normalize(), axis, lower, hinge) };
    }
    const place = name => {
        const { parent } = rest[name];
        P[name] = between(parent, name).applyQuaternion(D[parent]).add(P[parent]);
        D[name] = D[parent].clone().multiply(d[name] ?? new Quaternion());
    };

    function pose(body, limits) {
        const { fat } = body, w = smooth(walk), k = smooth(play), i = life * (1 - w) * (1 - 0.8 * k), c = TAU * (phase - 0.06);
        const tilt = (x, y, z, extra) => euler(x + k * extra[0], y + k * extra[1], z + k * extra[2]);
        for (const k in d) delete d[k];
        // Standing: breath, slow shifts of weight, a wandering look
        const breath = Math.sin(TAU * 0.24 * time) * life * (1 - 0.5 * w);
        const shift = (0.7 * Math.sin(0.55 * time) + 0.3 * Math.sin(0.93 * time + 1)) * i;
        // Walking: the pelvis moves over the standing leg, drops on the free side and turns with the leading foot
        const over = Math.sin(c) * w, lead = Math.cos(TAU * phase) * w;
        const hip = at("Hips").clone();
        hip.x += 0.012 * shift + (0.012 + 0.012 * fat) * over;
        hip.y += -0.005 * i - w * (0.016 + 0.011 * Math.cos(2 * c));
        hip.add(new Vector3(...move.hip).multiplyScalar(k));
        P.Hips = hip;
        D.Hips = tilt(1.5 * w, -5 * lead, 1.4 * shift + (3 + 1.8 * fat) * over, move.turn);
        d.Spine = tilt(-0.5 * w, 4 * lead, -0.8 * shift - (2 + 1.2 * fat) * over, move.spine);
        d.Chest = tilt(-1.1 * breath - 1 * w, 4 * lead, -0.6 * shift - (1.6 + 0.8 * fat) * over, move.chest);
        d.UpperChest = euler(-0.5 * breath, 0, 0);
        d.LeftShoulder = euler(0, 0, 1.2 * breath);
        d.RightShoulder = euler(0, 0, -1.2 * breath);
        const look = (5 * Math.sin(0.31 * time) + 3 * Math.sin(0.73 * time + 2)) * i;
        const nod = move.head.map(v => v / 2);
        d.Neck = tilt(0.8 * breath, look * 0.4 - 1.5 * lead, 0.3 * over, nod);
        d.Head = tilt(1.5 * Math.sin(0.47 * time) * i + 0.5 * breath, look * 0.6 - 1.5 * lead, 0.3 * over, nod);

        // Feet stay where the ground has them; the legs follow. Too far away: the pelvis comes down.
        const feet = {};
        let rise = 0;
        for (const [side, sx] of SIDES) {
            const ball = at(`${side}Toes`), g = gaitFoot((phase + (sx > 0 ? 0 : 0.5)) % 1, gait.stride, gait.toeUp, 0.045);
            const own = move.feet[side], up = k * own.y;
            const pitch = g.pitch * w + k * own.pitch, q = turn(X, pitch), heel = 0.15 * Math.sin(Math.max(0, -pitch) * DEG);
            const x = sx * mix(mix(sx * ball.x, gait.stand, smooth(life)), gait.walk, w) + sx * k * own.x;
            // Feet closer together than in the rest pose: the same legs stand taller
            const { names, whole } = limbs[side], out = x + between(`${side}Toes`, names[2]).x - at(names[0]).x;
            rise += (Math.sqrt(whole.lengthSq() - out * out - whole.z * whole.z) + whole.y) / 2;
            const p = new Vector3(x, ball.y + g.y * w + heel + up, mix(ball.z, ballZ + g.z, w) + k * own.z);
            feet[side] = { ankle: between(`${side}Toes`, `${side}Foot`).applyQuaternion(q).add(p), q, toes: turn(X, -pitch * g.flat * (1 - clamp(up / 0.04, 0, 1))) };
        }
        hip.y += rise;
        let short = 0;
        for (const [side] of SIDES) {
            place(`${side}UpperLeg`);
            const { a, b } = limbs[side], v = feet[side].ankle.clone().sub(P[`${side}UpperLeg`]);
            const len = (a.length() + b.length()) * 0.9995, flat2 = v.x * v.x + v.z * v.z;
            short = Math.max(short, -v.y - Math.sqrt(Math.max(0, len * len - flat2)));
        }
        hip.y -= short;
        limits.drop = Math.max(limits.drop ?? 0, short);

        for (const name of ["Spine", "Chest", "UpperChest", "Neck", "Head", "LeftShoulder", "RightShoulder"]) place(name);
        for (const [side, sx] of SIDES) {
            const leg = limbs[side], [thigh, shin, ankle] = leg.names, foot = feet[side];
            place(thigh);
            const bent = reach(leg, foot.ankle);
            d[thigh] = bent.root; d[shin] = bent.knee;
            place(thigh); place(shin);
            d[ankle] = D[shin].clone().invert().multiply(foot.q);
            place(ankle);
            d[`${side}Toes`] = foot.toes;
            place(`${side}Toes`);

            // Arms hang lower than in the rest pose, less so on a heavy body, and swing against the legs
            const swing = lead * sx, hang = gait.armDrop * (1 - 0.6 * fat) * smooth(life);
            d[`${side}UpperArm`] = euler((17 * swing + 2) * w - 0.8 * shift, 0, sx * (0.8 * breath + (1.5 + 2 * fat) * w - hang));
            d[`${side}LowerArm`] = euler(-(12 + 9 * Math.max(0, -swing)) * w - 2 * i);
            const names = ["UpperArm", "LowerArm", "Hand"].map(n => side + n), eats = move.bite !== null && side === "Right";
            for (const name of names) place(name);
            const hand = move.hands[side];
            if (k === 0 || !hand && !eats) continue;

            // Where the wrist goes. Food is brought to the mouth itself, so the hand's own length is taken off.
            const arm = arms[side], full = arm.a.length() + arm.b.length(), shoulder = P[names[0]];
            const spot = (o, u, f) => new Vector3(sx * o, u, f).multiplyScalar(full).add(shoulder);
            const pole = eats ? new Vector3(sx * 0.75, -1, 0.1) : new Vector3(sx * hand.pole[0], hand.pole[1], hand.pole[2]);
            let wrist = eats ? null : spot(...hand.at);
            if (eats) {
                const lips = mouth.clone().applyQuaternion(D.Head).add(P.Head).add(new Vector3(0, 0, 0.045));
                const goal = spot(0.05, -0.3, 0.75 + 0.15 * fat).lerp(lips, move.bite);
                wrist = goal.clone();
                for (let n = 0; n < 4; n++) {   // the hand follows the forearm, which follows from the wrist
                    const { lower } = reachArm(side, wrist, pole);
                    wrist = goal.clone().sub(arm.palm.clone().applyQuaternion(lower)).sub(FOOD);
                }
            }
            const { upper, lower } = reachArm(side, wrist, pole), above = D[rest[names[0]].parent].clone().invert();
            d[names[0]].slerp(above.multiply(upper), k);
            d[names[1]].slerp(upper.clone().invert().multiply(lower), k);
            for (const name of names) place(name);
        }
    }

    /** The jolt of a foot landing, strongest on its own side. */
    function land(sx, body, strength = smooth(walk)) {
        for (const name in springs) {
            const own = name.startsWith("Left") ? 1 : name.startsWith("Right") ? -1 : 0;
            springs[name].v.y -= (0.17 + 0.08 * body.fat) * (1 + 0.3 * own * sx) * strength;
        }
    }

    function spring(dt, body, bounce) {
        const n = Math.max(1, Math.ceil(dt * 240)), h = dt / n;
        for (const name in SOFT) {
            if (!rest[name]) continue;
            const { part, hz, damp, show, max, firm } = SOFT[name], s = body.jiggle(part), stiff = firm * body.firm(part);
            place(name);
            const goal = P[name], m = springs[name] ??= { p: goal.clone(), v: new Vector3(), last: goal.clone() };
            const w = TAU * mix(hz[0], hz[1], s) * (1 + stiff), drive = goal.clone().sub(m.last).divideScalar(dt || 1), here = m.last.clone();
            for (let k = 0; k < n && dt > 0; k++) {
                here.addScaledVector(drive, h);
                const force = here.clone().sub(m.p).multiplyScalar(w * w).addScaledVector(drive.clone().sub(m.v), 2 * damp * w);
                m.v.addScaledVector(force, h);
                m.p.addScaledVector(m.v, h);
            }
            m.last.copy(goal);
            const off = m.p.clone().sub(goal).multiplyScalar(mix(show[0], show[1], s) * (1 - 0.4 * stiff) * bounce), len = off.length();
            if (len > 1e-9) off.multiplyScalar(max * Math.tanh(len / max) / len);
            m.off = off;
        }
    }

    return {
        get travelled() { return travelled; },
        get walking() { return smooth(walk); },
        /** True once standing still with nothing left swinging. */
        get settled() { return life < 1e-3 && walk < 1e-3 && play === 0 && Object.values(springs).every(m => !m.off || m.off.lengthSq() < 1e-9 && m.v.lengthSq() < 1e-7); },
        /** Degrees she is turned to show the move. */
        get facing() { return act ? MOVES[act.move].facing * smooth(play) : 0; },
        /** How far the scene moves sideways meanwhile. */
        get shift() { return act ? (MOVES[act.move].shift ?? 0) * smooth(play) : 0; },
        /** What she holds: { kind: "weights" | "food", shown 0..1, left: size of the food, bite, hands: [{ p, q }] }, or null. */
        get held() {
            const kind = !act || play === 0 ? null : MOVES[act.move].weights ? "weights" : act.move === "eat" ? "food" : null;
            if (!kind) return null;
            const hands = (kind === "food" ? ["Right"] : ["Left", "Right"]).map(side => {
                const q = D[`${side}Hand`], p = arms[side].palm.clone().applyQuaternion(q).add(P[`${side}Hand`]);
                return { p: kind === "food" ? p.add(FOOD) : p, q };
            });
            return { kind, act, shown: smooth(play), left: move.food, bite: move.bite ?? 0, hands };
        },
        /** For the checks: where every bone is now, and where it rests. */
        world: { P, D },
        rest: name => at(name),
        lips: () => mouth.clone().applyQuaternion(D.Head).add(P.Head),
        /**
         * mode: "still", "idle", "walk" or "active". Changes of mode ease in. Writes the bones.
         * wanted: what she does while active, { move: key of MOVES, drink }. Anything else is resting.
         */
        step(dt, mode, influences, bounce = 1, wanted = null) {
            const body = build(influences), limits = {}, ease = (v, to, s) => v + clamp(to - v, -dt / s, dt / s);
            life = ease(life, mode === "still" ? 0 : 1, 0.6);
            if (mode !== "active" || !MOVES[wanted?.move]) wanted = null;
            // One move ends before the next begins
            const same = act && wanted && act.move === wanted.move && act.emoji === wanted.emoji;
            if (!same) {
                play = ease(play, 0, 0.45);
                if (play === 0) { act = wanted; beat = 0; }
            } else play = ease(play, 1, 0.45);
            const doing = act && MOVES[act.move];
            walk = ease(walk, mode === "walk" || same && doing.steps ? 1 : 0, 0.8);
            time += dt;
            if (doing) {
                const before = beat;
                beat += dt / (doing.period * (act.move === "eat" ? 1 : 1 + 0.25 * body.fat));
                for (const j of doing.jolts ?? []) if (Math.floor(beat - j) > Math.floor(before - j)) land(j < 0.5 ? -1 : 1, body, 1.3 * smooth(play));
                move = blank();
                doing.pose(beat, move, { drink: act.drink, step: phase });
            } else move = blank();
            const cycle = 1.12 * (1 + 0.2 * body.fat);
            if (walk > 0) {
                const before = phase;
                phase = (phase + dt / cycle) % 1;
                if (phase < before) land(1, body);
                else if (before < 0.5 && phase >= 0.5) land(-1, body);
                travelled += dt * smooth(walk) * 2 * gait.stride / (STANCE * cycle);
            } else phase = 0;
            pose(body, limits);
            spring(dt, body, bounce);
            for (const name of order) {
                const b = bones[name], r = rest[name];
                if (SOFT[name]) {
                    const o = springs[name].off.clone().applyQuaternion(D[r.parent].clone().invert()).applyQuaternion(r.unparent);
                    b.position.copy(r.local).add(o);
                } else if (r.parent) b.quaternion.copy(r.unparent).multiply(d[name] ?? new Quaternion()).multiply(r.q);
                else {
                    b.position.copy(P[name]).sub(r.p).applyQuaternion(r.unparent).add(r.local);
                    b.quaternion.copy(r.unparent).multiply(D[name]).multiply(r.q);
                }
            }
            return limits;
        },
    };
}
