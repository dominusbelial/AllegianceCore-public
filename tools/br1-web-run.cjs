// br1-web-run.cjs NPM URL OUT STEPS.cjs: opens the web client in headless Chromium (software GL unless CHROME_ARGS says otherwise)
// and runs the steps. Saves the pictures, the whole log and what was measured. STEPS exports async ({ page, shot, key, hold, say, until }) => {}.
const [npm, url, out, steps] = process.argv.slice(2), fs = require('fs'), path = require('path');
const { chromium } = require(path.join(npm, 'node_modules/playwright'));
if (!['localhost', '127.0.0.1'].includes(new URL(url).hostname)) throw Error('Only a server on this machine');
(async () => {
  fs.mkdirSync(out, { recursive: true });
  const packed = (await import(require('url').pathToFileURL(path.join(npm, 'node_modules/@sparticuz/chromium/build/index.js')).href)).default;
  const browser = await chromium.launch({ headless: true, executablePath: process.env.CHROME || await packed.executablePath(),
    args: process.env.CHROME_ARGS?.split(' ') ?? [...packed.args.filter(a => !['--disable-web-security', '--allow-running-insecure-content', '--single-process'].includes(a)), '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
  const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, ignoreHTTPSErrors: true });
  const page = await context.newPage(), log = [], result = { sent: 0, files: 0 }, began = Date.now();
  const network = await context.newCDPSession(page);
  await network.send('Network.enable');
  const names = new Map(); result.large = [];   // [seconds, bytes, file] from 200 KB on
  network.on('Network.requestWillBeSent', e => names.set(e.requestId, e.request.url));
  network.on('Network.loadingFinished', e => {
    result.sent += e.encodedDataLength; result.files++;
    if (e.encodedDataLength > 200000) result.large.push([(Date.now() - began) / 1000, e.encodedDataLength, new URL(names.get(e.requestId)).pathname.split('/').pop()]);
  });
  if (process.env.MBIT) await network.send('Network.emulateNetworkConditions', { offline: false, latency: 30, downloadThroughput: process.env.MBIT * 125000, uploadThroughput: 1250000 });
  page.on('console', c => log.push(((Date.now() - began) / 1000).toFixed(1) + ' ' + c.type() + ': ' + c.text()));
  page.on('pageerror', e => log.push('PAGEERROR ' + e));
  const say = (name, value) => { result[name] = value; console.log(name, JSON.stringify(value)); };
  // Megabytes every 10 s: the program's own memory, and the browser's largest process.
  result.memory = [];
  const watch = setInterval(async () => {
    const wasm = await page.evaluate(() => Math.round(globalThis.getDotnetRuntime(0).localHeapViewU8().length / 1048576)).catch(() => null);
    const largest = require('child_process').execSync('ps -eo rss=,args= | grep "[t]ype=renderer" | sort -n | tail -1').toString().trim().split(' ')[0];
    const gpu = require('child_process').execSync('ps -eo rss=,args= | grep "[t]ype=gpu-process" | sort -n | tail -1').toString().trim().split(' ')[0];
    result.memory.push([Math.round((Date.now() - began) / 1000), wasm, Math.round(largest / 1024), Math.round(gpu / 1024)]);
  }, 10000);
  page.on('crash', () => { log.push('CRASH after ' + (Date.now() - began) + ' ms'); console.log('CRASH', JSON.stringify(result.memory.slice(-3))); });
  const failed = () => page.evaluate(() => { const e = document.getElementById('monogame-error'); return e && !e.hidden ? document.getElementById('monogame-error-message').textContent : null; });
  const wait = ms => page.waitForTimeout(ms);
  const shot = name => page.screenshot({ path: path.join(out, name + '.png'), timeout: 60000 });
  const hold = async (k, ms) => { await page.keyboard.down(k); await wait(ms); await page.keyboard.up(k); };
  const key = async (k, after = 600) => { await hold(k, 200); await wait(after); };
  async function until(pattern, ms = 60000) {   // a line of the log
    const end = Date.now() + ms;
    while (Date.now() < end) {
      const line = log.find(l => pattern.test(l)); if (line) return line;
      const error = await failed(); if (error) throw Error(error);
      await wait(100);
    }
    throw Error('Not in the log: ' + pattern);
  }
  /** Milliseconds between the page's frames. */
  const frames = (count = 240) => page.evaluate(count => new Promise(done => { const t = []; let last; const f = now => { if (last) t.push(now - last); last = now; t.length < count ? requestAnimationFrame(f) : done(t.sort((a, b) => a - b)); }; requestAnimationFrame(f); }), count)
    .then(t => ({ median: +t[t.length >> 1].toFixed(1), p95: +t[Math.floor(t.length * .95)].toFixed(1), worst: +t.at(-1).toFixed(1) }));
  try {
    await page.goto(url);
    if (process.env.READY) for (const end = Date.now() + 240000; Date.now() < end && !await page.evaluate(process.env.READY);) await wait(200);   // the old client
    else await page.waitForFunction(() => !document.getElementById('monogame-loading') || !document.getElementById('monogame-error').hidden, null, { timeout: +(process.env.START_MS ?? 240000) });
    say('firstFrameMs', Date.now() - began); say('firstLoad', { sent: result.sent, files: result.files });
    if (!process.env.READY && await failed()) throw Error(await failed());
    if (!process.env.READY) await page.locator('#canvas').click({ position: { x: 1270, y: 5 } });
    await require(path.resolve(steps))({ page, shot, key, hold, say, until, frames, wait, log, net: result });
  } catch (e) { result.error = String(e); console.log('FAILED', String(e).slice(0, 600)); await shot('failed').catch(() => {}); }
  clearInterval(watch);
  result.late = await page.evaluate(() => globalThis.allegianceContent?.late).catch(() => null);
  result.heap = await page.evaluate(() => performance.memory?.usedJSHeapSize).catch(() => null);
  fs.writeFileSync(path.join(out, 'log.txt'), log.join('\n')); fs.writeFileSync(path.join(out, 'result.json'), JSON.stringify(result, null, 1));
  console.log(`sent ${result.sent} bytes in ${result.files} files; ${result.late?.length} late files`);
  await browser.close(); process.exit(result.error ? 1 : 0);
})().catch(e => { console.error(e); process.exit(1); });
