"""The QR codes the settings page draws must read back as what went in. Runs the page's own code in Node and reads the result with zxing (pip install zxing-cpp)."""
import json, os, re, subprocess, sys, numpy as np, zxingcpp
src = open(sys.argv[1] if len(sys.argv) > 1 else "src/Finishbell/Settings/index.html", encoding="utf-8").read(); code = src[src.index("const qr = "):]; code = code[:code.index("\n}\n") + 3]
texts = ["https://ntfy.sh/x", "ntfy://ntfy.sh/finishbell-ncg6-pp4z-hcjd-9d99?display=Finishbell", "https://play.google.com/store/apps/details?id=io.heckel.ntfy"] + ["ntfy://" + "abcdefg-h1"[: 1 + i % 10] * (1 + i // 8) + "/" + "k" * i for i in range(5, 150, 6)]
out = subprocess.run(["node", "-e", code + ";console.log(JSON.stringify(" + json.dumps(texts) + ".map(qr)))"], capture_output=True, text=True); assert out.returncode == 0, out.stderr
bad = 0
for t, q in zip(texts, json.loads(out.stdout)):
    if q is None: print("too long:", len(t)); continue
    n = q["n"]; im = np.full((n, n), 255, np.uint8)
    for x, y in re.findall(r"M(\d+) (\d+)", q["d"]): im[int(y), int(x)] = 0
    r = zxingcpp.read_barcodes(np.kron(im, np.ones((6, 6), np.uint8))); got = r[0].text if r else ""
    if got != t: bad += 1; print("WRONG", len(t), (n - 25) // 4, repr(got)[:40])
print(f"{len(texts) - bad} of {len(texts)} codes read back correctly"); sys.exit(bad > 0)
