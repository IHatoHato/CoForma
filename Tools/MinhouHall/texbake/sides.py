import sys, numpy as np
from PIL import Image
sys.path.insert(0, r'E:/Unity/CoForma/Tools/MinhouHall/texbake')
import splatrender as sr
S = sr.load()
W, H, fx = 800, 600, 560
views = {'from_-Z_front': ([0, 1.6, -26], [0, 3, 0]), 'from_+Z_back': ([0, 1.6, 26], [0, 3, 0]),
         'from_-X_end': ([-34, 1.6, 0], [0, 3, 0]), 'from_+X_end': ([34, 1.6, 0], [0, 3, 0])}
ims = []
for name, (C, T) in views.items():
    C = np.array(C, float); R = sr.look_rot(C, T)
    img, dep, acc = sr.render(S, C, R, fx, W, H)
    ims.append(img)
g = np.concatenate([np.concatenate(ims[:2], 1), np.concatenate(ims[2:], 1)], 0)
Image.fromarray((g * 255).astype(np.uint8)).save(r'E:/Unity/CoForma/Tools/MinhouHall/texbake/sides.png'); print('ok')
