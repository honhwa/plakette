# SPDX-License-Identifier: MIT
# Zeichnet das Plakette-Symbol: abgerundetes Quadrat mit Verlauf (Petrol nach Grün), darauf ein weißes Etikett mit
# Lochung und Barcode-Strichen. Ergebnis: src/Plakette/Assets/plakette.png (256 px) und plakette.ico (16 bis 256 px),
# dazu dasselbe Motiv als Vektorgrafik docs/assets/logo.svg (README, Banner).
#
# Aufruf (aus dem Repo-Ordner): python tools/make-icon.py   (nur das SVG: python tools/make-icon.py --nur-svg)
# Braucht Pillow. Gezeichnet wird in 1024 px und verkleinert, damit die Kanten weich werden.
import os
import sys

from PIL import Image, ImageDraw, ImageFilter

SIZE = 1024
TOP_LEFT = (14, 124, 134)       # Petrol
BOTTOM_RIGHT = (47, 163, 107)   # Grün
INK = (12, 59, 66)              # Striche: dunkles Petrol
WHITE = (255, 255, 255)


def lerp(a, b, t):
    return tuple(round(x + (y - x) * t) for x, y in zip(a, b))


def gradient(size):
    """Diagonaler Verlauf von oben links nach unten rechts."""
    img = Image.new('RGBA', (size, size))
    px = img.load()
    for y in range(size):
        for x in range(size):
            t = (x + y) / (2 * (size - 1))
            px[x, y] = lerp(TOP_LEFT, BOTTOM_RIGHT, t) + (255,)
    return img


def rounded_mask(size, box, radius):
    mask = Image.new('L', (size, size), 0)
    ImageDraw.Draw(mask).rounded_rectangle(box, radius=radius, fill=255)
    return mask


def draw_icon():
    canvas = Image.new('RGBA', (SIZE, SIZE), (0, 0, 0, 0))
    margin = 40
    tile = (margin, margin, SIZE - margin, SIZE - margin)
    canvas.paste(gradient(SIZE), (0, 0), rounded_mask(SIZE, tile, 220))

    # Etikett: Querformat, leicht nach oben versetzt, mit weichem Schatten
    label = (176, 268, 848, 756)
    shadow = Image.new('RGBA', (SIZE, SIZE), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle((label[0] + 10, label[1] + 24, label[2] + 10, label[3] + 24), radius=64, fill=(0, 40, 40, 90))
    canvas = Image.alpha_composite(canvas, shadow.filter(ImageFilter.GaussianBlur(22)))

    layer = Image.new('RGBA', (SIZE, SIZE), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    d.rounded_rectangle(label, radius=64, fill=WHITE + (255,))
    # Lochung links (zeigt den Verlauf dahinter)
    hole_center = (label[0] + 92, (label[1] + label[3]) // 2)
    hole_r = 34

    # Barcode-Striche: feste Folge schmaler und breiter Balken
    widths = [3, 1, 2, 1, 3, 2, 1, 1, 3, 1, 2, 3, 1, 2, 1, 3, 1]
    gaps = [1, 2, 1, 1, 2, 1, 2, 1, 1, 2, 1, 1, 2, 1, 2, 1]
    start, end = label[0] + 180, label[2] - 70
    unit = (end - start) // (sum(widths) + sum(gaps))
    x = start + ((end - start) - unit * (sum(widths) + sum(gaps))) // 2
    first = x
    top, bottom = label[1] + 92, label[3] - 132
    for i, w in enumerate(widths):
        d.rectangle((x, top, x + w * unit - 1, bottom), fill=INK + (255,))
        x += w * unit
        if i < len(gaps):
            x += gaps[i] * unit
    # Klarschrift-Zeile als drei kurze Balken
    line_y = bottom + 34
    span = x - first
    seg = span // 3
    for k in range(3):
        sx = first + k * seg + 12
        d.rounded_rectangle((sx, line_y, sx + seg - 36, line_y + 22), radius=11, fill=INK + (200,))

    canvas = Image.alpha_composite(canvas, layer)
    # Lochung ausstanzen: Verlauf wieder sichtbar machen
    hole = Image.new('L', (SIZE, SIZE), 0)
    ImageDraw.Draw(hole).ellipse((hole_center[0] - hole_r, hole_center[1] - hole_r, hole_center[0] + hole_r, hole_center[1] + hole_r), fill=255)
    canvas.paste(gradient(SIZE), (0, 0), hole)
    return canvas


def svg_icon():
    """Dasselbe Motiv als SVG (viewBox 32 × 32): gleiche Maße wie draw_icon, umgerechnet aus dem 1024er Raster."""
    def f(v):
        return f'{v * 32 / SIZE:.3f}'.rstrip('0').rstrip('.')

    def hexcolor(c):
        return '#%02x%02x%02x' % c

    label = (176, 268, 848, 756)
    hole = (label[0] + 92, (label[1] + label[3]) // 2, 34)
    widths = [3, 1, 2, 1, 3, 2, 1, 1, 3, 1, 2, 3, 1, 2, 1, 3, 1]
    gaps = [1, 2, 1, 1, 2, 1, 2, 1, 1, 2, 1, 1, 2, 1, 2, 1]
    start, end = label[0] + 180, label[2] - 70
    unit = (end - start) // (sum(widths) + sum(gaps))
    x = start + ((end - start) - unit * (sum(widths) + sum(gaps))) // 2
    first = x
    top, bottom = label[1] + 92, label[3] - 132
    bars = []
    for i, w in enumerate(widths):
        bars.append(f'<rect x="{f(x)}" y="{f(top)}" width="{f(w * unit)}" height="{f(bottom - top)}"/>')
        x += w * unit
        if i < len(gaps):
            x += gaps[i] * unit
    seg = (x - first) // 3
    text = [f'<rect x="{f(first + k * seg + 12)}" y="{f(bottom + 34)}" width="{f(seg - 36)}" height="{f(22)}" rx="{f(11)}"/>'
            for k in range(3)]
    w, h = label[2] - label[0], label[3] - label[1]
    return (
        '<svg xmlns="http://www.w3.org/2000/svg" width="128" height="128" viewBox="0 0 32 32">'
        '<defs><linearGradient id="g" gradientUnits="userSpaceOnUse" x1="1.25" y1="1.25" x2="30.75" y2="30.75">'
        f'<stop offset="0" stop-color="{hexcolor(TOP_LEFT)}"/><stop offset="1" stop-color="{hexcolor(BOTTOM_RIGHT)}"/>'
        '</linearGradient></defs>'
        f'<rect x="{f(40)}" y="{f(40)}" width="{f(SIZE - 80)}" height="{f(SIZE - 80)}" rx="{f(220)}" fill="url(#g)"/>'
        f'<rect x="{f(label[0] + 10)}" y="{f(label[1] + 24)}" width="{f(w)}" height="{f(h)}" rx="{f(64)}" fill="#002828" fill-opacity="0.22"/>'
        f'<rect x="{f(label[0])}" y="{f(label[1])}" width="{f(w)}" height="{f(h)}" rx="{f(64)}" fill="#fff"/>'
        f'<circle cx="{f(hole[0])}" cy="{f(hole[1])}" r="{f(hole[2])}" fill="url(#g)"/>'
        f'<g fill="{hexcolor(INK)}">' + ''.join(bars) + '</g>'
        f'<g fill="{hexcolor(INK)}" fill-opacity="0.78">' + ''.join(text) + '</g>'
        '</svg>\n'
    )


def write_svg(root):
    target = os.path.join(root, 'docs', 'assets', 'logo.svg')
    os.makedirs(os.path.dirname(target), exist_ok=True)
    with open(target, 'w', encoding='utf-8', newline='\n') as out:
        out.write(svg_icon())
    print('logo.svg ->', target)


def main():
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    write_svg(root)
    if '--nur-svg' in sys.argv[1:]:
        return 0
    assets = os.path.join(root, 'src', 'Plakette', 'Assets')
    os.makedirs(assets, exist_ok=True)
    icon = draw_icon()
    png = icon.resize((256, 256), Image.LANCZOS)
    png.save(os.path.join(assets, 'plakette.png'), optimize=True)
    sizes = [16, 24, 32, 48, 64, 128, 256]
    icon.resize((256, 256), Image.LANCZOS).save(os.path.join(assets, 'plakette.ico'), sizes=[(s, s) for s in sizes])
    print('plakette.png, plakette.ico ->', assets)
    return 0


if __name__ == '__main__':
    sys.exit(main())
