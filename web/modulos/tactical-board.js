import { esc, number } from './format.js';
import { loadScript } from './vendor-loader.js';

const PITCH_WIDTH = 520;
const PITCH_HEIGHT = 650;
const PADDING = 24;

function clamp01(value) {
  return Math.max(0, Math.min(1, Number.isFinite(value) ? value : 0));
}

function easeOutCubic(t) {
  const c = clamp01(t);
  return 1 - Math.pow(1 - c, 3);
}

/**
 * Pure helper: linearly interpolates two [x, y] percentage coordinates.
 */
export function interpolateCoords(from, to, t) {
  const p = clamp01(t);
  const fx = Number(from?.[0] ?? 50);
  const fy = Number(from?.[1] ?? 50);
  const tx = Number(to?.[0] ?? fx);
  const ty = Number(to?.[1] ?? fy);
  return [
    Math.round((fx + (tx - fx) * p) * 100) / 100,
    Math.round((fy + (ty - fy) * p) * 100) / 100,
  ];
}

/**
 * Pure helper: converts two [x%, y%] positions into Konva Arrow pixel points
 * [x1, y1, x2, y2], returning null when distance < 8px.
 */
export function buildArrowGeometry(from, to, width = PITCH_WIDTH, height = PITCH_HEIGHT) {
  const x1 = (Number(from?.[0] ?? 50) / 100) * width;
  const y1 = (Number(from?.[1] ?? 50) / 100) * height;
  const x2 = (Number(to?.[0] ?? 50) / 100) * width;
  const y2 = (Number(to?.[1] ?? 50) / 100) * height;
  const dist = Math.hypot(x2 - x1, y2 - y1);
  if (dist < 8) return null;
  return [
    Math.round(x1 * 10) / 10,
    Math.round(y1 * 10) / 10,
    Math.round(x2 * 10) / 10,
    Math.round(y2 * 10) / 10,
  ];
}

/**
 * Pure helper: generates smooth CP -> SP -> CP frames for GIF export.
 */
export function buildTransitionFrames(players, steps = 12) {
  const safeSteps = Math.max(2, Math.floor(steps));
  const list = Array.isArray(players) ? players : [];
  const frames = [];

  // Hold briefly on CP, glide CP -> SP, hold briefly on SP, glide SP -> CP.
  const holdCount = 3;
  for (let i = 0; i < holdCount; i++) {
    frames.push(list.map(p => ({ ...p, coords: interpolateCoords(p.ip, p.oop, 0) })));
  }
  for (let i = 1; i <= safeSteps; i++) {
    const t = easeOutCubic(i / safeSteps);
    frames.push(list.map(p => ({ ...p, coords: interpolateCoords(p.ip, p.oop, t) })));
  }
  for (let i = 0; i < holdCount; i++) {
    frames.push(list.map(p => ({ ...p, coords: interpolateCoords(p.ip, p.oop, 1) })));
  }
  for (let i = 1; i <= safeSteps; i++) {
    const t = easeOutCubic(i / safeSteps);
    frames.push(list.map(p => ({ ...p, coords: interpolateCoords(p.oop, p.ip, t) })));
  }
  return frames;
}

function tokenKey(el) {
  if (el.dataset.player) return 'p:' + el.dataset.player;
  if (el.dataset.currentSlot !== undefined) return 's:' + el.dataset.currentSlot;
  return null;
}

function parsePercent(val) {
  const parsed = parseFloat(val);
  return Number.isFinite(parsed) ? parsed : null;
}

let activePhaseAnim = null;

if (typeof document !== 'undefined' && typeof document.addEventListener === 'function') {
  document.addEventListener('visibilitychange', () => {
    if (document.hidden) cancelActivePhaseAnimation();
  });
}

function cancelActivePhaseAnimation() {
  if (!activePhaseAnim) return;
  if (typeof window !== 'undefined' && typeof window.cancelAnimationFrame === 'function') {
    window.cancelAnimationFrame(activePhaseAnim.rafId);
  }
  for (const item of activePhaseAnim.targets) {
    if (item.el?.isConnected) {
      item.el.style.transform = '';
      item.el.style.willChange = '';
    }
    if (item.el) delete item.el._pitchAnimCoords;
  }
  activePhaseAnim = null;
}

export function capturePitchCoords(root) {
  const coords = new Map();
  if (typeof window !== 'undefined' && !window.Ola) loadScript('/vendor/ola.min.js').catch(() => {});
  if (!root || typeof root.querySelectorAll !== 'function') return coords;
  root.querySelectorAll('.pitch .pitch-player').forEach(el => {
    const key = tokenKey(el);
    if (!key) return;
    if (Array.isArray(el._pitchAnimCoords)) {
      coords.set(key, [el._pitchAnimCoords[0], el._pitchAnimCoords[1]]);
      return;
    }
    const left = parsePercent(el.style.left);
    const top = parsePercent(el.style.top);
    if (left !== null && top !== null) {
      coords.set(key, [left, top]);
    }
  });
  return coords;
}

function prefersReducedMotion() {
  return typeof window !== 'undefined' &&
    typeof window.matchMedia === 'function' &&
    window.matchMedia('(prefers-reduced-motion: reduce)').matches;
}

export function animatePitchPhaseTransition(previousCoords, nextRoot, durationMs = 320) {
  cancelActivePhaseAnimation();
  if (!previousCoords || previousCoords.size === 0 || !nextRoot || prefersReducedMotion()) return;
  if (typeof window === 'undefined' || typeof window.requestAnimationFrame !== 'function') return;

  if (!window.Ola) loadScript('/vendor/ola.min.js').catch(() => {});

  const duration = Math.max(80, durationMs);
  const pitchSizes = new Map();
  const pending = [];

  // Read phase: measure each .pitch container once before writing any styles.
  nextRoot.querySelectorAll('.pitch').forEach(pitch => {
    let w = Number(pitch.clientWidth) || 0;
    let h = Number(pitch.clientHeight) || 0;
    if ((w <= 0 || h <= 0) && typeof pitch.getBoundingClientRect === 'function') {
      const rect = pitch.getBoundingClientRect();
      w = Number(rect?.width) || 0;
      h = Number(rect?.height) || 0;
    }
    if (w > 0 && h > 0) pitchSizes.set(pitch, [w, h]);
  });

  nextRoot.querySelectorAll('.pitch .pitch-player').forEach(el => {
    const key = tokenKey(el);
    const from = key ? previousCoords.get(key) : null;
    const toLeft = parsePercent(el.style.left);
    const toTop = parsePercent(el.style.top);
    if (!from || toLeft === null || toTop === null) return;
    if (Math.hypot(toLeft - from[0], toTop - from[1]) < 0.2) return;
    const pitch = typeof el.closest === 'function' ? el.closest('.pitch') : null;
    const size = pitch ? pitchSizes.get(pitch) : null;
    if (!size) return;
    const [pitchW, pitchH] = size;
    const dx0 = ((from[0] - toLeft) / 100) * pitchW;
    const dy0 = ((from[1] - toTop) / 100) * pitchH;
    pending.push({ el, from, to: [toLeft, toTop], pitchW, pitchH, dx0, dy0 });
  });

  if (!pending.length) return;

  // Write phase: apply GPU-composited FLIP transforms without mutating left/top.
  const Ola = window.Ola;
  const targets = pending.map(item => {
    const smooth = typeof Ola === 'function'
      ? Ola({ x: item.dx0, y: item.dy0 }, duration)
      : null;
    if (smooth) smooth.set({ x: 0, y: 0 });
    item.el.style.willChange = 'transform';
    item.el.style.transform = `translate3d(${item.dx0.toFixed(2)}px, ${item.dy0.toFixed(2)}px, 0) translate(-50%, -50%)`;
    item.el._pitchAnimCoords = [item.from[0], item.from[1]];
    return { ...item, smooth };
  });

  const started = performance.now();
  const state = { rafId: 0, targets };
  activePhaseAnim = state;

  const tick = now => {
    if (activePhaseAnim !== state) return;
    const elapsed = now - started;
    const progress = clamp01(elapsed / duration);
    const eased = easeOutCubic(progress);
    for (const item of targets) {
      if (!item.el.isConnected) {
        delete item.el._pitchAnimCoords;
        continue;
      }
      if (progress >= 1) {
        item.el.style.transform = '';
        item.el.style.willChange = '';
        delete item.el._pitchAnimCoords;
      } else {
        const dx = item.smooth ? item.smooth.x : item.dx0 * (1 - eased);
        const dy = item.smooth ? item.smooth.y : item.dy0 * (1 - eased);
        item.el.style.transform = `translate3d(${dx.toFixed(2)}px, ${dy.toFixed(2)}px, 0) translate(-50%, -50%)`;
        item.el._pitchAnimCoords = [
          item.to[0] + (dx / item.pitchW) * 100,
          item.to[1] + (dy / item.pitchH) * 100,
        ];
      }
    }
    if (progress < 1) {
      state.rafId = window.requestAnimationFrame(tick);
    } else {
      activePhaseAnim = null;
    }
  };
  state.rafId = window.requestAnimationFrame(tick);
}

function shortName(fullName) {
  const parts = String(fullName || 'Jugador').trim().split(/\s+/);
  return parts.length > 1 ? parts.slice(-1)[0] : parts[0];
}

function toBoardPx(coords) {
  const innerW = PITCH_WIDTH - PADDING * 2;
  const innerH = PITCH_HEIGHT - PADDING * 2;
  return [
    PADDING + (Number(coords?.[0] ?? 50) / 100) * innerW,
    PADDING + (Number(coords?.[1] ?? 50) / 100) * innerH,
  ];
}

function fromBoardPx(px, py) {
  const innerW = PITCH_WIDTH - PADDING * 2;
  const innerH = PITCH_HEIGHT - PADDING * 2;
  return [
    Math.max(0, Math.min(100, ((px - PADDING) / innerW) * 100)),
    Math.max(0, Math.min(100, ((py - PADDING) / innerH) * 100)),
  ];
}

function drawCanvasPitch(ctx, width, height, phaseLabel) {
  const innerW = width - PADDING * 2;
  const innerH = height - PADDING * 2;

  ctx.fillStyle = '#0e2820';
  ctx.fillRect(0, 0, width, height);

  const stripes = 10;
  const stripeH = innerH / stripes;
  for (let i = 0; i < stripes; i++) {
    ctx.fillStyle = i % 2 === 0 ? '#173b30' : '#1b4235';
    ctx.fillRect(PADDING, PADDING + i * stripeH, innerW, stripeH);
  }

  ctx.strokeStyle = 'rgba(200, 232, 216, 0.65)';
  ctx.lineWidth = 1.6;
  ctx.strokeRect(PADDING, PADDING, innerW, innerH);

  // Halfway line & center circle
  const midY = PADDING + innerH / 2;
  const midX = PADDING + innerW / 2;
  ctx.beginPath();
  ctx.moveTo(PADDING, midY);
  ctx.lineTo(PADDING + innerW, midY);
  ctx.stroke();

  ctx.beginPath();
  ctx.arc(midX, midY, 44, 0, Math.PI * 2);
  ctx.stroke();

  // Penalty boxes
  const boxW = innerW * 0.46;
  const boxH = innerH * 0.14;
  ctx.strokeRect(midX - boxW / 2, PADDING, boxW, boxH);
  ctx.strokeRect(midX - boxW / 2, PADDING + innerH - boxH, boxW, boxH);

  // Header badge
  ctx.fillStyle = 'rgba(234, 247, 240, 0.85)';
  ctx.font = '600 12px "Segoe UI", system-ui, sans-serif';
  ctx.textAlign = 'left';
  ctx.fillText(phaseLabel, PADDING + 6, 16);
  ctx.textAlign = 'right';
  ctx.fillText('↑ Ataque', width - PADDING - 6, 16);
}

function downloadBlob(blob, filename) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = filename;
  document.body.append(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

function downloadDataUrl(dataUrl, filename) {
  const a = document.createElement('a');
  a.href = dataUrl;
  a.download = filename;
  document.body.append(a);
  a.click();
  a.remove();
}

export async function openTacticalBoard(tactic, initialPhase, byId, showDialog) {
  if (!tactic || !Array.isArray(tactic.lineup) || !tactic.lineup.length) return;
  try {
    await Promise.all([
      window.Konva ? null : loadScript('/vendor/konva.min.js'),
      window.Ola ? null : loadScript('/vendor/ola.min.js'),
    ]);
  } catch {
    showDialog('<h2 id="dialog-title">Pizarra no disponible</h2><p class="muted">No se pudo cargar el motor gráfico local (Konva).</p>');
    return;
  }
  const Konva = window.Konva;
  if (!Konva) {
    showDialog('<h2 id="dialog-title">Pizarra no disponible</h2><p class="muted">No se pudo cargar el motor gráfico local (Konva).</p>');
    return;
  }

  let currentPhase = initialPhase === 'oop' ? 'oop' : 'ip';
  let showArrows = false;
  let animRaf = 0;

  const players = tactic.lineup.map((slot, index) => {
    const p = byId?.get(slot.uid);
    const ipRole = slot.in_possession || {};
    const oopRole = slot.out_of_possession || {};
    return {
      index,
      uid: slot.uid,
      number: index + 1,
      name: shortName(p?.name),
      isGK: (ipRole.position || oopRole.position) === 'GK',
      ip: Array.isArray(slot.ip) ? [...slot.ip] : [50, 50],
      oop: Array.isArray(slot.oop) ? [...slot.oop] : [50, 50],
      ipRole: ipRole.role_abbrev || ipRole.abbreviation || '',
      oopRole: oopRole.role_abbrev || oopRole.abbreviation || '',
      ipScore: ipRole.score ?? slot.score ?? null,
      oopScore: oopRole.score ?? slot.score ?? null,
    };
  });

  const html = `
    <div class="tactical-board-dialog">
      <div class="tactical-board-header">
        <div>
          <h2 id="dialog-title">Pizarra táctica: ${esc(tactic.name || 'Táctica actual')}</h2>
          <p class="muted">Arrastrá cualquier ficha para ajustar el dibujo de la fase activa. Todo se exporta localmente.</p>
        </div>
      </div>
      <div class="tactical-board-toolbar" role="toolbar" aria-label="Acciones de la pizarra táctica">
        <button type="button" class="button primary" id="tb-toggle-phase">${currentPhase === 'ip' ? 'Ver sin posesión (SP)' : 'Ver con posesión (CP)'}</button>
        <button type="button" class="button" id="tb-toggle-arrows" aria-pressed="false">Mostrar flechas CP→SP</button>
        <button type="button" class="button" id="tb-export-png">Exportar PNG</button>
        <button type="button" class="button" id="tb-export-gif">Exportar GIF (CP ↔ SP)</button>
      </div>
      <div class="tactical-board-stage" id="tb-stage-host" aria-label="Cancha táctica interactiva"></div>
      <p class="tactical-board-status muted" id="tb-status" role="status" aria-live="polite">Fase activa: ${currentPhase === 'ip' ? 'Con posesión (CP)' : 'Sin posesión (SP)'}</p>
    </div>`;

  showDialog(html);

  const dialog = document.getElementById('dialog');
  const host = document.getElementById('tb-stage-host');
  const statusEl = document.getElementById('tb-status');
  const phaseBtn = document.getElementById('tb-toggle-phase');
  const arrowsBtn = document.getElementById('tb-toggle-arrows');
  const pngBtn = document.getElementById('tb-export-png');
  const gifBtn = document.getElementById('tb-export-gif');

  const rootStyle = getComputedStyle(document.documentElement);
  const accentColor = rootStyle.getPropertyValue('--accent').trim() || '#aef0d1';
  const panelColor = rootStyle.getPropertyValue('--panel').trim() || '#0a1621';
  const boardWidth = Math.min(PITCH_WIDTH, Math.max(280, (host.clientWidth || PITCH_WIDTH) - 12));
  const boardHeight = Math.round(boardWidth * (PITCH_HEIGHT / PITCH_WIDTH));
  const scale = boardWidth / PITCH_WIDTH;
  const stage = new Konva.Stage({
    container: host,
    width: boardWidth,
    height: boardHeight,
    scaleX: scale,
    scaleY: scale,
  });

  const bgLayer = new Konva.Layer({ listening: false });
  const arrowLayer = new Konva.Layer({ listening: false });
  const tokenLayer = new Konva.Layer();
  stage.add(bgLayer, arrowLayer, tokenLayer);

  const drawPitchBackground = () => {
    bgLayer.destroyChildren();
    const innerW = PITCH_WIDTH - PADDING * 2;
    const innerH = PITCH_HEIGHT - PADDING * 2;

    bgLayer.add(new Konva.Rect({ x: 0, y: 0, width: PITCH_WIDTH, height: PITCH_HEIGHT, fill: '#0e2820', cornerRadius: 8 }));
    const stripes = 10;
    const stripeH = innerH / stripes;
    for (let i = 0; i < stripes; i++) {
      bgLayer.add(new Konva.Rect({
        x: PADDING,
        y: PADDING + i * stripeH,
        width: innerW,
        height: stripeH,
        fill: i % 2 === 0 ? '#173b30' : '#1b4235',
      }));
    }

    bgLayer.add(new Konva.Rect({
      x: PADDING,
      y: PADDING,
      width: innerW,
      height: innerH,
      stroke: 'rgba(200, 232, 216, 0.65)',
      strokeWidth: 1.6,
    }));

    const midX = PITCH_WIDTH / 2;
    const midY = PITCH_HEIGHT / 2;
    bgLayer.add(new Konva.Line({ points: [PADDING, midY, PITCH_WIDTH - PADDING, midY], stroke: 'rgba(200, 232, 216, 0.6)', strokeWidth: 1.4 }));
    bgLayer.add(new Konva.Circle({ x: midX, y: midY, radius: 44, stroke: 'rgba(200, 232, 216, 0.6)', strokeWidth: 1.4 }));

    const boxW = innerW * 0.46;
    const boxH = innerH * 0.14;
    bgLayer.add(new Konva.Rect({ x: midX - boxW / 2, y: PADDING, width: boxW, height: boxH, stroke: 'rgba(200, 232, 216, 0.6)', strokeWidth: 1.4 }));
    bgLayer.add(new Konva.Rect({ x: midX - boxW / 2, y: PITCH_HEIGHT - PADDING - boxH, width: boxW, height: boxH, stroke: 'rgba(200, 232, 216, 0.6)', strokeWidth: 1.4 }));

    bgLayer.add(new Konva.Text({
      x: PADDING + 6,
      y: 6,
      text: `${tactic.name || 'Táctica'} · ${currentPhase === 'ip' ? 'Con posesión (CP)' : 'Sin posesión (SP)'}`,
      fontSize: 12,
      fontStyle: 'bold',
      fill: '#eaf7f0',
    }));
    bgLayer.add(new Konva.Text({
      x: PITCH_WIDTH - PADDING - 74,
      y: 6,
      width: 68,
      align: 'right',
      text: '↑ Ataque',
      fontSize: 11,
      fill: 'rgba(234, 247, 240, 0.8)',
    }));
    bgLayer.batchDraw();
  };

  const arrowByPlayer = new Map();
  const syncArrow = p => {
    const innerW = PITCH_WIDTH - PADDING * 2;
    const innerH = PITCH_HEIGHT - PADDING * 2;
    const geom = buildArrowGeometry(p.ip, p.oop, innerW, innerH);
    let arrow = arrowByPlayer.get(p.index);
    if (!showArrows || !geom) {
      if (arrow) arrow.visible(false);
      return;
    }
    const pts = [geom[0] + PADDING, geom[1] + PADDING, geom[2] + PADDING, geom[3] + PADDING];
    if (arrow) {
      arrow.points(pts);
      arrow.visible(true);
    } else {
      arrow = new Konva.Arrow({
        points: pts,
        pointerLength: 8,
        pointerWidth: 7,
        fill: '#f5c451',
        stroke: '#f5c451',
        strokeWidth: 2,
        dash: [5, 4],
        opacity: 0.82,
      });
      arrowLayer.add(arrow);
      arrowByPlayer.set(p.index, arrow);
    }
  };

  const renderArrows = () => {
    for (const p of players) syncArrow(p);
    arrowLayer.batchDraw();
  };

  const tokenGroups = players.map(p => {
    const [x, y] = toBoardPx(p[currentPhase]);
    const group = new Konva.Group({
      x,
      y,
      draggable: true,
      dragBoundFunc: pos => ({
        x: Math.max(PADDING + 14, Math.min(PITCH_WIDTH - PADDING - 14, pos.x)),
        y: Math.max(PADDING + 14, Math.min(PITCH_HEIGHT - PADDING - 14, pos.y)),
      }),
    });

    const circle = new Konva.Circle({
      radius: 15,
      fill: p.isGK ? '#d97706' : '#0f766e',
      stroke: '#f8fafc',
      strokeWidth: 2,
      shadowColor: 'rgba(0,0,0,0.4)',
      shadowBlur: 6,
      shadowOffsetY: 2,
    });
    const shirt = new Konva.Text({
      x: -15,
      y: -7,
      width: 30,
      align: 'center',
      text: String(p.number),
      fontSize: 13,
      fontStyle: 'bold',
      fill: '#ffffff',
    });
    const plate = new Konva.Rect({
      x: -42,
      y: 17,
      width: 84,
      height: 28,
      cornerRadius: 5,
      fill: panelColor,
      stroke: 'rgba(148, 163, 184, 0.35)',
      strokeWidth: 1,
    });
    const nameText = new Konva.Text({
      x: -40,
      y: 20,
      width: 80,
      align: 'center',
      text: p.name,
      fontSize: 10,
      fontStyle: 'bold',
      fill: '#f8fafc',
      ellipsis: true,
      wrap: 'none',
    });
    const roleLabel = currentPhase === 'ip' ? p.ipRole : p.oopRole;
    const scoreVal = currentPhase === 'ip' ? p.ipScore : p.oopScore;
    const subText = new Konva.Text({
      x: -40,
      y: 32,
      width: 80,
      align: 'center',
      text: `${roleLabel}${scoreVal != null ? ' · ' + number(scoreVal, 0) : ''}`,
      fontSize: 9,
      fill: accentColor,
      wrap: 'none',
    });

    group.add(circle, shirt, plate, nameText, subText);
    group.on('dragmove', () => {
      p[currentPhase] = fromBoardPx(group.x(), group.y());
      if (showArrows) {
        syncArrow(p);
        arrowLayer.batchDraw();
      }
    });
    group.on('dragend', () => {
      statusEl.textContent = `${p.name} movido en fase ${currentPhase === 'ip' ? 'CP' : 'SP'}.`;
    });

    tokenLayer.add(group);
    return { p, group, subText };
  });

  const updateLabels = () => {
    for (const item of tokenGroups) {
      const roleLabel = currentPhase === 'ip' ? item.p.ipRole : item.p.oopRole;
      const scoreVal = currentPhase === 'ip' ? item.p.ipScore : item.p.oopScore;
      item.subText.text(`${roleLabel}${scoreVal != null ? ' · ' + number(scoreVal, 0) : ''}`);
    }
    phaseBtn.textContent = currentPhase === 'ip' ? 'Ver sin posesión (SP)' : 'Ver con posesión (CP)';
    statusEl.textContent = `Fase activa: ${currentPhase === 'ip' ? 'Con posesión (CP)' : 'Sin posesión (SP)'}`;
  };

  drawPitchBackground();
  renderArrows();
  tokenLayer.batchDraw();

  phaseBtn.addEventListener('click', () => {
    if (animRaf) cancelAnimationFrame(animRaf);
    const fromPhase = currentPhase;
    currentPhase = currentPhase === 'ip' ? 'oop' : 'ip';
    updateLabels();
    drawPitchBackground();

    if (prefersReducedMotion()) {
      for (const item of tokenGroups) {
        const [x, y] = toBoardPx(item.p[currentPhase]);
        item.group.position({ x, y });
      }
      tokenLayer.batchDraw();
      return;
    }

    const Ola = window.Ola;
    const animators = tokenGroups.map(item => {
      const from = toBoardPx(item.p[fromPhase]);
      const to = toBoardPx(item.p[currentPhase]);
      const smooth = typeof Ola === 'function' ? Ola({ x: from[0], y: from[1] }, 340) : null;
      if (smooth) smooth.set({ x: to[0], y: to[1] });
      return { item, from, to, smooth };
    });

    const start = performance.now();
    const step = now => {
      const t = clamp01((now - start) / 340);
      const eased = easeOutCubic(t);
      for (const a of animators) {
        if (t >= 1) {
          a.item.group.position({ x: a.to[0], y: a.to[1] });
        } else if (a.smooth) {
          a.item.group.position({ x: a.smooth.x, y: a.smooth.y });
        } else {
          a.item.group.position({
            x: a.from[0] + (a.to[0] - a.from[0]) * eased,
            y: a.from[1] + (a.to[1] - a.from[1]) * eased,
          });
        }
      }
      tokenLayer.batchDraw();
      if (t < 1) animRaf = requestAnimationFrame(step);
    };
    animRaf = requestAnimationFrame(step);
  });

  arrowsBtn.addEventListener('click', () => {
    showArrows = !showArrows;
    arrowsBtn.setAttribute('aria-pressed', String(showArrows));
    arrowsBtn.textContent = showArrows ? 'Ocultar flechas CP→SP' : 'Mostrar flechas CP→SP';
    renderArrows();
  });

  pngBtn.addEventListener('click', () => {
    const dataUrl = stage.toDataURL({ pixelRatio: 2 });
    downloadDataUrl(dataUrl, `tactica-fmhub-${currentPhase}.png`);
    statusEl.textContent = `PNG exportado (${currentPhase.toUpperCase()}).`;
  });

  gifBtn.addEventListener('click', async () => {
    gifBtn.disabled = true;
    statusEl.textContent = 'Generando GIF táctico CP ↔ SP…';
    try {
      const { GIFEncoder, quantize, applyPalette } = await import('../vendor/gifenc.esm.js');
      const offscreen = document.createElement('canvas');
      const w = 400;
      const h = 500;
      offscreen.width = w;
      offscreen.height = h;
      const ctx = offscreen.getContext('2d');
      const frames = buildTransitionFrames(players, 10);
      const gif = GIFEncoder();

      for (let i = 0; i < frames.length; i++) {
        if (i > 0 && i % 3 === 0) await new Promise(r => setTimeout(r, 0));
        const phaseLabel = i < frames.length / 2 ? `${tactic.name || 'Táctica'} · CP → SP` : `${tactic.name || 'Táctica'} · SP → CP`;
        drawCanvasPitch(ctx, w, h, phaseLabel);

        const innerW = w - PADDING * 2;
        const innerH = h - PADDING * 2;
        for (const p of frames[i]) {
          const px = PADDING + (p.coords[0] / 100) * innerW;
          const py = PADDING + (p.coords[1] / 100) * innerH;
          ctx.beginPath();
          ctx.arc(px, py, 12, 0, Math.PI * 2);
          ctx.fillStyle = p.isGK ? '#d97706' : '#0f766e';
          ctx.fill();
          ctx.lineWidth = 1.6;
          ctx.strokeStyle = '#f8fafc';
          ctx.stroke();

          ctx.fillStyle = '#ffffff';
          ctx.font = 'bold 10px "Segoe UI", system-ui, sans-serif';
          ctx.textAlign = 'center';
          ctx.textBaseline = 'middle';
          ctx.fillText(String(p.number), px, py + 0.5);

          ctx.fillStyle = 'rgba(10, 22, 33, 0.88)';
          ctx.fillRect(px - 28, py + 13, 56, 13);
          ctx.fillStyle = '#f8fafc';
          ctx.font = '600 8px "Segoe UI", system-ui, sans-serif';
          ctx.fillText(p.name.slice(0, 11), px, py + 19.5);
        }

        const imageData = ctx.getImageData(0, 0, w, h);
        const palette = quantize(imageData.data, 128);
        const index = applyPalette(imageData.data, palette);
        gif.writeFrame(index, w, h, { palette, delay: 90 });
      }
      gif.finish();
      downloadBlob(new Blob([gif.bytes()], { type: 'image/gif' }), 'transicion-tactica-fmhub.gif');
      statusEl.textContent = `GIF exportado (${frames.length} fotogramas).`;
    } catch (err) {
      statusEl.textContent = 'No se pudo generar el GIF: ' + (err?.message || String(err));
    } finally {
      gifBtn.disabled = false;
    }
  });

  const cleanup = () => {
    if (animRaf) cancelAnimationFrame(animRaf);
    stage.destroy();
    dialog.removeEventListener('close', cleanup);
  };
  dialog.addEventListener('close', cleanup, { once: true });
}
