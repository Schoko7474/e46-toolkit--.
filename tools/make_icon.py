"""Erzeugt das TrackCore-Logo aus einer einzigen Vorlage:

  src/TrackCore.App/Assets/Brand.axaml   Vektorgrafik für die App
  src/TrackCore.App/Assets/app.ico       Windows-Symbol, 16 bis 256 px
  docs/img/logo.svg, logo-512.png  Dokumentation

Aufruf:  pip install pillow resvg-py  und dann  python tools/make_icon.py

Das Zeichen ist ein Sechskant mit Tacho-Ring und Blitz, Zeichenfläche 256 x 256. Kleine Größen bekommen eine eigene,
vereinfachte Zeichnung: Skalenstriche und Fasen würden dort nur verwaschen.
"""
import io
import math
import os

import resvg_py
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "src", "TrackCore.App", "Assets")
DOCS = os.path.join(ROOT, "docs", "img")
C = 128.0

CYAN = "#22E0FF"
ICE = "#C9F9FF"
RED = "#FF3B5C"


def fmt(v):
    return f"{v:.2f}".rstrip("0").rstrip(".")


def polar(r, degrees):
    a = math.radians(degrees)
    return C + r * math.cos(a), C + r * math.sin(a)


def poly(points):
    return "M" + " L".join(f"{fmt(x)},{fmt(y)}" for x, y in points) + " Z"


def hexagon(r, corner):
    """Sechseck mit Spitze oben und abgerundeten Ecken (corner = Abstand der Rundung von der Ecke)."""
    pts = [polar(r, -90 + 60 * i) for i in range(6)]
    path = ""
    for i, (x, y) in enumerate(pts):
        (px, py), (nx, ny) = pts[i - 1], pts[(i + 1) % 6]
        t = corner / r  # Kantenlänge = Radius
        a = (x + (px - x) * t, y + (py - y) * t)
        b = (x + (nx - x) * t, y + (ny - y) * t)
        path += f"{'M' if i == 0 else 'L'}{fmt(a[0])},{fmt(a[1])} Q{fmt(x)},{fmt(y)} {fmt(b[0])},{fmt(b[1])} "
    return path + "Z"


def arc(r, a0, a1):
    (x0, y0), (x1, y1) = polar(r, a0), polar(r, a1)
    return f"M{fmt(x0)},{fmt(y0)} A{fmt(r)},{fmt(r)} 0 {1 if a1 - a0 > 180 else 0} 1 {fmt(x1)},{fmt(y1)}"


def circle(r):
    return f"M{fmt(C - r)},{fmt(C)} A{fmt(r)},{fmt(r)} 0 1 1 {fmt(C + r)},{fmt(C)} A{fmt(r)},{fmt(r)} 0 1 1 {fmt(C - r)},{fmt(C)} Z"


def ticks(r0, r1, angles):
    out = []
    for a in angles:
        (x0, y0), (x1, y1) = polar(r0, a), polar(r1, a)
        out.append(f"M{fmt(x0)},{fmt(y0)} L{fmt(x1)},{fmt(y1)}")
    return " ".join(out)


def shape(path, fill=None, stroke=None, width=0.0, cap="Flat", join="Miter"):
    """fill/stroke: Farbe "#RRGGBB" oder "#AARRGGBB", oder (Winkel "v"/"h"/"d", [(Position, Farbe), …])."""
    return dict(path=path, fill=fill, stroke=stroke, width=width, cap=cap, join=join)


# Blitz: Spitze oben rechts, Spitze unten links, zwei Schultern in der Mitte.
def bolt(wide):
    top, bottom = (186, 20), (70, 236)
    a, right = (143 + wide * 0.45, 108), (185 + wide, 111)
    b, left = (2 * C - a[0], 2 * C - a[1]), (2 * C - right[0], 2 * C - right[1])
    return [top, a, right, bottom, b, left]


def bolt_shapes(wide, gap, glow, edge, facets):
    p = bolt(wide)
    top, a, right, bottom, b, left = p
    path = poly(p)
    out = [shape(path, stroke="#060B12", width=gap, join="Round")]
    # Leuchten aus übereinanderliegenden Konturen: gleiches Bild in App, SVG und Icon, ohne Weichzeichner.
    for width, alpha in glow:
        out.append(shape(path, stroke=f"#{alpha:02X}22D8FF", width=width, join="Round"))
    out.append(shape(path, fill=("v", [(0, "#8DF6FF"), (0.5, "#25D3FF"), (1, "#16A6F5")])))
    if facets:
        # Gefaltetes Blech: ein Grat läuft von Spitze zu Spitze und knickt an den Schultern zweimal ab.
        fold1 = (C - 9, C - 6)
        fold2 = (C + 9, C + 6)
        out.append(shape(poly([top, a, fold1]), fill=("v", [(0, "#36BDF8"), (1, "#1470D6")])))
        out.append(shape(poly([a, right, fold2, fold1]), fill=("h", [(0, "#35D6FF"), (1, "#7BEFFF")])))
        out.append(shape(poly([left, fold1, fold2, b]), fill=("h", [(0, "#1583E0"), (1, "#0B4DB0")])))
        out.append(shape(poly([right, bottom, fold2]), fill=("v", [(0, "#1A8AE8"), (1, "#0C56BE")])))
    out.append(shape(path, stroke=ICE, width=edge, join="Miter"))
    return out


def full():
    """Ab 96 px: alle Einzelheiten."""
    major = [135 + 270 * i / 6 for i in range(7)]
    minor = [135 + 270 * i / 24 for i in range(25) if i % 4]
    return [
        # Rahmen: Außenkante, Fläche, Fase, Innenkante
        shape(hexagon(126, 20), fill=("v", [(0, "#8896A3"), (0.45, "#55626E"), (1, "#36414B")])),
        shape(hexagon(122.5, 19), fill=("v", [(0, "#4C5863"), (0.5, "#303A44"), (1, "#171E25")])),
        shape(hexagon(109, 15), fill=("v", [(0, "#10161C"), (0.5, "#2A343D"), (1, "#6B7884")])),
        shape(hexagon(106, 14), fill=("v", [(0, "#0B1118"), (1, "#141C25")])),
        # Tacho: Metallring, Zifferblatt
        shape(circle(89), fill=("v", [(0, "#93A1AE"), (0.5, "#4A5661"), (1, "#28313A")])),
        shape(circle(84), fill=("v", [(0, "#151D26"), (1, "#3A4651")])),
        shape(circle(81), fill=("v", [(0, "#0A1017"), (1, "#111A24")])),
        # Skala: Cyan, die letzten 45° rot
        shape(arc(74, 135, 352), stroke=("h", [(0, "#0FA9E6"), (1, CYAN)]), width=4.2),
        shape(arc(74, 357, 405), stroke=RED, width=4.2),
        shape(ticks(64, 70.5, [a for a in minor if a < 355]), stroke="#8022E0FF", width=2),
        shape(ticks(64, 70.5, [a for a in minor if a > 355]), stroke="#A0FF3B5C", width=2),
        shape(ticks(59, 77, major), stroke="#E4EDF5", width=4.4),
        *bolt_shapes(5, 18, [(w, 0x0E + (26 - w)) for w in range(26, 4, -2)], 2.4, True),
    ]


def medium():
    """Kopfzeile und 32 bis 64 px: weniger, dafür kräftigere Teile."""
    return [
        shape(hexagon(126, 20), fill=("v", [(0, "#93A1AE"), (0.5, "#4F5C68"), (1, "#28313A")])),
        shape(hexagon(108, 15), fill=("v", [(0, "#0A1017"), (1, "#131C26")])),
        shape(arc(78, 135, 350), stroke=("h", [(0, "#0FA9E6"), (1, CYAN)]), width=13),
        shape(arc(78, 359, 405), stroke=RED, width=13),
        *bolt_shapes(13, 26, [(26, 0x18), (21, 0x20), (16, 0x30), (11, 0x48)], 4, True),
    ]


def small():
    """16 bis 24 px: nur Sechskant und Blitz."""
    return [
        shape(hexagon(127, 18), fill=("v", [(0, "#8794A1"), (1, "#3C4752")])),
        shape(hexagon(104, 12), fill="#0A1118"),
        *bolt_shapes(26, 26, [], 7, False),
    ]


# ------------------------------------------------------------------ Ausgabe

def split(color):
    """„#AARRGGBB“ -> („#RRGGBB“, Deckkraft)."""
    return ("#" + color[3:], int(color[1:3], 16) / 255) if len(color) == 9 else (color, 1.0)


DIRECTION = {"v": (0, 0, 0, 1), "h": (0, 0, 1, 0), "d": (0, 0, 1, 1)}


def to_svg(shapes, size=256):
    defs, body = [], []

    def paint(kind, value):
        if value is None:
            return f' {kind}="none"'
        if isinstance(value, str):
            color, alpha = split(value)
            return f' {kind}="{color}"' + (f' {kind}-opacity="{alpha:.3g}"' if alpha < 1 else "")
        x1, y1, x2, y2 = DIRECTION[value[0]]
        name = f"g{len(defs)}"
        stops = "".join(f'<stop offset="{fmt(o)}" stop-color="{c}"/>' for o, c in value[1])
        defs.append(f'<linearGradient id="{name}" x1="{x1}" y1="{y1}" x2="{x2}" y2="{y2}">{stops}</linearGradient>')
        return f' {kind}="url(#{name})"'

    for s in shapes:
        line = f'<path d="{s["path"]}"{paint("fill", s["fill"])}'
        if s["stroke"]:
            line += paint("stroke", s["stroke"]) + f' stroke-width="{fmt(s["width"])}"'
            line += f' stroke-linejoin="{s["join"].lower()}" stroke-miterlimit="10"'
        body.append(line + "/>")
    newline = "\n  "
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="{size}" height="{size}">\n'
            f'  <title>TrackCore</title>\n  <defs>\n    {(newline + "  ").join(defs)}\n  </defs>\n  {newline.join(body)}\n</svg>\n')


def to_axaml(shapes):
    def brush(value, tag, indent):
        x1, y1, x2, y2 = (f"{v * 100}%" for v in DIRECTION[value[0]])
        stops = "".join(f'\n{indent}        <GradientStop Offset="{fmt(o)}" Color="{c}" />' for o, c in value[1])
        return (f'\n{indent}<{tag}>\n{indent}    <LinearGradientBrush StartPoint="{x1},{y1}" EndPoint="{x2},{y2}">{stops}'
                f'\n{indent}    </LinearGradientBrush>\n{indent}</{tag}>')

    out = []
    pad = " " * 16
    for s in shapes:
        attributes, children = "", ""
        if isinstance(s["fill"], str):
            attributes = f' Brush="{s["fill"]}"'
        elif s["fill"]:
            children += brush(s["fill"], "GeometryDrawing.Brush", pad + "    ")
        if s["stroke"]:
            pen = f'Thickness="{fmt(s["width"])}" LineJoin="{s["join"]}"'
            if isinstance(s["stroke"], str):
                inner = f'<Pen Brush="{s["stroke"]}" {pen} />'
            else:
                inner = f'<Pen {pen}>{brush(s["stroke"], "Pen.Brush", pad + "            ")}\n{pad}        </Pen>'
            children += f'\n{pad}    <GeometryDrawing.Pen>\n{pad}        {inner}\n{pad}    </GeometryDrawing.Pen>'
        head = f'{pad}<GeometryDrawing Geometry="{s["path"]}"{attributes}'
        out.append(f"{head}>{children}\n{pad}</GeometryDrawing>" if children else f"{head} />")
    drawings = "\n".join(out)
    return f'''<ResourceDictionary xmlns="https://github.com/avaloniaui"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <!--
        TrackCore-Logo: Sechskant mit Tacho-Ring und Blitz. Erzeugt von tools/make_icon.py, dort ändern:
        Aus derselben Vorlage entstehen app.ico und docs/img/logo.svg.
    -->
    <DrawingImage x:Key="Brand.Logo">
        <DrawingImage.Drawing>
            <DrawingGroup>
{drawings}
            </DrawingGroup>
        </DrawingImage.Drawing>
    </DrawingImage>

    <LinearGradientBrush x:Key="Brand.WordBrush" StartPoint="0%,0%" EndPoint="100%,0%">
        <GradientStop Offset="0" Color="{CYAN}" />
        <GradientStop Offset="1" Color="#38A8FF" />
    </LinearGradientBrush>
</ResourceDictionary>
'''


def render(shapes, size):
    """Zeichnet vierfach vergrößert und verkleinert dann: schärfere Kanten als direkt in Zielgröße."""
    png = bytes(resvg_py.svg_to_bytes(svg_string=to_svg(shapes, size * 4)))
    return Image.open(io.BytesIO(png)).convert("RGBA").resize((size, size), Image.LANCZOS)


def level(size):
    return small() if size <= 24 else medium() if size <= 64 else full()


def write(path, text):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


def main():
    write(os.path.join(ASSETS, "Brand.axaml"), to_axaml(medium()))
    write(os.path.join(DOCS, "logo.svg"), to_svg(full()))
    render(full(), 512).save(os.path.join(DOCS, "logo-512.png"), optimize=True)
    sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    images = [render(level(s), s) for s in sizes]
    images[-1].save(os.path.join(ASSETS, "app.ico"), format="ICO", sizes=[(s, s) for s in sizes], append_images=images[:-1])
    print("geschrieben:", ", ".join(f"{s}px" for s in sizes), "+ Brand.axaml, logo.svg, logo-512.png")


if __name__ == "__main__":
    main()
