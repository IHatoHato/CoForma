"""Project registered photos onto the OBJ atlas and write MinhouHall_Baked.obj/.mtl + texture."""
import sys, os, json, pickle, numpy as np, cv2
from PIL import Image
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import splatrender as sr
ROOT = os.path.join(HERE, '..')
PHOTOS = os.path.join(ROOT, 'Photos_2000')
TEX = r'E:/Unity/CoForma/Assets/CoForma/Models/MinhouHall/Textures'
OUT_DIR = r'E:/Unity/CoForma/Assets/CoForma/Models/MinhouHall'
OCC_TOL = 0.45          # metres: texel counts as occluded if splat surface is this much closer
SHARP = 4.0             # weight sharpening (higher = closer to best-view selection)

A = np.load(os.path.join(HERE, 'atlas.npz')); SIZE = int(A['size'])
fidmap, pos, nrm, origuv = A['fidmap'], A['pos'], A['nrm'], A['origuv']
mesh = pickle.load(open(os.path.join(HERE, 'mesh.pkl'), 'rb'))
faces, V, VT, uvs = mesh['faces'], mesh['V'], mesh['VT'], mesh['uvs']
poses = json.load(open(os.path.join(HERE, 'poses.json')))
valid = fidmap >= 0
ys, xs = np.nonzero(valid)
P = pos[ys, xs].astype(np.float64); N = nrm[ys, xs].astype(np.float64)
print('texels', len(P), 'photos', sorted(poses))

# ---- procedural fallback colour per texel
MAT_TEX = {'Wood_Dark': 'wood_dark', 'Wood_Planks': 'wood_planks', 'Plaster': 'plaster', 'Roof_Tile': 'roof_tile',
           'Roof_Under': 'rafters', 'Stone_Wall': 'stone_herringbone', 'Stone_Top': 'stone_slab', 'Stone_Base': 'stone_slab',
           'Lattice': 'lattice', 'Plaster_Ridge': 'plaster'}
MAT_COL = {'Red_Paper': (0.75, 0.08, 0.06), 'Interior_Dark': (0.08, 0.06, 0.05), 'Tassel_Gold': (0.95, 0.75, 0.15)}
fmat = np.array([f[1] for f in faces]); fgrp = np.array([f[0] for f in faces])
tmat = fmat[fidmap[ys, xs]]; tgrp = fgrp[fidmap[ys, xs]]
tkey = np.char.add(np.char.add(tgrp, '/'), tmat)          # tint key: group/material
WHITE_PLASTER = {'Gable', 'Balcony'}                        # surfaces that really are white lime plaster
fallback = np.zeros((len(P), 3), np.float32)
ouv = origuv[ys, xs]
for m in np.unique(tmat):
    sel = tmat == m
    if m in MAT_TEX:
        img = np.asarray(Image.open(os.path.join(TEX, MAT_TEX[m] + '.png')).convert('RGB'), np.float32) / 255
        h, w = img.shape[:2]
        u = (ouv[sel, 0] % 1) * w; v = (1 - ouv[sel, 1] % 1) * h
        fallback[sel] = img[np.clip(v.astype(int), 0, h - 1), np.clip(u.astype(int), 0, w - 1)]
        if m == 'Plaster_Ridge': fallback[sel] *= 0.85
        if m == 'Plaster':   # model 'Plaster' walls are mostly timber in reality -> wood planks base (except gables/upper panels)
            wood = np.asarray(Image.open(os.path.join(TEX, 'wood_planks.png')).convert('RGB'), np.float32) / 255
            sw = sel & ~np.isin(tgrp, list(WHITE_PLASTER))
            uw = (ouv[sw, 0] * 2.0 / 1.2 % 1) * wood.shape[1]; vw = (1 - ouv[sw, 1] * 2.0 / 1.2 % 1) * wood.shape[0]
            fallback[sw] = wood[np.clip(vw.astype(int), 0, wood.shape[0] - 1), np.clip(uw.astype(int), 0, wood.shape[1] - 1)]
    else:
        fallback[sel] = MAT_COL.get(m, (0.5, 0.5, 0.5))

# ---- photo projection
S = sr.load()
acc = np.zeros((len(P), 3), np.float64); wsum = np.zeros(len(P), np.float64)
best_w = np.zeros(len(P)); per_photo = {}
SKIP_PHOTOS = {'p02'}                             # weakly registered (24 inliers) -> not used on walls
ROOF_GROUPS = ['Roof']                            # roof keeps the previous bake's behaviour (all photos, incl. p02)
for name, pz in sorted(poses.items()):
    C = np.array(pz['C']); R = np.array(pz['R']); fx = pz['fx']; Wp, Hp = pz['W'], pz['H']
    photo = np.asarray(Image.open(os.path.join(PHOTOS, name + '.jpg')).convert('RGB'), np.float32) / 255
    # hanging lanterns / red couplets in front of walls: mask strong reds plus caps, tassels and strings around them
    rr, gg, bb = photo[..., 0], photo[..., 1], photo[..., 2]
    red = (rr > 0.42) & (rr > 1.55 * gg) & (rr > 1.55 * bb)
    lantern_mask = cv2.dilate(red.astype(np.uint8), cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (51, 51))) > 0
    # splat depth at half resolution for occlusion
    _, dep, accm = sr.render(S, C, R, fx / 2, Wp // 2, Hp // 2)
    # close small holes in the splat (sparse walls) so they are not mistaken for background
    k15 = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (15, 15))
    accm = cv2.morphologyEx(accm.astype(np.float32), cv2.MORPH_CLOSE, k15)
    depf = np.where(np.isfinite(dep), dep, 1e9).astype(np.float32)
    # fill holes (textureless plaster -> sparse splat) with the FARTHEST surrounding surface, so a hole never
    # turns a wall into "occluded" just because a post or lantern string is nearby
    dhole = depf > 1e8                                    # splat hole: depth unknown -> skip depth tests there
    dep = cv2.erode(depf, np.ones((3, 3), np.uint8))      # thin occluders a bit wider
    Pc = (P - C) @ R.T
    z = Pc[:, 2]
    u = fx * Pc[:, 0] / np.maximum(z, 1e-3) + Wp / 2; v = fx * Pc[:, 1] / np.maximum(z, 1e-3) + Hp / 2
    view = C - P; dist = np.linalg.norm(view, axis=1); cosv = np.einsum('ij,ij->i', N, view) / dist
    ok = (z > 0.5) & (u >= 2) & (u < Wp - 3) & (v >= 2) & (v < Hp - 3) & (cosv > 0.12)
    ui, vi = (u[ok] / 2).astype(int), (v[ok] / 2).astype(int)
    zt = z[ok]; ds = dep[vi, ui]
    hh = dhole[vi, ui]
    occl = (zt > ds + OCC_TOL) & ~hh            # something real is in front of this texel
    nosplat = accm[vi, ui] < 0.35                # photo shows background/sky here
    infront = (zt < ds - 1.6) & ~hh             # model surface floats in front of the real one
    lm = lantern_mask[np.clip(v[ok].astype(int), 0, Hp - 1), np.clip(u[ok].astype(int), 0, Wp - 1)]
    bad = occl | nosplat | infront | lm
    # sky bleeding at silhouettes: dark roof/eave/timber surfaces high up never photograph as bright grey-white
    okk = np.nonzero(ok)[0]
    hi_dark = np.isin(tmat[okk], ['Roof_Tile', 'Roof_Under', 'Wood_Dark', 'Lattice']) & (P[okk, 1] > 3.0)
    pc = photo[np.clip(v[okk].astype(int), 0, Hp - 1), np.clip(u[okk].astype(int), 0, Wp - 1)]
    skyish = hi_dark & (pc.mean(1) > 0.55) & (np.ptp(pc, axis=1) < 0.18)
    bad = bad | skyish | np.isin(tgrp[okk], ['Ridge'])   # thin ridge ornaments: projection unreliable -> material colour
    okidx = np.nonzero(ok)[0][~bad]
    if os.environ.get('BAKE_DEBUG') == name:   # reason map: green ok, red occluded, blue background, yellow in-front, magenta sky
        dbg = np.zeros((SIZE, SIZE, 3), np.uint8); rc = np.zeros((len(okk), 3), np.uint8); rc[:] = (0, 200, 0)
        rc[skyish] = (255, 0, 255); rc[infront] = (255, 220, 0); rc[nosplat] = (0, 80, 255); rc[occl] = (230, 0, 0)
        dbg[ys[okk], xs[okk]] = rc
        Image.fromarray(dbg).save(os.path.join(HERE, 'diag_reasons.png'))
    print('   rejected: occluded %d, background %d, model-in-front %d' % (occl.sum(), (nosplat & ~occl).sum(), (infront & ~nosplat).sum()))
    # weight: viewing angle, resolution (pixels per metre), distance from image border
    res = fx / dist[okidx]
    edge = np.minimum.reduce([u[okidx], Wp - u[okidx], v[okidx], Hp - v[okidx]]) / (0.12 * Wp)
    w = (cosv[okidx] ** 2) * np.clip(res / 100.0, 0, 1.5) * np.clip(edge, 0, 1) ** 2
    uu, vv = u[okidx], v[okidx]
    x0 = np.floor(uu).astype(int); y0 = np.floor(vv).astype(int); fx_ = (uu - x0)[:, None]; fy_ = (vv - y0)[:, None]
    col = (photo[y0, x0] * (1 - fx_) * (1 - fy_) + photo[y0, x0 + 1] * fx_ * (1 - fy_)
           + photo[y0 + 1, x0] * (1 - fx_) * fy_ + photo[y0 + 1, x0 + 1] * fx_ * fy_)
    if name in SKIP_PHOTOS:                       # skipped photos only contribute to the roof
        keep_r = np.isin(tgrp[okidx], ROOF_GROUPS); okidx, col, w = okidx[keep_r], col[keep_r], w[keep_r]
    per_photo[name] = (okidx.astype(np.int32), (np.clip(col, 0, 1) * 255).astype(np.uint8), w.astype(np.float32))
    print(name, 'texels seen', len(okidx), 'occluded', int(occl.sum()), flush=True)

# ---- exposure harmonisation: per-photo RGB gain toward the weighted consensus (2 rounds)
gains = {n: np.ones(3) for n in per_photo}
for rnd in range(2):
    acc[:] = 0; wsum[:] = 0
    for n, (idx, col8, w) in per_photo.items():
        col = col8.astype(np.float32) / 255
        ww = w ** SHARP; acc[idx] += col * gains[n] * ww[:, None]; wsum[idx] += ww
    cons = acc / np.maximum(wsum, 1e-12)[:, None]
    for n, (idx, col8, w) in per_photo.items():
        col = col8.astype(np.float32) / 255
        m = wsum[idx] > 0
        a = (col[m] * gains[n]).mean(0); b = cons[idx][m].mean(0)
        gains[n] = gains[n] * np.clip(b / np.maximum(a, 1e-4), 0.8, 1.25)
print('gains', {n: np.round(g, 3).tolist() for n, g in gains.items()})
# ---- best-view selection per flat surface: one photo per plane (no texel-wise mixing -> no mottling)
nq0 = np.round(N * 20).astype(np.int32); dq0 = np.round(np.einsum('ij,ij->i', P, N) / 0.02).astype(np.int32)
mid0 = np.unique(tmat, return_inverse=True)[1]
_, grp0 = np.unique(np.stack([nq0[:, 0], nq0[:, 1], nq0[:, 2], dq0, mid0], 1), axis=0, return_inverse=True); grp0 = grp0.ravel()
G = grp0.max() + 1; names = sorted(per_photo)
no_photo = ~np.isin(tgrp, ['Walls'] + ROOF_GROUPS)   # photo texture on the large flat walls (+ roof as in the previous bake); thin parts, gables, roof, platform use clean tinted materials
score = np.zeros((G, len(names)))
for j, n in enumerate(names):
    idx, col8, w = per_photo[n]
    score[:, j] = np.bincount(grp0[idx], weights=w * ~no_photo[idx], minlength=G)
rank = np.argsort(np.argsort(-score, axis=1), axis=1)          # 0 = best photo for that surface
gsize = np.bincount(grp0, minlength=G).astype(float); seen_best = np.zeros(G)
for j, n in enumerate(names):
    idx, col8, w = per_photo[n]; isbest = rank[grp0[idx], j] == 0
    seen_best += np.bincount(grp0[idx[isbest & (w >= 0.05)]], minlength=G)
max_rank = np.full(G, 99)   # holes in the best photo (lanterns, posts in front) are filled from the next-best photos that see them
best_rank = np.full(len(P), 10 ** 6); photo_col = np.zeros((len(P), 3)); wmax = np.zeros(len(P))
for j, n in enumerate(names):
    idx, col8, w = per_photo[n]
    r = rank[grp0[idx], j]
    take = (w >= 0.05) & (r < best_rank[idx]) & (r <= max_rank[grp0[idx]]) & ~no_photo[idx]
    ti = idx[take]
    best_rank[ti] = r[take]; photo_col[ti] = col8[take].astype(np.float32) / 255 * gains[n]; wmax[ti] = w[take]
print('surfaces with photo coverage:', int((score.max(1) > 0).sum()), 'of', G)
# surfaces only partly photographed would turn into patchwork -> use the clean (photo-tinted) material instead
cov_frac = np.bincount(grp0, weights=(wmax >= 0.05).astype(float), minlength=G) / np.maximum(gsize, 1)
partial = cov_frac[grp0] < 0.6
photo_dropped = partial & (wmax > 0)
tint_col = photo_col.copy(); tint_w = wmax.copy()          # keep for material tinting statistics
wmax[partial] = 0
print('surfaces kept photographic: %d, dropped as partial: %d' % (int(((cov_frac >= 0.6) & (score.max(1) > 0)).sum()), int(((cov_frac < 0.6) & (score.max(1) > 0)).sum())))
# recolour the procedural fallback per material so uncovered areas match the photographed ones
alpha = np.clip(wmax / 0.25, 0, 1)[:, None]
strong = alpha[:, 0] > 0.9
# ---- gap filling per flat surface (plane + material): spread photo colour from covered texels (push-pull),
#      keeping the procedural texture only as fine detail, so no procedural/grey patches remain.
from collections import defaultdict
def pushpull(col, w):
    """Fill holes of a weighted image by pyramid push-pull. col (h,w,3), w (h,w) in [0,1]."""
    pyr = [(col * w[..., None], w)]
    while min(pyr[-1][1].shape) > 1:
        c, ww = pyr[-1]; h, wd = ww.shape
        h2, w2 = max(1, (h + 1) // 2), max(1, (wd + 1) // 2)
        cp = cv2.resize(np.pad(c, ((0, h2 * 2 - h), (0, w2 * 2 - wd), (0, 0))), (w2, h2), interpolation=cv2.INTER_AREA) * 4
        wp = cv2.resize(np.pad(ww, ((0, h2 * 2 - h), (0, w2 * 2 - wd))), (w2, h2), interpolation=cv2.INTER_AREA) * 4
        if wp.ndim == 1: wp = wp.reshape(h2, w2)
        cp = cp.reshape(h2, w2, 3)
        norm = np.maximum(wp, 1e-6)
        pyr.append((cp / norm[..., None] * np.minimum(wp, 1)[..., None], np.minimum(wp, 1)))
    c, ww = pyr[-1]; cur = c / np.maximum(ww, 1e-6)[..., None]
    for c, ww in reversed(pyr[:-1]):
        h, wd = ww.shape
        up = cv2.resize(cur, (wd, h), interpolation=cv2.INTER_LINEAR).reshape(h, wd, 3)
        own = c / np.maximum(ww, 1e-6)[..., None]
        cur = own * ww[..., None] + up * (1 - ww[..., None])
    return cur

fid_t = fidmap[ys, xs]
known = alpha[:, 0] >= 0.5
# robust per-material tint of the procedural texture (median photo colour / median procedural colour)
mat_gain = {}
for m in np.unique(tmat):
    s = (tmat == m) & known & ~np.isin(tgrp, list(WHITE_PLASTER))
    if s.sum() >= 500: mat_gain[m] = np.clip(np.median(photo_col[s], 0) / np.maximum(np.median(fallback[s], 0), 1e-3), 0.4, 1.8)
for key in np.unique(tkey):
    sel = tkey == key; g_, m = key.split('/', 1)
    if g_ == 'Platform': continue                     # keep the clean stone texture untinted
    if m == 'Roof_Tile':
        lum = fallback[sel].mean(1, keepdims=True); fallback[sel] = lum * np.array([0.78, 0.77, 0.75]); continue
    s = sel & known
    if s.sum() < 500:
        if g_ not in WHITE_PLASTER and m in mat_gain: fallback[sel] *= mat_gain[m]
        continue
    g = np.clip(np.median(photo_col[s], 0) / np.maximum(np.median(fallback[s], 0), 1e-3), 0.4, 1.8)
    if g_ in WHITE_PLASTER and m == 'Plaster': g = np.clip(g, 0.85, 1.1)          # real gables/panels are white lime
    if m in ('Wood_Dark', 'Roof_Under', 'Wood_Planks'): g = np.minimum(g, 1.2)     # dark timber never brighter than its texture
    fallback[sel] *= g
    print('fallback tint %-22s gain %s (from %d texels)' % (key, np.round(g, 2), s.sum()))
# group texels by plane
nq = np.round(N * 20).astype(np.int32); dq = np.round(np.einsum('ij,ij->i', P, N) / 0.02).astype(np.int32)
mat_id = np.unique(tmat, return_inverse=True)[1]
keys = np.stack([nq[:, 0], nq[:, 1], nq[:, 2], dq, mat_id], 1)
_, grp = np.unique(keys, axis=0, return_inverse=True); grp = grp.ravel()
order = np.argsort(grp, kind='stable'); bounds = np.flatnonzero(np.diff(grp[order])) + 1
fill = fallback.copy(); n_filled = 0
TEXEL = float(A['texel'])
for gidx in np.split(order, bounds):
    kn = known[gidx]
    if kn.sum() < 20: continue
    n = N[gidx[0]]; t = np.cross([0, 1, 0], n)
    if np.linalg.norm(t) < 1e-3: t = np.array([1.0, 0, 0])
    t /= np.linalg.norm(t); b = np.cross(n, t)
    gu = np.round(P[gidx] @ t / TEXEL).astype(int); gv = np.round(P[gidx] @ b / TEXEL).astype(int)
    gu -= gu.min(); gv -= gv.min()
    if gu.max() > 3000 or gv.max() > 3000: continue
    cw = np.zeros((gv.max() + 1, gu.max() + 1), np.float32); cc = np.zeros(cw.shape + (3,), np.float32)
    wk = alpha[gidx, 0] * kn
    cc[gv, gu] = photo_col[gidx] * wk[:, None]; cw[gv, gu] = wk
    cc = cc / np.maximum(cw, 1e-6)[..., None]
    med = cv2.medianBlur((np.clip(cc, 0, 1) * 255).astype(np.uint8), 5).astype(np.float32) / 255
    spk = (np.abs(cc - med).mean(2) > 0.12) & (cw > 0)
    cc[spk] = med[spk]
    photo_col[gidx] = np.where((cw[gv, gu] > 0)[:, None], cc[gv, gu], photo_col[gidx])   # write despeckled colour back
    filled_img = pushpull(cc, cw)
    # small holes (behind real posts, lantern strings): local edge-based inpainting instead of wide averaging
    hole = (cw < 0.5).astype(np.uint8)
    # nearest real texel colour (no white/dark averaging -> no grey), lightly smoothed only inside the hole
    from scipy.ndimage import distance_transform_edt as _edt0
    _, (iy, ix) = _edt0(hole, return_indices=True)
    inp = cc[iy, ix]
    inp_s = cv2.GaussianBlur(inp, (5, 5), 0)
    inp = np.where(hole[..., None] > 0, inp_s, inp)
    from scipy.ndimage import distance_transform_edt as _edt
    dsmall = _edt(hole) * TEXEL
    blend = np.clip((dsmall - 0.2) / 0.15, 0, 1)[..., None]          # <=0.2 m: inpaint, >=0.35 m: push-pull
    filled_img = inp * (1 - blend) + filled_img * blend
    base = filled_img[gv, gu]
    from scipy.ndimage import distance_transform_edt
    dist_t = distance_transform_edt(cw < 0.5)[gv, gu] * TEXEL          # metres to nearest photo-covered texel
    ramp = np.clip((dist_t - 0.4) / 0.5, 0, 1)[:, None]                 # beyond ~0.9 m use the tinted material
    # keep procedural texture as detail (luminance ratio to its own local mean) on the photo-spread part
    fb = fallback[gidx]; lum = fb.mean(1); detail = np.clip(lum / max(np.median(lum), 1e-3), 0.75, 1.25)
    fill[gidx] = base * detail[:, None] * (1 - ramp) + fb * ramp
    n_filled += (~kn).sum()
print('gap-filled texels from neighbouring photo colour:', n_filled)
final = photo_col * alpha + fill * (1 - alpha)
print('photo-covered texels: %.1f%% (strong %.1f%%)' % (100 * (wmax > 0).mean(), 100 * (alpha[:, 0] > 0.99).mean()))

atlas = np.zeros((SIZE, SIZE, 3), np.float32); atlas[ys, xs] = final
# dilate into gutters
filled = valid.copy().astype(np.uint8)
for _ in range(4):
    blur = cv2.blur(atlas * filled[..., None], (3, 3)); cnt = cv2.blur(filled.astype(np.float32), (3, 3))
    grow = (filled == 0) & (cnt > 0)
    atlas[grow] = blur[grow] / cnt[grow][:, None]; filled[grow] = 1
Image.fromarray((np.clip(atlas, 0, 1) * 255).astype(np.uint8)).save(os.path.join(OUT_DIR, 'Textures', 'MinhouHall_baked.jpg'), quality=92)
cov = (np.clip(wmax / 0.25, 0, 1) * 255).astype(np.uint8); cimg = np.zeros((SIZE, SIZE), np.uint8); cimg[ys, xs] = cov
Image.fromarray(cimg).resize((1024, 1024)).save(os.path.join(HERE, 'coverage.png'))
diag = np.zeros((SIZE, SIZE, 3), np.uint8); a = np.clip(wmax / 0.25, 0, 1)
diag[ys, xs] = np.stack([(1 - a) * 230, a * 200 + 30, np.full_like(a, 30)], 1).astype(np.uint8)
Image.fromarray(diag).save(os.path.join(HERE, 'diag_source.png'))

# ---- write baked OBJ (atlas UVs for baked faces, original UVs/materials for the rest)
with open(os.path.join(OUT_DIR, 'MinhouHall_Baked.obj'), 'w', encoding='utf-8') as f:
    f.write('# Minhou hall - photo-projected texture atlas (2.5 cm/texel)\nmtllib MinhouHall_Baked.mtl\n')
    for p in V: f.write('v %.4f %.4f %.4f\n' % tuple(p))
    vt_lines = []; face_lines = {}
    for fid, (g, m, vi, ti) in enumerate(faces):
        if fid in uvs:
            base = len(vt_lines)
            for uv in uvs[fid]: vt_lines.append(uv)
            key = (g, 'Baked'); idx = [(a + 1, base + k + 1) for k, a in enumerate(vi)]
        else:
            base = len(vt_lines)
            for t in ti: vt_lines.append(VT[t])
            key = (g, m); idx = [(a + 1, base + k + 1) for k, a in enumerate(vi)]
        face_lines.setdefault(key, []).append(idx)
    for uv in vt_lines: f.write('vt %.6f %.6f\n' % (uv[0], uv[1]))
    lastg = None
    for (g, m), F in face_lines.items():
        if g != lastg: f.write('o %s\n' % g); lastg = g
        f.write('usemtl %s\n' % m)
        for idx in F: f.write('f ' + ' '.join('%d/%d' % ab for ab in idx) + '\n')
src_mtl = open(os.path.join(OUT_DIR, 'MinhouHall.mtl')).read()
open(os.path.join(OUT_DIR, 'MinhouHall_Baked.mtl'), 'w').write(
    src_mtl + '\nnewmtl Baked\nKa 0 0 0\nKd 1 1 1\nKs 0.02 0.02 0.02\nNs 10\nd 1\nillum 2\nmap_Kd Textures/MinhouHall_baked.jpg\n')
print('wrote baked OBJ + texture')
