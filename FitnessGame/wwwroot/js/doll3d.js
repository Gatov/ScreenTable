// 3D renderer for ModelDoll.razor. The GLB carries a humanoid skeleton and the blend shapes
// listed in MorphDrive.cs: whole-body composition plus one per region.
// three.bundle.js is three.js 0.188.0 (core + GLTFLoader + OrbitControls) bundled with esbuild.
import {
    WebGLRenderer, Scene, PerspectiveCamera, HemisphereLight, DirectionalLight, GLTFLoader, OrbitControls
} from "./three.bundle.js";

const VIEWS = { front: [0, 1], side: [1, 0], back: [0, -1] };

export async function createRenderer(canvas, modelUrl) {
    const gltf = await new GLTFLoader().loadAsync(modelUrl);

    const renderer = new WebGLRenderer({ canvas, antialias: true, alpha: true });
    renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
    renderer.setSize(canvas.width, canvas.height, false);

    const scene = new Scene();
    scene.add(new HemisphereLight(0xffffff, 0x9a9aa8, 2.2));
    const key = new DirectionalLight(0xffffff, 1.6);
    key.position.set(1.5, 2, 3);
    scene.add(key, gltf.scene);

    const meshes = [];
    gltf.scene.traverse(o => {
        if (!o.isMesh) return;
        o.frustumCulled = false; // bounds are those of the unmorphed mesh
        meshes.push(o);
    });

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
    let current = {}, frame = 0;

    const api = {
        // influences: { shapeId: value }. With a duration the body eases there from its present shape.
        setMorphs(target, ms = 0) {
            cancelAnimationFrame(frame);
            if (!ms || calm.matches) {
                current = { ...target };
                apply(current);
                return;
            }
            const from = { ...current }, start = performance.now();
            const tick = now => {
                const t = Math.min(1, Math.max(0, (now - start) / ms)), k = t * t * (3 - 2 * t);
                for (const id in target) current[id] = (from[id] ?? 0) + (target[id] - (from[id] ?? 0)) * k;
                apply(current);
                if (t < 1) frame = requestAnimationFrame(tick);
            };
            frame = requestAnimationFrame(tick);
        },
        setView(name) {
            const [x, z] = VIEWS[name];
            camera.position.set(x * 5.4, 0, z * 5.4);
            controls.target.set(0, 0, 0);
            controls.update();
            draw();
        },
        dispose() {
            cancelAnimationFrame(frame);
            controls.dispose();
            renderer.dispose();
        }
    };
    api.setView("front");
    return api;
}
