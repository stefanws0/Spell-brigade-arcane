"""Paints the Gamble lever sprites (painted, matte, game palette) at 4x and downsamples.
Outputs: lever_base.png (cabinet side), lever_arm.png (arm + ball, pivot at bottom centre)."""
import sys, random
from PIL import Image, ImageDraw, ImageFilter, ImageChops

S = 4
out = sys.argv[1] if len(sys.argv) > 1 else "."
random.seed(7)

# The shop's own look: dark slate stone frames with a thin white line inside, near-black panels.
WINE, WINE_D, WINE_L = (34, 33, 40), (22, 21, 27), (52, 50, 60)          # panel (name kept: was wine)
GOLD, GOLD_D, GOLD_L, GOLD_S = (78, 76, 88), (56, 54, 64), (120, 118, 132), (30, 29, 36)  # stone frame
LINE = (236, 238, 244)
INK = (12, 11, 15)

def rr(d, box, r, fill):
    d.rounded_rectangle([v * S for v in box], radius=r * S, fill=fill)

def brush(img, box, color, n, alpha=40):
    """Soft painted strokes inside box (adds the texture of the game's hand-painted UI)."""
    layer = Image.new("RGBA", img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    x0, y0, x1, y1 = [v * S for v in box]
    for _ in range(n):
        x = random.uniform(x0, x1); y = random.uniform(y0, y1)
        w = random.uniform(6, 22) * S; h = random.uniform(1.5, 4) * S
        d.ellipse([x - w, y - h, x + w, y + h], fill=color + (alpha,))
    layer = layer.filter(ImageFilter.GaussianBlur(1.5 * S))
    return Image.alpha_composite(img, layer)

def masked(img, mask):
    out = Image.new("RGBA", img.size, (0, 0, 0, 0))
    out.paste(img, (0, 0), ImageChops.multiply(mask, img.split()[3]))
    return out

def base():
    W, H = 200, 470
    img = Image.new("RGBA", (W * S, H * S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    # drop shadow
    sh = Image.new("RGBA", img.size, (0, 0, 0, 0))
    ImageDraw.Draw(sh).rounded_rectangle([14 * S, 18 * S, (W - 6) * S, (H - 4) * S], 30 * S, fill=(10, 4, 10, 150))
    img = Image.alpha_composite(img, sh.filter(ImageFilter.GaussianBlur(6 * S)))
    d = ImageDraw.Draw(img)
    # gold frame
    rr(d, (8, 8, W - 12, H - 12), 30, GOLD_S)
    rr(d, (10, 10, W - 14, H - 15), 28, GOLD_D)
    rr(d, (12, 12, W - 16, H - 19), 26, GOLD)
    rr(d, (14, 13, W - 20, 40), 18, GOLD_L)  # top light band
    rr(d, (14, 18, W - 18, H - 21), 24, GOLD)
    # wine panel
    rr(d, (21, 23, W - 25, H - 29), 20, LINE)
    rr(d, (24, 26, W - 28, H - 32), 18, WINE_D)
    rr(d, (27, 29, W - 31, H - 36), 16, WINE)
    mask = Image.new("L", img.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle([27 * S, 29 * S, (W - 31) * S, (H - 36) * S], 16 * S, fill=255)
    tex = brush(Image.new("RGBA", img.size, (0, 0, 0, 0)), (27, 29, W - 31, H - 36), WINE_L, 90, 55)
    tex = brush(tex, (27, 29, W - 31, H - 36), WINE_D, 70, 60)
    img = Image.alpha_composite(img, masked(tex, mask))
    d = ImageDraw.Draw(img)
    # inner shadow at the top of the panel, light at the bottom
    rr(d, (27, 29, W - 31, 38), 8, WINE_D)
    # gold bands across the panel
    for y in (150, 300):
        rr(d, (22, y - 7, W - 26, y + 7), 5, GOLD_S)
        rr(d, (22, y - 7, W - 26, y + 4), 5, GOLD)
        rr(d, (26, y - 6, W - 30, y - 3), 3, GOLD_L)
    # the slot the arm runs in (top half) and the hub
    cx = (W - 4) // 2
    rr(d, (cx - 15, 46, cx + 15, 262), 15, GOLD_D)
    rr(d, (cx - 11, 50, cx + 11, 258), 11, INK)
    rr(d, (cx - 9, 52, cx + 9, 70), 9, (18, 8, 16))
    # plaque for the label
    rr(d, (30, 330, W - 34, H - 44), 12, GOLD_S)
    rr(d, (32, 330, W - 36, H - 47), 11, GOLD_D)
    rr(d, (36, 334, W - 40, H - 51), 9, (18, 17, 22))
    # rivets
    for x, y in ((30, 34), (W - 36, 34), (30, H - 42), (W - 36, H - 42)):
        d.ellipse([(x - 6) * S, (y - 6) * S, (x + 6) * S, (y + 6) * S], fill=GOLD_S)
        d.ellipse([(x - 5) * S, (y - 6) * S, (x + 5) * S, (y + 4) * S], fill=GOLD)
        d.ellipse([(x - 3) * S, (y - 4) * S, (x + 1) * S, (y - 1) * S], fill=GOLD_L)
    return img.resize((W, H), Image.LANCZOS)

def hub():
    R = 40
    img = Image.new("RGBA", (2 * R * S, 2 * R * S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    c = R * S
    def circ(r, fill, dx=0, dy=0):
        d.ellipse([c - r * S + dx * S, c - r * S + dy * S, c + r * S + dx * S, c + r * S + dy * S], fill=fill)
    circ(38, GOLD_S); circ(35, GOLD_D); circ(33, GOLD, 0, -2); circ(22, GOLD_D); circ(20, GOLD_S, 0, 1); circ(18, (16, 15, 20))
    d.arc([c - 30 * S, c - 31 * S, c + 30 * S, c + 27 * S], 200, 320, fill=GOLD_L, width=4 * S)
    return img.resize((2 * R, 2 * R), Image.LANCZOS)

def rod():
    W, H = 40, 220  # pivot = bottom centre (hub centre); the ball sits on the top end
    img = Image.new("RGBA", (W * S, H * S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    cx = W // 2
    rr(d, (cx - 9, 2, cx + 9, H - 2), 9, (70, 74, 92))
    rr(d, (cx - 7, 4, cx + 7, H - 4), 7, (176, 184, 200))
    rr(d, (cx - 7, 4, cx - 2, H - 6), 3, (226, 230, 238))
    rr(d, (cx + 3, 6, cx + 7, H - 6), 3, (120, 126, 146))
    rr(d, (cx - 14, 8, cx + 14, 24), 6, GOLD_S)
    rr(d, (cx - 13, 8, cx + 13, 21), 6, GOLD)
    rr(d, (cx - 10, 10, cx + 6, 13), 2, GOLD_L)
    return img.resize((W, H), Image.LANCZOS)

def ball():
    W = H = 96
    img = Image.new("RGBA", (W * S, H * S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    cx = by = 48
    R = 42
    def circ(r, fill, dx=0, dy=0):
        d.ellipse([(cx - r + dx) * S, (by - r + dy) * S, (cx + r + dx) * S, (by + r + dy) * S], fill=fill)
    # a gold orb like the card icons: dark outline, white rim line, painted gold, soft highlight
    circ(R, (20, 18, 24)); circ(R - 3, LINE); circ(R - 6, (150, 96, 24)); circ(R - 8, (222, 168, 44), 0, -1)
    circ(R - 15, (244, 204, 84), -3, -5)
    circ(11, (252, 234, 160), -13, -15); circ(5, (255, 252, 236), -15, -18)
    d.arc([(cx - R + 9) * S, (by - R + 9) * S, (cx + R - 9) * S, (by + R - 9) * S], 20, 110, fill=(170, 108, 28), width=5 * S)
    return img.resize((W, H), Image.LANCZOS)

base().save(f"{out}/lever_base.png")
hub().save(f"{out}/lever_hub.png")
rod().save(f"{out}/lever_rod.png")
ball().save(f"{out}/lever_ball.png")
print("ok")
