"""The real Codex against the stand-in model. usage: real_codex.py allow|deny|key"""
import sys
from agents import *
mode=sys.argv[1]; args=sys.argv[2] if len(sys.argv)>2 else "--no-daemon --dangerously-bypass-hook-trust"
call("POST","/v1/connect",{"what":"codex","on":True}); m=mock(); wd=work("api-server"); c=codex(wd,args=args); ran=lambda: os.path.exists(os.path.join(wd,"ran.txt"))
tail=lambda n=16: print("\n".join("   | "+l for l in [l for l in c.text().splitlines() if l.strip()][-n:]))
try:
    c.wait(["›"],15); time.sleep(1.5)
    if mode=="look": tail(30)
    c.type("please make the marker file"); time.sleep(.3); c.type("\r"); t=time.time()
    r=until(lambda: [h for h in state()["hits"] if "allow" in h["id"] or "deny" in h["id"]],8); print("island asked after",round(time.time()-t,2),r and [h["id"] for h in r])
    time.sleep(1.2); print("terminal while the island asks:"); tail(12); shot(f".scratch/codex_{mode}.png")
    if r and mode in("allow","deny"): press(mode)
    if mode=="key": c.type("y")
    g=time.time(); until(lambda: state()["requests"]==0,4); print("card gone after",round(time.time()-g,2)); time.sleep(2.5); print("ran:",ran()); print("terminal after",mode); tail(10)
finally: c.close(); m.kill()
