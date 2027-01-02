"""Plays made-up runs through the judge behind "tell me when this is done": was it ever too early, did it miss the end, how late was it?
Every run ends in rest, and the test knows when. Nothing is started and no window opens. usage: quiet.py [runs of each kind] [seed]"""
import random, sys
from concurrent.futures import ThreadPoolExecutor
from mw import *
N = int(sys.argv[1]) if len(sys.argv) > 1 else 60; R = random.Random(int(sys.argv[2]) if len(sys.argv) > 2 else 7)
def tick(cpu=0, gpu=0, io=0, front=False, bar=None, news=False): return [round(max(0, cpu), 3), round(max(0, gpu), 1), int(max(0, io)), front, bar, news]
def n(v, s=.15): return v * R.gauss(1, s)
def work(t, cpu=0, gpu=0, io=0, **k): return [tick(n(cpu), n(gpu), n(io, .5), **k) for _ in range(int(t))]
def rest(t=900, hum=.01, blip=.02, gpu=0):   # a program at rest: a little hum, now and then a twitch, an autosave every few minutes
    out = []
    for i in range(int(t)): b = R.random() < blip; save = i % 300 in (200, 201); out.append(tick(n(hum) + (R.uniform(.05, .4) if b else 0) + (.5 if save else 0), n(gpu), (3e6 if save else 0) + R.random() * 20000))
    return out
u = R.uniform
def cpu_render(): return work(u(40, 1500), u(4, 14), io=u(0, 5e6))
def gpu_render(): return work(u(40, 1500), u(.2, 1), u(60, 100))
def one_core(): return work(u(40, 900), u(.85, 1))
def copying(): return work(u(40, 600), u(.03, .2), io=u(5e6, 4e8))
def frames(): return [t for _ in range(int(u(6, 60))) for t in work(u(5, 40), u(4, 12)) + work(u(2, 9), u(.02, .1), io=u(0, 3e5))]     # a pause after every frame
def passes(): return work(u(60, 400), 9) + work(u(5, 25), .02) + work(u(60, 400), 7)                                                       # one longer pause in the middle
def stages(): return work(u(30, 300), 10, io=3e6) + work(u(30, 200), .95) + work(u(10, 90), .3, io=u(5e7, 3e8))                            # many cores, then one, then writing out
def cpu_then_gpu(): return work(u(30, 200), 8) + work(u(60, 600), .15, 90) + work(u(10, 60), .9, io=2e7)
def switching(): return work(12, 8, 30, front=True) + work(u(100, 600), 6, 0)                                                              # slows down as soon as another window is in front
def queue(): return [t for _ in range(int(u(3, 12))) for t in work(u(20, 200), 9) + work(u(3, 28), .1, io=1e5)]                             # several files with a gap between them
def throttled(): return work(u(60, 200), 10) + work(u(60, 300), u(1.5, 3)) + work(u(60, 200), 10)                                          # something else needed the PC for a while
def network(): return work(u(60, 600), .05, io=u(6e5, 3e7))
def light(): return work(u(120, 900), u(.12, .3))
def lumps(): return [t for _ in range(int(u(10, 80))) for t in work(u(1, 3), u(3, 9)) + work(u(4, 20), .01)]                                # short bursts, long breaths
def paused(): b = u(.3, .6); return work(200, 9, bar=b) + work(u(200, 900), .01, bar=b) + work(200, 9, bar=.9)                              # paused by hand, its own bar still says where
def starved():   # other programs take the whole PC, and this one gets crumbs of it
    return work(u(60, 300), 8) + [t + [1, True] for t in work(u(60, 400), u(.03, .25))] + work(u(60, 300), 8)
def starts_late(): return rest(u(5, 120)) + work(u(60, 400), 8)
ends = {"rest": lambda: rest(), "hum": lambda: rest(hum=u(.02, .25)), "loud hum": lambda: rest(1500, hum=u(.35, .6)), "screen still drawn": lambda: rest(1500, gpu=u(1, 9))}
def busy_hum(): return work(u(60, 600), 8)
kinds = [cpu_render, gpu_render, one_core, copying, frames, passes, stages, cpu_then_gpu, switching, queue, throttled, network, light, lumps, paused, starved, starts_late, busy_hum]
def dialogs(): return work(u(60, 600), 8) + [tick(.05, news=True)]
def bars(): t = int(u(60, 400)); return [tick(n(8), bar=round(i / t, 3)) for i in range(t + 1)]
kinds += [dialogs, bars]
def asked_only(): return []   # nothing ever begins: it must never say done
jobs = []
for k in kinds + [asked_only]:
    for i in range(N):
        e = ("loud hum" if k is busy_hum else "rest" if k in (light, network) else list(ends)[i % 2] if k not in (gpu_render, cpu_then_gpu)   # when work takes no more than rest does, nobody can tell them apart
        else list(ends)[i % 4 if i % 4 != 2 else 0]); w = k(); jobs.append((k.__name__, e, len(w), w + ends[e]()))
def send(part): return call("POST", "/v1/test", {"judge": [j[3] for j in part]}, 60)
parts = [jobs[i:i + 12] for i in range(0, len(jobs), 12)]
with ThreadPoolExecutor(4) as ex: res = [x for l in ex.map(send, parts) for x in l]
bad = 0; print(f"{'kind':14}{'runs':>5}{'early':>7}{'missed':>8}{'late: middle':>14}{'worst':>7}")
for k in kinds + [asked_only]:
    l = [(j, r) for j, r in zip(jobs, res) if j[0] == k.__name__]; early = [(j[1], j[2], r) for j, r in l if 0 <= r[0] < j[2]]; missed = [(j[1], r) for j, r in l if r[0] < 0]; late = sorted(r[0] - j[2] for j, r in l if r[0] >= j[2])
    if k is asked_only: early, missed = [(j[1], r) for j, r in l if r[0] >= 0], []
    bad += len(early) + len(missed); print(f"{k.__name__:14}{len(l):5}{len(early):7}{len(missed):8}{late[len(late)//2] if late else '-':>14}{late[-1] if late else '-':>7}", early[:2] or missed[:2] or "")
print("all good" if not bad else f"{bad} of {len(jobs)} wrong"); sys.exit(bad > 0)
