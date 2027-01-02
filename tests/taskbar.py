"""What a terminal is told about progress by "finishbell <command>", read from a pseudo console as Windows Terminal would read it. usage: taskbar.py"""
import ctypes, re, subprocess, sys, threading, time, os
from ctypes import wintypes as w
from mw import *; from settings import EXE
k = ctypes.WinDLL("kernel32", use_last_error=True); CLI = os.path.join(os.path.dirname(EXE), "bin", "finishbell.exe"); bad = []; T = temp()
def ok(n, v, x=""): print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True); v or bad.append(n)
class SI(ctypes.Structure): _fields_ = [("cb", w.DWORD), ("a", w.LPWSTR * 3), ("n", w.DWORD * 8), ("s", w.WORD * 2), ("r", ctypes.c_void_p), ("h", w.HANDLE * 3), ("list", ctypes.c_void_p)]
class PI(ctypes.Structure): _fields_ = [("p", w.HANDLE), ("t", w.HANDLE), ("pid", w.DWORD), ("tid", w.DWORD)]
def pty(cmd, env):
    """Runs a command line in a terminal of its own that nobody sees, and gives back everything that terminal was sent."""
    r1, w1, r2, w2 = (w.HANDLE() for _ in range(4)); k.CreatePipe(ctypes.byref(r1), ctypes.byref(w1), None, 0); k.CreatePipe(ctypes.byref(r2), ctypes.byref(w2), None, 0); con = ctypes.c_void_p(); assert k.CreatePseudoConsole(w.DWORD(120 | 30 << 16), r1, w2, 0, ctypes.byref(con)) == 0
    size = ctypes.c_size_t(); k.InitializeProcThreadAttributeList(None, 1, 0, ctypes.byref(size)); al = ctypes.create_string_buffer(size.value); k.InitializeProcThreadAttributeList(al, 1, 0, ctypes.byref(size)); k.UpdateProcThreadAttribute(al, 0, ctypes.c_size_t(0x20016), con, ctypes.c_size_t(8), None, None)
    si = SI(); si.cb = ctypes.sizeof(SI); si.list = ctypes.cast(al, ctypes.c_void_p).value; si.n[7] = 0x100; pi = PI(); e = ctypes.create_unicode_buffer("".join(f"{a}={b}\0" for a, b in env.items()) + "\0"); assert k.CreateProcessW(None, ctypes.create_unicode_buffer(cmd), None, None, False, 0x80400, e, T, ctypes.byref(si), ctypes.byref(pi)), ctypes.get_last_error()
    out = []
    def read():
        b = ctypes.create_string_buffer(65536); n = w.DWORD()
        while k.ReadFile(r2, b, 65536, ctypes.byref(n), None) and n.value: out.append(b.raw[:n.value])
    t = threading.Thread(target=read, daemon=True); t.start(); k.WaitForSingleObject(pi.p, 40000); time.sleep(.5); code = w.DWORD(); k.GetExitCodeProcess(pi.p, ctypes.byref(code)); k.ClosePseudoConsole(con); t.join(3); return code.value, b"".join(out).decode("utf-8", "replace")
open(os.path.join(T, "w.py"), "w").write("import time,sys\nfor i in range(1, 11): print('frame %d/10' % i, flush=True); time.sleep(.8)\nsys.exit(int(sys.argv[1]))")
env = {**os.environ, "FINISHBELL_HOME": HOME, "WT_SESSION": "x"}; codes = lambda s: re.findall(r"\x1b\]9;4;(\d);(\d+)(?:\x07|\x1b\\)", s)
c, s = pty(f'"{CLI}" run --title Taskbar "{sys.executable}" w.py 0', env); l = codes(s); ok("progress for the taskbar", len(l) > 3 and l[0][0] == "1" and [int(x[1]) for x in l[:-1]] == sorted(int(x[1]) for x in l[:-1]), l or s[-400:]); ok("taken back at the end", l and l[-1][0] == "0", l); ok("the command is untouched", c == 0 and "frame 10/10" in s, c)
c, s = pty(f'"{CLI}" run "{sys.executable}" w.py 3', env); l = codes(s); ok("also when it fails", c == 3 and l and l[-1][0] == "0", (c, l)); e = dict(env); e.pop("WT_SESSION"); ok("other terminals are told nothing", not codes(pty(f'"{CLI}" run "{sys.executable}" w.py 0', e)[1]))
[call("DELETE", "/v1/activities/" + a["id"]) for a in call("GET", "/v1/activities") if a["id"].startswith("run-")]; print("all good" if not bad else f"{len(bad)} BAD: {bad}"); sys.exit(bool(bad))
