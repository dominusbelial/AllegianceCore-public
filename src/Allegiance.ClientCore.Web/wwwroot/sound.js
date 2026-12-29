// The page's side of the mixer that runs in the browser's audio thread (sound-mixer.js).
let context, mixer;

/** Resolves to the sample rate. Nothing sounds before the player has pressed a key or a button. */
export async function open() {
    context = new AudioContext({ latencyHint: "interactive" });
    await context.audioWorklet.addModule(new URL("./sound-mixer.js", import.meta.url));
    mixer = new AudioWorkletNode(context, "game-mixer", { numberOfInputs: 0, outputChannelCount: [2] });
    mixer.connect(context.destination);
    const wake = () => { if (context.state !== "running") void context.resume(); };
    for (const event of ["keydown", "pointerdown", "touchend"]) addEventListener(event, wake, { capture: true, passive: true });
    wake();
    globalThis.allegianceSound = { context, mixer };
    return context.sampleRate;
}

export const running = () => context.state === "running";

export function wave(id, samples, rate, channels) {
    const data = new Int16Array(samples.slice().buffer);
    mixer.port.postMessage({ wave: id, data, rate, channels }, [data.buffer]);
}

export function frame(state) {
    const copy = state.slice();
    mixer.port.postMessage(copy, [copy.buffer]);
}
