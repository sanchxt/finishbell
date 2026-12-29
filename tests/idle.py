"""CPU and memory of the release build at rest. usage: idle.py name [warp] [seconds]"""
import subprocess, ctypes, sys, os, time, json, urllib.request
from ctypes import wintypes
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); name = sys.argv[1]; warp = "warp" in sys.argv
other = os.path.join(ROOT, ".scratch", "home", "settings.json"); shown = json.load(open(other, encoding="utf-8")).get("display", "") if os.path.exists(other) else "" # the display chosen for test copies
home = os.path.join(ROOT, ".scratch", "home-" + name); os.makedirs(home, exist_ok=True); open(os.path.join(home, "settings.json"), "w").write(json.dumps({"welcomed": True, "hotkeys": False, "media": name != "quiet", "display": shown}))
env = {**os.environ, "FINISHBELL_HOME": home}; env.update({"FINISHBELL_WARP": "1"} if warp else {})
p = subprocess.Popen([os.path.join(ROOT, "dist", "app", "Finishbell.exe")], env=env); h = ctypes.windll.kernel32.OpenProcess(0x1000 | 0x400, False, p.pid)
class M(ctypes.Structure): _fields_ = [("cb", wintypes.DWORD), ("faults", wintypes.DWORD)] + [(n, ctypes.c_size_t) for n in ("peakws", "ws", "a", "b", "c", "d", "pf", "peakpf", "private", "pws", "shared")]
def cpu():
    a = [ctypes.c_ulonglong() for _ in range(4)]; ctypes.windll.kernel32.GetProcessTimes(h, *[ctypes.byref(x) for x in a]); return (a[2].value + a[3].value) / 1e7
def mem(): m = M(); m.cb = ctypes.sizeof(M); ctypes.windll.psapi.GetProcessMemoryInfo(h, ctypes.byref(m), m.cb); return f"working set {m.ws/1e6:.0f} MB (its own {m.pws/1e6:.0f}), committed {m.private/1e6:.0f} MB"
def call(path, m="GET", b=None):
    i = json.load(open(os.path.join(home, "api.json"))); r = urllib.request.Request(f"http://127.0.0.1:{i['port']}{path}", method=m, data=json.dumps(b).encode() if b is not None else None, headers={"Authorization": "Bearer " + i["token"]}); t = urllib.request.urlopen(r, timeout=5).read(); return json.loads(t) if t else None
def rate(sec): a, t = cpu(), time.perf_counter(); time.sleep(sec); return 100 * (cpu() - a) / (time.perf_counter() - t)
time.sleep(12); st = call("/v1/state"); r = rate(15)
print(f"[{name}] showing {st['primary']}: {r:.3f}% of one core ({r/os.cpu_count():.4f}% of the PC), {mem()}")
call("/v1/activities", "POST", {"id": "x", "title": "Render", "progress": .4}); time.sleep(2); r = rate(8); print(f"[{name}] pill with a job: {r:.2f}% of one core, {mem()}")
call("/v1/quit", "POST", {}); p.wait(5)
