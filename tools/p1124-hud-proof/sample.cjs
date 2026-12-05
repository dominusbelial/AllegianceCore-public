// Use only a P1051 host started by the caller. See the P1109 report for setup.
const fs = require('node:fs');
const path = require('node:path');
const {pathToFileURL} = require('node:url');
const {lookup} = require('node:dns').promises;
const {networkInterfaces} = require('node:os');
const assert = require('node:assert/strict');
const [npm, dir, out, desktop] = process.argv.slice(2,6).map(p => path.resolve(p));
const mode = process.argv[6] || 'all';
const c2 = mode.startsWith('c2');
const radar = mode.startsWith('radar');
const c3 = mode.startsWith('c3');
const c4 = mode.startsWith('c4');
const commands = mode.startsWith('commands');
const dockedModels = mode === 'commands-b-models';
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
    args: [...launcher.args.filter(a => !['--single-process','--disable-web-security','--allow-running-insecure-content'].includes(a)),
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
    if(radar || c3 || c4 || commands) await context.addInitScript(() => {
      // Same existing P1083 benchmark seam: preserve the sampler, pin pixels
      // and ambient effect quality for exact-sized pairs and paired timings.
      let pacingClass;
      Object.defineProperty(window,'FramePacing',{configurable:true,get:()=>pacingClass,set:value=>{
        const sample=value.prototype.sample;
        value.prototype.sample=function(...args) { sample.apply(this,args);this.scale=1;this.effectLoad=true; };
        pacingClass=value;
      }});
    });
    await context.addInitScript(() => performance.setResourceTimingBufferSize(20000));
    if (process.env.REVIEW_ART_TRACE) await context.addInitScript(() => { window.reviewTraceUploads = true; });
    await context.addInitScript(() => {
      Object.defineProperty(window, 'menuText', {configurable:true, set(original) {
        Object.defineProperty(window, 'menuText', {configurable:true, writable:true, value(instance) {
          window.hudProof = { commandView:(...args)=>instance.invokeMethod('ReviewCommandView',...args), commands:()=>instance.invokeMethod('ReviewCommandsInfo'), commandsEnable:on=>instance.invokeMethod('ReviewCommandsEnable',on), commandsReset:()=>instance.invokeMethod('ReviewCommandsResetCost'), commandSend:(id,station)=>instance.invokeMethod('ReviewCommandsSend',id,station), commandSelect:id=>instance.invokeMethod('ReviewCommandsSelect',id), commandRipcord:sector=>instance.invokeMethod('ReviewCommandsRipcord',sector), commandMap:sector=>instance.invokeMethod('ReviewCommandsMapSector',sector), c4:()=>instance.invokeMethod('ReviewC4Info'), c4Enable:on=>instance.invokeMethod('ReviewC4Enable',on), c4Reset:()=>instance.invokeMethod('ReviewC4ResetCost'), chat:()=>instance.invokeMethod('ReviewChatInfo'), chatSettings:(...args)=>instance.invokeMethod('ReviewChatSettings',...args), chatEnable:on=>instance.invokeMethod('ReviewChatEnable',on), chatReset:()=>instance.invokeMethod('ReviewChatResetCost'), radarRendezvous:goal=>instance.invokeMethod('ReviewRadarRendezvous',goal), radar:()=>instance.invokeMethod('ReviewRadarInfo'), radarConfigure:(...args)=>instance.invokeMethod('ReviewRadarConfigure',...args), radarReset:()=>instance.invokeMethod('ReviewRadarResetCost'), orderDesktop: () => instance.invokeMethod('ReviewOrderDesktop'), info: () => instance.invokeMethod('ReviewHudInfo'), enable: on => instance.invokeMethod('ReviewC1Enable', on), c2: () => instance.invokeMethod('ReviewC2Info'), target: (kind,id,scenario) => instance.invokeMethod('ReviewC2Target',kind,id,scenario), fit: () => instance.invokeMethod('ReviewC2Fit'), preview: on => instance.invokeMethod('ReviewC2Preview',on), reset: () => instance.invokeMethod('ReviewC2ResetCost') };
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
      if (msg.type()==='error') console.error(text.slice(0,240),msg.location().url);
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
      if (c2) await page.evaluate(()=>hudProof.reset());
      if (radar) await page.evaluate(()=>hudProof.radarReset());
      if (c3) await page.evaluate(()=>hudProof.chatReset());
      if (c4) await page.evaluate(()=>hudProof.c4Reset());
      if (commands) await page.evaluate(()=>hudProof.commandsReset());
      if(commands && mode.startsWith('commands-b')) {
        const actual=await page.evaluate(()=>hudProof.commands());
        assert(actual.cameraMode==='Command' && actual.commandView,'tactical camera must stay open during '+name);
        evidence[name+'CommandCamera']={mode:actual.cameraMode,active:actual.commandView,topDown:actual.topDown,focus:actual.focus,distance:actual.distance};
      }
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
      if (commands) { evidence[name+'CommandsCost']=await page.evaluate(()=>hudProof.commands().cost);evidence[name+'CommandViewCost']=await page.evaluate(()=>hudProof.commands().viewCost);evidence[name+'CommandChromeCost']=await page.evaluate(()=>hudProof.commands().chromeCost); }
      if (dockedModels) {
        const info=await page.evaluate(()=>hudProof.commands());
        evidence[name+'ModelsCost']=info.modelsCost;evidence[name+'Models']=info.models;
      }
      if (c4) evidence[name+'C4Cost']=await page.evaluate(()=>hudProof.c4().cost);
      if (c3) evidence[name+'ChatCost']=await page.evaluate(()=>hudProof.chat().cost);
      if (radar) evidence[name+'RosterCost'] = await page.evaluate(()=>hudProof.radar().cost);
      if (c2) evidence[name+'PreviewCost'] = await page.evaluate(()=>hudProof.c2().previewCost);
      evidence[name] = {before, after:await page.evaluate(() => gameMenu.metrics()), from, to, allocatedBytes:allocatedAfter-allocatedBefore, elapsed, gcLog:gcWindow, ...data, resources:await resources()};
      gcWindow = null;
      save();
      console.log(name, data.frames.length);
    }
    if (mode.startsWith('commands-b')) {
      const request=async(tool,args,name)=>{
        const result_file=path.join(dir,'early-'+name+'.json');
        fs.appendFileSync(path.join(dir,'mcp_cmds.jsonl'),JSON.stringify({tool,args,result_file})+'\n');
        const receipt=await waitFile(result_file);assert(!receipt.isError,tool);
        return JSON.parse(receipt.content.filter(c=>c.type==='text').map(c=>c.text).join('\n'));
      };
      const bots=await request('list_active_bots',{},'bots');
      for(let i=0;i<bots.length;i++)if(bots[i].status==='active' && bots[i].side===1)await request('bot_behavior',{name:bots[i].name,push:'idle'},'idle-'+i);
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
    await page.locator('#online-panel[data-state="Hangar"]').waitFor();
    if (c2) { evidence.fit = await page.evaluate(()=>hudProof.fit()); await page.waitForFunction(()=>hudProof.c2().buyAcks.length>0); }
    await page.locator('#online-launch').click();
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
    if (commands) {
      try { await commandsProof(); }
      catch(error) { evidence.commandFailure={info:await page.evaluate(()=>hudProof.commands()),metrics:await page.evaluate(()=>gameMenu.metrics().flight)};save();throw error; }
      return;
    }
    if (c4) { await lifeProof(); return; }
    if (c3) { await chatProof(); return; }
    if (radar) { await radarProof(); return; }
    if (c2) { await targetProof(); return; }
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
      const chord = binding.replace(/\s+\(browser\)$/,'').split('+').map(s=>s.trim()==='Ctrl'?'Control':s.trim()).join('+');
      await page.locator('#theCanvas').focus();
      if(commands) {
        const keys=chord.split('+'),frame=await page.evaluate(()=>gameMenu.metrics().flight.frames);
        for(const key of keys)await page.keyboard.down(key);
        try {await sleep(200);await page.waitForFunction(frame=>gameMenu.metrics().flight.frames>=frame+2,frame);}
        finally {for(const key of keys.reverse())await page.keyboard.up(key);}
        const released=await page.evaluate(()=>gameMenu.metrics().flight.frames);
        await page.waitForFunction(frame=>gameMenu.metrics().flight.frames>frame,released);await sleep(100);
      } else await page.keyboard.press(chord,{delay:100});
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
    async function commandsProof() {
      evidence.slice='Commands';evidence.captures=[];evidence.missing=[];
      const destination=path.join(path.dirname(out),'browser-captures');fs.mkdirSync(destination,{recursive:true});
      async function mcp(tool,args,name) {
        const file=path.join(dir,name+'.json');fs.appendFileSync(path.join(dir,'mcp_cmds.jsonl'),JSON.stringify({tool,args,result_file:file})+'\n');
        const receipt=await waitFile(file);assert(!receipt.isError,tool);
        return JSON.parse(receipt.content.filter(c=>c.type==='text').map(c=>c.text).join('\n'));
      }
      const bots=(await mcp('list_active_bots',{},'commands-bots')).filter(b=>b.status==='active');
      for(let i=0;i<bots.length;i++)await mcp('bot_behavior',{name:bots[i].name,push:'idle'},'commands-idle-'+i);
      let number=0,style='Classic',width=1920,height=1080;
      const desktopRequest=async(extra={})=>{
        const id='commands-action-'+(++number), request={id,phase:'commands',style,width,height,commands:true,...extra};
        fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify(request));fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
        return waitFile(path.join(desktop,id+'.json'));
      };
      const first=await desktopRequest();
      const web=await page.evaluate(()=>hudProof.commands()),webId=web.shipId,desktopId=first.commands.ShipId;
      const sector=web.sectorId;
      // Build a genuine friendly base in the battle sector via the existing native construction fixture.
      const type=web.radar.stations.find(s=>s.sideId===0).stationTypeId;
      fs.writeFileSync(path.join(dir,'build-station.json'),JSON.stringify({sector,type}));
      const built=await waitFile(path.join(dir,'built-station.json'));
      await page.waitForFunction(id=>hudProof.radar().stations.some(s=>s.stationId===id),built.id);
      const station=(await page.evaluate(()=>hudProof.radar())).stations.find(s=>s.stationId===built.id);
      const center=[station.position[0]-700,station.position[1],station.position[2]],eye=[center[0],center[1]+400,center[2]+3200];
      const camera={radarMode:'All',stationId:built.id,eye,center};
      await page.evaluate(args=>hudProof.radarConfigure(...args),[true,'All',built.id,eye,center]);
      await desktopRequest(camera);
      evidence.pilots={webId,desktopId,sector,station:built.id};
      if(mode.startsWith('commands-b')) { await commandViewProof();return; }
      // The authored Garrison has no ripcord capability. Construct an actual
      // core-authored teleport station at home through the same production path.
      const homeSector=web.radar.stations.find(s=>s.sideId===0 && s.clusterId!==sector).clusterId;
      fs.rmSync(path.join(dir,'built-station.json'),{force:true});
      fs.writeFileSync(path.join(dir,'build-station.json'),JSON.stringify({sector:homeSector,type:web.ripcordStationType}));
      evidence.ripcordAnchor=await waitFile(path.join(dir,'built-station.json'));
      await page.waitForFunction(id=>hudProof.radar().stations.some(s=>s.stationId===id),evidence.ripcordAnchor.id);
      async function commandViewProof() {
        evidence.commandViewB=true;
        evidence.dockedModels=dockedModels;
        let focus=station.position;
        const commandRequest=extra=>desktopRequest({commandView:'',commandFocus:focus,...extra});
        async function frame(scene,extra={}) {
          const id=`${scene}-${style}-${width}`;
          const request={id,phase:'commands',style,width,height,commands:true,commandView:'',commandFocus:focus,...extra};
          await page.evaluate(f=>hudProof.commandView('',f),focus);await cursor(width/2,height/2);await sleep(150);
          fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify(request));fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
          const receipt=await waitFile(path.join(desktop,id+'.json'));
          let info=await page.evaluate(()=>hudProof.commands());
          if(scene!=='drone-follow'&&scene!=='drone-cockpit') {
            const expected=receipt.commands.radar;
            const same=()=>['cameraEye','view','projection'].every(field=>JSON.stringify(info.radar[field])===JSON.stringify(expected[field]));
            for(let retry=0;!same()&&retry<3;retry++) {await page.evaluate(f=>hudProof.commandView('',f),focus);await sleep(100);info=await page.evaluate(()=>hudProof.commands());}
            assert(same(),'same comparison camera '+id);
          }
          await page.locator('#theCanvas').screenshot({path:path.join(destination,id+'.png')});
          evidence.captures.push({id,scene,style,width,height,desktop:receipt,info});save();return {receipt,info};
        }
        async function cursor(x,y) {
          const box=await page.locator('#theCanvas').boundingBox();await page.mouse.move(box.x+x*box.width/width,box.y+y*box.height/height);
        }
        async function drag(x1,y1,x2,y2,right=false) {
          await cursor(x1,y1);await page.mouse.down({button:right?'right':'left'});await sleep(150);
          await cursor(x2,y2);await sleep(150);await page.mouse.up({button:right?'right':'left'});const released=await page.evaluate(()=>gameMenu.metrics().flight.frames);await page.waitForFunction(frame=>gameMenu.metrics().flight.frames>frame,released);await cursor(width/2,height/2);await sleep(150);
        }
        async function anchor() {await page.evaluate(f=>hudProof.commandView('',f),focus);await commandRequest({});await cursor(width/2,height/2);}
        async function orientation(topDown) {
          for(let attempt=0;attempt<3;attempt++) {
            const web=await page.evaluate(()=>hudProof.commands());
            if(web.topDown!==topDown)await action('ToggleCommand');
            let native=await commandRequest({});
            if(native.commands.topDown!==topDown)native=await commandRequest({commandView:'ToggleCommand'});
            const actual=await page.evaluate(()=>hudProof.commands());
            if(actual.topDown===topDown&&native.commands.topDown===topDown)return;
            (evidence.keyRetries??=[]).push({style,width,topDown,attempt});save();
          }
          throw Error('Actual top-down transition did not settle in both heads');
        }
        if(mode!=='commands-b-timing') {
          if (!dockedModels) for(const nextStyle of ['Classic','Modern']) {
            style=nextStyle;await page.getByRole('button',{name:style,exact:true}).click();
            for(const size of [[1920,1080],[800,480]]) {
              [width,height]=size;await resize(width,height);await cursor(width/2,height/2);
              const live=await page.evaluate(()=>hudProof.commands());
              const visible=live.ships.filter(s=>s.sideId===0&&s.sectorId===sector&&s.stationId<0&&s.position&&s.shipId!==webId&&s.shipId!==desktopId);
              assert(visible.length>=3,'three actual friendly bots in the battle');
              focus=[0,1,2].map(axis=>visible.map(s=>s.position[axis]).sort((a,b)=>a-b)[Math.floor(visible.length/2)]);
              const distance=Math.hypot(...focus);if(distance>18000)focus=focus.map(v=>v*18000/distance);
              if((await page.evaluate(()=>hudProof.commands())).cameraMode!=='Command') await action('ViewCommand');
              let d=await commandRequest({});if(d.commands.cameraMode!=='Command')await commandRequest({commandView:'ViewCommand'});
              const initial=visible[0].shipId;
              await page.evaluate(id=>hudProof.commandSelect(id),initial);await commandRequest({commandSelect:initial});
              await anchor();
              await orientation(false);await frame('three-quarter');
              await orientation(true);await anchor();await frame('top-down');
              // Entire world pane, excluding the corner map and bottom command bar.
              const rectangle=[20,20,Math.floor(width*.7),height-140];
              await drag(...rectangle);
              const group=await page.evaluate(()=>hudProof.commands().group);assert(group.length>0,'actual command drag must catch teammates');
              await commandRequest({commandPointer:[...rectangle,0]});
              await frame('drag-group');
              const botIds=group.filter(id=>id!==desktopId&&id!==webId);
              assert(botIds.length>=3,'drag group must include at least three real friendly bots');
              for(const id of botIds) {const bot=bots.find(b=>b.shipId===id);assert(bot);await mcp('bot_behavior',{name:bot.name,push:'combat'},'obey-'+number+'-'+id);}
              await anchor();
              // Arm native Defend through the real command bar, retaining the drag recipients.
              const verbX=width/2-55,verbY=height-72;
              await drag(verbX,verbY,verbX,verbY);
              await commandRequest({commandPointer:[verbX,verbY,verbX,verbY,0]});
              // Project an actual friendly ship in the current camera; ordinary right-pick
              // resolution, visibility and current-slot messages remain authoritative.
              const selection=await page.evaluate(()=>hudProof.commands());
              const project=position=>{
                const r=position.map((v,i)=>v-selection.radar.cameraEye[i]),m=selection.radar.view,p=selection.radar.projection;
                const x=r[0]*m[0]+r[1]*m[3]+r[2]*m[6],y=r[0]*m[1]+r[1]*m[4]+r[2]*m[7],z=r[0]*m[2]+r[1]*m[5]+r[2]*m[8];
                return z<0?[width*(.5+x*p[0]/(-z)*.5),height*(.5-y*p[1]/(-z)*.5)]:null;
              };
              const picks=selection.ships.filter(s=>s.sideId===0&&s.sectorId===sector&&s.stationId<0&&s.position&&s.shipId!==webId)
                .map(s=>({ship:s,point:project(s.position)})).filter(s=>s.point&&s.point[0]>40&&s.point[0]<width*.7&&s.point[1]>40&&s.point[1]<height-150)
                .sort((a,b)=>Math.hypot(a.point[0]-width/2,a.point[1]-height/2)-Math.hypot(b.point[0]-width/2,b.point[1]-height/2));
              assert(picks.length,'visible ship command target');
              await drag(...picks[0].point,...picks[0].point,true);
              await sleep(1000);
              const ordered=await page.evaluate(()=>hudProof.commands());
              assert(ordered.current && ordered.current.targetType===0,'browser right click must select a real ship');
              const target=ordered.current.targetId;
              let witness=await commandRequest({});
              const recipients=witness.commands.ships.filter(s=>botIds.includes(s.ShipId));
              assert(recipients.some(s=>s.AcceptedTargetId===target && s.AcceptedCommandId===3),'receiving bots must accept the actual browser camera order');
              const before=recipients.map(s=>({id:s.ShipId,command:s.AcceptedCommandId,target:s.AcceptedTargetId,position:s.position}));
              await sleep(2500);witness=await commandRequest({});
              const after=witness.commands.ships.filter(s=>botIds.includes(s.ShipId)).map(s=>({id:s.ShipId,command:s.AcceptedCommandId,target:s.AcceptedTargetId,position:s.position}));
              const moved=after.some(s=>{const prior=before.find(b=>b.id===s.id);return prior&&s.position&&prior.position&&s.position.some((v,i)=>Math.abs(v-prior.position[i])>1);});
              if(!evidence.viewDeliveries?.length)assert(moved,'the first actual order must move receiving bots on the real server');
              (evidence.viewDeliveries??=[]).push({style,width,sender:webId,recipients:botIds,target,realWire:true,before,after,moved});save();
              for(const id of botIds) {const bot=bots.find(b=>b.shipId===id);await mcp('bot_behavior',{name:bot.name,push:'idle'},'hold-'+number+'-'+id);}
              await frame('ordered');
              // Follow a real selected teammate through both production camera transitions.
              const shared=group.find(id=>id!==webId&&id!==desktopId)??group[0];
              await page.evaluate(id=>hudProof.commandSelect(id),shared);await commandRequest({commandSelect:shared});
              await action('DroneFollow');await commandRequest({commandView:'DroneFollow'});await frame('drone-follow');
              await action('DroneCockpit');await commandRequest({commandView:'DroneCockpit'});await frame('drone-cockpit');
              await action('ViewCommand');await commandRequest({commandView:'ViewCommand'}); // returns to cockpit
            }
          }
          // Real autopilot bay docking in each head, then reopen the command camera.
          focus=station.position;
          await page.locator('#flight-dock').click();await commandRequest({phase:'docked',sector,commandDockStation:built.id});
          await page.waitForFunction(()=>gameMenu.metrics().flight.docked,{timeout:180000});
          for(const nextStyle of ['Classic','Modern']) {
            style=nextStyle;await page.getByRole('button',{name:style,exact:true}).click();
            for(const size of [[1920,1080],[800,480]]) {
              [width,height]=size;await resize(width,height);
              if(!(await page.evaluate(()=>hudProof.commands())).commandView) await action('ViewCommand');
              let d=await commandRequest({phase:'docked',sector,commandDockStation:built.id});if(!d.commands.commandView)await commandRequest({phase:'docked',sector,commandDockStation:built.id,commandView:'ViewCommand'});
              if (dockedModels) {
                await orientation(true);await anchor();
                await page.waitForFunction(()=>{const m=hudProof.commands().models;return m.rocks>0&&m.meshes>0&&m.pending===0;},null,{timeout:120000});
                await sleep(3000);
              }
              await cursor(width/2,height/2);const docked=await frame('docked-command',{phase:'docked',sector,commandDockStation:built.id});assert.equal(docked.info.stationId,built.id);assert.equal(docked.receipt.commands.StationId,built.id);
            }
          }
        }
        if(mode!=='commands-b-captures') {
          fs.writeFileSync(path.join(desktop,'stop'),'');await sleep(3000);
          // Timing uses the same connection and open tactical camera, with all readbacks outside windows.
          for(const nextStyle of ['Classic','Modern']) {
            style=nextStyle;await page.getByRole('button',{name:style,exact:true}).click();await resize(1920,1080);
            if(!(await page.evaluate(()=>hudProof.commands())).commandView)await action('ViewCommand');
            await page.evaluate(f=>hudProof.commandView('',f),focus);await cursor(960,540);await sleep(10000);
            if (dockedModels) assert((await page.evaluate(()=>hudProof.commands())).stationId>=0,'timing must remain docked');
            await page.evaluate(()=>hudProof.commandsEnable(false));await sample(nextStyle+'Before');
            await page.evaluate(()=>hudProof.commandsEnable(true));await sample(nextStyle+'After');
          }
        }
        assert.deepEqual(evidence.errors,[]);save();
      }
      async function capture(scene,extra={}) {
        const id=`${scene}-${style}-${width}`,request={id,phase:'commands',style,width,height,commands:true,...camera,...extra};
        fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify(request));fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
        const receipt=await waitFile(path.join(desktop,id+'.json'));
        const info=await page.evaluate(()=>hudProof.commands());
        assert.equal(info.sectorId,receipt.SectorId);
        await page.locator('#theCanvas').screenshot({path:path.join(destination,id+'.png')});
        evidence.captures.push({id,scene,style,width,height,desktop:receipt,info});save();return {receipt,info};
      }
      async function cycleBrowserTo(id) {
        for(let i=0;i<web.ships.length+3;i++) {
          if((await page.evaluate(()=>hudProof.commands())).commandee?.id===id)return;
          await action('CycleCommandee');
        }
        throw Error('Browser catalog cycle did not reach '+id);
      }
      if(mode!=='commands-timing') {
      for(const nextStyle of ['Classic','Modern']) {
        style=nextStyle;await page.getByRole('button',{name:style,exact:true}).click();
        for(const size of [[1920,1080],[800,480]]) {
          [width,height]=size;await resize(width,height);
          await desktopRequest({...camera,commandSelect:-1});await page.evaluate(()=>hudProof.commandSelect(-1));
          // Real reciprocal command chats deliver each pilot a queued order.
          await page.evaluate(([id,station])=>hudProof.commandSend(id,station),[desktopId,built.id]);
          await desktopRequest({...camera,commandSendTo:webId,commandStation:built.id});
          await page.waitForFunction(()=>hudProof.commands().queued!==null);
          const incoming=await capture('received');assert(incoming.info.queued);assert(incoming.info.arrows?.currentDirection);
          await action('AcceptCommand');
          await page.waitForFunction(()=>!hudProof.commands().queued && hudProof.commands().accepted);
          let witness=await desktopRequest({...camera,commandKey:'AcceptCommand'});
          // The desktop witnesses the browser's side-broadcast accepted slot over TCP.
          let ack=witness.commands.ships.find(s=>s.ShipId===webId);
          assert.equal(ack.AcceptedCommandId,3);assert.equal(ack.AcceptedTargetId,built.id);
          evidence.acknowledgement={ship:webId,command:ack.AcceptedCommandId,target:ack.AcceptedTargetId,seenByDesktop:true};
          const accepted=await capture('accepted');assert(accepted.info.arrows?.acceptedDirection);
          // Cycle the browser to the real desktop pilot, then issue through the catalog key.
          await cycleBrowserTo(desktopId);
          await desktopRequest({...camera,commandSelect:webId});
          await capture('commandee');
          await action('IssueBuild');
          witness=await desktopRequest(camera);
          assert(witness.commands.queued);assert.equal(witness.commands.queued.TargetId,built.id);
          evidence.delivery={sender:webId,recipient:desktopId,command:witness.commands.queued.CommandId,target:witness.commands.queued.TargetId,realWire:true};
          // Retarget both visible commandee captions to the same ordinary friendly ship for a semantic panel comparison.
          const shared=(await page.evaluate(()=>hudProof.commands())).ships.find(s=>s.SideId===undefined && s.sideId===0 && s.shipId!==webId && s.shipId!==desktopId && s.sectorId===sector && s.stationId<0 && s.parentId<0);
          if(shared) {await cycleBrowserTo(shared.shipId);await desktopRequest({...camera,commandSelect:shared.shipId});}
          await capture('issued');
          // Start/cancel ordinary server ripcords around each capture; no countdown state is injected.
          await page.evaluate(()=>hudProof.commandRipcord(-1));await desktopRequest({...camera,ripcordSector:-1});
          const home=(await page.evaluate(()=>hudProof.radar())).stations.find(s=>s.stationId===evidence.ripcordAnchor.id);
          assert(home,'home ripcord anchor');
          await page.evaluate(id=>hudProof.commandMap(id),home.clusterId);await action('Ripcord');
          await desktopRequest({...camera,ripcordSector:home.clusterId});
          await page.waitForFunction(()=>hudProof.commands().ripcord!==null);
          const rip=await capture('ripcord');assert(rip.info.ripcord);assert(rip.receipt.commands.ripcord);
          await action('Ripcord');await desktopRequest({...camera,ripcordSector:-1});
        }
      }
      }
      const info=await page.evaluate(()=>hudProof.commands());
      evidence.optional={leaderPrompt:info.leader,turret:info.turret,
        reason:'The ordinary two-pilot scout fixture has neither an elected human commander with a selected native drone nor a boarded carrier gunner; cross-head fixtures exercise both real state predicates and leader wire messages.'};
      if(mode!=='commands-captures') {
        await page.evaluate(([id,station])=>hudProof.commandSend(id,station),[desktopId,built.id]);
        await desktopRequest({...camera,commandSendTo:webId,commandStation:built.id});
        await page.waitForFunction(()=>hudProof.commands().queued!==null);await action('AcceptCommand');
        await desktopRequest({...camera,commandKey:'AcceptCommand'});await cycleBrowserTo(desktopId);
        // Keep the actual desktop witness and battle present for both variants.
        for(const nextStyle of ['Classic','Modern']) {
          await page.getByRole('button',{name:nextStyle,exact:true}).click();await resize(1920,1080);await sleep(10000);
          await page.evaluate(()=>hudProof.commandsEnable(false));await sample(nextStyle+'Before');
          await page.evaluate(()=>hudProof.commandsEnable(true));await sample(nextStyle+'After');
        }
      }
      assert.deepEqual(evidence.errors,[],'JavaScript page errors');save();
    }

    async function lifeProof() {
      evidence.slice='C4'; evidence.captures=[]; evidence.missing=[];
      const destination=path.join(path.dirname(out),'browser-captures');fs.mkdirSync(destination,{recursive:true});
      async function mcp(tool,args,name) {
        const file=path.join(dir,name+'.json');fs.appendFileSync(path.join(dir,'mcp_cmds.jsonl'),JSON.stringify({tool,args,result_file:file})+'\n');
        const receipt=await waitFile(file);assert(!receipt.isError,tool);
        return JSON.parse(receipt.content.filter(c=>c.type==='text').map(c=>c.text).join('\n'));
      }
      const bots=(await mcp('list_active_bots',{},'life-bots')).filter(b=>b.status==='active');
      for(let i=0;i<bots.length;i++)await mcp('bot_behavior',{name:bots[i].name,push:'idle'},'life-idle-'+i);
      let number=0,style='Classic',width=1920,height=1080;
      const desktopRequest=async(extra={})=>{
        const id='life-action-'+(++number);
        const request={id,phase:'life',style,width,height,c4:true,...extra};
        fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify(request));fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
        return waitFile(path.join(desktop,id+'.json'));
      };
      const first=await desktopRequest();
      const webId=(await page.evaluate(()=>hudProof.c4())).shipId,desktopId=first.c4.ShipId;
      const snapshot=await page.evaluate(()=>hudProof.radar());
      const sector=snapshot.sectorId;
      const center=[0,550,0],eye=[0,1250,3200];
      await page.evaluate(args=>hudProof.radarConfigure(...args),[true,'All',-1,eye,center]);
      await desktopRequest({radarMode:'All',stationId:-1,eye,center});
      async function combat(action,ship,extra={}) {
        fs.rmSync(path.join(dir,'combat-response.json'),{force:true});
        fs.writeFileSync(path.join(dir,'combat-request.json'),JSON.stringify({action,ship,...extra}));
        return waitFile(path.join(dir,'combat-response.json'));
      }
      async function capture(scene) {
        for(const nextStyle of ['Classic','Modern']) {
          style=nextStyle;await page.getByRole('button',{name:style,exact:true}).click();
          for(const size of [[1920,1080],[800,480]]) {
            [width,height]=size;await resize(width,height);
            const id=`${scene}-${style}-${width}`;
            if(scene==='hit')await combat('hud-hits',webId,{pilots:[webId,desktopId]});
            const request={id,phase:'life',style,width,height,c4:true,radarMode:'All',stationId:-1,eye,center};
            fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify(request));fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
            const receipt=await waitFile(path.join(desktop,id+'.json'));
            if(scene==='hit') await page.waitForFunction(()=>hudProof.c4().hit);
            const live=await page.evaluate(()=>hudProof.c4());
            if(scene==='pod') {assert(live.pod);assert(receipt.c4.pod);assert(live.frame.oxygenSecondsRemaining>0);}
            if(scene==='death') {assert(live.ghost);assert(live.hudRendered && live.drawnDeath && live.death);assert(receipt.c4.ghost);assert(receipt.c4.death);}
            if(scene==='hit') {assert(live.hit);assert(receipt.c4.hit);}
            await page.locator('#theCanvas').screenshot({path:path.join(destination,id+'.png')});
            const after=await page.evaluate(()=>hudProof.c4());
            evidence.captures.push({id,scene,style,width,height,desktop:receipt,browser:live,after});save();
          }
        }
      }
      // Cost windows share this live connection, renderer and desktop witness.
      // Captures happen first while both pilots still have a flying hull.
      await capture('flying');await capture('hit');
      const type=snapshot.stations.find(s=>s.sideId===0).stationTypeId;
      fs.writeFileSync(path.join(dir,'build-station.json'),JSON.stringify({sector,type}));
      const built=await waitFile(path.join(dir,'built-station.json'));
      await page.waitForFunction(id=>hudProof.radar().stations.some(s=>s.stationId===id),built.id);
      await sleep(1000); // ordinary host ticks observe the two-base peak
      evidence.baseDestroyed=await combat('hud-base-destroy',webId,{station:built.id});
      assert.equal(evidence.baseDestroyed.details.result,'Killed');
      let lastBaseReached=false;
      try {
        await page.waitForFunction(()=>hudProof.c4().objectives?.length>0,null,{timeout:15000});
        lastBaseReached=true;
      } catch(error) {
        if(error.name!=='TimeoutError')throw error;
        evidence.lastBaseAttempt={unavailable:String(error),host:evidence.baseDestroyed,browser:await page.evaluate(()=>hudProof.c4())};save();
      }
      if(lastBaseReached)await capture('last-base');
      if(mode!=='c4-captures') {
        // Both cost variants keep the same live witness and battle.
        for(const nextStyle of ['Classic','Modern']) {
          await page.getByRole('button',{name:nextStyle,exact:true}).click();await resize(1920,1080);await sleep(15000);
          await page.evaluate(()=>hudProof.c4Enable(false));await sample(nextStyle+'Before');
          await page.evaluate(()=>hudProof.c4Enable(true));await sample(nextStyle+'After');
        }
        fs.writeFileSync(path.join(path.dirname(out),'timing-done'),'');
        if (mode==='c4-timing') return;
      }
      evidence.eject=[];
      for(const id of [webId,desktopId])evidence.eject.push(await combat('chat-kill',id));
      await page.waitForFunction(()=>hudProof.c4().pod,null,{timeout:15000});await capture('pod');
      evidence.death=[];
      for(const id of [webId,desktopId])evidence.death.push(await combat('chat-kill',id));
      await page.waitForFunction(()=>hudProof.c4().ghost,null,{timeout:15000});await capture('death');
      const objectives=await page.evaluate(()=>hudProof.c4().objectives);
      evidence.lastBase={reached:lastBaseReached,reason:lastBaseReached?'Authoritative objectives after construction and real destruction of the second restart base':'Construction/destruction fixture did not produce an authoritative last-base objective.'};
      assert.equal(evidence.errors.length,0);save();
    }

    async function chatProof() {
      evidence.slice='C3'; evidence.captures=[]; evidence.missing=[];
      const destination=path.join(path.dirname(out),'browser-captures');fs.mkdirSync(destination,{recursive:true});
      const snapshot=await page.evaluate(()=>hudProof.radar());
      const sector=snapshot.sectorId, type=snapshot.stations.find(s=>s.sideId===0).stationTypeId;
      fs.writeFileSync(path.join(dir,'build-station.json'),JSON.stringify({sector,type}));
      const station=await waitFile(path.join(dir,'built-station.json'));
      await page.waitForFunction(id=>hudProof.radar().stations.some(s=>s.stationId===id),station.id);
      async function mcp(tool,args,name) {
        const file=path.join(dir,name+'.json');fs.appendFileSync(path.join(dir,'mcp_cmds.jsonl'),JSON.stringify({tool,args,result_file:file})+'\n');
        const receipt=await waitFile(file);assert(!receipt.isError,tool);
        return JSON.parse(receipt.content.filter(c=>c.type==='text').map(c=>c.text).join('\n'));
      }
      const bots=(await mcp('list_active_bots',{},'chat-bots')).filter(b=>b.status==='active');
      for(let i=0;i<bots.length;i++) await mcp('bot_behavior',{name:bots[i].name,push:'idle'},'chat-idle-'+i);
      evidence.botControls={routine:'idle',count:bots.length};
      let requestNumber=0;
      const desktopRequest=async(extra={})=>{
        const id='chat-action-'+(++requestNumber);
        const request={id,phase:'chat',style:gameStyle,width:gameWidth,height:gameHeight,chatSettings:true,...extra};
        fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify(request));fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
        return waitFile(path.join(desktop,id+'.json'));
      };
      let gameStyle='Classic',gameWidth=1920,gameHeight=1080;
      if(!mode.endsWith('timing')) {
        const goal=[0,550,0];
        const travel=desktopRequest({radarGoal:goal});await page.evaluate(goal=>hudProof.radarRendezvous(goal),goal);await travel;
        const until=Date.now()+120000;
        while(true) {
          const web=await page.evaluate(()=>hudProof.radar()),witness=await waitFile(path.join(desktop,'desktop-state.json'));
          const distance=p=>Math.hypot(...p.map((v,i)=>v-goal[i]));
          if(witness.position&&distance(web.ownPosition)<65&&distance(witness.position)<65&&web.speed<5&&witness.speed<5)break;
          if(Date.now()>until)throw Error('Chat rendezvous did not settle');await sleep(500);
        }
      }
      const center=station.position,eye=[center[0],center[1]+700,center[2]+3200];
      await page.evaluate(args=>hudProof.radarConfigure(...args),[true,'All',station.id,eye,center]);
      await page.evaluate(()=>hudProof.chatSettings(true,false));
      async function browserChat(text,tabs=0) {
        await page.locator('#theCanvas').focus();await action('StartChat');
        for(let i=0;i<tabs;i++)await action('CycleChatTarget');
        await page.keyboard.type(text,{delay:25});await action('StartChat');
        await page.waitForFunction(text=>hudProof.chat().rawChats.some(m=>m.message===text),text);
      }
      async function combat(action,ship) {
        fs.rmSync(path.join(dir,'combat-response.json'),{force:true});
        fs.writeFileSync(path.join(dir,'combat-request.json'),JSON.stringify({action,ship}));
        return waitFile(path.join(dir,'combat-response.json'));
      }
      const own=(await page.evaluate(()=>hudProof.chat())).shipId;
      const activeBefore=(await page.evaluate(()=>hudProof.chat())).rawChats.filter(m=>m.sidSender===-1&&m.message.includes('active in')).length;
      evidence.probe=await combat('chat-probe',own);
      await sleep(evidence.probe.details.DtRipcord*1000+1000);
      await page.waitForFunction(n=>hudProof.chat().rawChats.filter(m=>m.sidSender===-1&&m.message.includes('active in')).length>n,activeBefore);
      const destroyedBefore=(await page.evaluate(()=>hudProof.chat())).rawChats.filter(m=>m.sidSender===-1&&m.message.includes('was destroyed')).length;
      evidence.probeDestroy=await combat('chat-probe-destroy',own);
      assert.equal(evidence.probeDestroy.details.result,'Killed');
      await page.waitForFunction(n=>hudProof.chat().rawChats.filter(m=>m.sidSender===-1&&m.message.includes('was destroyed')).length>n,destroyedBefore);
      if(!mode.endsWith('timing')) {
        const actual=state().ships.filter(s=>s.sectorId===sector&&s.Name.startsWith('mcp-')&&s.Name!=='mcp-P1124-HUD'&&s.SideId!==0);
        const victims=actual.filter(s=>s.hullId>=0).slice(0,3);assert.equal(victims.length,3,'real enemy bots for death events');
        evidence.kill=[];
        // Fill all three ordinary slots with new observer events received by
        // both pilots; earlier self/ejection feedback is recipient-relative.
        for(const victim of victims) {
          const priorDeaths=(await page.evaluate(()=>hudProof.chat())).kills.filter(k=>k.shipId===victim.Id&&k.bDeathCredit).length;
          for(let attempt=0;attempt<3;attempt++) {
            evidence.kill.push(await combat('chat-kill',victim.Id));await sleep(300);
            if((await page.evaluate(()=>hudProof.chat())).kills.filter(k=>k.shipId===victim.Id&&k.bDeathCredit).length>priorDeaths)break;
          }
          assert((await page.evaluate(()=>hudProof.chat())).kills.filter(k=>k.shipId===victim.Id&&k.bDeathCredit).length>priorDeaths,'new real victim death packet');
          assert((await page.evaluate(()=>hudProof.chat())).ordinary.some(t=>t?.includes(victim.Name)&&t.includes('was killed')),'real matching kill feedback');
        }
        await browserChat('P1127 browser team');
        await browserChat('P1127 browser all',1);
        await browserChat('P1127 browser wing',1);
        await browserChat('P1127 browser sector',1);
        let receipt=await desktopRequest({chatText:'P1127 desktop all',chatChannel:'Everyone',chatSend:true});
        await page.waitForFunction(()=>hudProof.chat().rawChats.some(m=>m.message==='P1127 desktop all'));
        receipt=await desktopRequest({chatText:'P1127 desktop team',chatChannel:'Team',chatSend:true});
        await page.waitForFunction(()=>hudProof.chat().rawChats.some(m=>m.message==='P1127 desktop team'));
        evidence.delivery={browserSent:receipt.chat.rawChats.some(m=>m.Message==='P1127 browser team'),desktopSent:true};
        assert(evidence.delivery.browserSent,'browser text reached real desktop session');
        await action('ChatPageUp');
        assert((await page.evaluate(()=>hudProof.chat())).chat.offset>0,'real history scroll');
        await action('ChatPageDown');
        assert.equal((await page.evaluate(()=>hudProof.chat())).chat.offset,0);
        await page.locator('#flight-chat-history').click();
        await page.waitForFunction(()=>!hudProof.chat().history);
        await page.locator('#flight-chat-history').click();
        await page.waitForFunction(()=>hudProof.chat().history);
        await action('ChatPaneFilter');
        assert.equal((await page.evaluate(()=>hudProof.chat())).chat.filterLabel,'PLAYERS');
        await action('ChatPaneFilter');
        assert.equal((await page.evaluate(()=>hudProof.chat())).chat.filterLabel,'ALL');
        evidence.chatControls={historyScroll:true,historyToggle:true,playerFilter:true};
        for(const style of ['Classic','Modern']) {
          gameStyle=style;await page.getByRole('button',{name:style,exact:true}).click();
          for(const [width,height] of [[1920,1080],[800,480]]) {
            gameWidth=width;gameHeight=height;await resize(width,height);
            for(const scene of ['history','compose','browser-send','desktop-send']) {
              const id=`${scene}-${style}-${width}`;
              let extra={};
              const desktopId=receipt.chat.ShipId;
              if(scene==='compose') {
                await page.locator('#theCanvas').focus();await action('StartChat');
                await page.locator('#flight-chat-recipient').selectOption('ship:'+desktopId);
                await page.locator('#theCanvas').focus();await page.keyboard.type('P1127 composing wads / gm',{delay:25});
                await page.keyboard.press('F1');await page.keyboard.press('Tab');
                assert.equal((await page.evaluate(()=>gameMenu.metrics())).flight.keyboard.keyHelpOpen,false);
                await sleep(250);
                const controls=state().ships.find(s=>s.Id===own);
                assert.equal(controls.yaw,0);assert.equal(controls.pitch,0);assert.equal(controls.roll,0);assert.equal(controls.StateM & 49152,0);assert.equal(controls.StateM & 1008,0);
                evidence.composeNeutral={yaw:controls.yaw,pitch:controls.pitch,roll:controls.roll,weapons:controls.StateM & 49152,movement:controls.StateM & 1008};
                extra={chatText:'P1127 composing wads / gm',chatChannel:'Individual',chatRecipient:desktopId,chatSend:false};
              }
              if(scene==='browser-send') { await page.locator('#theCanvas').focus();await action('StartChat');extra={chatCancel:true}; }
              if(scene==='desktop-send')extra={chatText:'P1127 desktop '+style+' '+width,chatChannel:'Team',chatSend:true};
              await resize(width,height);
              const request={id,phase:'chat',style,width,height,chatSettings:true,radarMode:'All',stationId:station.id,eye,center,...extra};
              fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify(request));fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
              receipt=await waitFile(path.join(desktop,id+'.json'));
              if(scene==='desktop-send')await page.waitForFunction(t=>hudProof.chat().rawChats.some(m=>m.message===t),extra.chatText);
              if(scene==='browser-send') {
                // Refresh the witness after the browser's actual send has arrived.
                assert(receipt.chat.rawChats.some(m=>m.Message==='P1127 composing wads / gm'));
              }
              let info=await page.evaluate(()=>hudProof.chat());
              // A real server notice can arrive in the handoff interval. Once
              // both clients have it, refresh only the desktop read-only capture.
              const sameFeed=()=>JSON.stringify(info.chat.lines)===JSON.stringify(receipt.chat.chat.Lines)&&JSON.stringify(info.ordinary)===JSON.stringify(receipt.chat.ordinary);
              for(let attempt=1;attempt<=3 && !sameFeed();attempt++) {
                const refreshed={...request,id:id+'-refresh-'+attempt};
                delete refreshed.chatText;delete refreshed.chatSend;delete refreshed.chatCancel;
                fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify(refreshed));fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
                receipt=await waitFile(path.join(desktop,refreshed.id+'.json'));
                fs.copyFileSync(path.join(desktop,refreshed.id+'.png'),path.join(desktop,id+'.png'));
                info=await page.evaluate(()=>hudProof.chat());
              }
              assert.deepEqual(info.chat.lines,receipt.chat.chat.Lines);
              assert.deepEqual(info.ordinary,receipt.chat.ordinary);

              assert.equal(info.sectorId,receipt.SectorId);assert.equal(info.signature,receipt.chat.signature);assert.equal(info.radar.viewport.width,width);assert.equal(info.radar.viewport.height,height);
              const numbers=a=>a.map(n=>n===0?0:n);
              for(const key of ['cameraEye','view','projection'])assert.deepEqual(numbers(info.radar[key]),numbers(receipt.chat.radar[key]));
              await page.locator('#theCanvas').screenshot({path:path.join(destination,id+'.png')});
              evidence.captures.push({id,info,desktop:receipt});save();console.log('capture',id);
            }
          }
        }
      }
      await page.locator('#theCanvas').focus();await action('QuickChat');
      assert.equal((await page.evaluate(()=>hudProof.chat())).liveState,'Quick');
      await page.keyboard.press('Escape');
      evidence.quickChatOpenedAndCancelled=(await page.evaluate(()=>hudProof.chat())).liveState==='NotComposing';
      assert(evidence.quickChatOpenedAndCancelled);
      if(!mode.endsWith('captures')) {
        if(fs.existsSync(desktop))fs.writeFileSync(path.join(desktop,'stop'),'');await sleep(4000);
        // Retain identical scene, connection, viewport and frame probe; switch only C3.
        for(const style of ['Classic','Modern']) {
          await page.getByRole('button',{name:style,exact:true}).click();await resize(1920,1080);
          for(const enabled of [false,true]) {
            await page.evaluate(on=>hudProof.chatEnable(on),enabled);await sleep(15000);
            await sample('chat'+style+(enabled?'After':'Before'));
          }
          await page.locator('#theCanvas').focus();await action('StartChat');
          await page.keyboard.type('P1127 warm compose with a long typed line to exercise the existing width fitter',{delay:10});
          await sleep(15000);await sample('chat'+style+'Compose');
          await page.keyboard.press('Escape');
        }
      }
      assert.deepEqual(evidence.errors,[],'JavaScript page errors');save();
    }

    async function radarProof() {
      evidence.slice='Radar'; evidence.captures=[]; evidence.missing=[];
      const destination=path.join(path.dirname(out),'browser-captures'); fs.mkdirSync(destination,{recursive:true});
      const sector=(await page.evaluate(()=>hudProof.radar())).sectorId;
      const stations=(await page.evaluate(()=>hudProof.radar())).stations;
      const type=stations.find(s=>s.sideId===0).stationTypeId;
      // Reuse P1075's production station-construction fixture on the host thread.
      fs.writeFileSync(path.join(dir,'build-station.json'),JSON.stringify({sector,type}));
      const station=await waitFile(path.join(dir,'built-station.json'));
      await page.waitForFunction(id=>hudProof.radar().stations.some(s=>s.stationId===id),station.id);
      const inventoryFile=path.join(dir,'radar-inventory.json');
      fs.appendFileSync(path.join(dir,'mcp_cmds.jsonl'),JSON.stringify({tool:'list_active_bots',args:{},result_file:inventoryFile})+'\n');
      const inventory=await waitFile(inventoryFile);
      const bots=JSON.parse(inventory.content.filter(c=>c.type==='text').map(c=>c.text).join('\n')).filter(b=>b.status==='active');
      for(let i=0;i<bots.length;i++) {
        const file=path.join(dir,'radar-idle-'+i+'.json');
        fs.appendFileSync(path.join(dir,'mcp_cmds.jsonl'),JSON.stringify({tool:'bot_behavior',args:{name:bots[i].name,push:'idle'},result_file:file})+'\n');
        assert(!(await waitFile(file)).isError);
      }
      evidence.botControls={routine:'idle',count:bots.length};
      if(!mode.endsWith('timing')) {
        const goal=[0,550,0],request={id:'radar-rendezvous',phase:'radar',style:'Classic',width:1920,height:1080,radarGoal:goal};
        fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify(request));fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
        await page.evaluate(goal=>hudProof.radarRendezvous(goal),goal);
        const until=Date.now()+120000;
        while(true) {
          const web=await page.evaluate(()=>hudProof.radar());
          const witness=await waitFile(path.join(desktop,'desktop-state.json'));
          const distance=p=>Math.hypot(...p.map((v,i)=>v-goal[i]));
          if(witness.position && distance(web.ownPosition)<65 && distance(witness.position)<65 && web.speed<5 && witness.speed<5) break;
          if(Date.now()>until) throw new Error('Real rendezvous did not settle '+JSON.stringify({web:web.ownPosition,witness:witness.position}));
          await sleep(500);
        }
      }
      const center=station.position,eye=[center[0],center[1]+700,center[2]+3200];
      const configure=async(enabled,lod)=>page.evaluate(args=>hudProof.radarConfigure(...args),[enabled,lod,station.id,eye,center]);
      await configure(true,'All'); await sleep(8000);
      evidence.scene=await page.evaluate(()=>hudProof.radar()); save();
      if(!mode.endsWith('timing')) {
        for(const style of ['Classic','Modern']) {
          await page.getByRole('button',{name:style,exact:true}).click();
          for(const [width,height] of [[1920,1080],[800,480]]) {
            await resize(width,height);
            for(const radarMode of ['All','Default','Target','Minimal']) {
              const id=`${radarMode}-${style}-${width}`;
              await configure(true,radarMode); await sleep(500);
              const request={id,phase:'radar',style,width,height,radarMode,stationId:station.id,eye,center};
              fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify(request));fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
              const receipt=await waitFile(path.join(desktop,id+'.json'));
              const info=await page.evaluate(()=>hudProof.radar());
              assert.equal(info.sectorId,receipt.SectorId); assert.equal(info.mode,receipt.radar.mode);
              const numbers=a=>a.map(n=>n===0?0:n);
              assert.deepEqual(numbers(info.cameraEye),numbers(receipt.radar.cameraEye));assert.deepEqual(numbers(info.view),numbers(receipt.radar.view));assert.deepEqual(numbers(info.projection),numbers(receipt.radar.projection));
              assert.equal(info.viewport.width,width);assert.equal(info.viewport.height,height);
              await page.locator('#theCanvas').screenshot({path:path.join(destination,id+'.png')});
              evidence.captures.push({id,info,desktop:receipt});save();console.log('capture',id);
            }
          }
        }
      }
      if(!mode.endsWith('captures')) {
        if(fs.existsSync(desktop)) fs.writeFileSync(path.join(desktop,'stop'),'');
        await sleep(4000);
        // Exercise both code paths before measured windows. The interpreter and
        // deferred scene can still initialize during the first short sample;
        // retain those warmup counters separately instead of discarding bytes.
        evidence.timingWarmup = {secondsPerVariant:20};
        for(const enabled of [false,true]) {
          await configure(enabled,'All');
          await page.evaluate(()=>hudProof.radarReset());
          await sleep(20000);
          evidence.timingWarmup[enabled?'shared':'legacy'] = await page.evaluate(()=>hudProof.radar().cost);
          save();
        }
        for(const style of ['Classic','Modern']) {
          await page.getByRole('button',{name:style,exact:true}).click();
          for(const [width,height] of [[800,480],[1920,1080]]) {
            await resize(width,height);
            await configure(false,'All');await sample(`${style}${width}Before`);
            await configure(true,'All');await sample(`${style}${width}After`);
          }
        }
      }
      assert.deepEqual(evidence.errors,[],'JavaScript page errors');save();
    }
    async function targetProof() {
      evidence.slice='C2'; evidence.captures=[]; evidence.missing=[];
      const destination=path.join(path.dirname(out),'browser-captures'); fs.mkdirSync(destination,{recursive:true});
      const stations=(await page.evaluate(()=>hudProof.c2())).stations;
      const friendly=stations.find(s=>s.sideId===0);
      const liveEnemy=async()=>{
        const flight=(await page.evaluate(()=>gameMenu.metrics())).flight;
        const visible=new Set(flight.ships);
        return state().ships.find(s=>s.SideId===1&&s.sectorId===flight.sectorId&&s.StationId==null&&visible.has(s.Name));
      };
      let enemy=await liveEnemy();
      const enemyDeadline=Date.now()+180000;
      while(!enemy&&Date.now()<enemyDeadline) {await sleep(500);enemy=await liveEnemy();}
      if(!enemy) {
        enemy=state().ships.find(s=>s.SideId===1&&s.StationId==null);assert(enemy,'real enemy exists');
        await navigate(enemy.sectorId);evidence.rendezvous=enemy.sectorId;
        await sleep(3000);enemy=await liveEnemy();
      }
      assert(enemy,'real enemy in visited sector');
      // Freeze only the bots' ordinary control routines after they have actually
      // reached the battle. Their real poses, damage and visibility stay on wire;
      // idle prevents a target dying during the paired camera/lock handoff.
      const inventoryFile=path.join(dir,'c2-inventory.json');
      fs.appendFileSync(path.join(dir,'mcp_cmds.jsonl'),JSON.stringify({tool:'list_active_bots',args:{},result_file:inventoryFile})+'\n');
      const inventory=await waitFile(inventoryFile);
      const bots=JSON.parse(inventory.content.filter(c=>c.type==='text').map(c=>c.text).join('\n')).filter(b=>b.status==='active');
      for(let i=0;i<bots.length;i++) {
        const result=path.join(dir,'c2-idle-'+i+'.json');
        fs.appendFileSync(path.join(dir,'mcp_cmds.jsonl'),JSON.stringify({tool:'bot_behavior',args:{name:bots[i].name,push:'idle'},result_file:result})+'\n');
        const ack=await waitFile(result);assert(!ack.isError,'real bot idle command accepted');
      }
      evidence.botControls={routine:'idle',count:bots.length};
      await sleep(8000);enemy=await liveEnemy();assert(enemy,'visible real enemy after bot controls settle');

      await page.evaluate(id=>hudProof.target('Ship',id,'ship'),enemy.Id);
      if (!mode.endsWith('captures')) {
        // A real stationary target keeps the preview eligible across all six
        // windows, despite bots dying or warping during this live battle.
        await page.evaluate(id=>hudProof.target('Station',id,'travel'),friendly.stationId);
        await navigate(friendly.clusterId);
        await page.evaluate(id=>hudProof.target('Station',id,'station'),friendly.stationId);
        await sleep(3000);
        for (const style of ['Classic','Modern']) {
          await page.getByRole('button',{name:style,exact:true}).click();
          await page.evaluate(()=>hudProof.enable(false)); await sample(style+'C2Off');
          await page.evaluate(()=>{hudProof.enable(true);hudProof.preview(false);}); await sample(style+'C2NoPreview');
          await page.evaluate(()=>hudProof.preview(true)); await sample(style+'C2On');
        }
      }
      if(mode==='c2-timing') return;
      async function navigate(target) {
        for(let hop=0;hop<8;hop++) {
          const current=(await page.evaluate(()=>gameMenu.metrics())).flight.sectorId;
          if(current===target) return;
          const chart=state().chart, queue=[{sector:current,first:null}], seen=new Set([current]); let chosen=null;
          while(queue.length&&!chosen) {
            const from=queue.shift();
            for(const edge of chart.filter(w=>w.ClusterId===from.sector)) {
              if(seen.has(edge.destinationSectorId)) continue;
              const first=from.first??edge;
              if(edge.destinationSectorId===target) {chosen=first;break;}
              seen.add(edge.destinationSectorId);queue.push({sector:edge.destinationSectorId,first});
            }
          }
          assert(chosen,'known route');
          await page.locator('#flight-warp').selectOption(String(chosen.WarpId));
          await page.waitForFunction(id=>gameMenu.metrics().flight.sectorId===id,chosen.destinationSectorId,{timeout:180000});
          await sleep(500);
        }
        throw new Error('route did not arrive');
      }
      for(const scenario of ['lock','ship','offscreen','crowd','velocity','cockpit-velocity','station']) {
        if(scenario==='station') {
          await page.evaluate(id=>hudProof.target('Station',id,'travel'),friendly.stationId);await navigate(friendly.clusterId);
        } else if((await page.evaluate(()=>gameMenu.metrics())).flight.sectorId!==evidence.rendezvous) {
          await page.evaluate(id=>hudProof.target('Station',id,'travel'),friendly.stationId);await navigate(evidence.rendezvous);
        }
        for(const style of ['Classic','Modern']) {
          await page.getByRole('button',{name:style,exact:true}).click();
          for(const [width,height] of [[1920,1080],[800,480]]) {
            const id=`${scenario}-${style}-${width}`;
            let captured=false, reason='';
            for(let attempt=0;attempt<3&&!captured;attempt++) {
              try {
                let targetId=friendly.stationId,kind='Station';
                if(scenario!=='station') {
                  const deadline=Date.now()+30000;
                  enemy=await liveEnemy();
                  while(!enemy&&Date.now()<deadline) {await sleep(500);enemy=await liveEnemy();}
                  assert(enemy,'No surviving visible enemy in the real battle');
                  kind='Ship';targetId=enemy.Id;
                }
                await page.evaluate(([kind,id,scene])=>hudProof.target(kind,id,scene),[kind,targetId,scenario]);
                await resize(width,height);await sleep(500);
                if(scenario==='lock') await page.waitForFunction(()=>{const x=hudProof.c2();return x.lockBracket&&x.lockState.lockFraction>=.5&&x.lead&&x.lead.granted;},null,{timeout:45000});
                const request={id:id+'-try'+attempt,phase:scenario==='station'?'station':scenario==='lock'?'lock':'battle',scene:scenario,style,width,height,targetKind:kind,targetId,sector:(await page.evaluate(()=>gameMenu.metrics())).flight.sectorId};
                fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify(request));fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
                let receipt=await waitFile(path.join(desktop,request.id+'.json'),scenario==='lock'?60000:120000);
                const syncId=request.id+'-synced';
                fs.writeFileSync(path.join(desktop,'request.json.tmp'),JSON.stringify({...request,id:syncId}));fs.renameSync(path.join(desktop,'request.json.tmp'),path.join(desktop,'request.json'));
                receipt=await waitFile(path.join(desktop,syncId+'.json'),60000);
                const info=await page.evaluate(()=>hudProof.c2());
                assert.equal(info.viewport.width,width);assert.equal(info.viewport.height,height);assert.equal(info.sectorId,receipt.SectorId);
                assert.equal(info.target.id,targetId);assert.equal(receipt.targetHud.target.Id,targetId);assert(info.pane.present);
                if(scenario==='offscreen') {assert.equal(info.bracket,null);assert(info.bearing);}
                if(scenario==='lock') {assert(info.lockBracket);assert(info.lead?.granted);assert(receipt.targetHud.lockBracket);assert(receipt.targetHud.lead?.Granted);}
                fs.copyFileSync(path.join(desktop,syncId+'.png'),path.join(desktop,id+'.png'));
                await page.locator('#theCanvas').screenshot({path:path.join(destination,id+'.png')});
                evidence.captures.push({id,info,desktop:receipt});save();captured=true;console.log('capture',id,targetId);
              } catch(error) { reason=String(error);evidence.lastAttempt={id,info:await page.evaluate(()=>hudProof.c2())};save();console.log('retry',id,attempt,reason); }
            }
            if(!captured) {evidence.missing.push({id,reason});save();}
          }
        }
      }
      assert.deepEqual(evidence.errors,[],'JavaScript page errors');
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
