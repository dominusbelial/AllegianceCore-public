// The thread that downloads for content.js, and why there is one: see there.
onmessage = async ({ data: [order, path] }) => {
    try {
        const response = await fetch(path);
        if (!response.ok) throw Error(`${path}: HTTP ${response.status}`);
        const bytes = await response.arrayBuffer();
        postMessage([order, bytes], [bytes]);
    } catch (error) { postMessage([order, null, error.message]); }
};
