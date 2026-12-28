// Procedural motion for the dolls: standing, walking on the spot, the moves of doll-moves.js, and soft-body springs.
// Everything is computed as rotations relative to the rest pose, in model axes: +x the doll's left, +y up, +z forward.
import { Quaternion, Vector3 } from "./three.bundle.js";
import { MOVES, blank } from "./doll-moves.js";

const SIDES = [["Left", 1], ["Right", -1]];
const STANCE = 0.62;   // share of a step cycle a foot spends on the ground
const BLEND = 0.66;    // seconds into and out of a move
const DEG = Math.PI / 180, TAU = Math.PI * 2;
// Things she holds, in the frame of the hand: towards the thumb, out of the palm, past the fingers. tip is the point that goes to the mouth.
const HOLD = {
    weights: { thumb: 0, palm: 0.012 },
    bite:    { thumb: 0.055, palm: 0.022, tip: { thumb: 0.105, palm: 0.022 } },
    drink:   { thumb: 0.058, palm: 0.026, tip: { thumb: 0.120, palm: 0.026 } },
    spoon:   { thumb: 0.015, palm: 0.010, tip: { thumb: 0.040, palm: 0.035, past: 0.105 } },
    bowl:    { thumb: 0, palm: 0.060 },
};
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
        // At rest the thumb points forward and the palm faces the body
        const along = b.clone().normalize(), inward = along.clone().cross(Z).multiplyScalar(side === "Left" ? 1 : -1).normalize();
        arms[side] = { a, b, axis: a.clone().cross(Z).normalize(), along, inward, palm: along.clone().multiplyScalar(0.075) };
    }
    const mouth = new Vector3(0, gait.mouthY, gait.mouthZ).sub(at("Head"));

    // ---- state
    let phase = 0, time = 0, walk = 0, life = 0, travelled = 0;
    let act = null, play = 0, beat = 0, move = blank();   // what she does, how far it is blended in, cycles done
    const middle = { x: 0, z: 0 };   // of her body during a move, followed softly
    const springs = {};
    const P = {}, D = {}, d = {};   // place and turn of every bone in the world; turn relative to its parent

    /** Turns of thigh and knee that put the ankle on target. open: degrees the knee points to her left. */
    function reach({ a, b, names }, target, open) {
        const n = X, up = rest[names[0]].parent;
        const want = target.clone().sub(P[names[0]]).applyQuaternion(D[up].clone().invert());
        const along = n.clone().multiplyScalar(b.dot(n)), flat = b.clone().sub(along);
        const c = a.dot(flat), s = a.dot(n.clone().cross(b)), r = Math.hypot(c, s);
        const k = (want.lengthSq() - a.lengthSq() - b.lengthSq()) / 2 - a.dot(along);
        const bend = Math.atan2(s, c) + Math.acos(clamp(k / r, -1, 1));
        const knee = new Quaternion().setFromAxisAngle(n, bend), tip = a.clone().add(b.clone().applyQuaternion(knee));
        const root = new Quaternion().setFromUnitVectors(tip.normalize(), want.normalize());
        return { root: turn(want, -open).multiply(root), knee };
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
    /**
     * Rolls forearm and hand so that the thumb points along wish, as far as a wrist goes. The forearm takes half of the
     * roll; what is missing after that the hand makes up by bending. All turns in the world.
     */
    function grip(side, lower, wish) {
        const along = arms[side].along.clone().applyQuaternion(lower), flat = v => v.clone().addScaledVector(along, -v.dot(along));
        const from = flat(Z.clone().applyQuaternion(lower)), to = flat(wish);
        // Pointing along the forearm: no roll does better than another
        const sure = smooth(to.length() / wish.length() / 0.3);
        const roll = clamp(Math.atan2(from.clone().cross(to).dot(along), from.dot(to)) / DEG, -110, 110) * sure;
        const hand = turn(along, roll).multiply(lower), thumb = Z.clone().applyQuaternion(hand), goal = wish.clone().normalize();
        const axis = thumb.clone().cross(goal), off = Math.atan2(axis.length(), thumb.dot(goal)) / DEG;
        if (axis.lengthSq() > 1e-8) hand.premultiply(turn(axis.normalize(), Math.min(30, off) * smooth((180 - off) / 40)));
        return { fore: turn(along, roll / 2).multiply(lower), hand };
    }
    /** A point of the held thing, from the wrist, in the frame of the hand. */
    const held = (side, { thumb, palm, past = 0 }) => arms[side].palm.clone().addScaledVector(arms[side].along, past).addScaledVector(Z, thumb).addScaledVector(arms[side].inward, palm);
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
        hip.x += 0.016 * shift + (0.012 + 0.012 * fat) * over;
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
            const ball = at(`${side}Toes`), g = gaitFoot((phase + (sx > 0 ? 0 : 0.5)) % 1, gait.stride * mix(1, move.stride, k), gait.toeUp, mix(0.045, move.lift, k));
            const own = move.feet[side], up = k * own.y;
            const pitch = g.pitch * w + k * own.pitch, q = turn(Y, sx * k * own.yaw).multiply(turn(X, pitch)), heel = 0.15 * Math.sin(Math.max(0, -pitch) * DEG);
            const x = sx * mix(mix(sx * ball.x, gait.stand, smooth(life)), gait.walk, w) + sx * k * own.x;
            // Feet closer together than in the rest pose: the same legs stand taller
            const { names, whole } = limbs[side], out = x + between(`${side}Toes`, names[2]).x - at(names[0]).x;
            rise += (Math.sqrt(whole.lengthSq() - out * out - whole.z * whole.z) + whole.y) / 2;
            const p = new Vector3(x, ball.y + g.y * w + heel + up, mix(ball.z, ballZ + g.z, w) + k * own.z);
            feet[side] = { up, ankle: between(`${side}Toes`, `${side}Foot`).applyQuaternion(q).add(p), q, toes: turn(X, -pitch * g.flat * (1 - clamp(up / 0.04, 0, 1))) };
        }
        hip.y += rise;
        let short = 0;
        for (const [side] of SIDES) {
            place(`${side}UpperLeg`);
            const { a, b } = limbs[side], v = feet[side].ankle.clone().sub(P[`${side}UpperLeg`]);
            const len = (a.length() + b.length()) * 0.9995, flat2 = v.x * v.x + v.z * v.z;
            // A foot in the air does not pull her down: out of reach, that leg is simply straight
            const holds = 1 - smooth(feet[side].up / 0.05);
            if (holds > 0) short = Math.max(short, holds * (-v.y - Math.sqrt(Math.max(0, len * len - flat2))));
        }
        hip.y -= short;
        limits.drop = Math.max(limits.drop ?? 0, short);

        for (const name of ["Spine", "Chest", "UpperChest", "Neck", "Head", "LeftShoulder", "RightShoulder"]) place(name);
        for (const [side, sx] of SIDES) {
            const leg = limbs[side], [thigh, shin, ankle] = leg.names, foot = feet[side];
            place(thigh);
            const { back } = move.feet[side];
            if (back) {   // straight, from wherever the hip joint is now
                const whole = (leg.a.length() + leg.b.length()) * 0.998;
                const low = foot.ankle.y;
                foot.ankle.lerp(new Vector3(0, -Math.cos(back * DEG), -Math.sin(back * DEG)).multiplyScalar(whole).add(P[thigh]), k * smooth(back / 25));
                foot.ankle.y = Math.max(foot.ankle.y, mix(low, foot.ankle.y, smooth((back - 15) / 20)));   // clear of the floor at first
            }
            const bent = reach(leg, foot.ankle, sx * k * move.feet[side].open);
            d[thigh] = bent.root; d[shin] = bent.knee;
            place(thigh); place(shin);
            d[ankle] = D[shin].clone().invert().multiply(foot.q);
            place(ankle);
            d[`${side}Toes`] = foot.toes;
            place(`${side}Toes`);

            // Arms hang lower than in the rest pose, less so on a heavy body, and swing against the legs
            const swing = lead * sx, hang = gait.armDrop * (1 - 0.6 * fat) * smooth(life);
            d[`${side}UpperArm`] = euler((17 * swing + 2) * w - 0.8 * shift, 0, sx * (0.8 * breath + (1.5 + 2 * fat) * w - hang));
            d[`${side}LowerArm`] = euler(-(12 + 9 * Math.max(0, -swing)) * w - 6 * i);
            const names = ["UpperArm", "LowerArm", "Hand"].map(n => side + n);
            for (const name of names) place(name);
            const hand = move.hands[side];
            if (k === 0 || !hand) continue;

            // Where the wrist goes, seen from the shoulder: along the axes of the world or of the bone in "on"
            const arm = arms[side], full = arm.a.length() + arm.b.length(), shoulder = P[names[0]];
            const vec = ([o, u, f]) => { const v = new Vector3(sx * o, u, f); return hand.on ? v.applyQuaternion(D[hand.on]) : v; };
            const pole = vec(hand.pole), wish = hand.thumb && vec(hand.thumb), goal = vec(hand.at).multiplyScalar(full).add(shoulder);
            let { upper, lower } = reachArm(side, goal, pole), turned = wish ? grip(side, lower, wish) : { fore: lower, hand: lower };
            if (hand.brings) {
                // What she eats goes to the mouth, not the wrist, so the way from one to the other is taken off.
                // That way depends on the turn of the hand, and that on where the wrist is.
                const lips = mouth.clone().applyQuaternion(D.Head).add(P.Head).add(new Vector3(0, 0, 0.012));
                goal.lerp(lips, hand.near);
                const tip = held(side, HOLD[hand.brings].tip);
                for (let n = 0; n < 8; n++) {
                    ({ upper, lower } = reachArm(side, goal.clone().sub(tip.clone().applyQuaternion(turned.hand)), pole));
                    turned = grip(side, lower, wish);
                }
            }
            const above = D[rest[names[0]].parent].clone().invert();
            d[names[0]].slerp(above.multiply(upper), k);
            d[names[1]].slerp(upper.clone().invert().multiply(turned.fore), k);
            d[names[2]] = new Quaternion().slerp(turned.fore.clone().invert().multiply(turned.hand), k);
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
        get settled() { return life < 1e-3 && walk < 1e-3 && play === 0 && Math.hypot(middle.x, middle.z) < 1e-3 && Object.values(springs).every(m => !m.off || m.off.lengthSq() < 1e-9 && m.v.lengthSq() < 1e-7); },
        /** Degrees she is turned to show the move. */
        get facing() { return act ? MOVES[act.move].facing * smooth(play) : 0; },
        /** Where to put her, [x, z] after turning by facing, so that the middle of her body stays in the middle of the picture. */
        get place() {
            const a = this.facing * Math.PI / 180, c = Math.cos(a), s = Math.sin(a);
            return [-(middle.x * c + middle.z * s), -(middle.z * c - middle.x * s)];
        },
        /**
         * What she holds, or null: { kind: "weights" | "food", act, shown 0..1, left 0..1, bites, things: [{ what, p, q, tip }] }.
         * what is a key of HOLD, tip the point that goes to the mouth. q turns y to the top of the thing and z to its front;
         * for weights and the spoon z is the direction of the thumb.
         */
        get held() {
            const kind = !act || play === 0 ? null : MOVES[act.move].weights ? "weights" : act.move === "eat" ? "food" : null;
            if (!kind) return null;
            const thing = (side, what) => {
                const q = D[`${side}Hand`], put = v => v.applyQuaternion(q).add(P[`${side}Hand`]), { inward, along } = arms[side], { tip } = HOLD[what];
                const stand = what === "bowl" ? aim(Y, Z, inward, along) : what === "bite" || what === "drink" ? aim(Y, Z, Z, inward.clone().negate()) : null;
                return { what, p: put(held(side, HOLD[what])), q: stand ? q.clone().multiply(stand) : q.clone(), tip: tip && put(held(side, tip)) };
            };
            const things = kind === "weights" ? SIDES.map(([side]) => thing(side, "weights"))
                : act.bowl ? [thing("Right", "spoon"), thing("Left", "bowl")] : [thing("Right", act.drink ? "drink" : "bite")];
            return { kind, act, shown: smooth(play), left: move.left, bites: move.bites, things };
        },
        /** Camera zoom, below 1 for moves that need more room than the picture has. */
        get zoom() { return act ? 1 + ((MOVES[act.move].zoom ?? 1) - 1) * smooth(play) : 1; },
        /** For the checks: where every bone is now, and where it rests. */
        world: { P, D },
        rest: name => at(name),
        lips: () => mouth.clone().applyQuaternion(D.Head).add(P.Head),
        /**
         * mode: "still", "idle", "walk" or "active". Changes of mode ease in. Writes the bones.
         * wanted: what she does while active, { move: key of MOVES, emoji, drink, bowl }. Anything else is resting.
         */
        step(dt, mode, influences, bounce = 1, wanted = null) {
            const body = build(influences), limits = {}, ease = (v, to, s) => v + clamp(to - v, -dt / s, dt / s);
            life = ease(life, mode === "still" ? 0 : 1, 0.6);
            if (mode !== "active" || !MOVES[wanted?.move]) wanted = null;
            // One move ends before the next begins
            const same = act && wanted && act.move === wanted.move && act.emoji === wanted.emoji;
            if (!same) {
                play = ease(play, 0, BLEND);
                if (play === 0) { act = wanted; beat = 0; }
            } else play = ease(play, 1, BLEND);
            const doing = act && MOVES[act.move];
            walk = ease(walk, mode === "walk" || same && doing.steps ? 1 : 0, 0.8);
            time += dt;
            if (doing) {
                const before = beat;
                beat += dt / (doing.period * (act.move === "eat" ? 1 : 1 + 0.25 * body.fat));
                for (const j of doing.jolts ?? []) if (Math.floor(beat - j) > Math.floor(before - j)) land(j < 0.5 ? -1 : 1, body, 1.3 * smooth(play));
                move = blank();
                doing.pose(beat, move, { drink: act.drink, bowl: act.bowl, step: phase });
            } else move = blank();
            const cycle = 1.12 * (1 + 0.2 * body.fat);
            if (walk > 0) {
                const before = phase;
                phase = (phase + dt / cycle) % 1;
                if (phase < before) land(1, body);
                else if (before < 0.5 && phase >= 0.5) land(-1, body);
                travelled += dt * smooth(walk) * 2 * gait.stride * mix(1, move.stride, smooth(play)) / (STANCE * cycle);
            } else phase = 0;
            pose(body, limits);
            const ends = ["Head", "LeftHand", "RightHand", "LeftToes", "RightToes", "Hips"].map(n => P[n]), follow = 1 - Math.exp(-dt / 0.5);
            for (const k of ["x", "z"]) {
                const v = ends.map(p => p[k]), to = play > 0 ? smooth(play) * (Math.min(...v) + Math.max(...v)) / 2 : 0;
                middle[k] += (to - middle[k]) * follow;
            }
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
