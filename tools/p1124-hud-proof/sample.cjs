// Use only a P1051 host started by the caller. See the P1109 report for setup.
const fs = require('node:fs');
const path = require('node:path');
const {pathToFileURL} = require('node:url');
const {lookup} = require('node:dns').promises;
const {networkInterfaces} = require('node:os');
const assert = require('node:assert/strict');
const [npm, dir, out, desktop] = process.argv.slice(2,6).map(p => path.resolve(p));
const mode = process.argv[6] || 'all';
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
  const evidence = {browser:browser.version(), errors:[]};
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
    await context.addInitScript(() => performance.setResourceTimingBufferSize(20000));
    if (process.env.REVIEW_ART_TRACE) await context.addInitScript(() => { window.reviewTraceUploads = true; });
    await context.addInitScript(() => {
      Object.defineProperty(window, 'menuText', {configurable:true, set(original) {
        Object.defineProperty(window, 'menuText', {configurable:true, writable:true, value(instance) {
          window.hudProof = { orderDesktop: () => instance.invokeMethod('ReviewOrderDesktop'), info: () => instance.invokeMethod('ReviewHudInfo'), enable: on => instance.invokeMethod('ReviewC1Enable', on) };
          return original(instance);
        }});
      }});
    });
    await context.addInitScript(require('../p1109-browser-review/frame-probe.cjs'));
    const page = await context.newPage();
    page.setDefaultTimeout(90000);
    page.on('pageerror', error => evidence.errors.push(String(error)));
    let gcWindow = null;
    page.on('console', msg => {
      const text = msg.text();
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
    const resources = () => page.evaluate(() => performance.getEntriesByType('resource').map(r => ({
      path:new URL(r.name).pathname, encoded:r.encodedBodySize, decoded:r.decodedBodySize, transfer:r.transferSize
    })));
    const diag = () => process.env.REVIEW_DIAGNOSTICS ? page.evaluate(() =>
      DotNet.invokeMethod('Allegiance.ClientCore.Browser','ReviewCounters')) : null;
    async function sample(name) {
      await sleep(2000);
      const before = await page.evaluate(() => gameMenu.metrics());
      const allocatedBefore = await page.evaluate(()=>hudProof.info().allocated);
      const from = await diag();
      const start = await page.evaluate(() => performance.now());
      gcWindow = [];
      await page.evaluate(() => reviewFrame.start());
      await sleep(15000);
      const data = await page.evaluate(() => reviewFrame.stop());
      const elapsed = await page.evaluate(() => performance.now()) - start;
      const to = await diag();
      const allocatedAfter = await page.evaluate(()=>hudProof.info().allocated);
      evidence[name] = {before, after:await page.evaluate(() => gameMenu.metrics()), from, to, allocatedBytes:allocatedAfter-allocatedBefore, elapsed, gcLog:gcWindow, ...data, resources:await resources()};
      gcWindow = null;
      save();
      console.log(name, data.frames.length);
    }
    // First-frame boot is covered by the original P1109 probe; focus this run on flight.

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
    await page.locator('#online-open').click();
    await page.locator('#join-password').waitFor({timeout:20000});
    await type(page,'#join-password',fs.readFileSync(path.join(dir,'game-password'),'utf8').trim());
    await page.locator('.online-join').first().click(); await page.locator('.online-side').first().click();
    await page.locator('#online-panel[data-state="Hangar"]').waitFor(); await page.locator('#online-launch').click();
    await page.locator('#online-panel[data-state="Flight"]').waitFor();
    await page.locator('#theCanvas').focus(); await page.keyboard.press('Backspace',{delay:100});
    const sector = await page.evaluate(() => gameMenu.metrics().flight.sectorId);
    const chart = state().chart.find(w => w.ClusterId === sector && w.Name === state().battle.targetSector);
    assert(chart, 'adjacent battle sector');
    if (!await page.locator('#flight-warp option[value="'+chart.WarpId+'"]').count()) {
      await page.locator('#flight-waypoint').click();
      for (const [i,axis] of ['x','y','z'].entries()) await type(page,'#waypoint-'+axis,chart.Position[i]*.85);
      await page.locator('#waypoint-go').click();
    }
    await page.locator('#flight-warp').selectOption(String(chart.WarpId), {timeout:240000});
    await page.waitForFunction(id => gameMenu.metrics().flight.sectorId === id,chart.destinationSectorId,{timeout:240000});
    await page.locator('#flight-waypoint').click();
    for (const axis of ['x','y','z']) await type(page,'#waypoint-'+axis,axis==='y'?550:0);
    await page.locator('#waypoint-go').click();
    await page.waitForFunction(() => gameMenu.metrics().flight.battle.contacts >= 3,null,{timeout:240000,polling:300});
    evidence.rendezvous = await page.evaluate(() => gameMenu.metrics().flight.sectorId);

    await page.waitForFunction(() => {
      const m=gameMenu.metrics();
      return m.flight.battle.contacts >= 3 && m.flight.battle.standIns === 0 && m.flight.battle.hullQueued === 0;
    },null,{timeout:90000,polling:500});
    await sleep(10000);
    // Paired before/after samples on the same live connection, scene, viewport,
    // process and frame probe. Only C1 presentation is switched by scratch code.
    if (mode !== 'captures') {
    await page.evaluate(() => hudProof.enable(false));
    await sample('c1Off');
    await page.evaluate(() => hudProof.enable(true));
    await sample('c1On');
    }
    if (mode === 'both-timing') {
      await page.getByRole('button',{name:'Modern',exact:true}).click();
      await page.waitForFunction(()=>gameMenu.metrics().style==='Modern');
      await page.evaluate(()=>hudProof.enable(false)); await sample('modernOff');
      await page.evaluate(()=>hudProof.enable(true)); await sample('modernOn');
    }
    if (mode === 'timing' || mode === 'both-timing') return;
    evidence.captures = [];
    const captureDir = path.join(path.dirname(out),'browser-captures');
    fs.mkdirSync(captureDir,{recursive:true});
    async function waitFile(file, timeout=240000) {
      const deadline = Date.now()+timeout;
      while (Date.now()<deadline) {
        try { return JSON.parse(fs.readFileSync(file,'utf8')); } catch {}
        await sleep(200);
      }
      throw new Error('Timed out waiting for desktop receipt '+path.basename(file));
    }
    async function action(name) {
      const binding = await page.evaluate(name => gameMenu.metrics().flight.keyboard.bindings.find(b=>b.action===name).key,name);
      const chord = binding.replace(/\s+\(browser\)$/,'').split('+').map(s=>s.trim()).join('+');
      await page.locator('#theCanvas').focus();
      await page.keyboard.press(chord,{delay:100});
    }
    async function resize(width,height) {
      await page.setViewportSize({width,height:height+130});
      for (let i=0;i<4;i++) {
        await sleep(300);
        const size=await page.locator('#theCanvas').boundingBox();
        if (Math.round(size.width)===width && Math.round(size.height)===height) break;
        const vp=page.viewportSize();
        await page.setViewportSize({width,height:vp.height+height-Math.round(size.height)});
      }
      await page.waitForFunction(([w,h])=>{
        const c=document.querySelector('#theCanvas'); return c.width===w && c.height===h;
      },[width,height]);
    }
    // A real queued order from the desktop pilot supplies the ordinary native tip.
    for (const phase of ['flight','clock','inventory','notice','docked']) {
      if (phase==='docked') {
        await page.locator('#flight-dock').click();
        // Both clients use their normal station autopilots; no pose/sector edits.
      }
      for (const style of ['Classic','Modern']) {
        await page.getByRole('button',{name:style,exact:true}).click();
        for (const [width,height] of [[1920,1080],[800,480]]) {
          const id=`${phase}-${style}-${width}`;
          const request={id, phase:phase==='clock'||phase==='inventory'?'flight':phase,
            style,width,height,clock:phase==='clock',inventory:phase==='inventory'};
          fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify(request));
          fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
          await resize(width,height);
          if (phase==='clock'||phase==='inventory') {
            await action(phase==='clock'?'ConModeGameState':'ConModeInventory');
          }
          if (phase==='notice') await page.evaluate(()=>hudProof.orderDesktop());
          if (phase==='inventory') await page.waitForFunction(()=>{
            const info=hudProof.info(); return info.inventoryVisible && info.inventorySlide>=.999;
          });
          if (phase==='clock') await page.waitForFunction(()=>hudProof.info().gameStateVisible);
          let receipt=await waitFile(path.join(desktop,id+'.json'));
          if (phase==='docked') { await page.locator('#online-panel[data-state="Hangar"]').waitFor({timeout:240000}); await resize(width,height); }
          if (phase==='notice') await page.waitForFunction(()=>hudProof.info().consoleText.ordinaryTips.some(t=>t.includes('NEW COMMAND RECEIVED')));
          // Both heads are now in the requested state. Refresh the desktop shot
          // after the browser's slide/dock wait, rather than pairing its earlier
          // arrival with a later browser frame.
          const syncId=id+'-synced';
          fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify({...request,id:syncId}));
          fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
          receipt=await waitFile(path.join(desktop,syncId+'.json'));
          fs.copyFileSync(path.join(desktop,syncId+'.png'),path.join(desktop,id+'.png'));
          await sleep(100);
          const info=await page.evaluate(()=>hudProof.info());
          assert.equal(info.viewport.width,width); assert.equal(info.viewport.height,height);
          assert.equal(info.sectorId,receipt.SectorId,'same live sector');
          const png=path.join(captureDir,id+'.png');
          await page.locator('#theCanvas').screenshot({path:png});
          evidence.captures.push({id,info,desktop:receipt}); save();
          if (phase==='clock'||phase==='inventory') {
            await action(phase==='clock'?'ConModeGameState':'ConModeInventory');
          }
        }
      }
    }
    assert.deepEqual(evidence.errors,[],'JavaScript page errors');

    await page.locator('#online-close').click();
  } finally { save(); await browser.close(); }
}
main().catch(e => { console.error(e); process.exitCode=1; });
