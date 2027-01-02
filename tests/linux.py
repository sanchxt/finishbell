"""Windows' own Linux (WSL), as far as it can be tried on a PC without one: a stand-in for wsl.exe starts the real helper in a home folder of its own. It shows that only
plain words reach wsl.exe, that a sleeping Linux is left alone, that the connection is let go when nothing runs, and that the helper knocks when something does.
It does not show WSL itself. The test copy must have FINISHBELL_WSL pointing at the stand-in (.scratch/ssh/wsl.cmd). About half a minute."""
import shutil, subprocess, threading
from mw import *
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); S = os.path.join(ROOT, ".scratch", "ssh"); H = os.path.join(S, "linux"); bad = []; PY = sys.executable; NOWIN = 0x08000000; LOG = os.path.join(S, "wsl.log"); RUN = os.path.join(S, "wsl.on")
def ok(n, v, x=""): print(("ok   " if v else "BAD  ") + n, "" if v else x, flush=True); v or bad.append(n)
def wait(f, s=12):
    e = time.time() + s
    while time.time() < e:
        r = f()
        if r: return r
        time.sleep(.1)
def m(**k): return call("POST", "/v1/machines", k, 60)["machines"] if k else call("GET", "/v1/machines")["machines"]
def box(): return next((x for x in m() if x["kind"] == "wsl"), {})
def jobs(): return [a for a in call("GET", "/v1/activities") if a["id"].startswith("on-")]
def find(t): return next((a for a in jobs() if a["title"] == t), None)
def calls(): return [json.loads(l) for l in open(LOG)] if os.path.exists(LOG) else []
def awake(on): open(RUN, "w").write("Testbuntu\n" if on else "")
def there(*a, **k): return subprocess.Popen([PY, os.path.join(H, ".finishbell", "finishbell"), *a], env={**os.environ, "HOME": H, "FINISHBELL_HOME": HOME}, creationflags=NOWIN, text=True, **k)
STAND = r'''import json, os, subprocess, sys
d = os.path.dirname(os.path.abspath(__file__)); a = sys.argv[1:]; open(os.path.join(d, "wsl.log"), "a").write(json.dumps(a) + "\n")
if a[0] == "--list": print(open(os.path.join(d, "wsl.on")).read()); sys.exit()
assert a[:5] == ["-d", "Testbuntu", "--cd", "~", "--exec"] and a[5] == "python3", a
h = os.path.join(d, "linux"); sys.exit(subprocess.call([sys.executable, *a[6:]], cwd=h, env={**os.environ, "HOME": h, "FINISHBELL_REST": "0.05"}))
'''
if __name__ == "__main__":
    [m(op="remove", id=x["id"]) for x in m()]; [call("DELETE", "/v1/activities/" + a["id"]) for a in jobs()]; shutil.rmtree(H, ignore_errors=True); os.makedirs(H); open(os.path.join(S, "wsl.py"), "w").write(STAND); os.path.exists(LOG) and os.remove(LOG); awake(False)
    ok("offers the Linux there is", call("GET", "/v1/machines")["linux"] == ["Testbuntu"]); m(op="add", kind="wsl", host="Testbuntu"); ok("asleep: left alone", wait(lambda: box()["state"] == "Resting" and box()["good"] and not box()["problem"]) and all(c[0] == "--list" for c in calls()) and len(calls()) > 0, (box(), calls()))
    awake(True); ok("awake: puts its file there and connects", wait(lambda: os.path.exists(os.path.join(H, ".finishbell", "alive")), 15), (box(), calls())); ok("only plain words", all(re_ok(w) for c in calls() for w in c) if (re_ok := lambda w: all(ch.isalnum() or ch in "./-~" for ch in w)) else 0, calls()); pc = open(os.path.join(H, ".finishbell", "pc")).read(); ok("knows where to knock", pc.endswith("finishbell.exe") and os.path.exists(pc), pc)
    ok("nothing runs: it lets go", wait(lambda: box()["state"] == "Resting" and not os.path.exists(os.path.join(H, ".finishbell", "alive")), 10), box()); awake(False); time.sleep(5); n = len([c for c in calls() if "serve" in c]); time.sleep(4.5); ok("and stays away", len([c for c in calls() if "serve" in c]) == n); awake(True)
    t = time.time(); p = there("run", "--title", "Train", PY, "-c", "import time\nfor i in range(1,9): print('epoch %d/8'%i, flush=True); time.sleep(1)", stdout=subprocess.DEVNULL); ok("a job knocks, and shows within seconds", wait(lambda: find("Train"), 6), box()); ok("how long it took", time.time() - t < 6); print("     shown after %.1f s" % (time.time() - t)); ok("and is done", wait(lambda: find("Train")["state"] == "done", 14), find("Train")); p.wait()
    wait(lambda: box()["state"] == "Resting", 9); got = {}; q = there("hook", "claude", stdin=subprocess.PIPE, stdout=subprocess.PIPE); th = threading.Thread(target=lambda: got.update(o=q.communicate(json.dumps({"hook_event_name": "PermissionRequest", "session_id": "w1", "cwd": "/home/me/app", "tool_name": "Bash", "tool_input": {"command": "ls"}}), timeout=40)[0])); th.start(); ok("a question knocks too", wait(lambda: state()["requests"], 8)); time.sleep(1); tap("agents", "deny"); th.join(10); ok("and gets its answer", "deny" in (got.get("o") or ""), got)
    m(op="remove", id=box()["id"]); ok("removed: nothing stays", not os.path.exists(os.path.join(H, ".finishbell")) or os.listdir(os.path.join(H, ".finishbell")) == [], os.listdir(H)); print("all good" if not bad else f"{len(bad)} BAD: {bad}"); sys.exit(bool(bad))
