// Checks idle, walk, springs and every move of doll-moves.js on the shipped models without a browser.
// Usage: node motion_checks.mjs [frames.json]   (needs wwwroot/js as ES modules, see README)
import { readFileSync } from "node:fs";
import { pathToFileURL, fileURLToPath } from "node:url";
import { dirname, resolve } from "node:path";
const here = dirname(fileURLToPath(import.meta.url)), www = resolve(here, "../../wwwroot");
const { createMotion } = await import(pathToFileURL(`${www}/js/doll-motion.js`));
const { MOVES } = await import(pathToFileURL(`${www}/js/doll-moves.js`));
const { Quaternion, Vector3 } = await import(pathToFileURL(`${www}/js/three.bundle.js`));

function load(file) {
    const buf = readFileSync(`${www}/${file}`), n = buf.readUInt32LE(12), j = JSON.parse(buf.toString("utf8", 20, 20 + n)), bin = 28 + n;
    const joints = new Set(j.skins[0].joints);
    const nodes = j.nodes.map((x, i) => ({ name: x.name, isBone: joints.has(i), position: new Vector3(...x.translation ?? [0, 0, 0]), quaternion: new Quaternion(...x.rotation ?? [0, 0, 0, 1]), parent: null, kids: x.children ?? [] }));
    nodes.forEach(x => x.kids.forEach(k => nodes[k].parent = x));
    const walk = (x, f) => { f(x); x.kids.forEach(k => walk(nodes[k], f)); };
    const view = (view, at, type, count) => {
        const v = j.bufferViews[view], T = { 5126: Float32Array, 5121: Uint8Array, 5123: Uint16Array, 5125: Uint32Array }[type], s = buf.byteOffset + bin + (v.byteOffset ?? 0) + (at ?? 0);
        return new T(buf.buffer.slice(s, s + count * T.BYTES_PER_ELEMENT));
    };
    const read = i => {
        const a = j.accessors[i], c = { SCALAR: 1, VEC2: 2, VEC3: 3, VEC4: 4, MAT4: 16 }[a.type], sp = a.sparse;
        const out = a.bufferView === undefined ? new Float32Array(a.count * c) : view(a.bufferView, a.byteOffset, a.componentType, a.count * c);
        if (sp) {   // blend shapes list only the vertices they move
            const at = view(sp.indices.bufferView, sp.indices.byteOffset, sp.indices.componentType, sp.count), v = view(sp.values.bufferView, sp.values.byteOffset, a.componentType, sp.count * c);
            at.forEach((k, n) => { for (let q = 0; q < c; q++) out[k * c + q] = v[n * c + q]; });
        }
        return out;
    };
    const prim = j.meshes[0].primitives[0], ibm = read(j.skins[0].inverseBindMatrices);
    const targets = Object.fromEntries(j.meshes[0].extras.targetNames.map((k, i) => [k, read(prim.targets[i].POSITION)]));
    return { root: { traverse: f => nodes.filter(x => !x.parent).forEach(x => walk(x, f)) }, bones: j.skins[0].joints.map(i => nodes[i]), pos: read(prim.attributes.POSITION), J: read(prim.attributes.JOINTS_0), W: read(prim.attributes.WEIGHTS_0), index: read(prim.indices), ibm, targets };
}
function skin(m, influences) {   // the same maths as the GPU: blend shapes, then four bones per vertex
    const M = m.bones.map((b, k) => {
        const p = b.position.clone(), q = b.quaternion.clone();
        for (let a = b.parent; a; a = a.parent) { p.applyQuaternion(a.quaternion).add(a.position); q.premultiply(a.quaternion); }
        const { x, y, z, w } = q, R = [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w), 2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w), 2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)], B = m.ibm.subarray(k * 16), o = [];
        for (let r = 0; r < 3; r++) for (let c = 0; c < 4; c++) o.push(R[r * 3] * B[c * 4] + R[r * 3 + 1] * B[c * 4 + 1] + R[r * 3 + 2] * B[c * 4 + 2] + (c === 3 ? p.getComponent(r) : 0));
        return o;
    });
    const v = Float32Array.from(m.pos), out = new Float32Array(v.length);
    for (const [k, a] of Object.entries(influences)) if (a && !k.includes(".")) { const t = m.targets[k]; for (let i = 0; i < v.length; i++) v[i] += a * t[i]; }
    for (let i = 0; i < v.length / 3; i++) for (let k = 0; k < 4; k++) {
        const w = m.W[i * 4 + k]; if (!w) continue;
        const B = M[m.J[i * 4 + k]], x = v[i * 3], y = v[i * 3 + 1], z = v[i * 3 + 2];
        for (let r = 0; r < 3; r++) out[i * 3 + r] += w * (B[r * 4] * x + B[r * 4 + 1] * y + B[r * 4 + 2] * z + B[r * 4 + 3]);
    }
    return out;
}
let bad = 0;
const ok = (c, m) => { bad += !c; console.log((c ? "PASS " : "FAIL ") + m); };
const cs = readFileSync(resolve(here, "../../Models/DollModel.cs"), "utf8");
const MODELS = [...cs.matchAll(/new\("(\w+)", "([^"]+)", new\(([^)]+)\)\)/g)].map(m => { const [stride, toeUp, stand, walk, armDrop, mouthY, mouthZ] = m[3].split(",").map(Number); return { name: m[1], file: m[2], gait: { stride, toeUp, stand, walk, armDrop, mouthY, mouthZ } }; });
ok(MODELS.length > 0, `read ${MODELS.length} models from DollModel.cs`);
const PARTS = ["breast", "belly", "butt", "thighs"];
const tissue = (jiggle, firm, parts = PARTS) => Object.fromEntries(parts.flatMap(p => [[`jiggle.${p}`, jiggle], [`firm.${p}`, firm]]));   // numbers as MorphDrive.cs gives them
const LEAN = { lean: 1, ...tissue(0.02, 0) }, HEAVY = { heavy: 1, breastSag: 0.75, buttSag: 0.78, ...tissue(0.91, 0) };
const BODIES = { lean: LEAN, start: {}, heavy: HEAVY, muscle: { muscle: 1.2, breastSag: -0.36, buttSag: -0.34, ...tissue(0.23, 0.93) } };
const only = process.argv[2];
for (const { name, file, gait } of MODELS) {
    if (only && only !== name) continue;
    const m = load(file), restPos = m.bones.map(b => [b.position.clone(), b.quaternion.clone()]);
    const fresh = () => { m.bones.forEach((b, i) => { b.position.copy(restPos[i][0]); b.quaternion.copy(restPos[i][1]); }); return createMotion(m.root, gait); };
    let g = fresh(); g.step(0, "still", {});
    let e = 0; const base = skin(m, {}); for (let i = 0; i < base.length; i++) e = Math.max(e, Math.abs(base[i] - m.pos[i]));
    ok(e < 1e-4, `${name}: still pose is the rest pose (${(e * 1000).toFixed(3)} mm)`);
    const swing = {};
    for (const [bn, inf] of Object.entries(BODIES)) {
        g = fresh(); const dt = 1 / 60; let slide = 0, sink = 0, drop = 0, jump = 0, finite = true, off = {}, last = null, prev = null;
        for (let k = 0; k < 60 * 8; k++) {
            const lim = g.step(dt, "walk", inf); if (k < 150) continue;
            drop = Math.max(drop, lim.drop);
            const P = g.world.P, now = [P.LeftToes, P.RightToes].map(p => p.clone());
            if (prev) now.forEach((p, s) => { if (p.y < prev[s].y0 + 1e-4 && prev[s].p.y < prev[s].y0 + 1e-4) slide = Math.max(slide, Math.abs(p.z - prev[s].p.z + (g.travelled - last))); });
            prev = now.map((p, s) => ({ p, y0: g.rest(s ? "RightToes" : "LeftToes").y })); last = g.travelled;
            for (const b of ["LeftBreast", "LeftButt", "Belly", "LeftThigh"]) { const i = m.bones.findIndex(x => x.name === b); off[b] = Math.max(off[b] ?? 0, m.bones[i].position.distanceTo(restPos[i][0]) * 1000); }
            if (k % 8 === 0 && k < 330) { const v = skin(m, inf); for (let i = 1; i < v.length; i += 3) { if (!Number.isFinite(v[i])) finite = false; sink = Math.min(sink, v[i] + 0.95); } }
        }
        swing[bn] = off;
        ok(finite && sink > -0.012, `${name} ${bn}: nothing below the floor (${(sink * 1000).toFixed(1)} mm)`);
        ok(slide < 0.0015, `${name} ${bn}: feet do not slide (${(slide * 1000).toFixed(2)} mm per frame)`);
        ok(drop < 0.012, `${name} ${bn}: legs reach the ground (pelvis lowered ${(drop * 1000).toFixed(1)} mm)`);
        console.log(`     springs, peak mm: ${Object.entries(off).map(([k, v]) => `${k} ${v.toFixed(1)}`).join(", ")}`);
    }
    for (const b of ["LeftBreast", "LeftButt", "Belly", "LeftThigh"]) ok(swing.heavy[b] > swing.start[b] && swing.start[b] > swing.lean[b] && swing.muscle[b] < swing.start[b], `${name}: ${b} moves more with fat, less with muscle`);
    const BONE = { breast: "LeftBreast", belly: "Belly", butt: "LeftButt", thighs: "LeftThigh" }, peaks = inf => {
        g = fresh(); const mx = {};
        for (let k = 0; k < 60 * 5; k++) { g.step(1 / 60, "walk", inf); if (k > 120) for (const p of PARTS) { const i = m.bones.findIndex(x => x.name === BONE[p]); mx[p] = Math.max(mx[p] ?? 0, m.bones[i].position.distanceTo(restPos[i][0])); } }
        return mx;
    };
    const even = peaks({});
    for (const p of PARTS) { const one = peaks(tissue(0.9, 0, [p])); ok(one[p] > 1.1 * even[p] && PARTS.every(q => q === p || Math.abs(one[q] - even[q]) < 1e-6), `${name}: fat on the ${p} moves only the ${p}`); }
    const ACTS = Object.keys(MOVES).flatMap(move => move === "eat" ? [{ move }, { move, drink: true, say: "drink" }, { move, bowl: true, say: "eat from a bowl" }] : [{ move }]);
    for (const { say, ...what } of ACTS) for (const [bn, inf] of [["lean", LEAN], ["heavy", HEAVY]]) {
        g = fresh(); const { move } = what, dt = 1 / 30, act = { ...what, emoji: "x" }, cycle = MOVES[move].period * (move === "eat" ? 1 : 1 + 0.25 * (bn === "heavy"));
        const from = Math.ceil(1.5 / cycle) * cycle, every = Math.max(1, Math.round(cycle / dt / 6));
        let sink = 0, wide = 0, high = 0, off = 0, from_ = 0, finite = true, near = 1, slide = 0, drop = 0, prev = null;
        for (let k = 0, t = 0; t < from + cycle; k++, t += dt) {
            const lim = g.step(dt, "active", inf, 1, act); if (t < from) continue;
            drop = Math.max(drop, lim.drop);
            const P = g.world.P, now = [P.LeftToes, P.RightToes].map(p => p.clone());
            if (prev && !MOVES[move].steps) now.forEach((p, s) => { const y0 = g.rest(s ? "RightToes" : "LeftToes").y; if (p.y < y0 + 1e-4 && prev[s].y < y0 + 1e-4) slide = Math.max(slide, Math.hypot(p.x - prev[s].x, p.z - prev[s].z)); });
            prev = now;
            if (move === "eat") near = Math.min(near, g.held.things[0].tip.distanceTo(g.lips()));
            if (k % every) continue;
            const v = skin(m, inf), [px, pz] = g.place;
            for (let turn = 0; turn < 360; turn += 30) {   // the camera of doll3d.js from all round: 22 degrees, half as wide as high, 5.4 away
                const t = turn * Math.PI / 180, a = g.facing * Math.PI / 180 - t, c = Math.cos(a), s = Math.sin(a), tan = Math.tan(11 * Math.PI / 180) / g.zoom;
                const ox = px * Math.cos(t) - pz * Math.sin(t), oz = pz * Math.cos(t) + px * Math.sin(t); let l = 9, r = -9;
                for (let i = 0; i < v.length; i += 3) {
                    const x = v[i] * c + v[i + 2] * s + ox, z = v[i + 2] * c - v[i] * s + oz, half = (5.4 - z) * tan;
                    if (!Number.isFinite(x + z + v[i + 1])) finite = false;
                    sink = Math.min(sink, v[i + 1] + 0.95); l = Math.min(l, x / (half / 2)); r = Math.max(r, x / (half / 2)); high = Math.max(high, Math.abs(v[i + 1]) / half);
                }
                if (Math.max(-l, r) > wide) { wide = Math.max(-l, r); from_ = turn; }
                off = Math.max(off, Math.abs(l + r) / 2);
            }
        }
        ok(finite && sink > -0.012, `${name} ${bn} ${say ?? move}: nothing below the floor (${(sink * 1000).toFixed(1)} mm)`);
        ok(wide < 1 && high < 1 && off < 0.3, `${name} ${bn} ${say ?? move}: in the picture from all sides (${(wide * 100).toFixed(0)}% of the half width from ${from_} degrees, ${(high * 100).toFixed(0)}% of the height), centred within ${(off * 100).toFixed(0)}%`);
        ok(slide < 0.0015 && drop < 0.03, `${name} ${bn} ${say ?? move}: feet stay put (${(slide * 1000).toFixed(2)} mm per frame) and reach the ground (pelvis lowered ${(drop * 1000).toFixed(1)} mm)`);
        if (move === "eat") ok(near < 0.02, `${name} ${bn} ${say ?? "eat"}: reaches the lips (${(near * 1000).toFixed(0)} mm)`);
    }
    // Drunk: she sways and staggers, but keeps to the floor and the picture. Longer, as no two rounds are the same.
    for (const [bn, inf] of [["lean", LEAN], ["heavy", HEAVY]]) for (const { say, ...what } of [{ move: "walk" }, { move: "idle" }, ...ACTS]) {
        g = fresh(); const { move } = what, dt = 1 / 30, mode = MOVES[move] ? "active" : move, tan = Math.tan(11 * Math.PI / 180), moving = mode === "walk" || MOVES[move]?.steps;
        let sink = 0, wide = 0, high = 0, slide = 0, drop = 0, near = 1, jump = 0, sway = [9, -9], prev = null, hands = null, last = 0;
        for (let k = 0; k < 30 * 24; k++) {
            const lim = g.step(dt, mode, inf, 1, { ...what, emoji: "x" }, 1); if (k < 75) continue;
            drop = Math.max(drop, lim.drop);
            const P = g.world.P, now = [P.LeftToes, P.RightToes].map(p => p.clone()), at = ["Head", "LeftHand", "RightHand"].map(b => P[b].clone());
            if (prev) now.forEach((p, s) => { const y0 = g.rest(s ? "RightToes" : "LeftToes").y; if (p.y < y0 + 1e-4 && prev[s].y < y0 + 1e-4) slide = Math.max(slide, Math.hypot(p.x - prev[s].x, p.z - prev[s].z + (moving ? g.travelled - last : 0))); });
            if (hands) at.forEach((p, i) => jump = Math.max(jump, p.distanceTo(hands[i])));
            prev = now; hands = at; last = g.travelled; sway = [Math.min(sway[0], P.Head.x), Math.max(sway[1], P.Head.x)];
            if (move === "eat") near = Math.min(near, g.held.things[0].tip.distanceTo(g.lips()));
            if (k % 20) continue;
            const v = skin(m, inf), [px, pz] = g.place;
            for (const turn of [0, 90, 150, 180, 330]) {
                const t = turn * Math.PI / 180, a = g.facing * Math.PI / 180 - t, c = Math.cos(a), s = Math.sin(a), ox = px * Math.cos(t) - pz * Math.sin(t), oz = pz * Math.cos(t) + px * Math.sin(t);
                for (let i = 0; i < v.length; i += 3) {
                    const half = (5.4 - (v[i + 2] * c - v[i] * s + oz)) * tan / g.zoom;
                    wide = Math.max(wide, Math.abs(v[i] * c + v[i + 2] * s + ox) / (half / 2)); high = Math.max(high, Math.abs(v[i + 1]) / half); sink = Math.min(sink, v[i + 1] + 0.95);
                }
            }
        }
        const who = `${name} ${bn} drunk ${say ?? move}`;
        ok(sink > -0.015 && slide < 0.003 && drop < 0.045, `${who}: on the floor (${(sink * 1000).toFixed(1)} mm), feet slide ${(slide * 1000).toFixed(2)} mm per frame, pelvis lowered ${(drop * 1000).toFixed(1)} mm`);
        ok(wide < 1 && high < 1, `${who}: in the picture (${(wide * 100).toFixed(0)}% of the half width, ${(high * 100).toFixed(0)}% of the height)`);
        ok(jump < 0.13 && sway[1] - sway[0] > 0.06, `${who}: head sways ${((sway[1] - sway[0]) * 1000).toFixed(0)} mm, no jumps (${(jump * 1000).toFixed(0)} mm per frame at most)`);
        if (move === "eat") ok(near < 0.02, `${who}: still finds the mouth (${(near * 1000).toFixed(0)} mm)`);
    }
    const hics = [0, 0.3, 0.6, 1].map(drunk => { g = fresh(); for (let k = 0; k < 30 * 180; k++) g.step(1 / 30, "idle", {}, 1, null, drunk); return g.hiccups; });
    ok(hics[0] === 0 && hics[1] > 4 && hics[2] > 1.3 * hics[1] && hics[3] > 1.3 * hics[2], `${name}: hiccups in 3 minutes, sober to drunk: ${hics.join(", ")}`);
    // A hiccup is long enough to see, and everything soft shakes after it, the more the softer
    const shaken = inf => {
        g = fresh(); const calm = {}, mx = {}; let count = 0, since = 9, lift = 0, long = 0, runs = 0;
        for (let k = 0; k < 60 * 45; k++) {
            g.step(1 / 60, "idle", inf, 1, null, 0.4);
            since = g.hiccups > count ? 0 : since + 1 / 60; if (g.hiccups > count) { count = g.hiccups; runs++; }
            const up = g.world.D.UpperChest.angleTo(g.world.D.Chest) * 180 / Math.PI;
            if (since < 1) { lift = Math.max(lift, up); long += up > 3 ? 1 / 60 : 0; }
            for (const p of PARTS) { const i = m.bones.findIndex(x => x.name === BONE[p]), d = m.bones[i].position.distanceTo(restPos[i][0]) * 1000, o = since < 1 ? mx : since > 2 && count ? calm : {}; o[p] = Math.max(o[p] ?? 0, d); }
        }
        return { mx, calm, lift, long: long / runs };
    };
    const [firm, soft] = [LEAN, HEAVY].map(shaken), mm = o => PARTS.map(p => `${p} ${o[p].toFixed(1)}`).join(", ");
    ok(soft.long > 0.22 && soft.long < 0.6, `${name}: a hiccup lifts the chest ${soft.lift.toFixed(0)} degrees for ${soft.long.toFixed(2)} s`);
    ok(PARTS.every(p => soft.mx[p] > soft.calm[p] + 1 && soft.mx[p] > 4 && soft.mx[p] > 1.5 * firm.mx[p]), `${name}: a hiccup shakes a heavy body, mm: ${mm(soft.mx)}; lean: ${mm(firm.mx)}; between hiccups: ${mm(soft.calm)}`);
    // Held things are fixed to the hand: they turn with it, and the wrist never turns further than a wrist can
    const watch = (act, inf, see) => {
        g = fresh(); let wrist = 0; const seen = [], { period } = MOVES[act.move];
        for (let k = 0; k < 60 * (1.5 + period); k++) {
            g.step(1 / 60, "active", inf, 1, { emoji: "x", ...act }); if (k < 90) continue;
            for (const s of ["Left", "Right"]) wrist = Math.max(wrist, g.world.D[`${s}Hand`].angleTo(g.world.D[`${s}LowerArm`]) * 180 / Math.PI);
            seen.push(see(g.held?.things));
        }
        return { wrist, seen };
    };
    const axis = (t, ...v) => new Vector3(...v).applyQuaternion(t.q), least = v => Math.min(...v), most = v => Math.max(...v);
    for (const [bn, inf] of [["lean", LEAN], ["heavy", HEAVY]]) {
        const say = `${name} ${bn}`, deg = v => Math.asin(v) * 180 / Math.PI;
        const press = watch({ move: "chest" }, inf, t => most(t.map(q => Math.abs(axis(q, 0, 0, 1).y))));
        ok(deg(most(press.seen)) < 25, `${say} chest: dumbbells stay level (${deg(most(press.seen)).toFixed(0)} degrees at most)`);
        const curl = watch({ move: "arms" }, inf, t => ({ up: t[0].p.y, x: Math.abs(axis(t[0], 0, 0, 1).x) })).seen.sort((a, b) => a.up - b.up);
        ok(curl[0].x < 0.4 && curl.at(-1).x > 0.8, `${say} arms: the dumbbell turns from front to back below (${curl[0].x.toFixed(2)}) to sideways at the top (${curl.at(-1).x.toFixed(2)})`);
        const sip = watch({ move: "eat", drink: true }, inf, t => axis(t[0], 0, 1, 0)), lean = sip.seen.map(v => Math.acos(v.y) * 180 / Math.PI);
        ok(least(lean) < 25 && most(lean) > 35, `${say} drink: upright when held (${least(lean).toFixed(0)} degrees), tipped at the lips (${most(lean).toFixed(0)})`);
        const soup = watch({ move: "eat", bowl: true }, inf, t => Math.acos(axis(t[1], 0, 1, 0).y) * 180 / Math.PI);
        ok(most(soup.seen) < 30, `${say} eat from a bowl: the bowl does not spill (${most(soup.seen).toFixed(0)} degrees)`);
        const turns = ACTS.map(({ say, ...a }) => [say ?? a.move, watch(a, inf, () => 0).wrist]).sort((a, b) => b[1] - a[1])[0];
        ok(turns[1] < 75, `${say}: wrists turn ${turns[1].toFixed(0)} degrees at most (${turns[0]})`);
    }
    g = fresh(); let leap = 0, before = null;   // changing from one move to the next, at the worst moments
    for (let k = 0; k < 900; k++) {
        const list = [...ACTS, { move: "rest" }]; g.step(1 / 60, "active", {}, 1, { ...list[Math.floor(k / 47) % list.length], emoji: "x" });
        const now = ["LeftHand", "RightHand", "Head", "Hips"].map(b => g.world.P[b].clone()); if (before) now.forEach((p, i) => leap = Math.max(leap, p.distanceTo(before[i]))); before = now;
    }
    ok(leap < 0.05, `${name}: no jumps between moves (${(leap * 1000).toFixed(0)} mm per frame at most)`);
    const rates = [15, 30, 60, 144].map(fps => { const h = fresh(); let mx = 0; for (let k = 0; k < fps * 6; k++) { h.step(1 / fps, "walk", HEAVY); if (k > fps * 3) mx = Math.max(mx, m.bones.find(b => b.name === "Belly").position.distanceTo(restPos[m.bones.findIndex(b => b.name === "Belly")][0])); } return mx * 1000; });
    ok(Math.max(...rates) < 1.35 * Math.min(...rates), `${name}: springs do not depend on the frame rate, 15/30/60/144 fps: ${rates.map(r => r.toFixed(1)).join(" / ")} mm`);
    g = fresh(); for (let k = 0; k < 300; k++) g.step(1 / 60, "walk", HEAVY); let s = 0; while (!g.settled && s < 900) { g.step(1 / 60, "still", HEAVY); s++; }
    ok(s < 900, `${name}: comes to rest after walking (${(s / 60).toFixed(1)} s)`);
}
console.log("FAILED", bad);
