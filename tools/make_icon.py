"""Erzeugt Assets/app.ico (16–256 px) und docs/img/logo.svg aus derselben Logo-Geometrie.

Aufruf (Python 3 + Pillow):  python tools/make_icon.py
Die Geometrie entspricht dem XAML-Logo in src/E46.App/Assets/Brand.axaml (ViewBox 64 x 64).
"""
import math
import os
from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ICO = os.path.join(ROOT, "src", "E46.App", "Assets", "app.ico")
PNG = os.path.join(ROOT, "docs", "img", "logo-256.png")
SVG = os.path.join(ROOT, "docs", "img", "logo.svg")

NAVY_TOP = (16, 30, 66)
NAVY_BOTTOM = (4, 7, 15)
CYAN = (34, 211, 238)
BLUE = (59, 130, 246)
WHITE = (255, 255, 255)

BOLT = [(37, 6), (17, 37), (29.5, 37), (23, 59), (47, 27), (34.5, 27), (42, 6)]
GAUGE_CENTER = (32, 35)
GAUGE_RADIUS = 21
GAUGE_STROKE = 4.5


def lerp(a, b, t):
    return tuple(int(round(a[i] + (b[i] - a[i]) * t)) for i in range(len(a)))


def render(size: int) -> Image.Image:
    s = 8  # Supersampling
    n = size * s
    k = n / 64.0
    img = Image.new("RGBA", (n, n), (0, 0, 0, 0))

    # Hintergrund: abgerundetes Quadrat mit Verlauf
    grad = Image.new("RGBA", (n, n))
    gd = ImageDraw.Draw(grad)
    for y in range(n):
        gd.line([(0, y), (n, y)], fill=lerp(NAVY_TOP, NAVY_BOTTOM, y / n) + (255,))
    mask = Image.new("L", (n, n), 0)
    ImageDraw.Draw(mask).rounded_rectangle([1.5 * k, 1.5 * k, 62.5 * k, 62.5 * k], radius=14 * k, fill=255)
    img.paste(grad, (0, 0), mask)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle([1.5 * k, 1.5 * k, 62.5 * k, 62.5 * k], radius=14 * k, outline=(37, 99, 235, 150), width=max(1, int(1.4 * k)))

    # Tacho-Bogen (270°, Lücke unten) mit Verlauf Cyan -> Blau
    cx, cy, r = GAUGE_CENTER[0] * k, GAUGE_CENTER[1] * k, GAUGE_RADIUS * k
    w = GAUGE_STROKE * k
    steps = 180
    for i in range(steps):
        t0 = i / steps
        a0 = math.radians(135 + 270 * t0)
        a1 = math.radians(135 + 270 * (i + 1.2) / steps)
        col = lerp(CYAN, BLUE, t0) + (255,)
        p0 = (cx + r * math.cos(a0), cy + r * math.sin(a0))
        p1 = (cx + r * math.cos(a1), cy + r * math.sin(a1))
        d.line([p0, p1], fill=col, width=int(w))
    for a in (135, 405):  # runde Enden
        rad = math.radians(a)
        px, py = cx + r * math.cos(rad), cy + r * math.sin(rad)
        col = CYAN if a == 135 else BLUE
        d.ellipse([px - w / 2, py - w / 2, px + w / 2, py + w / 2], fill=col + (255,))
    # Skalenstriche
    for i in range(7):
        a = math.radians(135 + 270 * i / 6)
        r0, r1 = (GAUGE_RADIUS - 6.5) * k, (GAUGE_RADIUS - 4) * k
        d.line([(cx + r0 * math.cos(a), cy + r0 * math.sin(a)), (cx + r1 * math.cos(a), cy + r1 * math.sin(a))],
               fill=(147, 197, 253, 200), width=max(1, int(1.6 * k)))

    # Blitz mit Leuchten
    glow = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    ImageDraw.Draw(glow).polygon([(x * k, y * k) for x, y in BOLT], fill=CYAN + (230,))
    glow = glow.filter(ImageFilter.GaussianBlur(3.2 * k))
    img.alpha_composite(glow)
    d = ImageDraw.Draw(img)
    d.polygon([(x * k, y * k) for x, y in BOLT], fill=WHITE + (255,))
    # Kante in Cyan
    pts = [(x * k, y * k) for x, y in BOLT] + [(BOLT[0][0] * k, BOLT[0][1] * k)]
    d.line(pts, fill=(165, 243, 252, 255), width=max(1, int(0.9 * k)), joint="curve")

    return img.resize((size, size), Image.LANCZOS)


def write_svg():
    def pt(a):
        rad = math.radians(a)
        return GAUGE_CENTER[0] + GAUGE_RADIUS * math.cos(rad), GAUGE_CENTER[1] + GAUGE_RADIUS * math.sin(rad)

    (x0, y0), (x1, y1) = pt(135), pt(45)
    bolt = " ".join(f"{x:g},{y:g}" for x, y in BOLT)
    ticks = []
    for i in range(7):
        a = math.radians(135 + 270 * i / 6)
        r0, r1 = GAUGE_RADIUS - 6.5, GAUGE_RADIUS - 4
        ticks.append(
            f'<line x1="{GAUGE_CENTER[0] + r0 * math.cos(a):.2f}" y1="{GAUGE_CENTER[1] + r0 * math.sin(a):.2f}" '
            f'x2="{GAUGE_CENTER[0] + r1 * math.cos(a):.2f}" y2="{GAUGE_CENTER[1] + r1 * math.sin(a):.2f}"/>')
    svg = f'''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64" width="256" height="256">
  <title>Fluxbolt</title>
  <defs>
    <linearGradient id="bg" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="#101E42"/><stop offset="1" stop-color="#04070F"/>
    </linearGradient>
    <linearGradient id="arc" x1="0" y1="0" x2="1" y2="0">
      <stop offset="0" stop-color="#22D3EE"/><stop offset="1" stop-color="#3B82F6"/>
    </linearGradient>
    <filter id="glow" x="-50%" y="-50%" width="200%" height="200%">
      <feGaussianBlur stdDeviation="2.4"/>
    </filter>
  </defs>
  <rect x="1.5" y="1.5" width="61" height="61" rx="14" fill="url(#bg)" stroke="#2563EB" stroke-opacity="0.6" stroke-width="1.4"/>
  <path d="M{x0:.2f},{y0:.2f} A{GAUGE_RADIUS},{GAUGE_RADIUS} 0 1 1 {x1:.2f},{y1:.2f}" fill="none" stroke="url(#arc)" stroke-width="{GAUGE_STROKE}" stroke-linecap="round"/>
  <g stroke="#93C5FD" stroke-opacity="0.8" stroke-width="1.6" stroke-linecap="round">{''.join(ticks)}</g>
  <polygon points="{bolt}" fill="#22D3EE" opacity="0.9" filter="url(#glow)"/>
  <polygon points="{bolt}" fill="#FFFFFF" stroke="#A5F3FC" stroke-width="0.9" stroke-linejoin="round"/>
</svg>
'''
    os.makedirs(os.path.dirname(SVG), exist_ok=True)
    with open(SVG, "w", encoding="utf-8") as f:
        f.write(svg)


def main():
    sizes = [16, 24, 32, 48, 64, 128, 256]
    images = [render(sz) for sz in sizes]
    images[-1].save(PNG)
    images[-1].save(ICO, format="ICO", sizes=[(sz, sz) for sz in sizes], append_images=images[:-1])
    write_svg()
    print("geschrieben:", ICO, PNG, SVG)


if __name__ == "__main__":
    main()
