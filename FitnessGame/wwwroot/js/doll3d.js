// 3D renderer for ModelDoll.razor. The GLB carries a humanoid skeleton and the blend shapes
// listed in MorphDrive.cs: whole-body composition plus one per region.
// three.bundle.js is three.js 0.188.0 (core + GLTFLoader + OrbitControls) bundled with esbuild.
import {
    WebGLRenderer, Scene, PerspectiveCamera, HemisphereLight, DirectionalLight, GLTFLoader, OrbitControls,
    Mesh, CircleGeometry, ShaderMaterial, Group, CylinderGeometry, MeshStandardMaterial, CanvasTexture, SRGBColorSpace, Quaternion, Vector3
} from "./three.bundle.js";
import { createMotion } from "./doll-motion.js";

const DOUBLE_SIDE = 2;   // three.js constant, not in the bundle
const VIEWS = { front: [0, 1], side: [1, 0], back: [0, -1] };

/** A patch of ground: a soft shadow, and marks that pass under her feet while she walks. */
function createFloor() {
    const floor = new Mesh(new CircleGeometry(0.8, 48), new ShaderMaterial({
        transparent: true, depthWrite: false,
        uniforms: { travelled: { value: 0 }, walking: { value: 0 } },
        vertexShader: "varying vec2 p; void main() { p = vec2(position.x, -position.y); gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.); }",
        fragmentShader: `varying vec2 p; uniform float travelled, walking;
            void main() {
                float r = length(p), fade = smoothstep(.8, .25, r), line = abs(fract((p.y + travelled) / .24) - .5) * 2.;
                float mark = smoothstep(.86, .96, line) * walking * .35 * fade, shadow = .5 * exp(-r * r * 11.);
                gl_FragColor = vec4(vec3(.62, .60, .78) * mark / max(mark + shadow, .001), mark + shadow);
            }`
    }));
    floor.rotation.x = -Math.PI / 2;
    floor.position.y = -0.952;
    return floor;
}

/** Dumbbells and food. show() puts them where the hands are. */
export function createProps() {
    const props = new Group(), metal = new MeshStandardMaterial({ color: 0x8a8f9c, roughness: 0.5 }), rubber = new MeshStandardMaterial({ color: 0xff4d7e, roughness: 0.7 });
    const bar = new CylinderGeometry(0.009, 0.009, 0.13, 12), end = new CylinderGeometry(0.032, 0.032, 0.036, 20);
    const bells = [0, 1].map(() => {
        const bell = new Group();
        for (const [shape, material, z] of [[bar, metal, 0], [end, rubber, -0.062], [end, rubber, 0.062]]) {
            const part = new Mesh(shape, material);
            part.rotation.x = Math.PI / 2;
            part.position.z = z;
            bell.add(part);
        }
        return bell;
    });
    // Food is its emoji cut out of a thick board: many thin copies behind each other, so it can turn with the hand
    const picture = document.createElement("canvas"), pen = picture.getContext("2d");
    picture.width = picture.height = 128;
    const texture = new CanvasTexture(picture), LAYERS = 14, THICK = 0.026;
    texture.colorSpace = SRGBColorSpace;
    const disc = new CircleGeometry(0.095, 40);
    // The light must not turn the picture dark when she tilts it
    const face = new MeshStandardMaterial({ map: texture, emissiveMap: texture, emissive: 0xffffff, emissiveIntensity: 0.55, color: 0x777777, roughness: 1, alphaTest: 0.5, side: DOUBLE_SIDE });
    const edge = face.clone();
    edge.emissiveIntensity = 0.3;
    const food = new Group();
    for (let i = 0; i < LAYERS; i++) {
        const layer = new Mesh(disc, i === 0 || i === LAYERS - 1 ? face : edge);
        layer.position.z = (i / (LAYERS - 1) - 0.5) * THICK;
        food.add(layer);
    }
    const spoon = new Group(), scoop = new Mesh(end, metal), handle = new Mesh(bar, metal);
    // It lies from the fist to the tip that goes to the mouth, which is at 0 here
    handle.rotation.x = Math.PI / 2;
    handle.scale.set(0.45, 1, 0.45);
    handle.position.z = -0.075;
    scoop.scale.set(0.5, 0.15, 0.75);
    spoon.add(handle, scoop);
    props.add(...bells, food, spoon);
    let drawn = null;
    const BITES = [[44, 14, 21], [82, 16, 22]];   // x, y, radius in the picture
    const draw = (emoji, bites) => {
        pen.globalCompositeOperation = "source-over";
        pen.clearRect(0, 0, 128, 128);
        pen.font = '88px "Segoe UI Emoji", "Apple Color Emoji", "Noto Color Emoji", sans-serif';
        pen.textAlign = "center";
        pen.textBaseline = "alphabetic";
        // Fonts disagree about where an emoji sits, so go by what will be painted
        const { actualBoundingBoxAscent: up, actualBoundingBoxDescent: down, actualBoundingBoxLeft: left, actualBoundingBoxRight: right } = pen.measureText(emoji);
        pen.fillText(emoji, 64 + (left - right) / 2, 64 + (up - down) / 2);
        pen.globalCompositeOperation = "destination-out";
        for (const [x, y, r] of BITES.slice(0, bites))
            for (const [dx, dy] of [[-0.62, 0], [0, 0.35], [0.62, 0]]) {   // teeth
                pen.beginPath();
                pen.arc(x + dx * r, y + dy * r, r * 0.72, 0, Math.PI * 2);
                pen.fill();
            }
        texture.needsUpdate = true;
    };
    return {
        props,
        /** held: see createMotion in doll-motion.js */
        show(held) {
            const find = what => held?.things.filter(t => t.what === what) ?? [];
            const put = (o, thing, size) => {
                o.visible = !!thing && size > 0;
                if (!o.visible) return;
                o.position.copy(thing.p);
                o.quaternion.copy(thing.q);
                o.scale.setScalar(Math.max(0.001, size));
            };
            const weights = find("weights"), meal = held?.things.find(t => ["bite", "drink", "bowl"].includes(t.what)), tool = find("spoon")[0];
            bells.forEach((bell, i) => put(bell, weights[i], held?.shown));
            put(food, meal, held && held.bites < 3 ? held.shown * held.left : 0);
            put(spoon, tool, held?.shown);
            if (tool) {
                spoon.position.copy(tool.tip);
                spoon.quaternion.copy(new Quaternion().setFromUnitVectors(new Vector3(0, 0, 1), tool.tip.clone().sub(tool.p).normalize()));
            }
            if (!food.visible) return;
            const { emoji } = held.act, wanted = emoji + held.bites;
            if (wanted !== drawn) {
                draw(emoji, held.bites);
                drawn = wanted;
            }
        },
        dispose() {
            for (const o of [bar, end, disc, metal, rubber, texture, face, edge]) o.dispose();
        }
    };
}

// gait: see createMotion in doll-motion.js
export async function createRenderer(canvas, modelUrl, gait) {
    const loader = new GLTFLoader();
    const load = async url => {
        const file = await fetch(url, { cache: "no-cache" });   // asks whether the kept copy is still the current one
        if (!file.ok) throw new Error(`${url}: ${file.status}`);
        return (await loader.parseAsync(await file.arrayBuffer(), "")).scene;
    };
    let body = await load(modelUrl);

    const renderer = new WebGLRenderer({ canvas, antialias: true, alpha: true });
    renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
    renderer.setSize(canvas.width, canvas.height, false);

    const scene = new Scene();
    scene.add(new HemisphereLight(0xffffff, 0x9a9aa8, 2.2));
    const key = new DirectionalLight(0xffffff, 1.6);
    key.position.set(1.5, 2, 3);
    const floor = createFloor(), hands = createProps(), stage = new Group();   // the stage turns, the light stays
    stage.add(body, floor, hands.props);
    scene.add(key, stage);

    const meshesOf = root => {
        const found = [];
        root.traverse(o => {
            if (!o.isMesh) return;
            o.frustumCulled = false; // bounds are those of the unmorphed mesh
            found.push(o);
        });
        return found;
    };
    let meshes = meshesOf(body), motion = createMotion(body, gait);
    const free = () => {
        for (const m of meshes) {
            m.geometry.dispose();
            m.skeleton?.dispose();
            for (const v of Object.values(m.material)) if (v?.isTexture) v.dispose();
            m.material.dispose();
        }
    };

    const camera = new PerspectiveCamera(22, canvas.width / canvas.height, 0.1, 50);
    const controls = new OrbitControls(camera, canvas);
    controls.enablePan = false;
    controls.minDistance = 1.5;
    controls.maxDistance = 9;
    const draw = () => renderer.render(scene, camera);
    controls.addEventListener("change", draw);

    const apply = influences => {
        for (const m of meshes)
            for (const [id, v] of Object.entries(influences)) {
                if (id.includes(".")) continue;   // "jiggle.butt" and the like are for the springs
                const i = m.morphTargetDictionary?.[id];
                if (i === undefined) throw new Error(`Model has no blend shape "${id}"`);
                m.morphTargetInfluences[i] = v;
            }
        draw();
    };
    const calm = window.matchMedia("(prefers-reduced-motion: reduce)");
    let current = {}, easing = null, mode = calm.matches ? "still" : "active", act = null, bounce = 1, drunk = 0;
    let frame = 0, last = 0, disposed = false;

    // One loop drives both the change of shape and the movement; it stops when nothing moves.
    const tick = now => {
        const dt = Math.min(0.05, Math.max(0, (now - last) / 1000));
        last = now;
        if (easing) {
            const k = 1 - Math.exp(-4 * dt * 1000 / easing.ms);
            let left = 0;
            for (const id in easing.to) {
                current[id] = (current[id] ?? 0) + (easing.to[id] - (current[id] ?? 0)) * k;
                left = Math.max(left, Math.abs(easing.to[id] - current[id]));
            }
            if (left < 1e-4) {
                current = { ...easing.to };
                easing = null;
            }
        }
        motion.step(dt, mode, current, bounce, act, drunk);
        stage.rotation.y = motion.facing * Math.PI / 180;
        const [x, z] = motion.place;
        stage.position.set(x, 0, z);
        if (camera.zoom !== motion.zoom) {
            camera.zoom = motion.zoom;
            camera.updateProjectionMatrix();
        }
        hands.show(motion.held);
        floor.material.uniforms.travelled.value = motion.travelled;
        floor.material.uniforms.walking.value = motion.walking;
        apply(current);
        frame = easing || mode !== "still" || !motion.settled ? requestAnimationFrame(tick) : 0;
    };
    const run = () => {
        if (frame || disposed) return;
        last = performance.now();
        frame = requestAnimationFrame(tick);
    };

    const api = {
        // influences: { shapeId: value }, and "jiggle.<part>" and "firm.<part>" for the springs. With a duration the body follows smoothly and is
        // nearly there after ms. The target may move on before that.
        setMorphs(target, ms = 0) {
            if (!ms || calm.matches) {
                easing = null;
                current = { ...target };
            } else easing = { to: target, ms };
            run();
        },
        // "still", "idle", "walk" or "active" (does what setAct says). Starts as "still" for people who asked their system for less motion.
        motion: () => mode,
        setMotion(name) {
            mode = name;
            run();
        },
        // { move, emoji, drink, bowl }, see doll-moves.js. An unknown move is resting.
        setAct(next) {
            act = next;
            run();
        },
        // How much of the soft-body movement shows: 0 none, 1 natural
        setBounce(amount) {
            bounce = amount;
            run();
        },
        // 0 sober, 1 hardly standing. Shows in everything but "still".
        setDrunk(amount) {
            drunk = amount;
            run();
        },
        // Swaps the body and keeps the camera and the present shape. The old one stays until the new one is ready.
        async setModel(url, gait) {
            const next = await load(url);
            if (disposed) return;
            stage.remove(body);
            free();
            body = next;
            meshes = meshesOf(body);
            motion = createMotion(body, gait);
            stage.add(body);
            run();
        },
        setView(name) {
            const [x, z] = VIEWS[name];
            camera.position.set(x * 5.4, 0, z * 5.4);
            controls.target.set(0, 0, 0);
            controls.update();
            draw();
        },
        dispose() {
            disposed = true;
            cancelAnimationFrame(frame);
            controls.dispose();
            free();
            hands.dispose();
            floor.geometry.dispose();
            floor.material.dispose();
            renderer.dispose();
        }
    };
    run();
    api.setView("front");
    return api;
}
