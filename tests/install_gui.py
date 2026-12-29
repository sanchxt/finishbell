"""Clicks through the real installer like a person would, looks at every step, then uninstalls. Run it in a normal terminal."""
import ctypes, os, subprocess, sys, time, hashlib, shutil, winreg
from ctypes import wintypes
from PIL import ImageGrab
ctypes.windll.shcore.SetProcessDpiAwareness(2); u = ctypes.windll.user32
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); OUT = os.path.join(ROOT, ".scratch"); L = os.environ["LOCALAPPDATA"]; DIR, DATA = os.path.join(L, "Programs", "Finishbell"), os.path.join(L, "Finishbell")
os.environ.pop("FINISHBELL_HOME", None); log = open(os.path.join(OUT, "install_gui.txt"), "w")
def say(*a): print(*a, flush=True); print(*a, file=log, flush=True)
def path(): return winreg.QueryValueEx(winreg.OpenKey(winreg.HKEY_CURRENT_USER, "Environment"), "Path")[0]
def sha(): return hashlib.sha256(open(os.path.expanduser(r"~\.claude\settings.json"), "rb").read()).hexdigest()
def windows():
    out = []
    @ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    def cb(h, _):
        p, c, r = wintypes.DWORD(), ctypes.create_unicode_buffer(80), wintypes.RECT(); u.GetWindowThreadProcessId(h, ctypes.byref(p)); u.GetClassNameW(h, c, 80); u.GetWindowRect(h, ctypes.byref(r))
        if u.IsWindowVisible(h): out.append((h, p.value, c.value, (r.left, r.top, r.right, r.bottom)))
        return True
    u.EnumWindows(cb, 0); return out
def snap(r, name): ImageGrab.grab(r, all_screens=True).save(os.path.join(OUT, name))
if os.path.exists(DIR) or os.path.exists(DATA): say("already installed or used here, not touching it"); sys.exit()
p0, s0 = path(), sha(); p = subprocess.Popen([os.path.join(ROOT, "dist", "FinishbellSetup.exe")]); t = time.time(); w = None
while not w and time.time()-t < 10: w = next((x for x in windows() if x[1] == p.pid), None); time.sleep(.05)
r = w[3]; u.SetForegroundWindow(w[0]); time.sleep(.6); snap(r, "gui1.png"); u.SetCursorPos((r[0]+r[2])//2, r[1]+int((r[3]-r[1])*.76)); time.sleep(.2); u.mouse_event(2, 0, 0, 0, 0); time.sleep(.05); u.mouse_event(4, 0, 0, 0, 0); c = time.time()
time.sleep(.9); snap(r, "gui2.png"); time.sleep(3.0); snap(r, "gui3.png"); say("installed", os.path.exists(os.path.join(DIR, "Finishbell.exe")), "installer still open", p.poll() is None)
for _ in range(80):
    s = next((x for x in windows() if x[2] == "FinishbellSettings"), None)
    if s: break
    if p.poll() is None and time.time()-c > 4.5: u.SetCursorPos((r[0]+r[2])//2, r[1]+int((r[3]-r[1])*.76)); time.sleep(.1); u.mouse_event(2, 0, 0, 0, 0); u.mouse_event(4, 0, 0, 0, 0); c = time.time()+100
    time.sleep(.1)
say("welcome shown", bool(s)); time.sleep(1.5); s and snap(s[3], "gui4.png")
subprocess.run([os.path.join(DIR, "Finishbell.exe"), "--uninstall", "--silent"]); time.sleep(6); p.poll() is None and p.kill()
say("after uninstall: folder", os.path.exists(DIR), "path same", path() == p0, "claude settings same", sha() == s0, "data left", [f for _, _, fs in os.walk(DATA) for f in fs])
