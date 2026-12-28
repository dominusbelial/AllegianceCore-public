// Real HTTPS lobby + ordinary WebSocket game: no clicks or injected game actions.
// Args: npm directory, host scratch, output directory, on|off, optional origin.
const fs = require('node:fs'), path = require('node:path'), assert = require('node:assert/strict');
const modules = path.resolve(process.argv[2], 'node_modules'), stateDir = path.resolve(process.argv[3]);
const output = path.resolve(process.argv[4]), mode = process.argv[5] || 'on';
const origin = process.argv[6] || 'https://localhost:8443';
assert.ok(['on', 'off'].includes(mode));
assert.ok(['localhost', '127.0.0.1'].includes(new URL(origin).hostname));
const { chromium: playwright } = require(path.join(modules, 'playwright'));
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
const state = () => JSON.parse(fs.readFileSync(path.join(stateDir, 'state.json')));
async function until(test, label, timeout = 120000, interval = 100) {
  const end = Date.now() + timeout;
  while (Date.now() < end) { if (await test()) return; await delay(interval); }
  throw Error('Timed out: ' + label);
}
function messages(payload, visit) {
  if (!Buffer.isBuffer(payload)) return;
  for (let at = 0; at + 4 < payload.length - 4;) {
    const size = payload.readUInt16LE(at);
    if (size < 4 || at + size > payload.length - 4) break;
    visit(payload.readUInt16LE(at + 2), payload.subarray(at, at + size));
    at += size;
  }
}
async function seedStyle(page, style) {
  // Profile setup before opening the play URL; no game action or click.
  await page.goto(origin + '/');
  await page.evaluate(style => new Promise((resolve, reject) => {
    const open = indexedDB.open('allegiance-menu-v2', 1);
    open.onupgradeneeded = () => { for (const store of ['entries', 'manifests', 'settings']) open.result.createObjectStore(store); };
    open.onerror = () => reject(open.error);
    open.onsuccess = () => {
      const db = open.result, tx = db.transaction('settings', 'readwrite');
      tx.objectStore('settings').put({ 'hud.json': JSON.stringify({ Skin: style.toLowerCase() }) }, 'preferences');
      tx.oncomplete = () => { db.close(); resolve(); }; tx.onerror = () => reject(tx.error);
    };
  }), style);
}
async function main() {
  fs.mkdirSync(output, { recursive: true });
  const chromium = (await import(require('node:url').pathToFileURL(path.join(modules, '@sparticuz/chromium/build/index.js')).href)).default;
  const browser = await playwright.launch({ executablePath: process.env.CHROMIUM_PATH || await chromium.executablePath(), headless: true,
    args: [...chromium.args.filter(arg => !['--disable-web-security', '--allow-running-insecure-content', '--single-process'].includes(arg)),
      '--proxy-server=http://127.0.0.1:9', '--proxy-bypass-list=127.0.0.1;localhost', '--ignore-certificate-errors'] });
  const contexts = [], errors = [], players = [], receipt = { mode, players, pageErrors: errors, passed: false };
  try {
    const probe = await browser.newContext({ ignoreHTTPSErrors: true }); contexts.push(probe);
    await until(() => {
      try { return state().desktop.stage === 2; }
      catch (error) { if (error.code === 'ENOENT' || error instanceof SyntaxError) return false; throw error; }
    }, 'ordinary seed peers complete match readiness');
    await until(async () => {
      try {
        const reply = await probe.request.get(origin + '/api/servers');
        return reply.ok() && (await reply.json()).some(server => server.game?.inProgress || server.missions?.some(mission => mission.game?.inProgress));
      } catch (error) { if (error.code === 'ECONNREFUSED') return false; throw error; }
    }, 'preset match is published as running', 120000, 2000);
    receipt.quickPlayBalance = state().quickPlayBalance;
    receipt.preset = state().quickPlayPreset;
    assert.equal(receipt.quickPlayBalance, mode === 'on');
    for (let index = 0; index < 2; index++) {
      const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1280, height: 800 } });
      contexts.push(context);
      await context.addInitScript(() => { window.quickPlayClicks = 0; document.addEventListener('click', () => window.quickPlayClicks++, true); });
      const page = await context.newPage(), style = index === 0 ? 'Classic' : 'Modern';
      page.setDefaultTimeout(120000);
      page.on('pageerror', error => errors.push(error.message));
      page.on('console', message => { if (message.type() === 'error') console.error('BROWSER', message.text()); });
      page.on('request', request => assert.ok(['localhost', '127.0.0.1'].includes(new URL(request.url()).hostname), 'loopback traffic only'));
      const wire = { anySide: [], purchases: [], acknowledgements: [], undocks: 0 }, requests = [];
      page.on('request', request => requests.push(new URL(request.url()).pathname));
      page.on('websocket', socket => {
        socket.on('framesent', frame => messages(frame.payload, (id, bytes) => {
          if (id === 39) wire.anySide.push(bytes.readInt16LE(4));
          if (id === 4) wire.purchases.push({ hull: bytes.readInt16LE(bytes.readUInt16LE(4)), parts: (bytes.readUInt16LE(6) - 2) / 6, launch: !!(bytes[8] & 1) });
          if (id === 48) wire.undocks++;
        }));
        socket.on('framereceived', frame => messages(frame.payload, (id, bytes) => {
          if (id === 5) wire.acknowledgements.push({ hull: bytes.readInt16LE(bytes.readUInt16LE(4)), parts: (bytes.readUInt16LE(6) - 2) / 6, bought: !!(bytes[8] & 1), launch: !!(bytes[8] & 2) });
        }));
      });
      await seedStyle(page, style);
      const started = Date.now();
      await page.goto(origin + '/?play=1');
      await page.waitForFunction(() => window.preview?.measurements.firstFrameMs !== null && window.preview?.measurements.firstFrameMs !== undefined);
      await page.waitForFunction(() => window.gameMenu?.metrics().quickPlay?.step === 'Flight' || document.querySelector('#quick-play-retry'));
      const metrics = await page.evaluate(() => gameMenu.metrics());
      assert.equal(metrics.quickPlay.step, 'Flight', await page.locator('body').innerText());
      assert.equal(metrics.gameStyle, style);
      assert.equal(metrics.dev, false);
      const shipId = metrics.online.shipId;
      const mine = () => state().ships.find(ship => ship.Id === shipId);
      // Nobody steers yet: the ship brakes after the launch and stays where it is.
      await until(() => mine()?.StationId === null && mine().speed < 1, 'the untouched ship stops, browser ' + index, 30000);
      const parked = mine().position;
      await delay(3000);
      assert.ok(mine().speed < 1, 'the untouched ship waits');
      assert.ok(await page.evaluate(() => gameMenu.metrics().flight.waitingForPilot), 'the hint is up');
      // The first view shows the real ship, never a plain block (nobody else is near the station).
      const first = await page.evaluate(() => { const f = gameMenu.metrics().flight; return { meshes: f.battle.meshes, standIns: f.battle.standIns, sky: f.sky, scene: f.scene }; });
      fs.writeFileSync(path.join(output, `first-view-${index + 1}.json`), JSON.stringify(first, null, 1));
      if (mode === 'on') await page.screenshot({ path: path.join(output, `waiting-${index + 1}.png`) });
      assert.ok(first.meshes >= 1, 'the own ship is drawn as a model: ' + JSON.stringify(first));
      await page.keyboard.press('ArrowLeft', { delay: 120 });
      await until(() => mine()?.StationId === null && mine().speed > 1, 'the first flight key takes off, browser ' + index);
      assert.equal(await page.evaluate(() => gameMenu.metrics().flight.waitingForPilot), false);
      const initial = state().ships.find(ship => ship.Id === shipId);
      await delay(700);
      const final = state().ships.find(ship => ship.Id === shipId);
      assert.notEqual(initial.position, final.position);
      assert.deepEqual(wire.anySide, [-1]);
      assert.equal(wire.purchases.length, 1);
      assert.ok(wire.purchases[0].parts > 0);
      assert.equal(wire.purchases[0].launch, false);
      assert.ok(wire.acknowledgements.some(ack => ack.bought && ack.hull === wire.purchases[0].hull && ack.parts === wire.purchases[0].parts));
      assert.ok(wire.undocks >= 1);
      assert.ok(!requests.includes('/api/identity/join-token'), 'guest needs no account ticket');
      const clicks = await page.evaluate(() => window.quickPlayClicks);
      assert.equal(clicks, 0);
      assert.ok(await page.locator('#theCanvas').evaluate(canvas => document.activeElement === canvas));
      const player = { style, clicks, shipId, side: final.SideId, hull: final.hullId, station: final.StationId,
        speed: final.speed, parked, startPosition: initial.position, endPosition: final.position, pageToFlightMs: Date.now() - started,
        flow: metrics.quickPlay, wire };
      players.push(player);
      if (mode === 'on') {
        await page.screenshot({ path: path.join(output, `player-${index + 1}.png`) });
        player.screenshot = `player-${index + 1}.png`;
      }
      console.log('QUICK_PLAY_PLAYER', JSON.stringify(player));
    }
    assert.notEqual(players[0].side, players[1].side);
    receipt.simultaneous = players.map(player => {
      const ship = state().ships.find(ship => ship.Id === player.shipId);
      assert.equal(ship.StationId, null); assert.ok(ship.speed > 1);
      return { shipId: ship.Id, side: ship.SideId, station: ship.StationId, speed: ship.speed };
    });
    if (mode === 'on') {
      // Independent failure/return UI checks; the two flight receipts above remain zero-click.
      const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 800, height: 600 } });
      contexts.push(context);
      const page = await context.newPage(); page.setDefaultTimeout(120000);
      page.on('pageerror', error => errors.push(error.message));
      let enabled = true;
      await page.route('**/api/browser', route => enabled ? route.continue() : route.fulfill({ json: { enabled: false } }));
      await page.route('**/api/servers', route => route.fulfill({ json: [] }));
      await page.goto(origin + '/?play=1');
      await page.locator('#quick-play-retry').waitFor();
      const noGame = await page.locator('#online-panel [role="alert"]').innerText();
      assert.match(noGame, /No running, open browser game/);
      enabled = false;
      await page.locator('#quick-play-retry').click();
      await until(async () => /Guest play is unavailable/.test(await page.locator('#online-panel').innerText()), 'disabled guest retry reports plainly');
      const disabled = await page.locator('#online-panel [role="alert"]').innerText();
      await page.locator('#quick-play-menu').click();
      await page.locator('#online-panel').waitFor({ state: 'hidden' });
      enabled = true;
      await page.unroute('**/api/servers');
      const href = await page.locator('#quick-play-link').getAttribute('href');
      assert.match(href, /\?play=1$/);
      await page.locator('#quick-play-link').click();
      await page.waitForFunction(() => window.preview?.measurements.firstFrameMs != null);
      await page.waitForFunction(() => window.gameMenu?.metrics().quickPlay?.step === 'Flight' || document.querySelector('#quick-play-retry'));
      const flow = await page.evaluate(() => gameMenu.metrics().quickPlay);
      assert.equal(flow.step, 'Flight');
      receipt.failureUi = { noGame, disabledGuestRetry: disabled, menuReturned: true, menuLink: href, menuLinkFlow: flow };
    }
    assert.deepEqual(errors, []);
    receipt.passed = true;
    fs.writeFileSync(path.join(output, `quick-play-${mode}.json`), JSON.stringify(receipt, null, 2));
    console.log('BROWSER_QUICK_PLAY_PASS', mode);
  } catch (error) {
    receipt.failure = String(error);
    fs.writeFileSync(path.join(output, `quick-play-${mode}-failure.json`), JSON.stringify(receipt, null, 2));
    throw error;
  } finally { await Promise.allSettled(contexts.map(context => context.close())); await browser.close(); }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
