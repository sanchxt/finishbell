"""Frame pacing while the island keeps opening, closing and splitting."""
from mw import *
job("p", title="Perf", icon="build", progress=.3); time.sleep(.6); state()
for i in range(8): call("POST", "/v1/open"); time.sleep(.32); call("POST", "/v1/close"); time.sleep(.32)
f = state()["frames"]; print(f, "fps~", round(1000/f["p50"], 1)); call("DELETE", "/v1/activities/p")
