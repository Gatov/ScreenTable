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
    for (const move of Object.keys(MOVES)) for (const [bn, inf] of [["lean", LEAN], ["heavy", HEAVY]]) {
        g = fresh(); const dt = 1 / 30, act = { move, emoji: "x" }, cycle = MOVES[move].period * (move === "eat" ? 1 : 1 + 0.25 * (bn === "heavy"));
        const from = Math.ceil(1.5 / cycle) * cycle, every = Math.max(1, Math.round(cycle / dt / 6));
        let sink = 0, wide = 0, high = 0, finite = true, near = 1, slide = 0, drop = 0, prev = null;
        for (let k = 0, t = 0; t < from + cycle; k++, t += dt) {
            const lim = g.step(dt, "active", inf, 1, act); if (t < from) continue;
            drop = Math.max(drop, lim.drop);
            const P = g.world.P, now = [P.LeftToes, P.RightToes].map(p => p.clone());
            if (prev && !MOVES[move].steps) now.forEach((p, s) => { const y0 = g.rest(s ? "RightToes" : "LeftToes").y; if (p.y < y0 + 1e-4 && prev[s].y < y0 + 1e-4) slide = Math.max(slide, Math.hypot(p.x - prev[s].x, p.z - prev[s].z)); });
            prev = now;
            if (move === "eat") near = Math.min(near, g.held.hands[0].p.distanceTo(g.lips()));
            if (k % every) continue;
            const v = skin(m, inf), a = g.facing * Math.PI / 180;
            for (let i = 0; i < v.length; i += 3) {   // the front camera of doll3d.js: 22 degrees, half as wide as high, 5.4 away
                const x = v[i] * Math.cos(a) + v[i + 2] * Math.sin(a) + g.shift, z = v[i + 2] * Math.cos(a) - v[i] * Math.sin(a), half = (5.4 - z) * Math.tan(11 * Math.PI / 180);
                if (!Number.isFinite(x + z + v[i + 1])) finite = false;
                sink = Math.min(sink, v[i + 1] + 0.95); wide = Math.max(wide, Math.abs(x) / (half / 2)); high = Math.max(high, Math.abs(v[i + 1]) / half);
            }
        }
        ok(finite && sink > -0.012, `${name} ${bn} ${move}: nothing below the floor (${(sink * 1000).toFixed(1)} mm)`);
        ok(wide < 1 && high < 1, `${name} ${bn} ${move}: stays in the picture (${(wide * 100).toFixed(0)}% of the width, ${(high * 100).toFixed(0)}% of the height)`);
        ok(slide < 0.0015 && drop < 0.03, `${name} ${bn} ${move}: feet stay put (${(slide * 1000).toFixed(2)} mm per frame) and reach the ground (pelvis lowered ${(drop * 1000).toFixed(1)} mm)`);
        if (move === "eat") ok(near < 0.06, `${name} ${bn}: food reaches the lips (${(near * 1000).toFixed(0)} mm)`);
    }
    g = fresh(); let leap = 0, before = null;   // changing from one move to the next, at the worst moments
    for (let k = 0; k < 900; k++) {
        const list = [...Object.keys(MOVES), "rest"]; g.step(1 / 60, "active", {}, 1, { move: list[Math.floor(k / 47) % list.length], emoji: "x" });
        const now = ["LeftHand", "RightHand", "Head", "Hips"].map(b => g.world.P[b].clone()); if (before) now.forEach((p, i) => leap = Math.max(leap, p.distanceTo(before[i]))); before = now;
    }
    ok(leap < 0.05, `${name}: no jumps between moves (${(leap * 1000).toFixed(0)} mm per frame at most)`);
    const rates = [15, 30, 60, 144].map(fps => { const h = fresh(); let mx = 0; for (let k = 0; k < fps * 6; k++) { h.step(1 / fps, "walk", HEAVY); if (k > fps * 3) mx = Math.max(mx, m.bones.find(b => b.name === "Belly").position.distanceTo(restPos[m.bones.findIndex(b => b.name === "Belly")][0])); } return mx * 1000; });
    ok(Math.max(...rates) < 1.35 * Math.min(...rates), `${name}: springs do not depend on the frame rate, 15/30/60/144 fps: ${rates.map(r => r.toFixed(1)).join(" / ")} mm`);
    g = fresh(); for (let k = 0; k < 300; k++) g.step(1 / 60, "walk", HEAVY); let s = 0; while (!g.settled && s < 900) { g.step(1 / 60, "still", HEAVY); s++; }
    ok(s < 900, `${name}: comes to rest after walking (${(s / 60).toFixed(1)} s)`);
}
console.log("FAILED", bad);
