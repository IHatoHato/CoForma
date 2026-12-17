import sys, numpy as np
src, dst = sys.argv[1], sys.argv[2]
raw = open(src, 'rb').read(); i = raw.index(b'end_header\n') + 11
A = np.frombuffer(raw[i:], '<f4').reshape(-1, 62).copy()
A[:, 0] *= -1                      # x -> -x (match Unity OBJ importer)
A[:, 60] *= -1; A[:, 61] *= -1     # quat (w,x,y,z) -> (w,x,-y,-z)
odd = [2, 3, 6, 9, 12, 14]         # SH rest coeffs odd in x
for ch in range(3):
    for k in odd: A[:, 9 + ch * 15 + k] *= -1
open(dst, 'wb').write(raw[:i] + A.astype('<f4').tobytes()); print(len(A))
