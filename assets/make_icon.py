"""Generate the CodeBridge app/tray icon and guide artwork."""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
ASSETS = ROOT / "assets"
DOCS = ROOT / "docs"
ASSETS.mkdir(exist_ok=True)
DOCS.mkdir(exist_ok=True)


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def gradient(size, top, bottom):
    img = Image.new("RGB", (size, size))
    px = img.load()
    for y in range(size):
        row = lerp(top, bottom, y / max(1, size - 1))
        for x in range(size):
            # gentle horizontal shift makes the surface feel less flat
            t = x / max(1, size - 1)
            px[x, y] = lerp(row, lerp(top, bottom, min(1, y / max(1, size - 1) + 0.06)), t)
    return img


def draw_icon(size=1024):
    # Diagonal blue gradient on a rounded square.
    bg = gradient(size, (59, 130, 246), (29, 78, 216))
    bg = bg.convert("RGBA")
    highlight = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    hd = ImageDraw.Draw(highlight)
    hd.ellipse((-size * 0.28, -size * 0.55, size * 0.8, size * 0.55), fill=(255, 255, 255, 30))
    highlight = highlight.filter(ImageFilter.GaussianBlur(size * 0.05))
    bg.alpha_composite(highlight)

    # Rounded mask.
    mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, size - 1, size - 1), radius=int(size * 0.23), fill=255)
    icon = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    icon.paste(bg, (0, 0), mask)

    shadow = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    sd = ImageDraw.Draw(shadow)
    # Speech bubble with tail.
    bx0, by0, bx1, by1 = size * 0.19, size * 0.21, size * 0.81, size * 0.69
    radius = size * 0.14
    sd.rounded_rectangle((bx0, by0 + size * 0.025, bx1, by1 + size * 0.025), radius=radius, fill=(7, 25, 74, 95))
    sd.polygon(
        [
            (size * 0.31, size * 0.64),
            (size * 0.29, size * 0.84),
            (size * 0.49, size * 0.67),
        ],
        fill=(7, 25, 74, 95),
    )
    shadow = shadow.filter(ImageFilter.GaussianBlur(size * 0.035))
    icon.alpha_composite(shadow)

    bubble = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    bd = ImageDraw.Draw(bubble)
    bd.rounded_rectangle((bx0, by0, bx1, by1), radius=radius, fill=(255, 255, 255, 255))
    bd.polygon(
        [
            (size * 0.31, by1 - size * 0.045),
            (size * 0.285, size * 0.83),
            (size * 0.49, by1 - size * 0.035),
        ],
        fill=(255, 255, 255, 255),
    )
    # Check mark inside the bubble.
    check = [
        (size * 0.355, size * 0.47),
        (size * 0.455, size * 0.565),
        (size * 0.66, size * 0.345),
    ]
    width = int(size * 0.075)
    bd.line(check, fill=(22, 163, 74, 255), width=width, joint="curve")
    for x, y in (check[0], check[1], check[2]):
        r = width / 2
        bd.ellipse((x - r, y - r, x + r, y + r), fill=(22, 163, 74, 255))
    icon.alpha_composite(bubble)

    # Small notification dot: "a code just arrived".
    dot = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    dd = ImageDraw.Draw(dot)
    cx, cy, cr = size * 0.805, size * 0.205, size * 0.085
    dd.ellipse((cx - cr - size * 0.022, cy - cr - size * 0.022, cx + cr + size * 0.022, cy + cr + size * 0.022),
               fill=(255, 255, 255, 255))
    dd.ellipse((cx - cr, cy - cr, cx + cr, cy + cr), fill=(250, 204, 21, 255))
    icon.alpha_composite(dot)
    return icon


icon = draw_icon(1024)
icon.resize((512, 512), Image.LANCZOS).save(ASSETS / "app-icon-512.png")
icon.resize((256, 256), Image.LANCZOS).save(DOCS / "app-icon.png")
# Preserve crisp small sizes; ICO embeds separately resized copies.
sizes = [(256, 256), (128, 128), (64, 64), (48, 48), (32, 32), (24, 24), (16, 16)]
icon.resize((256, 256), Image.LANCZOS).save(ASSETS / "app.ico", format="ICO", sizes=sizes)
print("icon written to", ASSETS / "app.ico")
