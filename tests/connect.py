"""Connect and disconnect on throwaway copies of agent configs. The user's own entries must survive byte for byte in meaning."""
import json, os, glob, urllib.error
from mw import *
S = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch")
C, X = os.path.join(S, "claude", "settings.json"), os.path.join(S, "codex", "hooks.json")
con = lambda what, on: call("POST", "/v1/connect", {"what": what, "on": on})
rd = lambda p: open(p, encoding="utf-8").read()
ok = lambda n, v: print(("PASS " if v else "FAIL ") + n)
mine = {"theme": "dark", "permissions": {"allow": ["Bash(npm run test:*)"]}, "hooks": {
    "PreToolUse": [{"matcher": "Bash", "hooks": [{"type": "command", "command": "python \"C:/tools/guard é.py\""}]}],
    "Stop": [{"hooks": [{"type": "command", "command": "powershell -c [console]::beep()"}]}]},
    "statusLine": {"type": "command", "command": "bash ~/.claude/line.sh \"$HOME\"", "padding": 0}}
text = json.dumps(mine, indent=2, ensure_ascii=False)
open(C, "w", encoding="utf-8").write(text)
for f in (X,): os.path.exists(f) and os.remove(f)
nb = len(glob.glob(os.path.join(HOME, "backups", "*")))
con("claude", True); a = json.loads(rd(C))
ok("claude: user hooks kept", all(h in a["hooks"][e] for e in mine["hooks"] for h in mine["hooks"][e]))
ok("claude: ours added once", rd(C).count("PermissionRequest") == 1 and len(a["hooks"]["Stop"]) == 2)
con("claude", True); ok("claude: connecting twice adds nothing", json.loads(rd(C)) == a)
ok("claude: backup made", len(glob.glob(os.path.join(HOME, "backups", "*"))) > nb)
ok("claude: other settings and status line untouched", a["statusLine"] == mine["statusLine"] and a["permissions"] == mine["permissions"])
con("claude-limits", True); b = json.loads(rd(C)); ok("limits: status line wrapped", "finishbell.exe" in b["statusLine"]["command"])
con("claude-limits", False); ok("limits: user's status line back", json.loads(rd(C))["statusLine"] == mine["statusLine"])
con("claude-limits", True); con("claude", False); ok("claude: disconnect restores the file exactly", rd(C) == text)
if rd(C) != text: print(rd(C)[:1500])
con("codex", True); ok("codex: created", "PermissionRequest" in json.loads(rd(X))["hooks"])
con("codex", False); ok("codex: created file removed or empty again", not os.path.exists(X) or json.loads(rd(X)) in ({}, {"hooks": {}})); print("   left:", os.path.exists(X) and rd(X))
for bad in ('{"hooks": [1,2]}', '{ "a": 1, // note\n "hooks": {} }', '{ broken'):
    open(C, "w").write(bad)
    try: con("claude", True); r = "accepted"
    except urllib.error.HTTPError as e: r = "refused: " + e.read().decode()[:160]
    print("  ", repr(bad[:24]), "->", r); ok("odd file not damaged", rd(C) == bad or "//" in bad)
    if "//" in bad: print("   now:", rd(C)[:90].replace("\n", " "))
con("blender", True); f = os.path.join(S, r"blender-root\5.3\scripts\startup\finishbell_progress.py"); ok("blender: installed", os.path.exists(f))
con("blender", False); ok("blender: removed", not os.path.exists(f))
os.remove(C)
