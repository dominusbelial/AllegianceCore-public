// Fullscreen with every key for the game, and buttons for the keys a browser may keep to itself.
// A button presses the key its action has in the game's own controls, so everything behind it is the game's.
const root = document.getElementById("monogame-host");
const canvas = document.getElementById("canvas");
const bar = document.getElementById("page-bar");
const panel = document.getElementById("page-panel");

let game;
const exported = async () => game ??= (await globalThis.getDotnetRuntime(0).getAssemblyExports("Allegiance.ClientCore.Web")).Allegiance.ClientCore.Web.PageKeys;

const NAMES = { OemComma: "Comma", OemPeriod: "Period", OemQuestion: "Slash", OemMinus: "Minus", OemPlus: "Equal", OemTilde: "Backquote", OemSemicolon: "Semicolon",
    OemQuotes: "Quote", OemOpenBrackets: "BracketLeft", OemCloseBrackets: "BracketRight", OemPipe: "Backslash", Up: "ArrowUp", Down: "ArrowDown", Left: "ArrowLeft", Right: "ArrowRight",
    Back: "Backspace", Add: "NumpadAdd", Subtract: "NumpadSubtract", Multiply: "NumpadMultiply", Divide: "NumpadDivide", Decimal: "NumpadDecimal" };
const codeOf = key => NAMES[key] ?? (/^[A-Z]$/.test(key) ? "Key" + key : /^D\d$/.test(key) ? "Digit" + key[1] : /^NumPad\d$/.test(key) ? "Numpad" + key[6] : key);
const MODIFIERS = { Control: ["ControlLeft", "Control"], Shift: ["ShiftLeft", "Shift"], Alt: ["AltLeft", "Alt"] };

/** Presses and lets go of the key that the action has now. */
export async function press(action) {
    const keys = (await exported()).KeyOf(action).split("+").filter(k => k);
    if (keys.length === 0) return false;
    const held = { ctrlKey: keys.includes("Control"), shiftKey: keys.includes("Shift"), altKey: keys.includes("Alt") };
    const send = (type, name) => {
        const [code, key] = MODIFIERS[name] ?? [codeOf(name), name.length === 1 ? name.toLowerCase() : name];
        canvas.dispatchEvent(new KeyboardEvent(type, { code, key, bubbles: true, cancelable: true, ...held }));
    };
    canvas.focus();
    keys.forEach(k => send("keydown", k));
    // Long enough for one frame of a slow machine.
    await new Promise(done => setTimeout(done, 150));
    keys.reverse().forEach(k => send("keyup", k));
    return true;
}

/** Fullscreen, and in browsers that can do it Escape, F11 and Ctrl+W then belong to the game too (hold Escape to leave). */
export async function fullscreen() {
    if (document.fullscreenElement) { await document.exitFullscreen(); return; }
    await root.requestFullscreen({ navigationUI: "hide" });
    canvas.focus();
}
document.addEventListener("fullscreenchange", () => {
    if (document.fullscreenElement) navigator.keyboard?.lock?.().catch(() => { });
    else navigator.keyboard?.unlock?.();
});

bar.addEventListener("click", async event => {
    const button = event.target.closest("button");
    if (!button) return;
    if (button.id === "page-open") panel.hidden = !panel.hidden;
    else if (button.id === "page-full") await fullscreen();
    else if (button.id === "page-watch") (await exported()).Watch();
    else await press(button.dataset.action);
    if (button.id !== "page-open") canvas.focus();
});

// Alt with a letter, an arrow or Home opens the browser's own menus and pages (Alt+E, Alt+F, Alt+D, Alt+Left); in the game it is the
// game's. AltGr stays: it writes characters. New tab, new window and close tab (Ctrl+T, Ctrl+N, Ctrl+W) are the browser's outside full screen,
// no page may take them; the buttons do the same.
for (const type of ["keydown", "keyup"])
    addEventListener(type, event => {
        if (!event.target.closest?.("input, textarea") && (event.altKey || event.key === "Alt") && !event.getModifierState("AltGraph")) event.preventDefault();
    }, { capture: true });

addEventListener("beforeunload", event => { if (game?.MayNotClose()) event.preventDefault(); });

/** After the first picture: the game can be asked now. */
export async function show() {
    await exported();
    bar.hidden = false;
    setInterval(tellViewer, 500);
}

/** What the game is still loading or waiting for; empty when it has something to show. */
export const loading = () => game.Loading();

// A button pressed on the picture belongs to it until it is let go, also when that happens over a page button or outside the window;
// else the game never hears of it and goes on firing.
canvas.addEventListener("pointerdown", event => { try { canvas.setPointerCapture(event.pointerId); } catch { } });

// Who came through the watch link sees a battle at once, but not how to join it, and hears nothing: a browser keeps a page silent until the first
// click or key.
const viewer = document.getElementById("page-viewer"), take = document.getElementById("page-take"), silent = document.getElementById("page-silent");
function tellViewer() {
    const watching = game.IsWatching(), sound = globalThis.allegianceSound?.context;
    take.hidden = !watching;
    silent.hidden = !watching || !sound || sound.state === "running";
    viewer.hidden = take.hidden && silent.hidden;
}
take.addEventListener("click", () => { game.Watch(); canvas.focus(); tellViewer(); });
