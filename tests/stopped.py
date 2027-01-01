"""Real Claude Code against a stand-in model, stopped with Esc: before the first word, at a question of permission and at a question. The island must let go of it each time.
Needs its own copy of the app: eval "$(tests/copy.sh stopped)"; python tests/stopped.py"""
import threading
import mockai, agents
from http.server import ThreadingHTTPServer
from agents import *
sys.stdout.reconfigure(encoding="utf-8"); C = os.environ["COPY"]; agents.S = C; agents.PORT = PORT = 8811; ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True)
real = mockai.H.claude
def claude_(s, b):
    if "HANG" in json.dumps([m for m in b.get("messages", []) if m.get("role") == "user"][-1:]) and b.get("stream"): time.sleep(20)
    return real(s, b)
mockai.H.claude = claude_; srv = ThreadingHTTPServer(("127.0.0.1", PORT), mockai.H); srv.daemon_threads = True; threading.Thread(target=srv.serve_forever, daemon=True).start()
of = lambda name: next((a for a in state()["agents"] if a["project"] == name), None); is_ = lambda name, *s: until(lambda: (of(name) or {}).get("state") in s, 8)
call("POST", "/v1/connect", {"what": "claude", "on": True})
def one(name, prompt, before, wait=1.0):
    d = os.path.join(C, "work", name); os.makedirs(d, exist_ok=True); c = claude(d)
    try:
        c.wait(["shift+tab", "shortcuts"], 20); time.sleep(.4); c.type(prompt + "\r"); got = is_(name, before); ok(f"{name}: shown as {before.lower()}", got, of(name)); time.sleep(wait); ok(f"{name}: still so while it goes on", (of(name) or {}).get("state") == before, of(name))
        c.type("\x1b"); t = time.time(); gone = is_(name, "Idle"); ok(f"{name}: let go after Esc", gone, of(name)); print(f"     after {time.time() - t:.1f} s"); ok(f"{name}: nothing left in the pill, no card", until(lambda: state()["primary"] != "agents" and state()["requests"] == 0, 3), state()["primary"])
        if name == "early": c.type("\x15please make the marker file\r"); ok("early: used again, it is back", is_(name, "Waiting"), of(name)); c.type("\x1b"); is_(name, "Idle")
    finally: c.close()
one("early", "HANG please", "Working", 5); one("instant", "HANG please", "Working", 0); one("permission", "please make the marker file", "Waiting"); one("question", "ZQUESTION", "Waiting")
# A turn that is over while a helper of it goes on: Claude's file says idle, and the island must not believe it
f = os.path.join(C, "claude", "sessions", "1.json"); os.makedirs(os.path.dirname(f), exist_ok=True); W = r"D:\work\behind"; ev = lambda n, **k: hook("claude", {"hook_event_name": n, "session_id": "behind-1", "cwd": W, **k})
ev("UserPromptSubmit", prompt="go"); json.dump({"sessionId": "behind-1", "status": "busy"}, open(f, "w")); ev("Stop", background_tasks=[{"description": "the tests"}]); json.dump({"sessionId": "behind-1", "status": "idle"}, open(f, "w")); time.sleep(3.5); ok("a helper that goes on keeps it busy", of("behind")["state"] == "Working", of("behind"))
ev("Stop", last_assistant_message="Done"); time.sleep(1.5); ok("and it ends as done", of("behind")["state"] in ("Done", "Idle") and of("behind")["doing"] == "", of("behind"))
ev("UserPromptSubmit", prompt="again"); ok("the next turn can be stopped again", is_("behind", "Idle"), of("behind")); open(f, "w").write("{ half a fi"); ev("UserPromptSubmit", prompt="again"); time.sleep(3); ok("a file that is being written says nothing", of("behind")["state"] == "Working", of("behind")); os.remove(f); ev("SessionEnd")
