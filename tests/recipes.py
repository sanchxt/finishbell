"""Recipes: real Epic Games and qBittorrent lines, a log that grows, is replaced and is cut in half, window titles that change, and recipes with mistakes in them.
Windows open nearly see-through behind everything and cannot take the keyboard. About 40 seconds. usage: recipes.py"""
import shutil, subprocess, threading
from mw import *; from settings import EXE
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); CLI = os.path.join(os.path.dirname(EXE), "bin", "finishbell.exe"); T = temp(); OWN = os.path.join(HOME, "recipes"); os.makedirs(OWN, exist_ok=True); bad = []; lock = threading.Lock(); mine = []
def ok(n, v, x=""):
    with lock: print(("ok   " if v else "BAD  ") + n, "" if v else x, flush=True); v or bad.append(n)
def cli(*a): r = subprocess.run([CLI, "recipe", *a], capture_output=True, text=True, encoding="utf-8", env={**os.environ, "FINISHBELL_HOME": HOME}, creationflags=0x08000000); return r.returncode, r.stdout + r.stderr
def put(name, o, raw=None): f = os.path.join(OWN, name + ".json"); mine.append(f); open(f, "w", encoding="utf-8").write(raw or json.dumps(o)); return f
def find(name): return next((a for a in call("GET", "/v1/activities") if a["title"] == name), None)
def wait(f, s=9):
    e = time.time() + s
    while time.time() < e:
        r = f()
        if r: return r
        time.sleep(.15)
def problem(raw): r = call("POST", "/v1/recipes", {"recipe": raw if isinstance(raw, str) else json.dumps(raw), "titles": ["x"]}); return r["problem"]
[call("DELETE", "/v1/activities/" + a["id"]) for a in call("GET", "/v1/activities") if a["id"].startswith("recipe-")]
# ---- mistakes are explained ----
for what, o, say in (("half a file", '{ "name": "x", ', "not proper JSON"), ("a single backslash", '{ "name": "x",\n"app":"a","title":{"start":"\\d"} }', "Line 2"), ("a word it does not know", {"name": "x", "run": "calc.exe"}, "“run”"), ("nothing to look at", {"name": "x"}, "needs “log” or “title”"), ("no app for a title", {"name": "x", "title": {"start": "a"}}, "needs “app”"),
        ("a broken pattern", {"name": "x", "app": "a", "title": {"start": "(a"}}, "does not work"), ("an unknown part", {"name": "x", "app": "a", "title": {"start": "(?<cmd>a)"}}, "“cmd”"), ("another computer", {"name": "x", "log": {"file": r"\\evil\share\x.log", "start": "a", "done": "b"}}, "full path on this PC"), ("a way out of the folder", {"name": "x", "log": {"file": r"C:\a\..\x.log", "start": "a", "done": "b"}}, "full path"), ("no end", {"name": "x", "log": {"file": r"C:\a\x.log", "start": "a"}}, "needs “done”"), ("the wrong kind", {"name": 5, "title": []}, "")):
    p = problem(o); ok("explains " + what, p and say in p, p)
ok("a pattern that never ends is stopped", "too long" in call("POST", "/v1/recipes", {"recipe": json.dumps({"name": "x", "app": "a", "title": {"start": "^(a+)+$"}}), "titles": ["a" * 40 + "b"] * 8})["problem"])
# ---- the shipped ones, on real lines ----
K = "game:0123456789abcdef0123456789abcdef:0123456789abcdef0123456789abcdef:Sugar"; E = lambda s, c: f"2026-12-17T19:02:28.312821Z DEBUG eglv2_lib::download: src\\download\\x.rs:1: {s} category=Download.{c}\n"
epic = E("Queue: starting install resuming=false", f"QueueOperationStarted download_key={K} operation_kind=install") + E("Starting real install pipeline folder_name=rocketleague selected_tags=None is_dlc=false", "InstallStarted app_id=a:b:Sugar install_path=G:\\") + E("Eagerly assembling files alongside download has_reuse_map=false", "AssemblyStarted file_count=200 install_path=G:\\rocketleague") + "noise\n" * 50 + E("Eager assembly progress elapsed_s=5 assembled_mb=2", "AssemblyProgress file_count=50")
f = os.path.join(T, "epic.log"); open(f, "w").write(epic + E("Queue: install finished", f"QueueOperationFinished download_key={K} operation_kind=install result=success") + E("x", f"QueueOperationStarted download_key={K} operation_kind=update") + E("download failure classified where it happened", f"FailureNoted download_key={K} failure_reason=disk_full recovery_end=none") + E("x", f"QueueOperationFinished download_key={K} operation_kind=update result=error") + E("x", f"QueueOperationStarted download_key={K}") + E("Queue: update paused in the slot", f"QueueOperationPaused download_key={K}"))
code, out = cli("test", os.path.join(ROOT, "addons", "recipes", "epic-games.json"), "--log", f); ok("Epic Games: installed, failed, paused", code == 0 and "done     rocketleague, 25% after 1 steps" in out and "failed   Sugar (disk full)" in out and "stopped  Sugar" in out, out)
f = os.path.join(T, "q.log"); open(f, "w", encoding="utf-8").write('(N) 2026-12-22T21:03:01 - Torrent resumed. Torrent: "Ubuntu – 26.04"\n(N) 2026-12-22T21:03:27 - Torrent download finished. Torrent: "Ubuntu – 26.04"\n'); code, out = cli("test", os.path.join(ROOT, "addons", "recipes", "qbittorrent.json"), "--log", f); ok("qBittorrent", "done     Ubuntu" in out and "26.04" in out, out)
wait(lambda: "qbittorrent" in cli()[1]); ok("the list", "epic-games" in cli()[1] and "qbittorrent" in cli()[1], cli()); ok("no such log", cli("test", os.path.join(ROOT, "addons", "recipes", "epic-games.json"), "--log", "nope.log")[0] == 1)
# ---- live: a log that grows ----
def grows(tag, enc):
    d = os.path.join(T, tag, "logs 1"); os.makedirs(d); P = {"file": os.path.join(T, tag, "logs*", "run_*.log"), "start": f"begin (?<name>{tag}.*)", "total": r"(?<all>\d+) frames", "progress": r"frame (?<now>\d+)(?: left (?<left>[\d:]+))?", "why": "error: (?<why>.+)", "done": "finished", "failed": "aborted", "stopped": "cancelled"}
    bom = enc == "utf-16"; w = lambda f, s: open(os.path.join(d, f), "ab").write(s.encode("utf-16-le" if bom else enc)); open(os.path.join(d, "run_1.log"), "wb").write(b"\xff\xfe" if bom else b""); w("run_1.log", f"begin {tag} old\r\nfinished\r\n"); put("t-" + tag, {"name": tag, "after": 0, "log": P}); time.sleep(4)
    ok(tag + ": what was over before is not told", not find(tag + " old")); w("run_1.log", f"begin {tag} Å film\r\n100 frames\r\nframe 2"); j = wait(lambda: find(tag + " Å film")); time.sleep(2.2); j = find(tag + " Å film"); ok(tag + ": half a line waits", j and not j["progress"], j); w("run_1.log", "5 left 1:05\r\n"); j = wait(lambda: (find(tag + " Å film") or {}).get("progress") and find(tag + " Å film")); ok(tag + ": progress and time left", j and abs(j["progress"] - .25) < .01 and 50 < (j["remaining"] or 0) < 70, j)
    w("run_2.log", ("\ufeff" if bom else "") + f"begin {tag} second\r\nerror: disk full\r\naborted\r\n"); j = wait(lambda: (find(tag + " second") or {}).get("state") == "failed" and find(tag + " second")); ok(tag + ": the next log, and why it failed", j and j["detail"] == "Disk full", j)
    open(os.path.join(d, "run_2.log"), "wb").write(b"\xff\xfe" if bom else b""); time.sleep(2.5); w("run_2.log", f"begin {tag} third\r\n"); ok(tag + ": a log that starts anew", wait(lambda: find(tag + " third")) and not find(tag + " Å film")); w("run_2.log", "cancelled\r\n"); ok(tag + ": called off without a word", wait(lambda: not find(tag + " third")))
# ---- an app that is closed and opened again ----
APP = os.path.join(T, "fbqueue.exe"); shutil.copy(os.path.join(os.environ["WINDIR"], "System32", "cmd.exe"), APP); LOG = os.path.join(T, "q.log"); open(LOG, "w").write("finished: Long ago\n"); put("t-closed", {"name": "closed", "app": "fbqueue", "after": 0, "log": {"file": LOG, "done": "finished: (?<name>.+)"}}); time.sleep(3)
for n in ("first", "second"):
    p = subprocess.Popen([APP, "/k"], stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, creationflags=0x08000000); time.sleep(3); ok(n + " time it is opened: no old news", not [a for a in call("GET", "/v1/activities") if a["title"] in ("Long ago", "News first")]); open(LOG, "a").write("finished: News " + n + "\n"); ok("and what is new is told", wait(lambda: find("News " + n))); p.kill(); p.wait(); time.sleep(2.5); [call("DELETE", "/v1/activities/" + urllib.request.quote(a["id"], safe="")) for a in call("GET", "/v1/activities") if a["title"].startswith("News")]
# ---- live: window titles ----
WIN = os.path.join(T, "w.py"); open(WIN, "w").write('''import sys, time, ctypes
from ctypes import wintypes
u = ctypes.windll.user32; u.CreateWindowExW.restype = wintypes.HWND; u.CreateWindowExW.argtypes = [wintypes.DWORD, wintypes.LPCWSTR, wintypes.LPCWSTR, wintypes.DWORD] + [ctypes.c_int] * 4 + [wintypes.HWND, wintypes.HMENU, wintypes.HINSTANCE, ctypes.c_void_p]
h = wintypes.HWND(u.CreateWindowExW(0x08080020, "Static", sys.argv[1].split("@")[0], 0x00CF0000, -1200, 700, 320, 120, None, None, None, None)); u.SetLayeredWindowAttributes(h, 0, 2, 2); u.SetWindowPos(h, wintypes.HWND(1), 0, 0, 0, 0, 0x53); m = wintypes.MSG()
for s in sys.argv[1:]:
    t, n = s.split("@"); u.SetWindowTextW(h, t); e = time.time() + float(n)
    while time.time() < e:
        while u.PeekMessageW(ctypes.byref(m), None, 0, 0, 1): u.DispatchMessageW(ctypes.byref(m))
        time.sleep(.03)
''')
put("t-title", {"name": "Song Maker", "app": "python.exe", "icon": "audio", "after": 1, "title": {"start": "^Mixing (?<name>\\w+)", "progress": "^Exporting (?<percent>[\\d.,]+)% - (?<name>\\w+)", "failed": "^Failed: (?<why>.+)"}})
def titles(name, want, *steps):
    si = subprocess.STARTUPINFO(); si.dwFlags = 1; si.wShowWindow = 4; p = subprocess.Popen([sys.executable, WIN, *steps], startupinfo=si, creationflags=0x08000000); hist = []; e = time.time() + sum(float(s.split("@")[1]) for s in steps) + 4
    while time.time() < e:
        j = find(name); s = j and j["state"]
        if not hist or hist[-1] != s: hist.append(s)
        time.sleep(.2)
    p.wait(); hist = [h for i, h in enumerate(hist) if i or h]; ok(f"title, {name}: {want}", hist == want, hist)
time.sleep(1.5); th = [threading.Thread(target=f, args=a) for f, a in ((grows, ("plain", "utf-8")), (grows, ("wide", "utf-16")), (titles, ("Alpha", ["running", "done"], "Exporting 10,5% - Alpha@3", "Exporting 95% - Alpha@2", "Song Maker@6")), (titles, ("Beta", ["running", None], "Exporting 10% - Beta@3", "Exporting 40% - Beta@2", "Song Maker@6")), (titles, ("Gamma", ["running", "failed"], "Mixing Gamma@4", "Failed: no space@4")), (titles, ("Delta", ["running", "done"], "Mixing Delta@4", "Song Maker@6")), (titles, ("Zeta", ["running", None], "Mixing Zeta@4")))]
[t.start() for t in th]; [t.join() for t in th]
# ---- off and broken ----
call("POST", "/v1/settings", {"recipesOff": ["t-plain"]}); off = next(r for r in call("GET", "/v1/recipes")["recipes"] if r["id"] == "t-plain"); ok("switched off", not off["on"]); put("t-plain", None, "{ nonsense"); ok("a mistake shows in the list", wait(lambda: next(r for r in call("GET", "/v1/recipes")["recipes"] if r["id"] == "t-plain")["problem"]))
put("epic-games", {"name": "My own Epic", "app": "x", "title": {"start": "a"}}); ok("one of your own takes the place of a shipped one", wait(lambda: [r["name"] for r in call("GET", "/v1/recipes")["recipes"] if r["id"] == "epic-games"] == ["My own Epic"]))
[os.remove(f) for f in set(mine)]; call("POST", "/v1/settings", {"recipesOff": []}); ok("and back again", wait(lambda: [r["shipped"] for r in call("GET", "/v1/recipes")["recipes"]] == [True, True]))
print("all good" if not bad else f"{len(bad)} BAD: {bad}"); sys.exit(bool(bad))
