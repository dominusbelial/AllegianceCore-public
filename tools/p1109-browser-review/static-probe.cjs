// Run against the caller's P1047 static server. No external origin is required.
const fs = require('node:fs');
const path = require('node:path');
const {pathToFileURL} = require('node:url');
const {networkInterfaces} = require('node:os');

async function measureWorker(input) {
  const started = performance.now();
  const worker = new Worker('./worker/probe.js', {type:'module'});
  function next() {
    return new Promise((resolve, reject) => {
      worker.onmessage = ({data}) => data.error ? reject(Error(data.error)) : resolve(data);
      worker.onerror = event => reject(Error(event.message));
    });
  }
  try {
    const ready = await next(), startup = performance.now() - started;
    const inputs = input.map(s => Uint8Array.from(atob(s), c => c.charCodeAt(0)));
    let reply = next();
    worker.postMessage(inputs, inputs.map(array => array.buffer));
    const sim = await reply;
    let buffer = new ArrayBuffer(820);
    const times = [];
    for (let i = 0; i < 210; i++) {
      reply = next();
      const t = performance.now();
      worker.postMessage(buffer, [buffer]);
      buffer = await reply;
      if (i >= 10) times.push(performance.now() - t);
    }
    times.sort((a, b) => a - b);
    return {isolated:crossOriginIsolated, startup, ready, sim,
      rttMean:times.reduce((a,b) => a+b, 0) / times.length, rtt95:times[189],
      pageMemory:Blazor.runtime.Module.HEAPU8.buffer.byteLength};
  } finally { worker.terminate(); }
}

async function main() {
  const port = Number(process.argv[2]);
  if (!Number.isInteger(port) || port < 1 || port > 65535) throw Error('Supply the owned static server port');
  const address = Object.values(networkInterfaces()).flat().find(i => i.internal && i.family === 'IPv4').address;
  const base = new URL('http://' + address + ':' + port);
  const modules = path.join(process.env.NPM, 'node_modules');
  const launcher = (await import(pathToFileURL(path.join(modules,'@sparticuz/chromium/build/index.js')))).default;
  // Use normal origin isolation and SAB policy for the architecture comparison.
  const omit = ['--disable-web-security','--allow-running-insecure-content','--enable-features=SharedArrayBuffer',
    '--single-process','--disable-site-isolation-trials'];
  const launchArgs = launcher.args.filter(arg => !omit.includes(arg) && !arg.includes('IsolateOrigins'));
  const browser = await require(path.join(modules,'playwright')).chromium.launch({
    executablePath:await launcher.executablePath(),
    args:[...launchArgs,
      '--disable-background-networking','--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE '+address]
  });
  try {
    const page = await browser.newPage({viewport:{width:1280,height:800}});
    await page.route('**/*', route => new URL(route.request().url()).origin === base.origin ? route.continue() : route.abort());
    page.on('console', msg => { if (msg.type() === 'error') console.error(msg.text().slice(0,350)); });
    page.on('pageerror', error => console.error(String(error).slice(0,350)));
    await page.goto(new URL('/play/preview/menu.html',base).href);
    if (process.argv[3] === '--menu-only') {
      console.log(JSON.stringify(await page.evaluate(() => ({
        isolated:crossOriginIsolated, sharedArrayBuffer:typeof SharedArrayBuffer !== 'undefined'
      }))));
    }
    await page.waitForFunction(() => window.preview?.measurements.firstFrameMs != null || document.getElementById('retry'), null, {timeout:60000});
    if (await page.locator('#retry').count()) throw Error(await page.locator('#retry').locator('..').innerText());
    if (process.argv[3] === '--menu-only') {
      console.log(await page.evaluate(() => JSON.stringify({isolated:crossOriginIsolated,
        firstFrame:preview.measurements.firstFrameMs,
        shared:typeof SharedArrayBuffer !== 'undefined' && Blazor.runtime.Module.HEAPU8.buffer instanceof SharedArrayBuffer,
        memory:Blazor.runtime.Module.HEAPU8.buffer.byteLength})));
      return;
    }
    const inputs = ['PCore001.igc','XXV_simple.igc'].map(file =>
      fs.readFileSync(path.join(process.env.ALLEGIANCE_ARTWORK_PATH,file)).toString('base64'));
    console.log(JSON.stringify(await page.evaluate(measureWorker, inputs)));
  } finally { await browser.close(); }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
