"""The page for the phone: who gets in, and what is on it. usage: live.py [keep]   In tests it listens on this PC only."""
import http.client, urllib.error
from mw import *
from PIL import Image
S = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch"); ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True)
def get(url, method="GET"):
    try:
        with urllib.request.urlopen(urllib.request.Request(url, method=method), timeout=6) as r: return r.status, r.headers, r.read()
    except urllib.error.HTTPError as e: return e.code, e.headers, e.read()
    except (urllib.error.URLError, http.client.HTTPException, OSError): return 0, {}, b""
s = call("POST", "/v1/settings", {"phoneView": False}); ok("off: nothing listens", s["phoneLinks"] == [], s["phoneLinks"]); s = call("POST", "/v1/settings", {"phoneView": True, "phoneViewKey": "new"}); url = s["phoneLinks"][0]["url"]; root = url.rsplit("/", 2)[0]; ok("on: a long secret link", len(s["phoneViewKey"]) == 24 and s["phoneViewKey"] in url, url)
Image.effect_noise((3840, 2160), 90).convert("RGB").save(os.path.join(S, "frame_0001.png")); job("lv1", title="shot_04", icon="blender", state="running", progress=.62, detail="Frame 150 of 240", preview=os.path.join(S, "frame_0001.png")); job("lv2", title="<img src=x onerror=alert(1)>", state="running"); job("lv2", state="failed", detail="Out of memory"); hook("claude", {"hook_event_name": "UserPromptSubmit", "session_id": "live-1-session", "cwd": r"D:\work\shop", "prompt": "Fix the login"})
c, h, b = get(url); ok("the page", c == 200 and b"<title>Finishbell" in b); ok("nothing from elsewhere may run in it", "default-src 'none'" in h["Content-Security-Policy"]); c, h, b = get(url + "now"); d = json.loads(b); ok("what is running", d["jobs"][0]["title"] == "shot_04" and d["jobs"][0]["progress"] == .62 and d["agents"][0]["project"] == "shop", d); ok("no path is given away", b"scratch" not in b, b)
t = time.time(); c, h, b = get(url + "pic/" + d["jobs"][0]["pic"]); ok(f"a 4K frame arrives small ({len(b) >> 10} KB, {time.time() - t:.1f} s)", c == 200 and b[:2] == b"\xff\xd8" and len(b) < 900_000, (c, len(b))); ok("other files do not", get(url + "pic/..%2f..%2fsettings.json")[0] == 404 and get(url + "../../settings.json")[0] == 404); ok("nothing can be sent to it", get(url + "now", "POST")[0] == 405)
if "keep" in sys.argv: print(url); sys.exit()
old = url; url2 = call("POST", "/v1/settings", {"phoneViewKey": "new"})["phoneLinks"][0]["url"]; ok("a new link ends the old one", get(old + "now")[0] == 404 and get(url2 + "now")[0] == 200); ok("the link of the local API does not open it", get(root + "/" + info()["token"] + "/now")[0] == 404)
for i in range(22): last = get(root + "/" + f"{i:024x}" + "/now")[0]
ok("too many wrong guesses: no more answers", last == 0 and get(url2 + "now")[0] == 0, last); call("POST", "/v1/settings", {"phoneView": False}); [call("DELETE", "/v1/activities/" + i) for i in ("lv1", "lv2")]; hook("claude", {"hook_event_name": "SessionEnd", "session_id": "live-1-session"})
