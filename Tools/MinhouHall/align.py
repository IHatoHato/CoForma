import sys, math, pickle, zlib, struct
pts = pickle.load(open('pts.pkl', 'rb'))

def jacobi(A):
    A = [r[:] for r in A]; V = [[1.0 if i == j else 0.0 for j in range(3)] for i in range(3)]
    for _ in range(100):
        p, q = max(((i, j) for i in range(3) for j in range(i + 1, 3)), key=lambda t: abs(A[t[0]][t[1]]))
        if abs(A[p][q]) < 1e-12: break
        th = 0.5 * math.atan2(2 * A[p][q], A[q][q] - A[p][p]); c, s = math.cos(th), math.sin(th)
        for k in range(3):
            akp, akq = A[k][p], A[k][q]; A[k][p] = c * akp - s * akq; A[k][q] = s * akp + c * akq
        for k in range(3):
            apk, aqk = A[p][k], A[q][k]; A[p][k] = c * apk - s * aqk; A[q][k] = s * apk + c * aqk
        for k in range(3):
            vkp, vkq = V[k][p], V[k][q]; V[k][p] = c * vkp - s * vkq; V[k][q] = s * vkp + c * vkq
    return [A[i][i] for i in range(3)], [[V[k][i] for k in range(3)] for i in range(3)]

def plane(P):
    m = [sum(p[k] for p in P) / len(P) for k in range(3)]
    C = [[sum((p[i] - m[i]) * (p[j] - m[j]) for p in P) / len(P) for j in range(3)] for i in range(3)]
    w, v = jacobi(C); i = min(range(3), key=lambda k: w[k]); return m, v[i]

green = [p for p in pts if p[4] > p[3] * 1.08 and p[4] > p[5] * 1.15 and p[4] > 0.3]
print('green', len(green))
# robust: iterate plane fit, trimming outliers
P = green
for it in range(4):
    m, nrm = plane(P)
    d = sorted(abs(sum((p[k] - m[k]) * nrm[k] for k in range(3))) for p in P)
    th = d[int(len(d) * 0.7)]
    P = [p for p in P if abs(sum((p[k] - m[k]) * nrm[k] for k in range(3))) <= th]
    print(it, m, nrm, th)
# orient normal so the building (majority non-green mass) is on positive side
side = sum(1 for p in pts[::50] if sum((p[k] - m[k]) * nrm[k] for k in range(3)) > 0)
if side < len(pts[::50]) / 2: nrm = [-x for x in nrm]
up = nrm
ref = [1, 0, 0] if abs(up[0]) < 0.9 else [0, 0, 1]
ax = [ref[k] - up[k] * sum(ref[j] * up[j] for j in range(3)) for k in range(3)]
L = math.sqrt(sum(x * x for x in ax)); ax = [x / L for x in ax]
az = [ax[1] * up[2] - ax[2] * up[1], ax[2] * up[0] - ax[0] * up[2], ax[0] * up[1] - ax[1] * up[0]]
T = []
for p in pts:
    d = [p[k] - m[k] for k in range(3)]
    T.append((sum(d[k] * ax[k] for k in range(3)), sum(d[k] * up[k] for k in range(3)), sum(d[k] * az[k] for k in range(3)), p[3], p[4], p[5]))
# building points: above ground 0.8..8 and not green and not too bright sky
B = [t for t in T if 0.8 < t[1] < 9 and not (t[4] > t[3] * 1.08 and t[4] > t[5] * 1.1)]
dark = [t for t in B if (t[3] + t[4] + t[5]) / 3 < 0.35]
print('building', len(B), 'dark', len(dark))
best = None
for a10 in range(0, 900, 5):
    a = math.radians(a10 / 10); c, s = math.cos(a), math.sin(a)
    us = sorted(c * t[0] + s * t[2] for t in dark); vs = sorted(-s * t[0] + c * t[2] for t in dark)
    n = len(us); w = us[int(n * .98)] - us[int(n * .02)]; h = vs[int(n * .98)] - vs[int(n * .02)]
    if best is None or w * h < best[0]: best = (w * h, a10 / 10, w, h)
print('best rect', best)
a = math.radians(best[1]); c, s = math.cos(a), math.sin(a)
R = [(c * t[0] + s * t[2], t[1], -s * t[0] + c * t[2], t[3], t[4], t[5]) for t in T]
pickle.dump({'pts': R, 'm': m, 'up': up, 'ax': ax, 'az': az, 'ang': best[1]}, open('aligned.pkl', 'wb'))
