"""Generate the Submarine Route Planner icon: a yellow submarine with a little frog in the hatch."""
import sys
from PIL import Image, ImageDraw, ImageFilter

S = 2048  # supersample canvas
OUT = 512
INK = (22, 30, 60, 255)  # outline colour
LW = 44                  # outline width

def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))

img = Image.new("RGBA", (S, S), (0, 0, 0, 0))

# Background tile: sea gradient in a rounded square.
grad = Image.new("RGBA", (S, S))
gd = ImageDraw.Draw(grad)
top, bot = (64, 190, 220, 255), (16, 58, 120, 255)
for y in range(S):
    gd.line([(0, y), (S, y)], fill=lerp(top, bot, y / S))
mask = Image.new("L", (S, S), 0)
ImageDraw.Draw(mask).rounded_rectangle([40, 40, S - 40, S - 40], radius=380, fill=255)
img.paste(grad, (0, 0), mask)

# Light rays and seabed hint.
fx = Image.new("RGBA", (S, S), (0, 0, 0, 0))
fd = ImageDraw.Draw(fx)
for x0 in (300, 900, 1500):
    fd.polygon([(x0, 0), (x0 + 220, 0), (x0 - 200, S), (x0 - 520, S)], fill=(255, 255, 255, 26))
fd.ellipse([-200, 1760, 2250, 2500], fill=(230, 200, 130, 90))
fx = fx.filter(ImageFilter.GaussianBlur(30))
img = Image.alpha_composite(img, Image.composite(fx, Image.new("RGBA", (S, S)), mask))

d = ImageDraw.Draw(img)

def ellipse(box, fill, w=LW):
    d.ellipse(box, fill=fill, outline=INK, width=w)

# Bubbles rising on the right.
for (cx, cy, r) in [(1640, 560, 70), (1760, 360, 48), (1580, 250, 34), (1820, 160, 24)]:
    d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=(255, 255, 255, 70), outline=(255, 255, 255, 220), width=14)
    d.ellipse([cx - r * 0.5, cy - r * 0.6, cx - r * 0.1, cy - r * 0.2], fill=(255, 255, 255, 230))

# Tail fins and propeller (behind the hull).
d.polygon([(420, 1210), (190, 960), (330, 960), (520, 1150)], fill=(240, 120, 60, 255), outline=INK, width=LW)
d.polygon([(420, 1350), (190, 1600), (330, 1600), (520, 1410)], fill=(240, 120, 60, 255), outline=INK, width=LW)
ellipse([150, 1160, 290, 1400], (180, 190, 205, 255))

# Frog head peeking out of the hatch (drawn before the tower so the tower overlaps it).
GREEN, DGREEN = (120, 205, 80, 255), (70, 150, 50, 255)
frog = [[790, 560, 1300, 980], [770, 400, 1020, 650], [1070, 400, 1320, 650]]  # head, eye bumps
for b in frog:  # outlines first, then inset fills, so the three shapes read as one silhouette
    d.ellipse(b, fill=INK)
for x0, y0, x1, y1 in frog:
    d.ellipse([x0 + LW, y0 + LW, x1 - LW, y1 - LW], fill=GREEN)
for (cx, cy) in [(895, 515), (1195, 515)]:
    d.ellipse([cx - 78, cy - 78, cx + 78, cy + 78], fill=(255, 255, 255, 255), outline=INK, width=24)
    d.ellipse([cx - 34, cy - 30, cx + 46, cy + 50], fill=INK)
    d.ellipse([cx - 4, cy - 14, cx + 24, cy + 14], fill=(255, 255, 255, 255))
d.ellipse([850, 700, 940, 760], fill=(255, 140, 160, 200))    # cheeks
d.ellipse([1150, 700, 1240, 760], fill=(255, 140, 160, 200))
d.arc([950, 620, 1140, 790], start=20, end=160, fill=INK, width=30)  # smile

# Hull.
HULL = (255, 205, 60, 255)
ellipse([300, 990, 1820, 1590], HULL)
# Hull shine.
d.chord([430, 1040, 1700, 1320], start=190, end=340, fill=(255, 235, 150, 255))

# Conning tower with hatch rim and the frog's hands on the rim.
d.rounded_rectangle([820, 820, 1270, 1080], radius=60, fill=HULL, outline=INK, width=LW)
d.rectangle([820 + LW, 1000, 1270 - LW, 1090], fill=HULL)  # merge tower into hull
d.rounded_rectangle([770, 800, 1320, 890], radius=40, fill=(240, 120, 60, 255), outline=INK, width=LW)
ellipse([830, 790, 960, 880], GREEN, 30)
ellipse([1130, 790, 1260, 880], GREEN, 30)

# Periscope.
d.rectangle([1340, 640, 1400, 1010], fill=(180, 190, 205, 255), outline=INK, width=30)
d.rounded_rectangle([1340, 600, 1500, 690], radius=30, fill=(180, 190, 205, 255), outline=INK, width=30)

# Portholes.
for cx in (700, 1060, 1420):
    cy = 1300
    d.ellipse([cx - 115, cy - 115, cx + 115, cy + 115], fill=(200, 205, 215, 255), outline=INK, width=LW)
    d.ellipse([cx - 70, cy - 70, cx + 70, cy + 70], fill=(120, 210, 240, 255), outline=INK, width=24)
    d.ellipse([cx - 45, cy - 50, cx - 5, cy - 10], fill=(235, 250, 255, 255))

# Nose cap.
d.chord([1640, 1060, 1820, 1520], start=270, end=90, fill=(240, 120, 60, 255), outline=INK, width=LW)

out = img.resize((OUT, OUT), Image.LANCZOS)
out.save(sys.argv[1] if len(sys.argv) > 1 else "icon.png")
