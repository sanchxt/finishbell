"""The small pop-ups. Charger, microphone, brightness and Bluetooth are pretended; the volume really moves by one percent for a moment, and the volume keys are pressed once each way. usage: pops.py"""
from ctypes import c_void_p, c_float, c_int, POINTER, byref
from mw import *
S = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch"); ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True)
T = lambda **k: call("POST", "/v1/test", k); pop = lambda: state()["pop"]; sets = lambda **k: call("POST", "/v1/settings", k); PICS = []
def until(f, s=4):
    t = time.time()
    while time.time() - t < s:
        if f(): return True
        time.sleep(.05)
    return False
quiet = lambda: until(lambda: pop() is None, 8)
def pic(name):
    from PIL import ImageGrab
    time.sleep(.7); s = state(); x, y, w, h = s["pill"]; c, k = s["canvas"], s["scale"]; f = os.path.join(S, f"pop_{name}.png"); ImageGrab.grab((int(c[0] + x * k) - 8, int(c[1] + y * k) - 8, int(c[0] + (x + w) * k) + 8, int(c[1] + (y + h) * k) + 8), all_screens=True).save(f); PICS.append(f)
# The volume the way Windows itself changes it
class G(ctypes.Structure): _fields_ = [("b", ctypes.c_ubyte * 16)]
def guid(s): import uuid; return G((ctypes.c_ubyte * 16)(*uuid.UUID(s).bytes_le))
def vt(p, i, *types): return ctypes.WINFUNCTYPE(c_int, c_void_p, *types)(ctypes.cast(ctypes.cast(p, POINTER(c_void_p))[0], POINTER(c_void_p))[i])
ole = ctypes.windll.ole32; ole.CoInitialize(None); e = c_void_p(); d = c_void_p(); V = c_void_p(); ole.CoCreateInstance(byref(guid("BCDE0395-E52F-467C-8E3D-C4579291692E")), None, 1, byref(guid("A95664D2-9614-4F35-A746-DE8DB63617E6")), byref(e)); vt(e, 4, c_int, c_int, POINTER(c_void_p))(e, 0, 1, byref(d)); vt(d, 3, POINTER(G), c_int, c_void_p, POINTER(c_void_p))(d, byref(guid("5CDF2C82-841E-4546-9722-0CF74078229A")), 1, None, byref(V))
def level(): f = c_float(); vt(V, 9, POINTER(c_float))(V, byref(f)); return f.value
def setlevel(v): vt(V, 7, c_float, c_void_p)(V, v, None)
call("POST", "/v1/close", {}); was = call("GET", "/v1/settings"); sets(popVolume=True, popBrightness=True, popMic=True, popPower=True, popBluetooth=True, popLow=20, popSeconds=1, hideWindowsVolume=False)
L = level(); to = L - .01 if L > .05 else L + .01; setlevel(to); got = until(lambda: (pop() or "").startswith("volume")); p = pop(); setlevel(L); ok("the volume, changed elsewhere", got and abs(int(p.split()[1]) - to * 100) <= 1, p); pic("volume"); ok("gone after a second", quiet())
sets(popVolume=False); setlevel(to); time.sleep(.3); setlevel(L); ok("switched off: not shown", pop() is None); sets(popVolume=True)
P = lambda b, plug: T(world={"battery": b, "plugged": plug}); P(64, 0); time.sleep(1.2); quiet(); P(64, 1); ok("charger in", until(lambda: pop() == "Charging"), pop()); pic("charging"); quiet(); P(64, 0); ok("charger out", until(lambda: pop() == "On battery"), pop()); pic("battery"); quiet()
P(20, 0); ok("battery low", until(lambda: pop() == "Battery low"), pop()); pic("low"); ok("for longer", pop() == "Battery low"); quiet(); P(19, 0); time.sleep(1.5); ok("said once", pop() is None, pop()); P(100, 1); ok("full", until(lambda: pop() == "Fully charged"), pop()); quiet()
sets(popPower=False); P(50, 0); time.sleep(1.3); ok("switched off: not shown", pop() is None); sets(popPower=True); T(world={}); time.sleep(1.2); ok("a PC without a battery says nothing", pop() is None, pop())
T(pop={"mic": 1}); time.sleep(.2); quiet(); r = T(pop={"mic": 0}); ok("the microphone is listened to", r["done"], "no microphone here"); ok("muted", until(lambda: pop() == "Microphone muted"), pop()); pic("muted"); quiet(); T(pop={"mic": 0}); time.sleep(.3); ok("the same again is no news", pop() is None, pop()); T(pop={"mic": 1}); ok("on", until(lambda: pop() == "Microphone on"), pop()); quiet()
B = lambda v: T(pop={"brightness": v}); time.sleep(2); B(50); time.sleep(.2); ok("the first brightness is only remembered", pop() is None, pop()); B(60); ok("brightness", until(lambda: pop() == "brightness 60"), pop()); pic("brightness"); quiet(); [(B(60 - i), time.sleep(.15)) for i in range(1, 9)]; ok("a light sensor goes unnoticed", pop() is None, pop()); T(pop={"dim": 1}); B(10); time.sleep(.2); ok("so does dimming before the screen goes dark", pop() is None, pop())
W = lambda n, on, **k: T(pop={"bluetooth": n, "on": on, **k}); W("WH-1000XM5", 1, kind=4); ok("headphones, once it is settled", pop() is None and until(lambda: pop() == "WH-1000XM5"), pop()); pic("headphones"); quiet(); W("WH-1000XM5", 0); time.sleep(.2); W("WH-1000XM5", 1, kind=4); time.sleep(2); ok("a short drop is not worth a word", pop() is None, pop()); W("WH-1000XM5", 0); ok("gone", until(lambda: pop() == "WH-1000XM5 disconnected"), pop()); pic("gone"); quiet()
print("     connected to this PC right now:", state()["bluetooth"])
h = sets(hideWindowsVolume=True); ok("the volume keys come here", not h["volumeTaken"]); u.keybd_event(0xAE, 0, 1, 0); u.keybd_event(0xAE, 0, 3, 0); got = until(lambda: (pop() or "").startswith("volume")); time.sleep(.1); v = level(); ok("and still work", got and (abs(v - (L - .02)) < .006 or L < .02), (L, v)); u.keybd_event(0xAF, 0, 1, 0); u.keybd_event(0xAF, 0, 3, 0); time.sleep(.3); setlevel(L); ok("volume as before", abs(level() - L) < .001, (L, level())); sets(hideWindowsVolume=False); ok("given back to Windows", u.RegisterHotKey(None, 99, 0, 0xAE) != 0); u.UnregisterHotKey(None, 99)
quiet(); hook("claude", {"hook_event_name": "UserPromptSubmit", "session_id": "pops-1-session", "cwd": r"D:\work\shop", "prompt": "x"}); hook("claude", {"hook_event_name": "SessionEnd", "session_id": "pops-1-session"}); sets(**{k: was[k] for k in ("popVolume", "popBrightness", "popMic", "popPower", "popBluetooth", "popLow", "popSeconds", "hideWindowsVolume")}); sheet(PICS, os.path.join(S, "pops.png"), 3)
