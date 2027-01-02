// Licensed to the .NET Foundation under one or more agreements.
// Zero-dependency Browser WebAssembly host bridge for LibreWinForms on FerroUI + ProGPU.

const DOM_CODE_TO_FERRO_KEY = {
  Backspace: 2, Tab: 3, Enter: 6, NumpadEnter: 6, Pause: 7, CapsLock: 8,
  Escape: 13, Space: 18, PageUp: 19, PageDown: 20, End: 21, Home: 22,
  ArrowLeft: 23, ArrowUp: 24, ArrowRight: 25, ArrowDown: 26,
  PrintScreen: 30, Insert: 31, Delete: 32,
  Digit0: 34, Digit1: 35, Digit2: 36, Digit3: 37, Digit4: 38,
  Digit5: 39, Digit6: 40, Digit7: 41, Digit8: 42, Digit9: 43,
  KeyA: 44, KeyB: 45, KeyC: 46, KeyD: 47, KeyE: 48, KeyF: 49, KeyG: 50,
  KeyH: 51, KeyI: 52, KeyJ: 53, KeyK: 54, KeyL: 55, KeyM: 56, KeyN: 57,
  KeyO: 58, KeyP: 59, KeyQ: 60, KeyR: 61, KeyS: 62, KeyT: 63, KeyU: 64,
  KeyV: 65, KeyW: 66, KeyX: 67, KeyY: 68, KeyZ: 69,
  MetaLeft: 70, MetaRight: 71, ContextMenu: 72,
  Numpad0: 74, Numpad1: 75, Numpad2: 76, Numpad3: 77, Numpad4: 78,
  Numpad5: 79, Numpad6: 80, Numpad7: 81, Numpad8: 82, Numpad9: 83,
  NumpadMultiply: 84, NumpadAdd: 85, NumpadSubtract: 87, NumpadDecimal: 88, NumpadDivide: 89,
  F1: 90, F2: 91, F3: 92, F4: 93, F5: 94, F6: 95, F7: 96, F8: 97,
  F9: 98, F10: 99, F11: 100, F12: 101,
  NumLock: 114, ScrollLock: 115,
  ShiftLeft: 116, ShiftRight: 117, ControlLeft: 118, ControlRight: 119,
  AltLeft: 120, AltRight: 121,
  Semicolon: 140, Equal: 141, Comma: 142, Minus: 143, Period: 144,
  Slash: 145, Backquote: 146, BracketLeft: 149, Backslash: 150,
  BracketRight: 151, Quote: 152, IntlBackslash: 154,
};

function mapDomButton(domButton) {
  // DOM: 0=Left, 1=Middle, 2=Right; FerroUI: 0=Left, 1=Right, 2=Middle
  if (domButton === 1) return 2;
  if (domButton === 2) return 1;
  return domButton;
}

function mapDomKey(e) {
  if (e.code && DOM_CODE_TO_FERRO_KEY[e.code] !== undefined) {
    return DOM_CODE_TO_FERRO_KEY[e.code];
  }
  return e.keyCode || 0;
}

export function attachFerroCanvas(canvasId, callbacks) {
  const canvas = document.getElementById(canvasId) || document.querySelector("canvas");
  if (!canvas) {
    throw new Error(`FerroUI canvas '${canvasId}' not found.`);
  }
  canvas.style.touchAction = "none";
  if (canvas.tabIndex < 0) {
    canvas.tabIndex = 0;
  }
  canvas.style.outline = "none";

  // In ProGPU direct GPU presentation mode (WebGPU / WebGL2), NEVER call getContext("2d")
  // on the canvas because a canvas can only bind one rendering context type.
  const directGpu = Boolean(callbacks.directGpu);
  const ctx = directGpu ? null : canvas.getContext("2d", { alpha: false, desynchronized: true });
  let running = true;
  let rafId = 0;
  let imageData = null;
  let cachedRect = canvas.getBoundingClientRect();
  let rectDirty = true;

  function refreshRect() {
    cachedRect = canvas.getBoundingClientRect();
    rectDirty = false;
  }

  function markRectDirty() {
    rectDirty = true;
  }

  function syncSize() {
    if (rectDirty) {
      refreshRect();
    }
    const dpr = Math.min(Math.max(window.devicePixelRatio || 1, 1), 2);
    const w = Math.max(1, Math.round(cachedRect.width * dpr));
    const h = Math.max(1, Math.round(cachedRect.height * dpr));
    if (canvas.width !== w || canvas.height !== h) {
      canvas.width = w;
      canvas.height = h;
      imageData = ctx ? ctx.createImageData(w, h) : null;
      callbacks.onResize?.(w, h, dpr);
    }
  }

  function mods(e) {
    return (e.altKey ? 1 : 0) | (e.ctrlKey ? 2 : 0) | (e.shiftKey ? 4 : 0) | (e.metaKey ? 8 : 0);
  }

  function relPos(e) {
    if (rectDirty) {
      refreshRect();
    }
    return [e.clientX - cachedRect.left, e.clientY - cachedRect.top];
  }

  const onPointerMove = (e) => {
    const [x, y] = relPos(e);
    callbacks.onPointerMove?.(x, y, mods(e));
  };
  const onPointerDown = (e) => {
    canvas.focus?.({ preventScroll: true });
    try { canvas.setPointerCapture?.(e.pointerId); } catch {}
    const [x, y] = relPos(e);
    callbacks.onPointerButton?.(x, y, mapDomButton(e.button), true, mods(e));
  };
  const onPointerUp = (e) => {
    const [x, y] = relPos(e);
    callbacks.onPointerButton?.(x, y, mapDomButton(e.button), false, mods(e));
  };
  const onWheel = (e) => {
    e.preventDefault();
    const [x, y] = relPos(e);
    callbacks.onWheel?.(x, y, e.deltaX, -e.deltaY, mods(e));
  };
  const onKeyDown = (e) => {
    const ferroKey = mapDomKey(e);
    callbacks.onKey?.(ferroKey, true, mods(e));
    if (e.key && e.key.length === 1 && !e.ctrlKey && !e.metaKey && !e.altKey) {
      callbacks.onText?.(e.key);
    }
  };
  const onKeyUp = (e) => {
    callbacks.onKey?.(mapDomKey(e), false, mods(e));
  };

  canvas.addEventListener("pointermove", onPointerMove);
  canvas.addEventListener("pointerdown", onPointerDown);
  canvas.addEventListener("pointerup", onPointerUp);
  canvas.addEventListener("wheel", onWheel, { passive: false });
  window.addEventListener("keydown", onKeyDown);
  window.addEventListener("keyup", onKeyUp);
  const onWindowResize = () => {
    markRectDirty();
    syncSize();
  };
  window.addEventListener("resize", onWindowResize);
  window.addEventListener("scroll", markRectDirty, { passive: true, capture: true });

  let resizeObserver = null;
  if (typeof ResizeObserver !== "undefined") {
    resizeObserver = new ResizeObserver(onWindowResize);
    resizeObserver.observe(canvas);
  }
  syncSize();

  function tick(ts) {
    if (!running) return;
    if (rectDirty) syncSize();
    const frame = callbacks.onFrame?.(ts);
    if (!directGpu && ctx && frame && frame.length >= canvas.width * canvas.height * 4) {
      if (!imageData || imageData.width !== canvas.width || imageData.height !== canvas.height) {
        imageData = ctx.createImageData(canvas.width, canvas.height);
      }
      imageData.data.set(frame.subarray(0, imageData.data.length));
      ctx.putImageData(imageData, 0, 0);
    }
    rafId = requestAnimationFrame(tick);
  }
  rafId = requestAnimationFrame(tick);

  return {
    stop() {
      running = false;
      if (rafId) cancelAnimationFrame(rafId);
      resizeObserver?.disconnect();
      canvas.removeEventListener("pointermove", onPointerMove);
      canvas.removeEventListener("pointerdown", onPointerDown);
      canvas.removeEventListener("pointerup", onPointerUp);
      canvas.removeEventListener("wheel", onWheel);
      window.removeEventListener("keydown", onKeyDown);
      window.removeEventListener("keyup", onKeyUp);
      window.removeEventListener("resize", onWindowResize);
      window.removeEventListener("scroll", markRectDirty, { capture: true });
    },
    presentRgba(bytes, w, h) {
      if (directGpu || !ctx || !bytes || w <= 0 || h <= 0) return;
      if (canvas.width !== w || canvas.height !== h) {
        canvas.width = w;
        canvas.height = h;
      }
      if (!imageData || imageData.width !== w || imageData.height !== h) {
        imageData = ctx.createImageData(w, h);
      }
      imageData.data.set(bytes.subarray(0, w * h * 4));
      ctx.putImageData(imageData, 0, 0);
    },
    launchUri(uri) { window.open(uri, "_blank", "noopener"); },
    writeClipboard(text) { navigator.clipboard?.writeText?.(text); },
  };
}
