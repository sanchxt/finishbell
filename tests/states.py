from mw import *
import shutil
S = "../.scratch/"
def ev(name, sid="s1", cwd=r"C:\work\demo", **k): return {"hook_event_name": name, "session_id": sid, "cwd": cwd, **k}
import threading
def ask(tool, inp, sid="s1", agent="claude", out=None, **k):
    def f():
        r = hook(agent, ev("PermissionRequest", sid, tool_name=tool, tool_input=inp, **k), timeout=120)
        if out is not None: out.append(r)
    t = threading.Thread(target=f, daemon=True); t.start(); return t
if __name__ == "__main__":
    move(200, 1300)
    with backdrop():
        shot(S+"a0.png")
        job("a", title="shot_04", icon="blender", progress=.42, detail="Frame 105 of 250"); time.sleep(.8)
        hook("claude", ev("UserPromptSubmit", prompt="Add the settings window")); hook("claude", ev("PreToolUse", tool_name="Edit", tool_input={"file_path": "a/Settings.cs"})); time.sleep(.9); shot(S+"a1.png")
        call("POST", "/v1/timer", {"seconds": 600}); time.sleep(.9)
        call("POST", "/v1/open"); time.sleep(1); shot(S+"a2.png")
        press("row:job:a"); time.sleep(1); shot(S+"a3.png"); press("row:agents"); time.sleep(1); shot(S+"a4.png")
        move(200, 1300); call("POST", "/v1/close"); time.sleep(.6)
        o = []; ask("Bash", {"command": "npm run build && rm -rf ./dist/cache", "description": "Build and clear the cache"}, out=o); time.sleep(.45); shot(S+"a5.png"); time.sleep(1.5); shot(S+"a6.png")
        press("deny"); time.sleep(1); shot(S+"a7.png"); print(o)
        print(state()["frames"])
    sheet([S+f"a{i}.png" for i in range(8)], S+"sheet.png", 3)
