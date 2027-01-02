"""One PC following another: the test copy follows its own live page, which is the same road a second PC takes. About 20 seconds. usage: twopcs.py"""
from mw import *
bad = []
def ok(n, v, x=""): print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True); v or bad.append(n)
def wait(f, s=10):
    e = time.time() + s
    while time.time() < e:
        r = f()
        if r: return r
        time.sleep(.1)
def m(**k): return call("POST", "/v1/machines", k, 60)["machines"] if k else call("GET", "/v1/machines")["machines"]
def no(**k):
    try: m(**k); return ""
    except urllib.request.HTTPError as e: return json.loads(e.read())["error"]
def far(t): return next((a for a in call("GET", "/v1/activities") if a["id"].startswith("on-") and a["title"] == t), None)
sets = lambda **k: call("POST", "/v1/settings", k); [m(op="remove", id=x["id"]) for x in m()]; [call("DELETE", "/v1/activities/" + a["id"]) for a in call("GET", "/v1/activities")]
try:
    url = sets(phoneView=True, phoneViewKey="new", phoneDo=False)["phoneLinks"][0]["url"]; ok("needs the whole link", all("whole link" in no(op="add", kind="pc", host=h) for h in (url.split("#")[0], "http://1.2.3.4/", "file:///c:/#" + "0" * 32))); job("tp0", title="Yesterday", state="running"); job("tp0", state="done"); m(op="add", kind="pc", host=url, name="Studio"); ok("connects", wait(lambda: m()[0]["good"]), m()); ok("its code is not shown or kept in the settings", url.split("#")[1] not in json.dumps(m()) + open(os.path.join(HOME, "settings.json")).read()); time.sleep(1); ok("what was over before is not news", not far("Yesterday"))
    job("tp1", title="Trailer", icon="render", state="running", progress=.3, eta=600, detail="Frame 3", stop=True, preview=r"C:\x.png", then="sleep"); a = wait(lambda: far("Trailer")); ok("its job is here", a and a["progress"] == .3 and a["detail"] == "Frame 3  ·  Studio" and a["icon"] == "render" and not a["then"] and not a["preview"] and not a["canStop"], a); job("tp1", progress=.6); ok("and moves", wait(lambda: far("Trailer")["progress"] == .6)); ok("only once, never in circles", len([x for x in call("GET", "/v1/activities") if x["title"] == "Trailer"]) == 2)
    sets(phoneDo=True); ok("Stop, once that PC allows it", wait(lambda: far("Trailer")["canStop"])); call("POST", "/v1/activities/" + far("Trailer")["id"] + "/stop", {}); ok("reaches it", wait(lambda: next(x for x in call("GET", "/v1/activities") if x["id"] == "tp1")["detail"] == "Stopping")); job("tp1", state="failed", detail="Stopped by hand"); ok("failed there, failed here", wait(lambda: far("Trailer")["state"] == "failed") and far("Trailer")["detail"] == "Stopped by hand", far("Trailer")); job("tp2", title="Asks", state="running", asks="Overwrite? y/n"); ok("waiting for an answer there", wait(lambda: far("Asks")) and wait(lambda: any("Asks is asking" in n["title"] for n in state()["notices"])), state()["notices"]); call("DELETE", "/v1/activities/tp2"); ok("gone there, gone here", wait(lambda: not far("Asks")))
    sets(phoneViewKey="new"); ok("a new code there: says what to do", wait(lambda: "code has changed" in m()[0]["problem"], 25), m()); job("tp1", title="Trailer", state="running"); m(op="remove", id=m()[0]["id"]); ok("removed", not m() and wait(lambda: not far("Trailer")) and not os.path.exists(os.path.join(HOME, "machines.dat.tmp")))
finally: sets(phoneView=False, phoneDo=False); [m(op="remove", id=x["id"]) for x in m()]; [call("DELETE", "/v1/activities/" + a["id"]) for a in call("GET", "/v1/activities")]
print("all good" if not bad else f"{len(bad)} BAD: {bad}"); sys.exit(bool(bad))
