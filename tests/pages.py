"""The settings pages for the open card, the pop-ups and sending, clicked through in the real settings window. The window stays behind everything else and takes no focus. Needs websockets. usage: pages.py"""
import http.server, threading, asyncio, base64, urllib.request, websockets, subprocess
from datetime import datetime, timedelta, timezone
from mw import *
from settings import EXE, ROOT, HOME
S = os.path.join(ROOT, ".scratch"); ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True); cfg = lambda: call("GET", "/v1/settings"); DOWN = [False]
t = datetime.now(timezone.utc) + timedelta(hours=2); ICS = f"BEGIN:VCALENDAR\r\nX-WR-CALNAME:Work\r\nBEGIN:VEVENT\r\nUID:1\r\nSUMMARY:Design review\r\nDTSTART:{t:%Y%m%dT%H%M%SZ}\r\nDURATION:PT1H\r\nLOCATION:https://meet.google.com/abc-defg-hij\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n"
class H(http.server.BaseHTTPRequestHandler):
    def log_message(self, *_): pass
    def do_GET(self):
        if DOWN[0]: self.send_response(500); self.end_headers(); return
        b = json.dumps({"results": [{"name": "Springfield", "admin1": "Illinois", "country": "United States", "latitude": 39.8, "longitude": -89.64}, {"name": "Springfield", "admin1": "Missouri", "country": "United States", "latitude": 37.2, "longitude": -93.3}]}) if "/search" in self.path else ICS if ".ics" in self.path else json.dumps({"current": {"temperature_2m": 21.4, "weather_code": 2, "is_day": 1}, "daily": {"temperature_2m_max": [24], "temperature_2m_min": [13]}})
        b = b.encode(); self.send_response(200); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8797), H); threading.Thread(target=srv.serve_forever, daemon=True).start()
was = cfg(); KEYS = [k for k in was if k.startswith(("home", "pop", "weather", "calendar", "send", "hideWindows")) and k not in ("weatherNow", "calendars", "sendTo")]
call("POST", "/v1/settings", dict(weather=False, weatherName="", calendar=False, send=False, popVolume=True, homeDate=True, popLow=20, hideWindowsVolume=False))
for _ in was["calendars"]: call("POST", "/v1/calendars", {"remove": 0})
p = subprocess.Popen([EXE, "--settings", "--page", "Open card"], env={**os.environ, "FINISHBELL_HOME": HOME, "FINISHBELL_TEST": "1", "FINISHBELL_QUIET": "1", "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS": "--remote-debugging-port=9333"})
async def main():
    for _ in range(60):
        try: page = next(x for x in json.load(urllib.request.urlopen("http://127.0.0.1:9333/json", timeout=1)) if x["type"] == "page"); break
        except Exception: await asyncio.sleep(.2)
    async with websockets.connect(page["webSocketDebuggerUrl"], max_size=None) as ws:
        n = 0; errors = []
        async def cdp(m, **a):
            nonlocal n; n += 1; i = n; await ws.send(json.dumps({"id": i, "method": m, "params": a}))
            while True:
                r = json.loads(await ws.recv())
                if r.get("method") == "Runtime.exceptionThrown": errors.append(r["params"]["exceptionDetails"])
                if r.get("id") == i: return r["result"]
        async def js(x): r = await cdp("Runtime.evaluate", expression=x, awaitPromise=True, returnByValue=True); assert "exceptionDetails" not in r, r; return r["result"].get("value")
        async def shot(name): await asyncio.sleep(.5); open(os.path.join(S, f"page_{name}.png"), "wb").write(base64.b64decode((await cdp("Page.captureScreenshot", format="png"))["data"]))
        async def until(x, s=8):
            e = time.time() + s
            while time.time() < e:
                if await js(x): return True
                await asyncio.sleep(.1)
            return False
        text = "$('#main').innerText"; sw = lambda l: f"$('#main [role=switch][aria-label=\"{l}\"]').click()"; press = lambda l: f"[...$('#main').querySelectorAll('button')].find(b=>b.textContent==='{l}').click()"
        await cdp("Runtime.enable"); await until("typeof S==='object'&&typeof $==='function'&&!$('#app').hidden&&!!$('#main h1')"); print("    ", await js("innerWidth+'x'+innerHeight+' nav '+$('#nav').scrollHeight+'/'+$('#nav').clientHeight"))
        ok("it opens on the page", await js("$('#main h1').textContent") == "Open card"); ok("every page fits in the list", await js("$('#nav').scrollHeight<=$('#nav').clientHeight"))
        await js(sw("Date")); await asyncio.sleep(.3); ok("the date goes off", cfg()["homeDate"] is False); await js(sw("Date"))
        await js(sw("Weather")); ok("asks for a town", await until(text + ".includes('Choose your town first')"))
        await js("{const i=$('[aria-label=Town]');i.value='Springfield'}"); await js(press("Find")); ok("two towns of that name", await until("$('#main').querySelectorAll('.pick button').length===2")); await shot("town")
        await js("$('#main').querySelectorAll('.pick button')[1].click()"); ok("its weather", await until(text + ".includes('Partly cloudy')"), await js(text)); c = cfg(); ok("kept", (c["weatherName"], c["weatherLat"], c["weatherLon"]) == ("Springfield", 37.2, -93.3), c["weatherName"])
        DOWN[0] = True; await js(press("Find")); ok("says when the service is away", await until("!!$('#main .err')&&" + text + ".includes('could not be reached')")); DOWN[0] = False
        await js(sw("Next event")); await js("$('[aria-label=\"Calendar link\"]').value='hello'"); await js(press("Add")); ok("not a link", await until(text + ".includes('not a link to a calendar')"))
        await js("$('[aria-label=\"Calendar link\"]').value='http://127.0.0.1:8797/private-abc/basic.ics'"); await js(press("Add")); ok("a calendar", await until(text + ".includes('Added.')") and "Work" in await js(text)); ok("the field is empty again and the link is nowhere on the page", await js("$('[aria-label=\"Calendar link\"]').value===''&&!document.body.innerHTML.includes('private-abc')")); ok("nor in the settings", "private-abc" not in open(os.path.join(HOME, "settings.json"), encoding="utf-8").read())
        await shot("card1"); await js("$('#main').scrollTop=1e5"); await shot("card2"); await js(press("iCloud")); ok("where to find it", "iCloud.com" in await js(text))
        await js("show('About')"); a = await js(text); ok("About says what goes online", "the place of Springfield" in a and "your calendar link every 15 minutes" in a, a[:300])
        await js("show('Open card')"); await js(press("Remove")); await asyncio.sleep(.4); ok("removed", cfg()["calendars"] == [] and "Work" not in await js(text))
        await js("show('Pop-ups')"); await shot("pops"); await js(sw("Hide the one from Windows")); await asyncio.sleep(.3); ok("the Windows one is hidden", cfg()["hideWindowsVolume"]); await js(sw("Hide the one from Windows")); await js(press("30%")); await js(sw("Brightness")); await asyncio.sleep(.3); c = cfg(); ok("battery level and brightness", c["popLow"] == 30 and c["popBrightness"] is False and not c["hideWindowsVolume"]); await js(sw("Volume")); await asyncio.sleep(.4); ok("volume off hides its row", await js("$('#main .more').offsetHeight") < 5)
        await js("show('Sending')"); await js(sw("Send to and from my phone")); await asyncio.sleep(.5); await shot("send"); await js(press("Show the code")); ok("the code is on the island", await until(text + ".includes('It is on the island now')") and bool(state()["send"])); call("POST", "/v1/send", {"op": "end"})
        await js(sw("Ask before each file")); await js(press("30 min")); await asyncio.sleep(.3); c = cfg(); ok("ask, and how long", c["sendAsk"] and c["sendMinutes"] == 30); call("POST", "/v1/settings", {"sendFolder": r"D:\Phone"}); ok("another folder", cfg()["sendTo"] == r"D:\Phone", cfg()["sendTo"]); call("POST", "/v1/settings", {"sendFolder": ""})
        await js("show('Features')"); await js("$('#main').scrollTop=1e5"); await shot("features"); a = await js(text); ok("the features are listed", all(x in a for x in ("At a glance", "Small changes", "Phone and PC")))
        for page in await js("Object.keys(PAGES)"): await js(f"show('{page}')"); await asyncio.sleep(.05); wide = await js("$('#main').scrollWidth>$('#main').clientWidth"); wide and ok(page + " fits sideways", False)
        ok("no errors on any page", not errors, errors[:2])
try: asyncio.run(main())
finally: p.kill(); call("POST", "/v1/settings", {k: was[k] for k in KEYS})
