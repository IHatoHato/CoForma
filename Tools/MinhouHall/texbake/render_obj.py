"""Textured z-buffer render of an OBJ from a registered photo pose (or custom), side by side with the photo."""
import sys, os, json, numpy as np
from PIL import Image
HERE = os.path.dirname(os.path.abspath(__file__))
OBJ = sys.argv[1]; names = sys.argv[2].split(','); out = sys.argv[3]
W, H = 800, 600
base = os.path.dirname(OBJ)
tex = {}; cur = None
for line in open(OBJ[:-4] + '.mtl'):
    t = line.split()
    if not t: continue
    if t[0] == 'newmtl': cur = t[1]; tex[cur] = {'kd': np.array([.5, .5, .5]), 'img': None}
    elif t[0] == 'Kd': tex[cur]['kd'] = np.array([float(a) for a in t[1:4]])
    elif t[0] == 'map_Kd': tex[cur]['img'] = np.asarray(Image.open(os.path.join(base, t[1])).convert('RGB'), np.float32) / 255
if len(sys.argv) > 4:   # optional override texture for the Baked material
    tex['Baked']['img'] = np.asarray(Image.open(sys.argv[4]).convert('RGB'), np.float32) / 255
V, VT, F = [], [], []
for line in open(OBJ, encoding='utf-8'):
    if line.startswith('v '): V.append([float(a) for a in line.split()[1:4]])
    elif line.startswith('vt '): VT.append([float(a) for a in line.split()[1:3]])
    elif line.startswith('usemtl'): cur = line.split()[1]
    elif line.startswith('f '):
        idx = [tuple(int(b) - 1 for b in a.split('/')) for a in line.split()[1:]]
        for k in range(1, len(idx) - 1): F.append((idx[0], idx[k], idx[k + 1], cur))
V = np.array(V); VT = np.array(VT)
poses = json.load(open(os.path.join(HERE, 'poses.json')))
rows = []
for name in names:
    pz = poses[name]; C = np.array(pz['C']); R = np.array(pz['R']); f = pz['fx'] * W / pz['W']
    Pc = (V - C) @ R.T; cz = Pc[:, 2]
    sx = W / 2 + f * Pc[:, 0] / np.maximum(cz, 1e-3); sy = H / 2 + f * Pc[:, 1] / np.maximum(cz, 1e-3)
    zb = np.full((H, W), np.inf); img = np.zeros((H, W, 3)); img[:] = (0.8, 0.84, 0.9)
    for (a, b, c, m) in F:
        ia, ib, ic = a[0], b[0], c[0]
        if min(cz[ia], cz[ib], cz[ic]) < 0.1: continue
        xs = np.array([sx[ia], sx[ib], sx[ic]]); ys = np.array([sy[ia], sy[ib], sy[ic]])
        d = (ys[1] - ys[2]) * (xs[0] - xs[2]) + (xs[2] - xs[1]) * (ys[0] - ys[2])
        if d >= 0: continue     # backface (screen y down, OBJ CCW front)
        x0, x1 = max(int(xs.min()), 0), min(int(xs.max()) + 1, W - 1); y0, y1 = max(int(ys.min()), 0), min(int(ys.max()) + 1, H - 1)
        if x0 > x1 or y0 > y1: continue
        gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
        w0 = ((ys[1] - ys[2]) * (gx - xs[2]) + (xs[2] - xs[1]) * (gy - ys[2])) / d
        w1 = ((ys[2] - ys[0]) * (gx - xs[2]) + (xs[0] - xs[2]) * (gy - ys[2])) / d
        w2 = 1 - w0 - w1
        ins = (w0 >= 0) & (w1 >= 0) & (w2 >= 0)
        if not ins.any(): continue
        iz = 1 / np.array([cz[ia], cz[ib], cz[ic]]); izp = w0 * iz[0] + w1 * iz[1] + w2 * iz[2]; z = 1 / izp
        sub = zb[y0:y1 + 1, x0:x1 + 1]; msk = ins & (z < sub)
        if not msk.any(): continue
        sub[msk] = z[msk]
        T = tex.get(m)
        if T is not None and T['img'] is not None:
            uv = (w0[..., None] * VT[a[1]] * iz[0] + w1[..., None] * VT[b[1]] * iz[1] + w2[..., None] * VT[c[1]] * iz[2]) / izp[..., None]
            ti = T['img']; th, tw = ti.shape[:2]
            uu = ((uv[..., 0] % 1) * tw).astype(int) % tw; vv = ((1 - uv[..., 1] % 1) * th).astype(int) % th
            col = ti[vv, uu]
        else:
            col = np.broadcast_to(T['kd'] if T is not None else np.array([1, 0, 1]), (*msk.shape, 3))
        img[y0:y1 + 1, x0:x1 + 1][msk] = col[msk]
    ph = np.asarray(Image.open(os.path.join(HERE, '..', 'Photos_2000', name + '.jpg')).convert('RGB').resize((W, H)), np.float32) / 255
    rows.append(np.concatenate([ph, img], 1))
Image.fromarray((np.clip(np.concatenate(rows, 0), 0, 1) * 255).astype(np.uint8)).save(out, quality=88)
print('ok')
