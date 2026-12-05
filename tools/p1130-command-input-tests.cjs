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
 let locks=0;document.activeElement=canvas;document.hidden=false;
 document.getElementById=id=>id==='theCanvas'?canvas:{dataset:{state:'Flight'}};
 canvas.width=width;canvas.height=height;canvas.focus=()=>document.activeElement=canvas;
 canvas.getBoundingClientRect=()=>({left:20,top:30,width:cssWidth,height:cssHeight});
 canvas.requestPointerLock=()=>{locks++;document.pointerLockElement=canvas;document.dispatch('pointerlockchange');return Promise.resolve()};
 document.exitPointerLock=()=>{document.pointerLockElement=null;document.dispatch('pointerlockchange')};
 document.documentElement={};window.setInterval=()=>1;window.clearInterval=()=>{};
 vm.runInNewContext(fs.readFileSync('src/Allegiance.ClientCore.Browser/wwwroot/flight-input.js','utf8'),
  {window,document,navigator:{getGamepads:()=>[]},console:{info(){}},Set,Promise});
 const detach=window.installFlightInput({invokeMethod(name,...args){calls.push([name,...args]);return name==='MouseToggleKey'&&args[0].includes('KeyM')}});
 function toggle(){window.dispatch('keydown',{code:'KeyM'});window.dispatch('keyup',{code:'KeyM'})}
 return {window,document,canvas,calls,detach,toggle,get locks(){return locks}};
}
for(const [width,height,cssWidth,cssHeight] of [[1920,1080,960,540],[800,480,800,480]]) {
 test(`mouse-flight off keeps command pointer free and scales ${width}x${height} picks`,()=>{
  const f=fixture(width,height,cssWidth,cssHeight);
  f.toggle();assert.equal(f.locks,1);assert.equal(f.document.pointerLockElement,f.canvas);
  f.toggle();assert.equal(f.document.pointerLockElement,null);
  const x=20+cssWidth*.25,y=30+cssHeight*.75;
  f.canvas.dispatch('mousemove',{clientX:x,clientY:y});
  const click=f.canvas.dispatch('mousedown',{clientX:x,clientY:y,buttons:1});
  assert.equal(click.prevented,true);assert.equal(f.locks,1);assert.equal(f.document.pointerLockElement,null);
  assert.deepEqual(Array.from(f.calls.findLast(c=>c[0]==='FlightPointer')),['FlightPointer',width*.25,height*.75]);
  assert.deepEqual(Array.from(f.calls.findLast(c=>c[0]==='FlightMouseButtons')),['FlightMouseButtons',1]);
  f.window.dispatch('mouseup',{buttons:0});assert.equal(f.calls.findLast(c=>c[0]==='FlightMouseButtons')[1],0);
  f.toggle();assert.equal(f.locks,2);f.detach();
 });
}
test('pointer lock continues to own relative steering without command coordinates',()=>{
 const f=fixture(800,480,800,480);f.toggle();f.calls.length=0;
 f.canvas.dispatch('mousemove',{clientX:50,clientY:50,movementX:4,movementY:-3});
 assert.ok(f.calls.some(c=>c[0]==='PointerMotion'&&c[1]===4&&c[2]===-3));
 assert.ok(!f.calls.some(c=>c[0]==='FlightPointer'));f.detach();
});
