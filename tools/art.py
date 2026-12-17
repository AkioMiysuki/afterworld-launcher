import sys, runpy, cv2, numpy as np
from PIL import Image, ImageDraw, ImageFont
S, L, IM = sys.argv[1:4]
# 1. fond nettoye (bg.py), ancien titre et ancien logo retires en plus ; "RP" conserve
code = open(S + "/bg.py", encoding="utf-8").read().replace("rects = [", "rects = [(808, 190, 1440, 316), (48, 84, 262, 262), ")
sys.argv = ["bg.py", IM + "/1.webp", S + "/clean.png", S + "/x.ico", S + "/x.png"]
exec(compile(code, "bg", "exec"), {"__name__": "x"})
bg = cv2.imread(S + "/clean.png").astype(np.float32) / 255
H, W = bg.shape[:2]
K = 3  # surechantillonnage
X0, Y0, X1, Y1 = 780, 60, 1672, 345
w, h = (X1 - X0) * K, (Y1 - Y0) * K
rng = np.random.default_rng(7)

def noise(cell_x, cell_y, seed=None):
    r = np.random.default_rng(seed) if seed is not None else rng
    n = r.random((max(2, int(h / cell_y)) + 2, max(2, int(w / cell_x)) + 2)).astype(np.float32)
    return cv2.resize(n, (w, h), interpolation=cv2.INTER_CUBIC)
def fbm(c): return (noise(c, c) * 4 + noise(c / 2, c / 2) * 2 + noise(c / 4, c / 4)) / 7
def smooth(a, lo, hi): return np.clip((a - lo) / (hi - lo), 0, 1)

def text(txt, font, size, x, y, width, height):
    """Texte ajuste exactement a la boite (coordonnees de la maquette)."""
    f = ImageFont.truetype("C:/Windows/Fonts/bahnschrift.ttf", size * K)
    f.set_variation_by_axes(font)
    b = f.getbbox(txt); im = Image.new("L", (b[2] - b[0], b[3] - b[1]), 0)
    ImageDraw.Draw(im).text((-b[0], -b[1]), txt, font=f, fill=255)
    im = im.resize((width * K, height * K), Image.LANCZOS)
    c = Image.new("L", (w, h), 0); c.paste(im, ((x - X0) * K, (y - Y0) * K))
    return np.array(c).astype(np.float32) / 255

def rough(m, amount):
    dx = (fbm(14) - .5) * amount * K; dy = (fbm(14) - .5) * amount * K
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    return cv2.remap(m, (xx + dx).astype(np.float32), (yy + dy).astype(np.float32), cv2.INTER_LINEAR)

def distress(m, part):
    """Usure groupee par plaques ; part = fraction effacee."""
    zone = smooth(fbm(70), .50, .62)
    n = (noise(6, 6) * .5 + fbm(16) * .5) * .75 + noise(5, 120) * .25 + zone * .22
    q = np.quantile(n[m > .5], 1 - part)
    return m * (1 - smooth(n, q, q + .02))

def drips(m, n, maxlen):
    out = np.zeros_like(m); ys, xs = np.nonzero(m > .9)
    for _ in range(n):
        i = rng.integers(len(xs)); x = int(xs[i]); col = np.nonzero(m[:, x] > .9)[0]
        y = int(col.max()) if rng.random() < .75 else int(col.min())
        d = 1 if y == col.max() else -1
        cv2.line(out, (x, y), (x, y + d * int(rng.integers(4, maxlen) * K)), 1, int(rng.integers(1, 3) * K // 2 + 1), cv2.LINE_AA)
    return out

def dots(m, n, spread, rmax):
    out = np.zeros_like(m); ys, xs = np.nonzero(cv2.Canny((m * 255).astype(np.uint8), 50, 150))
    for _ in range(n):
        i = rng.integers(len(xs)); p = (int(xs[i] + rng.normal(0, spread * K)), int(ys[i] + rng.normal(0, spread * K)))
        cv2.circle(out, p, int(max(1, rng.exponential(rmax * K / 3))), 1, -1, cv2.LINE_AA)
    return out

# Dalle du titre
cv = cv2.resize(bg[Y0:Y1, X0:X1], (w, h), interpolation=cv2.INTER_CUBIC)
def put(color, a):
    global cv
    cv = cv * (1 - a[..., None]) + np.asarray(color, np.float32) * a[..., None]

yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
# 2. trainees de plumes diagonales derriere le titre
ang = np.deg2rad(-27); u = xx * np.cos(ang) + yy * np.sin(ang); v = -xx * np.sin(ang) + yy * np.cos(ang)
def streaks(len_, thick, seed):
    r = np.random.default_rng(seed).random((240, 60)).astype(np.float32)
    mx = np.mod(u / (len_ * K), 58); my = np.mod(v / (thick * K) + 80, 236)
    return cv2.remap(r, mx.astype(np.float32), my.astype(np.float32), cv2.INTER_CUBIC)
env = np.exp(-(((xx / K + X0 - 1190) / 330) ** 2 + ((yy / K + Y0 - 205) / 92) ** 2) ** 1.3)
st = streaks(230, 11, 3) * .65 + streaks(90, 4, 5) * .35
a = smooth(st * .75 + fbm(40) * .25, .50, .60) * env
put((.10, .03, .50), a * .62)                                   # rouge sombre (BGR)
put((.16, .05, .80), smooth(st, .66, .72) * env * .55)          # rouge vif
put((.02, .01, .03), smooth(streaks(150, 6, 9), .68, .74) * env * .7)

# 3. TOKYO GHOUL : rouge vers noir, contour blanc
m = rough(text("TOKYO GHOUL", [700, 75], 120, 826, 194, 596, 112), 3)
core = np.clip(distress(m, .055) + drips(m, 16, 12) * .9, 0, 1)
core = np.maximum(core, dots(m, 18, 5, 2.0))
solid = cv2.GaussianBlur(np.maximum(m * .999, core), (0, 0), 1)
k = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (int(5.4 * K) | 1,) * 2)
outline = cv2.GaussianBlur(cv2.dilate((solid > .5).astype(np.float32), k), (0, 0), 1.2)
shadow = cv2.GaussianBlur(outline, (0, 0), 9 * K)
put((0, 0, 0), np.clip(shadow * .9, 0, 1))
put((.95, .95, .96), outline)
t = np.clip((yy / K + Y0 - 196) / 116 + (fbm(50) - .5) * .5, 0, 1)[..., None]
c0, c1, c2 = (np.array(c, np.float32) for c in ((.16, .08, .84), (.07, .02, .42), (.02, .01, .05)))
grad = np.where(t < .5, c0 + (c1 - c0) * t * 2, c1 + (c2 - c1) * (t - .5) * 2)
grad = grad * (.80 + .4 * fbm(9)[..., None])
spl = smooth(fbm(18), .60, .64)[..., None]
grad = grad * (1 - spl * .35)
body = np.clip(core, 0, 1)[..., None]
cv = cv * (1 - body) + grad * body

# 4. AFTERWORLD : blanc use, au-dessus
m2 = rough(text("A F T E R W O R L D", [700, 80], 80, 830, 116, 588, 54), 2)
a2 = np.clip(distress(m2, .07) + drips(m2, 5, 8) * .8 + dots(m2, 25, 3, 1.5), 0, 1)
put((0, 0, 0), np.clip(cv2.GaussianBlur(m2, (0, 0), 7 * K) * .9, 0, 1))
put((.94, .95, .96), a2)

slab = cv2.resize(np.clip(cv, 0, 1), (X1 - X0, Y1 - Y0), interpolation=cv2.INTER_AREA)
# "RP" d'origine remis au premier plan, par sa couleur rouge
org = cv2.cvtColor(np.array(Image.open(IM + "/1.webp").convert("RGB")), cv2.COLOR_RGB2BGR).astype(np.float32) / 255
o = org[Y0:Y1, X0:X1]; red = smooth(o[..., 2] - np.maximum(o[..., 0], o[..., 1]), .20, .36)
zone = np.zeros_like(red); zone[180 - Y0:326 - Y0, 1440 - X0:1612 - X0] = 1
red = (red * zone)[..., None]
slab = slab * (1 - red) + np.clip(o * 1.25, 0, 1) * red
feather = np.zeros((Y1 - Y0, X1 - X0), np.float32); feather[14:-14, 14:-14] = 1
feather = cv2.GaussianBlur(feather, (0, 0), 6)[..., None]
bg[Y0:Y1, X0:X1] = bg[Y0:Y1, X0:X1] * (1 - feather) + slab * feather

# 5. logo rond dans le menu (le noir disparait en mode eclaircir)
logo = cv2.cvtColor(np.array(Image.open(IM + "/2.webp").convert("RGB")), cv2.COLOR_RGB2BGR).astype(np.float32) / 255
n = 236; lx, ly = 150 - n // 2, 48
q = cv2.resize(logo, (n, n), interpolation=cv2.INTER_AREA)
Y, X = np.mgrid[0:n, 0:n] / n; disc = smooth(-np.hypot(X - .494, Y - .49), -.45, -.43)[..., None]
r = bg[ly:ly + n, lx:lx + n]
bg[ly:ly + n, lx:lx + n] = np.maximum(r * (1 - disc), q)
cv2.imwrite(L + "/src/background.jpg", np.clip(bg * 255, 0, 255).astype(np.uint8), [cv2.IMWRITE_JPEG_QUALITY, 93])

# 6. icone : logo complet, et visage seul pour les tres petites tailles
g = cv2.resize(logo, (1024, 1024)); Y, X = np.mgrid[0:1024, 0:1024]
alpha = np.maximum(smooth(-np.hypot(X - 506, Y - 502), -456, -452), smooth(g.max(2), .12, .4))
full = Image.fromarray((np.dstack([g[..., ::-1], alpha]) * 255).astype(np.uint8), "RGBA").crop((40, 30, 984, 974))
f = g[215:715, 275:775]; Y, X = np.mgrid[0:500, 0:500]; al = smooth(-np.hypot(X - 250, Y - 250), -250, -244)
face = Image.fromarray((np.dstack([f[..., ::-1], al]) * 255).astype(np.uint8), "RGBA")
sizes = [16, 20, 24, 32, 48, 64, 128, 256]
ims = [(face if s <= 24 else full).resize((s, s), Image.LANCZOS) for s in sizes]
ims[-1].save(L + "/src/launcher.ico", sizes=[(s, s) for s in sizes], append_images=ims[:-1])
sheet = Image.new("RGB", (700, 270), (40, 42, 48)); x = 5
for i in ims: sheet.paste(i, (x, 5), i); x += i.width + 10
sheet.save(S + "/icons.png")
