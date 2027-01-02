"""The queue, with real commands in windows that stay in the taskbar, and the chat messages against a stand-in for Discord, Slack and Telegram on this PC.
Needs a test copy started with FINISHBELL_CHAT=http://127.0.0.1:8793. Nothing leaves this PC. usage: night.py"""
import http.server, subprocess, tempfile, threading, datetime
from mw import *
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); from settings import EXE; CLI = os.path.join(os.path.dirname(EXE), "bin", "finishbell.exe")
T = temp(); bad = []; py = f'"{sys.executable}"'; GOT = []; LIMIT = [0]; fg = u.GetForegroundWindow; u.GetForegroundWindow.restype = wintypes.HWND
def ok(n, v, x=""): print(("ok   " if v else "BAD  ") + n, "" if v else x, flush=True); v or bad.append(n)
class H(http.server.BaseHTTPRequestHandler):
    def log_message(self, *_): pass
    def answer(self, code, o):
        b = json.dumps(o).encode() if o is not None else b""; self.send_response(code); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)
    def do_GET(self): GOT.append((self.path, None)); self.answer(200, {"ok": True, "result": [] if "EMPTY" in self.path else [{"message": {"chat": {"id": 4242, "first_name": "Sam"}}}]})
    def do_POST(self):
        b = json.loads(self.rfile.read(int(self.headers["Content-Length"]))); 
        if LIMIT[0]: LIMIT[0] -= 1; return self.answer(429, {"retry_after": .3})
        GOT.append((self.path, b)); self.answer(*((404, {"message": "Unknown Webhook"}) if "gone" in self.path else (204, None) if "discord" in self.path else (200, {"ok": True})))
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8793), H); threading.Thread(target=srv.serve_forever, daemon=True).start()
def q(**k): return call("POST", "/v1/queue", k) if k else call("GET", "/v1/queue")
def no(path, **k):
    try: call("POST", path, k); return None
    except urllib.request.HTTPError as e: return json.loads(e.read() or b"{}").get("error")
def until(f, s=20):
    e = time.time() + s
    while time.time() < e:
        if f(): return True
        time.sleep(.15)
    return False
def states(): return [x["state"] for x in q()["items"]]
def run(*a, cwd=T): r = subprocess.run([CLI, *a], cwd=cwd, capture_output=True, text=True, env={**os.environ, "FINISHBELL_HOME": HOME}, creationflags=0x08000000); return r.returncode, (r.stdout + r.stderr).strip()
def script(name, text): p = os.path.join(T, name); open(p, "w").write(text); return p
log = os.path.join(T, "log.txt"); note = lambda w, more="": script(w + ".py", f"import time,sys,os\nopen(r'{log}','a').write('{w} ')\ntime.sleep(1)\n{more}\n"); ran = lambda: open(log).read().split() if os.path.exists(log) else []
steal = []; stop = [False]; before = fg()
def eyes():
    mine = lambda h: (lambda c: (u.GetClassNameW(h, c, 99), c.value)[1])(ctypes.create_unicode_buffer(99)) in ("ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS")
    last = fg()
    while not stop[0]:
        h = fg()
        if h != last and h and mine(h): steal.append((time.strftime("%X"), (lambda c: (u.GetWindowTextW(h, c, 99), c.value)[1])(ctypes.create_unicode_buffer(99))))
        last = h; time.sleep(.01)
threading.Thread(target=eyes, daemon=True).start()
q(op="pause"); q(op="clear", all=True); q(op="set", goOn=True, end=""); call("POST", "/v1/settings", {"chat": False, "chatAlways": False, "chatNames": False})
# ---- chat ----
D = "https://discord.com/api/webhooks/123456789/" + "a" * 60
for k, v in (("discord", "https://evil.example/api/webhooks/1/x"), ("discord", "http://discord.com/api/webhooks/123456789/" + "a" * 60), ("slack", "https://hooks.slack.com.evil.example/services/T/B/x"), ("telegram", "hello")): ok(f"refuses {v[:44]}", "not a" in (no("/v1/chat", kind=k, key=v) or ""))
ok("Telegram wants a first message", "Write anything to your bot" in (no("/v1/chat", kind="telegram", key="123456:EMPTY" + "b" * 30) or ""))
c = call("POST", "/v1/chat", {"kind": "discord", "key": D}); c = call("POST", "/v1/chat", {"kind": "slack", "key": "https://hooks.slack.com/services/T000/B000/abcDEF"}); c = call("POST", "/v1/chat", {"kind": "telegram", "key": "123456:" + "b" * 35})
ok("all three are connected", set(c) == {"discord", "slack", "telegram"} and c["telegram"]["name"] == "Sam", c); tg = [b for p, b in GOT if "sendMessage" in p]; ok("Telegram gets the right chat", tg and tg[0]["chat_id"] == 4242, tg)
ok("the address is nowhere to be seen", "aaaaaaaa" not in json.dumps(call("GET", "/v1/settings")) and b"aaaaaaaa" not in open(os.path.join(HOME, "chat.dat"), "rb").read() and "aaaaaaaa" not in open(os.path.join(HOME, "log.txt"), encoding="utf-8").read())
ok("an address that is gone", "does not know" in (no("/v1/chat", kind="discord", key=D[:-4] + "gone") or "")); LIMIT[0] = 1; ok("waits when asked to slow down", call("POST", "/v1/chat", {"kind": "discord", "op": "test"}) is not None and LIMIT[0] == 0)
GOT.clear(); job("c1", title="secret name", state="running"); job("c1", state="done"); time.sleep(.5); ok("off: nothing is sent", not GOT); call("POST", "/v1/settings", {"chat": True}); job("c2", title="secret name", state="running"); job("c2", state="done"); time.sleep(.5); ok("somebody is here: nothing is sent", not GOT or idle_seconds() > 250, GOT)
call("POST", "/v1/settings", {"chatAlways": True}); job("c3", title="secret name", state="running"); job("c3", state="done"); ok("a notice to each", until(lambda: len(GOT) == 3, 5), GOT); ok("without names", "secret" not in json.dumps(GOT) and "A job finished" in json.dumps(GOT))
GOT.clear(); call("POST", "/v1/settings", {"chatNames": True}); job("c4", title="<!channel> @everyone *x* & co", state="running"); job("c4", state="failed", detail="boom"); until(lambda: len(GOT) == 3, 5); d = next((b for p, b in GOT if "discord" in p), {}); s = next((b for p, b in GOT if "slack" in p), {}); ok("a name pings nobody", d.get("allowed_mentions") == {"parse": []} and "\\*x\\*" in d["content"] and "&lt;!channel&gt;" in s.get("text", "") and "&amp; co" in s["text"], (d, s))
# ---- queue ----
ok("refuses nonsense", "Type a command" in no("/v1/queue", op="add", command=" ") and "no folder" in no("/v1/queue", op="add", command="x", dir=r"Z:\nowhere") and "Nothing is waiting" in no("/v1/queue", op="start"))
a, b_, f = note("one"), note("two"), note("bad", "sys.exit(4)"); code, out = run("queue", "add", "--title", "First", sys.executable, a); ok("added from a terminal", code == 0 and "Added" in out, out); run("queue", "add", "--tries", "2", sys.executable, f); run("queue", "add", sys.executable, b_); run("queue", "add", f"echo three>>\"{log}\" && echo four>>\"{log}\"")
l = q()["items"]; ok("in order, with their folder", [x["title"] for x in l][0] == "First" and all(x["dir"].lower() == T.lower() for x in l) and l[1]["tries"] == 2, l); ok("listed", "waiting" in run("queue")[1]); ok("encrypted", b"echo three" not in open(os.path.join(HOME, "queue.dat"), "rb").read())
GOT.clear(); code, out = run("queue", "start"); ok("started", code == 0, out); ok("the PC stays awake for it", until(lambda: state()["awake"], 6) or not call("GET", "/v1/settings")["keepAwake"]); ok("all of them ran", until(lambda: not q()["on"], 40), q()); ok("one after the other, the failed one twice", ran() == ["one", "bad", "bad", "two", "three", "four"], ran()); st = q()["items"]; ok("says how each went", [x["state"] for x in st] == ["done", "failed", "done", "done"] and "4" in st[1]["why"], st)
time.sleep(.6); said = [b.get("content", "") for p, b in GOT if "discord" in p]; ok("one notice for what failed and one at the end", len(said) == 2 and "3 finished, 1 failed" in said[-1], said)
q(op="clear", all=True); open(log, "w").close(); q(op="set", goOn=False); [q(op="add", command=f'{py} "{x}"', dir=T) for x in (f, a)]; q(op="start"); until(lambda: not q()["on"], 15); time.sleep(1.2); ok("stops after a failure when asked to", states() == ["failed", "waiting"] and ran() == ["bad"], (states(), ran())); q(op="set", goOn=True)
q(op="clear", all=True); slow = script("slow.py", "import time\nwhile True: time.sleep(.1)"); q(op="add", command=f'{py} "{slow}"', dir=T); q(op="add", command=f'{py} "{a}"', dir=T); q(op="start"); until(lambda: any(j["canStop"] and j["state"] == "running" for j in call("GET", "/v1/activities")), 10); time.sleep(1); j = next(j for j in call("GET", "/v1/activities") if j["canStop"] and j["state"] == "running"); call("POST", f"/v1/activities/{j['id']}/stop", {}); ok("stopped by hand: the queue pauses", until(lambda: states() == ["stopped", "waiting"] and not q()["on"], 14), q())
q(op="clear", all=True); open(log, "w").close(); q(op="add", command=f'{py} "{a}"', dir=T); job("busy", title="Something else", state="running"); q(op="start", after=True); time.sleep(2.5); w = states(); job("busy", state="done"); ok("after the rest", w == ["waiting"] and until(lambda: ran() == ["one"], 8), (w, ran()))
until(lambda: not q()["on"], 8); q(op="clear", all=True); open(log, "w").close(); q(op="add", command=f'{py} "{a}"', dir=T); t = datetime.datetime.now() + datetime.timedelta(seconds=5); run("queue", "start", "--at", t.strftime("%H:%M:%S")); x = q(); ok("waits for its time", x["on"] and x["at"] and states() == ["waiting"], x); began = until(lambda: ran() == ["one"], 14); ok("and starts then", began and abs((datetime.datetime.now() - t).total_seconds()) < 4, datetime.datetime.now())
until(lambda: not q()["on"], 8); q(op="clear", all=True); open(log, "w").close(); q(op="add", command=f'{py} "{a}"', dir=T); job("n1", title="Before", state="running", then="queue"); job("n1", state="done"); ok("then start the queue", until(lambda: ran() == ["one"], 8)); until(lambda: not q()["on"], 8)
q(op="clear", all=True); q(op="set", end="sleep"); q(op="add", command=f'{py} "{a}"', dir=T); q(op="start"); ok("sleeps at the end", until(lambda: "Going to sleep" in state()["timers"], 10)); ok("once, not after the next list too", q()["end"] == "", q()); until(lambda: "Going to sleep" not in state()["timers"], 8); q(op="set", end=""); q(op="clear", all=True)
stop[0] = True; ok("no window of it came to the front", not steal, steal); [call("POST", "/v1/chat", {"kind": k, "op": "remove"}) for k in ("discord", "slack", "telegram")]; ok("disconnected, and the file is gone", not os.path.exists(os.path.join(HOME, "chat.dat"))); call("POST", "/v1/settings", {"chat": False, "chatAlways": False, "chatNames": False})
print("all good" if not bad else f"{len(bad)} BAD: {bad}"); sys.exit(bool(bad))
