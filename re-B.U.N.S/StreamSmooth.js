/* Frame smoothing for the play.xbox video (30 -> 60 fps), optional. Injected by PlayWindow.ApplySharpenAsync
 * (__SMOOTH__ = true/false). Motion-compensated interpolation in WebGL2, no neural network:
 *  1. each new video frame is uploaded and shrunk to a luma pyramid (1/4, 1/8, 1/16 size);
 *  2. a symmetric block search runs coarse to fine, in the coordinates of the in-between frame: for each pixel it
 *     picks the motion v that makes (previous frame at p - v/2) look most like (new frame at p + v/2);
 *  3. a 3x3 vector median removes stray vectors;
 *  4. the in-between frame averages both frames warped to the middle; where the two disagree (hidden/uncovered areas,
 *     scene cuts, motion beyond the search range) it falls back to the real new frame instead of a double image.
 * The canvas shows the in-between frame when the new frame arrives and the real frame half an interval later, so the
 * added delay is about half a source frame plus the shader time. Streams already above ~40 fps are left alone.
 * It cooperates with StreamSharpen.js: the CAS sharpening runs in this script's final pass while it is active, and
 * the F9 compare key (showing the original picture) also switches smoothing off.
 */
(function (ON, FORCE30) {
  'use strict';
  var W = window;
  if (W.__rbSmooth) { W.__rbSmooth.set(ON, FORCE30); return; }

  var VS = '#version 300 es\nvoid main(){vec2 pos=vec2((gl_VertexID<<1)&2,gl_VertexID&2);gl_Position=vec4(pos*2.0-1.0,0.0,1.0);}';
  var HD = '#version 300 es\nprecision highp float;precision highp int;precision highp sampler2D;\nout vec4 o;\n';
  var FS = {};

  // full-size RGB -> luma at 1/4 size (four bilinear taps = a 4x4 box)
  FS.down4 = HD +
    'uniform sampler2D uSrc;uniform vec2 uOut;uniform vec2 uSrcTexel;\n' +
    'void main(){vec2 uv=gl_FragCoord.xy/uOut;\n' +
    ' vec3 c=texture(uSrc,uv+vec2(-1.,-1.)*uSrcTexel).rgb+texture(uSrc,uv+vec2(1.,-1.)*uSrcTexel).rgb+\n' +
    '  texture(uSrc,uv+vec2(-1.,1.)*uSrcTexel).rgb+texture(uSrc,uv+vec2(1.,1.)*uSrcTexel).rgb;\n' +
    ' o=vec4(dot(c*0.25,vec3(0.299,0.587,0.114)),0.,0.,1.);}';

  // luma 2x2 box (one bilinear tap on the block corner)
  FS.down2 = HD +
    'uniform sampler2D uSrc;uniform vec2 uOut;\n' +
    'void main(){o=vec4(texture(uSrc,gl_FragCoord.xy/uOut).r,0.,0.,1.);}';

  // symmetric block search around the coarser level's vector; output = (vx, vy in full-size pixels, SAD, 1)
  FS.flow = HD +
    'uniform sampler2D uPrev;uniform sampler2D uCur;uniform sampler2D uInit;\n' +
    'uniform vec2 uRes;uniform vec2 uScale;uniform float uHasInit;uniform int uR;uniform float uLamZ;uniform float uLamI;\n' +
    'void main(){\n' +
    ' vec2 pix=gl_FragCoord.xy;vec2 texel=1.0/uRes;\n' +
    ' vec2 v0=vec2(0.0);\n' +
    ' if(uHasInit>0.5){ivec2 ci=ivec2(floor(pix*texel*vec2(textureSize(uInit,0))));v0=floor(texelFetch(uInit,ci,0).xy/uScale+0.5);}\n' +
    ' float bestC=1e9;float bestS=0.0;vec2 bv=v0;\n' +
    ' for(int j=-uR;j<=uR;j++){for(int i=-uR;i<=uR;i++){\n' +
    '  vec2 v=v0+vec2(float(i),float(j));\n' +
    '  vec2 hp=pix-0.5*v;vec2 hc=pix+0.5*v;\n' +
    '  float sad=0.0;\n' +
    '  for(int y=-2;y<=2;y++){for(int x=-2;x<=2;x++){\n' +
    '   vec2 off=vec2(float(x),float(y));\n' +
    '   sad+=abs(textureLod(uPrev,(hp+off)*texel,0.0).r-textureLod(uCur,(hc+off)*texel,0.0).r);\n' +
    '  }}\n' +
    '  sad*=0.04;\n' +
    '  float c=sad+uLamZ*length(v*uScale)+uLamI*length((v-v0)*uScale);\n' +
    '  if(c<bestC){bestC=c;bestS=sad;bv=v;}\n' +
    ' }}\n' +
    ' o=vec4(bv*uScale,bestS,1.0);}';

  // 3x3 vector median (keeps the vector closest to all its neighbours)
  FS.median = HD +
    'uniform sampler2D uFlow;\n' +
    'void main(){ivec2 p=ivec2(gl_FragCoord.xy);ivec2 sz=textureSize(uFlow,0);\n' +
    ' vec4 s[9];int k=0;\n' +
    ' for(int j=-1;j<=1;j++){for(int i=-1;i<=1;i++){s[k]=texelFetch(uFlow,clamp(p+ivec2(i,j),ivec2(0),sz-1),0);k++;}}\n' +
    ' float best=1e9;int bi=4;\n' +
    ' for(int a=0;a<9;a++){float t=0.0;for(int b=0;b<9;b++){t+=length(s[a].xy-s[b].xy);}\n' +
    '  if(a==4)t*=0.9;if(t<best){best=t;bi=a;}}\n' +
    ' o=s[bi];}';

  // the in-between frame
  FS.interp = HD +
    'uniform sampler2D uPrev;uniform sampler2D uCur;uniform sampler2D uFlow;\n' +
    'uniform vec2 uSize;uniform vec2 uTexel;uniform vec4 uTh;\n' +
    'void main(){vec2 uv=gl_FragCoord.xy/uSize;\n' +
    ' vec4 f=texture(uFlow,uv);vec2 v=f.xy*uTexel;\n' +
    ' vec3 a=texture(uPrev,uv-0.5*v).rgb;vec3 b=texture(uCur,uv+0.5*v).rgb;vec3 z=texture(uCur,uv).rgb;\n' +
    ' vec3 df=abs(a-b);float d=max(df.r,max(df.g,df.b));\n' +
    ' float w=max(smoothstep(uTh.z,uTh.w,d),smoothstep(uTh.x,uTh.y,f.z));\n' +
    ' o=vec4(mix(0.5*(a+b),z,w),1.0);}';

  // to the canvas, with AMD FidelityFX CAS sharpening (same shader as StreamSharpen.js) when uSharp > 0
  FS.present = HD +
    'uniform sampler2D uSrc;uniform vec2 uSize;uniform float uSharp;uniform float uFlip;\n' +
    'const float PEAK=0.8*-3.0+8.0;\n' +
    'void main(){vec2 tx=1.0/uSize;\n' +
    ' vec2 uv=vec2(gl_FragCoord.x,uFlip>0.5?uSize.y-gl_FragCoord.y:gl_FragCoord.y)*tx;\n' +
    ' vec3 e=texture(uSrc,uv).rgb;\n' +
    ' if(uSharp<=0.001){o=vec4(e,1.0);return;}\n' +
    ' vec3 b=texture(uSrc,uv+tx*vec2(0,1)).rgb;vec3 d=texture(uSrc,uv+tx*vec2(-1,0)).rgb;\n' +
    ' vec3 f=texture(uSrc,uv+tx*vec2(1,0)).rgb;vec3 h=texture(uSrc,uv+tx*vec2(0,-1)).rgb;\n' +
    ' vec3 a=texture(uSrc,uv+tx*vec2(-1,1)).rgb;vec3 c=texture(uSrc,uv+tx*vec2(1,1)).rgb;\n' +
    ' vec3 g=texture(uSrc,uv+tx*vec2(-1,-1)).rgb;vec3 i=texture(uSrc,uv+tx*vec2(1,-1)).rgb;\n' +
    ' vec3 mn=min(min(min(d,e),min(f,b)),h);vec3 mx=max(max(max(d,e),max(f,b)),h);\n' +
    ' mn+=min(min(a,c),min(g,i));mx+=max(max(a,c),max(g,i));\n' +
    ' vec3 rcp=1.0/max(mx,1e-4);vec3 amp=clamp(min(mn,2.0-mx)*rcp,0.0,1.0);amp=inversesqrt(amp);\n' +
    ' vec3 w=-(1.0/(amp*PEAK));vec3 rw=1.0/(4.0*w+1.0);\n' +
    ' vec3 outc=clamp(((b+d+f+h)*w+e)*rw,0.0,1.0);\n' +
    ' o=vec4(mix(e,outc,uSharp),1.0);}';

  function compile(gl, type, src) {
    var s = gl.createShader(type); gl.shaderSource(s, src); gl.compileShader(s);
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s));
    return s;
  }

  // Tuning: zero-motion / continuity bias per full-size pixel of vector, and the fall-back thresholds
  // (c0..c1 = block-match error, d0..d1 = disagreement of the two warped taps).
  var TUNE = { lamZ: 0.00015, lamI: 0.0004, c0: 0.05, c1: 0.12, d0: 0.10, d1: 0.28 };

  /** All GPU work for one video size. Exposed as __rbSmooth.createCore so it can be tested on synthetic frames. */
  function createCore(gl, w, h, tune) {
    var T = tune || TUNE;
    if (!gl.getExtension('EXT_color_buffer_float') && !gl.getExtension('EXT_color_buffer_half_float')) throw new Error('float render targets unavailable');
    var vs = compile(gl, gl.VERTEX_SHADER, VS), progs = {}, fsr = null;
    function prog(name) {
      if (progs[name]) return progs[name];
      var p = gl.createProgram(); gl.attachShader(p, vs); gl.attachShader(p, compile(gl, gl.FRAGMENT_SHADER, FS[name])); gl.linkProgram(p);
      if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(name + ': ' + gl.getProgramInfoLog(p));
      return (progs[name] = { p: p, loc: {} });
    }
    function U(o, n) { var l = o.loc[n]; if (l === undefined) { l = gl.getUniformLocation(o.p, n); o.loc[n] = l; } return l; }
    function mk(tw, th, ifmt, fmt, type) {
      var t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t);
      gl.texImage2D(gl.TEXTURE_2D, 0, ifmt, tw, th, 0, fmt, type, null);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
      var f = gl.createFramebuffer(); gl.bindFramebuffer(gl.FRAMEBUFFER, f);
      gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, t, 0);
      if (gl.checkFramebufferStatus(gl.FRAMEBUFFER) !== gl.FRAMEBUFFER_COMPLETE) throw new Error('render target not supported');
      return { t: t, f: f, w: tw, h: th };
    }
    var w1 = Math.ceil(w / 4), h1 = Math.ceil(h / 4), w2 = Math.ceil(w1 / 2), h2 = Math.ceil(h1 / 2), w3 = Math.ceil(w2 / 2), h3 = Math.ceil(h2 / 2);
    var L = [{ w: w1, h: h1 }, { w: w2, h: h2 }, { w: w3, h: h3 }];
    var frames = [], pyr = [], flow = [], k, s;
    for (s = 0; s < 2; s++) {
      frames.push(mk(w, h, gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE));
      var pl = []; for (k = 0; k < 3; k++) pl.push(mk(L[k].w, L[k].h, gl.R8, gl.RED, gl.UNSIGNED_BYTE)); pyr.push(pl);
    }
    for (k = 0; k < 3; k++) flow.push(mk(L[k].w, L[k].h, gl.RGBA16F, gl.RGBA, gl.HALF_FLOAT));
    var flowS = mk(w1, h1, gl.RGBA16F, gl.RGBA, gl.HALF_FLOAT);
    var interp = mk(w, h, gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE);

    // one full-screen pass: texs = [[samplerName, texture], ...] on units 0..n
    function run(name, target, texs, set) {
      var o = prog(name);
      gl.useProgram(o.p); gl.bindFramebuffer(gl.FRAMEBUFFER, target ? target.f : null);
      gl.viewport(0, 0, target ? target.w : w, target ? target.h : h);
      for (var i = 0; i < texs.length; i++) {
        gl.activeTexture(gl.TEXTURE0 + i); gl.bindTexture(gl.TEXTURE_2D, texs[i][1]); gl.uniform1i(U(o, texs[i][0]), i);
      }
      set(o);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
    }

    return {
      w: w, h: h,
      /** Uploads a video frame (or canvas) into slot 0/1 and builds its luma pyramid. */
      load: function (slot, src) {
        gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, frames[slot].t);
        gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, gl.RGBA, gl.UNSIGNED_BYTE, src);
        run('down4', pyr[slot][0], [['uSrc', frames[slot].t]], function (o) { gl.uniform2f(U(o, 'uOut'), w1, h1); gl.uniform2f(U(o, 'uSrcTexel'), 1 / w, 1 / h); });
        run('down2', pyr[slot][1], [['uSrc', pyr[slot][0].t]], function (o) { gl.uniform2f(U(o, 'uOut'), w2, h2); });
        run('down2', pyr[slot][2], [['uSrc', pyr[slot][1].t]], function (o) { gl.uniform2f(U(o, 'uOut'), w3, h3); });
      },
      /** Builds the in-between frame of slots p (older) and c (newer) into an internal texture. */
      interpolate: function (p, c) {
        for (var k = 2; k >= 0; k--) {
          (function (k) {
            run('flow', flow[k], [['uPrev', pyr[p][k].t], ['uCur', pyr[c][k].t], ['uInit', k < 2 ? flow[k + 1].t : pyr[p][k].t]], function (o) {
              gl.uniform2f(U(o, 'uRes'), L[k].w, L[k].h); gl.uniform2f(U(o, 'uScale'), w / L[k].w, h / L[k].h);
              gl.uniform1f(U(o, 'uHasInit'), k < 2 ? 1 : 0); gl.uniform1i(U(o, 'uR'), k === 2 ? 6 : 2);
              gl.uniform1f(U(o, 'uLamZ'), T.lamZ); gl.uniform1f(U(o, 'uLamI'), T.lamI);
            });
          })(k);
        }
        run('median', flowS, [['uFlow', flow[0].t]], function () { });
        run('interp', interp, [['uPrev', frames[p].t], ['uCur', frames[c].t], ['uFlow', flowS.t]], function (o) {
          gl.uniform2f(U(o, 'uSize'), w, h); gl.uniform2f(U(o, 'uTexel'), 1 / w, 1 / h); gl.uniform4f(U(o, 'uTh'), T.c0, T.c1, T.d0, T.d1);
        });
      },
      /** Draws the in-between frame ('interp') or the real frame in a slot ('frame') to the canvas, sharpened by sharp (0..1). */
      show: function (kind, slot, sharp) {
        var tex = kind === 'interp' ? interp.t : frames[slot].t, c = gl.canvas, sh = W.__rbSharp, out = null;
        if (sh && sh.up && !sh.bypass && S.v && S.v.videoWidth === w) out = sh.outSize(S.v);
        var cw = out && out.up ? out.w : w, ch = out && out.up ? out.h : h;
        if (c.width !== cw || c.height !== ch) { c.width = cw; c.height = ch; }
        if (out && out.up) {
          if (!fsr) fsr = sh.createUpscaler(gl);
          fsr.run(tex, w, h, cw, ch, sharp || 0);
          return;
        }
        run('present', null, [['uSrc', tex]], function (o) {
          gl.uniform2f(U(o, 'uSize'), w, h); gl.uniform1f(U(o, 'uSharp'), sharp || 0); gl.uniform1f(U(o, 'uFlip'), 1);
        });
      },
      finish: function () { gl.finish(); },
      /** Test helper: the in-between frame as RGBA bytes, first row = top of the picture. */
      readInterp: function () {
        var out = new Uint8Array(w * h * 4);
        gl.bindFramebuffer(gl.FRAMEBUFFER, interp.f); gl.readPixels(0, 0, w, h, gl.RGBA, gl.UNSIGNED_BYTE, out);
        return out;
      }
    };
  }

  var S = {
    on: ON, force30: FORCE30, lastSource: null, v: null, c: null, gl: null, core: null, active: false, failed: false, slow: false, slowN: 0,
    status: 'off', line: '', T: 0, lastNow: 0, slot: 0, prev: -1, pend: -1, showAt: 0, rid: 0, raf: 0, gpu: 0, n: 0
  };
  S.createCore = createCore;

  function pickVideo() {
    var best = null, area = 0, vs = document.querySelectorAll('video');
    for (var i = 0; i < vs.length; i++) {
      var v = vs[i], r = v.getBoundingClientRect(), ar = r.width * r.height;
      if (v.videoWidth > 0 && ar > area) { best = v; area = ar; }
    }
    return best;
  }

  function place() {
    var v = S.v, c = S.c; if (!v || !c) return;
    var r = v.getBoundingClientRect();
    c.style.left = r.left + 'px'; c.style.top = r.top + 'px'; c.style.width = r.width + 'px'; c.style.height = r.height + 'px';
  }

  // sharpening strength (0..1) for the CAS in the final pass; the simple filter is a CSS filter on the canvas instead
  function sharpen() {
    var sh = W.__rbSharp;
    if (!sh || !(sh.enh || sh.up) || sh.failed || sh.bypass || !sh.amountNow) return 0;
    return Math.min(1, sh.amountNow());
  }

  function tell(active) {
    var sh = W.__rbSharp; if (!sh) return;
    sh.smoothActive = active;
    if (sh.refresh) sh.refresh();
  }

  function activate() {
    S.active = true; S.prev = -1; S.pend = -1; S.slot = 0; S.lastUnique = 0;
    S.c.style.display = 'block'; place(); tell(true);
  }
  function deactivate() {
    S.active = false; S.pend = -1; S.line = '';
    if (S.c) S.c.style.display = 'none';
    tell(false);
  }

  // Look for sustained alternating motion and repeats. A still picture alone is ambiguous.
  function repeatCadence() {
    var previous = null, lastRepeat = null, streak = 0, misses = 0, locked = false;
    return function (pixels) {
      var changed = 0;
      if (previous) {
        for (var i = 0; i < pixels.length; i += 4) {
          var delta = Math.abs(pixels[i] - previous[i]) + Math.abs(pixels[i+1] - previous[i+1]) + Math.abs(pixels[i+2] - previous[i+2]);
          if (delta > 12) changed++;
        }
      }
      var repeat = previous !== null && changed <= pixels.length / 400;
      var alternates = previous !== null && repeat !== lastRepeat;
      streak = alternates ? streak + 1 : 0;
      misses = alternates ? 0 : misses + 1;
      if (streak >= 12) locked = true;
      if (misses >= 3) locked = false;
      previous = pixels;
      lastRepeat = repeat;
      return { locked: locked, repeat: repeat };
    };
  }

  function sampleRepeat(video) {
    if (!S.sample) {
      var canvas = document.createElement('canvas');
      canvas.width = 64; canvas.height = 36;
      S.sample = canvas.getContext('2d', { willReadFrequently: true });
      S.detect = repeatCadence();
    }
    S.sample.drawImage(video, 0, 0, 64, 36);
    return S.detect(S.sample.getImageData(0, 0, 64, 36).data);
  }

  function onFrame(now, metadata) {
    var v = S.v; if (!v) return;
    S.rid = v.requestVideoFrameCallback(onFrame);
    try {
      if (!S.core || v.videoWidth !== S.core.w || v.videoHeight !== S.core.h) { restart(); return; }
      var dt = S.lastNow ? now - S.lastNow : 0; S.lastNow = now;
      if (dt > 1 && dt < 250) S.T = S.T ? S.T * 0.85 + dt * 0.15 : dt;
      var sh = W.__rbSharp, bypass = !!(sh && sh.bypass), T = S.T;
      var paired = false;
      var forced = S.force30 && !bypass && !S.slow;
      var sourceTime = metadata && Number.isFinite(metadata.mediaTime) ? metadata.mediaTime * 1000 : now;
      if (forced) {
        // Select one source picture per game tick, even when compression changes both copies.
        // Media timestamps keep this independent of browser callback jitter.
        var elapsed = S.lastSource === null ? Infinity : sourceTime - S.lastSource;
        if (elapsed >= 0 && elapsed < 25) return;
        S.lastSource = sourceTime;
        if (elapsed < 0 || elapsed > 100) S.prev = -1;
        T = 1000 / 30;
      } else S.lastSource = null;
      if (!forced && !bypass && !S.slow && T >= 14 && T <= 20 && dt >= 9 && dt <= 25) {
        var cadence = sampleRepeat(v);
        paired = cadence.locked;
        if (paired && cadence.repeat) return;
        if (paired) T *= 2;
      } else S.sample = null;
      var inRange = T > 0 && (S.active ? (T >= 22 && T <= 60) : (T >= 26 && T <= 50));
      var want = S.on && !bypass && inRange && !S.slow;
      if (!want) {
        if (S.active) deactivate();
        S.status = S.slow ? 'too slow for this graphics card, off' : bypass ? 'showing the original' :
          T > 0 && T < 26 ? 'receiving ' + Math.round(1000 / T) + ' fps; looking for repeated game frames' :
          T > 50 ? 'stream is too slow or uneven (' + Math.round(1000 / T) + ' fps), off' : 'waiting for the stream';
        return;
      }
      if (!S.active) activate();
      if ((paired || forced) && S.lastUnique) dt = now - S.lastUnique;
      S.lastUnique = now;
      var t0 = performance.now(), slot = S.slot, amt = sharpen();
      S.core.load(slot, v);
      if (S.prev >= 0 && dt >= 14 && dt <= 70) {
        S.core.interpolate(S.prev, slot);
        S.core.show('interp', slot, amt);
        S.pend = slot; S.showAt = now + Math.min(30, Math.max(6, T * 0.5)) - 2;
      } else {
        S.core.show('frame', slot, amt); S.pend = -1;
      }
      S.prev = slot; S.slot = 1 - slot;
      if ((++S.n % 20) === 0) {
        S.core.finish(); var ms = performance.now() - t0;
        S.gpu = S.gpu ? S.gpu * 0.6 + ms * 0.4 : ms;
        if (S.gpu > T * 0.85) { if (++S.slowN >= 3) S.slow = true; } else S.slowN = 0;
        S.line = (forced ? 'assuming 30 fps game motion, smooth ' : paired ? 'repeated frames detected, smooth ' : 'smooth ') + Math.round(1000 / T) + '>' + Math.round(2000 / T) + ' fps target  est. +' + Math.round(T / 2) + ' ms  gpu ' + S.gpu.toFixed(1) + ' ms';
        S.status = 'on, ' + S.line;
      }
    } catch (e) { fail('draw: ' + e.message); }
  }

  function raf() {
    S.raf = requestAnimationFrame(raf);
    if (S.pend >= 0 && performance.now() >= S.showAt) {
      try { S.core.show('frame', S.pend, sharpen()); } catch (e) { fail('show: ' + e.message); return; }
      S.pend = -1;
    }
  }

  function start(v) {
    try {
      var c = document.createElement('canvas');
      c.id = 'rb-smooth'; c.width = v.videoWidth; c.height = v.videoHeight;
      c.style.cssText = 'position:fixed;pointer-events:none;display:none;object-fit:' + (getComputedStyle(v).objectFit || 'contain') + ';';
      S.vsync = !W.__rbSharp || W.__rbSharp.vsync !== false;
      var gl = c.getContext('webgl2', { antialias: false, alpha: false, depth: false, desynchronized: !S.vsync, preserveDrawingBuffer: false, stencil: false, powerPreference: 'high-performance' });
      if (!gl) throw new Error('no WebGL2');
      c.addEventListener('webglcontextlost', function (e) { e.preventDefault(); if (S.c === c) fail('graphics context lost'); });
      S.core = createCore(gl, v.videoWidth, v.videoHeight);
      v.insertAdjacentElement('afterend', c);
      S.v = v; S.c = c; S.gl = gl; S.lastNow = 0; S.T = 0; S.prev = -1; S.pend = -1; S.slot = 0; S.n = 0;
      S.status = 'waiting for the stream';
      S.rid = v.requestVideoFrameCallback(onFrame);
      S.raf = requestAnimationFrame(raf);
    } catch (e) { fail('setup: ' + e.message); }
  }

  function stop() {
    S.sample = null; S.detect = null;
    S.lastSource = null;
    var wasActive = S.active;
    try { if (S.v && S.rid) S.v.cancelVideoFrameCallback(S.rid); } catch (e) { }
    try { if (S.raf) cancelAnimationFrame(S.raf); } catch (e) { }
    if (S.c) {
      try { var x = S.gl && S.gl.getExtension('WEBGL_lose_context'); if (x) x.loseContext(); } catch (e) { }
      S.c.remove();
    }
    S.v = null; S.c = null; S.gl = null; S.core = null; S.rid = 0; S.raf = 0; S.active = false; S.pend = -1; S.line = '';
    if (wasActive) tell(false);
  }

  function restart() { var v = S.v; stop(); if (v && v.isConnected && S.on && !S.failed) start(v); }

  function fail(msg) { stop(); S.failed = true; S.status = 'failed (' + msg + '), showing the normal picture'; }

  function ensure() {
    if (!S.on || S.failed) { if (S.v) stop(); if (!S.on) S.status = 'off'; return; }
    if (S.v && !S.v.isConnected) stop();
    if (S.v && W.__rbSharp && S.vsync !== (W.__rbSharp.vsync !== false)) stop(); // remake the canvas in the new mode
    if (!S.v) { var pv = pickVideo(); if (pv) start(pv); else S.status = 'waiting for the video'; }
    else place();
  }

  S.set = function (on, force30) {
    if (S.force30 !== !!force30) {
      S.lastSource = null; S.lastUnique = 0; S.prev = -1; S.pend = -1;
      S.sample = null;
    }
    S.force30 = !!force30;
    S.on = !!on;
    if (S.on) { S.failed = false; S.slow = false; S.slowN = 0; }
    ensure();
  };
  W.addEventListener('resize', place);
  setInterval(ensure, 1000);
  W.__rbSmooth = S;
  ensure();
})(__SMOOTH__, __FORCE30__);
