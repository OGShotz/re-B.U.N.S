/* Stream picture for the play.xbox video. Injected by PlayWindow.ApplySharpenAsync (__A__ = 0..1 sharpening strength, __ENH__ = true/false,
 * __LOOK__ = CSS filter for brightness/contrast/saturation, __AUTO__ = ease sharpening off in dark scenes,
 * __UP__ = true to upscale to the screen's resolution with FSR 1,
 * __VSYNC__ = true to show the canvas in step with the screen: no tearing, slightly more delay).
 *
 * Enhanced mode = AMD FidelityFX Contrast Adaptive Sharpening in WebGL2, drawn on a canvas over the <video>
 * (the same idea as Edge's Clarity Boost). The shader and the canvas-over-video approach follow Better xCloud
 * (https://github.com/redphx/better-xcloud, MIT License, Copyright (c) redphx), whose "Clarity Boost" CAS filter
 * is the reference for this port. Simple mode = a 3x3 SVG convolution on the video itself (no extra frame of delay).
 */
(function (A, ENH, LOOK, AUTO, STATS, UP, VSYNC) {
  var W = window;
  if (W.__rbSharp) { W.__rbSharp.set(A, ENH, LOOK, AUTO, STATS, UP, VSYNC); return; }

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

  var S = { a: A, enh: ENH, look: LOOK, auto: AUTO, stats: STATS, up: UP, vsync: VSYNC, k: 1, bypass: false, simpleOn: false, v: null, c: null, gl: null, u: {}, rid: 0, status: 'off', failed: false, timer: 0 };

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

  // ---- upscaler: AMD FidelityFX Super Resolution 1.0 (EASU edge-aware upscale, then RCAS sharpening).
  // Ported to GLSL ES from ffx_fsr1.h (MIT License, Copyright (c) 2021 Advanced Micro Devices, Inc.).
  var HD = '#version 300 es\nprecision highp float;precision highp sampler2D;\nout vec4 o;\n';
  var EASU = HD + [
    'uniform sampler2D uSrc;uniform vec2 uIn;uniform vec2 uOut;',
    'vec3 T(ivec2 p){return texelFetch(uSrc,clamp(p,ivec2(0),ivec2(uIn)-1),0).rgb;}',
    'float L(vec3 c){return c.g+0.5*(c.r+c.b);}',
    'void S(inout vec2 dir,inout float len,float w,float a,float b,float c,float d,float e){',
    ' float lx=max(abs(d-c),abs(c-b));float dx=d-b;dir.x+=dx*w;',
    ' lx=clamp(abs(dx)/max(lx,1e-5),0.0,1.0);len+=lx*lx*w;',
    ' float ly=max(abs(e-c),abs(c-a));float dy=e-a;dir.y+=dy*w;',
    ' ly=clamp(abs(dy)/max(ly,1e-5),0.0,1.0);len+=ly*ly*w;}',
    'void A(inout vec3 aC,inout float aW,vec2 off,vec2 dir,vec2 len,float lob,float clp,vec3 c){',
    ' vec2 v=vec2(off.x*dir.x+off.y*dir.y,off.y*dir.x-off.x*dir.y)*len;',
    ' float d2=min(dot(v,v),clp);float wB=0.4*d2-1.0;float wA=lob*d2-1.0;wB*=wB;wA*=wA;',
    ' float w=(1.5625*wB-0.5625)*wA;aC+=c*w;aW+=w;}',
    'void main(){',
    ' vec2 pp=gl_FragCoord.xy*uIn/uOut-0.5;vec2 fp=floor(pp);pp-=fp;ivec2 p=ivec2(fp);',
    ' vec3 b=T(p+ivec2(0,-1)),c=T(p+ivec2(1,-1)),e=T(p+ivec2(-1,0)),f=T(p),g=T(p+ivec2(1,0)),h=T(p+ivec2(2,0));',
    ' vec3 i=T(p+ivec2(-1,1)),j=T(p+ivec2(0,1)),k=T(p+ivec2(1,1)),l=T(p+ivec2(2,1)),n=T(p+ivec2(0,2)),q=T(p+ivec2(1,2));',
    ' float bL=L(b),cL=L(c),eL=L(e),fL=L(f),gL=L(g),hL=L(h),iL=L(i),jL=L(j),kL=L(k),lL=L(l),nL=L(n),qL=L(q);',
    ' vec2 dir=vec2(0.0);float len=0.0;',
    ' S(dir,len,(1.0-pp.x)*(1.0-pp.y),bL,eL,fL,gL,jL);',
    ' S(dir,len,pp.x*(1.0-pp.y),cL,fL,gL,hL,kL);',
    ' S(dir,len,(1.0-pp.x)*pp.y,fL,iL,jL,kL,nL);',
    ' S(dir,len,pp.x*pp.y,gL,jL,kL,lL,qL);',
    ' float r=dot(dir,dir);bool z=r<1.0/32768.0;r=z?1.0:inversesqrt(r);if(z)dir.x=1.0;dir*=r;',
    ' len*=0.5;len*=len;',
    ' float st=dot(dir,dir)/max(abs(dir.x),abs(dir.y));',
    ' vec2 len2=vec2(1.0+(st-1.0)*len,1.0-0.5*len);',
    ' float lob=0.5-0.29*len;float clp=1.0/lob;',
    ' vec3 mn=min(min(f,g),min(j,k));vec3 mx=max(max(f,g),max(j,k));',
    ' vec3 aC=vec3(0.0);float aW=0.0;',
    ' A(aC,aW,vec2(0,-1)-pp,dir,len2,lob,clp,b);A(aC,aW,vec2(1,-1)-pp,dir,len2,lob,clp,c);',
    ' A(aC,aW,vec2(-1,1)-pp,dir,len2,lob,clp,i);A(aC,aW,vec2(0,1)-pp,dir,len2,lob,clp,j);',
    ' A(aC,aW,vec2(0,0)-pp,dir,len2,lob,clp,f);A(aC,aW,vec2(-1,0)-pp,dir,len2,lob,clp,e);',
    ' A(aC,aW,vec2(1,1)-pp,dir,len2,lob,clp,k);A(aC,aW,vec2(2,1)-pp,dir,len2,lob,clp,l);',
    ' A(aC,aW,vec2(2,0)-pp,dir,len2,lob,clp,h);A(aC,aW,vec2(1,0)-pp,dir,len2,lob,clp,g);',
    ' A(aC,aW,vec2(1,2)-pp,dir,len2,lob,clp,q);A(aC,aW,vec2(0,2)-pp,dir,len2,lob,clp,n);',
    ' o=vec4(clamp(aC/aW,mn,mx),1.0);}'].join('\n');
  // RCAS also flips the picture the right way up for the canvas
  var RCAS = HD + [
    'uniform sampler2D uSrc;uniform vec2 uOut;uniform float uSharp;',
    'vec3 T(ivec2 p){return texelFetch(uSrc,clamp(p,ivec2(0),ivec2(uOut)-1),0).rgb;}',
    'float L(vec3 c){return c.g+0.5*(c.r+c.b);}',
    'void main(){ivec2 p=ivec2(gl_FragCoord.x,uOut.y-gl_FragCoord.y);',
    ' vec3 b=T(p+ivec2(0,-1)),d=T(p+ivec2(-1,0)),e=T(p),f=T(p+ivec2(1,0)),h=T(p+ivec2(0,1));',
    ' float bL=L(b),dL=L(d),eL=L(e),fL=L(f),hL=L(h);',
    ' float range=max(max(max(bL,dL),max(fL,hL)),eL)-min(min(min(bL,dL),min(fL,hL)),eL);',
    ' float nz=clamp(abs(0.25*(bL+dL+fL+hL)-eL)/max(range,1e-5),0.0,1.0);nz=1.0-0.5*nz;',
    ' vec3 mn=min(min(b,d),min(f,h));vec3 mx=max(max(b,d),max(f,h));',
    ' vec3 hitMin=min(mn,e)/max(4.0*mx,vec3(1e-5));',
    ' vec3 hitMax=(1.0-max(mx,e))/min(4.0*mn-4.0,vec3(-1e-5));',
    ' vec3 lr=max(-hitMin,hitMax);',
    ' float lobe=max(-0.1875,min(max(lr.r,max(lr.g,lr.b)),0.0))*uSharp*nz;',
    ' o=vec4((lobe*(b+d+f+h)+e)/(4.0*lobe+1.0),1.0);}'].join('\n');

  /** FSR for one WebGL2 context: run(texture with the picture's top row first, its size, output size, sharpening 0..1). */
  function createUpscaler(gl) {
    var vs = compile(gl, gl.VERTEX_SHADER, VS);
    function prog(src) {
      var p = gl.createProgram(); gl.attachShader(p, vs); gl.attachShader(p, compile(gl, gl.FRAGMENT_SHADER, src)); gl.linkProgram(p);
      if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p));
      return p;
    }
    var pe = prog(EASU), pr = prog(RCAS), mid = null, fb = gl.createFramebuffer(), mw = 0, mh = 0;
    var eIn = gl.getUniformLocation(pe, 'uIn'), eOut = gl.getUniformLocation(pe, 'uOut');
    var rOut = gl.getUniformLocation(pr, 'uOut'), rSharp = gl.getUniformLocation(pr, 'uSharp');
    return {
      run: function (tex, sw, sh, dw, dh, sharp) {
        gl.activeTexture(gl.TEXTURE0);
        if (dw !== mw || dh !== mh) {
          if (mid) gl.deleteTexture(mid);
          mid = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, mid);
          gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, dw, dh, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
          gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
          gl.bindFramebuffer(gl.FRAMEBUFFER, fb); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, mid, 0);
          mw = dw; mh = dh;
        }
        gl.viewport(0, 0, dw, dh);
        gl.useProgram(pe); gl.bindFramebuffer(gl.FRAMEBUFFER, fb); gl.bindTexture(gl.TEXTURE_2D, tex);
        gl.uniform2f(eIn, sw, sh); gl.uniform2f(eOut, dw, dh); gl.drawArrays(gl.TRIANGLES, 0, 3);
        gl.useProgram(pr); gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.bindTexture(gl.TEXTURE_2D, mid);
        gl.uniform2f(rOut, dw, dh); gl.uniform1f(rSharp, sharp); gl.drawArrays(gl.TRIANGLES, 0, 3);
      }
    };
  }

  /** The size to draw at: the video's on-screen size in real screen pixels. up = false when that is no bigger than the stream. */
  function outSize(v) {
    var vw = v.videoWidth, vh = v.videoHeight, r = v.getBoundingClientRect(), dpr = W.devicePixelRatio || 1;
    var fit = getComputedStyle(v).objectFit || 'contain';
    var kx = r.width * dpr / vw, ky = r.height * dpr / vh;
    var k = fit === 'cover' ? Math.max(kx, ky) : Math.min(kx, ky);
    k = Math.min(k, 4096 / Math.max(vw, vh));
    if (!(k > 1.02)) return { up: false, w: vw, h: vh };
    return { up: true, w: Math.round(vw * k), h: Math.round(vh * k) };
  }

  function place() {
    var v = S.v, c = S.c; if (!v || !c) return null;
    var r = v.getBoundingClientRect();
    c.style.left = r.left + 'px'; c.style.top = r.top + 'px'; c.style.width = r.width + 'px'; c.style.height = r.height + 'px';
    var o = S.up ? outSize(v) : { up: false, w: v.videoWidth, h: v.videoHeight };
    if (c.width !== o.w || c.height !== o.h) { c.width = o.w; c.height = o.h; }
    return o;
  }

  function draw() {
    var v = S.v; if (!v || !S.gl) return;
    try {
      var o = place(), gl = S.gl, sharp = Math.min(1, amount()), vw = v.videoWidth, vh = v.videoHeight;
      gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, S.tex);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGB, gl.RGB, gl.UNSIGNED_BYTE, v);
      if (o.up) {
        if (!S.fsr) S.fsr = createUpscaler(gl);
        S.fsr.run(S.tex, vw, vh, o.w, o.h, sharp);
        S.status = 'FSR upscale ' + vw + 'x' + vh + ' to ' + o.w + 'x' + o.h;
      } else {
        gl.useProgram(S.cas); gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.viewport(0, 0, o.w, o.h);
        gl.uniform2f(S.u.iResolution, o.w, o.h); gl.uniform2f(S.u.texelSize, 1 / vw, 1 / vh);
        gl.uniform1f(S.u.sharpenFactor, sharp);
        gl.drawArrays(gl.TRIANGLES, 0, 3);
        S.status = 'CAS on ' + vw + 'x' + vh;
      }
    } catch (e) { fail('draw: ' + e.message); return; }
    S.rid = v.requestVideoFrameCallback(draw);
  }

  function enable(v) {
    try {
      var c = document.createElement('canvas');
      c.id = 'rb-cas'; c.width = v.videoWidth; c.height = v.videoHeight;
      c.style.cssText = 'position:fixed;pointer-events:none;object-fit:' + (getComputedStyle(v).objectFit || 'contain') + ';';
      var gl = c.getContext('webgl2', { antialias: false, alpha: false, depth: false, desynchronized: !S.vsync, preserveDrawingBuffer: false, stencil: false, powerPreference: 'high-performance' });
      if (!gl) throw new Error('no WebGL2');
      var p = gl.createProgram();
      gl.attachShader(p, compile(gl, gl.VERTEX_SHADER, VS)); gl.attachShader(p, compile(gl, gl.FRAGMENT_SHADER, FS));
      gl.linkProgram(p);
      if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p));
      gl.useProgram(p);
      S.u = { iResolution: gl.getUniformLocation(p, 'iResolution'), texelSize: gl.getUniformLocation(p, 'texelSize'), sharpenFactor: gl.getUniformLocation(p, 'sharpenFactor') };
      gl.activeTexture(gl.TEXTURE0);
      S.cas = p; S.fsr = null; S.tex = gl.createTexture();
      gl.bindTexture(gl.TEXTURE_2D, S.tex);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
      gl.uniform1i(gl.getUniformLocation(p, 'data'), 0);
      v.insertAdjacentElement('afterend', c);
      S.v = v; S.c = c; S.gl = gl;
      S.status = 'CAS on ' + v.videoWidth + 'x' + v.videoHeight;
      S.rid = v.requestVideoFrameCallback(draw);
    } catch (e) { fail('setup: ' + e.message); }
  }

  function disable() {
    try { if (S.v && S.rid) S.v.cancelVideoFrameCallback(S.rid); } catch (e) { }
    if (S.c) { try { S.gl && S.gl.getExtension('WEBGL_lose_context') && S.gl.getExtension('WEBGL_lose_context').loseContext(); } catch (e) { } S.c.remove(); }
    S.v = null; S.c = null; S.gl = null; S.rid = 0; S.cas = null; S.fsr = null; S.tex = null;
  }

  function fail(msg) {
    disable(); S.failed = true; S.status = 'CAS failed (' + msg + '); using the simple filter';
    simple(S.a > 0 && !S.bypass);
  }

  // the canvas is needed for edge-aware sharpening and for upscaling
  function wantCanvas() { return ((S.enh && S.a > 0) || S.up) && !S.failed && !S.bypass; }

  function check() {
    var wantCas = wantCanvas();
    if (!wantCas || S.smoothActive) { if (S.v) disable(); return; }
    if (S.v && !S.v.isConnected) disable();
    var pv = pickVideo();
    if (pv && pv !== S.v) { disable(); enable(pv); }
  }

  function apply() {
    var wantCas = wantCanvas();
    simple(S.a > 0 && !S.bypass && !wantCas);
    if (!wantCas && S.v) disable();
    S.status = S.bypass ? 'showing the original' : S.a <= 0 && !S.up ? 'off' : wantCas ? (S.v ? S.status : 'waiting for the video') : (S.failed ? S.status : 'simple filter');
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

  // ---- stats readout: frame rate, resolution, skipped frames, longest gap between frames in the last second ----
  // (the video element's own "dropped" count is no use here: with our canvas over it, it reports every frame as dropped)
  var ST = { skipped: 0, seq: 0, frames: 0, gap: 0, last: 0, rid: 0, vid: null, el: null, t0: 0 };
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
      ST.vid = v; ST.frames = 0; ST.skipped = 0; ST.seq = 0; ST.gap = 0; ST.last = 0; ST.t0 = performance.now();
      var cb = function (now, md) { if (ST.last) ST.gap = Math.max(ST.gap, now - ST.last); ST.last = now; ST.frames++;
        // presentedFrames goes up by one per frame; a bigger step means frames went by without being drawn
        if (md && md.presentedFrames) { if (ST.seq) ST.skipped += Math.max(0, md.presentedFrames - ST.seq - 1); ST.seq = md.presentedFrames; } ST.rid = v.requestVideoFrameCallback(cb); };
      ST.rid = v.requestVideoFrameCallback(cb);
    }
    if (!ST.el) {
      ST.el = document.createElement('div');
      ST.el.style.cssText = 'position:fixed;left:8px;top:8px;z-index:2147483647;pointer-events:none;font:12px Consolas,monospace;color:#7CFFB2;background:rgba(0,0,0,.6);padding:3px 7px;border-radius:4px';
      (document.body || document.documentElement).appendChild(ST.el);
    }
    var t = performance.now(), dt = (t - ST.t0) / 1000;
    if (dt >= 1) {
      var skip = ST.frames + ST.skipped ? 100 * ST.skipped / (ST.frames + ST.skipped) : 0;
      ST.el.textContent = v.videoWidth + 'x' + v.videoHeight + '  ' + Math.round(ST.frames / dt) + ' fps  skipped ' + skip.toFixed(1) + '%  worst gap ' + Math.round(ST.gap) + ' ms';
      var drawn = S.up && !S.bypass && (S.smoothActive ? document.getElementById('rb-smooth') : S.c);
      if (drawn) ST.el.textContent += '  shown at ' + drawn.width + 'x' + drawn.height;
      if (W.__rbSmooth && W.__rbSmooth.on) ST.el.textContent += ' | ' + W.__rbSmooth.status;
      ST.frames = 0; ST.skipped = 0; ST.gap = 0; ST.t0 = t;
    }
  }
  setInterval(statsTick, 500);

  S.set = function (a, enh, look, auto, stats, up, vsync) { if (S.vsync !== vsync) { S.vsync = vsync; disable(); } // a canvas keeps the mode it was made with
    S.a = a; S.enh = enh; S.look = look; S.auto = auto; S.stats = stats; S.up = up; statsTick(); if (enh || up) S.failed = false; apply(); };
  S.createUpscaler = createUpscaler;
  S.outSize = outSize;
  S.compare = function (on) { S.bypass = (on === undefined) ? !S.bypass : !!on; apply(); return S.bypass; };
  S.refresh = apply;
  S.amountNow = amount;
  W.__rbSharp = S;
  S.timer = setInterval(check, 1000);
  setInterval(sample, 500);
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', apply); else apply();
  Object.defineProperty(S, 'report', { get: function () { return S.status; } });
})(__A__, __ENH__, '__LOOK__', __AUTO__, __STATS__, __UP__, __VSYNC__);
