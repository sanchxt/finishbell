from mw import *
S="../.scratch/"
def title():
    b=ctypes.create_unicode_buffer(300); r=[]
    @ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    def f(h,_): u.GetWindowTextW(h,b,300); (r.append(b.value) if b.value.startswith(("Afternoon, Still","Blue Hour")) else None); return True
    u.EnumWindows(f,0); return r[0] if r else None
if __name__=="__main__":
    move(200,1300)
    with backdrop():
        print("start", title(), state()["primary"]); shot(S+"m0.png")
        s=state(); x,y=to_screen(310,24,s); move(x,y); time.sleep(.12); shot(S+"m1.png"); time.sleep(1); shot(S+"m2.png"); print("hover opened", state()["open"])
        press("next"); time.sleep(1.6); print("next ->", title()); shot(S+"m3.png")
        press("play"); time.sleep(.8); print("pause ->", title()); shot(S+"m4.png"); press("play"); time.sleep(.6)
        s=state(); h=next(h for h in s["hits"] if h["id"]=="scrub"); move(*to_screen(h["x"]+80,h["y"],s)); time.sleep(.2); click(); time.sleep(.8); print("seek ->", title()); shot(S+"m5.png")
        press("prev"); time.sleep(1); print("prev ->", title())
        move(200,1300); time.sleep(1); print("left: open", state()["open"]); 
        s=state(); x,y=to_screen(310,24,s); move(x,y); u.mouse_event(2,0,0,0,0); 
        for i in range(12): move(x-i*7,y); time.sleep(.012)
        shot(S+"m6.png"); u.mouse_event(4,0,0,0,0); time.sleep(.35); shot(S+"m7.png"); move(200,1300); time.sleep(.9); print("drag left (next) ->", title())
        x,y=to_screen(310,24,state()); move(x,y); u.mouse_event(0x800,0,0,120,0); time.sleep(.25); shot(S+"m8.png"); u.mouse_event(0x800,0,0,-120,0); move(200,1300)
    sheet([S+f"m{i}.png" for i in range(9)],S+"sheet.png",3)
