"""Rebuild the procedural mesh via gen.py and pack bakeable faces into a texel atlas.
Output atlas.npz: per-face chart info + texel->world lookup (positions, normals, face id),
and the material/procedural-UV info needed to write the baked OBJ."""
import sys, os, math, types, numpy as np, cv2
HERE = os.path.dirname(os.path.abspath(__file__))
GEN = os.path.join(HERE, 'gen_v2.py')
TMP = os.path.join(HERE, '_gen_out')
TEXEL = float(sys.argv[1]) if len(sys.argv) > 1 else 0.025   # metres per texel
SIZE = int(sys.argv[2]) if len(sys.argv) > 2 else 4096
BAKE_GROUPS = {'Roof', 'Gable', 'Ridge', 'Platform', 'Structure', 'Walls', 'Facade', 'Balcony'}
SKIP_MATS = {'Interior_Dark', 'Lantern_Red', 'Tassel_Gold'}
PAD = 2

def load_gen():
    old = sys.argv; sys.argv = ['gen.py', TMP]
    ns = {'__name__': 'gen_bake'}
    try:
        exec(compile(open(GEN, encoding='utf-8').read(), GEN, 'exec'), ns)
    finally:
        sys.argv = old
    return ns

if __name__ == '__main__':
    g = load_gen(); M = g['M']
    V = np.array(M.v); VT = np.array(M.vt)
    faces = []   # (group, mat, vidx(list), tidx(list))
    for name, mat, F in M.groups:
        for vi, ti in F:
            faces.append((name, mat, [i - 1 for i in vi], [i - 1 for i in ti]))
    print('faces', len(faces))
    charts = []
    for fid, (gname, mat, vi, ti) in enumerate(faces):
        if gname not in BAKE_GROUPS or mat in SKIP_MATS: continue
        P = V[vi]
        n = np.zeros(3)
        for k in range(len(P)):
            a, b = P[k], P[(k + 1) % len(P)]
            n += [(a[1] - b[1]) * (a[2] + b[2]), (a[2] - b[2]) * (a[0] + b[0]), (a[0] - b[0]) * (a[1] + b[1])]
        ln = np.linalg.norm(n)
        if ln < 1e-9: continue
        n /= ln
        t = np.cross([0, 1, 0], n)
        if np.linalg.norm(t) < 1e-3: t = np.array([1.0, 0, 0])
        t /= np.linalg.norm(t); bt = np.cross(n, t)
        q = np.stack([P @ t, P @ bt], 1)
        lo = q.min(0); ext = q.max(0) - lo
        w = max(1, int(math.ceil(ext[0] / TEXEL))) + 1; h = max(1, int(math.ceil(ext[1] / TEXEL))) + 1
        charts.append(dict(fid=fid, P=P, n=n, t=t, b=bt, lo=lo, w=w, h=h, q=q))
    area = sum((c['w'] + 2 * PAD) * (c['h'] + 2 * PAD) for c in charts)
    print('charts', len(charts), 'texel area %.1f M (atlas %.1f M)' % (area / 1e6, SIZE * SIZE / 1e6))
    # shelf packing, tallest first
    order = sorted(range(len(charts)), key=lambda i: -charts[i]['h'])
    x = y = shelf = 0
    for i in order:
        c = charts[i]; cw, ch = c['w'] + 2 * PAD, c['h'] + 2 * PAD
        if cw > SIZE: raise SystemExit('chart too wide; increase TEXEL')
        if x + cw > SIZE: x = 0; y += shelf; shelf = 0
        c['ox'], c['oy'] = x + PAD, y + PAD
        x += cw; shelf = max(shelf, ch)
    used_h = y + shelf
    print('atlas rows used', used_h, 'of', SIZE)
    if used_h > SIZE: raise SystemExit('atlas overflow; increase TEXEL or SIZE')
    # texel lookup
    fidmap = np.full((SIZE, SIZE), -1, np.int32)
    pos = np.zeros((SIZE, SIZE, 3), np.float32); nrm = np.zeros((SIZE, SIZE, 3), np.float32)
    origuv = np.zeros((SIZE, SIZE, 2), np.float32)
    uvs = {}
    for c in charts:
        fid = c['fid']; P, q = c['P'], c['q']
        # atlas UV of each vertex (texel centre coordinates -> normalized; v flipped for OBJ)
        px = (q - c['lo']) / TEXEL + [c['ox'], c['oy']]
        uvs[fid] = np.stack([(px[:, 0] + 0.5) / SIZE, 1 - (px[:, 1] + 0.5) / SIZE], 1)
        # rasterize polygon (dilated by PAD for bleed) and fill lookup with plane positions
        poly = np.round(px * 16).astype(np.int32)
        m = np.zeros((c['h'] + 2 * PAD, c['w'] + 2 * PAD), np.uint8)
        cv2.fillPoly(m, [poly - [ (c['ox'] - PAD) * 16, (c['oy'] - PAD) * 16 ]], 1, lineType=cv2.LINE_8, shift=4)
        m = cv2.dilate(m, np.ones((2 * PAD + 1, 2 * PAD + 1), np.uint8))
        yy, xx = np.nonzero(m)
        X = xx + c['ox'] - PAD; Y = yy + c['oy'] - PAD
        free = fidmap[Y, X] < 0
        X, Y = X[free], Y[free]
        lu = (X - c['ox']) * TEXEL + c['lo'][0]; lv = (Y - c['oy']) * TEXEL + c['lo'][1]
        d = float(P[0] @ c['n'])
        W3 = lu[:, None] * c['t'] + lv[:, None] * c['b'] + d * c['n']
        fidmap[Y, X] = fid; pos[Y, X] = W3; nrm[Y, X] = c['n']
        # procedural UV at texel (affine fit from vertex UVs to plane coords)
        T = VT[faces[fid][3]]
        Aq = np.c_[q, np.ones(len(q))]
        coef, *_ = np.linalg.lstsq(Aq, T, rcond=None)
        origuv[Y, X] = np.c_[lu, lv, np.ones(len(lu))] @ coef
    np.savez_compressed(os.path.join(HERE, 'atlas.npz'), fidmap=fidmap, pos=pos, nrm=nrm, origuv=origuv,
                        size=SIZE, texel=TEXEL)
    np.save(os.path.join(HERE, 'atlas_uvs.npy'), np.array([(k, v) for k, v in uvs.items()], dtype=object), allow_pickle=True)
    import pickle
    pickle.dump({'faces': faces, 'V': V, 'VT': VT, 'uvs': uvs}, open(os.path.join(HERE, 'mesh.pkl'), 'wb'))
    print('saved; coverage %.1f%%' % (100 * (fidmap >= 0).mean()))
