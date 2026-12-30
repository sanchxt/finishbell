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
    at = lambda sec: time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime(time.time() + sec)); mute = lambda v: call("POST", "/v1/settings", {"muted": v})["muted"]
    def quiet(id): n = state()["soundsPlayed"]; job(id, title=id, state="running"); time.sleep(.2); job(id, state="done"); return played(n, 1.5) is None
    call("POST", "/v1/settings", {"sound": "drop"}); mute(at(5)); ok("muted for a while: silent", state()["muted"] and quiet("snd-m1")); time.sleep(4); r = end("snd-m2", "done"); ok("it ends by itself", r == "drop Done", r); time.sleep(.8)
    ok("until unmuted", (mute("9999-12-31T23:59:59Z") or "").startswith("9999") and quiet("snd-m3")); call("POST", "/v1/settings", {"offsetY": was["offsetY"]}); ok("another setting leaves it muted", state()["muted"])
    ok("a time that has passed is no mute", mute(at(-60)) is None and not state()["muted"]); mute("9999-12-31T23:59:59Z"); mute(None); r = end("snd-m4", "done"); ok("unmuted", r == "drop Done", r); time.sleep(.8)
    call("POST", "/v1/settings", {"sounds": False}); n = state()["soundsPlayed"]; job("snd9", title="snd9", state="running"); time.sleep(.2); job("snd9", state="done"); ok("off: silent", played(n, 1.5) is None)
finally:
    call("POST", "/v1/settings", {"sounds": was["sounds"], "sound": was["sound"], "muted": was.get("muted")}); [call("DELETE", "/v1/activities/" + i) for i in ["snd1", "snd2", "snd9", "snd-m1", "snd-m2", "snd-m3", "snd-m4"] + ["snd-" + v for v in ("marimba", "glass", "musicbox", "drop", "windows")]]
