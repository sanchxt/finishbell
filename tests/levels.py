"""The volume in the closed and the open island, and the message about an update with its button. The volume really moves by two percent and goes back. The mouse stays where it is.
Needs its own copy: eval "$(tests/copy.sh levels 8812)"; python tests/levels.py. With the word auto, in a fresh copy: only the update that is found by itself."""
import http.server, sys, threading
from mw import *
S = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch"); ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True); T = lambda **k: call("POST", "/v1/test", k); ids = lambda: [h["id"] for h in state()["hits"]]
def until(f, s=5):
    e = time.time() + s
    while time.time() < e:
        if f(): return True
        time.sleep(.05)
    return False
u.PostMessageW.argtypes = [ctypes.c_void_p, wintypes.UINT, ctypes.c_void_p, ctypes.c_void_p]; wheel = lambda d: u.PostMessageW(state()["input"], 0x20A, (d * 120 & 0xFFFF) << 16, 0); num = lambda: int(state()["pop"].split()[1]); pics = []
def pic(n): time.sleep(.6); f = f"{S}/level_{n}.png"; shot(f, 640, 420); pics.append(f)
# The update
class H(http.server.SimpleHTTPRequestHandler):
    def __init__(s, *a): super().__init__(*a, directory=os.path.join(S, "upd", "new"))
    def log_message(s, *a): pass
threading.Thread(target=http.server.ThreadingHTTPServer(("127.0.0.1", int(os.environ["FINISHBELL_UPDATES"].split(":")[2].strip("/"))), H).serve_forever, daemon=True).start(); note = lambda: next((n for n in state()["notices"] if n["key"] == "update"), None)
if "auto" in sys.argv:
    call("POST", "/v1/settings", {"updateAuto": False, "updateCheck": True}); ok("found by itself: said, with the button, and the card stays shut", until(lambda: note() is not None, 15) and not state()["open"], call("POST", "/v1/update", {"op": "status"}))
    call("POST", "/v1/open", {"focus": "note:update"}); ok("both buttons are there", until(lambda: {"note:update:get", "noteoff:update"} <= set(ids())), ids()); T(press="noteoff:update"); time.sleep(.4); ok("Later puts it away", note() is None); sys.exit()
call("POST", "/v1/settings", {"popSeconds": 3, "popVolume": True}); call("POST", "/v1/close"); wheel(-1); ok("closed: the wheel shows it", until(lambda: (state()["pop"] or "").startswith("volume"))); a = num(); pic("closed"); wheel(1); time.sleep(.4); b = num(); ok("two percent, and back", b - a == 2 or b >= 99, (a, b)); was = b
until(lambda: state()["pop"] is None, 6); call("POST", "/v1/open", {}); time.sleep(.8); h = state()["pill"][3]; ok("open: no line yet", "level" not in ids(), ids()); wheel(-1); ok("open: the line comes", until(lambda: "level" in ids()), ids()); time.sleep(.7); ok("the card makes room", abs(state()["pill"][3] - h - 38) < 2, (h, state()["pill"])); pic("home"); wheel(1); time.sleep(.3); ok("the volume is back", num() == was, num()); ok("and the line goes", until(lambda: "level" not in ids(), 6))
job("r", title="Render", state="running", progress=.4); hook("claude", {"hook_event_name": "UserPromptSubmit", "session_id": "l-1", "cwd": r"D:\work\shop", "prompt": "x"}); call("POST", "/v1/open", {"focus": "job:r"}); time.sleep(.5); wheel(-1); wheel(1); ok("with a job", until(lambda: "level" in ids()), ids()); pic("job")
out = {}; th = threading.Thread(target=lambda: out.update(r=hook("claude", {"hook_event_name": "PermissionRequest", "session_id": "l-1", "cwd": r"D:\work\shop", "tool_name": "Bash", "tool_input": {"command": "npm run build"}}, 60)), daemon=True); th.start(); until(lambda: state()["requests"] == 1); time.sleep(.6); ok("not over a question", "level" not in ids(), ids()); hook("claude", {"hook_event_name": "SessionEnd", "session_id": "l-1"}); th.join(4); call("POST", "/v1/activities", {"id": "r", "state": "done"}); call("POST", "/v1/close")
call("POST", "/v1/update", {"op": "install"}); ok("looked for by hand: the card opens with a button", until(lambda: note() and state()["open"] and "note:update:get" in ids(), 15), (note(), ids())); n = note(); ok("says which one and what you have", n and "0.9.0 is available" in n["title"] and n["rows"][0][3] == "Update" and n["rows"][0][1].startswith("You have "), n); pic("update")
T(press="note:update:get"); ok("the button starts it", until(lambda: "installer" in call("POST", "/v1/update", {"op": "status"})["problem"], 8), call("POST", "/v1/update", {"op": "status"}))
sheet(pics, S + "/levels.png", 2)
