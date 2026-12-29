"""A plain backdrop window behind the island, so captures show nothing private. backdrop.py x y w h [style]"""
import sys, tkinter as tk, ctypes
ctypes.windll.shcore.SetProcessDpiAwareness(2)
from PIL import Image, ImageTk, ImageFilter
import numpy as np
x, y, w, h = map(int, sys.argv[1:5]); style = sys.argv[5] if len(sys.argv) > 5 else "dusk"
yy, xx = np.mgrid[0:h, 0:w].astype(float); u, v = xx / w, yy / h
def blob(cx, cy, r): return np.exp(-(((u - cx) * w / h) ** 2 + (v - cy) ** 2) / r ** 2)[..., None]
C = lambda s: np.array([int(s[i:i+2], 16) for i in (0, 2, 4)], float)
P = {"grey": ("9a9da3", [("c4c6ca", .3, .0, .8), ("7b7e86", .9, 1.0, .8)]), "dusk": ("2b2350", [("ff8a5c", .15, .95, .7), ("6d5cff", .85, .1, .7), ("e0508a", .6, .8, .5)]), "paper": ("dfe3ea", [("ffffff", .3, .2, .6), ("c8d6f5", .9, .9, .7), ("f3d9c8", .1, .9, .5)]), "dark": ("16171b", [("22242b", .5, .1, .8)])}[style]
img = np.ones((h, w, 3)) * C(P[0])
for c, a, b, r in P[1]: m = blob(a, b, r) * .85; img = img * (1 - m) + C(c) * m
img += np.random.default_rng(1).normal(0, 1.2, img.shape)
r = tk.Tk(); r.overrideredirect(True); r.geometry(f"{w}x{h}+{x}+{y}"); r.attributes("-topmost", True)
t = ImageTk.PhotoImage(Image.fromarray(img.clip(0, 255).astype("uint8"))); tk.Label(r, image=t, bd=0).pack(); r.mainloop()
