"""Minimal numpy splat renderer (model frame: metres, Y up, front = -Z, right-handed).
Camera: position C, rotation R (rows = camera x(right), y(down), z(forward) axes in world), intrinsics fx, cx, cy."""
import numpy as np

C0 = 0.28209479177387814
PLY = r'E:/Unity/CoForma/Tools/MinhouHall/MinhouHall_splat_clean.ply'

def load(path=PLY):
    raw = open(path, 'rb').read(); i = raw.index(b'end_header\n') + 11
    A = np.frombuffer(raw[i:], '<f4').reshape(-1, 62)
    xyz = A[:, :3].astype(np.float64)
    col = np.clip(0.5 + C0 * A[:, 6:9], 0, 1).astype(np.float32)
    op = (1 / (1 + np.exp(-A[:, 54]))).astype(np.float32)
    sc = np.exp(A[:, 55:58]).astype(np.float32)
    return xyz, col, op, sc

def look_rot(C, target, roll_deg=0.0):
    f = np.asarray(target, float) - np.asarray(C, float); f /= np.linalg.norm(f)
    r = np.cross(f, [0, 1, 0]); r /= np.linalg.norm(r)      # camera right
    d = np.cross(f, r)                                      # camera down
    R = np.stack([r, d, f])
    if roll_deg:
        a = np.radians(roll_deg); c, s = np.cos(a), np.sin(a)
        R = np.array([[c, s, 0], [-s, c, 0], [0, 0, 1]]) @ R
    return R

def render(S, C, R, fx, W, H, cx=None, cy=None, rscale=1.6, rmax=7):
    xyz, col, op, sc = S
    cx = W / 2 if cx is None else cx; cy = H / 2 if cy is None else cy
    P = (xyz - C) @ R.T
    z = P[:, 2]; ok = (z > 0.3) & (op > 0.15)
    P, z, c, o, s = P[ok], z[ok], col[ok], op[ok], sc[ok]
    u = fx * P[:, 0] / z + cx; v = fx * P[:, 1] / z + cy
    rad = np.clip(np.sqrt(s[:, 0] * s[:, 1] + s[:, 1] * s[:, 2] + s[:, 0] * s[:, 2]) / 1.73 * fx / z * rscale, 0.6, rmax)
    ins = (u > -rmax) & (u < W + rmax) & (v > -rmax) & (v < H + rmax)
    u, v, z, c, o, rad = u[ins], v[ins], z[ins], c[ins], o[ins], rad[ins]
    img = np.zeros((H, W, 3), np.float32); acc = np.zeros((H, W), np.float32)
    depth = np.full((H, W), np.inf, np.float32)
    order = np.argsort(z)  # near first; front-to-back alpha compositing
    u, v, z, c, o, rad = u[order], v[order], z[order], c[order], o[order], rad[order]
    ri = np.ceil(rad).astype(int)
    N = len(z); chunk = 15000
    for s0 in range(0, N, chunk):
      sl = slice(s0, s0 + chunk)
      for r in range(1, rmax + 1):
        m = np.zeros(N, bool); m[sl] = ri[sl] == r
        if not m.any(): continue
        uu, vv, zz, cc, oo, rr = u[m], v[m], z[m], c[m], o[m], rad[m]
        for dy in range(-r, r + 1):
            for dx in range(-r, r + 1):
                d2 = dx * dx + dy * dy
                w = np.exp(-0.5 * d2 / np.maximum(rr * 0.6, 0.5) ** 2) * oo
                keep = w > 0.04
                x = np.round(uu[keep]).astype(int) + dx; y = np.round(vv[keep]).astype(int) + dy
                inb = (x >= 0) & (x < W) & (y >= 0) & (y < H)
                x, y, ww, cz, zk = x[inb], y[inb], w[keep][inb], cc[keep][inb], zz[keep][inb]
                idx = y * W + x
                # approximate front-to-back: weight by remaining transmittance at write time (per-batch)
                T = np.clip(1 - acc.ravel()[idx], 0, 1)
                a = ww * T
                np.add.at(img.reshape(-1, 3), idx, cz * a[:, None])
                np.add.at(acc.ravel(), idx, a)
                dflat = depth.ravel()
                np.minimum.at(dflat, idx[ww > 0.15], zk[ww > 0.15])
    out = img / np.maximum(acc, 1e-4)[..., None]
    bg = acc < 0.05
    out[bg] = 0.75
    return np.clip(out, 0, 1), depth, acc
