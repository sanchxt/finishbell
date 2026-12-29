"""Which sound plays when. Plays a few short ones out loud. usage: sounds.py"""
from mw import *
ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True)
def played(before, wait=3):
    t = time.time()
    while time.time() - t < wait and state()["soundsPlayed"] == before: time.sleep(.05)
    s = state(); return s["sound"] if s["soundsPlayed"] > before else None
def end(id, how): n = state()["soundsPlayed"]; job(id, title=id, state="running"); time.sleep(.2); job(id, state=how); return played(n)
was = call("GET", "/v1/settings")
try:
    s = call("POST", "/v1/settings", {"sounds": True, "sound": "bell"}); ok("set", s["sounds"] and s["sound"] == "bell", s["sound"])
    r = end("snd1", "done"); ok("done", r == "bell Done", r); time.sleep(.8); r = end("snd2", "failed"); ok("failed", r == "bell Failed", r); time.sleep(.8)
    n = state()["soundsPlayed"]; import threading; threading.Thread(target=lambda: hook("claude", {"hook_event_name": "PermissionRequest", "session_id": "snd", "cwd": r"C:\work\demo", "tool_name": "Bash", "tool_input": {"command": "npm test"}}, timeout=30), daemon=True).start(); r = played(n); ok("needs you", r == "bell Ask", r); hook("claude", {"hook_event_name": "SessionEnd", "session_id": "snd"}); time.sleep(.8)
    for v in ("marimba", "glass", "musicbox", "drop", "windows"): call("POST", "/v1/settings", {"sound": v}); r = end("snd-" + v, "done"); ok(v, r == v + " Done", r); time.sleep(.8)
    s = call("POST", "/v1/settings", {"sound": "../nope"}); ok("an unknown name changes nothing", s["sound"] == "windows", s["sound"])
    call("POST", "/v1/settings", {"sounds": False}); n = state()["soundsPlayed"]; job("snd9", title="snd9", state="running"); time.sleep(.2); job("snd9", state="done"); ok("off: silent", played(n, 1.5) is None)
finally:
    call("POST", "/v1/settings", {"sounds": was["sounds"], "sound": was["sound"]}); [call("DELETE", "/v1/activities/" + i) for i in ["snd1", "snd2", "snd9"] + ["snd-" + v for v in ("marimba", "glass", "musicbox", "drop", "windows")]]
