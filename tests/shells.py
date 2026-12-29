"""Types into real PowerShell and Git Bash windows that load the profile script, and checks what the island was told. usage: shells.py ps|bash"""
import sys
from mw import *
from console import Con, KEY, REC, k, w
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); OUT = os.path.join(ROOT, r"src\Finishbell\bin\Debug\net10.0-windows10.0.22621.0\win-x64"); T = os.path.join(ROOT, ".scratch", "shells"); os.makedirs(T, exist_ok=True)
ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x)
which = sys.argv[1]; env = {**{a: b for a, b in os.environ.items() if not a.startswith("MSYS")}, "FINISHBELL_HOME": HOME}
open(os.path.join(T, f"{which}steps.py"), "w").write("import sys,time\nn=sys.argv[1]\nfor i in range(0,101,5): print(f'\\r{n} {i}%',end='',flush=True); time.sleep(.3)\nprint()\n")
open(os.path.join(T, "bad.py"), "w").write("import time\nprint('Linking objects'); time.sleep(4)\nprint('main.cpp:12: error: missing semicolon'); print('2 errors'); raise SystemExit(3)\n")
if which == "ps":
    line = f'powershell -NoLogo -NoProfile -ExecutionPolicy Bypass -NoExit -Command ". \'{OUT}\\shell\\finishbell.ps1\'"'; tag, prompt = "ps", "PS "
else:
    rc = os.path.join(T, "rc"); open(rc, "w", newline="\n").write(f'PS1="ready> "\n. "{OUT}/shell/finishbell.bash"\n'.replace("\\", "/")); line = f'"C:\\Program Files\\Git\\bin\\bash.exe" --noprofile --rcfile "{rc}" -i'.replace(rc, rc.replace("\\", "/")); tag, prompt = "sh", "ready>"
k.SetConsoleCtrlHandler(None, False)  # programs started in the background inherit "ignore Ctrl+C"; real windows do not have it
c = Con(line, T, env); assert c.wait(prompt, 25), c.text(); time.sleep(1)
mine = "?"  # both shells may be tested at once, so only this one's jobs count
all_ = lambda: [a for a in call("GET", "/v1/activities") if a["id"].startswith(mine)]
jobs = lambda key: [a for a in (call("GET", "/v1/activities") if mine == "?" else all_()) if key in a["title"]]
def seen(key, t=12):
    e = time.time() + t; h = []
    while time.time() < e:
        for a in jobs(key):
            x = (a["state"], a["progress"] and round(a["progress"], 2), a["detail"])
            if not h or h[-1] != x: h.append(x)
        if h and h[-1][0] != "running": break
        time.sleep(.15)
    return h
def ctrl_c():
    c.attach(); k.SetConsoleCtrlHandler(None, True); k.GenerateConsoleCtrlEvent(0, 0); time.sleep(.3)  # what the console does for a real Ctrl+C
c.type(f"python {which}steps.py {tag}Build\r"); h = seen(f"{which}steps.py"); mine = next((a["id"].rsplit("-", 1)[0] + "-" for a in jobs(f"{which}steps.py")), "none"); ok("long command shows, with progress, then done", h and h[-1][0] == "done" and any(x[1] and 0 < x[1] < 1 for x in h), h)
c.type("python -c \"print(1)\"\r"); time.sleep(3); ok("short command stays out", not [a for a in all_() if a["title"] == "python"], all_())
c.type("python bad.py\r"); h = seen("bad.py"); ok("failure says why", h and h[-1][0] == "failed" and "missing semicolon" in h[-1][2], h)
c.type("echo \"code=$LASTEXITCODE ok=$?\"\r" if which == "ps" else "echo \"code=$?\"\r"); ok("exit code still there afterwards", c.wait("code=3", 5), c.text())
if which == "ps":
    c.type("python bad.py\r"); c.wait("2 errors", 8); time.sleep(1); c.type("\"was=$?\"\r"); ok("$? still there afterwards", c.wait("was=False", 5), c.text())
c.type("python -c \"import time; [time.sleep(.2) for _ in range(100)]\"\r"); time.sleep(4); up = [a for a in all_() if a["title"].startswith("python") and a["state"] == "running"]; ctrl_c(); time.sleep(1.5)
left = [a for a in all_() if up and a["id"] == up[0]["id"]]; ok("stopped by you: it just goes", up and not left, (up, left, c.text()[-300:]))
c.type("python\r"); time.sleep(4); ok("something you use, not wait for, stays out", not [a for a in all_() if a["state"] == "running" and a["title"].startswith("python")]); c.type("exit()\r"); time.sleep(.8)
c.type("cd ..; ping -n 5 127.0.0.1\r" if which == "ps" else "cd .. && ping -n 5 127.0.0.1\r"); ok("named after the real command", seen("ping", 9), c.text()[-400:])
hp = subprocess.run("powershell -NoProfile -c \"(Get-CimInstance Win32_Process -Filter \\\"Name='finishbell.exe'\\\" | ? CommandLine -match ' shell ').Count\"", capture_output=True, text=True).stdout.strip()
c.type("exit\r"); time.sleep(1.5); ok("window closes and the helper with it", c.p.poll() is not None or not c.text().strip(), c.text()[-200:]); print("helpers while open:", hp); c.close()
