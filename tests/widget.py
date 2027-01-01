"""The card on the desktop: what it says, where it lies, and that it costs nothing while nothing changes. usage: widget.py   Needs a copy started by dev.sh.
Weather comes from a stand-in. The mouse is not touched. Pictures go to .scratch/widget_*.png"""
import http.server, threading
from datetime import datetime, timedelta, timezone
from PIL import Image, ImageGrab
from mw import *
S = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch"); ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True)
now = datetime.now(timezone.utc); z = lambda m: (now + timedelta(minutes=m)).strftime("%Y%m%dT%H%M%SZ"); asked = []
class H(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        asked.append(self.path)
        b = f"BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nSUMMARY:Design review\r\nDTSTART:{z(12)}\r\nDTEND:{z(42)}\r\nLOCATION:https://meet.google.com/abc-defg-hij\r\nEND:VEVENT\r\nBEGIN:VEVENT\r\nSUMMARY:A lunch with a name that is too long for the card\r\nDTSTART:{z(95)}\r\nDTEND:{z(155)}\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n" if "cal" in self.path else json.dumps({"current": {"temperature_2m": 11, "weather_code": 2, "is_day": 1}, "daily": {"temperature_2m_max": [19], "temperature_2m_min": [8]}})
        self.send_response(200); self.send_header("Content-Length", len(b.encode())); self.end_headers(); self.wfile.write(b.encode())
threading.Thread(target=http.server.ThreadingHTTPServer(("127.0.0.1", 8797), H).serve_forever, daemon=True).start()
def until(f, t=8):
    e = time.time() + t
    while time.time() < e:
        if f(): return True
        time.sleep(.1)
    return False
sets = lambda **k: call("POST", "/v1/settings", k); w = lambda **k: call("POST", "/v1/test", {"widget": k}); u.GetWindow.restype = ctypes.c_void_p; u.GetWindow.argtypes = [ctypes.c_void_p, ctypes.c_uint]; u.GetWindowLongPtrW.restype = ctypes.c_ssize_t; u.GetWindowLongPtrW.argtypes = [ctypes.c_void_p, ctypes.c_int]
top = lambda: bool(u.GetWindowLongPtrW(w()["window"], -20) & 8)
def shot(name):
    """Above everything for the moment of the picture."""
    sets(widgetOnTop=True); time.sleep(.5); l, t, r, b = w()["at"]; im = ImageGrab.grab((l - 10, t - 10, r + 10, b + 10), all_screens=True); im.save(os.path.join(S, f"widget_{name}.png")); sets(widgetOnTop=False); return im
was = call("GET", "/v1/settings"); m = state()["monitor"]; OFF = dict(widget=False, widgetWeather=True, widgetTime=True, widgetEvents=True, widgetOnTop=False)
for _ in call("POST", "/v1/calendars", {}): call("POST", "/v1/calendars", {"remove": 0})
sets(**OFF, weather=False, calendar=False); ok("off: there is no window at all", not w()["shown"] and w()["window"] == 0, w()); front = u.GetForegroundWindow()
sets(widget=True); ok("switched on", until(lambda: w()["shown"]), w()); h1 = w()["at"]; ok("with the time when there is nothing else", f"{datetime.now():%M}" in w()["says"], w()); w(x=m[0] + 300, y=m[1] + 200); shot("time")
sets(weather=True, weatherName="New Delhi", weatherLat=28.6, weatherLon=77.2, weatherUnit="c"); ok("the weather", until(lambda: "11°" in w()["says"]), w()); shot("weather"); a = w()["at"]
call("POST", "/v1/calendars", {"link": "http://127.0.0.1:8797/cal.ics"}); sets(calendar=True); ok("the next events", until(lambda: "Design review" in w()["says"]), w()); b = w()["at"]; ok("it grows with them", b[3] - b[1] > a[3] - a[1] + 60, (a, b)); shot("all")
sets(widgetWeather=False, widgetTime=False); time.sleep(.3); shot("events"); ok("each part has its switch", "11°" not in w()["says"] and "Design" in w()["says"], w()); sets(widgetWeather=True, widgetTime=True)
ok("it lies behind the windows", not top()); sets(widgetOnTop=True); ok("or above them", top()); sets(widgetOnTop=False); ok("and back", not top())
# Where it lies
c = w(x=m[2] - 260, y=m[3] - 400); ok("kept from the nearest corner", c["from"][3] and c["from"][4], c); low = c["at"][3]; sets(calendar=False); time.sleep(.3); c = w(); ok("so it stays there when it gets smaller", c["at"][3] == low, c)
c = w(x=m[0] + 5, y=m[1] + 9); ok("it settles at the edge", 8 <= c["at"][0] - m[0] <= 24 and not c["from"][3], c); c = w(x=m[0] - 90, y=m[3] + 500); ok("never outside", c["at"][3] <= m[3] + 1 and c["at"][0] >= m[0] - 91, c)
w(x=m[0] + 300, y=m[1] + 200); p = json.load(open(os.path.join(HOME, "settings.json"), encoding="utf-8")); ok("remembered", abs(p["widgetX"] * state()["scale"] - 300) < 2 or p["widgetRight"], p["widgetX"])
ok("it took no focus", u.GetForegroundWindow() == front or idle_seconds() < 20, u.GetForegroundWindow())
sets(widget=False); ok("off again: gone", w()["window"] == 0); call("POST", "/v1/calendars", {"remove": 0}); sets(**{k: was[k] for k in (*OFF, "weather", "calendar", "weatherName", "weatherLat", "weatherLon", "weatherUnit")})
ims = [Image.open(os.path.join(S, f"widget_{n}.png")) for n in ("time", "weather", "all", "events")]; im = Image.new("RGB", (sum(i.width for i in ims) + 30, max(i.height for i in ims)), (90, 100, 120)); x = 0
for i in ims: im.paste(i, (x, 0)); x += i.width + 10
im.save(os.path.join(S, "widget_sheet.png"))
