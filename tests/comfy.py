"""Runs workflows in a separate ComfyUI (see docs/features.md) and watches the job they make in Finishbell."""
import json, os, sys, time, urllib.request; sys.path.insert(0, "tests")
from mw import *
C = "http://127.0.0.1:8199"
def wf(prefix, steps=16, wait=.2, fail=False, two=False):
    p = {"1": {"class_type": "EmptyImage", "inputs": {"width": 512, "height": 512, "batch_size": 1, "color": 1973790}},
         "2": {"class_type": "StandInKSampler", "inputs": {"latent_image": ["1", 0], "steps": steps, "wait": wait, "fail": fail}}}
    last = "2"
    if two: p["4"] = {"class_type": "StandInKSampler", "inputs": {"latent_image": ["2", 0], "steps": steps // 2, "wait": wait, "fail": False}}; last = "4"
    p["3"] = {"class_type": "SaveImage", "inputs": {"images": [last, 0], "filename_prefix": prefix}}
    return p
def queue(p, **k): urllib.request.urlopen(urllib.request.Request(C + "/prompt", json.dumps({"prompt": p, **k}).encode(), {"Content-Type": "application/json"}), timeout=10).read()
def comfy(): return [j for j in call("GET", "/v1/activities") if j["id"].startswith("comfyui-")]
def watch(title, limit=20):
    seen = []; t = time.time(); pic = 0
    while time.time() - t < limit:
        j = [x for x in comfy() if x['title'] == title]
        if j: j = j[0]; seen.append((j.get("progress"), j.get("detail"), j.get("state") or j.get("phase"))); pic += bool(j.get("preview")) and "finishbell-comfy" in (j.get("preview") or "")
        if j and str(seen[-1][2]).lower() in ("done", "failed"): return j, seen, pic
        time.sleep(.1)
    return (j[0] if isinstance(j, list) and j else j), seen, pic
def rising(seen): v = [p for p, _, s in seen if p is not None]; return all(b >= a for a, b in zip(v, v[1:])) and len(set(v))
if __name__ == "__main__":
    queue(wf("lighthouse at dusk")); j, s, n = watch("lighthouse at dusk"); print("one sampler:", rising(s), "steps seen;", n, "looks with a live picture;", sorted({d for _, d, _ in s if d})[:4], "\n  ", j)
    queue(wf("two passes", steps=14, two=True)); j, s, n = watch("two passes"); print("two samplers:", rising(s), "steps;", "half way at", [round(p, 2) for p, d, _ in s if p and .45 < p < .56][:3], j.get("title"), j.get("phase") or j.get("state"))
    queue(wf("broken", fail=True)); j, s, n = watch("broken"); print("failure:", j.get("detail"), j.get("phase") or j.get("state"))
    queue(wf("cancelled", steps=60)); time.sleep(2.5); urllib.request.urlopen(urllib.request.Request(C + "/interrupt", b"{}", {"Content-Type": "application/json"})).read(); j, s, n = watch("cancelled"); print("stopped:", j.get("detail"), j.get("phase") or j.get("state"))
