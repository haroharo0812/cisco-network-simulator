# アプリのアイコン(ルーターの記号: Cisco ブルーの円柱と 4 本の矢印)を作る
import math, os
from PIL import Image, ImageDraw

BLUE = (4, 159, 217, 255)
LIGHT = (104, 199, 237, 255)
WHITE = (255, 255, 255, 255)

def arrow(d, a, b, w):
    d.line([a, b], fill=WHITE, width=w)
    ang = math.atan2(b[1] - a[1], b[0] - a[0])
    s = max(3, w * 2.4)
    l = (b[0] - s * math.cos(ang - 0.55), b[1] - s * math.sin(ang - 0.55))
    r = (b[0] - s * math.cos(ang + 0.55), b[1] - s * math.sin(ang + 0.55))
    d.polygon([b, l, r], fill=WHITE)

def draw(size):
    k = 4
    S = size * k
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    x0, y0, x1, y1 = S * 0.06, S * 0.14, S * 0.94, S * 0.88
    w = x1 - x0
    h = (y1 - y0) * 0.42
    d.rectangle([x0, y0 + h / 2, x1, y1 - h / 2], fill=BLUE)
    d.ellipse([x0, y1 - h, x1, y1], fill=BLUE)
    d.ellipse([x0, y0, x1, y0 + h], fill=LIGHT)
    cx, cy = (x0 + x1) / 2, y0 + h / 2
    dx, dy = w * 0.3, h * 0.33
    lw = max(2, int(S / 28))
    arrow(d, (cx - dx * 0.2, cy - dy * 0.2), (cx - dx, cy - dy), lw)
    arrow(d, (cx + dx * 0.2, cy + dy * 0.2), (cx + dx, cy + dy), lw)
    arrow(d, (cx + dx, cy - dy), (cx + dx * 0.2, cy - dy * 0.2), lw)
    arrow(d, (cx - dx, cy + dy), (cx - dx * 0.2, cy + dy * 0.2), lw)
    return im.resize((size, size), Image.LANCZOS)

out = os.path.join(os.path.dirname(__file__), "..", "src", "CiscoSim.App", "app.ico")
big = draw(256)
big.save(out, sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("ok", out)
