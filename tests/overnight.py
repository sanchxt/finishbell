"""Staying awake, the look before leaving, stuck jobs, usage limits. usage: overnight.py part...   Needs a copy started by dev.sh.
"awake" asks Windows itself whether something keeps the PC up. The battery, a waiting restart and a full drive are pretended."""
import datetime
from mw import *
S = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch")
ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True)
def until(f, t=10):
    e = time.time() + t
    while time.time() < e:
        r = f()
        if r: return r
        time.sleep(.15)
note = lambda key: next((n for n in state()["notices"] if n["key"] == key), None)
world = lambda **k: call("POST", "/v1/test", {"world": k})
sets = lambda **k: call("POST", "/v1/settings", k)
drop = lambda *ids: [call("DELETE", "/v1/activities/" + i) for i in ids]
def required():
    """Execution state of the whole PC, as Windows sees it: bit 1 is "the system is required"."""
    v = wintypes.ULONG(); ctypes.windll.powrprof.CallNtPowerInformation(16, None, 0, ctypes.byref(v), 4); return v.value

def awake():
    sets(keepAwake=True, awakeBattery=0); world(); time.sleep(3); base = required(); ok("idle: nothing asked for", not state()["awake"])
    job("ov1", title="shot_04", state="running", progress=.62); ok("a running job keeps it awake", until(lambda: state()["awake"])); now = required(); print("     Windows says", bin(base), "->", bin(now), "(already set by another program)" if base & 1 else ""); ok("Windows agrees", now & 1)
    ok("what Windows would say on shutdown", "shot_04 is still running" == until(lambda: state()["reason"]), state()["reason"])
    world(battery=80); ok("on battery: lets go", until(lambda: not state()["awake"], 5)); sets(awakeBattery=50); ok("on battery, allowed down to 50%", until(lambda: state()["awake"], 5)); world(battery=49); ok("below that: lets go", until(lambda: not state()["awake"], 5))
    world(); until(lambda: state()["awake"], 5); sets(keepAwake=False); ok("switched off: lets go", until(lambda: not state()["awake"], 5)); sets(keepAwake=True, awakeBattery=0); until(lambda: state()["awake"], 5); job("ov1", state="done"); ok("done: lets go a moment later", until(lambda: not state()["awake"], 8)); ok("no reason left", until(lambda: state()["reason"] == "", 4), state()["reason"])
    call("POST", "/v1/awake", {"hours": 1}); ok("by hand, for an hour", state()["awake"]); call("POST", "/v1/awake", {"hours": 0}); ok("and off again", not state()["awake"]); drop("ov1")

def shutdown():
    """Asks the way Windows does when it wants to shut down, without shutting down."""
    q = lambda l=0: u.SendMessageW(wintypes.HWND(state()["input"]), 0x11, 0, wintypes.LPARAM(l)); back = lambda: u.SendMessageW(wintypes.HWND(state()["input"]), 0x16, 0, 0)
    ok("nothing running: agrees", q() == 1); back(); job("sd1", title="Trailer v2", state="running", progress=.4); until(lambda: state()["reason"], 4); ok("work running: says no", q() == 0); back()
    b = ctypes.create_unicode_buffer(256); n = wintypes.DWORD(256); f = u.ShutdownBlockReasonQuery; ok("with the reason", f(wintypes.HWND(state()["input"]), b, ctypes.byref(n)) and b.value == "Trailer v2 is still running", b.value)
    ok("closing only this app is fine", q(1) == 1); back(); ok("no way to say no: agrees", q(0x40000000) == 1); back(); sets(warnShutdown=False); time.sleep(1.3); ok("switched off: agrees", q() == 1); back(); sets(warnShutdown=True); drop("sd1")

def lid():
    """Works on a copy of the power plan, which is deleted again. The plan in use is never touched. Needs a copy started with FINISHBELL_SCHEME."""
    g = os.environ["FINISHBELL_SCHEME"]
    def ac():
        t = subprocess.run(["powercfg", "/qh", g, "4f971e89-eebd-4455-a8de-9e59040e7347", "5ca83367-6e45-459f-a27b-476b1d01c936"], capture_output=True, text=True).stdout; l = [x for x in t.splitlines() if "AC Power" in x or "0x0000000" in x]; return int(l[-2].split("0x")[1], 16) if len(l) > 1 else t
    was = ac(); print("     lid value before:", was); sets(awakeLid=True, keepAwake=True); job("ld1", title="Night render", state="running"); ok("while work runs, a closed lid does nothing", until(lambda: ac() == 0, 6), ac()); ok("the old value is written down", os.path.exists(os.path.join(HOME, "lid.txt")))
    world(battery=90); ok("on battery it goes back", until(lambda: ac() == was, 6), ac()); world(); until(lambda: ac() == 0, 6); job("ld1", state="done"); ok("and when the work is done", until(lambda: ac() == was, 8), ac()); ok("nothing left behind", until(lambda: not os.path.exists(os.path.join(HOME, "lid.txt")), 5)); sets(awakeLid=False); drop("ld1")

def care():
    sets(warnTrouble=True, keepAwake=True); world(restart=False, room=500 << 30); job("ca1", title="Night render", state="running", progress=.1); time.sleep(5); ok("all well: no word", note("trouble") is None, note("trouble"))
    world(restart=True, room=1 << 30, battery=40); n = until(lambda: (lambda x: x and len(x["rows"]) == 3 and x)(note("trouble")), 6); ok("three things could stop it", n and [r[0] for r in n["rows"]] == ["restart", "battery", "diskC:"], note("trouble"))
    tap("note:trouble", "noteoff:trouble"); time.sleep(4.5); ok("dismissed: not said again", note("trouble") is None); world(restart=False, room=500 << 30); time.sleep(4.5); world(restart=True, room=500 << 30); ok("a new trouble is", until(lambda: note("trouble"), 6))
    call("POST", "/v1/check"); n = until(lambda: note("check"), 3); ok("the look before leaving", n and n["title"] == "Before you leave" and "Night render" in n["rows"][0][1] and any(r[0] == "awake" for r in n["rows"]) and any(r[0] == "restart" for r in n["rows"]), n); time.sleep(1.6); shot(os.path.join(S, "ov_check.png"))
    world(restart=False, room=500 << 30); call("POST", "/v1/check"); time.sleep(.4); n = note("check"); ok("all set", n["title"] == "All set, you can leave", n); call("POST", "/v1/close"); ok("closed: it does not stay", until(lambda: note("check") is None, 3)); drop("ca1"); world()

def stuck():
    H = os.path.join(S, "..", "src", "Finishbell", "bin", "Debug", "net10.0-windows10.0.22621.0", "win-x64", "bin", "finishbell.exe"); new = 0x10; hid = subprocess.STARTUPINFO(); hid.dwFlags = 1; hid.wShowWindow = 7 # opens minimised, so it takes no focus
    run = lambda *a: subprocess.Popen([H, "run", "--title", a[0], *a[1:]], creationflags=new, startupinfo=hid, env={**os.environ, "FINISHBELL_HOME": HOME}); of = lambda t, k: next((n for n in state()["notices"] if n["key"].startswith(k) and t in n["title"]), None)
    world(patience=8); a = run("Asker", sys.executable, "-c", "input('Overwrite shot_04.png? [y/N] ')"); b = run("Sleeper", sys.executable, "-c", "import time; print('starting', flush=True); time.sleep(120)"); c = run("Busy", sys.executable, "-c", "import time\ne=time.time()+40\nwhile time.time()<e: sum(range(9999))"); d = run("Talker", sys.executable, "-c", "import time\nfor i in range(70): print('Is this a question? line',i,flush=True); time.sleep(.5)")
    n = until(lambda: of("Asker", "ask-"), 14); ok("a question is noticed, in its own words", n and "Overwrite shot_04.png? [y/N]" in n["rows"][0][1], n); n = until(lambda: of("Sleeper", "quiet-"), 26); ok("a silent, idle command is noticed", n and "gone quiet" in n["title"], state()["notices"])
    ok("a busy silent one is not", of("Busy", "quiet-") is None); ok("a talking one is not", of("Talker", "ask-") is None and of("Talker", "quiet-") is None); [subprocess.run(["taskkill", "/T", "/F", "/PID", str(p.pid)], capture_output=True) for p in (a, b, c, d)]; ok("over: the notices go", until(lambda: not [x for x in state()["notices"] if x["key"][:4] in ("ask-", "quie")], 6), state()["notices"])
    for s in (100, 110, 105): job("slow", title="build", state="running", key="D:/slow|make", elapsed=s); job("slow", state="done")
    job("slow", title="build", state="running", key="D:/slow|make", elapsed=200); time.sleep(1.5); ok("twice as long: not yet", of("build", "quiet-") is None); job("slow", state="done"); job("slow", title="build", state="running", key="D:/slow|make", elapsed=900); ok("far longer than usual is said", until(lambda: of("build", "quiet-"), 4), state()["notices"]); world(); [drop(x["id"]) for x in call("GET", "/v1/activities")]

def limits():
    sets(resumeLimits=False, keepAwake=True); L = os.path.join(S, "codex", "limit.jsonl"); sid = "0199a213-81c0-7800-8aa1-bbab2a035a53"; soon = int(time.time()) + 14
    say = lambda name, **k: hook("codex", {"hook_event_name": name, "session_id": sid, "cwd": r"D:\work\shop", "transcript_path": L, **k})
    open(L, "w").write(""); say("UserPromptSubmit", prompt="Add tests"); time.sleep(.3); line = lambda p: open(L, "a").write(json.dumps({"timestamp": "x", "type": "event_msg", "payload": p}) + "\n")
    line({"type": "task_started"}); line({"type": "token_count", "rate_limits": {"primary": {"used_percent": 100.0, "window_minutes": 300, "resets_at": soon}, "secondary": {"used_percent": 40.0, "window_minutes": 10080, "resets_at": soon + 99999}}}); time.sleep(6); ok("a full window alone is no stop", note("limit") is None)
    soon = int(time.time()) + 24; line({"type": "token_count", "rate_limits": {"primary": {"used_percent": 100.0, "window_minutes": 300, "resets_at": soon}}}); line({"type": "task_complete", "error": {"message": "You've hit your usage limit.", "codex_error_info": "usage_limit_exceeded"}})
    n = until(lambda: note("limit"), 8); ok("Codex at its limit", n and n["title"] == "Codex hit its limit" and n["rows"][0][3] == "Go on then", n); snap("note:limit", os.path.join(S, "ov_limit.png")); tap("note:limit", f"note:limit:{sid}"); time.sleep(.4); ok("asked to go on", "Goes on by itself" in note("limit")["rows"][0][2], note("limit")); ok("the PC stays up for it", until(lambda: state()["awake"], 4))
    ok("and it does, once the limit is over", until(lambda: state()["resumed"].startswith(f'codex resume {sid} "'), 32), state()["resumed"]); ok("the notice goes", note("limit") is None); call("POST", "/v1/close")
    c = "11111111-2222-4333-8444-555555555555"; hook("claude", {"hook_event_name": "UserPromptSubmit", "session_id": c, "cwd": r"D:\work\blog", "prompt": "x"}); call("POST", "/v1/statusline", {"rate_limits": {"five_hour": {"used_percentage": 100, "resets_at": int(time.time()) + 3600}}}); time.sleep(.3); hook("claude", {"hook_event_name": "StopFailure", "session_id": c, "error": "rate_limit"})
    n = until(lambda: note("limit"), 4); ok("Claude goes on by itself: only told", n and "Claude goes on by itself" in n["rows"][0][2] and n["rows"][0][3] == "", n); hook("claude", {"hook_event_name": "PreToolUse", "session_id": c, "tool_name": "Read", "tool_input": {}}); ok("it went on: the notice goes", until(lambda: note("limit") is None, 3)); [hook("claude", {"hook_event_name": "SessionEnd", "session_id": x}) for x in (c, sid)]

for p in sys.argv[1:]: print("--", p); globals()[p]()
