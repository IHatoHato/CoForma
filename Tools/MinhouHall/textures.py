import sys, os, numpy as np
from PIL import Image, ImageDraw, ImageFilter
OUT = os.path.join(sys.argv[1], 'Textures'); os.makedirs(OUT, exist_ok=True)
rng = np.random.default_rng(7)
N = 512
def noise(scale, n=N):
    g = rng.random((n // scale + 2, n // scale + 2))
    im = Image.fromarray((g * 255).astype(np.uint8)).resize((n + 2 * scale, n + 2 * scale), Image.BICUBIC)
    return np.asarray(im, dtype=np.float32)[scale:scale + n, scale:scale + n] / 255
def fbm(n=N): return 0.5 * noise(64, n) + 0.3 * noise(16, n) + 0.2 * noise(4, n)
def save(a, fn): Image.fromarray(np.clip(a * 255, 0, 255).astype(np.uint8)).save(os.path.join(OUT, fn))
def tint(m, c): return np.stack([m * c[0], m * c[1], m * c[2]], -1)
y, x = np.mgrid[0:N, 0:N] / N

# vertical planks (1 tile = 1.2 m): ~6 planks of varying width, grain along v
edges = np.cumsum(rng.uniform(0.12, 0.22, 10)); edges = edges / edges[-1]
plank = np.searchsorted(edges, x[0]); pid = np.broadcast_to(plank, (N, N))
shade = rng.uniform(0.75, 1.15, 12)[pid]
grain = 0.85 + 0.15 * np.sin((x * 220 + noise(8) * 6 + pid * 3.1)) * noise(32)
gap = np.ones((N, N));
for e in edges[:-1]: gap[:, max(0, int(e * N) - 2):int(e * N) + 1] = 0.35
w = shade * grain * gap * (0.8 + 0.3 * fbm())
save(tint(w, (0.50, 0.31, 0.18)), 'wood_planks.png')
# dark weathered timber
g2 = 0.8 + 0.2 * np.sin(y * 300 + noise(16) * 8) * noise(32)
save(tint(g2 * (0.75 + 0.35 * fbm()), (0.27, 0.18, 0.12)), 'wood_dark.png')
# lime plaster
p = 0.93 + 0.05 * fbm() - 0.04 * (noise(4) > 0.8)
save(tint(p, (0.97, 0.95, 0.90)), 'plaster.png')
# roof tiles: rows along v (slope), channel tiles along u; 1 tile = 1 m -> 5 channels, 6 rows
u = x * 5; v = y * 6
row = np.floor(v); fv = v - row; fu = u - np.floor(u)
ridge = np.abs(np.sin(np.pi * fu)) ** 0.6
lap = 0.65 + 0.35 * fv
moss = noise(32) * noise(8)
c = 0.30 + 0.25 * ridge * lap
img = tint(c * (0.8 + 0.3 * fbm()), (1.0, 1.0, 0.96))
img[..., 1] += 0.08 * moss; img[..., 0] -= 0.03 * moss
dark = (np.abs(fu - 0.5) > 0.46) | (fv < 0.06)
img[dark] *= 0.45
save(img, 'roof_tile.png')
# rafters underside: dark boards with rafter strips
rf = (np.abs(((x * 4) % 1) - 0.5) < 0.12)
save(tint((0.55 + 0.45 * rf) * (0.8 + 0.25 * fbm()), (0.25, 0.17, 0.11)), 'rafters.png')
# granite herringbone (1 tile = 1.5 m): diagonal blocks
a = (x + y) * 6; b = (x - y) * 6
blk = (np.floor(a) + np.floor(b)) % 2
lines = (np.abs((a % 1) - 0.5) > 0.46) | (np.abs((b % 1) - 0.5) > 0.46)
speck = noise(2) * 0.25 + 0.75
st = (0.62 + 0.08 * blk) * speck * (0.9 + 0.15 * fbm())
st[lines] *= 0.55
save(tint(st, (0.80, 0.78, 0.76)), 'stone_herringbone.png')
# granite slabs
sl = (np.abs(((x * 2) % 1) - 0.5) > 0.485) | (np.abs(((y * 1) % 1) - 0.5) > 0.49)
s2 = (0.80 + 0.1 * fbm()) * (0.85 + 0.15 * noise(2)); s2[sl] *= 0.6
save(tint(s2, (0.95, 0.91, 0.85)), 'stone_slab.png')
# lattice window (fit 0..1 per face side, tiled ~1 m): 冰裂/方格 pattern
im = Image.new('RGB', (N, N), (18, 12, 10)); d = ImageDraw.Draw(im)
col = (92, 58, 36); t = 10
d.rectangle([0, 0, N - 1, N - 1], outline=col, width=24)
for k in range(1, 6):
    q = int(k * N / 6)
    d.line([(q, 0), (q, N)], fill=col, width=t); d.line([(0, q), (N, q)], fill=col, width=t)
for k in range(6):
    for j in range(6):
        cx, cy = int((k + 0.5) * N / 6), int((j + 0.5) * N / 6); r = N // 24
        d.rectangle([cx - r, cy - r, cx + r, cy + r], outline=col, width=6)
save(np.asarray(im) / 255.0 * (0.85 + 0.2 * fbm()[..., None]), 'lattice.png')
# lantern: red with vertical ribs and gold bands
lr = 0.85 + 0.15 * np.cos(x * 2 * np.pi * 12)
L = tint(lr, (0.88, 0.12, 0.08))
band = (y < 0.08) | (y > 0.92); L[band] = (0.9, 0.7, 0.15)
save(L, 'lantern.png')
print('textures ok')
