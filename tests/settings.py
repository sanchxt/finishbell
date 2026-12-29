"""Opens the settings window on given pages and captures it. usage: settings.py out page|welcome"""
import subprocess
from mw import *
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); EXE = os.environ.get("FINISHBELL_EXE") or os.path.join(ROOT, r"src\Finishbell\bin\Debug\net10.0-windows10.0.22621.0\win-x64\Finishbell.exe")
def window(pid):
    out = []
    @ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    def cb(h, _):
        p = wintypes.DWORD(); u.GetWindowThreadProcessId(h, ctypes.byref(p)); b = ctypes.create_unicode_buffer(64); u.GetClassNameW(h, b, 64)
        if p.value == pid and b.value == "FinishbellSettings" and u.IsWindowVisible(h): out.append(h)
        return True
    u.EnumWindows(cb, 0); return out[0] if out else None
def open_(*args):
    p = subprocess.Popen([EXE, "--settings", *args], env={**os.environ, "FINISHBELL_HOME": HOME, "CLAUDE_CONFIG_DIR": os.path.join(ROOT, ".scratch", "claude")}); t = time.time()
    while time.time() - t < 10 and not window(p.pid): time.sleep(.05)
    p.h = window(p.pid); p.took = time.time() - t; return p
def grab(p, path):
    from PIL import ImageGrab
    r = wintypes.RECT(); ctypes.windll.dwmapi.DwmGetWindowAttribute(p.h, 9, ctypes.byref(r), 16); ImageGrab.grab((r.left, r.top, r.right, r.bottom), all_screens=True).save(path)
if __name__ == "__main__":
    for a in sys.argv[2:]:
        p = open_(*(["--welcome"] if a == "welcome" else ["--page", a])); print(a, "visible after", round(p.took, 2), "s"); time.sleep(.9); grab(p, os.path.join(sys.argv[1], f"set_{a}.png")); p.kill()
