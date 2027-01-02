"""Notices on the phone through a stand-in for ntfy, which keeps topics and streams them as the real one does: buttons for questions, the one quiet notice with the progress, pictures, Stop
and Run again, and taking a notice back. No real phone and no real ntfy server took part. usage: notices.py"""
import email.header, http.server, threading
from mw import *; from PIL import Image
S = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch"); bad = []; sent = []; gone = []; topics = {}; cv = threading.Condition(); T = temp()
def ok(n, v, x=""): print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True); v or bad.append(n)
def wait(f, s=8):
    e = time.time() + s
    while time.time() < e:
        r = f()
        if r: return r
        time.sleep(.1)
def sets(**k): return call("POST", "/v1/settings", k)
def act(i): return next((a for a in call("GET", "/v1/activities") if a["id"] == i), None)
class N(http.server.BaseHTTPRequestHandler):
    def log_message(s, *a): pass
    def no(s): s.send_response(200); s.send_header("Content-Length", "0"); s.end_headers()
    def do_POST(s):
        b = s.rfile.read(int(s.headers.get("Content-Length") or 0)).decode()
        with cv: sent.append(json.loads(b)) if s.path == "/" else topics.setdefault(s.path[1:], []).append(b); cv.notify_all()
        s.no()
    def do_PUT(s): b = s.rfile.read(int(s.headers["Content-Length"])); sent.append({"picture": b, "topic": s.path[1:], "message": str(email.header.make_header(email.header.decode_header(s.headers["Message"]))), "actions": json.loads(s.headers.get("Actions") or "[]"), "priority": int(s.headers["Priority"]), "file": s.headers["Filename"]}); s.no()
    def do_DELETE(s): gone.append(s.path.split("/")[-1]); s.no()
    def do_GET(s):
        t = s.path.split("/")[1]; s.send_response(200); s.end_headers(); n = 0
        try:
            s.wfile.write(b'{"event":"open"}\n'); s.wfile.flush()
            for _ in range(600):
                with cv: cv.wait_for(lambda: len(topics.get(t, [])) > n, .1); new = topics.get(t, [])[n:]; n += len(new)
                for m in new: s.wfile.write(json.dumps({"event": "message", "message": m}).encode() + b"\n")
                s.wfile.flush()
        except OSError: pass
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8796), N); srv.daemon_threads = True; threading.Thread(target=srv.serve_forever, daemon=True).start()
press = lambda m, l: (lambda a: urllib.request.urlopen(urllib.request.Request(a["url"], data=a["body"].encode(), method="POST")).read())(next(a for a in m["actions"] if a["label"] == l)); label = lambda m: [a["label"] for a in m.get("actions") or []]
def perm(**k): out = {}; t = threading.Thread(target=lambda: out.update(r=hook("claude", {"hook_event_name": "PermissionRequest", "session_id": "nt", "cwd": r"D:\x\shop", **k}, 60))); t.start(); return out, t
Q = lambda n, **k: {"questions": [{"question": "Which database?", "header": "DB", "multiSelect": False, "options": [{"label": x, "description": "About " + x} for x in ("Postgres", "SQLite", "None", "Four")[:n]], **k}]}
try:
    call("POST", "/v1/test", {"idle": 0}); sets(phone=True, phoneServer="http://127.0.0.1:8796", phoneTopic="new", phoneAnswer=True, phoneNames=True, phoneAlways=False, phoneView=True, phoneProgress=False, phoneButtons=False, phonePicture=False, away=True); code = sets()["phoneLinks"][0]["url"].split("#")[1]; ok("ring", call("POST", "/v1/phone/ring") is None and sent[-1]["priority"] == 5, sent)
    call("POST", "/v1/test", {"idle": 9999}); time.sleep(1.4); sent.clear()
    out, t = perm(tool_name="AskUserQuestion", tool_input=Q(3)); m = wait(lambda: sent and sent[-1]); ok("a question with its choices as buttons", label(m) == ["Postgres", "SQLite", "None"] and "Which database?" in m["message"] and "About SQLite" in m["message"], m); ok("a tap opens the page, without its code", m["click"].endswith("/") and code not in json.dumps(m) and "#" not in m["click"], m.get("click")); press(m, "SQLite"); t.join(8); ok("answered from the notice", "SQLite" in json.dumps((out["r"]["hookSpecificOutput"]["decision"].get("updatedInput") or {}).get("answers")), out); ok("and the notice is taken back", wait(lambda: m["sequence_id"] in gone), gone)
    n = len(sent); out, t = perm(tool_name="AskUserQuestion", tool_input=Q(4)); wait(lambda: len(sent) > n); ok("too many choices: only a notice", not label(sent[-1]), sent[-1]); q = state()["requests"]; call("POST", "/v1/test", {"idle": 0}); time.sleep(1.2); ok("still open at the PC", q == 1); tap("agents", "other"); t.join(5)
    call("POST", "/v1/test", {"idle": 9999}); time.sleep(1.4); n = len(sent); out2, t2 = perm(tool_name="Bash", tool_input={"command": "npm publish"}); wait(lambda: len(sent) > n); m = sent[-1]; ok("a command, with its mark", label(m) == ["Allow once", "Deny"] and m["sequence_id"], m); call("POST", "/v1/test", {"idle": 0}); time.sleep(1.2); tap("agents", "deny"); ok("answered at the PC: the notice is taken back", wait(lambda: m["sequence_id"] in gone, 12), gone); t2.join(3)
    # ---- the one quiet notice ----
    hook("claude", {"hook_event_name": "SessionEnd", "session_id": "nt"}); sets(phoneProgress=True, phoneButtons=True); job("nt1", title="Trailer", icon="render", state="running", progress=.22, eta=3000, stop=True); job("nt2", title="Small", state="running"); time.sleep(1.5); sent.clear(); call("POST", "/v1/test", {"idle": 9999}); m = wait(lambda: sent and sent[-1]); ok("how far it is, silently", m and m["priority"] == 2 and "Trailer: 22" in m["message"] and "ready at about" in m["message"] and "1 more" in m["message"], m); time.sleep(2.5); ok("not again while nothing moves", len(sent) == 1, sent); job("nt1", progress=.25); time.sleep(1.5); ok("nor for every percent", len(sent) == 1); job("nt1", progress=.41, eta=2000); ok("the same notice, further on", wait(lambda: len(sent) == 2) and sent[1]["sequence_id"] == m["sequence_id"] and "41" in sent[1]["message"], sent)
    press(sent[0], "Stop"); time.sleep(1.2); ok("the Stop of an older one is dead", act("nt1")["detail"] != "Stopping"); press(sent[-1], "Stop"); ok("Stop", wait(lambda: act("nt1")["detail"] == "Stopping"), act("nt1")); call("DELETE", "/v1/activities/nt1"); call("DELETE", "/v1/activities/nt2"); ok("nothing runs: it goes", wait(lambda: m["sequence_id"] in gone), gone)
    # ---- a picture ----
    sets(phonePicture=True, phoneProgress=False); Image.effect_noise((3840, 2160), 60).convert("RGB").save(os.path.join(T, "last.png")); job("nt3", title="Größe 1", icon="render", state="running", preview=os.path.join(T, "last.png")); sent.clear(); job("nt3", state="done"); m = wait(lambda: sent and sent[-1]); ok("the finished picture, small", m and m.get("picture", b"")[:2] == b"\xff\xd8" and len(m["picture"]) < 1_900_000 and m["message"].startswith("Größe 1") and m["file"] == "picture.jpg", {k: v for k, v in (m or {}).items() if k != "picture"}); sets(phonePicture=False); job("nt4", title="Two", state="running", preview=os.path.join(T, "last.png")); sent.clear(); job("nt4", state="done"); wait(lambda: sent); ok("switched off: none", "picture" not in sent[-1])
    # ---- run again ----
    cmd = f'"{sys.executable}" -c "open(r\'{T}\\\\again.txt\',\'a\').write(\'x\')"'; job("nt5", title="Build", state="running", again={"command": cmd, "dir": T}); sent.clear(); job("nt5", state="failed", detail="No"); m = wait(lambda: sent and sent[-1]); ok("failed: Run again", label(m) == ["Run again"], m); press(m, "Run again"); ok("it runs again", wait(lambda: os.path.exists(os.path.join(T, "again.txt")), 15)); press(m, "Run again"); time.sleep(3); ok("once", open(os.path.join(T, "again.txt")).read() == "x"); sets(phoneButtons=False); job("nt6", title="Build", state="running", again={"command": cmd, "dir": T}); sent.clear(); job("nt6", state="failed"); wait(lambda: sent); ok("switched off: no buttons", not label(sent[-1]), sent[-1])
finally: call("POST", "/v1/test", {"idle": 0}); sets(phone=False, phoneServer="https://ntfy.sh", phoneNames=False, phoneAnswer=False, phoneView=False, phoneProgress=False, phoneButtons=False, phonePicture=False); [call("DELETE", "/v1/activities/" + a["id"]) for a in call("GET", "/v1/activities")]; hook("claude", {"hook_event_name": "SessionEnd", "session_id": "nt"}); call("POST", "/v1/test", {})
print("all good" if not bad else f"{len(bad)} BAD: {bad}"); sys.exit(bool(bad))
