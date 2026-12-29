"""Real updates of a throwaway installed copy, from a stand-in download page on this PC.
Needs dist/app (./publish.sh) and a newer signed release in .scratch/upd/new:
  FINISHBELL_KEY=.scratch/upd/key.pem FINISHBELL_OUT=.scratch/upd/new ./release.sh 0.9.0 "What is new"
usage: update.py [lane ...]   Lanes run side by side, each with its own copy, home and page."""
import base64, hashlib, http.server, json, os, shutil, subprocess, sys, threading, time, ctypes, urllib.request
from concurrent.futures import ThreadPoolExecutor
from ctypes import wintypes
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); S = os.path.join(ROOT, ".scratch"); U = os.path.join(S, "upd"); NEW = os.path.join(U, "new"); KEY = os.path.join(U, "key.pem")
OPENSSL = shutil.which("openssl") or r"C:\Program Files\Git\mingw64\bin\openssl.exe"; u = ctypes.windll.user32; bad = []
def sign(v, size, h, notes, key=KEY):
    said = f"finishbell-update-1\n{v}\n{size}\n{h}\n{notes}".encode()
    return base64.b64encode(subprocess.run([OPENSSL, "dgst", "-sha256", "-sign", key], input=said, capture_output=True, check=True).stdout).decode()

class Copy:
    """One installed copy with its own download page."""
    def __init__(s, name, port, **settings):
        s.name, s.dir = name, os.path.join(U, name); s.app, s.home, s.web = (os.path.join(s.dir, x) for x in ("app", "home", "web")); s.exe = os.path.join(s.app, "Finishbell.exe")
        shutil.rmtree(s.dir, ignore_errors=True); shutil.copytree(os.path.join(ROOT, "dist", "app"), s.app); os.makedirs(s.home); shutil.copytree(NEW, s.web); s.slow = 0; s.asked = []
        files = [os.path.relpath(os.path.join(d, f), s.app) for d, _, fs in os.walk(s.app) for f in fs]
        files.append("gone.txt"); open(os.path.join(s.app, "gone.txt"), "w").close(); open(os.path.join(s.app, "installed.txt"), "w").write("\n".join(files))
        display = json.load(open(os.path.join(S, "home", "settings.json"))).get("display", "primary")
        json.dump({"welcomed": True, "display": display, "media": False, "watchApps": False, "watchDownloads": False, "watchInstalls": False, "hotkeys": False, **settings}, open(os.path.join(s.home, "settings.json"), "w"))
        me = s
        class H(http.server.SimpleHTTPRequestHandler):
            def __init__(h, *a): super().__init__(*a, directory=me.web)
            def log_message(h, *a): me.asked.append(h.path)
            def copyfile(h, src, out):
                try:
                    while b := src.read(1 << 18): out.write(b); time.sleep(me.slow)
                except ConnectionError: pass # it hung up: the file was longer than signed
        s.srv = http.server.ThreadingHTTPServer(("127.0.0.1", port), H); threading.Thread(target=s.srv.serve_forever, daemon=True).start()
        for d in ("blender/5.3/scripts/addons", "tools", "agents", "shell", "watch"): os.makedirs(os.path.join(s.dir, d), exist_ok=True)
        s.env = {**os.environ, "FINISHBELL_TEST": "1", "FINISHBELL_HOME": s.home, "FINISHBELL_UPDATES": f"http://127.0.0.1:{port}/", "FINISHBELL_UPDATE_KEY": open(os.path.join(S, "update-key.pub")).read(),
            "FINISHBELL_TOOLS_ROOT": os.path.join(s.dir, "tools"), "FINISHBELL_AGENT_ROOT": os.path.join(s.dir, "agents"), "FINISHBELL_SHELL_ROOT": os.path.join(s.dir, "shell"), "FINISHBELL_WATCH_ROOT": os.path.join(s.dir, "watch"), "FINISHBELL_BLENDER_ROOT": os.path.join(s.dir, "blender"),
            **{k: os.path.join(s.dir, "agents", k) for k in ("CLAUDE_CONFIG_DIR", "CODEX_HOME", "KILO_CONFIG_DIR")}}
    def start(s): subprocess.Popen([s.exe], env=s.env); s.until(lambda: s.version(), 15, "start")
    def call(s, m, p, b=None):
        i = json.load(open(os.path.join(s.home, "api.json"))); r = urllib.request.Request(f"http://127.0.0.1:{i['port']}{p}", None if b is None else json.dumps(b).encode(), {"Authorization": "Bearer " + i["token"], "Content-Type": "application/json"}, method=m)
        with urllib.request.urlopen(r, timeout=20) as f: t = f.read(); return json.loads(t) if t else None
    def version(s):
        try: return s.call("GET", "/v1/ping")["version"]
        except Exception: return None
    def upd(s, op=None): return s.call("POST", "/v1/update", {"op": op} if op else {})
    def until(s, f, t, what=""):
        end = time.time() + t
        while time.time() < end:
            try:
                if r := f(): return r
            except Exception: pass
            time.sleep(.1)
        return None
    def page(s, **k):
        o = json.load(open(os.path.join(NEW, "update.json"))); key = k.pop("key", KEY); o.update(k)
        if "signature" not in k: o["signature"] = sign(o["version"], o["size"], o["sha256"], o["notes"], key)
        json.dump(o, open(os.path.join(s.web, "update.json"), "w"))
    def log(s): return open(os.path.join(s.home, "log.txt"), encoding="utf-8").read()
    def ok(s, what, good, more=""):
        print(("PASS " if good else "FAIL ") + f"[{s.name}] {what}" + (f"  {more}" if more and not good else ""), flush=True)
        if not good: bad.append(what)
    def end(s):
        try: s.call("POST", "/v1/quit", {})
        except Exception: pass
        s.srv.shutdown()
    def pids(s): return subprocess.run(["powershell", "-NoProfile", "-c", f"Get-Process Finishbell -ea 0 | ? Path -eq '{s.exe}' | % Id"], capture_output=True, text=True).stdout.split()

def trust():
    """What the page says is believed only when it is signed, and the installer only when it is the signed one."""
    c = Copy("trust", 8801); c.start(); other = os.path.join(c.dir, "other.pem"); subprocess.run([OPENSSL, "ecparam", "-name", "prime256v1", "-genkey", "-noout", "-out", other], check=True)
    c.page(version="0.1.0"); r = c.upd(); c.ok("same version: nothing newer", r["newer"] == "" and r["problem"] == "", r)
    c.page(version="0.0.9"); r = c.upd(); c.ok("older version is not offered", r["newer"] == "" and r["problem"] == "", r)
    c.page(key=other); r = c.upd(); c.ok("signed with another key: refused", r["newer"] == "" and "genuine" in r["problem"], r)
    old = json.load(open(os.path.join(NEW, "update.json"))); c.page(version="0.9.1", signature=old["signature"]); r = c.upd(); c.ok("version changed after signing: refused", r["newer"] == "" and "genuine" in r["problem"], r)
    c.page(notes="Changed", signature=old["signature"]); r = c.upd(); c.ok("notes changed after signing: refused", "genuine" in r["problem"], r)
    open(os.path.join(c.web, "update.json"), "w").write("<html>"); r = c.upd(); c.ok("not an answer at all", r["newer"] == "" and r["problem"], r)
    os.remove(os.path.join(c.web, "update.json")); r = c.upd(); c.ok("page is gone", "could not be reached" in r["problem"], r)
    c.page(); r = c.upd(); c.ok("newer version and its notes", r["newer"] == "0.9.0" and r["notes"] == old["notes"], r)
    f = os.path.join(c.web, "FinishbellSetup.exe"); b = bytearray(open(f, "rb").read()); b[len(b) // 2] ^= 1; open(f, "wb").write(b)
    c.upd("install"); r = c.until(lambda: (x := c.upd("status"))["problem"] and x, 15); c.ok("installer changed by one bit: thrown away", r and "not the real one" in r["problem"] and not os.path.exists(os.path.join(c.home, "update", "FinishbellSetup.exe")), r)
    open(f, "ab").write(b"x" * 5_000_000); c.upd(); c.upd("install"); r = c.until(lambda: (x := c.upd("status"))["step"] == "idle" and x["problem"] and x, 15); c.ok("installer too long: thrown away", bool(r), r)
    os.remove(f); c.upd(); c.upd("install"); r = c.until(lambda: "could not be downloaded" in (x := c.upd("status"))["problem"] and x, 15); c.ok("installer missing", bool(r), c.upd("status"))
    c.ok("still the old version, still running", c.version() == "0.1.0"); c.end()

def hand():
    """By hand, with work running and the settings window open."""
    c = Copy("hand", 8802, sounds=True, awayMinutes=15); add = os.path.join(c.dir, "blender", "5.3", "scripts", "startup", "finishbell_progress.py"); c.start()
    c.call("POST", "/v1/connect", {"what": "blender", "on": True}); add = next(os.path.join(d, f) for d, _, fs in os.walk(os.path.join(c.dir, "blender")) for f in fs); real = open(add, encoding="utf-8").read(); open(add, "w").write("# an older one")
    c.call("POST", "/v1/activities", {"id": "render", "title": "Render", "state": "running", "progress": .4}); c.slow = .05
    c.upd(); c.upd("install"); seen = []; c.until(lambda: seen.append(c.upd("status")) or seen[-1]["step"] == "waiting", 25)
    c.ok("downloads with a percentage", any(0 < x["progress"] < 1 for x in seen if x["step"] == "downloading"), seen[-1:]); c.ok("waits for the work", seen[-1]["step"] == "waiting", seen[-1])
    c.ok("no trace of the download among the jobs", [j["id"] for j in c.call("GET", "/v1/activities")] == ["render"]); time.sleep(4); c.ok("still waiting", c.version() == "0.1.0" and c.upd("status")["step"] == "waiting")
    w = subprocess.Popen([c.exe, "--settings", "--page", "About"], env=c.env); time.sleep(3)
    c.call("POST", "/v1/activities", {"id": "render", "state": "done"}); t = time.time(); down = c.until(lambda: c.version() is None, 20); t1 = time.time(); up = c.until(lambda: c.version() == "0.9.0", 30); t2 = time.time()
    c.ok("updates once the work is done", bool(up)); print(f"     [{c.name}] away for {t2-t1:.1f} s, whole install {t2-t:.1f} s"); c.ok("settings window closed by itself", w.poll() == 0, w.poll())
    st = c.call("GET", "/v1/settings"); c.ok("settings kept", st["sounds"] and st["awayMinutes"] == 15); c.ok("add-on copy brought up to date", bool(c.until(lambda: open(add, encoding="utf-8").read() == real, 5)))
    c.ok("files no longer needed are gone", not os.path.exists(os.path.join(c.app, "gone.txt"))); left = [f for d, ds, fs in os.walk(c.app) for f in fs + ds if ".replaced-" in f or f == ".update"]; c.ok("nothing left over", not left, left)
    c.ok("says so", "updated to 0.9.0" in c.log()); c.ok("download removed afterwards", bool(c.until(lambda: not os.path.exists(os.path.join(c.home, "update")), 25))); c.ok("one copy running", len(c.pids()) == 1, c.pids())
    r = c.upd(); c.ok("nothing newer now", r["newer"] == "" and not r["problem"], r); c.end()

def auto():
    """By itself: only when it is quiet, and only once per version if it fails."""
    c = Copy("auto", 8803, updateCheck=True, updateAuto=True); lock = open(os.path.join(c.app, "WebView2Loader.dll"), "rb") # Python opens files so that they cannot be renamed
    c.start(); c.call("POST", "/v1/activities", {"id": "b", "title": "Build", "state": "running"}); c.ok("finds and downloads it unasked", bool(c.until(lambda: c.upd("status")["step"] == "waiting", 25)), c.upd("status")); time.sleep(7); c.ok("a build holds it back", c.version() == "0.1.0" and c.upd("status")["step"] == "waiting")
    c.ok("nothing shown while it does that", len(c.call("GET", "/v1/activities")) == 1); c.call("POST", "/v1/activities", {"id": "b", "state": "done"}); up = c.until(lambda: "installer: failed" in c.log(), 60); c.until(lambda: c.version(), 15); left = [f for d, ds, fs in os.walk(c.app) for f in fs + ds if ".replaced-" in f or f == ".update"]
    c.ok("a file it cannot replace: everything goes back", bool(up) and c.version() == "0.1.0" and not left and os.path.exists(os.path.join(c.app, "gone.txt")), (up, c.version(), left)); n = len([x for x in c.asked if x.endswith(".exe")]); time.sleep(12); c.ok("does not try that version again by itself", len([x for x in c.asked if x.endswith(".exe")]) == n == 1, c.asked)
    lock.close(); c.upd(); c.upd("install"); c.ok("by hand it does, and works", bool(c.until(lambda: c.version() == "0.9.0", 40)), c.upd("status") if c.version() else "")
    c.end()

def alone():
    """By itself from start to finish. Needs no app in full screen: it would wait for that."""
    c = Copy("alone", 8804, updateCheck=True, updateAuto=True); c.start(); t = time.time(); c.ok("updates by itself", bool(c.until(lambda: c.version() == "0.9.0", 50))); print(f"     [{c.name}] {time.time()-t:.0f} s after the start"); c.end()

if __name__ == "__main__":
    lanes = [trust, hand, auto, alone]; pick = [l for l in lanes if not sys.argv[1:] or l.__name__ in sys.argv[1:]]
    def run(l):
        try: l()
        except Exception as e: import traceback; traceback.print_exc(); bad.append(l.__name__)
    with ThreadPoolExecutor(4) as p: list(p.map(run, pick))
    print("all passed" if not bad else f"{len(bad)} FAILED: {bad}"); sys.exit(bool(bad))
