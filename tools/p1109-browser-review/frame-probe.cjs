// Playwright addInitScript. Count existing KNI dispatches and browser API calls.
// Do not read back the framebuffer, synchronize the GPU, or serialize per frame.
module.exports = function installFrameProbe() {
  let frames, previous, counts = {}, firstFrame = null;
  const add = name => { if (frames) counts[name] = (counts[name] || 0) + 1; };
  // Scratch P1110 publishes emit two real-loader timings, once at promotion.
  for (const level of ['debug', 'log']) {
    const original = console[level];
    console[level] = function (...args) {
      if (frames && typeof args[0] === 'string' && args[0].startsWith('[p1110-layer]'))
        (counts.layers ??= []).push({at:performance.now(), message:args[0]});
      return original.apply(this, args);
    };
  }
  const intercept = (name, install) => Object.defineProperty(window, name, {
    configurable: true, set(value) {
      Object.defineProperty(window, name, { configurable: true, writable: true, value });
      install(value);
    }
  });
  intercept('nkJSObject', bridge => {
    bridge.funcMap = new Proxy(bridge.funcMap, {
      get(target, key, receiver) {
        if (frames && typeof key === 'string' && +key > 0 && typeof target[key] === 'function') add('kni');
        return Reflect.get(target, key, receiver);
      }
    });
  });
  intercept('preview', preview => {
    const start = preview.startFrames;
    preview.startFrames = function (instance) {
      const proto = Object.getPrototypeOf(instance), invoke = proto.invokeMethod;
      proto.invokeMethod = function (method, ...args) {
        add('jsToManaged');
        if (method !== 'TickDotNet') return invoke.call(this, method, ...args);
        const t = performance.now(), result = invoke.call(this, method, ...args);
        const end = performance.now();
        if (result && firstFrame === null) firstFrame = end;
        if (frames && result) {
          if (previous !== undefined) frames.push({ at: t, gap: t - previous, tick: end - t, ...counts });
          previous = t; counts = {};
        }
        return result;
      };
      return start.call(this, instance);
    };
  });
  const context = HTMLCanvasElement.prototype.getContext, seen = new WeakSet();
  HTMLCanvasElement.prototype.getContext = function (type, ...args) {
    const gl = context.call(this, type, ...args);
    if (this.id !== 'theCanvas' || !/^webgl2?$/.test(type) || !gl || seen.has(gl)) return gl;
    seen.add(gl);
    for (const [group, names] of Object.entries({
      draws: ['drawArrays','drawElements','drawRangeElements','drawArraysInstanced','drawElementsInstanced'],
      state: ['useProgram','enable','disable','activeTexture','bindTexture','bindBuffer','bindVertexArray','bindFramebuffer','bindRenderbuffer','blendFuncSeparate','blendEquationSeparate','depthFunc','depthMask','colorMask','cullFace','frontFace','scissor','viewport','vertexAttribPointer','enableVertexAttribArray','disableVertexAttribArray'],
      uploads: ['bufferData','bufferSubData'], textures: ['texImage2D','texSubImage2D'], readbacks: ['readPixels']
    })) for (const name of names) if (typeof gl[name] === 'function') {
      const original = gl[name];
      gl[name] = function (...values) {
        add(group); add(name);
        if (window.reviewTraceUploads && frames && name === 'texImage2D' && ([1,4,8,16,24,25,32,128,256,384,480].includes(counts[name]) || (values[3] === 1024 && values[4] === 1820))) {
          (counts.traces ??= []).push([counts[name], DotNet.invokeMethod('Allegiance.ClientCore.Browser','ReviewCallstack')]);
        }
        return original.apply(this, values);
      };
    }
    return gl;
  };
  window.reviewFrame = {
    start() { previous = undefined; counts = {}; frames = []; },
    snapshot() { return {firstFrame, frames}; },
    stop() { const result = frames; frames = null; return {firstFrame, frames: result, tailCounts: counts}; }
  };
};
