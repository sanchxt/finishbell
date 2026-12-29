"""The real Claude Code against the stand-in model. usage: real_claude.py allow|deny|key|esc|question|typed|hotkey"""
import sys
from agents import *
mode=sys.argv[1]
call("POST","/v1/connect",{"what":"claude","on":True}); m=mock(); d=work(); c=claude(d); ran=lambda: os.path.exists(os.path.join(d,"ran.txt"))
tail=lambda n=14: print("\n".join("   | "+l for l in c.text().splitlines()[-n:] if l.strip()))
try:
    c.wait(["shift+tab","shortcuts"],15); time.sleep(.5)
    c.type(("ZQUESTION" if mode in("question","typed") else "please make the marker file")+"\r"); t=time.time()
    r=until(lambda: [h for h in state()["hits"] if "allow" in h["id"] or "deny" in h["id"] or h["id"].startswith("opt")],8); print("island asked after",round(time.time()-t,2),r and [h["id"] for h in r])
    time.sleep(1.2); shot(".scratch/claude_ask.png"); shot(f".scratch/claude_{mode}.png")
    if mode=="allow": press("allow")
    if mode=="deny": press("deny")
    if mode=="key": c.type("1")
    if mode=="esc": c.type("\x1b")
    if mode=="question": press("opt0:1")
    if mode=="typed": T=lambda **k: call("POST","/v1/test",k); T(press="type"); time.sleep(1); T(typed="Dark green, für das Logo"); time.sleep(3); print("Claude shows it:", "Dark green, für das Logo" in c.text())
    if mode=="hotkey": 
        for up in (0,2): [u.keybd_event(k,0,up,0) for k in ((0x11,0x12,0x59) if up==0 else (0x59,0x12,0x11))]
    g=time.time(); until(lambda: state()["requests"]==0,3); print("card gone after",round(time.time()-g,2)); time.sleep(1.6); print("ran:",ran()); print("terminal after",mode); tail(8); s=state(); print({k:s[k] for k in s if k not in("hits","monitor")})
finally: c.close(); m.kill()
