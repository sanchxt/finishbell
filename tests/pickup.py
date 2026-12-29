"""What a restart cut off. usage: pickup.py before | after   A copy is started with FINISHBELL_VISIT=one, "before" fills it and kills it,
then it is started again with FINISHBELL_VISIT=two for "after". The PC itself is not restarted."""
from mw import *
S = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch"); W = os.path.join(S, "again"); os.makedirs(W, exist_ok=True)
ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True)
def until(f, t=10):
    e = time.time() + t
    while time.time() < e:
        r = f()
        if r: return r
        time.sleep(.15)
note = lambda: next((n for n in state()["notices"] if n["key"] == "restart"), None); out = lambda n: os.path.join(W, n + ".txt")
SID = "0199a213-81c0-7800-8aa1-bbab2a035a99"
def before():
    for n in ("cmd", "ps", "bash"):
        if os.path.exists(out(n)): os.remove(out(n))
    job("pk1", title="night job", state="running", progress=.62, again={"command": f"\"{sys.executable}\" -c \"open('cmd.txt','w').write('ran & said %PATH')\"", "dir": W, "shell": "cmd"})
    job("pk2", title="ps job", state="running", again={"command": "\"a 'b' $(1+1)\" | Set-Content -Encoding utf8 ps.txt", "dir": W, "shell": "powershell"})
    job("pk3", title="bash job", state="running", again={"command": "x='a \"b\"'; echo \"$x $((1+1))\" > bash.txt", "dir": W, "shell": "bash"})
    job("pk4", title="gone folder", state="running", again={"command": "echo hi", "dir": W + "-gone", "shell": "cmd"})
    hook("codex", {"hook_event_name": "UserPromptSubmit", "session_id": SID, "cwd": W, "prompt": "Fix the login"}); time.sleep(7)
    f = os.path.join(HOME, "running.dat"); ok("written down", os.path.exists(f)); b = open(f, "rb").read(); ok("not readable as text", b"night job" not in b and "night job".encode("utf-16-le") not in b)
    ok("the windows too", os.path.exists(os.path.join(HOME, "windows.json")), "no windows.json")
def after():
    n = until(note); ok("says what was cut off", n and len(n["rows"]) == 6, n); r = {x[1]: x for x in n["rows"]}; print("    ", n["title"], *n["rows"], sep="\n      ")
    ok("a job with its progress", r["night job"][2] == "Stopped at 62%" and r["night job"][3] == "Run again", r); ok("a folder that is gone gets no button", r["gone folder"][3] == "", r); ok("the agent", any(x[3] == "Reopen" for x in n["rows"])); ok("and the windows", n["rows"][-1][0] == "windows")
    snap("note:restart", os.path.join(S, "pk_card.png")); ok("nothing has run by itself", not any(os.path.exists(out(x)) for x in ("cmd", "ps", "bash")))
    for t in ("night job", "ps job", "bash job"): ok("pressed " + t, tap("note:restart", f"note:restart:{r[t][0]}"))
    read = lambda n: open(out(n), encoding="utf-8-sig").read().strip() if os.path.exists(out(n)) else None
    ok("cmd ran", until(lambda: read("cmd") == "ran & said %PATH", 15), read("cmd")); ok("PowerShell ran", until(lambda: read("ps") == "a 'b' 2", 20), read("ps")); ok("bash ran", until(lambda: read("bash") == 'a "b" 2', 20), read("bash")); ok("what ran left the list", len(note()["rows"]) == 3, note())
    tap("note:restart", "noteoff:restart"); ok("dismissed", until(lambda: note() is None, 3)); call("POST", "/v1/close")
if __name__ == "__main__": globals()[sys.argv[1]]()
