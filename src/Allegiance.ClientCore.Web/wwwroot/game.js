const root = document.getElementById("monogame-host");
const canvas = document.getElementById("canvas");
const loadingScreen = document.getElementById("monogame-loading");
const loadingMessage = document.getElementById("monogame-loading-message");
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

try {
    const { start } = await import("./_monogame/monogame-web-host.js");
    start({
        root,
        canvas,
        onStatus: ({ message }) => {
            loadingMessage.textContent = message;
        },
        onFirstFrame: () => {
            loadingScreen.remove();
            void import("./keys.js").then(keys => keys.show());
        },
        onError: ({ stage, code, message }) => {
            showError(`${stage}: ${code} - ${message}`);
        }
    });
}
catch (error) {
    showError(error instanceof Error ? error.message : `The ${document.title} browser host could not start.`);
}
