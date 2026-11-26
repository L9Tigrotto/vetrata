"""Write the rounded border 9-patches the native Clean Home draws focus rings and card edges with.

Tizen 6.0 (API 8) BorderVisual ignores View.CornerRadius and draws square corners, so
UiKit.MakeBorderOverlay uses these white .9.png files instead (alpha comes from the view's Opacity).
Run from the repo root: python tools/make-border-9patch.py
"""
from pathlib import Path

from PIL import Image, ImageDraw

OUT = Path("apps/CleanHomeNative/src/CleanHome.Tizen/res/ui")
SIZES = [(4, 18), (1, 18), (1, 32)]  # (border px, corner radius px), as used by UiKit callers
SS = 8  # supersampling for an antialiased arc


def make(border: int, radius: int) -> Image.Image:
    side = 2 * radius + 1  # corners stay fixed, the middle pixel stretches
    big = Image.new("RGBA", (side * SS, side * SS), (255, 255, 255, 0))
    ImageDraw.Draw(big).rounded_rectangle(
        (0, 0, side * SS - 1, side * SS - 1), radius=radius * SS, outline=(255, 255, 255, 255), width=border * SS)
    content = big.resize((side, side), Image.BOX)
    img = Image.new("RGBA", (side + 2, side + 2), (0, 0, 0, 0))
    img.paste(content, (1, 1))
    img.putpixel((1 + radius, 0), (0, 0, 0, 255))  # horizontal stretch marker
    img.putpixel((0, 1 + radius), (0, 0, 0, 255))  # vertical stretch marker
    return img


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    for border, radius in SIZES:
        img = make(border, radius)
        # Self-check: edge midpoints opaque, centre transparent, markers only on the middle pixel.
        mid = 1 + radius
        assert img.getpixel((mid, 1))[3] > 200 and img.getpixel((1, mid))[3] > 200
        assert img.getpixel((mid, mid))[3] == 0
        assert img.getpixel((1, 0))[3] == 0 and img.getpixel((0, 1))[3] == 0
        path = OUT / f"border-{border}-r{radius}.9.png"
        img.save(path)
        print(path)
