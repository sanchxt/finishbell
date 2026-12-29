"""Runs real commands through finishbell.exe in their own consoles and checks what the island was told."""
import subprocess, sys, time, os, threading, tempfile
from mw import *
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
M = os.path.join(ROOT, r"src\Finishbell\bin\Debug\net10.0-windows10.0.22621.0\win-x64\bin\finishbell.exe")
T = tempfile.mkdtemp()
subprocess.run(f'ffmpeg -v error -y -f lavfi -i testsrc2=s=1280x720:r=30:d=60 -c:v libx264 -preset ultrafast "{T}\\in.mp4"', check=True)
def w(n, t): p = os.path.join(T, n); open(p, "w").write(t); return p
pct = w("pct.py", "import time\nfor i in range(0,101,10): print(f'\\rCompiling shaders {i}%', end='', flush=True); time.sleep(.25)\n")
scroll = w("scroll.py", "import time\nfor i in range(1,61): print(f'[{i}/60] Building module_{i}.cpp', flush=True); time.sleep(.06)\n")
bad = w("bad.py", "import time\nprint('Linking 40%', flush=True); time.sleep(1)\nraise SystemExit('undefined symbol: main')\n")
crash = w("crash.py", "import os,time; time.sleep(.8); os._exit(-1073741819)\n")
py = sys.executable
cases = {
 "ffmpeg": f'"{M}" ffmpeg -y -hide_banner -i "{T}\\in.mp4" -vf scale=1920:-2 -c:v libx264 -preset medium "{T}\\trailer.mp4"',
 "percent": f'cmd /c echo old line 99%& "{M}" run --title "Shaders" "{py}" "{pct}"',
 "scroll": f'"{M}" "{py}" "{scroll}"', "fail": f'"{M}" "{py}" "{bad}"', "crash": f'"{M}" "{py}" "{crash}"',
}
def run(name, line, out):
    si = subprocess.STARTUPINFO(); si.dwFlags = 1; si.wShowWindow = 0
    p = subprocess.Popen(line, creationflags=subprocess.CREATE_NEW_CONSOLE, startupinfo=si); seen = []; hist = []
    while True:
        done = p.poll() is not None
        for a in call("GET", "/v1/activities"):
            key = {"ffmpeg": "trailer.mp4", "percent": "Shaders", "scroll": "scroll.py", "fail": "bad.py", "crash": "crash.py"}[name]
            if key in a["title"]:
                h = (a["state"], None if a["progress"] is None else round(a["progress"], 2), a["detail"])
                if not hist or hist[-1] != h: hist.append(h)
        if done: break
        time.sleep(.2)
    out[name] = (p.returncode, hist)
out = {}; th = [threading.Thread(target=run, args=(n, l, out)) for n, l in cases.items()]
[t.start() for t in th]; [t.join(60) for t in th]
for n, (c, h) in out.items(): print(f"{n}: exit {c}"); [print("   ", x) for x in (h[:4] + ["..."] + h[-3:] if len(h) > 7 else h)]
