"""Real windows that really work, pause, finish or crash, watched with "tell me when this is done". They open behind everything and never take the keyboard.
Takes about a minute and a half, because the time it waits before it says done is what is being tested. usage: until.py [--blender path] [--winrar path]"""
import os, subprocess, sys, tempfile, threading, time
from mw import *
T = temp(); bad = []; lock = threading.Lock(); t0 = time.time()
APP = os.path.join(T, "app.py"); open(APP, "w").write('''import sys, time, subprocess, threading, ctypes, os
from ctypes import wintypes
u = ctypes.windll.user32; u.CreateWindowExW.restype = wintypes.HWND; u.CreateWindowExW.argtypes = [wintypes.DWORD, wintypes.LPCWSTR, wintypes.LPCWSTR, wintypes.DWORD] + [ctypes.c_int] * 4 + [wintypes.HWND, wintypes.HMENU, wintypes.HINSTANCE, ctypes.c_void_p]
name, steps = sys.argv[1], sys.argv[2].split(","); todo = []
def window(title, y):   # cannot be activated, nearly see-through, and behind everything else
    h = u.CreateWindowExW(0x08080020, "Static", title, 0x00CF0000, -1200, y - 200, 320, 120, None, None, None, None); u.SetLayeredWindowAttributes(wintypes.HWND(h), 0, 2, 2); u.SetWindowPos(wintypes.HWND(h), wintypes.HWND(1), 0, 0, 0, 0, 0x53)
window(name, 900)
def go():
    for s in steps:
        k, v = s[0], s[1:]
        if k == "w": subprocess.Popen([sys.executable, "-c", f"import time; e=time.time()+{v}\\nwhile time.time()<e: sum(i*i for i in range(20000))"], creationflags=0x08000000).wait()   # works, in a process of its own, the way encoders do
        elif k == "p": time.sleep(float(v))
        elif k == "d": todo.append(v)
        elif k == "x": os._exit(int(v))
threading.Thread(target=go, daemon=True).start(); m = wintypes.MSG()
while True:
    while u.PeekMessageW(ctypes.byref(m), None, 0, 0, 1): u.DispatchMessageW(ctypes.byref(m))
    if todo: window(todo.pop(0), 940)
    time.sleep(.05)
''')
def say(name, yes, more=""):
    with lock: print(f"{time.time()-t0:5.0f} s ", "ok  " if yes else "BAD ", name, "" if yes else more, flush=True); yes or bad.append(name)
def start(line, **k):
    si = subprocess.STARTUPINFO(); si.dwFlags = 1; si.wShowWindow = 4; return subprocess.Popen(line, startupinfo=si, creationflags=subprocess.CREATE_NO_WINDOW, **k)   # shown without being activated
def job(pid): return next((a for a in call("GET", "/v1/activities") if a["id"] == f"done-{pid}"), None)
def case(name, steps, want, at, slack=14, note=""):
    """want: the states in order; at: when the last one may come at the earliest, in seconds"""
    p = start([sys.executable, APP, name, steps]); b = time.time(); time.sleep(1.5); r = call("POST", "/v1/watch", {"pid": p.pid, "title": name}); hist = []; end = b + at + slack
    while time.time() < end:
        j = job(p.pid); s = j and j["state"]
        if s and (not hist or hist[-1][0] != s): hist.append((s, round(time.time() - b), j["detail"], j["note"]))
        if [h[0] for h in hist] == want and want[-1] != "running": break
        time.sleep(.4)
    good = [h[0] for h in hist] == want and (want[-1] == "running" or at <= hist[-1][1] + 1) and (not note or note in hist[-1][2] + hist[-1][3]); say(f"{name}: {' > '.join(want)}", good, (hist, ((call("POST", "/v1/test", {"trace": f"done-{p.pid}"}) or {}).get("trace") or [])[-45:] if not good else "")); p.kill()
def blender(exe):
    f = os.path.join(T, "r.py"); out = os.path.join(T, "f").replace("\\", "/"); open(f, "w").write(f"""import bpy
s=bpy.context.scene; s.render.engine='CYCLES'; s.cycles.samples=300; s.render.resolution_x=640; s.render.resolution_y=360; s.frame_end=4; s.render.threads_mode='FIXED'; s.render.threads=3; s.render.filepath='{out}'; bpy.context.preferences.view.render_display_type='NONE'
bpy.app.handlers.render_complete.append(lambda *_: open('{out}done','w').write('x'))
def go(): bpy.ops.render.render('INVOKE_DEFAULT', animation=True)
bpy.app.timers.register(go, first_interval=6)
"""); p = start([exe, "--no-window-focus", "--factory-startup", "-p", "60", "60", "800", "500", "--python", f], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL); time.sleep(5); call("POST", "/v1/watch", {"pid": p.pid, "title": "Blender window"}); truth = None; e = time.time() + 200
    while time.time() < e:
        if truth is None and os.path.exists(out + "done"): truth = time.time(); print(f"{time.time()-t0:5.0f} s  Blender wrote its last frame", flush=True)
        j = job(p.pid)
        if j and j["state"] != "running": break
        time.sleep(.5)
    say("Blender, rendering in its own window", truth and j and j["state"] == "done" and time.time() - truth < 90, (truth and time.time() - truth, j, call("POST", "/v1/test", {"trace": f"done-{p.pid}"}))); p.kill()
def winrar(exe):
    src = os.path.join(T, "pack"); os.makedirs(src); [open(os.path.join(src, f"{i}.bin"), "wb").write(os.urandom(1 << 20) * 60) for i in range(8)]; p = start([exe, "a", "-m5", "-mt1", "-ibck", os.path.join(T, "x.rar"), src]); time.sleep(2); r = call("POST", "/v1/watch", {"pid": p.pid, "title": "WinRAR"}); p.wait(170); e = time.time() + 6
    while time.time() < e and (job(p.pid) or {}).get("state") == "running": time.sleep(.3)
    say("WinRAR packs and closes", (job(p.pid) or {}).get("state") == "done", job(p.pid))
if __name__ == "__main__":
    a = sys.argv; th = [threading.Thread(target=f, args=x) for f, x in [
        (case, ("Works then rests", "w22", ["running", "done"], 22 + 28, 25)), (case, ("Stops for 12 s in the middle", "w20,p12,w12", ["running", "done"], 44 + 28, 30)),
        (case, ("Shows a message", "w20,dExport complete", ["running", "done"], 20 + 8, 20, "Export complete")), (case, ("Shows an error", "w20,dExport failed", ["running", "failed"], 20 + 8, 20, "Export failed")),
        (case, ("Closes when finished", "w20,x0", ["running", "done"], 20, 8, "finished and closed")), (case, ("Crashes", "w20,x3", ["running", "failed"], 20, 8, "code 3")),
        (case, ("Goes on after all", "w18,p36,w24", ["running", "done", "running"], 0, 85)), (case, ("Never begins", "p300", ["running"], 70, 0))]]
    if "--blender" in a: th.append(threading.Thread(target=blender, args=(a[a.index("--blender") + 1],)))
    if "--winrar" in a: th.append(threading.Thread(target=winrar, args=(a[a.index("--winrar") + 1],)))
    call("POST", "/v1/test", {"learnt": "python"}); [t.start() for t in th]; [t.join() for t in th]; print("all good" if not bad else f"{len(bad)} BAD: {bad}"); sys.exit(bool(bad))
