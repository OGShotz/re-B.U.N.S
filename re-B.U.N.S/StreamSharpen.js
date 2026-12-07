/* Stream picture for the play.xbox video. Injected by PlayWindow.ApplySharpenAsync (__A__ = 0..1 sharpening strength, __ENH__ = true/false,
 * __LOOK__ = CSS filter for brightness/contrast/saturation, __AUTO__ = ease sharpening off in dark scenes).
 *
 * Enhanced mode = AMD FidelityFX Contrast Adaptive Sharpening in WebGL2, drawn on a canvas over the <video>
 * (the same idea as Edge's Clarity Boost). The shader and the canvas-over-video approach follow Better xCloud
 * (https://github.com/redphx/better-xcloud, MIT License, Copyright (c) redphx), whose "Clarity Boost" CAS filter
 * is the reference for this port. Simple mode = a 3x3 SVG convolution on the video itself (no extra frame of delay).
 */
(function (A, ENH, LOOK, AUTO, STATS) {
  var W = window;
  if (W.__rbSharp) { W.__rbSharp.set(A, ENH, LOOK, AUTO, STATS); return; }

  var VS = '#version 300 es\nvoid main(){vec2 pos=vec2((gl_VertexID<<1)&2,gl_VertexID&2);gl_Position=vec4(pos*2.0-1.0,0.0,1.0);}';
  var FS = '#version 300 es\n' +
    'precision highp float;precision highp sampler2D;\n' +
    'uniform sampler2D data;uniform vec2 iResolution;uniform vec2 texelSize;uniform float sharpenFactor;\n' +
    'out vec4 fragColor;\n' +
    'const float PEAK=0.8*-3.0+8.0;\n' +
    'void main(){\n' +
    ' vec2 uv=vec2(gl_FragCoord.x,iResolution.y-gl_FragCoord.y)*texelSize;\n' +
    ' vec3 e=texture(data,uv).rgb;\n' +
    ' vec3 b=texture(data,uv+texelSize*vec2(0,1)).rgb;vec3 d=texture(data,uv+texelSize*vec2(-1,0)).rgb;\n' +
    ' vec3 f=texture(data,uv+texelSize*vec2(1,0)).rgb;vec3 h=texture(data,uv+texelSize*vec2(0,-1)).rgb;\n' +
    ' vec3 a=texture(data,uv+texelSize*vec2(-1,1)).rgb;vec3 c=texture(data,uv+texelSize*vec2(1,1)).rgb;\n' +
    ' vec3 g=texture(data,uv+texelSize*vec2(-1,-1)).rgb;vec3 i=texture(data,uv+texelSize*vec2(1,-1)).rgb;\n' +
    ' vec3 mn=min(min(min(d,e),min(f,b)),h);vec3 mx=max(max(max(d,e),max(f,b)),h);\n' +
    ' mn+=min(min(a,c),min(g,i));mx+=max(max(a,c),max(g,i));\n' +
    ' vec3 rcp=1.0/max(mx,1e-4);vec3 amp=clamp(min(mn,2.0-mx)*rcp,0.0,1.0);amp=inversesqrt(amp);\n' +
    ' vec3 w=-(1.0/(amp*PEAK));vec3 rw=1.0/(4.0*w+1.0);\n' +
    ' vec3 outc=clamp(((b+d+f+h)*w+e)*rw,0.0,1.0);\n' +
    ' fragColor=vec4(mix(e,outc,sharpenFactor),1.0);}';

  var S = { a: A, enh: ENH, look: LOOK, auto: AUTO, stats: STATS, k: 1, bypass: false, simpleOn: false, v: null, c: null, gl: null, u: {}, rid: 0, status: 'off', failed: false, timer: 0 };

  // ---- shared: CSS filter on the video (simple sharpening + colour look) ----
  function amount() { return S.bypass ? 0 : S.a * (S.auto ? S.k : 1); }
  function styleFor() {
    var st = document.getElementById('rb-sharp-style');
    var look = S.bypass ? '' : (S.look || '');
    var vf = (S.simpleOn ? 'url(#rb-sharp) ' : '') + look;
    if (!vf.trim() && !look) { if (st) st.remove(); return; }
    if (!st) { st = document.createElement('style'); st.id = 'rb-sharp-style'; document.head.appendChild(st); }
    st.textContent = 'video,#rb-smooth{filter:' + (vf.trim() || 'none') + ' !important}#rb-cas{filter:' + (look || 'none') + '}';
  }

  // ---- simple mode: SVG convolution on the video element ----
  function simple(on) {
    var sv = document.getElementById('rb-sharp-svg');
    S.simpleOn = !!on;
    if (!on) { if (sv) sv.remove(); styleFor(); return; }
    var k = amount() * 0.6, m = '0 ' + (-k) + ' 0 ' + (-k) + ' ' + (1 + 4 * k) + ' ' + (-k) + ' 0 ' + (-k) + ' 0';
    if (!sv) {
      sv = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
      sv.id = 'rb-sharp-svg'; sv.setAttribute('width', '0'); sv.setAttribute('height', '0'); sv.style.position = 'absolute';
      (document.body || document.documentElement).appendChild(sv);
    }
    sv.innerHTML = '<filter id="rb-sharp" color-interpolation-filters="sRGB"><feConvolveMatrix order="3" kernelMatrix="' + m + '" preserveAlpha="true"/></filter>';
    styleFor();
  }

  // ---- enhanced mode: CAS on a canvas over the video ----
  function pickVideo() {
    var best = null, area = 0, vs = document.querySelectorAll('video');
    for (var i = 0; i < vs.length; i++) {
      var v = vs[i], r = v.getBoundingClientRect(), ar = r.width * r.height;
      if (v.videoWidth > 0 && ar > area) { best = v; area = ar; }
    }
    return best;
  }

  function compile(gl, type, src) {
    var s = gl.createShader(type); gl.shaderSource(s, src); gl.compileShader(s);
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s));
    return s;
  }

  function place() {
    var v = S.v, c = S.c; if (!v || !c) return;
    var r = v.getBoundingClientRect();
    c.style.left = r.left + 'px'; c.style.top = r.top + 'px'; c.style.width = r.width + 'px'; c.style.height = r.height + 'px';
    if (c.width !== v.videoWidth || c.height !== v.videoHeight) {
      c.width = v.videoWidth; c.height = v.videoHeight;
      S.gl.viewport(0, 0, c.width, c.height);
      S.gl.uniform2f(S.u.iResolution, c.width, c.height);
      S.gl.uniform2f(S.u.texelSize, 1 / c.width, 1 / c.height);
    }
  }

  function draw() {
    var v = S.v; if (!v || !S.gl) return;
    try {
      place();
      var gl = S.gl;
      gl.uniform1f(S.u.sharpenFactor, Math.min(2, amount() * 2) / 2);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGB, gl.RGB, gl.UNSIGNED_BYTE, v);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
    } catch (e) { fail('draw: ' + e.message); return; }
    S.rid = v.requestVideoFrameCallback(draw);
  }

  function enable(v) {
    try {
      var c = document.createElement('canvas');
      c.id = 'rb-cas'; c.width = v.videoWidth; c.height = v.videoHeight;
      c.style.cssText = 'position:fixed;pointer-events:none;object-fit:' + (getComputedStyle(v).objectFit || 'contain') + ';';
      var gl = c.getContext('webgl2', { antialias: false, alpha: false, depth: false, desynchronized: true, preserveDrawingBuffer: false, stencil: false, powerPreference: 'high-performance' });
      if (!gl) throw new Error('no WebGL2');
      var p = gl.createProgram();
      gl.attachShader(p, compile(gl, gl.VERTEX_SHADER, VS)); gl.attachShader(p, compile(gl, gl.FRAGMENT_SHADER, FS));
      gl.linkProgram(p);
      if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p));
      gl.useProgram(p);
      S.u = { iResolution: gl.getUniformLocation(p, 'iResolution'), texelSize: gl.getUniformLocation(p, 'texelSize'), sharpenFactor: gl.getUniformLocation(p, 'sharpenFactor') };
      gl.activeTexture(gl.TEXTURE0);
      gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
      gl.uniform1i(gl.getUniformLocation(p, 'data'), 0);
      v.insertAdjacentElement('afterend', c);
      S.v = v; S.c = c; S.gl = gl;
      gl.viewport(0, 0, c.width, c.height);
      gl.uniform2f(S.u.iResolution, c.width, c.height); gl.uniform2f(S.u.texelSize, 1 / c.width, 1 / c.height);
      S.status = 'CAS on ' + v.videoWidth + 'x' + v.videoHeight;
      S.rid = v.requestVideoFrameCallback(draw);
    } catch (e) { fail('setup: ' + e.message); }
  }

  function disable() {
    try { if (S.v && S.rid) S.v.cancelVideoFrameCallback(S.rid); } catch (e) { }
    if (S.c) { try { S.gl && S.gl.getExtension('WEBGL_lose_context') && S.gl.getExtension('WEBGL_lose_context').loseContext(); } catch (e) { } S.c.remove(); }
    S.v = null; S.c = null; S.gl = null; S.rid = 0;
  }

  function fail(msg) {
    disable(); S.failed = true; S.status = 'CAS failed (' + msg + '); using the simple filter';
    simple(S.a > 0 && !S.bypass);
  }

  function check() {
    var wantCas = S.enh && S.a > 0 && !S.failed && !S.bypass;
    if (!wantCas || S.smoothActive) { if (S.v) disable(); return; }
    if (S.v && !S.v.isConnected) disable();
    var pv = pickVideo();
    if (pv && pv !== S.v) { disable(); enable(pv); }
  }

  function apply() {
    var wantCas = S.enh && S.a > 0 && !S.failed && !S.bypass;
    simple(S.a > 0 && !S.bypass && !wantCas);
    if (!wantCas && S.v) disable();
    S.status = S.bypass ? 'showing the original' : S.a <= 0 ? 'off' : wantCas ? (S.v ? S.status : 'waiting for the video') : (S.failed ? S.status : 'simple filter');
    styleFor();
    check();
  }

  // scene brightness (16x16 sample twice a second): dark scenes show compression noise, so sharpen them less
  var sc = null, sx = null;
  function sample() {
    if (!S.auto) { if (S.k !== 1) { S.k = 1; if (S.simpleOn) simple(true); } return; }
    var v = S.v || pickVideo(); if (!v) return;
    try {
      if (!sc) { sc = document.createElement('canvas'); sc.width = sc.height = 16; sx = sc.getContext('2d', { willReadFrequently: true }); }
      sx.drawImage(v, 0, 0, 16, 16);
      var d = sx.getImageData(0, 0, 16, 16).data, sum = 0;
      for (var i = 0; i < d.length; i += 4) sum += 0.2126 * d[i] + 0.7152 * d[i + 1] + 0.0722 * d[i + 2];
      var lum = sum / (256 * 255);
      var target = Math.min(1, Math.max(0.35, 0.35 + 0.65 * (lum - 0.08) / 0.22));
      var nk = S.k + (target - S.k) * 0.5;
      if (Math.abs(nk - S.k) > 0.02) { S.k = nk; if (S.simpleOn) simple(true); }
    } catch (e) { }
  }

  // ---- stats readout: frame rate, resolution, dropped frames, longest gap between frames in the last second ----
  var ST = { frames: 0, gap: 0, last: 0, rid: 0, vid: null, el: null, t0: 0 };
  function statsOff() {
    if (ST.vid && ST.rid) { try { ST.vid.cancelVideoFrameCallback(ST.rid); } catch (e) { } }
    ST.vid = null; ST.rid = 0;
    if (ST.el) { ST.el.remove(); ST.el = null; }
  }
  function statsTick() {
    if (!S.stats) { if (ST.el || ST.vid) statsOff(); return; }
    var v = pickVideo(); if (!v) return;
    if (ST.vid !== v) {
      if (ST.vid && ST.rid) { try { ST.vid.cancelVideoFrameCallback(ST.rid); } catch (e) { } }
      ST.vid = v; ST.frames = 0; ST.gap = 0; ST.last = 0; ST.t0 = performance.now();
      var cb = function (now) { if (ST.last) ST.gap = Math.max(ST.gap, now - ST.last); ST.last = now; ST.frames++; ST.rid = v.requestVideoFrameCallback(cb); };
      ST.rid = v.requestVideoFrameCallback(cb);
    }
    if (!ST.el) {
      ST.el = document.createElement('div');
      ST.el.style.cssText = 'position:fixed;left:8px;top:8px;z-index:2147483647;pointer-events:none;font:12px Consolas,monospace;color:#7CFFB2;background:rgba(0,0,0,.6);padding:3px 7px;border-radius:4px';
      (document.body || document.documentElement).appendChild(ST.el);
    }
    var t = performance.now(), dt = (t - ST.t0) / 1000;
    if (dt >= 1) {
      var q = v.getVideoPlaybackQuality ? v.getVideoPlaybackQuality() : null;
      var drop = q && q.totalVideoFrames ? 100 * q.droppedVideoFrames / q.totalVideoFrames : 0;
      ST.el.textContent = v.videoWidth + 'x' + v.videoHeight + '  ' + Math.round(ST.frames / dt) + ' fps  dropped ' + drop.toFixed(1) + '%  worst gap ' + Math.round(ST.gap) + ' ms';
      if (W.__rbSmooth && W.__rbSmooth.on) ST.el.textContent += ' | ' + W.__rbSmooth.status;
      ST.frames = 0; ST.gap = 0; ST.t0 = t;
    }
  }
  setInterval(statsTick, 500);

  S.set = function (a, enh, look, auto, stats) { S.a = a; S.enh = enh; S.look = look; S.auto = auto; S.stats = stats; statsTick(); if (enh) S.failed = false; apply(); };
  S.compare = function (on) { S.bypass = (on === undefined) ? !S.bypass : !!on; apply(); return S.bypass; };
  S.refresh = apply;
  S.amountNow = amount;
  W.__rbSharp = S;
  S.timer = setInterval(check, 1000);
  setInterval(sample, 500);
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', apply); else apply();
  Object.defineProperty(S, 'report', { get: function () { return S.status; } });
})(__A__, __ENH__, '__LOOK__', __AUTO__, __STATS__);
