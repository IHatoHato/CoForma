"""Top-view slice of the splat (walls/posts height band) with the current OBJ footprint overlaid."""
import sys, os, numpy as np, pickle
from PIL import Image, ImageDraw
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import splatrender as sr
y0, y1 = (float(sys.argv[1]), float(sys.argv[2])) if len(sys.argv) > 2 else (1.0, 2.6)
out = sys.argv[3] if len(sys.argv) > 3 else 'slice.png'
xyz, col, op, sc = sr.load()
m = (xyz[:, 1] > y0) & (xyz[:, 1] < y1) & (op > 0.3) & (sc.max(1) < 0.15)
P = xyz[m]
S = 40; X0, X1, Z0, Z1 = -16, 16, -10, 10
W, H = int((X1 - X0) * S), int((Z1 - Z0) * S)
hist, _, _ = np.histogram2d(P[:, 2], P[:, 0], bins=[H, W], range=[[Z0, Z1], [X0, X1]])
img = 255 - np.clip(hist * 25, 0, 255)
im = Image.fromarray(img.astype(np.uint8)).convert('RGB'); d = ImageDraw.Draw(im)
def px(x, z): return ((x - X0) * S, (z - Z0) * S)
for gx in range(X0, X1 + 1):
    d.line([px(gx, Z0), px(gx, Z1)], fill=(255, 0, 0) if gx % 5 == 0 else (170, 200, 255), width=1)
for gz in range(Z0, Z1 + 1):
    d.line([px(X0, gz), px(X1, gz)], fill=(255, 0, 0) if gz % 5 == 0 else (170, 200, 255), width=1)
# overlay OBJ faces in the band (vertical walls & posts) from mesh.pkl
mesh = pickle.load(open(os.path.join(HERE, 'mesh.pkl'), 'rb'))
V = mesh['V']
for (g, mat, vi, ti) in mesh['faces']:
    if g not in ('Walls', 'Structure'): continue
    Q = V[vi]
    if Q[:, 1].min() > y1 or Q[:, 1].max() < y0: continue
    if np.ptp(Q[:, 1]) < 0.5: continue   # vertical-ish faces only
    pts = [px(q[0], q[2]) for q in Q]
    d.line(pts + [pts[0]], fill=(0, 170, 0), width=1)
im.save(os.path.join(HERE, out)); print('saved', W, H, '(front = top, -Z)')
