// The game reads its files at once, from the page's own file system. Packs fill that ahead of time. A file that no pack has
// brought is still there with its right size, and the first read of it waits for the server: slower, never wrong.
let index, fileSystem;
const nodes = new Map(), late = [];

/** Registers every file; none is loaded yet. Returns the version of the site. */
export async function open() {
    fileSystem = globalThis.getDotnetRuntime(0).Module.FS;
    index = await (await fetched("content.json")).json();
    for (const [path, size, hash] of index.files) {
        const slash = path.lastIndexOf("/");
        fileSystem.mkdirTree("/Content/" + path.slice(0, Math.max(0, slash)));
        const node = fileSystem.create("/Content/" + path, 0o666) && fileSystem.lookupPath("/Content/" + path).node;
        register(path, node, node.stream_ops, size, hash);
    }
    globalThis.allegianceContent = { late };
    return index.version;
}

/** The file is known, with its size; its bytes come when it is read or asked for. */
function register(path, node, reading, size, hash) {
    node.stream_ops = { ...reading, read(...at) { bring(path); return reading.read(...at); }, mmap(...at) { bring(path); return reading.mmap(...at); } };
    Object.defineProperty(node, "usedBytes", { configurable: true, get: () => size });
    nodes.set(path, { node, reading, size, hash });
}

/** Loads one pack; resolves to false when the site has none of that name. */
export async function stage(name) {
    const pack = index.packs[name];
    if (!pack) return false;
    const bytes = await carried("packs/" + pack.hash);
    let at = 0;
    for (const number of pack.files) {
        const [path, size] = index.files[number];
        put(path, bytes.slice(at, at += size));
    }
    return true;
}

const coming = new Set();

/** Has the file come? The first question about one that has not sends for it. */
export function here(path) {
    const file = nodes.get(path);
    if (!file) return true;
    if (!coming.has(path)) {
        coming.add(path);
        carried("packs/" + file.hash).then(bytes => put(path, bytes))
            .catch(error => { console.warn(`[content] ${path}: ${error.message}`); setTimeout(() => coming.delete(path), 5000); });
    }
    return false;
}

/** Read once and given back: the new ships and planets. */
const newLook = path => path.startsWith("planets/") || path.startsWith("remodel/");

/** A quiet line while the world changes over to the new look around the player. */
export function showNewLook(percent) {
    const line = document.getElementById("page-progress");
    line.hidden = percent >= 100;
    line.firstElementChild.style.width = percent + "%";
    line.lastElementChild.textContent = `New look ${percent}%`;
}

/** The game has read a large file and does not need it again soon. */
export function letGo(path) {
    const file = given.get(path);
    if (!file) return;
    given.delete(path); coming.delete(path);
    file.node.contents = new Uint8Array(0);
    register(path, file.node, file.reading, file.size, file.hash);
}

const given = new Map();   // large files that can be let go

function put(path, bytes) {
    const file = nodes.get(path);
    if (!file) return;
    if (bytes.length !== file.size) throw Error("wrong size: " + path);
    nodes.delete(path);
    if (newLook(path)) given.set(path, file);
    file.node.contents = bytes;
    file.node.stream_ops = file.reading;
    Object.defineProperty(file.node, "usedBytes", { configurable: true, writable: true, value: bytes.length });
}

function bring(path) {
    const file = nodes.get(path);
    if (!file) return;
    const began = performance.now(), request = new XMLHttpRequest();
    // ?now, an address of its own: the browser can make a second request for one address wait until the first has been stored.
    request.open("GET", `packs/${file.hash}?now`, false);
    request.overrideMimeType("text/plain; charset=x-user-defined");   // the only way to read bytes in a waiting request
    request.send();
    if (request.status !== 200) throw Error(`${path}: HTTP ${request.status}`);
    const text = request.responseText, bytes = new Uint8Array(text.length);
    for (let i = 0; i < text.length; i++) bytes[i] = text.charCodeAt(i);
    put(path, bytes);
    late.push([path, bytes.length, Math.round(performance.now() - began)]);
}

async function fetched(path) {
    const response = await fetch(path);
    if (!response.ok) throw Error(`${path}: HTTP ${response.status}`);
    return response;
}

// A second thread does the downloading. This one stands still while bring() waits for a file; downloads of its own would then
// not be read, fill up the one connection to the server and keep that very file from arriving: both would wait for good.
const carrier = new Worker("carrier.js"), waiting = new Map();
let orders = 0;
carrier.onmessage = ({ data: [order, bytes, error] }) => {
    const { resolve, reject } = waiting.get(order);
    waiting.delete(order);
    bytes ? resolve(new Uint8Array(bytes)) : reject(Error(error));
};
carrier.onerror = event => { for (const { reject } of waiting.values()) reject(Error("carrier: " + event.message)); waiting.clear(); };

/** The bytes of a file of the site. */
const carried = path => new Promise((resolve, reject) => {
    waiting.set(++orders, { resolve, reject });
    carrier.postMessage([orders, path]);
});

/** Decodes an Ogg file of the site with the browser's own decoder: { rate, channels, samples } with 16-bit samples. */
export async function decode(path) {
    const [, , hash] = index.files.find(file => file[0] === path);
    const packed = (await carried("packs/" + hash)).buffer;
    const sound = await new OfflineAudioContext(2, 1, 44100).decodeAudioData(packed);
    const channels = Math.min(2, sound.numberOfChannels), samples = new Int16Array(sound.length * channels);
    for (let c = 0; c < channels; c++) {
        const from = sound.getChannelData(c);
        for (let i = 0; i < from.length; i++) samples[i * channels + c] = Math.max(-1, Math.min(1, from[i])) * 32767;
    }
    return { rate: sound.sampleRate, channels, samples: new Uint8Array(samples.buffer) };
}

export const lengthOf = sound => sound.samples.length;
export const copy = (sound, to) => to.set(sound.samples);

// ---- the player's settings: the game writes files, the browser keeps them for the next visit ----
const profileKey = "allegiance-profile", largestProfileFile = 256 * 1024;
const notKept = ["game-passwords.json", "session-performance.json"];   // no password in the browser's storage
let kept;

/** Puts the kept files back under the folder and keeps every later change. */
export function openProfile(folder) {
    fileSystem.mkdirTree(folder);
    try {
        kept = localStorage.getItem(profileKey);
        for (const [path, text] of Object.entries(JSON.parse(kept ?? "{}"))) {
            fileSystem.mkdirTree(folder + path.slice(0, path.lastIndexOf("/")));
            fileSystem.writeFile(folder + path, text);
        }
    } catch (error) { console.warn("[profile] starting with the normal settings: " + error); }
    const keep = () => {
        const files = {};
        const walk = at => {
            for (const name of fileSystem.readdir(folder + at).sort()) {
                if (name === "." || name === "..") continue;
                const path = at + "/" + name, { mode, size } = fileSystem.stat(folder + path);
                if (fileSystem.isDir(mode)) walk(path);
                else if (name.endsWith(".json") && !notKept.includes(name) && size <= largestProfileFile) files[path] = fileSystem.readFile(folder + path, { encoding: "utf8" });
            }
        };
        try {
            walk("");
            const now = JSON.stringify(files);
            if (now !== kept) localStorage.setItem(profileKey, kept = now);
        } catch (error) { console.warn("[profile] the settings are not kept: " + error); }
    };
    setInterval(keep, 2000);
    addEventListener("pagehide", keep);
}
