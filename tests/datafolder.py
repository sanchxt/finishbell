"""Moving the data folder: what goes along, what stays, what is refused, and a drive that is not there. Starts and stops the test copy several times. usage: datafolder.py"""
import shutil, subprocess, urllib.error
from mw import *
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); S = os.path.join(ROOT, ".scratch"); T = os.path.join(S, "data-test"); ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True)
def post(**b):
    try: return 200, call("POST", "/v1/data-folder", b)
    except urllib.error.HTTPError as e: return e.code, json.load(e)
def until(f, s=25):
    t = time.time()
    while time.time() - t < s:
        try:
            if f(): return True
        except Exception: pass
        time.sleep(.15)
    return False
at = lambda: call("GET", "/v1/settings")["dataFolder"]; same = lambda a, b: os.path.normcase(a) == os.path.normcase(b); ls = lambda d: sorted(os.listdir(d)); here = lambda *p: os.path.exists(os.path.join(*p))
def move(to, op="move"):
    pid = json.load(open(os.path.join(HOME, "api.json"))); r = post(folder=to, op=op); until(lambda: json.load(open(os.path.join(HOME, "api.json"))) != pid); time.sleep(.5); return r
shutil.rmtree(T, ignore_errors=True); os.makedirs(os.path.join(T, "full")); open(os.path.join(T, "full", "holiday.txt"), "w").write("mine"); os.makedirs(os.path.join(HOME, "scenes"), exist_ok=True); os.makedirs(os.path.join(HOME, "backups"), exist_ok=True); open(os.path.join(HOME, "backups", "t.json"), "w").write("{}")
ok("starts in the usual folder", same(at(), HOME), at()); call("POST", "/v1/settings", {"weatherName": "Testville"})
for bad in ("relative", "\\\\server\\share", r"C:\Windows\Temp", r"C:\Program Files\x", "Q:\\x", os.path.join(HOME, "in")): c, r = post(folder=bad, op="move"); ok("refused: " + bad, c == 409 and len(r["error"]) > 10, r)
c, r = post(folder=os.path.join(T, "full")); ok("a folder with other things gets one inside", c == 200 and r["folder"].endswith("full\\Finishbell") and not here(r["folder"]), r)
before = {f for f in ls(HOME) if f in ("settings.json", "history.json", "scenes", "backups", "week.json", "usual.json")}; c, r = move(os.path.join(T, "full")); D = os.path.join(T, "full", "Finishbell"); ok("moved", c == 200 and same(at(), D), (r, at()))
ok("everything went along", before <= set(ls(D)), (before, ls(D))); ok("and is gone from the old one", not [f for f in before if here(HOME, f)], ls(HOME)); ok("what others look for stays", here(HOME, "api.json") and here(HOME, "data-folder.txt")); ok("the settings are the same", call("GET", "/v1/settings")["weatherName"] == "Testville"); ok("other files untouched", open(os.path.join(T, "full", "holiday.txt")).read() == "mine")
acl = subprocess.run(["icacls", D], capture_output=True, text=True).stdout; ok("only its owner can read it", "(I)" not in acl and "Users:" not in acl, acl)
call("POST", "/v1/settings", {"weatherName": "Second"}); ok("new settings are written there", "Second" in open(os.path.join(D, "settings.json")).read() and not here(HOME, "settings.json"))
c, r = move(os.path.join(T, "other")); O = os.path.join(T, "other"); ok("from there to another", same(at(), O) and not here(D) and here(T, "full", "holiday.txt"), (at(), here(D)))
shutil.copytree(O, os.path.join(T, "copy")); c, r = post(folder=os.path.join(T, "copy")); ok("says when there is data already", r["found"], r); c, r = post(folder=os.path.join(T, "copy"), op="move"); ok("and does not write over it", c == 409, r)
move(os.path.join(T, "copy"), "use"); ok("uses it when asked", same(at(), os.path.join(T, "copy")) and here(O, "settings.json"), at())
# The drive is not there
call("POST", "/v1/quit", {}); time.sleep(1.5); os.rename(os.path.join(T, "copy"), os.path.join(T, "away")); W = lambda *x: os.path.join(S, *x); env = {**os.environ, "FINISHBELL_TEST": "1", "FINISHBELL_HOME": HOME, "FINISHBELL_SHELL_ROOT": W("shell-root"), "FINISHBELL_WATCH_ROOT": W("watch-root"), "FINISHBELL_TOOLS_ROOT": W("tools-root"), "FINISHBELL_AGENT_ROOT": W("agent-root"), "FINISHBELL_BLENDER_ROOT": W("blender-root"), "FINISHBELL_WEATHER": "http://127.0.0.1:8797", "KILO_CONFIG_DIR": W("kilo-config"), "CLAUDE_CONFIG_DIR": W("claude"), "CODEX_HOME": W("codex")}; EXE = os.environ.get("FINISHBELL_EXE") or os.path.join(ROOT, r"src\Finishbell\bin\Debug\net10.0-windows10.0.22621.0\win-x64\Finishbell.exe"); old = open(os.path.join(HOME, "api.json")).read(); p = subprocess.Popen([EXE], env=env)
ok("starts without the drive", until(lambda: open(os.path.join(HOME, "api.json")).read() != old and call("GET", "/v1/settings")["dataProblem"])); n = [x for x in state()["notices"] if x["key"] == "data"]; ok("and says so", n and "is not there" in n[0]["rows"][0][1], n); call("POST", "/v1/quit", {}); p.wait(10)
os.rename(os.path.join(T, "away"), os.path.join(T, "copy")); p = subprocess.Popen([EXE], env=env); ok("back again once the drive is", until(lambda: same(at(), os.path.join(T, "copy")) and call("GET", "/v1/settings")["weatherName"] == "Second"), at())
c, r = move(""); ok("back to the usual folder", same(at(), HOME) and here(HOME, "settings.json") and not here(HOME, "data-folder.txt") and call("GET", "/v1/settings")["weatherName"] == "Second", (r, at(), ls(HOME)))
call("POST", "/v1/settings", {"weatherName": ""}); shutil.rmtree(T, ignore_errors=True); shutil.rmtree(os.path.join(HOME, "until-it-is-back"), ignore_errors=True)
