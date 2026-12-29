"""Requests nobody answers, requests the island must not answer, and stray clicks."""
import sys
from agents import *
import threading
# timeout: unanswered for the set time -> no opinion, session shows as waiting; and hidden/too long/plan pass straight through
old=call("GET","/v1/settings"); call("POST","/v1/settings",{"waitSeconds":4})
E=lambda **k:{"session_id":"t8","hook_event_name":"PermissionRequest","cwd":"D:\\x\\t8","tool_name":"Bash","tool_input":{"command":"npm run build"},**k}
def T(n,ev,agent="claude"): 
    t=time.time(); r=hook(agent,ev); print(f"{n}: {round(time.time()-t,2)}s ->",r, [a["state"] for a in state()["agents"] if a["id"]=="t8"])
T("unanswered",E()); T("plan",E(tool_name="ExitPlanMode",tool_input={"plan":"x"})); T("very long",E(tool_input={"command":"x"*30000})); T("codex question",E(tool_name="AskUserQuestion",tool_input={"questions":[]}),"codex")
call("POST","/v1/settings",{"waitSeconds":old.get("waitSeconds",60)})
# stray click: a click landing right as the card appears must do nothing; hidden character shown; long command must be read
out={}
def bg(n,ev): out[n]=hook("claude",ev)
th=threading.Thread(target=bg,args=("early",E())); th.start(); s=state(); move(*to_screen(415,214,s)); 
t=time.time()
while time.time()-t<.55: click(); time.sleep(.03)
print("clicks in first half second approved:", "early" in out); shot(".scratch/early.png"); until(lambda:[h for h in state()["hits"] if h["id"]=="allow"],3); press("allow"); th.join(5); print("then a real click:",out["early"]["hookSpecificOutput"]["decision"])
long="\n".join(f"echo step {i}" for i in range(40))+"\nrm -rf ./build"
th=threading.Thread(target=bg,args=("long",E(tool_input={"command":long,"description":"Clean\u202e build"}))); th.start(); time.sleep(1.6); shot(".scratch/long1.png"); hs=[h["id"] for h in state()["hits"]]; print("long: hits",hs)
pr=state()["pill"]; move(*to_screen(pr[0]+pr[2]/2,pr[1]+120)); 
for i in range(30): u.mouse_event(0x800,0,0,-120&0xffffffff,0); time.sleep(.02)
time.sleep(1.2); shot(".scratch/long2.png"); print("after reading",[h["id"] for h in state()["hits"]]); press("deny"); th.join(5); print(out["long"]["hookSpecificOutput"]["decision"]["behavior"])
sheet([".scratch/long1.png",".scratch/long2.png"],".scratch/long.png")
