# Tileable ocean normal map for PeakRoad/Water: the slopes of a wind-sea height field (Phillips
# spectrum, Tessendorf 2001) on a periodic grid, so the inverse FFT tiles seamlessly.
# Output: tangent-space normal map, OpenGL convention (green = +v), 1024 x 1024, patch 64 m.
# Usage: python ocean_normal.py [out.png] (default: the game's Resources/PeakRoad/pbr/sea_normal.png)
import os, sys
import numpy as np
from PIL import Image
N, Lp = 1024, 64.0              # samples, metres per tile
V, g = 7.0, 9.81                # wind speed (m/s), gravity
wind = np.array([np.cos(0.6), np.sin(0.6)])
rng = np.random.default_rng(20261211)
k1 = 2 * np.pi * np.fft.fftfreq(N, d=Lp / N)          # rad/m, FFT order
kx, kz = np.meshgrid(k1, k1, indexing="xy")             # [row = v, col = u]
k = np.hypot(kx, kz); k[0, 0] = 1
L = V * V / g
cosw = (kx * wind[0] + kz * wind[1]) / k
# Phillips spectrum, a broad directional spread (|cos|^2 plus a little isotropic part, so the
# rotated layers in the shader do not look combed), ripples shorter than ~1 m damped (the shader adds them with a smaller layer)
P = np.exp(-1.0 / (k * L) ** 2) / k ** 4 * (0.75 * cosw ** 2 + 0.25) * np.exp(-(k * 0.2) ** 2)
P[0, 0] = 0
H = (rng.normal(size=(N, N)) + 1j * rng.normal(size=(N, N))) * np.sqrt(P / 2)
# slopes dh/du, dh/dv by spectral differentiation (u = columns, v = rows, both increasing)
sx = np.real(np.fft.ifft2(1j * kx * H))
sz = np.real(np.fft.ifft2(1j * kz * H))
rms = np.sqrt(np.mean(sx ** 2 + sz ** 2))
scale = 0.22 / rms                                     # RMS slope 0.22 (choppy sea); shader scales it
sx *= scale; sz *= scale
n = np.stack([-sx, -sz, np.ones_like(sx)], axis=-1)
n /= np.linalg.norm(n, axis=-1, keepdims=True)
rgb = np.clip(np.round((n * 0.5 + 0.5) * 255), 0, 255).astype(np.uint8)
# rows were computed with v increasing; image rows run top -> bottom (v = 1 at the top)
img = Image.fromarray(rgb[::-1], "RGB")
here = os.path.dirname(os.path.abspath(__file__))
out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(here, "../../../Assets/PeakRoad/Resources/PeakRoad/pbr/sea_normal.png")
img.save(out, optimize=True)
print("rms slope before scale", rms, "max |slope|", np.max(np.hypot(sx, sz)), "->", out)
