"""Plays Cursor, Antigravity, Copilot, Gemini, Qwen and Droid: runs the very command Finishbell wrote into each config, through the
shell that agent uses, with messages from its documentation. None of them needs to be installed. OpenCode is in opencode.mjs."""
import threading
from mw import *
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); R = os.path.join(ROOT, ".scratch", "agent-root"); fails = []
def ok(n, v, x=""):
    print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True); v or fails.append(n)
con = lambda what, on: call("POST", "/v1/connect", {"what": what, "on": on})
P = lambda *a: os.path.join(R, *a)
def put(p, t): os.makedirs(os.path.dirname(p), exist_ok=True); open(p, "w", encoding="utf-8", newline="").write(t)
rd = lambda p: open(p, encoding="utf-8", newline="").read()
ENV = {**os.environ, "FINISHBELL_HOME": HOME}
def run(how, h, ev):
    data = json.dumps(ev, ensure_ascii=False).encode()
    a = {"ps": ["powershell", "-NoProfile", "-Command", h.get("command")], "cmd": f'cmd.exe /d /s /c "{h.get("command")}"', "exec": [h.get("exec") or h.get("command"), *h.get("args", [])]}[how]
    t = time.time(); p = subprocess.run(a, input=data, capture_output=True, env=ENV, timeout=30); run.took = time.time() - t
    return p.returncode, p.stdout.decode().strip(), p.stderr.decode(errors="replace").strip()
who = lambda id: next((a for a in state()["agents"] if a["id"] == id), {})

def around(name, file, mine, what=None):
    """Connect twice, disconnect: the user's own file must come back exactly."""
    text = json.dumps(mine, indent=2, ensure_ascii=False) if mine is not None else None
    if text: put(file, text)
    elif os.path.exists(file): os.remove(file)
    con(name, True); a = rd(file); st = con(name, True)[name]; ok(f"{name}: connected, twice is the same", st["on"] and rd(file) == a, st); con(name, False)
    ok(f"{name}: disconnecting puts everything back", (rd(file) == text) if text else not os.path.exists(file) or json.loads(rd(file)) == {}, os.path.exists(file) and rd(file)); con(name, True); return json.loads(rd(file))

def cursor():
    c = around("cursor", P(".cursor", "hooks.json"), {"version": 1, "hooks": {"stop": [{"command": "./audit é.ps1"}]}})["hooks"]; H = lambda e: next(h for h in c[e] if "finishbell" in h["command"])
    base = {"conversation_id": "cur-1", "generation_id": "g", "model": "composer-2", "cursor_version": "3.4.0", "workspace_roots": ["/d:/x/shop"], "user_email": "a@b.c", "transcript_path": None}
    send = lambda e, **k: run("ps", H(e), {**base, "hook_event_name": e, **k})
    r = send("beforeSubmitPrompt", prompt="Fix the café page"); ok("cursor: prompt goes through", r[:2] == (0, '{"continue":true}'), r); a = who("cur-1"); ok("cursor: named, working, right project", (a.get("agent"), a.get("project"), a.get("state")) == ("cursor", "shop", "Working"), a)
    r = send("preToolUse", tool_name="Shell", tool_input={"command": "npm test", "working_directory": "D:\\x"}); ok("cursor: never answers for it", r[:2] == (0, "{}"), r); ok("cursor: what it is doing", who("cur-1")["doing"] == "Running npm test", who("cur-1")); print(f"   one hook took {run.took*1000:.0f} ms, PowerShell included")
    send("afterAgentResponse", text="All fixed."); send("stop", status="completed", loop_count=0); ok("cursor: done", who("cur-1")["state"] == "Done", who("cur-1"))
    # The same moment again, through the hooks it borrows from Claude Code.
    hook("claude", {**base, "hook_event_name": "Stop", "status": "completed"}); ok("cursor: borrowed Claude hooks do not add a second one", len([a for a in state()["agents"] if a["id"] == "cur-1"]) == 1 and who("cur-1")["agent"] == "cursor")

def antigravity():
    f = P(".gemini", "config", "hooks.json"); c = around("antigravity", f, {"lint": {"Stop": [{"type": "command", "command": "lint.cmd"}]}})["finishbell"]
    base = {"cwd": "D:\\x\\atlas", "conversationId": "ag-1", "rootConversationId": "ag-1", "workspacePaths": ["D:\\x\\atlas"], "modelName": "gemini-3.6-flash", "transcriptPath": "x"}
    def send(e, **k): h = c[e][0]; return run("cmd", h["hooks"][0] if "hooks" in h else h, {**base, "hookEventName": e, **k})
    r = send("PreInvocation", invocationNum=0, lastUserInput="Fix the test"); ok("antigravity: goes through", r[:2] == (0, "{}"), r); ok("antigravity: thinking", who("ag-1").get("doing") == "Thinking" and who("ag-1")["project"] == "atlas", who("ag-1"))
    r = send("PreToolUse", toolCall={"id": "t", "name": "run_command", "args": {"CommandLine": "npm test"}}, stepIdx=1); ok("antigravity: its own check of tools stays on", r[:2] == (0, ""), r); ok("antigravity: what it is doing", who("ag-1")["doing"] == "Running npm test", who("ag-1"))
    send("PreToolUse", rootConversationId="ag-1", conversationId="ag-sub", toolCall={"id": "t", "name": "edit_file", "args": {"Path": "D:\\x\\atlas\\a.ts"}}); ok("antigravity: a helper counts as its parent", not who("ag-sub") and who("ag-1")["doing"] == "Editing a.ts", state()["agents"])
    send("PreToolUse", toolCall={"id": "t", "name": "ask_question", "args": {}}); ok("antigravity: a question means waiting", who("ag-1")["state"] == "Waiting")
    r = send("Stop", fullyIdle=False, terminationReason="NO_TOOL_CALL", error=""); ok("antigravity: may stop", json.loads(r[1]) == {"decision": ""}, r); ok("antigravity: not done while something runs", who("ag-1")["state"] == "Working")
    send("Stop", fullyIdle=True, terminationReason="NO_TOOL_CALL", error=""); ok("antigravity: done", who("ag-1")["state"] == "Done", who("ag-1"))

def copilot():
    os.makedirs(P(".copilot"), exist_ok=True); c = around("copilot", P(".copilot", "hooks", "finishbell.json"), None)["hooks"]
    send = lambda e, **k: run("exec", c[e][0], {"sessionId": "cop-1", "timestamp": 1, "cwd": "D:\\x\\api", **k})
    r = send("userPromptSubmitted", prompt="Add a test"); ok("copilot: silent", r[:2] == (0, ""), r); send("preToolUse", toolName="edit", toolArgs={"path": "D:\\x\\api\\main.go"}); ok("copilot: what it is doing", who("cop-1").get("doing") == "Editing main.go", who("cop-1"))
    send("notification", hook_event_name="Notification", notification_type="permission_prompt", message="Copilot wants to run: rm -r build"); ok("copilot: waiting for you", who("cop-1")["state"] == "Waiting", who("cop-1"))
    send("postToolUse", toolName="powershell", toolArgs='{"command":"x"}'); ok("copilot: answered there, carries on", who("cop-1")["state"] == "Working"); send("errorOccurred", error={"message": "rate limited", "name": "E"}, recoverable=True); ok("copilot: a passing error is not a failure", who("cop-1")["state"] == "Working")
    send("agentStop", stopReason="end_turn"); ok("copilot: done", who("cop-1")["state"] == "Done"); send("sessionEnd", reason="complete"); ok("copilot: gone after it ends", not who("cop-1"))

def gemini():
    c = around("gemini", P(".gemini", "settings.json"), {"theme": "GitHub", "hooks": {"BeforeTool": [{"matcher": "write_.*", "hooks": [{"type": "command", "command": "guard.ps1"}]}]}})["hooks"]; H = lambda e: next(h for g in c[e] for h in g["hooks"] if "finishbell" in h["command"])
    send = lambda e, **k: run("ps", H(e), {"session_id": "gem-1", "transcript_path": "x", "cwd": "D:\\x\\docs", "hook_event_name": e, "timestamp": "t", **k})
    r = send("BeforeAgent", prompt="Write the intro"); ok("gemini: silent", r[:2] == (0, ""), r); send("BeforeTool", tool_name="replace", tool_input={"file_path": "D:\\x\\docs\\a.md"}); ok("gemini: what it is doing", who("gem-1").get("doing") == "Editing a.md", who("gem-1"))
    send("Notification", notification_type="ToolPermission", message="Allow edit?"); ok("gemini: waiting for you", who("gem-1")["state"] == "Waiting"); send("AfterAgent", prompt="x", prompt_response="Done.\nMore"); ok("gemini: done", who("gem-1")["state"] == "Done"); ok("gemini: timeout is in milliseconds", H("AfterAgent")["timeout"] >= 1000)

def qwen():
    c = around("qwen", P(".qwen", "settings.json"), {"model": {"name": "q"}})["hooks"]; send = lambda e, **k: run("exec", c[e][0]["hooks"][0], {"session_id": "qw-1", "transcript_path": "x", "cwd": "D:\\x\\ml", "hook_event_name": e, "timestamp": "t", **k})
    send("UserPromptSubmit", prompt="Train it"); got = []; t = threading.Thread(target=lambda: got.append(send("PermissionRequest", permission_mode="default", tool_name="run_shell_command", tool_input={"command": "python train.py --all", "directory": "runs", "is_background": False}))); t.start()
    for _ in range(40):
        if state()["requests"]: break
        time.sleep(.1)
    ok("qwen: asks on the island", state()["requests"] == 1 and who("qw-1")["state"] == "Waiting", state()["agents"]); time.sleep(1.2); call("POST", "/v1/test", {"press": "allow"}); t.join(8); r = json.loads(got[0][1]) if got and got[0][1] else {}
    ok("qwen: allowed once, in its words", r.get("hookSpecificOutput", {}).get("decision") == {"behavior": "allow"}, got); send("Stop", stop_hook_active=False, last_assistant_message="Trained."); ok("qwen: done", who("qw-1")["state"] == "Done")

def droid():
    mine = {"Stop": [{"hooks": [{"type": "command", "command": "beep.cmd"}]}]}; put(P(".factory", "hooks.json"), json.dumps(mine)); c = around("droid", P(".factory", "settings.json"), {"model": "x"})["hooks"]; own = json.loads(rd(P(".factory", "hooks.json")))
    ok("droid: joins your own list where you have one", "Stop" not in c and len(own["Stop"]) == 2 and own["Stop"][0] == mine["Stop"][0], own); every = {**c, **own}
    send = lambda e, **k: run("cmd", next(h for g in every[e] for h in g["hooks"] if "finishbell" in h["command"]), {"session_id": "dr-1", "transcript_path": "x", "cwd": "D:\\x\\crm", "permission_mode": "off", "hook_event_name": e, **k})
    r = send("UserPromptSubmit", prompt="Refactor", has_images=False); ok("droid: silent", r[:2] == (0, ""), r); send("PreToolUse", tool_name="Execute", tool_input={"command": "npm run lint"}); ok("droid: what it is doing", who("dr-1").get("doing") == "Running npm run lint", who("dr-1"))
    send("Notification", notification_type="permission_prompt", message="Droid needs permission"); ok("droid: waiting for you", who("dr-1")["state"] == "Waiting"); send("Stop", stop_hook_active=False); ok("droid: done", who("dr-1")["state"] == "Done"); con("droid", False); ok("droid: your list is as it was", json.loads(rd(P(".factory", "hooks.json"))) == mine)

def closed():
    """With the island closed, each agent still gets a reply it accepts, and quickly."""
    ENV["FINISHBELL_HOME"] = P("nobody"); os.makedirs(P("nobody"), exist_ok=True); json.dump({"port": 9, "token": "x" * 64, "pid": 999999}, open(P("nobody", "api.json"), "w"))
    h = {"exec": os.path.join(os.path.dirname(os.path.dirname(json.loads(rd(P(".copilot", "hooks", "finishbell.json")))["hooks"]["preToolUse"][0]["exec"])), "bin", "finishbell.exe")}
    r = run("exec", {**h, "args": ["hook", "cursor"]}, {"conversation_id": "x", "hook_event_name": "preToolUse", "cursor_version": "3"}); ok("closed: Cursor is not blocked", r[:2] == (0, "{}") and run.took < 1, (r, run.took))
    r = run("exec", {**h, "args": ["hook", "antigravity", "PreToolUse"]}, {"conversationId": "x"}); ok("closed: Antigravity decides itself", r[:2] == (0, "") and run.took < 1, (r, run.took)); r = run("exec", {**h, "args": ["hook", "qwen"]}, {"session_id": "x", "hook_event_name": "PermissionRequest"}); ok("closed: Qwen asks itself", r[:2] == (0, ""), r); ENV["FINISHBELL_HOME"] = HOME

if __name__ == "__main__":
    for n in sys.argv[1:] or ["cursor", "antigravity", "copilot", "gemini", "qwen", "droid", "closed"]:
        try: globals()[n]()
        except Exception as e: ok(n, False, repr(e))
    for n in ("cursor", "antigravity", "copilot", "gemini", "qwen", "droid"): con(n, False)
    print("failed:", fails or "none")
