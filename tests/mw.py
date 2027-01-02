"""Test helper: talk to a running Finishbell, move the real mouse over it and capture the screen."""
import json, os, sys, time, ctypes, urllib.request
from ctypes import wintypes
HOME = os.environ.get("FINISHBELL_HOME") or os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch", "home")
u = ctypes.windll.user32
try: ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception: pass
def info(): return json.load(open(os.path.join(HOME, "api.json")))
def call(method, path, body=None, timeout=30, raw=False):
    i = info(); data = json.dumps(body).encode() if body is not None else None
    r = urllib.request.Request(f"http://127.0.0.1:{i['port']}{path}", data=data, method=method, headers={"Authorization": "Bearer " + i["token"], "Content-Type": "application/json"})
    with urllib.request.urlopen(r, timeout=timeout) as f: t = f.read(); return json.loads(t) if t else None
def job(id, **k): return call("POST", "/v1/activities", {"id": id, **k})
def state(): return call("GET", "/v1/state")
def hook(agent, ev, timeout=30, **env): return call("POST", "/v1/hook", {"agent": agent, "event": ev, **env}, timeout)
def to_screen(x, y, s=None):
    s = s or state(); c, k = s["canvas"], s["scale"]
    return int(c[0] + x*k), int(c[1] + y*k)
def move(x, y): u.SetCursorPos(int(x), int(y)); u.mouse_event(1, 0, 0, 0, 0)
def click(): u.mouse_event(2,0,0,0,0); time.sleep(.05); u.mouse_event(4,0,0,0,0)
def press(id):
    s = state(); h = next(h for h in s["hits"] if h["id"] == id); move(*to_screen(h["x"], h["y"], s)); time.sleep(.12); click()
def shot(path, w=640, h=420, s=None):
    from PIL import ImageGrab
    s = s or state(); c, k = s["canvas"], s["scale"]; cx = (c[0]+c[2])//2; W, H = int(w*k), int(h*k); low = c[1] > s["monitor"][1]; y = c[3]-H if low else c[1]
    ImageGrab.grab((cx-W//2, y, cx+W//2, y+H), all_screens=True).save(path)
def idle_seconds():
    class L(ctypes.Structure): _fields_ = [("cb", wintypes.UINT), ("t", wintypes.DWORD)]
    l = L(8, 0); u.GetLastInputInfo(ctypes.byref(l)); return (ctypes.windll.kernel32.GetTickCount() - l.t) / 1000
import contextlib, subprocess
def temp(suffix=""):
    """A folder that is gone again when the test ends."""
    import atexit, shutil, tempfile; d = tempfile.mkdtemp(suffix=suffix); atexit.register(shutil.rmtree, d, True); return d
@contextlib.contextmanager
def backdrop(w=700, h=640, style="grey"):
    s = state(); m, k = s["monitor"], s["scale"]; W, H = int(w*k), int(h*k); x = (m[0]+m[2]-W)//2
    p = subprocess.Popen([sys.executable, os.path.join(os.path.dirname(os.path.abspath(__file__)), "backdrop.py"), str(x), str(m[1]), str(W), str(H), style]); time.sleep(2.2)
    try: call("POST", "/v1/settings", {}); yield   # saving settings re-raises the island above the backdrop
    finally: p.kill()
def sheet(paths, out, cols=2, width=None):
    from PIL import Image
    ims = [Image.open(p) for p in paths]; w = max(i.width for i in ims); h = max(i.height for i in ims); rows = -(-len(ims)//cols)
    S = Image.new("RGB", (w*cols, h*rows))
    for n, i in enumerate(ims): S.paste(i, (n % cols * w, n // cols * h))
    if width: S = S.resize((width, S.height*width//S.width), Image.LANCZOS)
    S.save(out)
def tap(key, id, tries=6):
    """Opens the card and presses one of its buttons. The card closes whenever someone uses the PC, so this tries again."""
    for _ in range(tries):
        call("POST", "/v1/open", {"focus": key}); time.sleep(.35)
        if (call("POST", "/v1/test", {"press": id}) or {}).get("pressed"): return True
    return False
def snap(key, path, tries=5):
    for _ in range(tries):
        call("POST", "/v1/open", {"focus": key}); time.sleep(1.5); shot(path)
        if state().get("open"): return True
    return False
