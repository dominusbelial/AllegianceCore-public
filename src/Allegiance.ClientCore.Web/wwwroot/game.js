const root = document.getElementById("monogame-host");
const canvas = document.getElementById("canvas");
const loadingScreen = document.getElementById("monogame-loading");
const loadingMessage = document.getElementById("monogame-loading-message");
globalThis.allegianceServer = document.querySelector('meta[name="allegiance-server"]')?.content ?? "";   // tools/br1-web-site.cjs --server
globalThis.allegianceRoute = document.querySelector('meta[name="allegiance-route"]')?.content ?? "";   // … --route
const errorScreen = document.getElementById("monogame-error");
const errorMessage = document.getElementById("monogame-error-message");
const reloadButton = document.getElementById("monogame-reload");

reloadButton.addEventListener("click", () => globalThis.location.reload());

function showError(message) {
    loadingScreen.remove();
    errorMessage.textContent = message;
    errorScreen.hidden = false;
}

// MonoGame's shader compiler gives sampler3D no precision and reads it with texture3D. WebGL2 has no default for the first and not the
// second: the shader of the fire would not compile.
const shaderSource = WebGL2RenderingContext.prototype.shaderSource;
WebGL2RenderingContext.prototype.shaderSource = function (shader, source) {
    return shaderSource.call(this, shader, source.replace(/uniform sampler3D/g, "uniform highp sampler3D").replace(/\btexture3D\(/g, "texture("));
};

// Whoever comes for a battle sees one picture until it is there, not the menu, a black screen and the steps of the join. The game says what
// it is doing, and nothing once there is something to look at or to decide.
async function startIsOver(keys) {
    const battle = /[?&](watch|play)=1/.test(location.search), began = performance.now();
    for (let asked = false; ;) {
        const doing = keys.loading();
        if (doing) { asked = true; loadingMessage.textContent = doing + "   (Esc: menu)"; }
        else if (asked || !battle || performance.now() - began > 2000) return;
        await new Promise(next => setTimeout(next, 100));
    }
}

// Preparing the graphics card's programs took up to 0.75 s in the middle of the first flight. shaders.json lists the programs of a recorded match
// (tools/br1-shaders); they are prepared while the page loads, on a canvas of their own. The browser keeps the results, so the game finds them.
// A program that is missing in the list, or no longer used, costs nothing but its own time.
async function prepareShaders() {
    const answer = await fetch("./shaders.json");
    if (!answer.ok) return;
    const { shaders, programs } = await answer.json(), began = performance.now();
    const gl = new OffscreenCanvas(1, 1).getContext("webgl2"), parallel = gl?.getExtension("KHR_parallel_shader_compile");
    if (!gl) return;
    const made = shaders.map(([type, source]) => {
        const shader = gl.createShader(type);
        gl.shaderSource(shader, source); gl.compileShader(shader);
        return shader;
    });
    const linked = programs.map(([vertex, fragment, inputs]) => {
        const program = gl.createProgram();
        gl.attachShader(program, made[vertex]); gl.attachShader(program, made[fragment]);
        for (const [place, name] of inputs) gl.bindAttribLocation(program, place, name);
        gl.linkProgram(program);
        return program;
    });
    gl.flush();
    if (parallel) for (const program of linked)
        while (!gl.getProgramParameter(program, parallel.COMPLETION_STATUS_KHR)) await new Promise(next => setTimeout(next, 20));
    console.log(`[shaders] ${linked.length} programs prepared in ${Math.round(performance.now() - began)} ms`);
    gl.getExtension("WEBGL_lose_context")?.loseContext();
}
void prepareShaders().catch(error => console.warn(`[shaders] ${error.message}`));

try {
    const { start } = await import("./_monogame/monogame-web-host.js");
    start({
        root,
        canvas,
        onFirstFrame: () => void import("./keys.js").then(async keys => {
            await keys.show();
            await startIsOver(keys);
            loadingScreen.classList.add("leaves");
            setTimeout(() => loadingScreen.remove(), 600);
        }),
        onError: ({ stage, code, message }) => {
            showError(`${stage}: ${code} - ${message}`);
        }
    });
}
catch (error) {
    showError(error instanceof Error ? error.message : `The ${document.title} browser host could not start.`);
}
