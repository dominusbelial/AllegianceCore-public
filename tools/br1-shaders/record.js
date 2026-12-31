// BR1 — records the graphics programs a page builds. Run it in the page before the game's own scripts (Playwright: addInitScript), play a match,
// then write JSON.stringify(shaderRecord()) to shaders.json beside index.html. game.js prepares them at the next visit while the page loads.
(() => {
    const gl = WebGL2RenderingContext.prototype, shaders = [], numbers = new Map(), programs = new Map(), of = new WeakMap(), parts = new WeakMap(), inputs = new WeakMap();
    const wrap = (name, before) => { const native = gl[name]; gl[name] = function (...args) { before(...args); return native.apply(this, args); }; };
    const types = new WeakMap(), create = gl.createShader;
    gl.createShader = function (type) { const shader = create.call(this, type); types.set(shader, type); return shader; };
    wrap("shaderSource", (shader, source) => of.set(shader, source));
    wrap("attachShader", (program, shader) => parts.set(program, [...(parts.get(program) ?? []), shader]));
    wrap("bindAttribLocation", (program, place, name) => inputs.set(program, [...(inputs.get(program) ?? []), [place, name]]));
    const number = shader => {
        const key = types.get(shader) + of.get(shader);
        if (!numbers.has(key)) { numbers.set(key, shaders.length); shaders.push([types.get(shader), of.get(shader)]); }
        return numbers.get(key);
    };
    wrap("linkProgram", program => {
        const two = parts.get(program).toSorted((a, b) => types.get(b) - types.get(a));   // vertex 35633 before fragment 35632
        const made = [number(two[0]), number(two[1]), inputs.get(program) ?? []];
        programs.set(JSON.stringify(made), made);
    });
    globalThis.shaderRecord = () => ({ shaders, programs: [...programs.values()] });
})();
