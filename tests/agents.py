"""Real Claude Code / Codex against the stand-in model, with throwaway config, driven through the real island."""
import json, os, subprocess, sys, time
from mw import *
from console import Con
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); S = os.path.join(ROOT, ".scratch"); PORT = 8791
def clean(**extra):
    e = {k: v for k, v in os.environ.items() if not k.upper().startswith(("CLAUDE", "ANTHROPIC", "CODEX", "OPENAI", "MSYS", "AI_AGENT"))}
    e.update(FINISHBELL_HOME=HOME, CLAUDE_CONFIG_DIR=os.path.join(S, "claude"), CODEX_HOME=os.path.join(S, "codex"), **extra); return e
def mock():
    p = subprocess.Popen([sys.executable, os.path.join(ROOT, "tests", "mockai.py"), str(PORT), os.path.join(S, "mock.log")]); time.sleep(.8); return p
def work(name="landing-page"):
    d = os.path.join(S, "work", name); os.makedirs(d, exist_ok=True); f = os.path.join(d, "ran.txt"); os.path.exists(f) and os.remove(f); return d
def claude(d, show=0):
    key = "sk-ant-local-stand-in-not-a-real-key-000"
    json.dump({"hasCompletedOnboarding": True, "theme": "dark", "customApiKeyResponses": {"approved": [key[-20:]], "rejected": []}, "projects": {d.replace("\\", "/"): {"hasTrustDialogAccepted": True, "hasCompletedProjectOnboarding": True}}}, open(os.path.join(S, "claude", ".claude.json"), "w"))
    return Con("claude --permission-mode default", d, clean(ANTHROPIC_BASE_URL=f"http://127.0.0.1:{PORT}", ANTHROPIC_API_KEY=key, CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC="1", DISABLE_AUTOUPDATER="1", DISABLE_TELEMETRY="1"), show)
def codex(d, show=0, args="--no-daemon --dangerously-bypass-hook-trust"):
    open(os.path.join(S, "codex", "config.toml"), "w").write(f'''model = "gpt-5.2-codex"
model_provider = "mock"
approval_policy = "on-request"
sandbox_mode = "workspace-write"
check_for_update_on_startup = false
[model_providers.mock]
name = "Stand-in"
base_url = "http://127.0.0.1:{PORT}/v1"
wire_api = "responses"
[projects.'{d.lower()}']
trust_level = "trusted"
[projects.'{d}']
trust_level = "trusted"
[analytics]
enabled = false
''')
    return Con("codex " + args, d, clean(), show)
def until(f, t=20):
    e = time.time() + t
    while time.time() < e:
        r = f()
        if r: return r
        time.sleep(.05)
def asking(): return [h for h in state()["hits"] if h["id"].startswith(("allow", "deny"))]
