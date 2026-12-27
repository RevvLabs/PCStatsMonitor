"use strict";
const $ = (s, root = document) => root.querySelector(s);
const reduced = matchMedia("(prefers-reduced-motion: reduce)");

/* ---------- Simulated PC ---------- */

// Resting point of each reading per workload; readings wander a little around it.
const WORK = {
  idle:   { cpu: 7,  cpuT: 48, ghz: .8,  cpuW: 17, cpuFan: 1240, gpu: 3,  gpuT: 41, gpuW: 12,  gpuFan: 0,    vram: 1.4, ram: 48, disk: 1,  diskT: 38 },
  game:   { cpu: 46, cpuT: 66, ghz: 4.7, cpuW: 68, cpuFan: 1865, gpu: 91, gpuT: 67, gpuW: 138, gpuFan: 1620, vram: 6.2, ram: 63, disk: 9,  diskT: 41 },
  render: { cpu: 97, cpuT: 82, ghz: 4.4, cpuW: 118, cpuFan: 2480, gpu: 34, gpuT: 55, gpuW: 61, gpuFan: 1180, vram: 3.1, ram: 78, disk: 38, diskT: 45 },
};
const TOTAL_RAM = 15.7;
let work = "game";
let now = { ...WORK.idle };

function sample() {
  const goal = WORK[work];
  for (const k in now) {
    const jitter = goal[k] * (Math.random() - .5) * (k === "ram" || k === "vram" ? .015 : .07);
    // Temperatures and fans lag behind load, as they do on a real machine
    const pace = /T$|Fan$/.test(k) ? .3 : .8;
    now[k] = Math.max(0, now[k] + (goal[k] + jitter - now[k]) * pace);
  }
  now.cpu = Math.min(100, now.cpu);
  now.gpu = Math.min(100, now.gpu);
}

/* ---------- Dashboard ---------- */

const R = 42, C = 2 * Math.PI * R;
const gb = v => v.toFixed(1) + " GB";
// Same rule as the app's TemperatureFormat: °F never shows decimals
let unit = "c";
const temp = (c, digits = 1) => unit === "f" ? Math.round(c * 9 / 5 + 32) + "°F" : c.toFixed(digits) + "°C";
const PANELS = [
  { key: "cpu", name: "CPU", sub: "Intel Core Ultra 5 225F", caption: "Load", pct: () => now.cpu, rows: {
    "Temperature": () => temp(now.cpuT),
    "Clock": () => now.ghz < 1 ? Math.round(now.ghz * 1000) + " MHz" : now.ghz.toFixed(2) + " GHz",
    "Power draw": () => now.cpuW.toFixed(1) + " W",
    "Fan speed": () => Math.round(now.cpuFan) + " RPM" } },
  { key: "gpu", name: "GPU", sub: "NVIDIA GeForce RTX 5060", caption: "Load", pct: () => now.gpu, rows: {
    "Temperature": () => temp(now.gpuT),
    "Power draw": () => now.gpuW.toFixed(1) + " W",
    "Fan speed": () => (now.gpuFan < 300 ? 0 : Math.round(now.gpuFan)) + " RPM",
    "VRAM used": () => gb(now.vram) } },
  { key: "mem", name: "MEMORY", sub: "System Memory", caption: "Used", pct: () => now.ram, rows: {
    "Total RAM": () => gb(TOTAL_RAM),
    "Used RAM": () => gb(TOTAL_RAM * now.ram / 100),
    "Free RAM": () => gb(TOTAL_RAM * (1 - now.ram / 100)),
    "Usage": () => now.ram.toFixed(1) + "%" } },
  { key: "sto", name: "STORAGE", sub: "WD Blue SN5100 500 GB", tags: ["C"], caption: "Used", pct: () => 71, rows: {
    "Temperature": () => temp(now.diskT),
    "Used space": () => "332 / 465 GB",
    "Activity": () => Math.round(now.disk) + "%",
    "Drive life": () => "99%" } },
];

for (const p of PANELS) {
  const el = document.createElement("div");
  el.className = "card";
  el.style.setProperty("--c", `var(--${p.key})`);
  const tags = (p.tags || []).map(t => `<em>${t}</em>`).join("");
  el.innerHTML = `<header><b>${p.name}</b><span class="chip" title="${p.sub}"><span>${p.sub}</span>${tags ? `<i></i>${tags}` : ""}</span></header><div class="in">
    <div class="gauge"><svg viewBox="0 0 100 100" aria-hidden="true"><circle class="track" cx="50" cy="50" r="${R}"/>
      <g transform="rotate(-90 50 50)"><circle class="glow" cx="50" cy="50" r="${R}"/><circle class="arc" cx="50" cy="50" r="${R}"/>
      <circle class="head" cx="${50 + R}" cy="50" r="2.4"/></g></svg><p><span>0%</span><small>${p.caption}</small></p></div>
    <table>${Object.keys(p.rows).map(k => `<tr><th scope="row">${k}</th><td></td></tr>`).join("")}</table></div>`;
  $("#cards").append(el);
  p.arcs = el.querySelectorAll(".arc, .glow");
  p.arcs.forEach(a => a.style.strokeDasharray = C);
  p.head = $(".head", el);
  p.label = $(".gauge span", el);
  p.cells = [...el.querySelectorAll("td")];
  p.shown = 0; p.velocity = 0;
  drawGauge(p);
}

function drawGauge(p) {
  const v = Math.min(100, Math.max(0, p.shown));
  p.arcs.forEach(a => a.style.strokeDashoffset = C * (1 - v / 100));
  p.head.setAttribute("transform", `rotate(${v * 3.6} 50 50)`);
  p.label.textContent = Math.round(v) + "%";
}

// Same critically damped spring as the app's CircularGauge (stiffness 200, damping 28.3)
let springing = false, springLast = 0;
function spring(t) {
  let left = Math.min(.1, (t - springLast) / 1000);
  springLast = t;
  let busy = false;
  while (left > 0) {
    const dt = Math.min(left, 1 / 120);
    left -= dt;
    for (const p of PANELS) {
      p.velocity += (200 * (p.pct() - p.shown) - 28.3 * p.velocity) * dt;
      p.shown += p.velocity * dt;
    }
  }
  for (const p of PANELS) {
    if (Math.abs(p.pct() - p.shown) > .05 || Math.abs(p.velocity) > .05) busy = true;
    drawGauge(p);
  }
  springing = busy;
  if (busy) requestAnimationFrame(spring);
}

function refresh() {
  for (const p of PANELS) {
    Object.values(p.rows).forEach((read, i) => p.cells[i].textContent = read());
    if (potato.checked || reduced.matches) { p.shown = p.pct(); p.velocity = 0; drawGauge(p); }
  }
  if (!potato.checked && !reduced.matches && !springing) {
    springing = true;
    springLast = performance.now();
    requestAnimationFrame(spring);
  }
  fillPill();
}

const potato = $("#potato"), mono = $("#mono");
potato.addEventListener("change", () => { $("#app").classList.toggle("potato", potato.checked); refresh(); });
mono.addEventListener("change", () => { $("#app").classList.toggle("mono", mono.checked); stylePill(); });
$("#workload").addEventListener("change", e => { work = e.target.value; sample(); refresh(); });
$("#unit").addEventListener("change", e => { unit = e.target.value; refresh(); });

/* ---------- Overlay ---------- */

const pill = $("#pill"), form = $("#controls"), scene = $("#scene");
// Icon paths are the app's own, from OverlayWindow.axaml
const ICONS = {
  fps: "M2,11.5 A6.2,6.2 0 0 1 14,11.5 M8,11.5 L11.2,6.5",
  cpu: "M4,4 H12 V12 H4 Z M6.5,6.5 H9.5 V9.5 H6.5 Z M6,1.5 V4 M10,1.5 V4 M6,12 V14.5 M10,12 V14.5 M1.5,6 H4 M1.5,10 H4 M12,6 H14.5 M12,10 H14.5",
  gpu: "M1.5,3.25 H14.5 V10.75 H1.5 Z M6,7 A2.2,2.2 0 1 0 10.4,7 A2.2,2.2 0 1 0 6,7 M3.5,10.75 V12.75 M11,10.75 V12.75",
  ram: "M1.5,4 H14.5 V10 H1.5 Z M5.5,4 V10 M8.5,4 V10 M11.5,4 V10 M3.5,10 V12 M6.5,10 V12 M9.5,10 V12 M12.5,10 V12",
  disk: "M1.5,4.5 H14.5 V11.5 H1.5 Z M3.5,8 H7.5 M10.5,7 H12.5 V9 H10.5 Z",
};
let fps = 0;
// [value, dimmer secondary] — the app's OverlayPill splits them the same way
const readings = {
  fps: () => [fps || "–", form.icons.checked ? "FPS" : ""],
  cpu: t => [Math.round(now.cpu) + "%", t ? temp(now.cpuT, 0) : ""],
  gpu: t => [Math.round(now.gpu) + "%", t ? temp(now.gpuT, 0) : ""],
  ram: () => [Math.round(now.ram) + "%", gb(TOTAL_RAM * now.ram / 100)],
  disk: t => [Math.round(now.disk) + "%", t ? temp(now.diskT, 0) : ""],
};
const TINT = { fps: "var(--ink)", cpu: "var(--cpu)", gpu: "var(--gpu)", ram: "var(--mem)", disk: "var(--sto)" };
const SIZES = { small: 14, medium: 17, large: 22 };

function fillPill() {
  for (const el of pill.children) {
    const [value, extra] = readings[el.dataset.k](form.temps.checked);
    el.querySelector("b").textContent = value;
    const dim = el.querySelector("small");
    dim.textContent = extra;
    dim.hidden = !extra;
  }
  fitPill();
}

// The pill never outgrows the scene: on narrow screens it scales down instead
function fitPill() {
  let size = SIZES[form.size.value];
  pill.style.fontSize = size + "px";
  const room = scene.clientWidth - 34;
  // Glyph widths don't scale perfectly linearly, so close in on the fit
  for (let i = 0; i < 6 && pill.offsetWidth > room; i++) {
    size *= room / pill.offsetWidth * .99;
    pill.style.fontSize = size + "px";
  }
}

function stylePill() {
  pill.replaceChildren(...Object.keys(ICONS).filter(k => form[k].checked).map(k => {
    const el = document.createElement("span");
    el.dataset.k = k;
    el.style.setProperty("--t", mono.checked ? "#c9cbcf" : TINT[k]);
    el.innerHTML = (form.icons.checked
      ? `<svg viewBox="0 0 16 16" role="img" aria-label="${k}"><path d="${ICONS[k]}"/></svg>`
      : `<i>${k.toUpperCase()}</i>`) + "<b></b><small></small>";
    return el;
  }));
  const alpha = +form.opacity.value, bare = form.bg.value === "none" || alpha === 0;
  pill.dataset.pos = form.pos.value;
  pill.style.borderRadius = form.corner.value;
  pill.style.background = bare ? "none" : `rgb(${form.bg.value} / ${alpha}%)`;
  pill.classList.toggle("bare", bare);
  pill.hidden = !pill.children.length;
  pill.style.display = pill.children.length ? "" : "none";
  form.opacity.disabled = form.bg.value === "none";
  $("#opacityOut").textContent = alpha + "%";
  form.opacity.style.setProperty("--p", alpha + "%");
  fillPill();
}
form.addEventListener("input", stylePill);
form.addEventListener("submit", e => e.preventDefault());
addEventListener("keydown", e => {
  if (e.altKey && e.code === "KeyM" && !e.repeat) { e.preventDefault(); pill.classList.toggle("off"); }
});

/* ---------- Canvas helpers ---------- */

function fit(canvas) {
  const dpr = Math.min(2, devicePixelRatio || 1), w = canvas.clientWidth, h = canvas.clientHeight;
  if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
    canvas.width = Math.round(w * dpr);
    canvas.height = Math.round(h * dpr);
  }
  const g = canvas.getContext("2d");
  g.setTransform(dpr, 0, 0, dpr, 0, 0);
  return [g, w, h];
}

/* ---------- The "game" ---------- */

const game = $("#game");
const RIDGES = [
  { color: "#38516e", y: .63, amp: .13, speed: 12, f: [.0051, .0133, .0271] },
  { color: "#243a54", y: .73, amp: .10, speed: 30, f: [.0067, .0161, .0337] },
  { color: "#15263a", y: .84, amp: .06, speed: 70, f: [.0083, .0197, .0411] },
];
const BODY = new Path2D("M0-4V-26Q2-34 14-36L42-40L66-62Q70-66 78-66H116Q124-66 128-60L142-40L164-34Q172-32 172-24V-4Z");
const GLASS = new Path2D("M58-41L73-56Q75-58 79-58H92V-41ZM99-58H114Q119-58 121-54L130-41H99Z");

function drawGame(t) {
  const [g, w, h] = fit(game);
  const sky = g.createLinearGradient(0, 0, 0, h);
  sky.addColorStop(0, "#0d1b33"); sky.addColorStop(.55, "#2c4a6b"); sky.addColorStop(.8, "#c98a5a");
  g.fillStyle = sky; g.fillRect(0, 0, w, h);
  g.fillStyle = "#f2c892";
  g.beginPath(); g.arc(w * .7, h * .5, h * .1, 0, 7); g.fill();

  for (const r of RIDGES) {
    g.fillStyle = r.color;
    g.beginPath(); g.moveTo(0, h);
    for (let x = 0; x <= w + 8; x += 8) {
      const p = x + t * r.speed + 400;
      const n = Math.sin(p * r.f[0]) + Math.sin(p * r.f[1]) * .5 + Math.sin(p * r.f[2]) * .25;
      g.lineTo(x, h * (r.y - r.amp * n * .6));
    }
    g.lineTo(w + 8, h); g.fill();
  }
  const road = h * .87;
  g.fillStyle = "#0a131e"; g.fillRect(0, road, w, h - road);
  g.fillStyle = "#3b4d61";
  for (let x = -((t * 340) % 120); x < w; x += 120) g.fillRect(x, road + (h - road) * .5, 56, 4);

  const s = Math.max(.6, h / 520);
  g.save();
  g.translate(w * .2, road + 8 * s + Math.sin(t * 9) * 1.2);
  g.scale(s, s);
  const beam = g.createLinearGradient(170, 0, 520, 0);
  beam.addColorStop(0, "rgb(255 231 176 / .7)"); beam.addColorStop(1, "rgb(255 231 176 / 0)");
  g.fillStyle = beam;
  g.beginPath(); g.moveTo(170, -22); g.lineTo(520, -58); g.lineTo(520, 12); g.lineTo(170, -8); g.fill();
  g.fillStyle = "#d55181"; g.fill(BODY);
  g.fillStyle = "#0f2136"; g.fill(GLASS);
  g.fillStyle = "#ffe7b0"; g.fillRect(165, -28, 7, 9);
  g.fillStyle = "#ff5a4e"; g.fillRect(0, -26, 6, 9);
  for (const x of [38, 134]) {
    g.save(); g.translate(x, 0); g.rotate(t * 11);
    g.fillStyle = "#05090e"; g.beginPath(); g.arc(0, 0, 17, 0, 7); g.fill();
    g.fillStyle = "#6f8296"; g.beginPath(); g.arc(0, 0, 8, 0, 7); g.fill();
    g.fillStyle = "#05090e"; g.fillRect(-8, -1.5, 16, 3); g.fillRect(-1.5, -8, 3, 16);
    g.restore();
  }
  g.restore();
}

/* ---------- This page's real frames ---------- */

const strip = $("#frames"), SPAN = 1500;
let stamps = [];

function drawFrames(t) {
  const [g, w, h] = fit(strip);
  g.clearRect(0, 0, w, h);
  const at = ms => w - 1 - (t - ms) / SPAN * w;
  const edge = at(t - 1000);
  g.fillStyle = "#17181a"; g.fillRect(edge, 0, w - edge, h - 26);
  for (const s of stamps) {
    const x = at(s);
    g.fillStyle = x >= edge ? "#d55181" : "#4a2a37";
    g.fillRect(x - 1, 14, 2, h - 54);
  }
  g.fillStyle = "#8f939a"; g.font = '500 15px Barlow, "Segoe UI", sans-serif'; g.textBaseline = "bottom";
  g.textAlign = "left"; g.fillText("1 second ago", edge, h);
  g.textAlign = "right"; g.fillText("now", w, h);
}

/* ---------- One loop, running only while something here is on screen ---------- */

const visible = new Set();
let looping = false, fpsShownAt = 0;

function loop(t) {
  if (!visible.size) { looping = false; return; }
  stamps.push(t);
  while (stamps[0] < t - SPAN) stamps.shift();
  if (t - fpsShownAt > 500 && t - stamps[0] >= 1000) {
    fpsShownAt = t;
    fps = stamps.filter(s => s > t - 1000).length;
    $("#pageFps").textContent = fps;
    fillPill();
    if (reduced.matches) drawFrames(t); // an occasional still, not a moving strip
  }
  // The car always drives (it's the stand-in game the overlay sits on); the frame
  // strip still honours reduced motion
  if (visible.has(scene)) drawGame(t / 1000);
  if (!reduced.matches && visible.has(strip)) drawFrames(t);
  requestAnimationFrame(loop);
}

const watcher = new IntersectionObserver(entries => {
  for (const e of entries) e.isIntersecting ? visible.add(e.target) : visible.delete(e.target);
  if (visible.size && !looping) { looping = true; stamps = []; requestAnimationFrame(loop); }
}, { rootMargin: "150px" });
watcher.observe(scene);
watcher.observe(strip);
addEventListener("resize", () => { fitPill(); drawGame(performance.now() / 1000); });

/* ---------- Brightness and contrast ---------- */

const bri = $("#bri"), con = $("#con"), screenPic = $("#screen .pic");
function paintScreen() {
  $("#briOut").textContent = bri.value;
  $("#conOut").textContent = con.value;
  // 50 = the panel's neutral point, like a monitor's own menu
  screenPic.style.filter = `brightness(${.35 + bri.value / 100 * .95}) contrast(${.5 + con.value / 100})`;
  for (const r of [bri, con]) r.style.setProperty("--p", r.value + "%");
}
bri.addEventListener("input", paintScreen);
con.addEventListener("input", paintScreen);
document.querySelectorAll(".presets button").forEach(b => b.addEventListener("click", () => {
  bri.value = b.dataset.b; con.value = b.dataset.c; paintScreen();
}));
paintScreen();

/* ---------- Latest release ---------- */

fetch("https://api.github.com/repos/RevvLabs/PCStatsMonitor/releases/latest")
  .then(r => r.ok ? r.json() : Promise.reject(r.status))
  .then(rel => {
    const setup = rel.assets.find(a => /Setup.*\.exe$/i.test(a.name));
    if (!setup) return;
    document.querySelectorAll("[data-download]").forEach(a => a.href = setup.browser_download_url);
    document.querySelectorAll("[data-release]").forEach(el =>
      el.textContent = `Version ${rel.tag_name.replace(/^v/, "")}, ${Math.round(setup.size / 1e6)} MB`);
  })
  .catch(() => {}); // the buttons already point at the releases page

/* ---------- Sticky nav: hairline once the page scrolls under it ---------- */

const navBar = $(".top");
const markStuck = () => navBar.classList.toggle("stuck", scrollY > 8);
addEventListener("scroll", markStuck, { passive: true });
markStuck();

/* ---------- Go ---------- */

// Phones start with a shorter pill so it stays readable; everything can be switched back on
if (innerWidth < 640) form.ram.checked = form.temps.checked = false;
stylePill();
drawGame(0);
refresh();
setTimeout(() => { sample(); refresh(); }, 500);
setInterval(() => { if (!document.hidden) { sample(); refresh(); } }, 1000);
