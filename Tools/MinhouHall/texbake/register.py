"""Register each photo to the splat: iterative render -> SIFT match -> PnP (with focal search)."""
import sys, os, json, numpy as np, cv2
from PIL import Image
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import splatrender as sr
PHOTOS = os.path.join(HERE, '..', 'Photos_2000')
W, H = 1000, 750           # working resolution (photos are 2000x1500)

# rough initial guesses: camera position, look-at target, focal (px at 2000 width)
INIT = {
 'p01': ([-21, 1.6, -16], [-9, 3, -2], 1500), 'p02': ([-30, 1.6, 0], [-14, 3.5, 0], 1500),
 'p03': ([-22, 1.6, 16], [-10, 3, 3], 1500),  'p04': ([0, 1.6, 22], [0, 3, 0], 800),
 'p05': ([0, 1.6, 14], [0, 2.5, 7], 1500),     'p06': ([22, 1.6, 16], [10, 3, 2], 1500),
 'p07': ([30, 1.6, 0], [14, 3, 0], 1500),      'p08': ([20, 1.6, -14], [8, 3, -2], 1500),
 'p09': ([0, 1.6, -22], [0, 3, 0], 800),       'p10': ([0, 1.6, -22], [0, 3, 0], 800),
 'p11': ([-20, 1.6, -14], [-9, 3, -1], 1500),  'p12': ([-17, 1.6, -12], [-9, 3, -2], 1500)}

sift = cv2.SIFT_create(nfeatures=6000, contrastThreshold=0.02)

def feats(img):
    g = cv2.cvtColor((img * 255).astype(np.uint8) if img.dtype != np.uint8 else img, cv2.COLOR_RGB2GRAY)
    g = cv2.createCLAHE(2.0, (8, 8)).apply(g)
    k, d = sift.detectAndCompute(g, None)
    if d is None: return [], None
    d = d / (d.sum(1, keepdims=True) + 1e-7); d = np.sqrt(d).astype(np.float32)   # RootSIFT
    return k, d

def match(d1, d2):
    bf = cv2.BFMatcher(cv2.NORM_L2)
    m12 = bf.knnMatch(d1, d2, k=2); m21 = bf.knnMatch(d2, d1, k=1)
    out = []
    for m in m12:
        if len(m) == 2 and m[0].distance < 0.85 * m[1].distance and m21[m[0].trainIdx][0].trainIdx == m[0].queryIdx:
            out.append((m[0].queryIdx, m[0].trainIdx))
    return out

def solve(S, photo, C, R, fx, iters=4, log=None):
    kp, dp = feats(photo)
    best = None
    for it in range(iters):
        ren, dep, acc = sr.render(S, C, R, fx, W, H)
        kr, dr = feats(ren)
        if dr is None or dp is None: break
        M = match(dp, dr)
        pts2, pts3 = [], []
        for qi, ti in M:
            u, v = kr[ti].pt; x, y = int(round(u)), int(round(v))
            z = dep[max(0, y - 1):y + 2, max(0, x - 1):x + 2]
            z = z[np.isfinite(z)]
            if len(z) == 0: continue
            z = np.median(z)
            ray = np.array([(u - W / 2) / fx, (v - H / 2) / fx, 1.0]) * z
            pts3.append(C + R.T @ ray); pts2.append(kp[qi].pt)
        if len(pts3) < 12:
            if log: log(f'  it{it}: only {len(pts3)} matches'); break
        pts2 = np.array(pts2, np.float64); pts3 = np.array(pts3, np.float64)
        cand = []
        for f in np.linspace(0.6, 1.5, 19) * fx:
            K = np.array([[f, 0, W / 2], [0, f, H / 2], [0, 0, 1]])
            ok, rv, tv, inl = cv2.solvePnPRansac(pts3, pts2, K, None, reprojectionError=6.0, iterationsCount=3000, confidence=0.999, flags=cv2.SOLVEPNP_SQPNP)
            if ok and inl is not None: cand.append((len(inl), f, rv, tv, inl))
        if not cand:
            if log: log(f'  it{it}: PnP failed ({len(pts3)} matches)')
            break
        n, f, rv, tv, inl = max(cand, key=lambda c: c[0])
        K = np.array([[f, 0, W / 2], [0, f, H / 2], [0, 0, 1]])
        rv, tv = cv2.solvePnPRefineLM(pts3[inl[:, 0]], pts2[inl[:, 0]], K, None, rv, tv)
        Rn = cv2.Rodrigues(rv)[0]; Cn = (-Rn.T @ tv).ravel()
        proj, _ = cv2.projectPoints(pts3[inl[:, 0]], rv, tv, K, None)
        err = np.linalg.norm(proj[:, 0] - pts2[inl[:, 0]], axis=1).mean()
        if log: log(f'  it{it}: matches {len(pts3)} inliers {n} fx {f*2:.0f} err {err:.2f}px C {np.round(Cn,2)}')
        if n < (10 if it == 0 else 15): break
        C, R, fx = Cn, Rn, f
        best = dict(C=C.tolist(), R=R.tolist(), fx=float(fx * 2), inliers=int(n), err=float(err), W=2000, H=1500)
    return best

if __name__ == '__main__':
    S = sr.load()
    names = sys.argv[1:] or sorted(INIT)
    res = json.load(open(os.path.join(HERE, 'poses.json'))) if os.path.exists(os.path.join(HERE, 'poses.json')) else {}
    for name in names:
        photo = np.asarray(Image.open(os.path.join(PHOTOS, name + '.jpg')).convert('RGB').resize((W, H), Image.LANCZOS))
        C0, T0, f0 = INIT[name]
        C = np.array(C0, float); R = sr.look_rot(C, T0)
        print(name, flush=True)
        r = solve(S, photo, C, R, f0 / 2, log=lambda s: print(s, flush=True))
        if r: res[name] = r
        json.dump(res, open(os.path.join(HERE, 'poses.json'), 'w'), indent=1)
        # overlay for checking
        if r:
            ren, dep, acc = sr.render(S, np.array(r['C']), np.array(r['R']), r['fx'] / 2, W, H)
            yy, xx = np.mgrid[0:H, 0:W]
            chk = ((yy // 60 + xx // 60) % 2 == 0) & (acc > 0.3)
            ov = photo / 255.0; ov[chk] = ren[chk]
            Image.fromarray((ov * 255).astype(np.uint8)).save(os.path.join(HERE, f'reg_{name}.jpg'), quality=85)
