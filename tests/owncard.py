"""Prompts that only Claude's own window can answer: the island must say so and offer no Allow. The two inputs are the ones Claude really sent."""
import threading
from mw import *
ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True); out = {}
def ev(name, sid="own-1-session", **k): return hook("claude", {"hook_event_name": name, "session_id": sid, "cwd": r"D:\work\shop", **k}, 15)
def ask(tool, inp):
    out.clear(); t0 = time.time(); t = threading.Thread(target=lambda: out.update(r=ev("PermissionRequest", tool_name=tool, tool_input=inp), took=time.time() - t0), daemon=True); t.start(); t.join(1.5); s = state()
    a = next(x for x in s["agents"] if x["id"] == "own-1-session"); return a, [h["id"] for h in s["hits"] if h["id"].startswith(("allow", "deny"))], t
for tool, inp, want in (("mcp__computer-use__request_access", {"apps": ["Epic Games Launcher"], "reason": "Get the free project"}, "Wants to use Epic Games Launcher"), ("mcp__computer-use__request_full_control", {}, "Wants to control your whole screen"),
        ("mcp__remote-devices__computer_request_full_control", {}, "Wants to control your whole screen"), ("mcp__Claude_Browser__request_access", {"url": "https://example.com"}, "Wants your permission"), ("mcp__ccd_directory__request_directory", {}, "Wants to use a folder"), ("ExitPlanMode", {"plan": "x"}, "Plan ready to review")):
    ev("PreToolUse", tool_name=tool, tool_input=inp); a, b, t = ask(tool, inp); ok(f"{tool}: no Allow, and handed straight back", not b and not t.is_alive() and not out.get("r"), (b, out)); ok("   says what is wanted", a["state"].lower() == "waiting" and a["doing"] == want, a)
    ev("Notification", notification_type="permission_prompt", message="Claude needs your permission"); ok("   and goes on saying it", next(x for x in state()["agents"] if x["id"] == "own-1-session")["doing"] == want)
    ev("PostToolUse", tool_name=tool, tool_input=inp); ok("   answered in Claude: working again", next(x for x in state()["agents"] if x["id"] == "own-1-session")["state"].lower() == "working")
a, b, t = ask("mcp__blender__get_scene_info", {}); ok("an ordinary tool can still be allowed here", b != [] and t.is_alive(), (b, a)); shot(os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch", "own1.png")); ev("PostToolUse", tool_name="mcp__blender__get_scene_info"); t.join(3)
ask("mcp__computer-use__request_access", {"apps": ["Epic Games Launcher"]}); time.sleep(.8); shot(os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch", "own2.png")); call("POST", "/v1/open", {}); time.sleep(.8); shot(os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch", "own3.png")); call("POST", "/v1/close"); ev("SessionEnd")
