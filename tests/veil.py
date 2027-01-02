"""The phone page's way of talking, written a third time, so that the PC and the page are both held against it."""
import hashlib, hmac, json, os, struct, urllib.request, urllib.error
H = lambda k, m: hmac.new(k, m, hashlib.sha256).digest()
def post(url, body, timeout=25):
    try:
        with urllib.request.urlopen(urllib.request.Request(url, data=body, method="POST"), timeout=timeout) as r: return r.status, r.read()
    except urllib.error.HTTPError as e: return e.code, e.read()
def stream(k, n, d): return bytes(x ^ y for i in range(0, len(d), 32) for x, y in zip(d[i:i+32], H(k, struct.pack(">QI", n, i // 32))))
class Phone:
    def __init__(self, link, name="A test phone", device="00112233445566aa"): self.base, code = link.split("/#"); self.code = bytes.fromhex(code); self.name = name; self.device = device; self.n = 0; self.raw = b""
    def hi(self):
        a = os.urandom(16); c, t = post(self.base + "/hi", (a.hex() + " " + H(self.code, b"hello " + a.hex().encode())[:16].hex()).encode())
        if c != 200: return c
        self.id, b = t.decode().split(" "); k = H(self.code, b"finishbell phone 1" + a + bytes.fromhex(b)); self.k = {n: H(k, n.encode()) for n in ("to pc hide", "to pc sign", "to phone hide", "to phone sign")}; self.n = 0; return 200
    def write(self, o, n): d = stream(self.k["to pc hide"], n, json.dumps(o).encode()); return struct.pack(">Q", n) + d + H(self.k["to pc sign"], struct.pack(">Q", n) + d)[:16]
    def ask(self, op, timeout=25, **o):
        self.n += 1; self.raw = self.write({"op": op, "device": self.device, "name": self.name, **o}, self.n); c, b = post(self.base + "/x/" + self.id, self.raw, timeout)
        if c != 200: return c
        assert hmac.compare_digest(H(self.k["to phone sign"], struct.pack(">Q", self.n) + b[:-16])[:16], b[-16:]); t = stream(self.k["to phone hide"], self.n, b[:-16]); i = t.find(b"\n"); j = json.loads(t if i < 0 else t[:i])
        if i >= 0: j["data"] = t[i+1:]
        return j
    def now(self, **k): return self.ask("now", device=self.device, name=self.name, **k)
