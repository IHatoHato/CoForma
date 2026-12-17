"""Find the transform splat-frame -> model-frame (OBJ) by top-view correlation of walls/posts."""
import sys, pickle, json, numpy as np
D = pickle.load(open('aligned.pkl', 'rb'))
P = np.array([p[:3] for p in D['pts']])
# model occupancy from OBJ vertices of vertical structure
V = []; keep = False; grp = None; verts = []
for line in open('out/MinhouHall.obj', encoding='utf-8'):
    if line.startswith('v '): verts.append([float(a) for a in line.split()[1:4]])
    elif line.startswith('o '): grp = line.split()[1]
    elif line.startswith('f ') and grp in ('Structure', 'Walls', 'Facade'):
        idx = [int(t.split('/')[0]) - 1 for t in line.split()[1:]]
        V.append(np.mean([verts[i] for i in idx], 0))
V = np.array(V); V = V[(V[:, 1] > 0.8) & (V[:, 1] < 3.0)]
res = 0.1; G = 400
def occ(xy):
    h, _, _ = np.histogram2d(xy[:, 0], xy[:, 1], bins=G, range=[[-20, 20], [-20, 20]]); return (h > 0).astype(float)
Mo = occ(V[:, [0, 2]])
S = P[(P[:, 1] > 0.8) & (P[:, 1] < 3.0)]
best = None
for flip in (1, -1):              # which long side is the front
    for yaw in np.radians(np.arange(-3, 3.01, 0.5)):
        for sc in (0.94, 0.97, 1.0, 1.03, 1.06):
            # splat (x,z) -> model: X = flip*-(z - cz), Z = flip*(x - cx)  (rotation about Y)
            c, s = np.cos(yaw), np.sin(yaw)
            x, z = S[:, 0], S[:, 2]
            X0 = -flip * z * sc; Z0 = flip * x * sc
            X = c * X0 - s * Z0; Z = s * X0 + c * Z0
            ctr = np.array([np.median(X), np.median(Z)])
            So = occ(np.stack([X - ctr[0], Z - ctr[1]], 1))
            F = np.fft.ifft2(np.fft.fft2(So) * np.conj(np.fft.fft2(Mo))).real
            k = np.unravel_index(np.argmax(F), F.shape); sc_ = F[k]
            if best is None or sc_ > best[0]:
                dx = (k[0] if k[0] < G / 2 else k[0] - G) * res; dz = (k[1] if k[1] < G / 2 else k[1] - G) * res
                best = (sc_, flip, float(np.degrees(yaw)), sc, (ctr + [dx, dz]).tolist())
    print('flip', flip, best)
print('BEST', best)
json.dump({'flip': best[1], 'yaw': best[2], 'scale': best[3], 'ctr': best[4]}, open('fit.json', 'w'))
