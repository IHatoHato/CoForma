"""Clean the gaussian splat: bake transform into the OBJ model frame, crop to the building,
remove ground / floaters / sky bleed / splats above the roof, colour-match to the photos."""
import sys, json, pickle, math, numpy as np
from PIL import Image
SRC, DST, PHOTO = sys.argv[1], sys.argv[2], sys.argv[3]
C0 = 0.28209479177387814

# ---------------- load
with open(SRC, 'rb') as f:
    hdr = b''
    while not hdr.endswith(b'end_header\n'): hdr += f.read(1)
    A = np.frombuffer(f.read(), dtype='<f4').reshape(-1, 62).copy()
names = [l.split()[-1] for l in hdr.decode().splitlines() if l.startswith('property')]
assert len(names) == 62 and names[54] == 'opacity'
n0 = len(A); print('input splats', n0)
# sanitize: some splats store opacity logit = +-inf (fully opaque/transparent); Unity loader rejects non-finite values
A[:, 54] = np.clip(np.nan_to_num(A[:, 54], nan=-20, posinf=20, neginf=-20), -20, 20)
bad = ~np.isfinite(A).all(1); print('non-finite rows dropped', int(bad.sum())); A = A[~bad]; n0 = len(A)

# ---------------- transform: original -> model frame
D = pickle.load(open('aligned.pkl', 'rb')); fit = json.load(open('fit.json'))
m, up, ax, az = map(np.array, (D['m'], D['up'], D['ax'], D['az']))
a1 = math.radians(D['ang']); c1, s1 = math.cos(a1), math.sin(a1)
yaw = math.radians(fit['yaw']); cy, sy = math.cos(yaw), math.sin(yaw)
flip, sc, ctr = fit['flip'], fit['scale'], np.array(fit['ctr'])
def chain(p):  # p: (N,3) original coords -> model
    d = p - m
    x, y, z = d @ ax, d @ up, d @ az
    x, z = c1 * x + s1 * z, -s1 * x + c1 * z
    X0, Z0 = -flip * z * sc, flip * x * sc
    X, Z = cy * X0 - sy * Z0, sy * X0 + cy * Z0
    return np.stack([X - ctr[0], y * sc, Z - ctr[1]], 1)
b = chain(np.zeros((1, 3)))[0]
Lin = np.stack([chain(np.eye(3)[i:i + 1])[0] - b for i in range(3)], 1)   # columns = images of basis
R = Lin / sc
print('det', np.linalg.det(R))
assert np.linalg.det(R) > 0.99, 'transform must be a proper rotation'
xyz = A[:, 0:3] @ Lin.T + b
A[:, 0:3] = xyz
A[:, 55:58] += math.log(sc)
# quaternion (w,x,y,z): q' = qR * q
def mat2quat(M):
    w = math.sqrt(max(0, 1 + M[0, 0] + M[1, 1] + M[2, 2])) / 2
    x = math.copysign(math.sqrt(max(0, 1 + M[0, 0] - M[1, 1] - M[2, 2])) / 2, M[2, 1] - M[1, 2])
    y = math.copysign(math.sqrt(max(0, 1 - M[0, 0] + M[1, 1] - M[2, 2])) / 2, M[0, 2] - M[2, 0])
    z = math.copysign(math.sqrt(max(0, 1 - M[0, 0] - M[1, 1] + M[2, 2])) / 2, M[1, 0] - M[0, 1])
    return np.array([w, x, y, z])
qr = mat2quat(R)
q = A[:, 58:62]
w1, x1, y1, z1 = qr; w2, x2, y2, z2 = q.T
A[:, 58:62] = np.stack([w1 * w2 - x1 * x2 - y1 * y2 - z1 * z2, w1 * x2 + x1 * w2 + y1 * z2 - z1 * y2,
                        w1 * y2 - x1 * z2 + y1 * w2 + z1 * x2, w1 * z2 + x1 * y2 - y1 * x2 + z1 * w2], 1)
# SH rotation (bands 1..3) via least squares on sampled directions
def shb(d):
    x, y, z = d.T; xx, yy, zz = x * x, y * y, z * z
    return np.stack([-y, z, -x,
                     x * y, -y * z, 2 * zz - xx - yy, -x * z, xx - yy,
                     y * (3 * xx - yy), x * y * z, y * (4 * zz - xx - yy), z * (2 * zz - 3 * xx - 3 * yy), x * (4 * zz - xx - yy), z * (xx - yy), x * (xx - 3 * yy)], 1)
rng = np.random.default_rng(0)
dirs = rng.normal(size=(4000, 3)); dirs /= np.linalg.norm(dirs, axis=1, keepdims=True)
Yd = shb(dirs); Yr = shb(dirs @ R)          # f'(d) = f(R^T d)  -> row-vector d @ R == R^T d
Dm = np.zeros((15, 15))
for lo, hi in ((0, 3), (3, 8), (8, 15)):
    Dm[lo:hi, lo:hi] = np.linalg.lstsq(Yd[:, lo:hi], Yr[:, lo:hi], rcond=None)[0].T
err = np.abs(Yd @ Dm.T - Yr).max(); print('SH rotation fit error', err)
for ch in range(3):
    blk = A[:, 9 + ch * 15: 9 + (ch + 1) * 15]
    A[:, 9 + ch * 15: 9 + (ch + 1) * 15] = blk @ Dm.T

# ---------------- roof prior from the photo-derived OBJ model (same parameters as gen.py)
EX, EZ, LR, OV, HE, HR, TE, L_END, L_CORNER = 15.0, 8.3, 10.1, 0.45, 3.7, 6.5, 0.65, 0.85, 1.0
def P_rise(t): return HE + (HR - HE) * np.clip(t, 0, 1) ** 1.4
def roof_h(X, Z):
    X, Z = np.abs(X), np.abs(Z)
    ts = 1 - Z / EZ
    xm = np.where(ts < TE, EX - (EX - LR) * ts / TE, LR)
    side = X <= xm
    s = np.clip(X / np.maximum(xm, 1e-3), 0, 1)
    h_side = P_rise(ts) + (1 - np.clip(ts / TE, 0, 1)) ** 1.5 * L_CORNER * s ** 3
    te = TE * (EX - X) / (EX - LR)
    s2 = np.clip(Z / np.maximum(EZ * (1 - te), 1e-3), 0, 1)
    h_end = P_rise(te) + (1 - np.clip(te / TE, 0, 1)) ** 1.5 * (L_END + (L_CORNER - L_END) * s2 ** 3)
    h = np.where(side, h_side, h_end)
    return np.where((ts < 0) | (te < 0), np.nan, h)

X, Y, Z = A[:, 0], A[:, 1], A[:, 2]
op = 1 / (1 + np.exp(-A[:, 54])); smax = np.exp(A[:, 55:58]).max(1)
col = 0.5 + C0 * A[:, 6:9]
lum = col.mean(1)
keep = np.ones(len(A), bool); why = {}
def drop(mask, label):
    global keep
    k = mask & keep; why[label] = int(k.sum()); keep &= ~mask
drop(op < 0.08, 'low opacity')
drop(smax > 0.9, 'oversized blobs')
drop((np.abs(X) > 15.9) | (np.abs(Z) > 9.4) | (Y < -0.35) | (Y > 8.0), 'outside crop')
on_plat = (np.abs(X) < 14.6) & (np.abs(Z) < 7.75)
on_steps = (np.abs(X) < 2.1) & (np.abs(Z) < 8.8)
drop((Y < 0.3) & ~on_plat & ~on_steps, 'ground / lawn / paving')
rh = roof_h(X, Z)
ridge_zone = (np.abs(Z) < 0.8) | ((np.abs(X) > 9.5) & (np.abs(X) < 13.0))
margin = np.where(ridge_zone, 1.7, 0.7)
drop(np.where(np.isnan(rh), Y > 6.2, Y > rh + margin), 'above roof (floaters/sky)')
green = (col[:, 1] > col[:, 0] * 1.12) & (col[:, 1] > col[:, 2] * 1.15)
drop(green & (Y < 1.6), 'vegetation')
skyish = (col[:, 2] > col[:, 0] + 0.05) & (lum > 0.55)
drop(skyish & (smax > 0.08), 'sky bleed')
# statistical floater removal: sparse neighbourhoods on a 0.15 m grid
idx = np.nonzero(keep)[0]
vs = 0.15
key = np.floor(A[idx, :3] / vs).astype(np.int64) + 512
code = (key[:, 0] << 22) | (key[:, 1] << 11) | key[:, 2]
uk, inv, cnt = np.unique(code, return_inverse=True, return_counts=True)
nb = np.zeros(len(uk), np.int64)
for dx in (-1, 0, 1):
    for dy in (-1, 0, 1):
        for dz in (-1, 0, 1):
            q = uk + (dx << 22) + (dy << 11) + dz
            pos = np.searchsorted(uk, q); pos = np.clip(pos, 0, len(uk) - 1)
            nb += np.where(uk[pos] == q, cnt[pos], 0)
sparse = np.zeros(len(A), bool); sparse[idx] = nb[inv] < 8
drop(sparse, 'isolated floaters')

# ---------------- colour match to photo reference (plaster & timber under the same overcast light)
img = np.asarray(Image.open(PHOTO).convert('RGB'), dtype=np.float32) / 255
h = img.shape[0]; band = img[int(h * 0.36):int(h * 0.56)].reshape(-1, 3)   # wall zone of the close-up photo
bl = band.mean(1); sat = band.max(1) - band.min(1)
ph_plaster = np.median(band[(bl > 0.72) & (sat < 0.10)], 0)
k = keep & (Y > 1.2) & (Y < 3.5)
sl = lum[k]; ss = (col[k].max(1) - col[k].min(1))
sp_plaster = np.median(col[k][(sl > np.percentile(sl, 85)) & (ss < 0.12)], 0)
gain = np.clip(ph_plaster / sp_plaster, 0.85, 1.2)
print('photo plaster', ph_plaster.round(3), 'splat plaster', sp_plaster.round(3), 'gain', gain.round(3))
newc = col * gain
A[:, 6:9] = (newc - 0.5) / C0
for ch in range(3): A[:, 9 + ch * 15: 9 + (ch + 1) * 15] *= gain[ch]

out = A[keep]
print('removed:', why)
print('kept', len(out), 'of', n0, '(%.1f%%)' % (100 * len(out) / n0))
with open(DST, 'wb') as f:
    f.write(b'ply\nformat binary_little_endian 1.0\nelement vertex %d\n' % len(out))
    for nm in names: f.write(b'property float %s\n' % nm.encode())
    f.write(b'end_header\n'); f.write(out.astype('<f4').tobytes())
np.save('clean_preview.npy', np.concatenate([out[:, :3], np.clip(0.5 + C0 * out[:, 6:9], 0, 1), (1 / (1 + np.exp(-out[:, 54])))[:, None]], 1))
