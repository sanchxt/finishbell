"""Connecting and disconnecting Unreal, Houdini and ComfyUI in a throwaway folder, and models being fetched by stand-ins for Ollama and Hugging Face."""
import glob, os, subprocess, sys, threading; sys.path.insert(0, "tests")
from mw import *
R = os.path.abspath(".scratch/tools-root"); W = os.path.abspath(".scratch/watch-root"); bad = []
def ok(name, yes): print("ok  " if yes else "BAD ", name); yes or bad.append(name)
def tree(): return sorted(os.path.relpath(p, R) for p in glob.glob(R + "/**", recursive=True) if os.path.isfile(p))
init = R + "/Documents/UnrealEngine/Python/init_unreal.py"; os.makedirs(os.path.dirname(init), exist_ok=True); open(init, "w", newline="").write("print('mine')\n"); before = tree()
c = call("GET", "/v1/settings")["connections"]; ok("all three are found, none is on", all(c[k]["found"] and not c[k]["on"] for k in ("unreal", "houdini", "comfyui")))
for k in ("unreal", "houdini", "comfyui"): c = call("POST", "/v1/connect", {"what": k, "on": True})
ok("all three are on", all(c[k]["on"] for k in ("unreal", "houdini", "comfyui")))
t = open(init).read(); ok("Unreal: your own start-up file is kept, with one line more", t.startswith("print('mine')") and t.count("import finishbell_unreal") == 1)
h = json.load(open(R + "/Documents/houdini20.5/packages/finishbell.json"))["env"][0]["HOUDINI_PATH"]["value"]; ok("Houdini: the package points at a folder that is there", os.path.isfile(h + "/python3.11libs/pythonrc.py") and os.path.isfile(h + "/python3.11libs/finishbell_houdini.py"))
os.makedirs(R + "/ComfyUI/custom_nodes/finishbell/__pycache__", exist_ok=True); open(R + "/ComfyUI/custom_nodes/finishbell/__pycache__/x.pyc", "w").close()
for k in ("unreal", "houdini", "comfyui"): c = call("POST", "/v1/connect", {"what": k, "on": True}); c = call("POST", "/v1/connect", {"what": k, "on": False})
ok("switched off, nothing of ours is left and yours is as it was", tree() == before and open(init).read() == "print('mine')\n" and not os.path.exists(R + "/ComfyUI/custom_nodes/finishbell"))
# Models
MB = 1 << 20; blobs = W + "/ollama/blobs"; hub = W + "/hub/models--tiny--story-7b"; [os.makedirs(d, exist_ok=True) for d in (blobs, hub + "/blobs", hub + "/snapshots", W + "/ollama/manifests/registry/library/smolbrain")]
F = os.path.abspath(".scratch/fakes/ollama.exe"); truth = os.path.abspath(".scratch/fakes/ollama-truth.txt")
if not os.path.exists(F) or os.path.getmtime(F) < os.path.getmtime("tests/fakes.cs"): subprocess.run([r"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe", "-nologo", "-out:" + F, os.path.abspath("tests/fakes.cs")], check=True)
def ollama(): subprocess.run([F, blobs, truth], check=True); open(W + "/ollama/manifests/registry/library/smolbrain/1b", "w").write("{}")
def hugging():
    for n in (1, 2):
        f = f"{hub}/blobs/feed{n}"
        with open(f + ".1234abcd.incomplete", "wb") as o:
            for i in range(18): o.write(os.urandom(4 * MB)); o.flush(); time.sleep(.5)
        os.replace(f + ".1234abcd.incomplete", f)
[call("DELETE", "/v1/activities/" + j["id"]) for j in call("GET", "/v1/activities") if j["id"].startswith("model-")]  # an earlier run would answer for this one
ts = [threading.Thread(target=f) for f in (ollama, hugging)]; [t.start() for t in ts]; seen = {}; off = []; t0 = time.time()
while time.time() - t0 < 38:
    for j in call("GET", "/v1/activities"):
        if j["id"].startswith("model-"): 
            seen.setdefault(j["id"][6:9], []).append(j)
            if j["id"].startswith("model-oll") and j["state"] == "running" and j["progress"]:
                try: off.append(float(open(truth).read()) - j["progress"])
                except (ValueError, OSError): pass
    if all(k in seen and seen[k][-1]["state"] == "done" for k in ("oll", "hub")): break
    time.sleep(.5)
o, g = seen.get("oll", []), seen.get("hub", []); v = [j["progress"] for j in o if j["progress"]]
ok(f"Ollama: a real percentage that rises ({v[0]:.0%} to {v[-1]:.0%}, {o[len(o)//2]['detail']})", v == sorted(v) and len(set(v)) > 4); v == sorted(v) and len(set(v)) > 4 or print('    ', [round(x, 3) for x in v], len(o))
ok(f"Ollama: never ahead of the truth, and no more than two looks behind ({min(off):+.0%} to {max(off):+.0%})", min(off) > -.03 and max(off) < .45)
ok("Ollama: named and done", o and (o[-1]["title"], o[-1]["state"]) == ("smolbrain:1b", "done"))
ok(f"Hugging Face: one line for both files ({g[-1]['title']}, {g[-1]['note']})" if g else "Hugging Face", len(g) and g[-1]["state"] == "done" and g[-1]["title"] == "tiny/story-7b" and len({j["id"] for j in g}) == 1)
for d in (blobs, hub, W + "/ollama/manifests"): __import__("shutil").rmtree(d, ignore_errors=True)
[t.join() for t in ts]; print("FAILED" if bad else "all good"); sys.exit(bool(bad))
