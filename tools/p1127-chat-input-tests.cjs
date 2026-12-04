// DOM input ownership at the existing flight adapter boundary; no browser packages.
const {test}=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),vm=require('node:vm');
function fixture(){
 class Bus{
  constructor(){this.listeners=new Map()}
  addEventListener(n,f){const a=this.listeners.get(n)||[];a.push(f);this.listeners.set(n,a)}
  removeEventListener(n,f){this.listeners.set(n,(this.listeners.get(n)||[]).filter(x=>x!==f))}
  dispatch(n,data={}){const e={isTrusted:true,code:'',key:'',buttons:0,target:this,preventDefault(){this.prevented=true},stopImmediatePropagation(){this.stopped=true},...data};for(const f of this.listeners.get(n)||[]){f(e);if(e.stopped)break}return e}
  closest(){return null}
 }
 const window=new Bus(),document=new Bus(),canvas=new Bus(),calls=[];
 let active=false,last=new Set(),text='',full=0,pageKeys=0;
 document.activeElement=canvas;document.hidden=false;
 document.getElementById=id=>id==='theCanvas'?canvas:{dataset:{state:'Flight'}};
 document.documentElement={requestFullscreen(){full++;return Promise.resolve()}};
 document.exitPointerLock=()=>{};canvas.focus=()=>document.activeElement=canvas;
 window.setInterval=()=>1;window.clearInterval=()=>{};
 vm.runInNewContext(fs.readFileSync('src/Allegiance.ClientCore.Browser/wwwroot/flight-input.js','utf8'),{window,document,navigator:{getGamepads:()=>[]},console,Set,Promise});
 const detach=window.installFlightInput({invokeMethod(name,...args){
  calls.push([name,...args]);
  if(name==='FlightComposeActive')return active;
  if(name==='FlightComposeKeys'){
   let consumed=active;const keys=new Set(args[0]);
   if(keys.has('Enter')&&!last.has('Enter')){active=!active;consumed=true}
   if(keys.has('Escape')&&active){active=false;consumed=true}
   last=keys;return consumed;
  }
  if(name==='FlightChatText')text+=args[0];
  return false;
 }});
 window.addEventListener('keydown',()=>pageKeys++);
 const press=(code,key,extra={})=>{const e=window.dispatch('keydown',{code,key,...extra});window.dispatch('keyup',{code,key,...extra});return e};
 return {window,document,canvas,calls,press,detach,get active(){return active},get text(){return text},get full(){return full},get pageKeys(){return pageKeys}};
}
test('Enter opens synchronously and short typed taps are consumed before flight and page keys',()=>{
 const f=fixture();assert(f.press('Enter','Enter').prevented);assert(f.active);
 const start=f.calls.length;
 for(const [code,key] of [['KeyW','w'],['Space',' '],['Slash','/'],['KeyM','m'],['F1','F1']])assert(f.press(code,key).stopped);
 assert.equal(f.text,'w /m');assert.equal(f.pageKeys,0);
 assert(f.calls.slice(start).filter(c=>c[0]==='FlightKeys').every(c=>c[1].length===0));
 assert(!f.calls.slice(start).some(c=>c[0]==='MouseToggleKey'));
 f.press('Enter','Enter');assert(!f.active);f.detach();
});
test('compose owns Shift Tab Escape and browser chords without printable shortcut text',()=>{
 const f=fixture();f.press('Enter','Enter');
 assert(f.press('Tab','Tab',{shiftKey:true}).stopped);
 assert(f.press('KeyW','w',{ctrlKey:true}).stopped);assert.equal(f.text,'');
 assert(f.press('Escape','Escape').stopped);assert(!f.active);assert.equal(f.pageKeys,0);f.detach();
});
test('Alt Enter stays a trusted fullscreen gesture outside compose and is suppressed inside it',()=>{
 const f=fixture();f.press('Enter','Enter',{altKey:true});assert.equal(f.full,1);
 f.press('Enter','Enter');assert(f.active);
 f.press('Enter','Enter',{altKey:true});assert.equal(f.full,1);f.detach();
});
test('unrelated HTML text editors keep text and all shortcuts while game keys are released',()=>{
 const f=fixture();f.document.activeElement={closest:selector=>selector.includes('textarea')?{}:null};
 const before=f.calls.length;assert(!f.press('KeyW','w').prevented);
 assert(!f.calls.slice(before).some(c=>c[0]==='FlightComposeKeys'||c[0]==='FlightChatText'));f.detach();
});

test('the compose recipient picker keeps native arrow and type-ahead navigation',()=>{
 const f=fixture();f.press('Enter','Enter');
 f.document.activeElement={id:'flight-chat-recipient',closest:selector=>selector.includes('select')?{}:null};
 assert(!f.press('ArrowDown','ArrowDown').prevented);
 assert(!f.press('KeyP','p').prevented);assert.equal(f.text,'');assert(f.active);f.detach();
});
