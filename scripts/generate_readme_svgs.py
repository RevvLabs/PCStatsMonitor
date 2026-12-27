"""Generates the animated SVGs used by README.md into docs/.

GitHub renders README images without scripts, so everything here animates with
plain CSS keyframes inside the SVG. Geometry, colours and labels mirror the app
(CircularGauge, StatPanelView, OverlayWindow). Every element's un-animated state
is a complete, sensible still, which is what prefers-reduced-motion viewers get.

Usage: python3 scripts/generate_readme_svgs.py
"""
import math
import random
from pathlib import Path

DOCS = Path(__file__).resolve().parent.parent / "docs"

BG, CARD, LINE, HAIR = "#0F0F10", "#17181A", "#2A2C31", "#232428"
INK, MUTED = "#ECEDEF", "#8B8F96"
CPU, GPU, MEM, STO, LIVE = "#3987E5", "#D55181", "#199E70", "#C98500", "#2FBF71"
FONT = "Inter, 'Segoe UI', -apple-system, 'Helvetica Neue', Arial, sans-serif"

LOOP = 15   # seconds per full cycle
INTRO = 1.4  # seconds for the opening sweep
STILL = 2   # sample shown when motion is off

# One simulated session: idle desktop -> game launch -> steady play -> alt-tab
CPU_LOAD = [7, 38, 54, 47, 16]
GPU_LOAD = [3, 71, 92, 88, 24]
MEM_LOAD = [48, 57, 63, 63, 55]
STO_LOAD = [71, 71, 71, 71, 71]
FPS = [60, 118, 144, 141, 97]
N = len(CPU_LOAD)


class Svg:
    """Collects CSS and markup, and writes one self-contained file."""

    def __init__(self, w, h, label):
        self.w, self.h, self.label = w, h, label
        self.css, self.body, self.defs, self._n = [], [], [], 0

    def uid(self, prefix):
        self._n += 1
        return f"{prefix}{self._n}"

    def add(self, markup):
        self.body.append(markup)

    def text(self, x, y, s, size, fill=INK, weight=400, anchor="start", spacing=0, cls=""):
        extra = f' letter-spacing="{spacing}"' if spacing else ""
        c = f' class="{cls}"' if cls else ""
        self.add(f'<text x="{x}" y="{y}" font-size="{size}" fill="{fill}" font-weight="{weight}" '
                 f'text-anchor="{anchor}"{extra}{c}>{s}</text>')

    def ticker(self, x, y, values, size, **kw):
        """Text that steps through one value per sample slot."""
        for i, value in enumerate(values):
            self.text(x, y, value, size, cls=f"s s{i}", **kw)

    def gauge(self, cx, cy, r, width, color, values, delay=0.0):
        """Ring + glow + white head, easing between samples like the app's spring."""
        c = 2 * math.pi * r
        arc, head = self.uid("a"), self.uid("h")
        off = lambda v: f"{c * (1 - v / 100):.1f}"
        deg = lambda v: f"{v * 3.6:.1f}"
        arc_kf, head_kf = [], []
        for i in range(N + 1):
            v, start = values[i % N], 100 * i / N
            prev = values[(i - 1) % N]
            arc_kf.append(f"{start:.1f}%{{stroke-dashoffset:{off(prev if i else v)}}}")
            head_kf.append(f"{start:.1f}%{{transform:rotate({deg(prev if i else v)}deg)}}")
            if 0 < i < N:
                arc_kf.append(f"{start + 5:.1f}%{{stroke-dashoffset:{off(v)}}}")
                head_kf.append(f"{start + 5:.1f}%{{transform:rotate({deg(v)}deg)}}")
        # Close the loop: ease back to the first sample just before the cycle ends
        arc_kf[-1] = f"95%{{stroke-dashoffset:{off(values[-1])}}}100%{{stroke-dashoffset:{off(values[0])}}}"
        head_kf[-1] = f"95%{{transform:rotate({deg(values[-1])}deg)}}100%{{transform:rotate({deg(values[0])}deg)}}"
        still = values[STILL]
        self.css.append(
            f".{arc}{{stroke-dasharray:{c:.1f};stroke-dashoffset:{off(still)}}}"
            f".{head}{{transform:rotate({deg(still)}deg)}}"
            f"@keyframes {arc}i{{from{{stroke-dashoffset:{c:.1f}}}to{{stroke-dashoffset:{off(values[0])}}}}}"
            f"@keyframes {head}i{{from{{transform:rotate(0deg)}}to{{transform:rotate({deg(values[0])}deg)}}}}"
            f"@keyframes {arc}{{{''.join(arc_kf)}}}@keyframes {head}{{{''.join(head_kf)}}}"
            f"@media (prefers-reduced-motion:no-preference){{"
            + "".join(
                f".{k}{{animation:{k}i {INTRO}s {delay}s cubic-bezier(.2,.8,.2,1) both,"
                f"{k} {LOOP}s {INTRO + delay:.2f}s cubic-bezier(.3,.7,.2,1) infinite}}" for k in (arc, head))
            + "}")
        self.add(
            f'<g transform="translate({cx} {cy})" fill="none">'
            f'<circle r="{r}" stroke="{color}" stroke-opacity=".12" stroke-width="{width}"/>'
            f'<g transform="rotate(-90)" stroke="{color}" stroke-linecap="round">'
            f'<circle class="{arc}" r="{r}" stroke-opacity=".2" stroke-width="{width * 1.75:.1f}"/>'
            f'<circle class="{arc}" r="{r}" stroke-width="{width}"/></g>'
            f'<g class="{head}"><circle cy="{-r}" r="{width * .34:.1f}" fill="{INK}"/></g></g>')

    def write(self, name):
        # Each sample is visible for 1/N of the loop. Sample 0 also covers the opening sweep.
        motion = f".s{{animation:slot {LOOP}s step-end infinite}}.s0{{animation:hold {INTRO}s step-end,"
        motion += f"slot {LOOP}s {INTRO}s step-end infinite}}.s{STILL}{{opacity:0}}"
        motion += "".join(f".s{i}{{animation-delay:{INTRO + i * LOOP / N:.2f}s}}" for i in range(1, N))
        base = (f".s{{opacity:0}}.s{STILL}{{opacity:1}}@keyframes hold{{0%,100%{{opacity:1}}}}"
                f"@keyframes slot{{0%{{opacity:1}}{100 / N:.2f}%,100%{{opacity:0}}}}@keyframes pulse{{50%{{opacity:.35}}}}"
                f"@media (prefers-reduced-motion:no-preference){{{motion}"
                ".pulse{animation:pulse 2.4s ease-in-out infinite}}")
        out = (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {self.w} {self.h}" '
               f'width="{self.w}" height="{self.h}" role="img" aria-label="{self.label}" '
               f'font-family="{FONT}">\n<style>text{{font-variant-numeric:tabular-nums}}'
               + base + "".join(self.css) + "</style>\n<defs>" + "".join(self.defs) + "</defs>\n"
               + "\n".join(self.body) + "\n</svg>\n")
        (DOCS / name).write_text(out, encoding="utf-8")
        print(f"docs/{name}: {len(out) / 1024:.1f} KB")


def banner():
    s = Svg(1280, 400, "PC Stats Monitor: real-time hardware monitoring for Windows")
    s.defs.append('<clipPath id="f"><rect width="1280" height="400" rx="20"/></clipPath>')
    s.add(f'<g clip-path="url(#f)"><rect width="1280" height="400" fill="{BG}"/>')
    cx, cy = 1010, 200
    # Dial graduations running off the frame, like the face of an instrument
    ticks = "".join(
        f'<line y1="{-186}" y2="{-(200 if i % 5 else 212)}" transform="rotate({i * 6})"/>' for i in range(60))
    s.add(f'<g transform="translate({cx} {cy})" stroke="#34363C" stroke-width="2">{ticks}</g>')
    for r, color, vals, d in ((160, CPU, CPU_LOAD, 0), (134, GPU, GPU_LOAD, .1),
                              (108, MEM, MEM_LOAD, .2), (82, STO, STO_LOAD, .3)):
        s.gauge(cx, cy, r, 14, color, vals, d)
    s.ticker(cx, cy + 10, FPS, 50, weight=700, anchor="middle")
    s.text(cx, cy + 34, "FPS", 15, MUTED, 600, "middle", 3)

    s.text(72, 168, 'PC STATS<tspan font-weight="300" fill="#A3A7AE" dx="18">MONITOR</tspan>', 58, INK, 800, spacing=3)
    s.text(74, 218, "See what your hardware is doing,", 25, "#C5C8CD")
    s.text(74, 252, "on the desktop and in the game.", 25, "#C5C8CD")
    x = 80
    for name, color, w in (("CPU", CPU, 84), ("GPU", GPU, 86), ("Memory", MEM, 118), ("Storage", STO, 0)):
        s.add(f'<circle cx="{x}" cy="312" r="6" fill="{color}"/>')
        s.text(x + 15, 318, name, 18, INK, 600)
        x += w
    s.add("</g>")
    s.write("banner.svg")


def text_width(s, size, weight=400):
    """Rough Inter advance width; good enough to size chips around text."""
    return len(s) * size * (0.6 if weight >= 600 else 0.56)


def chip(svg, right, cy, label, size, letters=()):
    """StatPanelView's hardware chip: boxed white name, then one amber tag per partition."""
    tag_w = [size * 0.9 + 14 for _ in letters]
    extra = (16 + sum(tag_w) + 6 * (len(letters) - 1) + 6) if letters else 0
    w = text_width(label, size, 500) + 26 + extra
    x, h = right - w, size + 14
    svg.add(f'<rect x="{x:.0f}" y="{cy - h / 2:.0f}" width="{w:.0f}" height="{h:.0f}" rx="9" '
            f'fill="#1D1F23" stroke="#2C2E33" stroke-width="2"/>')
    svg.text(round(x + 13), round(cy + size * 0.36), label, size, INK, 500)
    if letters:
        tx = x + 13 + text_width(label, size, 500) + 10
        svg.add(f'<rect x="{tx:.0f}" y="{cy - 8:.0f}" width="2" height="16" fill="#34363C"/>')
        tx += 12
        for letter, lw in zip(letters, tag_w):
            svg.add(f'<rect x="{tx:.0f}" y="{cy - h / 2 + 4:.0f}" width="{lw:.0f}" height="{h - 8:.0f}" rx="6" fill="#2A2410"/>')
            svg.text(round(tx + lw / 2), round(cy + size * 0.36), letter, size, "#E5B84A", 600, "middle")
            tx += lw + 6


def dashboard():
    s = Svg(1200, 800, "The dashboard: live gauges for CPU, GPU, memory and storage as a game starts up")
    s.add(f'<rect x="1" y="1" width="1198" height="798" rx="16" fill="{BG}" stroke="{LINE}" stroke-width="2"/>')
    s.text(40, 62, 'PC STATS<tspan font-weight="300" fill="#8B8F96" dx="12">MONITOR</tspan>', 23, INK, 700, spacing=3)
    # Motherboard chip beside the title, green "Live" status on the right
    w = text_width("Gigabyte B860M EAGLE WIFI6", 15) + 26
    s.add(f'<rect x="352" y="38" width="{w:.0f}" height="32" rx="9" fill="#1A1B1E" stroke="#26272B" stroke-width="2"/>')
    s.text(365, 59, "Gigabyte B860M EAGLE WIFI6", 15, "#9A9DA3")
    s.add(f'<circle class="pulse" cx="1092" cy="54" r="6" fill="{LIVE}"/>')
    s.text(1108, 61, "Live", 18, LIVE, 500)
    s.add(f'<path d="M1 96H1199" stroke="{HAIR}" stroke-width="2"/>')

    ghz = ["791 MHz", "4.4 GHz", "4.8 GHz", "4.7 GHz", "1.9 GHz"]
    cards = [
        ("CPU", "Intel Core Ultra 5 225F", CPU, CPU_LOAD, "LOAD", [
            ("TEMPERATURE", ["53°C", "61°C", "68°C", "67°C", "58°C"]), ("CLOCK", ghz),
            ("POWER DRAW", ["17 W", "58 W", "74 W", "69 W", "27 W"]),
            ("FAN SPEED", ["1865 RPM", "2010 RPM", "2240 RPM", "2230 RPM", "1980 RPM"])]),
        ("GPU", "NVIDIA GeForce RTX 5060", GPU, GPU_LOAD, "LOAD", [
            ("TEMPERATURE", ["46°C", "57°C", "66°C", "67°C", "54°C"]),
            ("POWER DRAW", ["12 W", "104 W", "141 W", "136 W", "38 W"]),
            ("FAN SPEED", ["0 RPM", "1240 RPM", "1610 RPM", "1630 RPM", "1190 RPM"]),
            ("VRAM USED", ["1.4 GB", "4.9 GB", "6.2 GB", "6.2 GB", "5.8 GB"])]),
        ("MEMORY", "System Memory", MEM, MEM_LOAD, "USED", [
            ("TOTAL RAM", ["15.7 GB"] * N), ("USED RAM", ["7.5 GB", "8.9 GB", "9.9 GB", "9.9 GB", "8.6 GB"]),
            ("FREE RAM", ["8.2 GB", "6.8 GB", "5.8 GB", "5.8 GB", "7.1 GB"]),
            ("USAGE", [f"{v}%" for v in MEM_LOAD])]),
        ("STORAGE", "WD Blue SN5100 500 GB", STO, STO_LOAD, "USED", [
            ("TEMPERATURE", ["38°C", "41°C", "42°C", "41°C", "40°C"]), ("USED SPACE", ["332 / 465 GB"] * N),
            ("ACTIVITY", ["0%", "64%", "12%", "6%", "2%"]), ("DRIVE LIFE", ["99%"] * N)]),
    ]
    for i, (name, sub, color, load, caption, rows) in enumerate(cards):
        x, y = 28 + (i % 2) * 582, 124 + (i // 2) * 334
        s.add(f'<rect x="{x}" y="{y}" width="562" height="314" rx="22" fill="{CARD}" stroke="{HAIR}" stroke-width="2"/>')
        s.add(f'<circle cx="{x + 34}" cy="{y + 38}" r="7" fill="{color}"/>')
        s.text(x + 54, y + 45, name, 20, INK, 700, spacing=.5)
        chip(s, x + 532, y + 39, sub, 15, ("C",) if name == "STORAGE" else ())
        gx, gy = x + 126, y + 178
        s.gauge(gx, gy, 82, 12, color, load, i * .1)
        s.ticker(gx, gy + 7, [f"{v}%" for v in load], 38, weight=600, anchor="middle")
        s.text(gx, gy + 30, caption, 14, MUTED, 600, "middle", 1)
        for j, (label, values) in enumerate(rows):
            ry = y + 98 + j * 56
            s.text(x + 246, ry, label, 15, MUTED, 500, spacing=1)
            if len(set(values)) == 1:
                s.text(x + 532, ry, values[0], 20, INK, 600, "end")
            else:
                s.ticker(x + 532, ry, values, 20, weight=600, anchor="end")
            if j < 3:
                s.add(f'<path d="M{x + 246} {ry + 23}H{x + 532}" stroke="{HAIR}" stroke-width="2"/>')
    s.write("dashboard.svg")


def ridge(width, base, amp, seed, waves):
    """Tileable ridgeline: only whole-number wave counts, so both ends meet."""
    rnd = random.Random(seed)
    parts = [(k, rnd.uniform(.4, 1) / (n + 1), rnd.uniform(0, math.tau)) for n, k in enumerate(waves)]
    pts = []
    for px in range(0, width * 2 + 1, 20):
        t = math.tau * px / width
        pts.append(f"{px} {base - amp * sum(a * math.sin(k * t + p) for k, a, p in parts):.0f}")
    return pts


def overlay():
    W, H = 1200, 460
    s = Svg(W, H, "The overlay pinned over a game, showing FPS, CPU, GPU and RAM")
    s.defs.append(f'<clipPath id="f"><rect width="{W}" height="{H}" rx="16"/></clipPath>'
                  '<linearGradient id="sky" x2="0" y2="1"><stop stop-color="#0D1B33"/>'
                  '<stop offset=".7" stop-color="#2C4A6B"/><stop offset="1" stop-color="#C98A5A"/></linearGradient>'
                  '<linearGradient id="beam"><stop stop-color="#FFE7B0" stop-opacity=".75"/>'
                  '<stop offset="1" stop-color="#FFE7B0" stop-opacity="0"/></linearGradient>')
    s.add(f'<g clip-path="url(#f)"><rect width="{W}" height="{H}" fill="url(#sky)"/>')
    s.add('<circle cx="860" cy="262" r="54" fill="#F2C892"/>')
    s.css.append(f"@keyframes pan{{to{{transform:translateX(-{W}px)}}}}@keyframes bob{{50%{{transform:translateY(-3px)}}}}"
                 "@keyframes spin{to{transform:rotate(360deg)}}")
    for color, base, amp, seed, waves, secs in (
            ("#38516E", 290, 46, 3, (2, 5, 9), 90), ("#243A54", 330, 40, 8, (3, 5, 11), 48),
            ("#15263A", 372, 28, 5, (2, 7, 13), 24)):
        k = s.uid("p")
        s.css.append(f"@media (prefers-reduced-motion:no-preference){{.{k}{{animation:pan {secs}s linear infinite}}}}")
        s.add(f'<path class="{k}" fill="{color}" d="M0 {H}L{"L".join(ridge(W, base, amp, seed, waves))}L{W * 2} {H}Z"/>')
    s.add(f'<rect y="404" width="{W}" height="60" fill="#0A131E"/>')
    s.css.append("@media (prefers-reduced-motion:no-preference){.road{animation:pan 3.4s linear infinite}"
                 ".car{animation:bob .5s ease-in-out infinite}.w{animation:spin .6s linear infinite}}")
    dashes = "".join(f'<rect x="{i * 120}" y="431" width="56" height="4" rx="2"/>' for i in range(W * 2 // 120))
    s.add(f'<g class="road" fill="#3B4D61">{dashes}</g>')
    wheel = ('<circle r="17" fill="#05090E"/><circle r="8" fill="#6F8296"/>'
             '<path d="M-8 0H8M0-8V8" stroke="#05090E" stroke-width="3"/>')
    s.add('<g transform="translate(330 408)"><g class="car"><path d="M170-22L520-58V12L170-8Z" fill="url(#beam)"/>'
          '<path d="M0-4V-26Q2-34 14-36L42-40L66-62Q70-66 78-66H116Q124-66 128-60L142-40L164-34Q172-32 172-24V-4Z" fill="#D55181"/>'
          '<path d="M58-41L73-56Q75-58 79-58H92V-41ZM99-58H114Q119-58 121-54L130-41H99Z" fill="#0F2136"/>'
          '<rect x="164" y="-28" width="8" height="9" rx="3" fill="#FFE7B0"/><rect y="-26" width="6" height="9" rx="3" fill="#FF5A4E"/></g>'
          f'<g transform="translate(38 0)"><g class="w">{wheel}</g></g><g transform="translate(134 0)"><g class="w">{wheel}</g></g></g>')

    # Overlay pill: OverlayPill's plate (#E60D0D0F, 15% white border); labels wear the
    # metric color, the value is white and the temperature / used size is a dimmer run
    pw, ph, py = 782, 62, 34
    px = 1168 - pw
    s.add(f'<rect x="{px}" y="{py}" width="{pw}" height="{ph}" rx="31" fill="#0D0D0F" fill-opacity=".9" '
          'stroke="#FFF" stroke-opacity=".15" stroke-width="2"/>')
    ct, gt = (53, 61, 68, 67, 58), (46, 57, 66, 67, 54)
    ram = (7.5, 8.9, 9.9, 9.9, 8.6)
    dim = lambda t: f'<tspan font-size="20" font-weight="500" fill="#9A9DA3" dx="9">{t}</tspan>'
    groups = [
        ("FPS", "#ECEDEF", [str(v) for v in FPS], 0, 52),
        ("CPU", CPU, [f"{a}%{dim(f'{b}°C')}" for a, b in zip(CPU_LOAD, ct)], 140, 52),
        ("GPU", GPU, [f"{a}%{dim(f'{b}°C')}" for a, b in zip(GPU_LOAD, gt)], 336, 54),
        ("RAM", MEM, [f"{b}%{dim(f'{a} GB')}" for a, b in zip(ram, MEM_LOAD)], 534, 54),
    ]
    for label, color, values, dx, lw in groups:
        gx = px + 34 + dx
        if dx:
            s.add(f'<rect x="{gx - 22}" y="{py + 20}" width="2" height="22" fill="#FFF" fill-opacity=".18"/>')
        s.text(gx, py + 38, label, 17, color, 600, spacing=1)
        s.ticker(gx + lw, py + 39, values, 23, fill="#FFF", weight=600)
    s.add("</g>")
    s.write("overlay.svg")


def fps_flow():
    W, H = 1200, 330
    s = Svg(W, H, "How FPS is measured: the game presents frames, Windows traces each one, "
                  "PC Stats Monitor counts them over one second and shows the number")
    s.add(f'<rect x="1" y="1" width="{W - 2}" height="{H - 2}" rx="16" fill="{BG}" stroke="{LINE}" stroke-width="2"/>')
    y = 122
    s.add(f'<path d="M120 {y}H1080" stroke="{LINE}" stroke-width="3"/>')
    # Frames travelling from the game to the counter
    s.css.append("@keyframes fly{0%{transform:translateX(0);opacity:0}4%{opacity:1}96%{opacity:1}"
                 "100%{transform:translateX(760px);opacity:0}}"
                 ".fr{animation:fly 4s linear infinite}@media (prefers-reduced-motion:reduce){.fr{animation:none}}")
    for i in range(16):
        s.add(f'<g transform="translate({0} 0)"><rect class="fr" style="animation-delay:{-i * .25:.2f}s" x="196" y="{y - 13}" '
              f'width="5" height="26" rx="2.5" fill="{GPU}"/></g>')
    # Game window
    s.add(f'<rect x="60" y="{y - 58}" width="156" height="116" rx="14" fill="{CARD}" stroke="{LINE}" stroke-width="2"/>'
          f'<path d="M78 {y + 36}L112 {y - 8}L136 {y + 18}L160 {y - 20}L198 {y + 36}Z" fill="#38516E"/>'
          f'<circle cx="184" cy="{y - 32}" r="9" fill="#F2C892"/>')
    # Windows tracing
    s.add(f'<rect x="412" y="{y - 58}" width="156" height="116" rx="14" fill="{CARD}" stroke="{LINE}" stroke-width="2"/>')
    for k in range(4):
        s.add(f'<rect x="{458 + (k % 2) * 34}" y="{y - 32 + (k // 2) * 34}" width="29" height="29" rx="3" fill="{CPU}"/>')
    # One-second window
    s.add(f'<rect x="764" y="{y - 58}" width="156" height="116" rx="14" fill="{CARD}" stroke="{LINE}" stroke-width="2"/>')
    s.gauge(842, y, 38, 8, MEM, [100, 100, 100, 100, 100])
    s.text(842, y + 8, "1 s", 23, INK, 600, "middle")
    # Overlay readout
    s.add(f'<rect x="1000" y="{y - 31}" width="152" height="62" rx="31" fill="#0D0D0F" stroke="#4A4D54" stroke-width="2"/>')
    s.text(1026, y + 7, "FPS", 17, "#FFF", 500, spacing=1)
    s.ticker(1078, y + 8, FPS, 23, fill="#FFF", weight=600)
    for x, title, l1, l2 in ((138, "Your game", "presents a frame,", "untouched"),
                             (490, "Windows", "logs the present", "as an ETW event"),
                             (842, "PC Stats Monitor", "counts one second", "of those events"),
                             (1076, "The overlay", "shows", "the result")):
        s.text(x, 226, title, 22, INK, 600, "middle")
        s.text(x, 256, l1, 18, "#A3A7AE", anchor="middle")
        s.text(x, 280, l2, 18, "#A3A7AE", anchor="middle")
    s.write("fps-flow.svg")


def download_button():
    s = Svg(300, 60, "Download for Windows")
    s.add(f'<rect width="300" height="60" rx="14" fill="{INK}"/>'
          '<path d="M38 18V36M30 29L38 37L46 29M28 43H48" fill="none" stroke="#0F0F10" stroke-width="3" '
          'stroke-linecap="round" stroke-linejoin="round"/>')
    s.text(166, 37, "Download for Windows", 20, BG, 700, "middle")
    s.write("download.svg")


if __name__ == "__main__":
    for build in (banner, dashboard, overlay, fps_flow, download_button):
        build()
