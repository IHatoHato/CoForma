"""Procedural model of the Minhou timber hall (歇山 roof, raised stone platform).
Coordinates: metres, Y up, long axis X (27.6 m post spacing), front facade faces -Z.
Writes OBJ + MTL + procedural textures into OUT dir."""
import math, os, sys, random
OUT = sys.argv[1]
os.makedirs(os.path.join(OUT, 'Textures'), exist_ok=True)

# ---------------------------------------------------------------- dimensions (from splat)
PLAT_H = 0.5
PX, PZ = 13.8, 5.75              # post rectangle half extents (v2: depth 11.5 m measured from splat)
Z_SHIFT = 1.25                   # v2: building centre line is at z=+1.25 (front posts -4.5, back posts +7.0)
BAYS_X = [2.6, 2.6, 2.6, 3.8, 3.8, 3.8, 2.8, 2.8, 2.8]   # v2: posts on the open-hall edges (-6.0, +5.4)
POSTS_Z_END = [-5.75, -2.75, 0.15, 3.15, 5.75]
WALL_FRONT_Z, WALL_BACK_Z, WALL_END_X = -5.45, 5.75, 12.6
WALL_END_XR_LOW = 13.6            # v2: at the +X (railing) end the ground-floor wall is flush with the posts
RX0, RX1, RECESS_Z = -6.0, 5.4, -2.75   # v2: open entrance hall (local z; real z = -1.5)
BALC_Y = 2.25
DRESS = False                    # v2: no procedural window/door/dado overlays - real facade comes from the photos
# roof
EX, EZ = 15.0, 7.95              # eave half extents (x = ends, z = long sides)
LR = 10.1                        # half length of main ridge / gable plane
OV = 0.45                        # gable overhang of the side slopes
HE, HR = 3.7, 6.3                # long-side eave height, ridge height
TE = 0.65                        # fraction of rise where hip slope meets gable
L_END, L_CORNER = 0.1, 0.4       # eave lift at end centre / corners
RT = 0.16                        # roof thickness

xs = [-PX]
for b in BAYS_X: xs.append(xs[-1] + b)
POSTS_X = xs

# ---------------------------------------------------------------- mesh builder
class Mesh:
    def __init__(s): s.v = []; s.vt = []; s.groups = []  # (name, mat, faces[(vi..),(ti..)])
    def group(s, name, mat):
        if not s.groups or s.groups[-1][0] != name or s.groups[-1][1] != mat:
            s.groups.append([name, mat, []])
        return s.groups[-1][2]
M = Mesh()
CUR = ['Misc']
TEX_SCALE = {'Wood_Dark': 1.0, 'Wood_Planks': 1.2, 'Plaster': 2.0, 'Roof_Tile': 1.0, 'Roof_Under': 1.0,
             'Stone_Wall': 1.5, 'Stone_Top': 2.0, 'Stone_Base': 0.8, 'Lattice': 1.0, 'Lantern_Red': 1.0,
             'Tassel_Gold': 1.0, 'Plaster_Ridge': 1.0, 'Interior_Dark': 1.0, 'Red_Paper': 1.0}

def sub(a, b): return (a[0] - b[0], a[1] - b[1], a[2] - b[2])
def add(a, b): return (a[0] + b[0], a[1] + b[1], a[2] + b[2])
def mul(a, k): return (a[0] * k, a[1] * k, a[2] * k)
def dot(a, b): return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
def cross(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
def norm(a):
    l = math.sqrt(dot(a, a)) or 1.0; return (a[0] / l, a[1] / l, a[2] / l)
def newell(P):
    n = [0, 0, 0]
    for i in range(len(P)):
        a, b = P[i], P[(i + 1) % len(P)]
        n[0] += (a[1] - b[1]) * (a[2] + b[2]); n[1] += (a[2] - b[2]) * (a[0] + b[0]); n[2] += (a[0] - b[0]) * (a[1] + b[1])
    return norm(n)

def face(P, mat, out=None, uv=None):
    """Polygon P (list of xyz). If out given, winding is fixed so the normal agrees with out."""
    n = newell(P)
    if out is not None and dot(n, out) < 0:
        P = P[::-1]; n = mul(n, -1)
        if uv: uv = uv[::-1]
    if uv is None:
        up = (0, 1, 0)
        t = cross(up, n)
        if dot(t, t) < 1e-6: t = (1, 0, 0)
        t = norm(t); b = cross(n, t)
        k = 1.0 / TEX_SCALE.get(mat, 1.0)
        uv = [(dot(p, t) * k, dot(p, b) * k) for p in P]
    vi = []; ti = []
    for p, q in zip(P, uv):
        M.v.append((p[0], p[1], p[2] + Z_SHIFT)); M.vt.append(q); vi.append(len(M.v)); ti.append(len(M.vt))
    M.group(CUR[0], mat).append((vi, ti))

def box(c0, c1, mat, mats=None, skip=()):
    (x0, y0, z0), (x1, y1, z1) = c0, c1
    x0, x1 = min(x0, x1), max(x0, x1); y0, y1 = min(y0, y1), max(y0, y1); z0, z1 = min(z0, z1), max(z0, z1)
    F = {'+x': ([(x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (x1, y0, z1)], (1, 0, 0)),
         '-x': ([(x0, y0, z0), (x0, y1, z0), (x0, y1, z1), (x0, y0, z1)], (-1, 0, 0)),
         '+y': ([(x0, y1, z0), (x1, y1, z0), (x1, y1, z1), (x0, y1, z1)], (0, 1, 0)),
         '-y': ([(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1)], (0, -1, 0)),
         '+z': ([(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)], (0, 0, 1)),
         '-z': ([(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0)], (0, 0, -1))}
    for k, (P, o) in F.items():
        if k in skip: continue
        face(P, (mats or {}).get(k, mat), o)

def beam(p0, p1, w, h, mat, upv=(0, 1, 0)):
    """Oriented box from p0 to p1, width w, height h (centred on the axis)."""
    d = norm(sub(p1, p0)); s = cross(d, upv)
    if dot(s, s) < 1e-6: s = cross(d, (1, 0, 0))
    s = norm(s); u = norm(cross(s, d))
    C = []
    for p in (p0, p1):
        for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
            C.append(add(p, add(mul(s, a * w / 2), mul(u, b * h / 2))))
    ctr = mul(add(p0, p1), 0.5)
    quads = [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
    for q in quads:
        P = [C[i] for i in q]; fc = mul(add(add(P[0], P[1]), add(P[2], P[3])), 0.25)
        face(P, mat, sub(fc, ctr))

def cylinder(c, r, h, mat, seg=12, r2=None, caps=True):
    r2 = r if r2 is None else r2
    x, y, z = c
    for i in range(seg):
        a0, a1 = 2 * math.pi * i / seg, 2 * math.pi * (i + 1) / seg
        P = [(x + r * math.cos(a0), y, z + r * math.sin(a0)), (x + r * math.cos(a1), y, z + r * math.sin(a1)),
             (x + r2 * math.cos(a1), y + h, z + r2 * math.sin(a1)), (x + r2 * math.cos(a0), y + h, z + r2 * math.sin(a0))]
        am = (a0 + a1) / 2
        face(P, mat, (math.cos(am), 0, math.sin(am)),
             uv=[(i / seg * 2 * math.pi * r, 0), ((i + 1) / seg * 2 * math.pi * r, 0), ((i + 1) / seg * 2 * math.pi * r, h), (i / seg * 2 * math.pi * r, h)])
    if caps:
        face([(x + r2 * math.cos(2 * math.pi * i / seg), y + h, z + r2 * math.sin(2 * math.pi * i / seg)) for i in range(seg)], mat, (0, 1, 0))
        face([(x + r * math.cos(2 * math.pi * i / seg), y, z + r * math.sin(2 * math.pi * i / seg)) for i in range(seg)], mat, (0, -1, 0))

def ellipsoid(c, rx, ry, mat, seg=10, rings=6):
    x, y, z = c
    def pt(i, j):
        th = math.pi * j / rings; ph = 2 * math.pi * i / seg
        return (x + rx * math.sin(th) * math.cos(ph), y + ry * math.cos(th), z + rx * math.sin(th) * math.sin(ph))
    for j in range(rings):
        for i in range(seg):
            P = [pt(i, j), pt(i + 1, j), pt(i + 1, j + 1), pt(i, j + 1)]
            if j == 0: P = [P[0], P[2], P[3]]
            elif j == rings - 1: P = P[:3]
            fc = mul(add(add(P[0], P[1]), P[-1]), 1 / 3)
            face(P, mat, sub(fc, c), uv=[(i / seg, j / rings), ((i + 1) / seg, j / rings), ((i + 1) / seg, (j + 1) / rings), (i / seg, (j + 1) / rings)][:len(P)])

# ---------------------------------------------------------------- roof surface
def P_rise(t): return HE + (HR - HE) * (t ** 1.4)
def lift_side(t, s): return (1 - min(t / TE, 1)) ** 1.5 * L_CORNER * abs(s) ** 3
def lift_end(t, s): return (1 - min(t / TE, 1)) ** 1.5 * (L_END + (L_CORNER - L_END) * abs(s) ** 3)
def side_xmax(t):
    return EX - (EX - LR) * t / TE if t < TE else LR + OV
def side_pt(t, s, sign):   # long slopes: sign=-1 front (-z), +1 back
    xm = side_xmax(t)
    return (s * xm, P_rise(t) + lift_side(t, s), sign * EZ * (1 - t))
def end_pt(t, s, sign):    # hip end slopes at +-x, t in [0,TE]
    x = EX - (EX - LR) * t / TE
    return (sign * x, P_rise(t) + lift_end(t, s), s * EZ * (1 - t))

def roof_height(x, z):
    """Top-surface roof height above point (x,z) (used to size posts/walls)."""
    ts = 1 - abs(z) / EZ
    if ts < 0: return None
    if abs(x) <= (side_xmax(ts) if ts < TE else LR) + 1e-9:
        s = x / side_xmax(ts)
        return P_rise(ts) + lift_side(ts, max(-1, min(1, s)))
    te = TE * (EX - abs(x)) / (EX - LR)
    if te < 0: return None
    s = z / (EZ * (1 - te))
    return P_rise(te) + lift_end(te, max(-1, min(1, s)))
def roof_under(x, z): h = roof_height(x, z); return None if h is None else h - RT

def surface(fn, nt, ns, t0, t1, mat_top, mat_bot, sign_out_y=1):
    G = [[fn(t0 + (t1 - t0) * i / nt, -1 + 2 * j / ns) for j in range(ns + 1)] for i in range(nt + 1)]
    for i in range(nt):
        for j in range(ns):
            P = [G[i][j], G[i][j + 1], G[i + 1][j + 1], G[i + 1][j]]
            face(P, mat_top, (0, 1, 0))
            face([(p[0], p[1] - RT, p[2]) for p in P], mat_bot, (0, -1, 0))
    return G

def edge_strip(pts, out_hint_fn, mat):
    for a, b in zip(pts, pts[1:]):
        P = [a, b, (b[0], b[1] - RT, b[2]), (a[0], a[1] - RT, a[2])]
        face(P, mat, out_hint_fn(a, b))

CUR[0] = 'Roof'
NT, NS = 28, 48
for sign in (-1, 1):
    G = surface(lambda t, s, sg=sign: side_pt(t, s, sg), NT, NS, 0, 1, 'Roof_Tile', 'Roof_Under')
    edge_strip(G[0], lambda a, b, sg=sign: (0, 0, sg), 'Wood_Dark')               # eave fascia
    ite = [i for i in range(NT + 1) if i / NT >= TE - 1e-9]
    for j, sx in ((0, -1), (NS, 1)):                                                # gable verges
        edge_strip([G[i][j] for i in ite[0:] ], lambda a, b, sx=sx: (sx, 0, 0), 'Wood_Dark')
    # step where the side slope flares out to the gable overhang (t just above TE): small vertical closures
for sign in (-1, 1):
    G = surface(lambda t, s, sg=sign: end_pt(t, s, sg), 16, 40, 0, TE, 'Roof_Tile', 'Roof_Under')
    edge_strip(G[0], lambda a, b, sg=sign: (sg, 0, 0), 'Wood_Dark')

# gable pediments (white plaster triangles at x = +-LR)
CUR[0] = 'Gable'
for sx in (-1, 1):
    x = sx * (LR - 0.05)
    zb = EZ * (1 - TE)
    N = 30
    for k in range(N):
        z0 = -zb + 2 * zb * k / N; z1 = -zb + 2 * zb * (k + 1) / N
        y0 = P_rise(TE)
        ya = P_rise(1 - abs(z0) / EZ) - RT; yb = P_rise(1 - abs(z1) / EZ) - RT
        face([(x, y0, z0), (x, y0, z1), (x, yb, z1), (x, ya, z0)], 'Plaster', (sx, 0, 0))
        face([(x - sx * 0.12, y0, z0), (x - sx * 0.12, y0, z1), (x - sx * 0.12, yb, z1), (x - sx * 0.12, ya, z0)], 'Plaster', (-sx, 0, 0))
    # timber king post + tie beams on the gable face
    yk = P_rise(TE)
    beam((x + sx * 0.04, yk, 0), (x + sx * 0.04, HR - RT, 0), 0.22, 0.12, 'Wood_Dark', (1, 0, 0))
    box((x - 0.02, yk, -zb), (x + sx * 0.1, yk + 0.22, zb), 'Wood_Dark')
    ym = yk + (HR - yk) * 0.45
    zm = EZ * (1 - ((ym - HE) / (HR - HE)) ** (1 / 1.4)) - 0.15
    box((x - 0.02, ym, -zm), (x + sx * 0.1, ym + 0.16, zm), 'Wood_Dark')
    for sz in (-1, 1):
        box((x - 0.02, yk, sz * zm * 0.5 - 0.07), (x + sx * 0.1, ym, sz * zm * 0.5 + 0.07), 'Wood_Dark')

# ridges ------------------------------------------------------------------------
CUR[0] = 'Ridge'
xr = LR + OV
box((-xr + 0.2, HR - 0.05, -0.16), (xr - 0.2, HR + 0.34, 0.16), 'Plaster_Ridge', {'+y': 'Roof_Tile'})
for sx in (-1, 1):   # swallowtail ends
    prev = (sx * (xr - 0.3), HR + 0.15, 0)
    for k in range(1, 9):
        u = k / 8
        p = (sx * (xr - 0.3 + 1.3 * u), HR + 0.15 + 0.95 * u ** 2.3, 0)
        w = 0.3 - 0.2 * u; h = 0.38 - 0.25 * u
        beam(prev, p, w, h, 'Plaster_Ridge'); prev = p
    # verge ridges along gable edge
    pts = [side_pt(TE + (1 - TE) * k / 10, sx, sg) for sg in (-1,) for k in range(11)]
    for sg in (-1, 1):
        pts = [side_pt(TE + (1 - TE) * k / 10, sx * 0.985, sg) for k in range(11)]
        for a, b in zip(pts, pts[1:]): beam((a[0], a[1] + 0.12, a[2]), (b[0], b[1] + 0.12, b[2]), 0.22, 0.26, 'Plaster_Ridge')
# hip ridges + upturned corner tips
for sx in (-1, 1):
    for sg in (-1, 1):
        pts = [side_pt(TE * k / 10, sx, sg) for k in range(11)]
        for a, b in zip(pts, pts[1:]): beam((a[0], a[1] + 0.1, a[2]), (b[0], b[1] + 0.1, b[2]), 0.2, 0.22, 'Plaster_Ridge')
        c = pts[0]; d = norm((sx, 0, sg))
        prev = (c[0], c[1] + 0.1, c[2])
        for k in range(1, 5):
            u = k / 4; p = (c[0] + d[0] * 0.7 * u, c[1] + 0.1 + 0.55 * u ** 2, c[2] + d[2] * 0.7 * u)
            beam(prev, p, 0.2 - 0.1 * u, 0.22 - 0.12 * u, 'Plaster_Ridge'); prev = p
# small ridge ornament at centre
box((-0.35, HR + 0.34, -0.12), (0.35, HR + 0.62, 0.12), 'Plaster_Ridge')

# ---------------------------------------------------------------- platform
CUR[0] = 'Platform'
PPX, PPZ = PX + 0.65, PZ + 0.6
box((-PPX, 0, -PPZ), (PPX, PLAT_H - 0.08, PPZ), 'Stone_Wall', {'+y': 'Stone_Top'}, skip=('-y',))
box((-PPX - 0.04, PLAT_H - 0.08, -PPZ - 0.04), (PPX + 0.04, PLAT_H, PPZ + 0.04), 'Stone_Top', skip=('-y',))
for sz in (-1, 1):   # steps front & back
    for k in range(3):
        d = (3 - k) * 0.32; hgt = (k + 1) * PLAT_H / 3
        z0 = sz * PPZ; z1 = sz * (PPZ + d)
        box((-1.9, 0, z0), (1.9, hgt, z1), 'Stone_Top', skip=('-y',))

# ---------------------------------------------------------------- posts, bases, beams
CUR[0] = 'Structure'
posts = set()
for x in POSTS_X:
    posts.add((round(x, 3), -PZ)); posts.add((round(x, 3), PZ))
for z in POSTS_Z_END:
    posts.add((-PX, z)); posts.add((PX, z))
POST_R = 0.15
def post_top(x, z): return roof_under(x, z) - 0.05
for (x, z) in sorted(posts):
    cylinder((x, PLAT_H, z), 0.24, 0.08, 'Stone_Base', 12, 0.27)
    cylinder((x, PLAT_H + 0.08, z), 0.27, 0.16, 'Stone_Base', 12, 0.2)
    top = post_top(x, z)
    cylinder((x, PLAT_H + 0.24, z), POST_R + 0.01, top - PLAT_H - 0.24, 'Wood_Dark', 10, POST_R - 0.01)
# perimeter eave beams (follow roof)
def perim_beam(pts, w=0.18, h=0.28):
    for a, b in zip(pts, pts[1:]): beam(a, b, w, h, 'Wood_Dark')
for sz in (-1, 1):
    N = 40
    pts = [(-PX + 2 * PX * k / N, post_top(-PX + 2 * PX * k / N, sz * PZ) - 0.15, sz * PZ) for k in range(N + 1)]
    perim_beam(pts)
    pts2 = [(p[0], p[1] - 0.55, p[2]) for p in pts]
    perim_beam(pts2, 0.14, 0.18)
for sx in (-1, 1):
    N = 20
    pts = [(sx * PX, post_top(sx * PX, -PZ + 2 * PZ * k / N) - 0.15, -PZ + 2 * PZ * k / N) for k in range(N + 1)]
    perim_beam(pts)
# bracket arms carrying the eave purlin
for (x, z) in sorted(posts):
    if abs(z) == PZ:
        sz = 1 if z > 0 else -1; y = post_top(x, z) - 0.15
        y2 = roof_under(x, sz * (EZ - 0.35)) - 0.1
        beam((x, y, z), (x, y2, sz * (EZ - 0.3)), 0.12, 0.2, 'Wood_Dark')
        beam((x, y - 0.45, z), (x, y - 0.1, z + sz * 0.6), 0.1, 0.14, 'Wood_Dark')
    if abs(x) == PX:
        sx = 1 if x > 0 else -1; y = post_top(x, z) - 0.15
        y2 = roof_under(sx * (EX - 0.35), z) - 0.1
        beam((x, y, z), (sx * (EX - 0.3), y2, z), 0.12, 0.2, 'Wood_Dark')
# eave purlins just under fascia
for sz in (-1, 1):
    N = 40
    pts = [(-EX * 0.93 + 2 * EX * 0.93 * k / N, 0, 0) for k in range(N + 1)]
    pts = [(p[0], roof_under(p[0], sz * (EZ - 0.3)) - 0.08, sz * (EZ - 0.3)) for p in pts]
    perim_beam(pts, 0.14, 0.14)
for sx in (-1, 1):
    N = 20
    zl = EZ * 0.9
    pts = [(sx * (EX - 0.3), roof_under(sx * (EX - 0.3), -zl + 2 * zl * k / N) - 0.08, -zl + 2 * zl * k / N) for k in range(N + 1)]
    perim_beam(pts, 0.14, 0.14)

# ---------------------------------------------------------------- walls
CUR[0] = 'Walls'
T = 0.14
def wall_x(z, x0, x1, out, y0=PLAT_H, top=None, step=0.6):
    """Wall running along X at depth z. out = +1/-1 outward z direction."""
    n = max(1, int(math.ceil((x1 - x0) / step)))
    for k in range(n):
        a = x0 + (x1 - x0) * k / n; b = x0 + (x1 - x0) * (k + 1) / n
        ta = top(a) if top else roof_under(a, z); tb = top(b) if top else roof_under(b, z)
        zo = z; zi = z - out * T
        face([(a, y0, zo), (b, y0, zo), (b, tb, zo), (a, ta, zo)], 'Plaster', (0, 0, out))
        face([(a, y0, zi), (b, y0, zi), (b, tb, zi), (a, ta, zi)], 'Interior_Dark', (0, 0, -out))
        face([(a, ta, zo), (b, tb, zo), (b, tb, zi), (a, ta, zi)], 'Wood_Dark', (0, 1, 0))
    for xe, d in ((x0, -1), (x1, 1)):
        face([(xe, y0, z), (xe, y0, z - out * T), (xe, roof_under(xe, z), z - out * T), (xe, roof_under(xe, z), z)], 'Plaster', (d, 0, 0))
def wall_z(x, z0, z1, out, y0=PLAT_H, step=0.6, y1=None):
    n = max(1, int(math.ceil((z1 - z0) / step)))
    for k in range(n):
        a = z0 + (z1 - z0) * k / n; b = z0 + (z1 - z0) * (k + 1) / n
        ta = roof_under(x, a) if y1 is None else y1; tb = roof_under(x, b) if y1 is None else y1
        xo = x; xi = x - out * T
        face([(xo, y0, a), (xo, y0, b), (xo, tb, b), (xo, ta, a)], 'Plaster', (out, 0, 0))
        face([(xi, y0, a), (xi, y0, b), (xi, tb, b), (xi, ta, a)], 'Interior_Dark', (-out, 0, 0))
        face([(xo, ta, a), (xo, tb, b), (xi, tb, b), (xi, ta, a)], 'Wood_Dark', (0, 1, 0))

# facade dressing helpers (applied on the outer face, protrude slightly)
def dress_x(z, out, x0, x1, kind):
    """kind: 'wall','window','door','bigdoor','lattice_high'"""
    zo = z + out * 0.03
    top = min(roof_under(x0, z), roof_under(x1, z))
    box((x0, PLAT_H, z), (x1, PLAT_H + 1.15, zo), 'Wood_Planks', skip=('-y',))          # wood dado
    if kind == 'door':
        xm = (x0 + x1) / 2
        box((xm - 0.5, PLAT_H, z), (xm + 0.5, PLAT_H + 2.3, zo + out * 0.01), 'Wood_Planks')
        box((xm - 0.6, PLAT_H + 2.3, z), (xm + 0.6, PLAT_H + 2.45, zo + out * 0.03), 'Wood_Dark')
    if kind == 'bigdoor':
        box((x0 + 0.1, PLAT_H, z), (x1 - 0.1, PLAT_H + 2.9, zo + out * 0.01), 'Wood_Planks')
        box((x0 + 0.1, PLAT_H, z), (x1 - 0.1, PLAT_H + 0.3, zo + out * 0.04), 'Wood_Dark')
        box((x0, PLAT_H + 2.9, z), (x1, PLAT_H + 3.05, zo + out * 0.04), 'Wood_Dark')
        xm = (x0 + x1) / 2   # red couplet plaque
        box((xm - 0.45, PLAT_H + 3.1, z), (xm + 0.45, PLAT_H + 3.35, zo + out * 0.05), 'Red_Paper')
    if kind in ('window', 'door_window'):
        xm = (x0 + x1) / 2 + (0.45 if kind == 'door_window' else 0)
        box((xm - 0.5, PLAT_H + 1.25, z), (xm + 0.5, PLAT_H + 2.45, zo + out * 0.02), 'Lattice',
            {'-y': 'Wood_Dark', '+y': 'Wood_Dark', '-x': 'Wood_Dark', '+x': 'Wood_Dark'})
        box((xm - 0.6, PLAT_H + 2.45, z), (xm + 0.6, PLAT_H + 2.55, zo + out * 0.04), 'Wood_Dark')
        box((xm - 0.6, PLAT_H + 1.15, z), (xm + 0.6, PLAT_H + 1.25, zo + out * 0.04), 'Wood_Dark')
    if kind == 'door_window':
        xm = (x0 + x1) / 2 - 0.55
        box((xm - 0.4, PLAT_H, z), (xm + 0.4, PLAT_H + 2.3, zo + out * 0.01), 'Wood_Planks')
    # horizontal timber bands
    box((x0, PLAT_H + 2.75, z), (x1, PLAT_H + 2.95, zo + out * 0.02), 'Wood_Dark')
    # vertical studs at bay edges
    for xe in (x0, x1):
        box((xe - 0.09, PLAT_H, z), (xe + 0.09, top, zo + out * 0.03), 'Wood_Dark')
def dress_z(x, out, z0, z1, kind):
    xo = x + out * 0.03
    top = min(roof_under(x, z0), roof_under(x, z1))
    box((x, PLAT_H, z0), (xo, PLAT_H + 1.15, z1), 'Wood_Planks', skip=('-y',))
    if kind in ('window', 'door_window'):
        zm = (z0 + z1) / 2
        box((x, PLAT_H + 1.25, zm - 0.5), (xo + out * 0.02, PLAT_H + 2.45, zm + 0.5), 'Lattice',
            {'-y': 'Wood_Dark', '+y': 'Wood_Dark', '-z': 'Wood_Dark', '+z': 'Wood_Dark'})
    if kind == 'door':
        zm = (z0 + z1) / 2
        box((x, PLAT_H, zm - 0.5), (xo + out * 0.01, PLAT_H + 2.3, zm + 0.5), 'Wood_Planks')
    box((x, PLAT_H + 2.75, z0), (xo + out * 0.02, PLAT_H + 2.95, z1), 'Wood_Dark')
    for ze in (z0, z1):
        box((x, PLAT_H, ze - 0.09), (xo + out * 0.03, top, ze + 0.09), 'Wood_Dark')

# wall bays along X between WALL_END_X
wx = [-WALL_END_X] + [x for x in POSTS_X if abs(x) < WALL_END_X - 0.3] + [WALL_END_X]
# front wall (with entrance recess in the centre bay)
wall_x(WALL_FRONT_Z, -WALL_END_X, RX0, -1)
wall_x(WALL_FRONT_Z, RX1, WALL_END_X, -1)
wall_z(RX0, WALL_FRONT_Z, RECESS_Z, 1); wall_z(RX1, WALL_FRONT_Z, RECESS_Z, -1)
wall_x(RECESS_Z, RX0, RX1, -1)
# lintel over the recess opening
box((RX0, roof_under(0, WALL_FRONT_Z) - 0.5, WALL_FRONT_Z - 0.02), (RX1, roof_under(0, WALL_FRONT_Z), WALL_FRONT_Z + 0.12), 'Wood_Dark')
# back + end walls
wall_x(WALL_BACK_Z, -WALL_END_X, WALL_END_X, 1)
wall_z(-WALL_END_X, WALL_FRONT_Z, WALL_BACK_Z, -1)
wall_z(WALL_END_XR_LOW, WALL_FRONT_Z, WALL_BACK_Z, 1, y1=BALC_Y - 0.12)              # +X ground floor (flush with posts)
wall_z(WALL_END_X, WALL_FRONT_Z, WALL_BACK_Z, 1, y0=BALC_Y)                             # +X upper floor behind the gallery
wall_x(WALL_FRONT_Z, WALL_END_X, WALL_END_XR_LOW, -1, top=lambda a: BALC_Y - 0.12)
wall_x(WALL_BACK_Z, WALL_END_X, WALL_END_XR_LOW, 1, top=lambda a: BALC_Y - 0.12)

CUR[0] = 'Facade'
front_kinds = ['window', 'door', 'window', None, None, None, 'window', 'door', 'window']
back_kinds = ['window', 'window', 'door', 'window', 'bigdoor', 'window', 'door', 'window', 'window']
for i in (range(len(wx) - 1) if DRESS else []):
    x0, x1 = wx[i], wx[i + 1]
    k = front_kinds[min(i, len(front_kinds) - 1)]
    if k: dress_x(WALL_FRONT_Z, -1, x0, x1, k)
    dress_x(WALL_BACK_Z, 1, x0, x1, back_kinds[min(i, len(back_kinds) - 1)])
# entrance recess: dark open doorway + carved doors
if DRESS:
    box((-1.4, PLAT_H, RECESS_Z - 0.05), (1.4, PLAT_H + 2.9, RECESS_Z - 0.02), 'Interior_Dark')
    box((-1.5, PLAT_H + 2.9, RECESS_Z - 0.08), (1.5, PLAT_H + 3.1, RECESS_Z), 'Wood_Dark')
for xx in ((-1.45, 1.45) if DRESS else ()):
    box((xx - 0.08, PLAT_H, RECESS_Z - 0.08), (xx + 0.08, PLAT_H + 2.9, RECESS_Z), 'Wood_Dark')
    box((xx * 0.75 - 0.06, PLAT_H + 0.3, RECESS_Z - 0.12), (xx * 0.75 + 0.06, PLAT_H + 2.0, RECESS_Z - 0.07), 'Red_Paper')
# end walls: windows on ground floor, gallery above
zw = [WALL_FRONT_Z, -2.75, 0.15, 3.15, WALL_BACK_Z]
for sx in ((-1, 1) if DRESS else ()):
    for i in range(len(zw) - 1):
        dress_z(WALL_END_XR_LOW if sx > 0 else -WALL_END_X, sx, zw[i], zw[i + 1], ['window', 'door', 'window', 'window'][i])

# ---------------------------------------------------------------- end balconies (upper gallery)
CUR[0] = 'Balcony'
for sx in (-1, 1):
    xw, xp = sx * WALL_END_X, sx * PX
    xa, xb = min(xw, xp + sx * 0.1), max(xw, xp + sx * 0.1)
    box((xa, BALC_Y - 0.12, -PZ), (xb, BALC_Y, PZ), 'Wood_Planks')                     # floor
    box((xa, BALC_Y - 0.32, -PZ), (xb, BALC_Y - 0.12, PZ), 'Wood_Dark')               # joist band
    xr_ = xp + sx * 0.05
    box((xr_ - 0.06, BALC_Y + 0.85, -PZ), (xr_ + 0.06, BALC_Y + 0.95, PZ), 'Wood_Dark')  # handrail
    box((xr_ - 0.05, BALC_Y + 0.08, -PZ), (xr_ + 0.05, BALC_Y + 0.14, PZ), 'Wood_Dark')
    z = -PZ + 0.1
    while z < PZ - 0.05:
        box((xr_ - 0.03, BALC_Y + 0.14, z - 0.025), (xr_ + 0.03, BALC_Y + 0.85, z + 0.025), 'Wood_Dark'); z += 0.14
    # side rails on the long faces
    for sz in (-1, 1):
        box((xa, BALC_Y + 0.85, sz * PZ - 0.05), (xb, BALC_Y + 0.95, sz * PZ + 0.05), 'Wood_Dark')
    # lattice frieze under the balcony (as in photos)
    if sx < 0: box((xp - sx * 0.02, BALC_Y - 0.75, -PZ + 0.2), (xp + sx * 0.02, BALC_Y - 0.32, PZ - 0.2), 'Lattice',   # v2: frieze only at the -X (lattice) end
        {'-y': 'Wood_Dark', '+y': 'Wood_Dark', '-z': 'Wood_Dark', '+z': 'Wood_Dark'})
    # upper-floor wall dressing: white panels between timber studs
    for z0 in ((-5.0, -2.4, 0.4, 3.0) if DRESS else ()):
        box((xw, BALC_Y + 0.15, z0 + 0.6), (xw + sx * 0.03, BALC_Y + 1.15, z0 + 2.0), 'Plaster')
    for z0 in ((-5.4, -2.75, 0.15, 3.15, 5.6) if DRESS else ()):
        box((xw, BALC_Y, z0 - 0.08), (xw + sx * 0.04, roof_under(xw, z0), z0 + 0.08), 'Wood_Dark')

# ---------------------------------------------------------------- lanterns
CUR[0] = 'Lanterns'
def lantern_string(x, y_top, z, n=5):
    cylinder((x, y_top - 0.25, z), 0.008, 0.25, 'Wood_Dark', 4, caps=False)
    y = y_top - 0.25
    for k in range(n):
        y -= 0.13; ellipsoid((x, y, z), 0.13, 0.12, 'Lantern_Red', 10, 6); y -= 0.12
        cylinder((x, y - 0.01, z), 0.05, 0.03, 'Tassel_Gold', 6)
        y -= 0.02
    cylinder((x, y - 0.22, z), 0.04, 0.22, 'Tassel_Gold', 6, 0.06)
def big_lantern(x, y_top, z):
    cylinder((x, y_top - 0.3, z), 0.01, 0.3, 'Wood_Dark', 4, caps=False)
    cylinder((x, y_top - 0.36, z), 0.12, 0.06, 'Tassel_Gold', 10)
    ellipsoid((x, y_top - 0.66, z), 0.42, 0.32, 'Lantern_Red', 16, 8)
    cylinder((x, y_top - 1.02, z), 0.14, 0.06, 'Tassel_Gold', 10)
    cylinder((x, y_top - 1.4, z), 0.07, 0.38, 'Tassel_Gold', 8, 0.1)
for (x, z) in sorted(posts):
    sx = 0 if abs(x) < PX - 0.01 else (1 if x > 0 else -1)
    sz = 0 if abs(z) < PZ - 0.01 else (1 if z > 0 else -1)
    if sz == 1 and sx == 0: continue          # back facade: lanterns only near door
    ox, oz = sx * 0.3, sz * 0.3
    lantern_string(x + ox, post_top(x, z) - 0.25, z + oz)
for xx in (-1.0, 1.0):
    big_lantern(xx, roof_under(xx, WALL_FRONT_Z) - 0.5, WALL_FRONT_Z - 0.6)
    big_lantern(xx * 2.6, roof_under(xx * 2.6, WALL_BACK_Z + 0.6) - 0.1, WALL_BACK_Z + 0.6)

# (v2: the three planter boxes around the house were removed at the user's request)

# ---------------------------------------------------------------- write OBJ/MTL
name = 'MinhouHall'
with open(os.path.join(OUT, name + '.obj'), 'w', encoding='utf-8') as f:
    f.write('# Minhou timber hall - procedural reconstruction from gaussian splat + photos\n# units: metres, Y up, front faces -Z\n')
    f.write('mtllib %s.mtl\n' % name)
    for p in M.v: f.write('v %.4f %.4f %.4f\n' % p)
    for t in M.vt: f.write('vt %.4f %.4f\n' % t)
    # merge groups of same (name, mat)
    order = []; merged = {}
    for g, m, F in M.groups:
        k = (g, m)
        if k not in merged: merged[k] = []; order.append(k)
        merged[k].extend(F)
    lastg = None
    for g, m in order:
        if g != lastg: f.write('o %s\n' % g); lastg = g
        f.write('usemtl %s\n' % m)
        for vi, ti in merged[(g, m)]:
            f.write('f ' + ' '.join('%d/%d' % (a, b) for a, b in zip(vi, ti)) + '\n')
MATS = {
    'Wood_Dark': ((0.23, 0.15, 0.10), 'wood_dark.png'), 'Wood_Planks': ((0.42, 0.26, 0.15), 'wood_planks.png'),
    'Plaster': ((0.93, 0.92, 0.87), 'plaster.png'), 'Roof_Tile': ((0.36, 0.37, 0.34), 'roof_tile.png'),
    'Roof_Under': ((0.20, 0.14, 0.10), 'rafters.png'), 'Stone_Wall': ((0.66, 0.64, 0.62), 'stone_herringbone.png'),
    'Stone_Top': ((0.80, 0.77, 0.72), 'stone_slab.png'), 'Stone_Base': ((0.82, 0.79, 0.72), 'stone_slab.png'),
    'Lattice': ((0.20, 0.13, 0.09), 'lattice.png'), 'Lantern_Red': ((0.85, 0.12, 0.08), 'lantern.png'),
    'Tassel_Gold': ((0.95, 0.75, 0.15), None), 'Plaster_Ridge': ((0.75, 0.74, 0.70), 'plaster.png'),
    'Interior_Dark': ((0.08, 0.06, 0.05), None), 'Red_Paper': ((0.75, 0.08, 0.06), None)}
with open(os.path.join(OUT, name + '.mtl'), 'w') as f:
    for m, (c, tex) in MATS.items():
        f.write('newmtl %s\nKa 0 0 0\nKd %.3f %.3f %.3f\nKs 0.02 0.02 0.02\nNs 10\nd 1\nillum 2\n' % (m, *c))
        if tex: f.write('map_Kd Textures/%s\n' % tex)
        f.write('\n')
nf = sum(len(F) for _, _, F in M.groups)
print('verts', len(M.v), 'faces', nf)
import json
json.dump({'mats': {k: v[0] for k, v in MATS.items()}}, open(os.path.join(OUT, '..', 'mats.json') if False else 'mats.json', 'w'))
