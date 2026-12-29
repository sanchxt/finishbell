"""The island in all six places and carried with Ctrl: it must stay on the screen, clear of the taskbar, and open towards the middle."""
import sys, time; sys.path.insert(0, "tests")
from mw import *
S = ".scratch/"; bad = []; shots = []; before = {k: call("GET", "/v1/settings")[k] for k in ("edge", "along")}
def rect(g, s): c, k = s["canvas"], s["scale"]; return [c[0] + g[0]*k, c[1] + g[1]*k, c[0] + (g[0]+g[2])*k, c[1] + (g[1]+g[3])*k]
def check(name, edge, along):
    call("POST", "/v1/settings", {"edge": edge, "along": along}); time.sleep(.9)
    for opened in (False, True):
        if opened: call("POST", "/v1/open", {}); time.sleep(1.1)
        s = state(); m = s["monitor"]; l, t, r, b = rect(s["pill"], s)
        if not (l >= m[0] and r <= m[2] and t >= m[1] and b <= m[3]): bad.append(f"{name} {'open' if opened else 'closed'} leaves the screen: {l, t, r, b} in {m}")
        near = (t - m[1]) if edge == "top" else (m[3] - b)
        if near > 90 * s["scale"]: bad.append(f"{name}: {near} away from its edge")
        side = {0: l - m[0], 1: m[2] - r}.get(along, abs((l + r - m[0] - m[2]) / 2))
        if side > 60 * s["scale"]: bad.append(f"{name} {'open' if opened else 'closed'}: {side} off its side")
        p = f"{S}place-{edge}-{along}-{int(opened)}.png"; shot(p, 620, 330, s); shots.append(p)
    call("POST", "/v1/close", {}); time.sleep(.5)
job("p1", title="Render of the long shot", progress=.42, icon="video", detail="Frame 120 of 300"); job("p2", title="Second job", progress=.7)
time.sleep(.6)
for e in ("top", "bottom"):
    for a in (0, .5, 1): check(f"{e} {a}", e, a)
# Carried by hand, with Ctrl held down.
call("POST", "/v1/settings", {"edge": "top", "along": .5}); time.sleep(.9); s = state(); p = rect(s["pill"], s); m = s["monitor"]; x, y = (p[0]+p[2])//2, (p[1]+p[3])//2
move(x, y); time.sleep(.1); u.keybd_event(0x11, 0, 0, 0); time.sleep(.05); u.mouse_event(2, 0, 0, 0, 0)
for i in range(1, 21): move(x + (m[2] - 200 - x) * i / 20, y + (m[3] - 60 - y) * i / 20); time.sleep(.02)
time.sleep(.3); u.mouse_event(4, 0, 0, 0, 0); u.keybd_event(0x11, 0, 2, 0); time.sleep(.8); s = state(); p = rect(s["pill"], s)
print("carried to", p, "on", m)
if p[1] < (m[1]+m[3])/2 or abs((p[0]+p[2])/2 - (m[2]-200)) > 130 * s["scale"]: bad.append("carrying it did not move it")
call("POST", "/v1/settings", before); [call("DELETE", "/v1/activities/" + j) for j in ("p1", "p2")]
sheet(shots, S + "place.png", 4, 1900); print("FAILED\n" + "\n".join(bad) if bad else "placement: all good")
