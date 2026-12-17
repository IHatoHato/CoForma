"""Register a photo through already-registered neighbour photos (photo-photo SIFT + splat depth of the neighbour)."""
import sys, os, json, glob, numpy as np, cv2
from PIL import Image
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import splatrender as sr
from register import feats, match, solve, W, H, PHOTOS

def all_poses():
    P = json.load(open(os.path.join(HERE, 'poses.json')))
    for f in glob.glob(os.path.join(HERE, 'pose_*.json')):
        P[os.path.basename(f)[5:-5]] = json.load(open(f))
    return P

def load(name):
    return np.asarray(Image.open(os.path.join(PHOTOS, name + '.jpg')).convert('RGB').resize((W, H), Image.LANCZOS))

if __name__ == '__main__':
    S = sr.load()
    target, refs = sys.argv[1], sys.argv[2].split(',')
    poses = all_poses()
    tp = load(target); kt, dt = feats(tp)
    pts2, pts3 = [], []
    for r in refs:
        pr = poses[r]; C = np.array(pr['C']); R = np.array(pr['R']); f = pr['fx'] / 2
        _, dep, acc = sr.render(S, C, R, f, W, H)
        kr, dr = feats(load(r))
        M = match(dt, dr); n0 = len(pts3)
        for qi, ti in M:
            u, v = kr[ti].pt; x, y = int(round(u)), int(round(v))
            z = dep[max(0, y - 1):y + 2, max(0, x - 1):x + 2]; z = z[np.isfinite(z)]
            if len(z) < 3 or np.ptp(z) > 0.5: continue
            ray = np.array([(u - W / 2) / f, (v - H / 2) / f, 1.0]) * np.median(z)
            pts3.append(C + R.T @ ray); pts2.append(kt[qi].pt)
        print(f'{target} <- {r}: {len(M)} matches, {len(pts3) - n0} with depth', flush=True)
    pts2 = np.array(pts2, np.float64); pts3 = np.array(pts3, np.float64)
    cand = []
    for fx in np.linspace(400, 1900, 46):
        K = np.array([[fx, 0, W / 2], [0, fx, H / 2], [0, 0, 1]])
        ok, rv, tv, inl = cv2.solvePnPRansac(pts3, pts2, K, None, reprojectionError=5.0, iterationsCount=5000, flags=cv2.SOLVEPNP_SQPNP)
        if ok and inl is not None: cand.append((len(inl), fx, rv, tv))
    n, fx, rv, tv = max(cand, key=lambda c: c[0])
    R = cv2.Rodrigues(rv)[0]; C = (-R.T @ tv).ravel()
    print(f'{target}: chain PnP inliers {n} fx {fx*2:.0f} C {np.round(C, 2)}', flush=True)
    best = dict(C=C.tolist(), R=R.tolist(), fx=float(fx * 2), inliers=int(n), err=-1.0, W=2000, H=1500)
    r = solve(S, tp, C, R, fx, iters=3, log=lambda m: print(m, flush=True))   # refine against the splat if possible
    if r and r['inliers'] >= 20: best = r
    json.dump(best, open(os.path.join(HERE, f'pose_{target}.json'), 'w'), indent=1)
    ren, dep, acc = sr.render(S, np.array(best['C']), np.array(best['R']), best['fx'] / 2, W, H)
    yy, xx = np.mgrid[0:H, 0:W]; chk = ((yy // 60 + xx // 60) % 2 == 0) & (acc > 0.3)
    ov = tp / 255.0; ov[chk] = ren[chk]
    Image.fromarray((ov * 255).astype(np.uint8)).save(os.path.join(HERE, f'reg_{target}.jpg'), quality=85)
    print(target, 'saved')
