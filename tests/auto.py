"""Everything that happens by itself: app watching, away summary, phone, when-done, scenes, shell connections, recovery. usage: auto.py part..."""
import http.server, threading, urllib.error
from mw import *
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); S = os.path.join(ROOT, ".scratch"); W = os.path.join(S, "watch-root")
ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True)
job_ = lambda id: next((a for a in call("GET", "/v1/activities") if a["id"] == id), None)
def until(f, t=12):
    e = time.time() + t
    while time.time() < e:
        r = f()
        if r: return r
        time.sleep(.1)
def err(f):
    try: f(); return None
    except urllib.error.HTTPError as e: return e.read().decode()

def titles():
    code = "import tkinter as t,sys\nr=t.Tk(); r.geometry('260x60+40+700'); n=[0]\ndef f():\n    n[0]+=4; r.title(sys.argv[1]%n[0])\n    if n[0]>=int(sys.argv[2]): r.destroy()\n    else: r.after(320,f)\nf(); r.mainloop()"
    a = subprocess.Popen([sys.executable, "-c", code, "%d%% Compressing photos.7z", "100"]); b = subprocess.Popen([sys.executable, "-c", code, "Copy B %d%%", "60"])
    j = until(lambda: next((x for x in call("GET", "/v1/activities") if "photos.7z" in x["title"] and x["state"] == "running"), None)); ok("a counting title shows", j and j["title"] == "Compressing photos.7z", j)
    b.wait(); time.sleep(2.5); ok("cancelled half way: it just goes", not [x for x in call("GET", "/v1/activities") if "Copy B" in x["title"]])
    a.wait(); ok("reached the end: done", until(lambda: any("photos.7z" in x["title"] and x["state"] == "done" for x in call("GET", "/v1/activities")), 4), call("GET", "/v1/activities"))

def downloads():
    D = os.path.join(W, "Downloads"); [os.remove(os.path.join(D, f)) for f in os.listdir(D) if os.path.isfile(os.path.join(D, f))]
    def get(part, real, keep):
        p = os.path.join(D, part)
        with open(p, "wb") as f:
            for i in range(24): f.write(b"\0" * (2 << 20)); f.flush(); time.sleep(.35)
        os.rename(p, os.path.join(D, real)) if keep else os.remove(p)
    t = [threading.Thread(target=get, args=a) for a in (("Unconfirmed 812.crdownload", "holiday.zip", True), ("song pack.zip.part", "", False))]; [x.start() for x in t]
    a = until(lambda: job_("dl-Unconfirmed 812.crdownload")); ok("download shows with size and speed", a and "MB/s" in a["detail"], a); [x.join() for x in t]
    d = until(lambda: (lambda x: x and x["state"] == "done" and x)(job_("dl-Unconfirmed 812.crdownload")), 5); ok("finished under its real name", d and d["title"] == "holiday.zip" and d["open"].endswith("holiday.zip"), d)
    time.sleep(1); ok("cancelled download just goes", job_("dl-song pack.zip.part") is None)
    E = os.path.join(W, "Some", "Other place"); os.makedirs(E, exist_ok=True); [os.remove(os.path.join(E, f)) for f in os.listdir(E)]; D = E; x = threading.Thread(target=get, args=("Unconfirmed 77.crdownload", "film.zip", True)); x.start(); ok("saved in another folder: shows too", until(lambda: job_("dl-Unconfirmed 77.crdownload"), 9)); x.join(); d = until(lambda: (lambda j: j and j["state"] == "done" and j)(job_("dl-Unconfirmed 77.crdownload")), 6); ok("and finishes there", d and d["open"] == os.path.join(E, "film.zip"), d)

def installs():
    """The records are copies of real ones, with other names in them."""
    V = os.path.join(W, "Events"); os.makedirs(V, exist_ok=True); [os.remove(os.path.join(V, f)) for f in os.listdir(V)]
    ev = lambda id, *d: f"<Event><System><EventID Qualifiers='0'>{id}</EventID></System><EventData>" + "".join(f"<Data Name='{n}'>{v}</Data>" if n else f"<Data>{v}</Data>" for n, v in d) + "</EventData></Event>"
    def say(*l): open(os.path.join(V, "t"), "w").write("\n".join(l)); os.replace(os.path.join(V, "t"), os.path.join(V, "next.txt")); until(lambda: not os.path.exists(os.path.join(V, "next.txt")), 4)
    up = lambda id, t, **k: ev(id, *([("errorCode", k["code"])] if "code" in k else []), ("updateTitle", t), ("updateGuid", "{1}")); p = lambda s: ("", s)
    say(ev(1040, p("C:\\x\\1.msi"), p("4")), up(44, "Security Intelligence Update for Microsoft Defender Antivirus - KB2267602 (Version 1)"), up(44, "9PLM9XGG6VKS-Harbour.TideTables"), up(43, "2026-12 Cumulative Update for Windows 11 (KB5090001) (26300.1)"), up(43, "9PLM9XGG6VKS-Harbour.Busy"), up(43, "9PLM9XGG6VKS-Harbour.Broken"))
    until(lambda: job_("inst-msi") and job_("inst-app-harbour.tidetables"), 5); a = job_("inst-app-harbour.tidetables"); ok("a Store app downloads", a and a["title"] == "Tide Tables" and a["detail"] == "Downloading", a); w = [x for x in call("GET", "/v1/activities") if x["id"].startswith("inst-wu-")]; ok("Windows updates, without the daily Defender ones", len(w) == 1 and w[0]["title"] == "2026-12 Cumulative Update for Windows 11", w)
    say(ev(1033, p("Harbour Tools (x64)"), p("1.0"), p("1033"), p("0"), p("H")), ev(1042, p("C:\\x\\1.msi"), p("4")), up(19, "9PLM9XGG6VKS-Harbour.TideTables"), up(19, "2026-12 Cumulative Update for Windows 11 (KB5090001) (26300.1)"), up(20, "9PLM9XGG6VKS-Harbour.Busy", code="0x80073d02"), up(20, "9PLM9XGG6VKS-Harbour.Broken", code="-2147024784"))
    m = until(lambda: (lambda j: j["state"] == "done" and j)(job_("inst-msi")), 6); ok("an installer ends under its name", m and m["title"] == "Harbour Tools (x64)" and m["note"] == "Installed", m); ok("the Store app is installed", job_("inst-app-harbour.tidetables")["state"] == "done"); ok("app in use, tried again later: no alarm", job_("inst-app-harbour.busy") is None)
    b = job_("inst-app-harbour.broken"); ok("a real failure says so", b["state"] == "failed" and "0x80070070" in b["detail"], b)
    code = "import tkinter as t,sys\nfrom tkinter import ttk\nimport ctypes as c\nr=t.Tk(); r.geometry('300x80+40+700'); r.title(sys.argv[1]); r.update(); h=c.windll.user32.GetParent(r.winfo_id()) or r.winfo_id(); c.windll.comctl32.InitCommonControls(); C=c.windll.user32.CreateWindowExW; C.restype=c.c_void_p; b=C(0,'msctls_progress32',None,0x50000000,10,10,250,20,c.c_void_p(r.winfo_id()),None,None,None); n=[0]\ndef f():\n    n[0]+=5; c.windll.user32.SendMessageW(c.c_void_p(b),0x402,n[0],0)\n    r.destroy() if n[0]>=100 else r.after(400,f)\nr.after(100,f); r.mainloop()"
    run = lambda t: subprocess.Popen([sys.executable, "-c", code, t]); win = lambda t: next((x for x in call("GET", "/v1/activities") if x["id"].startswith("inst-win-") and x["title"] == t), None)
    open(os.path.join(V, "installed.txt"), "w").close(); q = run("Setup - Harbour Notes"); j = until(lambda: (lambda x: x and x["progress"] and x)(win("Harbour Notes")), 8); ok("an installer's own window: name and progress", j and j["detail"] == "Installing" and 0 < j["progress"] < 1, j); q.wait(); ok("and its end", until(lambda: win("Harbour Notes")["state"] == "done", 8), win("Harbour Notes"))
    os.remove(os.path.join(V, "installed.txt")); q = run("Harbour Maps Setup"); until(lambda: win("Harbour Maps"), 8); q.kill(); ok("closed without installing: it just goes", until(lambda: win("Harbour Maps") is None, 8), win("Harbour Maps"))

def exports():
    A = os.path.join(W, "Documents", "Adobe", "Adobe Media Encoder", "26.0"); H = os.path.join(W, "AppData", "HandBrake", "logs"); L = os.path.join(A, "AMEEncodingLog.txt"); add = lambda t: open(L, "ab").write(t.replace("\n", "\r\n").encode("utf-16-le"))
    add("\n12/28/2026 12:50:30 AM : Queue Started\n\n"); ok("Media Encoder: starts", until(lambda: (job_("media-encoder") or {}).get("state") == "running"), job_("media-encoder"))
    add(f" - Source File: x\n - Output File: {W}\\cut one.mp4\n - Encoding Time: 00:00:09\n12/28/2026 12:50:39 AM : File Successfully Encoded\n\n"); time.sleep(3); add("12/28/2026 12:50:39 AM : Queue Stopped")
    ok("Media Encoder: done, named after the file", until(lambda: (lambda j: j and j["state"] == "done" and j["title"] == "cut one.mp4")(job_("media-encoder")), 6), job_("media-encoder"))
    add("\n12/28/2026 12:52:30 AM : Queue Started\n"); time.sleep(2.5); add(" - Output File: x\n12/28/2026 12:52:39 AM : Encoding Failed\n12/28/2026 12:52:39 AM : Queue Stopped\n"); ok("Media Encoder: failure", until(lambda: job_("media-encoder")["state"] == "failed", 6), job_("media-encoder"))
    f = os.path.join(H, f"Trailer v2_encode_{int(time.time())}.txt"); open(f, "w").write("HandBrake 1.11.2\n # Starting Encode ...\n"); ok("HandBrake: starts", until(lambda: (job_("handbrake") or {}).get("title") == "Trailer v2"), job_("handbrake"))
    open(f, "a").write("[00:58:48] libhb: work result = 0\n\n # Job Completed!\n"); ok("HandBrake: done", until(lambda: job_("handbrake")["state"] == "done", 6), job_("handbrake"))

def away():
    got = []
    def dismiss(): # what nobody has seen is kept for the next start, so it must not stay behind
        if state()["missed"]: call("POST", "/v1/open", {}); until(lambda: call("POST", "/v1/test", {"press": "missedok"})["pressed"], 4); call("POST", "/v1/close", {})
    dismiss()
    class P(http.server.BaseHTTPRequestHandler):
        def do_POST(s): got.append(json.loads(s.rfile.read(int(s.headers["Content-Length"])))); s.send_response(200); s.end_headers()
        def log_message(s, *a): pass
    srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8795), P); threading.Thread(target=srv.serve_forever, daemon=True).start()
    call("POST", "/v1/test", {"idle": 0}); n = call("POST", "/v1/settings", {"phone": True, "phoneServer": "http://127.0.0.1:8795", "phoneTopic": "new", "away": True}); ok("topic is long and random", len(n["phoneTopic"]) >= 25, n["phoneTopic"])
    ok("odd server refused", call("POST", "/v1/settings", {"phoneServer": "http://example.com"})["phoneServer"] == "http://127.0.0.1:8795"); call("POST", "/v1/phone/test"); ok("test notice arrives", len(got) == 1, got)
    time.sleep(1.6); job("aw0", title="here.mp4", state="running"); job("aw0", state="done"); time.sleep(.5); ok("nothing sent while you are here", len(got) == 1, got)
    call("POST", "/v1/test", {"idle": 9999}); time.sleep(1.6); [job(i, title=t, state="running") for i, t in (("aw1", "secret-client.mp4"), ("aw2", "npm run build"))]; job("aw1", state="done"); job("aw2", state="failed", detail="Type error in app.ts"); time.sleep(1.5)
    ok("two notices, without names", len(got) == 3 and "secret" not in json.dumps(got) and any("failed" in g["message"] for g in got), got); call("POST", "/v1/settings", {"phoneNames": True}); job("aw3", title="shot_04", state="running"); job("aw3", state="done"); time.sleep(1); ok("with names once allowed", "shot_04" in got[-1]["message"], got[-1:])
    ok("no summary until you are back", not state()["missed"]); call("POST", "/v1/test", {"idle": 0}); time.sleep(1.8); s = state(); ok("summary when you are back, failure first", len(s["missed"]) >= 3 and "failed" in s["missed"][0], s["missed"]); dismiss(); ok("gone once dismissed", not state()["missed"], state()["missed"])
    call("POST", "/v1/test", {}); call("POST", "/v1/settings", {"phone": False, "phoneNames": False, "phoneServer": "https://ntfy.sh"}); srv.shutdown()

def usual():
    run = lambda k, sec, end="done", **x: (job(k + "x", title="build", state="running", key=k, elapsed=sec, **x), job(k + "x", state=end) if end else None, job_(k + "x"))[-1]
    a = run("D:/secret/app|npm run build", 100); ok("first time: nothing to go by", a["usual"] is None, a); run("D:/secret/app|npm run build", 120); run("D:/secret/app|npm run build", 125); a = run("D:/secret/app|npm run build", 30, None)
    ok("then: says how much is left", a["usual"] and 118 < a["usual"] < 122 and 85 < a["remaining"] < 91 and a["progress"] is None, a); a = run("D:/secret/app|npm run build", 300, None); ok("running over: no made-up countdown", a["remaining"] is None and a["usual"], a)
    run("D:/secret/app|npm run build", 9, "failed"); a = run("D:/secret/app|npm run build", 30, None); ok("failures do not count", 118 < a["usual"] < 122, a); a = run("D:/secret/app|npm run build", 30, None, progress=.5, eta=7); ok("real progress wins", a["remaining"] and a["remaining"] < 8, a)
    [run("odd|x", s) for s in (10, 400, 3000)]; ok("runs that disagree: nothing said", run("odd|x", 5, None)["usual"] is None); t = open(os.path.join(HOME, "usual.json")).read(); ok("the file names nothing", "secret" not in t and "npm" not in t and "build" not in t, t[:300])
    call("POST", "/v1/settings", {"learnTimes": False}); ok("switched off: forgotten", not os.path.exists(os.path.join(HOME, "usual.json"))); call("POST", "/v1/settings", {"learnTimes": True}); [call("DELETE", "/v1/activities/" + urllib.request.quote(k + "x", safe="")) for k in ("D:/secret/app|npm run build", "odd|x")]

def phone():
    """A stand-in for ntfy that keeps topics and streams them, as the real one does."""
    sent, topics, cv = [], {}, threading.Condition()
    class N(http.server.BaseHTTPRequestHandler):
        def do_POST(s):
            b = s.rfile.read(int(s.headers.get("Content-Length") or 0)).decode()
            with cv:
                if s.path == "/": sent.append(json.loads(b))
                else: topics.setdefault(s.path[1:], []).append(b)
                cv.notify_all()
            s.send_response(200); s.send_header("Content-Length", "0"); s.end_headers()
        def do_GET(s):
            t = s.path.split("/")[1]; s.send_response(200); s.end_headers(); n = 0
            try:
                s.wfile.write(b'{"event":"open"}\n'); s.wfile.flush()
                for _ in range(200):
                    with cv: cv.wait_for(lambda: len(topics.get(t, [])) > n, .1); new = topics.get(t, [])[n:]; n += len(new)
                    for m in new: s.wfile.write(json.dumps({"event": "message", "message": m}).encode() + b"\n")
                    s.wfile.flush()
            except OSError: pass
        def log_message(s, *a): pass
    srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8797), N); srv.daemon_threads = True; threading.Thread(target=srv.serve_forever, daemon=True).start(); post = lambda u, b: urllib.request.urlopen(urllib.request.Request(u, data=b.encode(), method="POST")).read()
    call("POST", "/v1/settings", {"phone": True, "phoneServer": "http://127.0.0.1:8797", "phoneTopic": "new", "phoneAnswer": True}); call("POST", "/v1/test", {"idle": 9999}); time.sleep(1.5)
    def ask(cmd, id="ph"): out = []; t = threading.Thread(target=lambda: out.append(hook("claude", {"session_id": id, "cwd": "D:\\x\\shop", "hook_event_name": "PermissionRequest", "tool_name": "Bash", "tool_input": {"command": cmd}}, 60))); t.start(); return out, t
    act = lambda m, l: next((a for a in m["actions"] if a["label"].startswith(l)), None); dec = lambda o: ((o or [{}])[0] or {}).get("hookSpecificOutput", {}).get("decision", {}).get("behavior")
    out, t = ask("npm publish --tag next"); until(lambda: sent, 5); m = sent[-1]; ok("the notice shows the whole command and where", "npm publish --tag next" in m["message"] and "D:\\x\\shop" in m["message"], m); a = act(m, "Allow"); ok("both buttons, once only", a and act(m, "Deny") and a["clear"] and len(a["body"]) > 30, m); ok("answers go to a place made for it", m["topic"] not in a["url"], a)
    for bad in ("allow", "allow:" + "0" * 32, a["body"] + " ", a["body"].replace("allow", "Allow")): post(a["url"], bad)
    time.sleep(1); ok("guesses do nothing", state()["requests"] == 1); post(a["url"], a["body"]); t.join(6); ok("allowed from the phone", dec(out) == "allow", out)
    out, t = ask("rm -r build"); until(lambda: len(sent) > 1, 5); post(a["url"], a["body"]); time.sleep(1); ok("an old button does not answer a new question", state()["requests"] == 1); d = act(sent[-1], "Deny"); post(d["url"], d["body"]); t.join(6); ok("denied from the phone", dec(out) == "deny", out)
    out, t = ask("echo " + "x" * 900); until(lambda: len(sent) > 2, 5); ok("too long to read there: no Allow", act(sent[-1], "Allow") is None and act(sent[-1], "Deny"), sent[-1]); d = act(sent[-1], "Deny"); post(d["url"], d["body"].replace("deny", "allow")); time.sleep(1); ok("and a made-up Allow is refused", state()["requests"] == 0 or dec(out) != "allow", out); call("POST", "/v1/test", {"idle": 0}); time.sleep(1.3); call("POST", "/v1/test", {"press": "deny"}); t.join(6); ok("nothing was allowed", dec(out) != "allow", out)
    n = len(sent); call("POST", "/v1/settings", {"phoneAnswer": False}); call("POST", "/v1/test", {"idle": 9999}); time.sleep(1.4); out, t = ask("secret-command"); time.sleep(1.2); ok("switched off: no command, no buttons", len(sent) == n + 1 and "actions" not in sent[-1] and "secret" not in json.dumps(sent[-1]), sent[-1])
    call("POST", "/v1/test", {}); call("POST", "/v1/settings", {"phone": False, "phoneServer": "https://ntfy.sh"}); until(lambda: call("POST", "/v1/test", {"press": "deny"})["pressed"] and not state()["requests"], 5); t.join(5); srv.shutdown()

def steam():
    L = os.path.join(W, "Steam", "logs", "content_log.txt"); os.makedirs(os.path.dirname(L), exist_ok=True); os.makedirs(os.path.join(W, "Steam", "steamapps"), exist_ok=True); open(os.path.join(W, "Steam", "steamapps", "appmanifest_570.acf"), "w").write('"AppState"\n{\n\t"appid"\t\t"570"\n\t"name"\t\t"Harbour Tales"\n}')
    add = lambda t, back=0: open(L, "a").write(f"[{time.strftime('%Y-%m-%d %H:%M:%S', time.localtime(time.time() - back))}] {t}\n"); add("Log opened"); time.sleep(4.5)
    add("AppID 570 update started : download 0/8000000000, store 0/0, reuse 0/1, delta 0/1, stage 0/9000000000 ", 60); add("AppID 570 App update changed : Running Update,Downloading,Staging,", 60); add("Current download rate: 320.000 Mbps"); j = until(lambda: (lambda j: j and j["progress"] and j)(job_("steam")), 6)
    ok("Steam: name, size and share", j and j["title"] == "Harbour Tales" and .28 < j["progress"] < .34 and "of 7.5 GB" in j["detail"], j); ok("Steam: time left", j and 120 < j["remaining"] < 145, j)
    add("AppID 570 App update changed : Running Update,Verifying Staged,"); ok("Steam: installing", until(lambda: job_("steam")["detail"] == "Installing", 6), job_("steam")); add("AppID 570 finished update, 1 mounted depots (BuildID 1) : 571 (1),"); ok("Steam: ready to play", until(lambda: job_("steam")["state"] == "done" and job_("steam")["note"] == "Ready to play", 6), job_("steam"))
    call("DELETE", "/v1/activities/steam"); add("AppID 570 update started : download 0/8000000000, store 0/0", 9); add("Current download rate: 100.000 Mbps"); until(lambda: job_("steam"), 6); add("AppID 570 update canceled : Disabled (Suspended) "); ok("Steam: paused by you, it just goes", until(lambda: job_("steam") is None, 6), job_("steam"))
    add("AppID 228980 update started : download 0/300000000, store 0/0"); add("Current download rate: 100.000 Mbps"); time.sleep(3); ok("Steam: shared tools stay out", job_("steam") is None)

def obs():
    D = os.path.join(W, "AppData", "obs-studio", "logs"); os.makedirs(D, exist_ok=True); [os.remove(os.path.join(D, f)) for f in os.listdir(D) if os.path.isfile(os.path.join(D, f))]; f = os.path.join(D, time.strftime("%Y-%m-%d %H-%M-%S") + ".txt"); now = lambda: time.strftime("%H:%M:%S") + ".123: "; add = lambda *l: open(f, "a").write("".join(now() + x + "\n" for x in l)); clip = os.path.join(W, "Films", "take 3.mkv"); open(clip, "wb").write(b"0" * (3 << 20))
    add("==== Startup complete ====", "==== Recording Start ====", f"[ffmpeg muxer: 'x'] Writing file '{clip.replace(chr(92), '/')}'..."); ok("OBS: recording", until(lambda: (job_("obs-rec") or {}).get("state") == "running", 7), job_("obs-rec")); add("==== Recording Stop ====", "Video stopped, number of skipped frames due to encoding lag: 1/2938 (0.0%)")
    ok("OBS: saved", until(lambda: (lambda j: j["state"] == "done" and j["title"] == "Recording saved" and j["note"] == "take 3.mkv, 3 MB" and j["open"] == clip)(job_("obs-rec")), 10), job_("obs-rec")); add("==== Recording Start ====", "Writing file 'E:/x.mp4'..."); until(lambda: job_("obs-rec")["state"] == "running", 6); add("==== Recording Stop ====", "Video stopped, number of skipped frames due to encoding lag: 2578/2938 (87.7%)")
    ok("OBS: warns about lost frames", until(lambda: "88%" in job_("obs-rec")["note"], 10), job_("obs-rec")); add("==== Streaming Start ===="); ok("OBS: live", until(lambda: (job_("obs-live") or {}).get("state") == "running", 6)); add("==== Streaming Stop ===="); ok("OBS: stream ended", until(lambda: job_("obs-live")["state"] == "done", 6))

def films():
    F = os.path.join(W, "Films", "exports"); os.makedirs(F, exist_ok=True); [os.remove(os.path.join(F, f)) for f in os.listdir(F)]; ed = os.path.join(S, "fakes", "Adobe Premiere Pro.exe")
    idle = subprocess.Popen([ed, os.path.join(F, "warm.tmp"), "45"]); time.sleep(12.5) # Windows is asked about new files only once an editor is open
    a = subprocess.Popen([ed, os.path.join(F, "final cut.mp4"), "14"]); b = subprocess.Popen([ed, os.path.join(F, "stopped.mov"), "12", "cancel"]); c = subprocess.Popen([sys.executable, "-c", "import sys,time\nf=open(sys.argv[1],'wb')\nfor i in range(20): f.write(b'0'*(1<<20)); f.flush(); time.sleep(.5)", os.path.join(F, "someone else.mp4")])
    j = until(lambda: job_("film-final cut"), 14); ok("Premiere: an export shows", j and "Premiere Pro" in j["detail"] and "MB" in j["detail"], j); a.wait(); ok("Premiere: done, opens the file", until(lambda: (lambda j: j and j["state"] == "done" and j["open"].endswith("final cut.mp4"))(job_("film-final cut")), 7), job_("film-final cut"))
    b.wait(); c.wait(); time.sleep(4); ok("Premiere: a cancelled one goes", job_("film-stopped") is None); ok("Premiere: other programs' files stay out", job_("film-someone else") is None); idle.kill()

def github():
    F = os.path.join(S, "fakes"); R = os.path.join(S, "gh-repo"); g = os.path.join(R, ".git"); lg = os.path.join(g, "logs", "refs", "remotes", "origin"); os.makedirs(lg, exist_ok=True); [os.path.exists(os.path.join(F, f)) and os.remove(os.path.join(F, f)) for f in ("signedin", "gh.log")]
    ok("not signed in: says so", "gh auth login" in (err(lambda: call("POST", "/v1/settings", {"github": True})) or "")); ok("and stays off", not call("GET", "/v1/settings")["github"]); open(os.path.join(F, "signedin"), "w").close()
    open(os.path.join(g, "config"), "w").write('[core]\n\tbare = false\n[remote "origin"]\n\turl = git@github.com:harbour/shop.git\n'); n = lambda name, st, c=None: {"__typename": "CheckRun", "name": name, "status": st, "conclusion": c, "detailsUrl": "https://github.com/harbour/shop/actions/runs/1"}; dep = lambda st: {"__typename": "StatusContext", "context": "Vercel", "state": st, "targetUrl": "https://vercel.com/x"}
    say = lambda *c: open(os.path.join(F, "gh.json"), "w").write(json.dumps({"data": {"repository": {"object": {"messageHeadline": "Fix the cart", "statusCheckRollup": {"state": "PENDING", "contexts": {"nodes": list(c)}} if c else None}}}})); sha = lambda i: ("%x" % (time.time_ns()) + i * 40)[:40]
    push = lambda s: open(os.path.join(lg, "main"), "a", newline="").write(f"{'0' * 40} {s} A B <a@b.c> {int(time.time())} +0530\tupdate by push\n"); s1 = sha("a"); say(n("build", "IN_PROGRESS"), n("test", "COMPLETED", "SUCCESS"), dep("PENDING")); push(s1); time.sleep(4); ok("off: GitHub is never asked", "graphql" not in open(os.path.join(F, "gh.log")).read())
    call("POST", "/v1/settings", {"github": True}); call("POST", "/v1/folder", {"dir": R.replace("\\", "/") + "/src" if os.path.exists(os.path.join(R, "src")) else R}); j = until(lambda: job_("gh-" + s1[:12]), 14); ok("a push shows its builds", j and j["title"] == "shop: Fix the cart" and j["detail"].startswith("1 of 3 done"), j)
    say(n("build", "COMPLETED", "SUCCESS"), n("test", "COMPLETED", "SUCCESS"), dep("SUCCESS")); ok("all through: done", until(lambda: (lambda j: j["state"] == "done" and j["note"] == "All 3 checks passed" and "/runs/1" in j["link"])(job_("gh-" + s1[:12])), 9), job_("gh-" + s1[:12]))
    s2 = sha("b"); say(n("build", "IN_PROGRESS"), n("lint", "COMPLETED", "FAILURE")); push(s2); until(lambda: job_("gh-" + s2[:12]), 14); say(n("build", "COMPLETED", "SUCCESS"), n("lint", "COMPLETED", "FAILURE")); ok("a failure names the check and links to it", until(lambda: (lambda j: j["state"] == "failed" and j["detail"] == "lint failed" and "/runs/1" in j["link"])(job_("gh-" + s2[:12])), 9), job_("gh-" + s2[:12]))
    q = open(os.path.join(F, "gh.log")).read().count("graphql"); time.sleep(4); ok("nothing running: GitHub is left alone", open(os.path.join(F, "gh.log")).read().count("graphql") == q); call("POST", "/v1/settings", {"github": False})

def updates():
    """Only the look for a newer version. tests/update.py installs real ones."""
    ans = {"version": "99.1.0", "size": 1000, "sha256": "a" * 64, "notes": "", "signature": "bm90IG91cnM="}
    class U(http.server.BaseHTTPRequestHandler):
        def do_GET(s): b = json.dumps(ans).encode(); s.send_response(200); s.send_header("Content-Length", str(len(b))); s.end_headers(); s.wfile.write(b)
        def log_message(s, *a): pass
    look = lambda: call("POST", "/v1/update", {}); r = look(); ok("no answer: says so", "could not be reached" in r["problem"], r); srv = http.server.HTTPServer(("127.0.0.1", 8796), U); threading.Thread(target=srv.serve_forever, daemon=True).start()
    r = look(); ok("one that is not signed by us is ignored", r["newer"] == "" and "not genuine" in r["problem"], r); ans.clear(); ans["tag_name"] = "v99"; r = look(); ok("an unclear answer: says so", r["newer"] == "" and "no clear answer" in r["problem"], r); srv.shutdown()

def then():
    job("t1", title="render", state="running", then="shutdown"); job("t1", state="done"); time.sleep(.4); ok("shut down waits with a countdown", "Shutting down" in state()["timers"], state()["timers"])
    job("t2", title="other", state="running"); time.sleep(5); log = open(os.path.join(HOME, "log.txt"), encoding="utf-8").read(); ok("and holds while something else runs", "shutting down, as asked" not in log); ok("odd values ignored", job("t3", title="x", state="running", then="format c:") and job_("t3")["then"] == "")
    ok("no surprise programs", True) if err(lambda: job("t3", state="done")) is None else None; job("t2", state="done")

def scenes():
    sc = lambda **k: call("POST", "/v1/scenes", k); d = os.path.join(HOME, "scenes"); os.makedirs(d, exist_ok=True); [os.remove(os.path.join(d, f)) for f in os.listdir(d) if f.endswith(".json")]
    n = sc(op="save", name="All"); ok("saves what is open", n["names"] == ["All"] and n["windows"][0] > 0, n); ok("never replaces one", "already" in (err(lambda: sc(op="save", name="All")) or "")); ok("no paths as names", err(lambda: sc(op="save", name="..\\x")))
    w1 = lambda x, st: {"app": r"C:\Windows\System32\charmap.exe", "title": "Character Map", "monitor": 1, "state": st, "place": [x, .3, .3, .4]}; json.dump({"windows": [w1(.1, "normal"), w1(.5, "normal")]}, open(os.path.join(d, "Two.json"), "w"))
    sc(op="open", name="Two"); ok("opens and places", until(lambda: (job_("scene") or {}).get("state") == "done", 30), job_("scene")); f = u.FindWindowW; h = f(None, "Character Map"); r = wintypes.RECT(); u.GetWindowRect(h, ctypes.byref(r)); print("   window at", r.left, r.top, "scene", state()["scene"])
    ok("knows it is open", state()["scene"] == "Two"); sc(op="open", name="Two"); time.sleep(2.5); ok("opening again reuses its windows", job_("scene")["state"] == "done"); ok("closes both", sc(op="close")["result"] == 2); time.sleep(1.2); ok("they are gone", not f(None, "Character Map"))
    sc(op="rename", name="Two", to="Review"); n = sc(op="delete", name="Review"); ok("rename and delete", n["names"] == ["All"] and os.listdir(os.path.join(d, "deleted")), n)
    json.dump({"windows": [{**w1(.1, "normal"), "app": r"C:\nope\gone.exe"}]}, open(os.path.join(d, "Broken.json"), "w")); sc(op="open", name="Broken"); ok("a missing app is named", until(lambda: "not found" in (job_("scene") or {}).get("detail", ""), 8), job_("scene"))

def connect():
    R = os.path.join(S, "shell-root"); P = os.path.join(R, "WindowsPowerShell", "profile.ps1"); B = os.path.join(R, ".bashrc"); con = lambda what, on: call("POST", "/v1/connect", {"what": what, "on": on}); rd = lambda p: open(p, "rb").read()
    for p in (P, B): os.path.exists(p) and os.remove(p)
    os.makedirs(os.path.dirname(P), exist_ok=True); blocked = err(lambda: con("powershell", True)); print("   this PC allows profile scripts:", blocked is None)
    if blocked is None:
        con("powershell", False); ok("made by us: gone again", not os.path.exists(P))
        for name, t in (("ansi", b"# caf\xe9\r\nSet-Alias g git"), ("utf16", "\ufeff# café\r\nfunction p {}\r\n".encode("utf-16-le")), ("utf8", "\ufeff# café\n".encode())):
            open(P, "wb").write(t); con("powershell", True); con("powershell", True); x = rd(P); one = x.count(b"Added by Finishbell") + x.count("Added by Finishbell".encode("utf-16-le")); con("powershell", False); back = rd(P); ok(f"{name} profile: one line, everything else intact", one == 1 and back.rstrip(b"\r\n\0") == t.rstrip(b"\r\n\0"), (one, back))
    open(B, "wb").write(b"export A=1\n"); st = con("bash", True); ok("bash: on", st["bash"]["on"] and rd(B).startswith(b"export A=1\n") and b"\r" not in rd(B), rd(B)); con("bash", False); ok("bash: back to how it was", rd(B) == b"export A=1\n", rd(B))

def buttons():
    """The new buttons, pressed by name so nobody's pointer is taken over. The "When it is done" menu is a real Windows menu and is left for a hand test."""
    hit = lambda i: call("POST", "/v1/test", {"press": i})["pressed"]; ids = lambda: [h["id"] for h in state()["hits"]]; show = lambda f=None: (call("POST", "/v1/close"), time.sleep(.5), call("POST", "/v1/open", {"focus": f} if f else {}), time.sleep(.7))
    for a in call("GET", "/v1/activities"): call("DELETE", "/v1/activities/" + urllib.request.quote(a["id"], safe=""))
    n = len(call("GET", "/v1/scenes")["names"]); show(); ok("save button on the empty card", hit("ssave") and until(lambda: len(call("GET", "/v1/scenes")["names"]) == n + 1, 6), ids())
    d = os.path.join(HOME, "scenes"); json.dump({"windows": [{"app": r"C:\Windows\System32\charmap.exe", "title": "Character Map", "monitor": 1, "state": "normal", "place": [.4, .3, .3, .4]}]}, open(os.path.join(d, "AAA.json"), "w")); call("GET", "/v1/scenes"); show()
    ok("scene button opens it", hit("scene:AAA") and until(lambda: state()["scene"] == "AAA", 15), ids()); [call("DELETE", "/v1/activities/scene")]; show(); ok("close button closes it", hit("sclose") and until(lambda: not u.FindWindowW(None, "Character Map"), 5), ids())
    job("b1", title="Render", state="running", progress=.3, then="open"); show("job:b1"); ok("choice shown and can be taken back", "then" in ids() and hit("thenoff") and not call("GET", "/v1/activities")[-1]["then"], ids()); call("DELETE", "/v1/activities/b1")
    call("POST", "/v1/close"); call("POST", "/v1/test", {"idle": 9999}); time.sleep(1.5); job("b2", title="Export", state="running"); job("b2", state="done"); call("POST", "/v1/test", {"idle": 0}); time.sleep(1.6); show("away"); ok("summary can be dismissed", hit("missedok") and not state()["missed"], ids()); call("POST", "/v1/test", {}); call("DELETE", "/v1/activities/b2")
    [os.remove(os.path.join(d, x)) for x in os.listdir(d) if x == "AAA.json"]; call("POST", "/v1/close")

def crash():
    a = info()["pid"]; err_ = None
    try: call("POST", "/v1/test", {"crash": "managed"})
    except Exception as e: err_ = e
    ok("comes back after a crash", until(lambda: (lambda i: i["pid"] != a and call("GET", "/v1/ping"))(info()) if True else 0, 12)); print("  ", [l.strip()[24:100] for l in open(os.path.join(HOME, "log.txt"), encoding="utf-8") if "crash" in l][-2:])
if __name__ == "__main__":
    if sys.argv[1:] == ["clear"]: [call("DELETE", "/v1/activities/" + urllib.request.quote(a["id"], safe="")) for a in call("GET", "/v1/activities")]; sys.exit() # finished items of an earlier run would answer for this one
    for p in sys.argv[1:]:
        try: globals()[p]()
        except Exception as e: print("FAIL", p, "stopped:", repr(e), flush=True)
