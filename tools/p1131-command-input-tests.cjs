// Real flight-input.js, headless DOM event delivery for free-pointer commands.
const {test}=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),vm=require('node:vm');
function fixture(width,height,cssWidth,cssHeight) {
 class Bus {
  constructor(){this.listeners=new Map()}
  addEventListener(name,handler){const all=this.listeners.get(name)||[];all.push(handler);this.listeners.set(name,all)}
  removeEventListener(name,handler){this.listeners.set(name,(this.listeners.get(name)||[]).filter(h=>h!==handler))}
  dispatch(name,data={}){const event={target:this,code:'',key:'',buttons:0,isTrusted:true,preventDefault(){this.prevented=true},...data};for(const fn of this.listeners.get(name)||[])fn(event);return event}
  closest(){return null}
 }
 const window=new Bus(),document=new Bus(),canvas=new Bus(),calls=[];
 let locks=0,commandActive=false,state='Flight';document.activeElement=canvas;document.hidden=false;
 document.getElementById=id=>id==='theCanvas'?canvas:{dataset:{state}};
 canvas.width=width;canvas.height=height;canvas.focus=()=>document.activeElement=canvas;
 canvas.getBoundingClientRect=()=>({left:20,top:30,width:cssWidth,height:cssHeight});
 canvas.requestPointerLock=()=>{locks++;document.pointerLockElement=canvas;document.dispatch('pointerlockchange');return Promise.resolve()};
 document.exitPointerLock=()=>{document.pointerLockElement=null;document.dispatch('pointerlockchange')};
 document.documentElement={};window.setInterval=()=>1;window.clearInterval=()=>{};
 vm.runInNewContext(fs.readFileSync('src/Allegiance.ClientCore.Browser/wwwroot/flight-input.js','utf8'),
  {window,document,navigator:{getGamepads:()=>[]},console:{info(){}},Set,Promise});
 const detach=window.installFlightInput({invokeMethod(name,...args){calls.push([name,...args]);return name==='CommandViewActive'?commandActive:name==='CommandCameraKey'?args[0].includes('F3'):name==='MouseToggleKey'&&args[0].includes('KeyM')}});
 function toggle(){window.dispatch('keydown',{code:'KeyM'});window.dispatch('keyup',{code:'KeyM'})}
 return {window,document,canvas,calls,detach,toggle,get locks(){return locks},set command(value){commandActive=value},set state(value){state=value}};
}

for(const [width,height,cssWidth,cssHeight] of [[1920,1080,960,540],[800,480,640,384]]) {
 test(`command key releases capture without losing the held edge at ${width}`,()=>{
  const f=fixture(width,height,cssWidth,cssHeight);f.toggle();assert.equal(f.locks,1);
  const key=f.window.dispatch('keydown',{code:'F3'});assert.equal(key.prevented,true);
  assert.equal(f.document.pointerLockElement,null);
  assert.ok(Array.from(f.calls.findLast(c=>c[0]==='FlightKeys')[1]).includes('F3'));
  f.command=true;
  f.canvas.dispatch('mousedown',{clientX:20+cssWidth/2,clientY:30+cssHeight/2,buttons:1});
  assert.deepEqual(Array.from(f.calls.findLast(c=>c[0]==='FlightPointer')),['FlightPointer',width/2,height/2]);
  assert.equal(f.locks,1);f.detach();
 });
 test(`docked command camera routes the canvas to world picks at ${width}`,()=>{
  const f=fixture(width,height,cssWidth,cssHeight);f.state='Hangar';f.command=true;
  f.canvas.dispatch('mousedown',{clientX:20+cssWidth*.25,clientY:30+cssHeight*.75,buttons:1});
  assert.deepEqual(Array.from(f.calls.findLast(c=>c[0]==='FlightPointer')),['FlightPointer',width*.25,height*.75]);
  assert.ok(!f.calls.some(c=>c[0]==='HangarPointer'));assert.equal(f.locks,0);f.detach();
 });
}

test('command wheel forwards native zoom notches and keeps hangar wheel separate',()=>{
 const f=fixture(800,480,800,480);f.state='Hangar';f.command=true;
 assert.equal(f.canvas.dispatch('wheel',{deltaY:-120}).prevented,true);
 assert.deepEqual(Array.from(f.calls.findLast(c=>c[0]==='CommandWheel')),['CommandWheel',1]);
 f.canvas.dispatch('wheel',{deltaY:120});
 assert.deepEqual(Array.from(f.calls.findLast(c=>c[0]==='CommandWheel')),['CommandWheel',-1]);
 assert.ok(!f.calls.some(c=>c[0]==='HangarPointer'));f.detach();
});
