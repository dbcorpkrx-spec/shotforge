"""Generates src/ShotForge.App/Assets/ShotForge.ico (and a preview PNG). Requires Pillow: pip install pillow.

Each size is drawn from scratch at 8x and then downscaled, instead of shrinking one big picture, so the bracket
thickness can be tuned per size and the 16 px icon stays readable.
"""
from pathlib import Path
from PIL import Image, ImageDraw

SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
SUPER = 8
BLUE_TOP = (0x6A, 0xA6, 0xFF)
BLUE_BOTTOM = (0x2F, 0x6B, 0xE0)


def draw(size: int) -> Image.Image:
    s = size * SUPER
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))

    # Rounded square with a vertical gradient, masked to the rounded shape.
    gradient = Image.new("RGBA", (s, s))
    px = gradient.load()
    for y in range(s):
        t = y / (s - 1)
        color = tuple(round(BLUE_TOP[i] + (BLUE_BOTTOM[i] - BLUE_TOP[i]) * t) for i in range(3)) + (255,)
        for x in range(s):
            px[x, y] = color
    mask = Image.new("L", (s, s), 0)
    margin = round(s * 0.04)
    ImageDraw.Draw(mask).rounded_rectangle((margin, margin, s - 1 - margin, s - 1 - margin), radius=round(s * 0.22), fill=255)
    img.paste(gradient, (0, 0), mask)

    d = ImageDraw.Draw(img)
    white = (255, 255, 255, 255)

    # Capture-frame corner brackets. Thicker (relative) at small sizes so they survive downscaling.
    thickness = max(round(s * (0.115 if size <= 24 else 0.085 if size <= 48 else 0.07)), SUPER)
    lo, hi = round(s * 0.24), round(s * 0.76)
    arm = round(s * (0.20 if size <= 24 else 0.17))
    half = thickness // 2
    for (cx, cy, dx, dy) in ((lo, lo, 1, 1), (hi, lo, -1, 1), (lo, hi, 1, -1), (hi, hi, -1, -1)):
        d.rounded_rectangle((min(cx, cx + dx * arm) - half, cy - half, max(cx, cx + dx * arm) + half, cy + half), radius=half, fill=white)
        d.rounded_rectangle((cx - half, min(cy, cy + dy * arm) - half, cx + half, max(cy, cy + dy * arm) + half), radius=half, fill=white)

    # Center dot: the "shutter". Skipped at 16 px where it would only add noise.
    if size >= 24:
        r = round(s * 0.075)
        c = s // 2
        d.ellipse((c - r, c - r, c + r, c + r), fill=white)

    return img.resize((size, size), Image.LANCZOS)


def main() -> None:
    root = Path(__file__).resolve().parent.parent
    out = root / "src" / "ShotForge.App" / "Assets"
    out.mkdir(parents=True, exist_ok=True)

    frames = [draw(size) for size in SIZES]
    # Pillow writes one ICO entry per requested size, taking the largest frame as the source for all of them,
    # so pass the already-rendered frames via append_images to keep the per-size drawings.
    frames[-1].save(out / "ShotForge.ico", format="ICO", sizes=[(s, s) for s in SIZES], append_images=frames[:-1])

    sheet = Image.new("RGBA", (sum(SIZES) + 12 * len(SIZES), 270), (30, 31, 34, 255))
    x = 6
    for f in frames:
        sheet.paste(f, (x, 6), f)
        x += f.width + 12
    sheet.save(out / "icon-preview.png")
    print("wrote", out / "ShotForge.ico")


if __name__ == "__main__":
    main()
