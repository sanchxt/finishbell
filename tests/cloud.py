"""A cloud folder made here with Windows' own interface for them, so the marks are real while the service behind it is this script.
usage: cloud.py    Needs a copy started with FINISHBELL_CLOUD="OneDrive|<.scratch\\cloud>"."""
import shutil, uuid
from mw import *
D = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch", "cloud"); C = ctypes.WinDLL("cldapi"); K = ctypes.WinDLL("kernel32", use_last_error=True); K.CreateFileW.restype = ctypes.c_void_p
ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True)
def until(f, t=10):
    e = time.time() + t
    while time.time() < e:
        r = f()
        if r: return r
        time.sleep(.15)
class REG(ctypes.Structure): _fields_ = [("n", wintypes.ULONG), ("name", wintypes.LPCWSTR), ("ver", wintypes.LPCWSTR), ("id", ctypes.c_void_p), ("idn", wintypes.DWORD), ("fid", ctypes.c_void_p), ("fidn", wintypes.DWORD), ("guid", ctypes.c_ubyte * 16)]
class POL(ctypes.Structure): _fields_ = [("n", wintypes.ULONG), ("hyd", wintypes.USHORT), ("hydm", wintypes.USHORT), ("pop", wintypes.USHORT), ("popm", wintypes.USHORT), ("sync", wintypes.ULONG), ("hard", wintypes.ULONG), ("ph", wintypes.ULONG)]
def hr(name, v): 
    if v & 0xffffffff: raise SystemExit(f"FAIL {name}: {v & 0xffffffff:08x}")
def register(): r = REG(); r.n = ctypes.sizeof(REG); r.name = "Finishbell test"; r.ver = "1"; r.guid = (ctypes.c_ubyte * 16)(*uuid.uuid4().bytes); p = POL(); p.n = ctypes.sizeof(POL); p.hyd = 2; p.pop = 3; hr("register", C.CfRegisterSyncRoot(D, ctypes.byref(r), ctypes.byref(p), 0))
def arrived(f):
    h = K.CreateFileW(f, 0x40000000, 7, None, 3, 0x02000000, None); hr("convert", C.CfConvertToPlaceholder(ctypes.c_void_p(h), b"x", 1, 1, None, None)); K.CloseHandle(ctypes.c_void_p(h))
job_ = lambda: next((j for j in call("GET", "/v1/activities") if j["id"].startswith("cloud-")), None); put = lambda n, mb: open(os.path.join(D, n), "wb").write(b"\0" * (mb << 20)); P = lambda n: os.path.join(D, n)
register()
try:
    put("notes.txt", 1); time.sleep(4); ok("a small file is not worth a word", job_() is None, job_()); arrived(P("notes.txt")); time.sleep(1.5)
    put("Trailer v2.mov", 30); j = until(job_, 8); ok("a large one is, without a made-up percentage", j and j["title"] == "Trailer v2.mov" and j["detail"] == "To OneDrive  ·  30 MB" and j["progress"] is None, j); arrived(P("Trailer v2.mov")); j = until(lambda: (lambda x: x and x["state"] == "done" and x)(job_()), 6); ok("it has arrived", j and "In OneDrive" in j["detail"], job_()); call("DELETE", "/v1/activities/" + j["id"].replace(" ", "%20"))
    for i in range(4): put(f"shot_{i}.png", 10)
    j = until(job_, 8); ok("several files", j and j["title"] == "4 files", j); arrived(P("shot_0.png")); arrived(P("shot_1.png")); j = until(lambda: (lambda x: x and x["progress"] and x["progress"] > .4 and x)(job_()), 5); ok("half of it is there", j and abs(j["progress"] - .5) < .01 and "20 MB of 40 MB" in j["detail"], job_()); [arrived(P(f"shot_{i}.png")) for i in (2, 3)]; ok("all of it", until(lambda: job_()["state"] == "done", 6), job_()); call("DELETE", "/v1/activities/" + job_()["id"])
    put("shot_1.png", 20); j = until(job_, 8); ok("an edited file goes up again", j and j["title"] == "shot_1.png", j); os.remove(P("shot_1.png")); ok("deleted: over", until(lambda: job_()["state"] != "running", 5), job_()); call("DELETE", "/v1/activities/" + job_()["id"])
    put("stuck.mov", 20); until(job_, 8); ok("nothing moves any more: said as it is", until(lambda: job_()["state"] == "failed", 18), job_()); call("DELETE", "/v1/activities/" + job_()["id"])
finally:
    C.CfUnregisterSyncRoot(D)
    for f in os.listdir(D): os.remove(P(f))
