// br1-web-menu.cjs NPM SITE OUT [--gpu]: starts the published web trial, walks the menu with keys, saves pictures and the whole log.
const [npm, dir, out] = process.argv.slice(2), http = require('http'), fs = require('fs'), path = require('path'), zlib = require('zlib');
const need = m => require(path.join(npm, 'node_modules', m));
const types = { '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.wasm': 'application/wasm', '.json': 'application/json', '.svg': 'image/svg+xml' };
(async () => {
  fs.mkdirSync(out, { recursive: true });
  const sent = { program: 0, content: 0, files: 0 };
  const server = http.createServer((q, r) => {
    const file = path.join(dir, decodeURIComponent(q.url.split('?')[0]).replace(/\/$/, '/index.html'));
    if (!path.resolve(file).startsWith(path.resolve(dir)) || !fs.existsSync(file)) { r.writeHead(404); return r.end(); }
    const gz = fs.existsSync(file + '.br'), data = fs.readFileSync(gz ? file + '.br' : file);
    sent[q.url.startsWith('/Content/') ? 'content' : 'program'] += data.length; sent.files++;
    r.writeHead(200, { 'content-type': types[path.extname(file)] || 'application/octet-stream', ...(gz && { 'content-encoding': 'br' }) });
    r.end(data);
  }).listen(0, 'localhost');
  await new Promise(r => server.once('listening', r));
  const { chromium } = need('playwright');
  const packed = (await import(require('url').pathToFileURL(path.join(npm, 'node_modules/@sparticuz/chromium/build/index.js')).href)).default;
  const browser = await chromium.launch({ headless: true, executablePath: process.env.CHROME || await packed.executablePath(),
    args: [...packed.args.filter(a => !['--disable-web-security', '--allow-running-insecure-content', '--single-process'].includes(a)), '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
  const page = await browser.newPage({ viewport: { width: 1280, height: 720 } });
  const log = [], result = { sent };
  page.on('console', c => log.push(c.type() + ': ' + c.text())); page.on('pageerror', e => log.push('PAGEERROR ' + e));
  const failed = () => page.evaluate(() => { const e = document.getElementById('monogame-error'); return e && !e.hidden ? document.getElementById('monogame-error-message').textContent : null; });
  const shot = name => page.screenshot({ path: path.join(out, name + '.png') });
  const key = async (k, wait = 700) => { await page.keyboard.down(k); await page.waitForTimeout(200); await page.keyboard.up(k); await page.waitForTimeout(wait); };
  const start = Date.now();
  await page.goto(`http://localhost:${server.address().port}/`);
  await page.waitForFunction(() => !document.getElementById('monogame-loading') || !document.getElementById('monogame-error').hidden, null, { timeout: 180000 });
  result.firstFrameMs = Date.now() - start; result.error = await failed();
  if (!result.error) {
    await page.locator('#canvas').click({ position: { x: 5, y: 5 } });
    await page.waitForTimeout(1500); await shot('1-first');
    await key('ArrowDown'); await key('Enter', 1500); await shot('2-options'); await key('Escape');
    await key('ArrowDown'); await shot('3-back');
    result.frames = await page.evaluate(() => new Promise(done => { const t = []; let last; const f = now => { if (last) t.push(now - last); last = now; t.length < 120 ? requestAnimationFrame(f) : done(t.sort((a, b) => a - b)); }; requestAnimationFrame(f); }));
    result.frames = { median: result.frames[60], p95: result.frames[114] };
    for (const [w, h] of [[960, 540], [640, 360], [1920, 1080]]) { await page.setViewportSize({ width: w, height: h }); await page.waitForTimeout(1200); await shot(`4-size-${w}x${h}`); }
    await page.setViewportSize({ width: 1280, height: 720 });
    result.error = await failed();
  }
  result.heap = await page.evaluate(() => performance.memory?.usedJSHeapSize);
  fs.writeFileSync(path.join(out, 'log.txt'), log.join('\n')); fs.writeFileSync(path.join(out, 'result.json'), JSON.stringify(result, null, 1));
  console.log(JSON.stringify(result)); await browser.close(); server.close();
  process.exit(result.error ? 1 : 0);
})().catch(e => { console.error(e); process.exit(1); });
