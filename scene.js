// The ridges are the response of the chosen preset, repeated into the distance.
// They are drawn only while a preset changes. The branch, the sun and the glint only shift finished layers, so a resting page costs no drawing.
const root = document.documentElement;
const hero = document.querySelector('.hero');
const land = document.querySelector('.land');
const [back, front, glow, line] = ['.back', '.front', '.glow', '.line'].map(s => document.querySelector(s));
const sun = document.querySelector('.sun');
const glint = document.querySelector('.glint');
const buttons = [...document.querySelectorAll('.presets button')];
const note = document.querySelector('.note');
const spot = document.querySelector('.spot');
const theme = document.querySelector('.theme');
const calm = matchMedia('(prefers-reduced-motion: reduce)');
const LAYERS = 5, TIME = 900, LAG = .09;

let W, H, small, db, ground, gap, top0, clear, colors, frame = 0, changed = -1e9;
let to = PRESETS.music, dots = { from: to.p, now: to.p };
// Every layer keeps its own copy, so a new preset travels from the front ridge to the far one.
const shapes = Array.from({ length: LAYERS + 1 }, () => ({ from: to.l, now: to.l }));

const ease = t => t <= 0 ? 0 : t >= 1 ? 1 : 1 - (1 - t) ** 3;
const mix = (a, b, t) => a + (b - a) * t;
const hash = n => { const s = Math.sin(n * 127.1) * 43758.5453; return s - Math.floor(s); };
function noise(x) {
  const i = Math.floor(x), f = x - i, u = f * f * (3 - 2 * f);
  return mix(hash(i), hash(i + 1), u);
}
const hills = x => noise(x) * .58 + noise(x * 2.3 + 9) * .25 + noise(x * 5.1 + 31) * .11 + noise(x * 13 + 70) * .04 + noise(x * 31 + 5) * .02;
function level(list, t) {
  const p = Math.min(1, Math.max(0, t)) * (list.length - 1), i = Math.min(list.length - 2, Math.floor(p));
  return mix(list[i], list[i + 1], p - i);
}

let relief = [];
function size(canvas, y, height, ratio) {
  canvas.style.top = y + 'px'; canvas.style.height = height + 'px';
  canvas.width = Math.round(W * ratio); canvas.height = Math.round(height * ratio);
  canvas.getContext('2d').setTransform(ratio, 0, 0, ratio, 0, 0);
}
function measure() {
  W = hero.clientWidth; H = hero.clientHeight; small = W < 700;
  db = small ? 4.5 : 5.5; gap = small ? 22 : 30;
  const text = document.querySelector('.say');
  clear = text.offsetTop + text.offsetHeight;
  // The deepest preset still has to end above the buttons.
  ground = Math.round(Math.min(H * .79, document.querySelector('.tune').offsetTop - 12 - 7.6 * db - gap));
  top0 = Math.round(ground - H * .25 - 50);
  for (const c of [back, front]) size(c, top0, ground + H * .1 - top0, small ? 1.5 : 1);
  for (const c of [line, glow]) size(c, ground + gap - 60, 130, Math.min(devicePixelRatio || 1, 2));
  glint.style.top = glow.style.top; glow.style.top = 0; glow.style.width = W + 'px';
  // The mountains themselves never change, only the curve under them.
  relief = Array.from({ length: LAYERS }, (_, i) => {
    const near = i / (LAYERS - 1), list = [];
    for (let x = 0; x <= W + 6; x += 6) list.push(ground - (1 - near) * H * .112 - 8
      - hills(x / W * mix(3.2, 6.5, near) * Math.max(.55, W / 1440) + i * 17.3) * H * mix(.13, .06, near));
    return list;
  });
  paint();
}
function paint() {
  const style = getComputedStyle(root), rgb = name => style.getPropertyValue(name).split(',').map(Number);
  colors = { paper: rgb('--paper-rgb'), ridge: rgb('--ridge-rgb'), ink: style.getPropertyValue('--ink'), sun: style.getPropertyValue('--sun-rgb'), dark: root.dataset.theme === 'dark' };
}
const ridge = (i, k) => relief[i][k] - level(shapes[i].now, k * 6 / W) * (db + 1.5) * mix(1.5, 1.05, i / (LAYERS - 1));

function draw(time) {
  const since = (time - changed) / TIME;
  shapes.forEach((s, i) => {
    const t = ease(since - (LAYERS - i) * LAG);
    s.now = t === 1 ? to.l : to.l.map((v, k) => mix(s.from[k], v, t));
  });
  const t = ease(since);
  dots.now = to.p.map((p, i) => [mix(dots.from[i][0], p[0], t), mix(dots.from[i][1], p[1], t)]);

  for (const c of [back, front]) c.getContext('2d').clearRect(0, 0, W, H);
  for (let i = 0; i < LAYERS; i++) {
    const g = (i < 1 ? back : front).getContext('2d'), near = i / (LAYERS - 1), depth = H * mix(.2, .15, near), ys = [];
    let top = H;
    for (let k = 0; k < relief[i].length; k++) { const y = ridge(i, k) - top0; ys.push(y); if (y < top) top = y; }
    // One fill per ridge: ink over mist, already blended.
    const ink = mix(.15, colors.dark ? .3 : .42, near ** 1.4), fill = g.createLinearGradient(0, top, 0, top + depth * 1.4);
    for (const [at, a, b] of [[0, ink, .92], [.32, ink * .4, .6], [.72, 0, .2], [1, 0, 0]]) {
      const alpha = 1 - (1 - a) * (1 - b), part = alpha ? a / alpha : 0;
      fill.addColorStop(at, `rgba(${colors.paper.map((v, n) => Math.round(mix(v, colors.ridge[n], part)))},${alpha})`);
    }
    g.fillStyle = fill; g.beginPath(); g.moveTo(0, top + depth * 1.4);
    ys.forEach((y, k) => g.lineTo(k * 6, y));
    g.lineTo(W, top + depth * 1.4); g.fill();
  }

  // This line is exact: the response of the preset and its ten bands.
  const g = line.getContext('2d'), h = glow.getContext('2d');
  g.clearRect(0, 0, W, 130); h.clearRect(0, 0, W, 130);
  const edge = g.createLinearGradient(0, 0, W, 0);
  edge.addColorStop(0, 'transparent'); edge.addColorStop(.07, colors.ink); edge.addColorStop(.93, colors.ink); edge.addColorStop(1, 'transparent');
  g.strokeStyle = edge; g.lineWidth = 1.4; g.beginPath();
  h.strokeStyle = `rgb(${colors.sun})`; h.lineWidth = 4; h.beginPath();
  for (let x = 0; x <= W; x += 4) { const y = 60 - level(shapes[LAYERS].now, x / W) * db; g.lineTo(x, y); h.lineTo(x, y); }
  g.stroke(); h.stroke();
  dots.now.forEach(([x, v], i) => {
    g.beginPath(); g.arc(x * W, 60 - v * db, i === to.m ? 6.5 : 3.6, 0, 7);
    g.fillStyle = `rgb(${i === to.m ? colors.sun : colors.paper})`; g.fill();
    if (i !== to.m) { g.strokeStyle = colors.ink; g.lineWidth = 1.3; g.stroke(); }
  });
}
function loop(time) {
  draw(time);
  frame = time - changed < TIME * (1 + LAYERS * LAG) ? requestAnimationFrame(loop) : 0;
}

// A glint runs along the line.
// The window moves one way and the red line inside it the other way, so nothing is redrawn.
let motion = [];
function flow(delay) {
  motion.forEach(a => a.cancel()); motion = [];
  if (calm.matches) return;
  const cycle = { duration: 7500, iterations: Infinity, delay, fill: 'backwards' }, run = .62, wide = glint.offsetWidth;
  const slide = (el, from, end) => el.animate([
    { transform: `translate3d(${from}px,0,0)` }, { transform: `translate3d(${end}px,0,0)`, offset: run }, { transform: `translate3d(${end}px,0,0)` }], cycle);
  motion.push(slide(glint, -wide, W), slide(glow, wide, -W));
}

// The sun rests on the second ridge above the strongest band and keeps clear of the text.
function placeSun() {
  const x = W * (.06 + to.sun * .88), r = small ? 23 : 36;
  const high = Math.min(...[-r, 0, r].map(d => {
    const k = Math.min(relief[1].length - 1, Math.max(0, Math.round((x + d) / 6)));
    return relief[1][k] - level(to.l, k * 6 / W) * (db + 1.5) * 1.39;
  })) - r * .3;
  const y = Math.abs(x - W / 2) < 190 + r ? Math.max(clear + r + 12, high) : high;
  // Pushed down by the text, it would drown in the ridge, so it comes forward.
  sun.style.zIndex = y > high ? 1 : 0;
  sun.style.transform = `translate3d(${x - r}px, ${y - r}px, 0)`;
}
function mark(button) { spot.style.transform = `translate(${button.offsetLeft + button.offsetWidth / 2}px, ${button.offsetTop + button.offsetHeight}px)`; }
function choose(button) {
  buttons.forEach(b => b.setAttribute('aria-pressed', b === button));
  mark(button);
  note.textContent = button.dataset.note;
  shapes.forEach(s => { s.from = s.now; }); dots.from = dots.now;
  to = PRESETS[button.dataset.preset];
  placeSun();
  cancelAnimationFrame(frame);
  if (calm.matches) { changed = -1e9; draw(0); return; }
  note.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 400 });
  changed = performance.now();
  flow(TIME * (1 + LAYERS * LAG));
  frame = requestAnimationFrame(loop);
}
function label() { theme.setAttribute('aria-pressed', root.dataset.theme === 'dark'); }

buttons.forEach(b => b.addEventListener('click', () => choose(b)));
theme.addEventListener('click', () => {
  root.dataset.theme = root.dataset.theme === 'dark' ? 'light' : 'dark';
  try { localStorage.setItem('theme', root.dataset.theme); } catch { /* Storage is blocked. The choice lasts for this page. */ }
  label(); paint(); draw(performance.now());
});
new IntersectionObserver(([entry]) => {
  hero.classList.toggle('away', !entry.isIntersecting);
  motion.forEach(a => entry.isIntersecting ? a.play() : a.pause());
}).observe(hero);
new ResizeObserver(() => {
  measure(); placeSun(); draw(performance.now()); flow(1600);
  mark(buttons.find(b => b.getAttribute('aria-pressed') === 'true'));
}).observe(hero);
document.querySelector('.tune').hidden = theme.hidden = false;
label(); measure(); placeSun(); mark(buttons[0]); draw(performance.now());
land.classList.add('ready');
