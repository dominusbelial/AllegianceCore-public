import {dotnet} from './_framework/dotnet.js';
try {
 const runtime=await dotnet.create();
 const api=await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
 const memory=()=>runtime.Module.HEAPU8.buffer.byteLength;
 postMessage({ready:true,bytes:memory(),transferred:performance.getEntriesByType('resource').reduce((n,r)=>n+r.encodedBodySize,0)});
 onmessage=({data})=>{
   try {
     if(data instanceof ArrayBuffer) postMessage(data,[data]);
     else postMessage({rows:Array.from(api.WorkerBench.Run(...data)),bytes:memory()});
   } catch(e){ postMessage({error:String(e)}) }
 };
} catch(e){postMessage({error:String(e)})}
