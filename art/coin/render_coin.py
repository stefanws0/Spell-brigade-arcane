"""Renders the Meshy jackpot coin (OBJ + texture) into a spin sprite sheet for the Gamble jackpot.
Usage: python3 render_coin.py <folder with obj/png> <out.png>
Pure numpy rasteriser: N frames of a turn about the vertical axis, lit from the upper left, 2x supersampled."""
import sys, os, numpy as np
from PIL import Image

src, out = sys.argv[1], sys.argv[2]
obj = [f for f in os.listdir(src) if f.endswith('.obj')][0]
tex = np.asarray(Image.open(os.path.join(src, [f for f in os.listdir(src) if f.endswith('.png')][0])).convert('RGB').resize((1024, 1024), Image.LANCZOS), dtype=np.float32) / 255
V, T, N, F = [], [], [], []
for l in open(os.path.join(src, obj)):
    p = l.split()
    if not p: continue
    if p[0] == 'v': V.append(list(map(float, p[1:4])))
    elif p[0] == 'vt': T.append(list(map(float, p[1:3])))
    elif p[0] == 'vn': N.append(list(map(float, p[1:4])))
    elif p[0] == 'f':
        idx = [list(map(int, q.split('/'))) for q in p[1:]]
        for k in range(1, len(idx) - 1): F.append([idx[0], idx[k], idx[k + 1]])
V, T, N, F = np.array(V), np.array(T), np.array(N), np.array(F) - 1

FRAMES, SIZE, SS = int(os.environ.get('FRAMES', 16)), int(os.environ.get('SIZE', 128)), 2
R = SIZE * SS
L = np.array([-0.5, 0.6, 0.65]); L /= np.linalg.norm(L)   # light: upper left, in front
H = L + np.array([0, 0, 1.0]); H /= np.linalg.norm(H)
tilt = np.radians(12)  # a slight tilt so the rim shows

def rot(a):
    ry = np.array([[np.cos(a), 0, np.sin(a)], [0, 1, 0], [-np.sin(a), 0, np.cos(a)]])
    rx = np.array([[1, 0, 0], [0, np.cos(tilt), -np.sin(tilt)], [0, np.sin(tilt), np.cos(tilt)]])
    return rx @ ry

sheet = Image.new('RGBA', (SIZE * FRAMES, SIZE))
for fi in range(FRAMES):
    # the model has the star on one face only: show that face through half a turn (edge, face, edge); repeated, it
    # reads as a coin spinning with a star on both sides
    M = rot(-np.pi / 2 + np.pi * fi / FRAMES)
    P = V @ M.T; Nn = N @ M.T
    scale = R * 0.46
    sx = P[:, 0] * scale + R / 2; sy = -P[:, 1] * scale + R / 2
    col = np.zeros((R, R, 3), np.float32); alpha = np.zeros((R, R), np.float32); zb = np.full((R, R), -1e9, np.float32)
    for tri in F:
        vi, ti, ni = tri[:, 0], tri[:, 1], tri[:, 2]
        x, y, z = sx[vi], sy[vi], P[vi, 2]
        x0, x1 = int(max(0, np.floor(x.min()))), int(min(R - 1, np.ceil(x.max())))
        y0, y1 = int(max(0, np.floor(y.min()))), int(min(R - 1, np.ceil(y.max())))
        if x1 < x0 or y1 < y0: continue
        d = (y[1] - y[2]) * (x[0] - x[2]) + (x[2] - x[1]) * (y[0] - y[2])
        if abs(d) < 1e-9: continue
        gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
        a = ((y[1] - y[2]) * (gx - x[2]) + (x[2] - x[1]) * (gy - y[2])) / d
        b = ((y[2] - y[0]) * (gx - x[2]) + (x[0] - x[2]) * (gy - y[2])) / d
        c = 1 - a - b
        m = (a >= -1e-4) & (b >= -1e-4) & (c >= -1e-4)
        if not m.any(): continue
        zz = a * z[0] + b * z[1] + c * z[2]
        sub = zb[y0:y1 + 1, x0:x1 + 1]
        m &= zz > sub
        if not m.any(): continue
        uv = a[..., None] * T[ti[0]] + b[..., None] * T[ti[1]] + c[..., None] * T[ti[2]]
        tx = np.clip((uv[..., 0] % 1) * 1023, 0, 1023).astype(int); ty = np.clip((1 - uv[..., 1] % 1) * 1023, 0, 1023).astype(int)
        base = tex[ty, tx]
        n = a[..., None] * Nn[ni[0]] + b[..., None] * Nn[ni[1]] + c[..., None] * Nn[ni[2]]
        n /= np.linalg.norm(n, axis=-1, keepdims=True) + 1e-9
        n = np.where((n[..., 2:3] < 0), -n, n)  # two-sided
        diff = np.clip(n @ L, 0, 1)[..., None]
        spec = (np.clip(n @ H, 0, 1) ** 40)[..., None]
        shaded = base * (0.45 + 0.75 * diff) + spec * np.array([1.0, 0.95, 0.8]) * 0.55
        sub[m] = zz[m]
        col[y0:y1 + 1, x0:x1 + 1][m] = shaded[m]
        alpha[y0:y1 + 1, x0:x1 + 1][m] = 1
    img = np.concatenate([np.clip(col, 0, 1), alpha[..., None]], -1)
    im = Image.fromarray((img * 255).astype(np.uint8), 'RGBA').resize((SIZE, SIZE), Image.LANCZOS)
    sheet.paste(im, (fi * SIZE, 0))
sheet.save(out, optimize=True)
print('wrote', out, sheet.size)
