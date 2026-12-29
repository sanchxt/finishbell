"""Runs a real terminal program in its own console, reads what it shows, and types into it."""
import ctypes, subprocess, time, os
from ctypes import wintypes as w
k = ctypes.windll.kernel32
class COORD(ctypes.Structure): _fields_ = [("X", ctypes.c_short), ("Y", ctypes.c_short)]
class INFO(ctypes.Structure): _fields_ = [("size", COORD), ("cur", COORD), ("attr", w.WORD), ("win", ctypes.c_short*4), ("max", COORD)]
class KEY(ctypes.Structure): _fields_ = [("down", w.BOOL), ("rep", w.WORD), ("vk", w.WORD), ("scan", w.WORD), ("ch", w.WCHAR), ("ctrl", w.DWORD)]
class REC(ctypes.Structure): _fields_ = [("type", w.WORD), ("pad", w.WORD), ("key", KEY)]
k.CreateFileW.restype = w.HANDLE; k.CreateFileW.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD, ctypes.c_void_p, w.DWORD, w.DWORD, w.HANDLE]
k.ReadConsoleOutputCharacterW.argtypes = [w.HANDLE, w.LPWSTR, w.DWORD, COORD, ctypes.POINTER(w.DWORD)]
k.GetConsoleScreenBufferInfo.argtypes = [w.HANDLE, ctypes.POINTER(INFO)]; k.WriteConsoleInputW.argtypes = [w.HANDLE, ctypes.c_void_p, w.DWORD, ctypes.POINTER(w.DWORD)]; k.CloseHandle.argtypes = [w.HANDLE]
VK = {"\r": 13, "\x1b": 27, "\t": 9, "\b": 8}
class Con:
    def __init__(s, line, cwd, env, show=0, cols=110, lines=44):
        si = subprocess.STARTUPINFO(); si.dwFlags = 1; si.wShowWindow = show
        s.p = subprocess.Popen(f'cmd /d /c "mode con: cols={cols} lines={lines} & {line}"', cwd=cwd, env=env, creationflags=subprocess.CREATE_NEW_CONSOLE, startupinfo=si); time.sleep(.6)
        s.attach()
    def attach(s): k.FreeConsole(); return k.AttachConsole(s.p.pid)
    def _open(s, n): return k.CreateFileW(n, 0xC0000000, 3, None, 3, 0, None)
    def text(s):
        s.attach(); h = s._open("CONOUT$"); i = INFO(); k.GetConsoleScreenBufferInfo(h, i); out = []; b = ctypes.create_unicode_buffer(i.size.X + 1); n = w.DWORD()
        for y in range(i.win[1], i.win[3] + 1): b.value = ""; k.ReadConsoleOutputCharacterW(h, b, i.size.X, COORD(0, y), n); out.append(b[:n.value].rstrip())
        k.CloseHandle(h); return "\n".join(out).strip("\n")
    def type(s, t, gap=.02):
        s.attach(); h = s._open("CONIN$")
        for c in t:
            for d in (1, 0): r = REC(1, 0, KEY(d, 1, VK.get(c, 0), 0, c, 0)); k.WriteConsoleInputW(h, ctypes.byref(r), 1, w.DWORD())
            time.sleep(gap)
        k.CloseHandle(h)
    def key(s, vk):
        s.attach(); h = s._open("CONIN$")
        for d in (1, 0): r = REC(1, 0, KEY(d, 1, vk, 0, "\0", 0)); k.WriteConsoleInputW(h, ctypes.byref(r), 1, w.DWORD())
        k.CloseHandle(h)
    def wait(s, needle, t=20):
        e = time.time() + t; needles = [needle] if isinstance(needle, str) else needle
        while time.time() < e:
            x = s.text()
            if any(n in x for n in needles): return x
            time.sleep(.15)
        return None
    def close(s): k.FreeConsole(); subprocess.run(["taskkill", "/T", "/F", "/PID", str(s.p.pid)], capture_output=True)
