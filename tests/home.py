"""The card when nothing is running: weather and calendar from a stand-in server, and every switch. usage: home.py   Pictures go to .scratch/home_*.png"""
import threading, http.server, urllib.error, urllib.parse
from datetime import datetime, timedelta, timezone
from mw import *
S = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch"); ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True)
SEEN = []; WX = {"code": 61, "temp": -0.3, "day": 1}; CAL = {"text": "", "status": 200}; now = datetime.now(timezone.utc); z = lambda d: d.strftime("%Y%m%dT%H%M%SZ")
def ics(*ev): return "BEGIN:VCALENDAR\r\nX-WR-CALNAME:Work\r\n" + "".join(f"BEGIN:VEVENT\r\nSUMMARY:{t}\r\n{a}\r\n{x}\r\nEND:VEVENT\r\n" for t, a, x in ev) + "END:VCALENDAR\r\n"
at = lambda m, n=30: f"DTSTART:{z(now + timedelta(minutes=m))}\r\nDTEND:{z(now + timedelta(minutes=m + n))}"
class H(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        SEEN.append(self.path); c = 200; t = "application/json"
        if self.path.startswith("/v1/search"): b = json.dumps({"results": [{"name": "Springfield", "admin1": "Illinois", "country": "United States", "latitude": 39.80172, "longitude": -89.64371}, {"name": "No position"}]})
        elif self.path.startswith("/v1/forecast"): b = json.dumps({"current": {"temperature_2m": WX["temp"], "weather_code": WX["code"], "is_day": WX["day"]}, "daily": {"temperature_2m_max": [6.1], "temperature_2m_min": [-2.1]}})
        elif self.path.startswith("/cal"): b = CAL["text"]; c = CAL["status"]; t = "text/calendar"
        else: b = "<html>sign in</html>"; t = "text/html"
        b = b.encode(); self.send_response(c); self.send_header("Content-Type", t); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8797), H); threading.Thread(target=srv.serve_forever, daemon=True).start()
def post(path, body):
    try: return 200, call("POST", path, body)
    except urllib.error.HTTPError as e: return e.code, json.load(e)
def until(f, s=5):
    t = time.time()
    while time.time() - t < s:
        if f(): return True
        time.sleep(.1)
    return False
sets = lambda **k: call("POST", "/v1/settings", k); home = lambda: state()["home"]; ids = lambda: [h["id"] for h in state()["hits"]]
def card(name, tries=12):
    """Opens the card and takes a picture of it alone. A click anywhere else closes the card, so this tries again while someone uses the PC."""
    from PIL import ImageGrab
    for _ in range(tries):
        call("POST", "/v1/open", {}); time.sleep(.75); s = state()
        if not s["open"]: continue
        x, y, w, h = s["pill"]; c, k = s["canvas"], s["scale"]; im = ImageGrab.grab((int(c[0] + x * k) - 6, int(c[1] + y * k) - 6, int(c[0] + (x + w) * k) + 6, int(c[1] + (y + h) * k) + 6), all_screens=True)
        if state()["open"]: im.save(os.path.join(S, f"home_{name}.png")); return [h["id"] for h in s["hits"]]
    return []
ON = dict(homeClock=True, homeDate=True, homeBattery=True, homeTimers=True, homeScenes=True); was = call("GET", "/v1/settings")
for _ in call("POST", "/v1/calendars", {}): call("POST", "/v1/calendars", {"remove": 0})
sets(**ON, weather=False, calendar=False, weatherName="", weatherUnit="c", media=False); time.sleep(1.5); ok("nothing is asked for while it is off", SEEN == [], SEEN); i = card("plain"); ok("timers and scenes are there", "t5" in i and "ssave" in i, i)
c, l = post("/v1/places", {"name": "Spring field&x=1"}); ok("finding a town", c == 200 and l == [{"name": "Springfield", "where": "Illinois, United States", "lat": 39.8, "lon": -89.64}], l); ok("what is typed stays one word in the address", "name=Spring%20field%26x%3D1&" in SEEN[-1], SEEN[-1])
sets(weather=True, weatherName="Springfield", weatherLat=39.8, weatherLon=-89.64); ok("the weather", until(lambda: home()["sky"] == "0°  Light rain"), home()); ok("only the rounded place is sent", "latitude=39.8&longitude=-89.64&" in SEEN[-1] and "Springfield" not in SEEN[-1], SEEN[-1])
hgt = lambda: state()["pill"][3]
job("strip", title="Night render", state="running", progress=.4); card("strip"); tall = hgt(); sets(weatherBusy=False); card("nostrip"); ok("a thin line below what is running, with its own switch", 36 < tall - hgt() < 40, (tall, hgt())); sets(weatherBusy=True)
for k in ("s1", "s2"): hook("claude", {"hook_event_name": "UserPromptSubmit", "session_id": k, "cwd": "D:\\work\\" + k, "prompt": "Make the page faster"})
call("POST", "/v1/open", {"focus": "agents"}); card("stripagents"); [hook("claude", {"hook_event_name": "SessionEnd", "session_id": k}) for k in ("s1", "s2")]; call("DELETE", "/v1/activities/strip"); time.sleep(.5)
sets(weatherUnit="f"); ok("in Fahrenheit", home()["sky"] == "31°  Light rain", home()); sets(weatherUnit="c")
CAL["text"] = ics(("Design review", at(12), "LOCATION:https://meet.google.com/abc-defg-hij"), ("Lunch with a name that is far too long to fit into one line of it", at(95), "X-A:b"), ("Later", at(300), "X-A:b"), ("Next week", at(60 * 24 * 6), "X-A:b"))
for bad in ("hello", "http://example.com/a.ics", "file:///c:/a.ics", "http://127.0.0.1:8797/page"): c, r = post("/v1/calendars", {"link": bad}); ok("not a calendar: " + bad, c == 409 and len(r["error"]) > 10, r)
c, r = post("/v1/calendars", {"link": "http://127.0.0.1:8797/cal/secret-token.ics"}); ok("a calendar", c == 200 and r[0]["name"] == "Work" and r[0]["events"] == 4, r); c, r = post("/v1/calendars", {"link": "http://127.0.0.1:8797/cal/secret-token.ics"}); ok("not twice", c == 409, r)
ok("added, but off: not shown", home()["events"] == []); s = sets(calendar=True); e = home()["events"]; ok("the next two", [x[0][:6] for x in e] == ["Design", "Lunch "] and e[0][1].startswith("In 12 min") and e[0][2].startswith("https://meet"), e); ok("settings do not give the link away", "secret-token" not in json.dumps(s)); ok("nor does the disk", b"secret-token" not in b"".join(open(os.path.join(HOME, f), "rb").read() for f in ("calendars.dat", "settings.json", "log.txt")))
call("POST", "/v1/test", {"world": {"battery": 64, "plugged": 0}}); i = card("full"); ok("Join is a button, the other is not", "home:event0" in i and "home:event1" not in i, i); sets(calendarCount=3, calendarHours=168); ok("more, and further ahead", len(home()["events"]) == 3, home())
CAL["text"] = ics(("Long workshop", at(-60, 240), ""), ("Call", at(5), ""), ("Holiday", f"DTSTART;VALUE=DATE:{datetime.now():%Y%m%d}", "")); call("POST", "/v1/calendars", {"remove": 0}); post("/v1/calendars", {"link": "http://127.0.0.1:8797/cal/b.ics"}); e = home()["events"]; ok("what starts soon goes before what is going on, whole days last", [x[0] for x in e] == ["Call", "Long workshop", "Holiday"], e)
call("POST", "/v1/test", {"world": {"battery": 80, "plugged": 1}}); [(WX.update(code=c, day=d), sets(weather=False), sets(weather=True), until(lambda: home()["sky"]), card(f"wx{n}")) for n, (c, d) in enumerate([(0, 1), (0, 0), (2, 1), (3, 1), (45, 1), (61, 1), (73, 1), (95, 1)])]; sheet([os.path.join(S, f"home_wx{n}.png") for n in range(8)], os.path.join(S, "home_weather.png"), 4)
sets(**{k: False for k in ON}, weather=False, calendar=False, search=False, send=False); i = card("bare"); ok("everything off leaves the menu", i == ["menu"], i); sets(search=True); sets(homeDate=True); card("date"); sets(homeDate=False, homeClock=True, homeTimers=True); card("clock")
for _ in call("POST", "/v1/calendars", {}): call("POST", "/v1/calendars", {"remove": 0})
ok("the last one removed: no file left", not os.path.exists(os.path.join(HOME, "calendars.dat"))); call("POST", "/v1/test", {"world": {}}); sets(**{k: was[k] for k in (*ON, "weather", "calendar", "weatherName", "weatherUnit", "calendarCount", "calendarHours")}); call("POST", "/v1/close", {}); sheet([os.path.join(S, f"home_{n}.png") for n in ("plain", "full", "bare", "date", "clock")], os.path.join(S, "home_sheet.png"), 5)
