// 3D renderer for ModelDoll.razor. The GLB carries a humanoid skeleton and the blend shapes
// listed in MorphDrive.cs: whole-body composition plus one per region.
// three.bundle.js is three.js 0.188.0 (core + GLTFLoader + OrbitControls) bundled with esbuild.
import {
    WebGLRenderer, Scene, PerspectiveCamera, HemisphereLight, DirectionalLight, GLTFLoader, OrbitControls,
    Mesh, CircleGeometry, ShaderMaterial
} from "./three.bundle.js";
import { createMotion } from "./doll-motion.js";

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

// gait: see createMotion in doll-motion.js
export async function createRenderer(canvas, modelUrl, gait) {
    const loader = new GLTFLoader();
    let body = (await loader.loadAsync(modelUrl)).scene;

    const renderer = new WebGLRenderer({ canvas, antialias: true, alpha: true });
    renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
    renderer.setSize(canvas.width, canvas.height, false);

    const scene = new Scene();
    scene.add(new HemisphereLight(0xffffff, 0x9a9aa8, 2.2));
    const key = new DirectionalLight(0xffffff, 1.6);
    key.position.set(1.5, 2, 3);
    const floor = createFloor();
    scene.add(key, body, floor);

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
                const i = m.morphTargetDictionary?.[id];
                if (i === undefined) throw new Error(`Model has no blend shape "${id}"`);
                m.morphTargetInfluences[i] = v;
            }
        draw();
    };
    const calm = window.matchMedia("(prefers-reduced-motion: reduce)");
    let current = {}, easing = null, mode = calm.matches ? "still" : "idle", bounce = 1;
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
        motion.step(dt, mode, current, bounce);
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
        // influences: { shapeId: value }. With a duration the body follows smoothly and is
        // nearly there after ms. The target may move on before that.
        setMorphs(target, ms = 0) {
            if (!ms || calm.matches) {
                easing = null;
                current = { ...target };
            } else easing = { to: target, ms };
            run();
        },
        // "still", "idle" or "walk". Starts as "still" for people who asked their system for less motion.
        motion: () => mode,
        setMotion(name) {
            mode = name;
            run();
        },
        // How much of the soft-body movement shows: 0 none, 1 natural
        setBounce(amount) {
            bounce = amount;
            run();
        },
        // Swaps the body and keeps the camera and the present shape. The old one stays until the new one is ready.
        async setModel(url, gait) {
            const next = (await loader.loadAsync(url)).scene;
            if (disposed) return;
            scene.remove(body);
            free();
            body = next;
            meshes = meshesOf(body);
            motion = createMotion(body, gait);
            scene.add(body);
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
            floor.geometry.dispose();
            floor.material.dispose();
            renderer.dispose();
        }
    };
    run();
    api.setView("front");
    return api;
}
