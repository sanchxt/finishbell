"""Stop, "finishbell attach" and the progress code terminals know, with real programs in hidden consoles of their own. Needs ffmpeg."""
import os, subprocess, sys, tempfile, threading, time
from mw import *
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); M = os.path.join(ROOT, r"src\Finishbell\bin\Debug\net10.0-windows10.0.22621.0\win-x64\bin\finishbell.exe")
import ctypes; ctypes.windll.kernel32.SetConsoleCtrlHandler(None, False)  # programs started in the background inherit "ignore Ctrl+C"; real windows do not have it
T = temp(); py = sys.executable; bad = []; lock = threading.Lock()
env = {**os.environ, "FINISHBELL_HOME": HOME}
def w(n, t): p = os.path.join(T, n); open(p, "w").write(t); return p
def ok(name, yes, more=""):
    with lock: print("ok  " if yes else "BAD ", name, more if not yes else "", flush=True); yes or bad.append(name)
def start(line, **k):
    si = subprocess.STARTUPINFO(); si.dwFlags = 1; si.wShowWindow = 0
    return subprocess.Popen(line, creationflags=subprocess.CREATE_NEW_CONSOLE, startupinfo=si, env=env, **k)
def find(title): return next((a for a in call("GET", "/v1/activities") if title in a["title"]), None)
def until(f, secs=20):
    end = time.time() + secs
    while time.time() < end:
        v = f()
        if v: return v
        time.sleep(.15)
def stop(a): call("POST", f"/v1/activities/{a['id']}/stop")
long = "-f lavfi -i testsrc2=s=640x360:r=30:d=36000 -c:v libx264 -preset ultrafast -f null -"

def stops_ffmpeg():
    p = start(f'"{M}" run --title StopMe ffmpeg -hide_banner {long}'); a = until(lambda: find("StopMe")); ok("ffmpeg can be stopped", a and a["canStop"], a); time.sleep(1)
    t = time.time(); stop(a); p.wait(15); ok("ffmpeg stopped as with Ctrl+C", time.time() - t < 4, time.time() - t); ok("a stopped job goes without a word", until(lambda: not find("StopMe"), 4))
def stops_stubborn():
    f = w("stubborn.py", "import signal,time,subprocess,sys\nsignal.signal(signal.SIGINT, signal.SIG_IGN)\nc=subprocess.Popen([sys.executable,'-c','import signal,time;signal.signal(signal.SIGINT,signal.SIG_IGN);time.sleep(99)'])\nopen(sys.argv[1],'w').write(str(c.pid))\ntime.sleep(99)\n"); mark = os.path.join(T, "child.txt")
    p = start(f'"{M}" run --title Stubborn "{py}" "{f}" "{mark}"'); a = until(lambda: find("Stubborn")); until(lambda: os.path.exists(mark) and open(mark).read()); t = time.time(); stop(a); p.wait(25); d = time.time() - t
    ok("one that ignores it is ended after 8 s", 7 < d < 14, d); child = open(mark).read(); ok("with what it had started", child not in subprocess.run(["tasklist", "/FI", f"PID eq {child}", "/FO", "CSV", "/NH"], capture_output=True, text=True).stdout)
def stops_piped():
    p = start(f'"{M}" run --title Piped "{py}" -u -c "import time; [print(i, flush=True) or time.sleep(.2) for i in range(500)]"', stdout=subprocess.PIPE); threading.Thread(target=p.stdout.read, daemon=True).start(); a = until(lambda: find("Piped")); time.sleep(.5); t = time.time(); stop(a); p.wait(20); ok("a piped command stops too", time.time() - t < 5, time.time() - t)
def stops_in_shell():
    s = os.path.join(ROOT, "addons", "shell", "finishbell.ps1"); s = os.path.join(os.path.dirname(os.path.dirname(M)), "shell", "finishbell.ps1"); mark = os.path.join(T, "after.txt")
    p = start(f'powershell -NoProfile -NoExit -ExecutionPolicy Bypass -Command ". \'{s}\'"', stdin=None)
    import ctypes.wintypes as wt; k = ctypes.windll.kernel32   # types into that hidden console only
    line = f"{py} -c \"import time; time.sleep(90)\" # ShellStop"; time.sleep(3); helper = w("type.py", """import ctypes,sys,time
from ctypes import wintypes as wt
k=ctypes.windll.kernel32; k.FreeConsole(); assert k.AttachConsole(int(sys.argv[1])); k.CreateFileW.restype=ctypes.c_void_p; h=ctypes.c_void_p(k.CreateFileW("CONIN$",0xC0000000,3,None,3,0,None))
class K(ctypes.Structure): _fields_=[("d",wt.BOOL),("r",wt.WORD),("v",wt.WORD),("s",wt.WORD),("c",wt.WCHAR),("m",wt.DWORD)]
class R(ctypes.Structure): _fields_=[("t",wt.WORD),("k",K)]
n=wt.DWORD()
for c in open(sys.argv[2]).read()+"\\r":
    for d in (1,0): r=R(1,K(d,1,13 if c=="\\r" else 0,0,c,0)); k.WriteConsoleInputW(h,ctypes.byref(r),1,ctypes.byref(n))
""")
    def typ(t, n): f = w(f"line{n}.txt", t); subprocess.run([py, helper, str(p.pid), f], creationflags=subprocess.CREATE_NO_WINDOW)
    typ(f"& '{py}' -c 'import time; time.sleep(90)'", 1); a = until(lambda: find("python"), 25); ok("a command typed in PowerShell can be stopped", a and a["canStop"], a)
    if a:
        t = time.time(); stop(a); ok("it goes", until(lambda: not any(x["id"] == a["id"] for x in call("GET", "/v1/activities")), 12)); typ(f"'alive' > '{mark}'", 2); ok("and the shell itself lives on", until(lambda: os.path.exists(mark), 8))
    subprocess.run(["taskkill", "/T", "/F", "/PID", str(p.pid)], capture_output=True)
def attach(p, *more): r = subprocess.run([M, "attach", str(p.pid), *more], capture_output=True, text=True, env=env, timeout=20, creationflags=subprocess.CREATE_NO_WINDOW); return r
def attaches():
    out = os.path.join(T, "late.mp4"); p = start(f'ffmpeg -y -hide_banner -re -f lavfi -i testsrc2=s=320x180:r=30:d=14 -t 14 "{out}"'); time.sleep(3); r = attach(p); ok("attach says so and returns", r.returncode == 0 and "Following" in r.stdout, (r.stdout, r.stderr))
    a = until(lambda: find("late.mp4"), 8); ok("it is there", a, a); ok("done when it ends", until(lambda: (find("late.mp4") or {}).get("state") == "done", 25), find("late.mp4"))
def attach_progress():
    f = w("slow_pct.py", "import time\nfor i in range(0,101,10): print(f'\\rCompiling {i}%', end='', flush=True); time.sleep(.9)\n"); p = start(f'"{py}" "{f}"'); time.sleep(1.5); attach(p, "--title", "AttachPct"); seen = set()
    while p.poll() is None: a = find("AttachPct"); a and seen.add(a["progress"]); time.sleep(.2)
    ok("progress is read from its console", len([x for x in seen if x]) >= 4, seen); ok("done at the end", until(lambda: (find("AttachPct") or {}).get("state") == "done", 5))
def attach_fails():
    f = w("late_fail.py", "import time\nprint('Linking', flush=True); time.sleep(5)\nraise SystemExit('error: undefined symbol main')\n"); p = start(f'"{py}" "{f}"'); time.sleep(1); attach(p, "--title", "AttachBad"); p.wait(); a = until(lambda: (x := find("AttachBad")) and x["state"] == "failed" and x, 5); ok("a failure says why", a and "undefined symbol" in a["detail"], find("AttachBad"))
def attach_nothing(): r = subprocess.run([M, "attach", "no-such-program"], capture_output=True, text=True, env=env); ok("nothing to attach to", r.returncode == 1 and "Nothing called" in r.stderr, r.stderr)
def code():
    f = w("osc.py", "import sys,time\ndef s(t): sys.stdout.write(t); sys.stdout.flush()\nfor i in range(0,101,20):\n  s(f'\\x1b]9;4;1;{i}\\x07'); s('Step 3 of 9\\n'); time.sleep(.5)\n  s('\\x1b]9;4;1;'); time.sleep(.1); s(f'{i}\\x1b\\\\')\ns('\\x1b]9;4;3;0\\x07'); time.sleep(1); s('\\x1b]9;4;0;0\\x07')\n")
    p = start(f'"{M}" run --title Osc "{py}" "{f}"', stdout=subprocess.PIPE); threading.Thread(target=p.stdout.read, daemon=True).start(); seen = []
    while p.poll() is None: a = find("Osc"); a and a["progress"] is not None and seen.append(round(a["progress"], 2)); time.sleep(.1)
    ok("the terminal's own progress code wins over text", {.2, .4, .6, .8} <= set(seen), sorted(set(seen)))
def robocopy():
    a, b = os.path.join(T, "ra"), os.path.join(T, "rb"); os.makedirs(a); open(a + "/x.txt", "w").write("x"); p = start(f'"{M}" run --title Robo robocopy "{a}" "{b}"'); p.wait(20); ok("robocopy's 1 means it copied", until(lambda: (find("Robo") or {}).get("state") == "done", 4) and p.returncode == 1, find("Robo"))
if __name__ == "__main__":
    for a in call("GET", "/v1/activities"): call("DELETE", "/v1/activities/" + a["id"])
    def safe(f):
        try: f()
        except Exception as e: ok(f.__name__, False, repr(e))
    th = [threading.Thread(target=safe, args=(f,)) for f in (stops_ffmpeg, stops_stubborn, stops_piped, stops_in_shell, attaches, attach_progress, attach_fails, attach_nothing, code, robocopy)]; [t.start() for t in th]; [t.join(60) for t in th]
    print("all good" if not bad else f"{len(bad)} BAD: {bad}"); sys.exit(bool(bad))
