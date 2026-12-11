"""Draws the 1-Click Gaming Optimizer icon (lightning bolt on a gradient tile) and writes a multi-size .ico."""
import sys
from PIL import Image, ImageDraw, ImageFilter

S = 1024  # master canvas

def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))

def gradient(size):
    # Diagonal 3-stop gradient matching Brush.Hero in Theme.xaml.
    stops = [(0.0, (0x3B, 0xF5, 0xB7)), (0.55, (0x12, 0xB9, 0x8A)), (1.0, (0x2B, 0x7B, 0xFF))]
    img = Image.new("RGB", (size, size))
    px = img.load()
    for y in range(size):
        for x in range(size):
            t = (x + y) / (2 * (size - 1))
            for (t0, c0), (t1, c1) in zip(stops, stops[1:]):
                if t <= t1:
                    px[x, y] = lerp(c0, c1, (t - t0) / (t1 - t0))
                    break
    return img

def master():
    small = gradient(256).resize((S, S), Image.BICUBIC)
    mask = Image.new("L", (S, S), 0)
    margin = int(S * 0.04)
    ImageDraw.Draw(mask).rounded_rectangle([margin, margin, S - margin, S - margin], radius=int(S * 0.23), fill=255)

    tile = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    tile.paste(small, (0, 0), mask)

    # Soft top highlight for depth.
    hl = Image.new("L", (S, S), 0)
    ImageDraw.Draw(hl).ellipse([-S * 0.2, -S * 0.75, S * 1.2, S * 0.42], fill=60)
    hl = Image.composite(hl, Image.new("L", (S, S), 0), mask).filter(ImageFilter.GaussianBlur(S * 0.03))
    tile = Image.alpha_composite(tile, Image.merge("RGBA", (Image.new("L", (S, S), 255),) * 3 + (hl,)))

    # Lightning bolt (same path as the header logo: M13,2 L4,13.5 H11 L10,22 L20,9.5 H13 Z on a 24 grid).
    pts24 = [(13, 2), (4, 13.5), (11, 13.5), (10, 22), (20, 9.5), (13, 9.5)]
    scale = S * 0.66 / 24
    off = (S - 24 * scale) / 2
    pts = [(off + x * scale, off + y * scale) for x, y in pts24]

    shadow = Image.new("L", (S, S), 0)
    ImageDraw.Draw(shadow).polygon([(x, y + S * 0.018) for x, y in pts], fill=110)
    shadow = shadow.filter(ImageFilter.GaussianBlur(S * 0.02))
    tile = Image.alpha_composite(tile, Image.merge("RGBA", (Image.new("L", (S, S), 0),) * 3 + (Image.composite(shadow, Image.new("L", (S, S), 0), mask),)))

    bolt = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(bolt).polygon(pts, fill=(0x06, 0x14, 0x0F, 255))
    return Image.alpha_composite(tile, bolt)

def main(out_ico, out_png):
    m = master()
    sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    frames = [m.resize((s, s), Image.LANCZOS) for s in sizes]
    frames[-1].save(out_ico, format="ICO", sizes=[(s, s) for s in sizes], append_images=frames[:-1])
    # Preview sheet: dark and light backgrounds, several sizes.
    sheet = Image.new("RGBA", (920, 360), (0x0B, 0x0E, 0x13, 255))
    ImageDraw.Draw(sheet).rectangle([0, 180, 920, 360], fill=(0xF3, 0xF4, 0xF6, 255))
    x = 20
    for s in [256, 128, 64, 48, 32, 24, 16]:
        img = m.resize((s, s), Image.LANCZOS)
        show = img if s >= 128 else img
        h = min(s, 150)
        show = img.resize((h, h), Image.LANCZOS) if s > 150 else img
        sheet.alpha_composite(show, (x, 15 + (150 - h) // 2))
        sheet.alpha_composite(show, (x, 195 + (150 - h) // 2))
        x += h + 30
    sheet.save(out_png)

main(sys.argv[1], sys.argv[2])
