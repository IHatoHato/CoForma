"""Multi-start registration for photos whose rough initial guess failed."""
import sys, os, json, itertools, numpy as np, cv2
from PIL import Image
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import splatrender as sr
from register import feats, match, solve, W, H, PHOTOS

# pivot (visible corner / facade centre) and outward direction for each photo
SPEC = {
 'p01': ((-13.8, -7.0), (-1, -1)), 'p11': ((-13.8, -7.0), (-1, -1)), 'p12': ((-13.8, -7.0), (-1, -1)),
 'p02': ((-14.0, 0.0), (-1, 0)),   'p05': ((0.0, 7.0), (0, 1)),
 'p06': ((13.8, 7.0), (1, 1)),     'p08': ((13.8, -7.0), (1, -1)),
}

def score(S, photo_k, photo_d, C, R, fx):
    ren, dep, acc = sr.render(S, C, R, fx, W, H)
    kr, dr = feats(ren)
    if dr is None: return 0
    M = match(photo_d, dr)
    pts2, pts3 = [], []
    for qi, ti in M:
        u, v = kr[ti].pt; x, y = int(round(u)), int(round(v))
        z = dep[max(0, y - 1):y + 2, max(0, x - 1):x + 2]; z = z[np.isfinite(z)]
        if len(z) == 0: continue
        ray = np.array([(u - W / 2) / fx, (v - H / 2) / fx, 1.0]) * np.median(z)
        pts3.append(C + R.T @ ray); pts2.append(photo_k[qi].pt)
    if len(pts3) < 8: return 0
    best = 0
    for f in np.linspace(0.6, 1.5, 10) * fx:
        K = np.array([[f, 0, W / 2], [0, f, H / 2], [0, 0, 1]])
        ok, rv, tv, inl = cv2.solvePnPRansac(np.array(pts3), np.array(pts2), K, None, reprojectionError=6.0,
                                             iterationsCount=2000, flags=cv2.SOLVEPNP_SQPNP)
        if ok and inl is not None: best = max(best, len(inl))
    return best

if __name__ == '__main__':
    S = sr.load()
    res = json.load(open(os.path.join(HERE, 'poses.json')))
    for name in sys.argv[1:]:
        photo = np.asarray(Image.open(os.path.join(PHOTOS, name + '.jpg')).convert('RGB').resize((W, H), Image.LANCZOS))
        kp, dp = feats(photo)
        (px, pz), d = SPEC[name]; d = np.array([d[0], 0, d[1]], float); d /= np.linalg.norm(d)
        pivot = np.array([px, 0, pz])
        side = np.cross([0, 1, 0], d)
        cands = []
        for dist, az, tshift, fx in itertools.product([9, 14, 20], [-30, 0, 30], [-4, 4], [1000, 1500]):
            a = np.radians(az); dd = np.array([d[0] * np.cos(a) - d[2] * np.sin(a), 0, d[0] * np.sin(a) + d[2] * np.cos(a)])
            C = pivot + dd * dist + [0, 1.6, 0]
            T = pivot + side * tshift + [0, 3.0, 0]
            R = sr.look_rot(C, T)
            s = score(S, kp, dp, C, R, fx / 2)
            cands.append((s, C, R, fx))
        cands.sort(key=lambda c: -c[0])
        print(name, 'top multistart scores', [c[0] for c in cands[:5]], flush=True)
        best = None
        for s, C, R, fx in cands[:3]:
            r = solve(S, photo, C, R, fx / 2, iters=4, log=lambda m: print(m, flush=True))
            if r and (best is None or r['inliers'] > best['inliers']): best = r
        if best:
            json.dump(best, open(os.path.join(HERE, f'pose_{name}.json'), 'w'), indent=1)
            ren, dep, acc = sr.render(S, np.array(best['C']), np.array(best['R']), best['fx'] / 2, W, H)
            yy, xx = np.mgrid[0:H, 0:W]; chk = ((yy // 60 + xx // 60) % 2 == 0) & (acc > 0.3)
            ov = photo / 255.0; ov[chk] = ren[chk]
            Image.fromarray((ov * 255).astype(np.uint8)).save(os.path.join(HERE, f'reg_{name}.jpg'), quality=85)
            print(name, 'BEST inliers', best['inliers'], 'err', round(best['err'], 2), 'fx', round(best['fx']), flush=True)
        else:
            print(name, 'FAILED', flush=True)
