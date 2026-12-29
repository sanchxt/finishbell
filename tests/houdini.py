"""The Houdini add-on against a stand-in for Houdini's own module, written from its documentation. It has not been run in Houdini itself."""
import os, sys, time, types; sys.path[:0] = ["addons/houdini", "tests"]
from mw import *; os.environ["FINISHBELL_HOME"] = HOME
from PIL import Image
out = os.path.abspath(".scratch/hou"); os.makedirs(out, exist_ok=True)
class P:
    def __init__(s, f): s.f = f
    def eval(s): return s.f(0)
    def evalAsStringAtTime(s, t): return s.f(t)
class Node:
    def __init__(s, name, end): s.n, s.cb, s.end = name, [], end
    def name(s): return s.n
    def path(s): return "/out/" + s.n
    def sessionId(s): return id(s)
    def parm(s, p): return {"trange": P(lambda t: 1), "vm_picture": P(lambda t: f"{out}/f{round(t * 24) + 1:04}.png")}.get(p)
    def parmTuple(s, p): return P(lambda t: (1, s.end, 1))
    def addRenderEventCallback(s, f, run_before_script=False): s.cb.append(f)
    def render(s, wait):
        E = hou.ropRenderEventType; [f(s, E.PreRender, 0) for f in s.cb]
        for i in range(s.end):
            [f(s, E.PreFrame, i / 24) for f in s.cb]; time.sleep(wait); Image.new("RGB", (320, 180), (20 + i * 20, 80, 160)).save(f"{out}/f{i + 1:04}.png"); [f(s, E.PostFrame, i / 24) for f in s.cb]
        [f(s, E.PostRender, s.end / 24) for f in s.cb]
rop = Node("mantra1", 8); hou = types.ModuleType("hou"); hou.ropRenderEventType = types.SimpleNamespace(PreRender=1, PreFrame=2, PostFrame=3, PostRender=4, PostWrite=5); hou.hipFileEventType = types.SimpleNamespace(AfterLoad=1, AfterMerge=2, AfterClear=3)
hou.hipFile = types.SimpleNamespace(addEventCallback=lambda f: None, basename=lambda: "smoke.hip"); hou.isUIAvailable = lambda: False; hou.ropNodeTypeCategory = lambda: types.SimpleNamespace(nodeTypes=lambda: {"ifd": types.SimpleNamespace(instances=lambda: [rop])}); sys.modules["hou"] = hou
import finishbell_houdini as m, threading; m.start(); m._listen(); assert len(rop.cb) == 1, "listened twice"
seen = []; t = threading.Thread(target=rop.render, args=(.3,)); t.start()
while t.is_alive() or time.time() - t0 < .6:
    if t.is_alive(): t0 = time.time()
    seen += [(j["title"], j["detail"], j["progress"], j["state"], os.path.basename(j["preview"])) for j in call("GET", "/v1/activities") if j["id"].startswith("houdini-")]; time.sleep(.1)
v = [s[2] for s in seen if s[2] is not None]; ok = seen[-1][3] == "done" and v == sorted(v) and len(set(v)) >= 7 and seen[-1][4] == "f0008.png"; print(seen[-1], "OK" if ok else "WRONG"); sys.exit(not ok)
