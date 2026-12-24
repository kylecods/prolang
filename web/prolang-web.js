/**
 * ProLang WebAssembly + WebGL Host Runtime (`web/prolang-web.js`)
 *
 * Connects any ProLang GUI application compiled with:
 *   prolangc build <app> --target wasm -o app.wasm
 * to an HTML `<canvas>` element with WebGL rendering, HiDPI scaling, crisp browser typography
 * rasterised into the shared coverage atlas, full mouse/wheel/keyboard/clipboard input, and
 * event-driven frame scheduling.
 *
 * Zero external dependencies.
 */
(function (globalScope) {
  "use strict";

  const EVENT_KEY_DOWN = 1;
  const EVENT_KEY_UP = 2;
  const EVENT_CHAR = 3;
  const EVENT_MOUSE_MOVE = 4;
  const EVENT_MOUSE_DOWN = 5;
  const EVENT_MOUSE_UP = 6;
  const EVENT_WHEEL = 7;
  const EVENT_RESIZE = 8;
  const EVENT_CLOSE = 9;
  const EVENT_MOUSE_LEAVE = 10;
  const EVENT_FOCUS_LOST = 11;
  const EVENT_FOCUS_GAINED = 12;

  const MOD_SHIFT = 1;
  const MOD_CTRL = 2;
  const MOD_ALT = 4;

  const MOUSE_LEFT = 1;
  const MOUSE_RIGHT = 2;
  const MOUSE_MIDDLE = 3;

  const CURSORS = ["default", "text", "pointer", "ew-resize", "ns-resize"];

  const VERT_SRC = `
    attribute vec2 a_pos;
    attribute vec2 a_uv;
    attribute vec4 a_color;
    uniform vec2 u_viewport;
    uniform vec2 u_inv_atlas;
    varying vec2 v_uv;
    varying vec4 v_color;
    void main() {
      vec2 ndc = vec2(
        (a_pos.x / u_viewport.x) * 2.0 - 1.0,
        1.0 - (a_pos.y / u_viewport.y) * 2.0
      );
      gl_Position = vec4(ndc, 0.0, 1.0);
      v_uv = a_uv * u_inv_atlas;
      v_color = a_color;
    }
  `;

  const FRAG_SRC = `
    precision mediump float;
    uniform sampler2D u_atlas;
    varying vec2 v_uv;
    varying vec4 v_color;
    void main() {
      float cov = texture2D(u_atlas, v_uv).a;
      gl_FragColor = vec4(v_color.rgb, v_color.a * cov);
    }
  `;

  function compileShader(gl, type, src) {
    const sh = gl.createShader(type);
    gl.shaderSource(sh, src);
    gl.compileShader(sh);
    if (!gl.getShaderParameter(sh, gl.COMPILE_STATUS)) {
      const log = gl.getShaderInfoLog(sh) || "shader compile error";
      gl.deleteShader(sh);
      throw new Error("ProLang WebGL: " + log);
    }
    return sh;
  }

  function mapKeyCode(e) {
    if (e.keyCode && e.keyCode > 0) return e.keyCode;
    switch (e.key) {
      case "Backspace": return 8;
      case "Tab": return 9;
      case "Enter": return 13;
      case "Shift": return 16;
      case "Control": case "Meta": return 17;
      case "Alt": return 18;
      case "Escape": return 27;
      case " ": return 32;
      case "PageUp": return 33;
      case "PageDown": return 34;
      case "End": return 35;
      case "Home": return 36;
      case "ArrowLeft": return 37;
      case "ArrowUp": return 38;
      case "ArrowRight": return 39;
      case "ArrowDown": return 40;
      case "Insert": return 45;
      case "Delete": return 46;
      default:
        if (e.key && e.key.length === 1) return e.key.toUpperCase().charCodeAt(0);
        return 0;
    }
  }

  function eventMods(e) {
    return (e.shiftKey ? MOD_SHIFT : 0) |
      ((e.ctrlKey || e.metaKey) ? MOD_CTRL : 0) |
      (e.altKey ? MOD_ALT : 0);
  }

  function mapMouseButton(btn) {
    if (btn === 0) return MOUSE_LEFT;
    if (btn === 2) return MOUSE_RIGHT;
    if (btn === 1) return MOUSE_MIDDLE;
    return 0;
  }

  /**
   * Mounts and runs a ProLang WASM GUI application on `canvas`.
   *
   * @param {HTMLCanvasElement} canvas
   * @param {string|ArrayBuffer|Uint8Array} wasmSource - URL or raw bytes of the `.wasm` module
   * @param {object} [options]
   * @param {(text: string) => void} [options.onLog]
   * @param {(err: Error) => void} [options.onError]
   * @param {boolean} [options.fillContainer=true]
   * @returns {Promise<{ instance: WebAssembly.Instance, destroy: () => void, stats: () => object }>}
   */
  async function mount(canvas, wasmSource, options) {
    const opts = options || {};
    const fillContainer = opts.fillContainer !== false;
    const onLog = opts.onLog || ((line) => console.log("[prolang]", line));
    const onError = opts.onError || ((err) => console.error("[prolang]", err));

    const decoder = new TextDecoder("utf-8");
    const encoder = new TextEncoder();

    let memory = null;
    let exportsObj = null;
    let gl = null;
    let program = null;
    let atlasTex = null;
    let posBuf = null;
    let uvBuf = null;
    let colorBuf = null;
    let aPos = -1, aUv = -1, aColor = -1;
    let uViewport = null, uInvAtlas = null, uAtlas = null;

    // Reusable typed arrays for zero-GC batched WebGL draws
    let posScratch = new Float32Array(2048);
    let uvScratch = new Float32Array(2048);

    // Offscreen 2D canvas for crisp browser typography rasterisation
    const fontCanvas = document.createElement("canvas");
    fontCanvas.width = 256;
    fontCanvas.height = 128;
    const fontCtx = fontCanvas.getContext("2d", { willReadFrequently: true });
    const fonts = new Map();
    let nextFontHandle = 1;

    let dpr = Math.max(1, window.devicePixelRatio || 1);
    let logLineBuf = "";
    let destroyed = false;
    let rafId = 0;
    let timerId = 0;
    let tickPending = false;
    let activePointerId = -1;
    let mouseCaptured = false;
    let frameCount = 0;
    let drawCallCount = 0;
    let rendererLabel = "WebGL";

    function readStr(ptr, len) {
      if (!memory || len <= 0) return "";
      return decoder.decode(new Uint8Array(memory.buffer, ptr >>> 0, len >>> 0));
    }

    function syncCanvasSize(fallbackW, fallbackH) {
      dpr = Math.max(1, window.devicePixelRatio || 1);
      if (fillContainer) {
        const rect = canvas.getBoundingClientRect();
        const cssW = Math.max(1, Math.floor(rect.width || fallbackW || window.innerWidth));
        const cssH = Math.max(1, Math.floor(rect.height || fallbackH || window.innerHeight));
        const physW = Math.max(1, Math.round(cssW * dpr));
        const physH = Math.max(1, Math.round(cssH * dpr));
        if (canvas.width !== physW || canvas.height !== physH) {
          canvas.width = physW;
          canvas.height = physH;
          return true;
        }
        return false;
      }
      const w = Math.max(1, Math.round((fallbackW || 960) * dpr));
      const h = Math.max(1, Math.round((fallbackH || 640) * dpr));
      if (canvas.width !== w || canvas.height !== h) {
        canvas.width = w;
        canvas.height = h;
        return true;
      }
      return false;
    }

    function initWebGL() {
      const attrs = {
        alpha: false,
        antialias: false,
        depth: false,
        stencil: false,
        premultipliedAlpha: false,
        preserveDrawingBuffer: true
      };
      gl = canvas.getContext("webgl", attrs) || canvas.getContext("experimental-webgl", attrs);
      if (!gl) return false;

      const vs = compileShader(gl, gl.VERTEX_SHADER, VERT_SRC);
      const fs = compileShader(gl, gl.FRAGMENT_SHADER, FRAG_SRC);
      program = gl.createProgram();
      gl.attachShader(program, vs);
      gl.attachShader(program, fs);
      gl.linkProgram(program);
      if (!gl.getProgramParameter(program, gl.LINK_STATUS)) {
        throw new Error("ProLang WebGL link: " + gl.getProgramInfoLog(program));
      }
      gl.deleteShader(vs);
      gl.deleteShader(fs);

      aPos = gl.getAttribLocation(program, "a_pos");
      aUv = gl.getAttribLocation(program, "a_uv");
      aColor = gl.getAttribLocation(program, "a_color");
      uViewport = gl.getUniformLocation(program, "u_viewport");
      uInvAtlas = gl.getUniformLocation(program, "u_inv_atlas");
      uAtlas = gl.getUniformLocation(program, "u_atlas");

      posBuf = gl.createBuffer();
      uvBuf = gl.createBuffer();
      colorBuf = gl.createBuffer();

      atlasTex = gl.createTexture();
      gl.bindTexture(gl.TEXTURE_2D, atlasTex);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);

      const dbg = gl.getExtension("WEBGL_debug_renderer_info");
      if (dbg) {
        rendererLabel = "WebGL (" + (gl.getParameter(dbg.UNMASKED_RENDERER_WEBGL) || "GPU") + ")";
      } else {
        rendererLabel = String(gl.getParameter(gl.RENDERER) || "WebGL");
      }
      return true;
    }

    function cancelScheduled() {
      if (rafId) { cancelAnimationFrame(rafId); rafId = 0; }
      if (timerId) { clearTimeout(timerId); timerId = 0; }
      tickPending = false;
    }

    function runTick() {
      rafId = 0;
      timerId = 0;
      tickPending = false;
      if (destroyed || !exportsObj || !exportsObj.prolang_tick) return;
      try {
        const delay = exportsObj.prolang_tick();
        scheduleNext(delay);
      } catch (err) {
        onError(err);
      }
    }

    function scheduleNext(delayMs) {
      if (destroyed) return;
      if (delayMs === -2) {
        cancelScheduled();
        return;
      }
      if (delayMs === -1) {
        // Idle: wait for DOM events
        return;
      }
      if (delayMs <= 0) {
        if (!rafId) {
          if (timerId) { clearTimeout(timerId); timerId = 0; }
          rafId = requestAnimationFrame(runTick);
        }
        return;
      }
      if (!rafId && !timerId) {
        timerId = setTimeout(() => {
          timerId = 0;
          if (!rafId && !destroyed) rafId = requestAnimationFrame(runTick);
        }, Math.min(delayMs, 60000));
      }
    }

    function wakeNow() {
      if (destroyed || tickPending) return;
      tickPending = true;
      if (timerId) { clearTimeout(timerId); timerId = 0; }
      if (!rafId) {
        rafId = requestAnimationFrame(runTick);
      }
    }

    function pushEvent(kind, x, y, key, mods, delta) {
      if (destroyed || !exportsObj || !exportsObj.prolang_push_event) return;
      exportsObj.prolang_push_event(kind | 0, x | 0, y | 0, key | 0, mods | 0, delta | 0);
      wakeNow();
    }

    function pushClipboardToWasm(text) {
      if (!exportsObj || !exportsObj.prolang_clip_prepare || !exportsObj.prolang_clip_commit) return;
      const bytes = encoder.encode(text || "");
      const ptr = exportsObj.prolang_clip_prepare(bytes.length);
      if (bytes.length > 0) {
        new Uint8Array(memory.buffer, ptr >>> 0, bytes.length).set(bytes);
      }
      exportsObj.prolang_clip_commit(bytes.length);
    }

    function canvasCoords(e) {
      const rect = canvas.getBoundingClientRect();
      return {
        x: Math.round((e.clientX - rect.left) * dpr),
        y: Math.round((e.clientY - rect.top) * dpr)
      };
    }

    // ── WASM host imports (`env` + `web`) ────────────────────────────────────
    const imports = {
      env: {
        prolang_write(ptr, len) {
          const text = readStr(ptr, len);
          logLineBuf += text;
          let nl;
          while ((nl = logLineBuf.indexOf("\n")) >= 0) {
            onLog(logLineBuf.slice(0, nl));
            logLineBuf = logLineBuf.slice(nl + 1);
          }
        },
        prolang_abort(ptr, len) {
          const msg = readStr(ptr, len) || "assertion failed";
          const err = new Error("ProLang abort: " + msg);
          onError(err);
          throw err;
        }
      },
      web: {
        // Window
        win_create(titlePtr, titleLen, w, h) {
          const title = readStr(titlePtr, titleLen);
          if (title) document.title = title;
          syncCanvasSize(w, h);
          return initWebGL() ? 1 : 0;
        },
        win_width() { return canvas.width | 0; },
        win_height() { return canvas.height | 0; },
        win_dpi() { return Math.round(96 * dpr) | 0; },
        win_renderer(dstPtr, cap) {
          const bytes = encoder.encode(rendererLabel);
          const n = Math.min(bytes.length, cap | 0);
          if (n > 0) new Uint8Array(memory.buffer, dstPtr >>> 0, n).set(bytes.subarray(0, n));
          return n;
        },
        win_set_title(ptr, len) {
          const t = readStr(ptr, len);
          if (t) document.title = t;
        },
        win_set_cursor(cur) {
          canvas.style.cursor = CURSORS[cur] || "default";
        },
        win_capture_mouse(on) {
          mouseCaptured = on !== 0;
          if (activePointerId >= 0) {
            try {
              if (mouseCaptured) canvas.setPointerCapture(activePointerId);
              else if (canvas.hasPointerCapture(activePointerId)) canvas.releasePointerCapture(activePointerId);
            } catch (_) { /* ignore */ }
          }
        },
        win_present() {
          frameCount++;
        },
        win_close() {
          cancelScheduled();
        },

        // WebGL Device
        gl_max_atlas() {
          if (!gl) return 2048;
          return Math.min(gl.getParameter(gl.MAX_TEXTURE_SIZE) || 2048, 4096) | 0;
        },
        gl_set_atlas(w, h, pixelsPtr) {
          if (!gl) return;
          const pixels = new Uint8Array(memory.buffer, pixelsPtr >>> 0, (w * h) >>> 0);
          gl.bindTexture(gl.TEXTURE_2D, atlasTex);
          gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
          gl.texImage2D(gl.TEXTURE_2D, 0, gl.ALPHA, w, h, 0, gl.ALPHA, gl.UNSIGNED_BYTE, pixels);
        },
        gl_update_atlas(x, y, w, h, pixelsPtr) {
          if (!gl) return;
          const pixels = new Uint8Array(memory.buffer, pixelsPtr >>> 0, (w * h) >>> 0);
          gl.bindTexture(gl.TEXTURE_2D, atlasTex);
          gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
          gl.texSubImage2D(gl.TEXTURE_2D, 0, x, y, w, h, gl.ALPHA, gl.UNSIGNED_BYTE, pixels);
        },
        gl_begin(w, h) {
          if (!gl) return;
          gl.viewport(0, 0, w, h);
          gl.disable(gl.DEPTH_TEST);
          gl.disable(gl.CULL_FACE);
          gl.disable(gl.SCISSOR_TEST);
          gl.enable(gl.BLEND);
          gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
          gl.useProgram(program);
          gl.activeTexture(gl.TEXTURE0);
          gl.bindTexture(gl.TEXTURE_2D, atlasTex);
          gl.uniform1i(uAtlas, 0);
          gl.uniform2f(uViewport, w, h);
        },
        gl_clear(r, g, b, a) {
          if (!gl) return;
          gl.disable(gl.SCISSOR_TEST);
          gl.clearColor(r, g, b, a);
          gl.clear(gl.COLOR_BUFFER_BIT);
        },
        gl_set_clip(x, y, w, h) {
          if (!gl) return;
          gl.enable(gl.SCISSOR_TEST);
          gl.scissor(x, y, w, h);
        },
        gl_no_clip() {
          if (!gl) return;
          gl.disable(gl.SCISSOR_TEST);
        },
        gl_draw(count, atlasW, atlasH, vertsPtr, texcoordsPtr, colorsPtr) {
          if (!gl || count <= 0) return;
          const n2 = count * 2;
          if (posScratch.length < n2) {
            let cap = posScratch.length;
            while (cap < n2) cap *= 2;
            posScratch = new Float32Array(cap);
            uvScratch = new Float32Array(cap);
          }
          const vInt = new Int32Array(memory.buffer, vertsPtr >>> 0, n2);
          const tInt = new Int32Array(memory.buffer, texcoordsPtr >>> 0, n2);
          for (let i = 0; i < n2; i++) {
            posScratch[i] = vInt[i];
            uvScratch[i] = tInt[i];
          }
          const colBytes = new Uint8Array(memory.buffer, colorsPtr >>> 0, count * 4);

          gl.useProgram(program);
          gl.activeTexture(gl.TEXTURE0);
          gl.bindTexture(gl.TEXTURE_2D, atlasTex);
          gl.uniform2f(uInvAtlas, 1.0 / atlasW, 1.0 / atlasH);

          gl.bindBuffer(gl.ARRAY_BUFFER, posBuf);
          gl.bufferData(gl.ARRAY_BUFFER, posScratch.subarray(0, n2), gl.STREAM_DRAW);
          gl.enableVertexAttribArray(aPos);
          gl.vertexAttribPointer(aPos, 2, gl.FLOAT, false, 0, 0);

          gl.bindBuffer(gl.ARRAY_BUFFER, uvBuf);
          gl.bufferData(gl.ARRAY_BUFFER, uvScratch.subarray(0, n2), gl.STREAM_DRAW);
          gl.enableVertexAttribArray(aUv);
          gl.vertexAttribPointer(aUv, 2, gl.FLOAT, false, 0, 0);

          gl.bindBuffer(gl.ARRAY_BUFFER, colorBuf);
          gl.bufferData(gl.ARRAY_BUFFER, colBytes, gl.STREAM_DRAW);
          gl.enableVertexAttribArray(aColor);
          gl.vertexAttribPointer(aColor, 4, gl.UNSIGNED_BYTE, true, 0, 0);

          gl.drawArrays(gl.TRIANGLES, 0, count);
          drawCallCount++;
        },
        gl_read_pixel(x, y) {
          if (!gl) return 0;
          const px = new Uint8Array(4);
          gl.readPixels(x, y, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, px);
          return (((px[3] << 24) | (px[0] << 16) | (px[1] << 8) | px[2]) >>> 0);
        },

        // Typeface (2D Canvas font metrics + glyph coverage rasterisation)
        font_create(facePtr, faceLen, pixelHeight, bold, italic, outMetricsPtr) {
          const face = readStr(facePtr, faceLen) || "sans-serif";
          const cssFont = `${italic ? "italic " : ""}${bold ? "700 " : ""}${pixelHeight}px ${face}`;
          fontCtx.font = cssFont;
          fontCtx.textBaseline = "alphabetic";
          fontCtx.textAlign = "left";

          const m = fontCtx.measureText("MgÅ|y_");
          let asc = (typeof m.fontBoundingBoxAscent === "number" && m.fontBoundingBoxAscent > 0)
            ? Math.ceil(m.fontBoundingBoxAscent)
            : Math.ceil(pixelHeight * 0.85);
          let desc = (typeof m.fontBoundingBoxDescent === "number" && m.fontBoundingBoxDescent > 0)
            ? Math.ceil(m.fontBoundingBoxDescent)
            : Math.max(2, Math.ceil(pixelHeight * 0.25));
          const lh = asc + desc;

          const wi = fontCtx.measureText("i").width;
          const ww = fontCtx.measureText("W").width;
          const w0 = fontCtx.measureText("0").width;
          const fixed = Math.abs(wi - ww) < 0.25 && Math.abs(w0 - ww) < 0.25;
          const fixedAdv = fixed ? Math.max(1, Math.round(w0)) : 0;

          const handle = nextFontHandle++;
          fonts.set(handle, {
            cssFont,
            pixelHeight,
            ascent: asc,
            descent: desc,
            lineHeight: lh,
            fixed,
            fixedAdv,
            padX: Math.max(8, Math.ceil(pixelHeight * 0.6))
          });

          const out = new Int32Array(memory.buffer, outMetricsPtr >>> 0, 4);
          out[0] = asc;
          out[1] = desc;
          out[2] = lh;
          out[3] = fixed ? 1 : 0;
          return handle;
        },
        font_advance(handle, cp) {
          const f = fonts.get(handle);
          if (!f) return 0;
          if (f.fixed && cp >= 32 && cp < 127) return f.fixedAdv;
          fontCtx.font = f.cssFont;
          const ch = String.fromCodePoint(cp);
          return Math.max(1, Math.round(fontCtx.measureText(ch).width));
        },
        font_rasterize(handle, cp, adv, outBoxPtr, outPixelsPtr, cap) {
          const f = fonts.get(handle);
          if (!f) return 0;
          const cellW = f.padX + adv + f.padX;
          const cellH = f.lineHeight;
          if (cellW <= 0 || cellH <= 0) return 0;
          if (fontCanvas.width < cellW) fontCanvas.width = Math.max(cellW, fontCanvas.width * 2);
          if (fontCanvas.height < cellH) fontCanvas.height = Math.max(cellH, fontCanvas.height * 2);

          fontCtx.clearRect(0, 0, cellW, cellH);
          fontCtx.font = f.cssFont;
          fontCtx.textBaseline = "alphabetic";
          fontCtx.textAlign = "left";
          fontCtx.fillStyle = "#ffffff";
          fontCtx.fillText(String.fromCodePoint(cp), f.padX, f.ascent);

          const data = fontCtx.getImageData(0, 0, cellW, cellH).data;
          let minX = cellW, minY = cellH, maxX = -1, maxY = -1;
          for (let y = 0; y < cellH; y++) {
            const row = y * cellW * 4;
            for (let x = 0; x < cellW; x++) {
              if (data[row + x * 4 + 3] > 0) {
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
              }
            }
          }
          if (maxX < minX) {
            const box = new Int32Array(memory.buffer, outBoxPtr >>> 0, 4);
            box[0] = 0; box[1] = 0; box[2] = 0; box[3] = 0;
            return 0;
          }
          const gw = maxX - minX + 1;
          const gh = maxY - minY + 1;
          const total = gw * gh;
          if (total > cap) return -total;

          const dst = new Uint8Array(memory.buffer, outPixelsPtr >>> 0, total);
          for (let dy = 0; dy < gh; dy++) {
            const srcRow = (minY + dy) * cellW * 4;
            const dstRow = dy * gw;
            for (let dx = 0; dx < gw; dx++) {
              dst[dstRow + dx] = data[srcRow + (minX + dx) * 4 + 3];
            }
          }
          const box = new Int32Array(memory.buffer, outBoxPtr >>> 0, 4);
          box[0] = minX - f.padX;
          box[1] = minY;
          box[2] = gw;
          box[3] = gh;
          return total;
        },
        font_destroy(handle) {
          fonts.delete(handle);
        },

        // Platform
        now_ms() {
          return BigInt(Math.floor(performance.now()) + 1000);
        },
        schedule(delayMs) {
          scheduleNext(delayMs | 0);
        },
        clipboard_write(ptr, len) {
          const text = readStr(ptr, len);
          if (navigator.clipboard && navigator.clipboard.writeText) {
            navigator.clipboard.writeText(text).catch(() => {});
          }
        },
        http_request(reqId, methodPtr, methodLen, urlPtr, urlLen, bodyPtr, bodyLen, ctPtr, ctLen) {
          const method = readStr(methodPtr, methodLen) || "GET";
          const url = readStr(urlPtr, urlLen);
          const body = bodyLen > 0 ? readStr(bodyPtr, bodyLen) : "";
          const ct = ctLen > 0 ? readStr(ctPtr, ctLen) : "";
          const init = { method, headers: {} };
          if (ct) init.headers["Content-Type"] = ct;
          if (bodyLen > 0 && method !== "GET" && method !== "HEAD") init.body = body;
          const deliver = (status, bytes, okFlag) => {
            if (destroyed || !exportsObj || !exportsObj.prolang_http_prepare || !exportsObj.prolang_http_complete) return;
            try {
              const n = bytes ? bytes.length : 0;
              const dstPtr = exportsObj.prolang_http_prepare(n) >>> 0;
              if (n > 0) {
                new Uint8Array(memory.buffer, dstPtr, n).set(bytes);
              }
              exportsObj.prolang_http_complete(reqId | 0, status | 0, n | 0, okFlag | 0);
              scheduleNext(0);
            } catch (err) {
              onError(err);
            }
          };
          fetch(url, init)
            .then(async (resp) => {
              const buf = new Uint8Array(await resp.arrayBuffer());
              deliver(resp.status, buf, 1);
            })
            .catch((err) => {
              const msg = new TextEncoder().encode((err && err.message) ? err.message : String(err));
              deliver(0, msg, 0);
            });
        }
      }
    };

    // ── Load and instantiate the native `.wasm` module ───────────────────────
    let bytes;
    if (typeof wasmSource === "string") {
      const resp = await fetch(wasmSource);
      if (!resp.ok) throw new Error(`Failed to fetch ${wasmSource}: HTTP ${resp.status}`);
      bytes = await resp.arrayBuffer();
    } else {
      bytes = wasmSource;
    }

    const { instance } = await WebAssembly.instantiate(bytes, imports);
    exportsObj = instance.exports;
    memory = exportsObj.memory;

    // ── Wire DOM input, resize and clipboard listeners ───────────────────────
    canvas.tabIndex = 0;
    canvas.style.outline = "none";
    canvas.style.touchAction = "none";
    canvas.style.userSelect = "none";

    const listeners = [];
    function listen(target, type, fn, opt) {
      target.addEventListener(type, fn, opt);
      listeners.push(() => target.removeEventListener(type, fn, opt));
    }

    listen(canvas, "pointerdown", (e) => {
      canvas.focus({ preventScroll: true });
      activePointerId = e.pointerId;
      const p = canvasCoords(e);
      const btn = mapMouseButton(e.button);
      if (btn > 0) pushEvent(EVENT_MOUSE_DOWN, p.x, p.y, btn, eventMods(e), 0);
      e.preventDefault();
    });

    listen(canvas, "pointermove", (e) => {
      const p = canvasCoords(e);
      pushEvent(EVENT_MOUSE_MOVE, p.x, p.y, 0, eventMods(e), 0);
    });

    listen(canvas, "pointerup", (e) => {
      const p = canvasCoords(e);
      const btn = mapMouseButton(e.button);
      if (btn > 0) pushEvent(EVENT_MOUSE_UP, p.x, p.y, btn, eventMods(e), 0);
      if (!mouseCaptured) activePointerId = -1;
    });

    listen(canvas, "pointerleave", (e) => {
      if (!mouseCaptured) pushEvent(EVENT_MOUSE_LEAVE, 0, 0, 0, eventMods(e), 0);
    });

    listen(canvas, "contextmenu", (e) => {
      e.preventDefault();
    });

    listen(canvas, "wheel", (e) => {
      const p = canvasCoords(e);
      // Normalize browser deltaY to Windows WM_MOUSEWHEEL (+120 up, -120 down)
      let dy = e.deltaY;
      if (e.deltaMode === 1) dy *= 32;
      else if (e.deltaMode === 2) dy *= 300;
      const delta = Math.round(-dy * 1.2);
      if (delta !== 0) {
        pushEvent(EVENT_WHEEL, p.x, p.y, 0, eventMods(e), delta);
      }
      e.preventDefault();
    }, { passive: false });

    listen(canvas, "keydown", (e) => {
      const mods = eventMods(e);
      const kc = mapKeyCode(e);
      if (kc > 0) pushEvent(EVENT_KEY_DOWN, 0, 0, kc, mods, 0);
      if (!e.ctrlKey && !e.metaKey && !e.altKey && e.key && e.key.length === 1) {
        const cp = e.key.codePointAt(0);
        if (cp >= 32 && cp !== 127) {
          pushEvent(EVENT_CHAR, 0, 0, cp, mods, 0);
        }
      }
      if (
        e.key === "Tab" || e.key === "Backspace" || e.key === " " ||
        e.key.startsWith("Arrow") || e.key === "Home" || e.key === "End" ||
        e.key === "PageUp" || e.key === "PageDown" ||
        ((e.ctrlKey || e.metaKey) && "acxvsfzyd".includes((e.key || "").toLowerCase()))
      ) {
        e.preventDefault();
      }
    });

    listen(canvas, "keyup", (e) => {
      const kc = mapKeyCode(e);
      if (kc > 0) pushEvent(EVENT_KEY_UP, 0, 0, kc, eventMods(e), 0);
    });

    listen(canvas, "focus", () => {
      pushEvent(EVENT_FOCUS_GAINED, 0, 0, 0, 0, 0);
    });

    listen(canvas, "blur", () => {
      pushEvent(EVENT_FOCUS_LOST, 0, 0, 0, 0, 0);
    });

    listen(window, "paste", (e) => {
      if (document.activeElement !== canvas) return;
      const text = e.clipboardData ? e.clipboardData.getData("text/plain") : "";
      if (text) {
        pushClipboardToWasm(text);
        pushEvent(EVENT_KEY_DOWN, 0, 0, 86 /* 'V' */, MOD_CTRL, 0);
        e.preventDefault();
      }
    });

    let resizeObs = null;
    function onResize() {
      if (syncCanvasSize()) {
        pushEvent(EVENT_RESIZE, canvas.width, canvas.height, 0, 0, 0);
      }
    }
    if (typeof ResizeObserver !== "undefined" && fillContainer) {
      resizeObs = new ResizeObserver(onResize);
      resizeObs.observe(canvas);
    }
    listen(window, "resize", onResize);

    // Start ProLang `main()` (which initializes `Form` and registers the loop via `run_loop`)
    exportsObj._start();
    canvas.focus({ preventScroll: true });

    return {
      instance,
      destroy() {
        destroyed = true;
        cancelScheduled();
        if (resizeObs) resizeObs.disconnect();
        for (const off of listeners) off();
      },
      stats() {
        return {
          frames: frameCount,
          drawCalls: drawCallCount,
          memoryBytes: memory ? memory.buffer.byteLength : 0,
          width: canvas.width,
          height: canvas.height,
          dpr,
          renderer: rendererLabel
        };
      }
    };
  }

  globalScope.ProLangWeb = { mount };
})(window);
