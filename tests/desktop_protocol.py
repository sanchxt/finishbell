"""Desktop apps drive Claude Code over stream-json and answer permission prompts themselves. Same protocol here, with the stand-in model."""
import threading, queue
from agents import *
def run(mode):
    d = work("mobile-app"); key = "sk-ant-local-stand-in-not-a-real-key-000"
    json.dump({"hasCompletedOnboarding": True, "customApiKeyResponses": {"approved": [key[-20:]], "rejected": []}, "projects": {d.replace("\\", "/"): {"hasTrustDialogAccepted": True}}}, open(os.path.join(S, "claude", ".claude.json"), "w"))
    env = clean(ANTHROPIC_BASE_URL=f"http://127.0.0.1:{PORT}", ANTHROPIC_API_KEY=key, CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC="1", DISABLE_AUTOUPDATER="1", CLAUDE_CODE_ENTRYPOINT="claude-desktop")
    p = subprocess.Popen("claude -p --verbose --input-format stream-json --output-format stream-json --permission-mode default --permission-prompt-tool stdio", cwd=d, env=env, stdin=-1, stdout=-1, stderr=-1, shell=True)
    q = []; threading.Thread(target=lambda: [q.append(json.loads(l)) for l in p.stdout if l.strip().startswith(b"{")], daemon=True).start()
    def send(o): p.stdin.write((json.dumps(o) + "\n").encode()); p.stdin.flush()
    send({"type": "control_request", "request_id": "init", "request": {"subtype": "initialize", "hooks": {}}})
    send({"type": "user", "message": {"role": "user", "content": "please make the marker file"}, "parent_tool_use_id": None, "session_id": ""})
    can = lambda: next((x for x in q if x.get("type") == "control_request" and x["request"].get("subtype") == "can_use_tool"), None)
    got = until(asking, 15); app = until(can, 3); time.sleep(1.2)
    print(f"{mode}: island asked {bool(got)}, app asked too {bool(app)}, seen as desktop:", [s["desktop"] for s in state().get("agents", [])][:1] if "agents" in state() else "?")
    if mode == "island allows": press("allow")
    if mode == "app denies": send({"type": "control_response", "response": {"subtype": "success", "request_id": app["request_id"], "response": {"behavior": "deny", "message": "no"}}})
    gone = until(lambda: state()["requests"] == 0, 4); time.sleep(1.5)
    print("   card gone", bool(gone), "| ran", os.path.exists(os.path.join(d, "ran.txt")), "| app told its prompt is void", any(x.get("type") == "control_cancel_request" for x in q), "| finished", any(x.get("type") == "result" for x in q))
    subprocess.run(["taskkill", "/T", "/F", "/PID", str(p.pid)], capture_output=True)
call("POST", "/v1/connect", {"what": "claude", "on": True}); m = mock()
try: [run(x) for x in ("island allows", "app denies")]
finally: m.kill()
