"""3D printers, played by small servers on this PC that answer as the makers' documents say: Klipper (Moonraker), OctoPrint, PrusaLink with its digest login, and Bambu
Lab's MQTT inside TLS with a certificate of its own. No real printer was asked. Under a minute. usage: printers.py"""
import hashlib, http.server, re, ssl, socket, struct, subprocess, tempfile, threading
from mw import *
bad = []; T = temp(); SSL = r"C:\Program Files\Git\usr\bin\openssl.exe"; NOWIN = 0x08000000
def ok(n, v, x=""): print(("ok   " if v else "BAD  ") + n, "" if v else x, flush=True); v or bad.append(n)
def wait(f, s=10):
    e = time.time() + s
    while time.time() < e:
        r = f()
        if r: return r
        time.sleep(.1)
sealed = lambda: os.path.getsize(os.path.join(HOME, "machines.dat")) if os.path.exists(os.path.join(HOME, "machines.dat")) else 0   # the phone page keeps its own code there
def m(**k): return call("POST", "/v1/machines", k, 60)["machines"] if k else call("GET", "/v1/machines")["machines"]
def no(**k):
    try: m(**k); return ""
    except urllib.request.HTTPError as e: return json.loads(e.read())["error"]
def box(kind): return next((x for x in m() if x["kind"] == kind), {})
def jobs(): return [a for a in call("GET", "/v1/activities") if a["id"].startswith("on-")]
def find(t): return next((a for a in jobs() if a["title"] == t), None)
def notice(t): return any(t in n["title"] for n in state()["notices"])
P = {"klipper": {"state": "complete", "filename": "old.gcode"}, "octo": {"state": "Operational"}, "prusa": {"printer": {"state": "IDLE"}}}; seen = []; move = []
class H(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    def log_message(self, *a): pass
    def out(self, code, o=None, **h):
        b = b"" if o is None else json.dumps(o).encode(); self.send_response(code); [self.send_header(k.replace("_", "-"), v) for k, v in h.items()]; self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)
    def do_GET(self):
        w = self.server.kind; key = self.headers.get("X-Api-Key"); seen.append((w, self.path, key))
        if move: return self.out(302, None, Location=move[0])
        if w == "klipper":
            s = P["klipper"]; return self.out(200, {"result": {"status": {"print_stats": {"state": s["state"], "filename": s.get("filename", ""), "print_duration": s.get("ran", 0), "message": s.get("message", "")}, "display_status": {"progress": s.get("p", 0)}, "virtual_sdcard": {"progress": s.get("p", 0)}}}})
        if w == "octo":
            if key != "right": return self.out(403)
            s = P["octo"]; return self.out(200, {"job": {"file": {"name": "whistle_v2.gcode", "display": "whistle_v2.gcode", "size": 1000}}, "progress": {"completion": s.get("c"), "filepos": s.get("at"), "printTime": 276, "printTimeLeft": 912}, "state": s["state"]})
        a = dict(re.findall(r'(\w+)="?([^",]+)"?', self.headers.get("Authorization", ""))); md = lambda x: hashlib.md5(x.encode()).hexdigest(); want = md(":".join([md("maker:Printer API:pw"), "abc", a.get("nc", ""), a.get("cnonce", ""), "auth", md("GET:" + self.path)]))
        if a.get("response") != want: return self.out(401, None, WWW_Authenticate='Digest realm="Printer API", nonce="abc", qop="auth"')
        s = P["prusa"]
        if self.path == "/api/v1/status": return self.out(200, s)
        return self.out(200, {"id": 7, "file": {"name": "BENCHY~1.BGC", "display_name": "Benchy_0.2mm.bgcode"}}) if "job" in s else self.out(204)
def web(kind): s = http.server.ThreadingHTTPServer(("127.0.0.1", 0), H); s.kind = kind; s.daemon_threads = True; threading.Thread(target=s.serve_forever, daemon=True).start(); return s.server_address[1]
# ---- Bambu ----
class Broker:
    def __init__(self, name, port=0): self.keys = []; self.asked = []; self.on = []; self.s = socket.create_server(("127.0.0.1", port)); self.port = self.s.getsockname()[1]; self.first = {}; self.cert(name); threading.Thread(target=self.go, daemon=True).start()
    def cert(self, name):
        f = os.path.join(T, name); subprocess.run([SSL, "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "30", "-subj", "/CN=" + name, "-keyout", f + ".k", "-out", f + ".c"], capture_output=True, check=True, creationflags=NOWIN, env={**os.environ, "MSYS_NO_PATHCONV": "1"}); self.ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER); self.ctx.load_cert_chain(f + ".c", f + ".k")
    def go(self):
        while True:
            c, _ = self.s.accept(); threading.Thread(target=self.one, args=(c,), daemon=True).start()
    def one(self, c):
        try:
            c = self.ctx.wrap_socket(c, server_side=True)
            def get(n):
                b = b""
                while len(b) < n:
                    d = c.recv(n - len(b))
                    if not d: raise OSError
                    b += d
                return b
            while True:
                h = get(1)[0]; n = 0; f = 1
                while True:
                    x = get(1)[0]; n += (x & 127) * f; f *= 128
                    if not x & 128: break
                b = get(n)
                if h >> 4 == 1:
                    i = 10; l = []
                    while i < len(b): k = struct.unpack(">H", b[i:i+2])[0]; l.append(b[i+2:i+2+k].decode()); i += 2 + k
                    self.keys.append((b[:10], l[1:])); good = l[2] == "12345678"; c.sendall(bytes([0x20, 2, 0, 0 if good else 5]))
                    if not good: return
                elif h >> 4 == 8: self.topic = b[4:4 + b[3]].decode(); c.sendall(bytes([0x90, 3, b[0], b[1], 0])); self.on.append(c)
                elif h >> 4 == 3: k = struct.unpack(">H", b[:2])[0]; self.asked.append((b[2:2+k].decode(), json.loads(b[2+k:]))); self.tell(self.first)
                elif h >> 4 == 12: c.sendall(b"\xd0\0")
        except (OSError, ssl.SSLError): pass
    def tell(self, p):
        t = self.topic.encode(); b = struct.pack(">H", len(t)) + t + json.dumps({"print": p}).encode(); n = len(b); l = b""
        while True:
            n, r = divmod(n, 128); l += bytes([r | (128 if n else 0)])
            if not n: break
        for c in list(self.on):
            try: c.sendall(b"\x30" + l + b)
            except OSError: self.on.remove(c)
if __name__ == "__main__":
    [m(op="remove", id=x["id"]) for x in m()]; [call("DELETE", "/v1/activities/" + a["id"]) for a in jobs()]; before = sealed()
    for h in ("a b", "ftp://x", "http://u:p@x", "http://x/?a=1", ""): ok(f"refuses {h!r}", "address" in no(op="add", kind="klipper", host=h))
    ok("a key is needed", "key is missing" in no(op="add", kind="octoprint", host="1.2.3.4") and "access code" in no(op="add", kind="bambu", host="1.2.3.4") and "serial" in no(op="add", kind="bambu", host="1.2.3.4", key="12345678")); ok("nothing came of that", not m())
    k, o, p = web("klipper"), web("octo"), web("prusa"); b = Broker("printer"); b.first = {"gcode_state": "FINISH", "subtask_name": "Yesterday", "mc_percent": 100, "mc_remaining_time": 0, "print_error": 0, "layer_num": 0, "total_layer_num": 0}
    m(op="add", kind="klipper", host=f"127.0.0.1:{k}", name="Voron"); m(op="add", kind="octoprint", host=f"http://127.0.0.1:{o}/", key="wrong"); m(op="add", kind="prusa", host=f"127.0.0.1:{p}", key="pw"); m(op="add", kind="bambu", host=f"127.0.0.1:{b.port}", key="00000000", serial="01p00a123456789")
    ok("wrong keys are said", wait(lambda: "key" in box("octoprint")["problem"] and "access code" in box("bambu")["problem"]), m()); m(op="remove", id=box("octoprint")["id"]); m(op="remove", id=box("bambu")["id"]); m(op="add", kind="octoprint", host=f"127.0.0.1:{o}", key="right", name="Ender"); m(op="add", kind="bambu", host=f"127.0.0.1:{b.port}", key="12345678", serial="01p00a123456789", name="P1S")
    ok("all four connect", wait(lambda: all(x["good"] for x in m())), m()); ok("no key in what the settings are told", not any("12345678" in json.dumps(x) or "right" in json.dumps(x) for x in m())); d = os.path.join(HOME, "machines.dat") if "HOME" in globals() else ""; time.sleep(.6); ok("prints from before are not news", not jobs(), jobs())
    # Klipper
    P["klipper"] = {"state": "printing", "filename": "parts/Gear_box_v3.gcode", "p": .25, "ran": 900}; j = wait(lambda: find("Gear box v3")); ok("Klipper prints", j and j["progress"] == .25 and abs(j["remaining"] - 2700) < 60 and j["icon"] == "print" and "Voron" in j["detail"] and not j["canStop"], j)
    P["klipper"] |= {"state": "paused", "message": "Filament runout"}; ok("out of filament: it says so", wait(lambda: notice("Gear box v3 is paused")), state()["notices"]); P["klipper"]["state"] = "printing"; P["klipper"]["message"] = ""; ok("and that goes when it runs again", wait(lambda: not notice("is paused")) and "Paused" not in find("Gear box v3")["detail"]); P["klipper"] = {"state": "complete", "filename": "parts/Gear_box_v3.gcode", "p": 1}; ok("Klipper is done", wait(lambda: find("Gear box v3")["state"] == "done"))
    P["klipper"] = {"state": "printing", "filename": "b.gcode", "p": .5}; wait(lambda: find("b")); P["klipper"] = {"state": "error", "message": "Heater extruder not heating at expected rate"}; ok("or fails, and why", wait(lambda: find("b")["state"] == "failed") and "not heating" in find("b")["detail"], find("b")); P["klipper"] = {"state": "printing", "filename": "c.gcode", "p": .5}; wait(lambda: find("c")); P["klipper"] = {"state": "cancelled"}; ok("cancelled by hand: no fuss", wait(lambda: not find("c")))
    # OctoPrint, whose completion can be read two ways
    for c in (40.0, .4): P["octo"] = {"state": "Printing", "c": c, "at": 400}; j = wait(lambda: find("whistle v2") and find("whistle v2")["state"] == "running" and find("whistle v2")); ok(f"OctoPrint with completion {c}", j and j["progress"] == .4 and abs(j["remaining"] - 912) < 5, j)
    P["octo"] = {"state": "Operational", "c": 100.0, "at": 1000}; ok("ready again with the whole file done: done", wait(lambda: find("whistle v2")["state"] == "done"))
    P["octo"] = {"state": "Printing", "c": 10, "at": 100}; wait(lambda: len([j for j in jobs() if j["title"] == "whistle v2"]) == 2); P["octo"] = {"state": "Operational", "c": 10, "at": 100}; ok("ready again half way: stopped by hand", wait(lambda: len([j for j in jobs() if j["title"] == "whistle v2"]) == 1))
    P["octo"] = {"state": "Printing", "c": 10, "at": 100}; wait(lambda: any(j["state"] == "running" for j in jobs())); P["octo"] = {"state": "Offline after error"}; ok("the cable came out", wait(lambda: any(j["state"] == "failed" and j["title"] == "whistle v2" for j in jobs())), jobs())
    # Prusa
    P["prusa"] = {"printer": {"state": "PRINTING"}, "job": {"id": 7, "progress": 33.0, "time_remaining": 1200, "time_printing": 600}}; j = wait(lambda: find("Benchy 0.2mm")); ok("PrusaLink, past its digest login", j and abs(j["progress"] - .33) < .001 and abs(j["remaining"] - 1200) < 5, (j, box("prusa"))); P["prusa"]["printer"]["state"] = "ATTENTION"; ok("needs attention", wait(lambda: notice("Benchy 0.2mm is paused"))); P["prusa"] = {"printer": {"state": "FINISHED"}}; ok("done", wait(lambda: find("Benchy 0.2mm")["state"] == "done"))
    # Bambu
    c, l = b.keys[-1]; ok("Bambu: a proper MQTT hello", c == b"\0\4MQTT\4\xc2\0\x3c" and l == ["bblp", "12345678"], (c, l)); ok("asks once for everything", b.asked == [("device/01P00A123456789/request", {"pushing": {"sequence_id": "0", "command": "pushall", "version": 1, "push_target": 1}})], b.asked)
    b.tell({"gcode_state": "PREPARE", "subtask_name": "Vase", "mc_percent": 100}); j = wait(lambda: find("Vase")); ok("getting ready is not 100%", j and j["progress"] is None, j); b.tell({"gcode_state": "RUNNING"}); b.tell({"mc_percent": 42, "mc_remaining_time": 83}); b.tell({"layer_num": 12, "total_layer_num": 300}); ok("small changes add up, minutes are minutes", wait(lambda: (j := find("Vase"))["progress"] == .42 and abs(j["remaining"] - 4980) < 10 and "Layer 12 of 300" in j["detail"]), find("Vase")); b.tell({"gcode_state": "PAUSE", "print_error": 0x07008011}); ok("paused with its code", wait(lambda: notice("Vase is paused") or (b.tell({"wifi": 1}) and 0), 4), state()["notices"]); b.tell({"gcode_state": "RUNNING", "print_error": 0}); b.tell({"gcode_state": "FINISH", "mc_percent": 100}); ok("done", wait(lambda: find("Vase")["state"] == "done"))
    b.tell({"gcode_state": "RUNNING", "subtask_name": "Lid", "mc_percent": 5}); wait(lambda: find("Lid")); b.tell({"gcode_state": "FAILED", "print_error": 0x0300400C}); ok("cancelled at the printer", wait(lambda: not find("Lid"))); b.tell({"gcode_state": "RUNNING", "print_error": 0}); wait(lambda: find("Lid")); b.tell({"gcode_state": "FAILED", "print_error": 0x03008003}); ok("failed with its code", wait(lambda: find("Lid") and find("Lid")["state"] == "failed") and find("Lid")["detail"] == "Error 0300-8003", find("Lid"))
    n = len(b.keys); b.cert("stranger"); [c.shutdown(2) for c in b.on]; ok("another certificate: no access code is sent", wait(lambda: "Another device" in box("bambu")["problem"]) and len(b.keys) == n, (box("bambu"), len(b.keys) - n))
    move.append(f"http://127.0.0.1:{p}/stolen"); n = len(seen); ok("does not follow to another address", wait(lambda: box("octoprint")["problem"] != "") and not any(x[1] == "/stolen" for x in seen[n:]), box("octoprint")); move.clear()
    [m(op="remove", id=x["id"]) for x in m()]; ok("all gone, secrets too", not m() and sealed() == before); print("all good" if not bad else f"{len(bad)} BAD: {bad}"); sys.exit(bool(bad))
