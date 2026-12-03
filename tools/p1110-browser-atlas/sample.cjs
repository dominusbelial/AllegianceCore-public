// Use only a P1051 host started by the caller. See the P1109 report for setup.
const fs = require('node:fs');
const path = require('node:path');
const {pathToFileURL} = require('node:url');
const {lookup} = require('node:dns').promises;
const {networkInterfaces} = require('node:os');
const assert = require('node:assert/strict');
const [npm, dir, out] = process.argv.slice(2).map(p => path.resolve(p));
const modules = path.join(npm, 'node_modules');
const state = () => JSON.parse(fs.readFileSync(path.join(dir, 'state.json')));
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
const type = (page, selector, value) => page.locator(selector).evaluate((input, text) => {
  input.value = text; input.dispatchEvent(new Event('input', { bubbles: true }));
}, String(value));
async function main() {
  const {origin} = state(), url = new URL(origin);
  const addresses = new Set(Object.values(networkInterfaces()).flat().filter(i => i.internal).map(i => i.address));
  assert((await lookup(url.hostname, {all:true})).every(i => addresses.has(i.address)));
  const launcher = (await import(pathToFileURL(path.join(modules,'@sparticuz/chromium/build/index.js')))).default;
  const browser = await require(path.join(modules,'playwright')).chromium.launch({
    executablePath: await launcher.executablePath(),
    args: [...launcher.args.filter(a => !['--disable-web-security','--allow-running-insecure-content'].includes(a)),
      '--ignore-certificate-errors','--disable-background-networking','--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE ' + url.hostname]
  });
  const evidence = {browser:browser.version(), errors:[], logs:[]};
  const save = () => fs.writeFileSync(out, JSON.stringify(evidence));
  try {
    const context = await browser.newContext({viewport:{width:1280,height:800}, ignoreHTTPSErrors:true});
    await context.route('**/*', route => new URL(route.request().url()).origin === origin ? route.continue() : route.abort());
    if (process.env.REVIEW_GC_LOG) {
      await context.route(/\/preview\.[a-f0-9]+\.js$/, async route => {
        assert.equal(new URL(route.request().url()).origin,origin);
        const response = await route.fetch();
        const original = await response.text();
        const body = original.replace('await Blazor.start({', "await Blazor.start({configureRuntime:b=>b.withEnvironmentVariables({MONO_LOG_LEVEL:'debug',MONO_LOG_MASK:'gc'}),");
        assert.notEqual(original,body);
        await route.fulfill({response,body});
      });
    }
    await context.addInitScript(() => {
      performance.setResourceTimingBufferSize(20000);
      Object.defineProperty(window, 'menuText', {configurable:true, set(fn) {
        Object.defineProperty(window, 'menuText', {configurable:true, writable:true, value(instance) {
          window.reviewSky = () => instance.invokeMethod('ReviewSkyCapture');
          window.reviewGalaxyFallbacks = () => instance.invokeMethod('ReviewGalaxyFallbacks');
          window.reviewMoonSwitch = phase => instance.invokeMethod('ReviewMoonSwitch', phase);
          return fn(instance);
        }});
      }});
    });
    if (process.env.REVIEW_ART_TRACE) await context.addInitScript(() => { window.reviewTraceUploads = true; });
    await context.addInitScript(require('../p1109-browser-review/frame-probe.cjs'));
    const page = await context.newPage();
    page.setDefaultTimeout(90000);
    page.on('pageerror', error => evidence.errors.push(String(error)));
    let gcWindow = null;
    page.on('console', msg => {
      const text = msg.text();
      if (/galaxy|distant-object|scene-paintings|p1110-layer/i.test(text)) evidence.logs.push(text);
      if (msg.type()==='error') console.error(text.slice(0,240));
      if (gcWindow && /GC_MINOR|GC_MAJOR|stw.*ms/i.test(text)) gcWindow.push(text);
    });
    const cdp = await context.newCDPSession(page);
    await cdp.send('WebAuthn.enable');
    await cdp.send('WebAuthn.addVirtualAuthenticator',{options:{protocol:'ctap2',transport:'internal',hasResidentKey:true,hasUserVerification:true,isUserVerified:true,automaticPresenceSimulation:true}});
    await page.goto(origin + '/identity.html');
    await type(page, '#callsign', 'Review' + Date.now().toString().slice(-8));
    await page.locator('#register').click();
    await page.locator('#account').waitFor({state:'visible'});
    await page.goto(origin + '/play/menu.html?dev=1');
    await page.waitForFunction(() => window.preview?.measurements.firstFrameMs != null);
    if (process.env.REVIEW_STYLE) {
      const style = process.env.REVIEW_STYLE;
      assert(['Classic','Modern'].includes(style));
      await page.getByRole('button', {name:style, exact:true}).click();
      await page.waitForFunction(s => gameMenu.metrics().style === s, style);
    }
    const stage = name => { evidence.routeStage = name; console.log('route', name); save(); };
    const resources = () => page.evaluate(() => performance.getEntriesByType('resource').map(r => ({
      path:new URL(r.name).pathname, start:r.startTime, end:r.responseEnd, encoded:r.encodedBodySize, decoded:r.decodedBodySize, transfer:r.transferSize
    })));
    const diag = () => process.env.REVIEW_DIAGNOSTICS ? page.evaluate(() =>
      DotNet.invokeMethod('Allegiance.ClientCore.Browser','ReviewCounters')) : null;
    async function sample(name) {
      await sleep(2000);
      const before = await page.evaluate(() => gameMenu.metrics());
      const from = await diag();
      const start = await page.evaluate(() => performance.now());
      gcWindow = [];
      if (name === 'menu') await page.evaluate(() => reviewFrame.start());
      await sleep(15000);
      const data = await page.evaluate(menu => menu ? reviewFrame.stop() : reviewFrame.snapshot(), name === 'menu');
      if (name !== 'menu') data.frames = data.frames.filter(f => f.at >= start);
      const elapsed = await page.evaluate(() => performance.now()) - start;
      const to = await diag();
      evidence[name] = {before, after:await page.evaluate(() => gameMenu.metrics()), from, to, elapsed, gcLog:gcWindow, ...data, resources:await resources()};
      gcWindow = null;
      save();
      console.log(name, data.frames.length);
    }
    await sample('menu');
    if (process.env.REVIEW_MICRO) {
      const art = process.env.ALLEGIANCE_ARTWORK_PATH;
      const inputs = ['PCore001.igc','XXV_simple.igc'].map(f => fs.readFileSync(path.join(art,f)).toString('base64'));
      evidence.micro = await page.evaluate(inputs => {
        const data = inputs.map(s => Uint8Array.from(atob(s), c => c.charCodeAt(0)));
        return DotNet.invokeMethod('Allegiance.ClientCore.Browser','ReviewMicro',...data);
      }, inputs);
      save();
    }
    if (process.env.REVIEW_MENU_ONLY) return;
    stage('join');
    await page.locator('#online-open').click();
    await page.locator('#join-password').waitFor({timeout:20000});
    await type(page,'#join-password',fs.readFileSync(path.join(dir,'game-password'),'utf8').trim());
    await page.evaluate(() => reviewFrame.start());
    await page.locator('.online-join').first().click(); await page.locator('.online-side').first().click();
    stage('hangar');
    await page.locator('#online-panel[data-state="Hangar"]').waitFor(); await page.locator('#online-launch').click();
    stage('launch');
    await page.locator('#online-panel[data-state="Flight"]').waitFor();
    await page.locator('#theCanvas').focus(); await page.keyboard.press('Backspace',{delay:100});
    stage('warp');
    const sector = await page.evaluate(() => gameMenu.metrics().flight.sectorId);
    const chart = state().chart.find(w => w.ClusterId === sector && w.Name === state().battle.targetSector);
    assert(chart, 'adjacent battle sector');
    if (!await page.locator('#flight-warp option[value="'+chart.WarpId+'"]').count()) {
      await page.locator('#flight-waypoint').click();
      for (const [i,axis] of ['x','y','z'].entries()) await type(page,'#waypoint-'+axis,chart.Position[i]*.85);
      await page.locator('#waypoint-go').click();
    }
    await page.locator('#flight-warp').selectOption(String(chart.WarpId), {timeout:240000});
    stage('warp-arrival');
    await page.waitForFunction(id => gameMenu.metrics().flight.sectorId === id,chart.destinationSectorId,{timeout:240000});
    await page.locator('#flight-waypoint').click();
    for (const axis of ['x','y','z']) await type(page,'#waypoint-'+axis,axis==='y'?550:0);
    await page.locator('#waypoint-go').click();
    await page.waitForFunction(() => gameMenu.metrics().flight.battle.contacts >= 3,null,{timeout:240000,polling:300});
    stage('battle');
    // Include the entire join/launch/warp route so promotion cannot fall
    // outside the sample. Keep original P1109 battle/settled windows as well.
    await sleep(3000);
    evidence.promotion = {...await page.evaluate(() => reviewFrame.snapshot()), resources:await resources(), metrics:await page.evaluate(() => gameMenu.metrics())};
    save();
    await sample('battle');
    await page.waitForFunction(() => {
      const m=gameMenu.metrics();
      return m.flight.battle.contacts >= 3 && m.flight.battle.standIns === 0 && m.flight.battle.hullQueued === 0;
    },null,{timeout:90000,polling:500});
    await sleep(10000);
    await sample('settled');
    evidence.flight = {...await page.evaluate(() => reviewFrame.stop()), resources:await resources()};
    const captureMetrics = await page.evaluate(() => gameMenu.metrics());
    const residentSky = captureMetrics.flight.sectorArt.sky;
    assert(residentSky.ready);
    assert.equal(residentSky.sector, captureMetrics.flight.sectorId);
    assert.equal(residentSky.sector, evidence.promotion.metrics.flight.sectorId);
    if (process.env.REVIEW_GLIMPSE && process.env.REVIEW_EXPECT_CACHED_MOONS === '1') {
      // Ordinary starmap prefetch supplies interest; native bytes are already
      // resident. Measure real flight frames, without manually driving Pump.
      await page.locator('#flight-starmap').click();
      await page.locator('#map-sector').selectOption('1053');
      await page.locator('#flight-starmap').click();
      const start = await page.evaluate(() => ({at:performance.now(), frame:gameMenu.metrics().flight.frames}));
      await page.waitForFunction(() => gameMenu.metrics().flight.textures.surfaces.some(s => s.source === 'nebplnt45bmp.mdl'), null,
        {timeout:120000, polling:'raf'});
      const end = await page.evaluate(() => ({at:performance.now(), frame:gameMenu.metrics().flight.frames,
        surface:gameMenu.metrics().flight.textures.surfaces.find(s => s.source === 'nebplnt45bmp.mdl')}));
      evidence.neighbourPlanet = {sector:1053, name:'nebplnt45bmp', observedFlightFrames:end.frame-start.frame,
        elapsedMs:end.at-start.at, ...end.surface};
      assert.equal(end.surface.preparationFrames,257);
    }
    if (process.env.REVIEW_GLIMPSE) {
      evidence.moonSwitches = await page.evaluate(() => ['current', 'destination', 'restore', 'light', 'restore', 'bound', 'restore', 'dispose'].map(phase => {
        reviewFrame.start();
        const result = reviewMoonSwitch(phase);
        return {phase, result, calls:reviewFrame.stop().tailCounts};
      }));
      assert.equal(evidence.moonSwitches[0].result.currentMoons, 1);
      if (process.env.REVIEW_EXPECT_CACHED_MOONS === '1') {
        for (const i of [2, 4]) assert.equal(evidence.moonSwitches[i].calls.readPixels || 0, 0, 'moon restore readback');
        assert.equal(evidence.moonSwitches[5].result.cachedSets, 8);
        assert.equal(evidence.moonSwitches[3].calls.readPixels, 1, 'changed light builds a fresh disc');
      }
    }
    const sky = await page.evaluate(() => reviewSky());
    const png = Buffer.from(sky.png, 'base64');
    fs.writeFileSync(out.replace(/\.json$/, '-sky.png'), png);
    evidence.sky = {style:sky.style, sector:residentSky.sector, bytes:png.length,
      sha256:require('node:crypto').createHash('sha256').update(png).digest('hex')};
    if (process.env.REVIEW_FALLBACKS) evidence.fallbacks = await page.evaluate(() => reviewGalaxyFallbacks());
    save();
    await page.locator('#online-close').click();
  } finally { save(); await browser.close(); }
}
main().catch(e => { console.error(e); process.exitCode=1; });
