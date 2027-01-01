"""Files and text between the PC and a phone, with this script as the phone. In tests it listens on this PC only. usage: send.py"""
import hashlib, http.client, urllib.error, urllib.parse, shutil, threading, socket
import shutil
from mw import *
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); S = os.path.join(ROOT, ".scratch", "send"); shutil.rmtree(S, ignore_errors=True); os.makedirs(S); IN = os.path.join(S, "in"); ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True)
def phone(method, path, body=None, who="127.0.0.2", headers=None, url=None):
    u_ = urllib.parse.urlsplit(url or URL); c = http.client.HTTPConnection(u_.hostname, u_.port, timeout=60, source_address=(who, 0))
    try: c.request(method, u_.path + path, body, headers or {}); r = c.getresponse(); return r.status, r.headers, r.read()
    except (OSError, http.client.HTTPException) as e: return 0, {}, repr(e).encode()
    finally: c.close()
js = lambda b: json.loads(b); sets = lambda **k: call("POST", "/v1/settings", k); send = lambda: state()["send"]; note = lambda k: next((n for n in state()["notices"] if n["key"] == k), None)
def until(f, s=6):
    t = time.time()
    while time.time() - t < s:
        if f(): return True
        time.sleep(.08)
    return False
def batch(*f): return phone("POST", "batch", json.dumps([{"name": n, "size": len(b), "at": 1700000000000} for n, b in f]))
def give(*f):
    c, _, b = batch(*f); assert c == 200, (c, b); i = js(b)["id"]; return [phone("POST", f"put/{i}/{n}", d)[0] for n, (_, d) in enumerate(f)]
def link(**k): global URL; URL = call("POST", "/v1/send", k)["url"]; return URL
def job(t): return next((j for j in call("GET", "/v1/activities") if t in j["title"]), None)
def fails(f):
    try: f(); return None
    except urllib.error.HTTPError as e: return e.code
call("POST", "/v1/send", {"op": "end"}); was = call("GET", "/v1/settings"); sets(send=False, shelf=False, sendAsk=False, sendFolder=IN, sendMinutes=10); ok("off: no link", fails(link) == 409)
sets(send=True); ok("on, and still nothing listens", send() is None and not [1 for p in (47823,) if socket.socket().connect_ex(("127.0.0.1", p)) == 0]); A = os.path.join(S, "Ünï cødé 照片.bin"); big = os.urandom(3_000_000); open(A, "wb").write(big)
link(files=[A, S], text="https://example.com/page"); s = send(); ok("a link with a file and a text, folders left out", [i[0] for i in s["items"]] == ["https://example.com/page", os.path.basename(A)], s); ok("nobody has it yet, ten minutes left", s["phone"] is None and 590 < s["left"] <= 600, s)
# Who gets in
c, h, b = phone("GET", "", url=URL[:-9] + "00000000/"); ok("a wrong link", c == 404); ok("a wrong link does not take the place of the phone", send()["phone"] is None)
c, h, b = phone("GET", ""); ok("the page", c == 200 and b"To the PC" in b and "default-src 'none'" in h["Content-Security-Policy"] and h["Referrer-Policy"] == "no-referrer"); ok("the first phone has the link now", send()["phone"] == "127.0.0.2"); ok("a second one is turned away", phone("GET", "", who="127.0.0.5")[0] == 403 and phone("GET", "now", who="127.0.0.5")[0] == 403 and phone("POST", "text", b"hi", who="127.0.0.5")[0] == 403 and note("sendtext") is None)
# PC to phone
c, h, b = phone("GET", "now"); d = js(b); ok("what is offered, without where it is", [("text" in i and i["text"], i["name"]) for i in d["items"]][1] == (None, os.path.basename(A)) and b"scratch" not in b, d); f = d["items"][1]
c, h, b = phone("GET", "get/" + f["id"]); ok("the file arrives whole", b == big and h["Content-Disposition"].startswith("attachment") and urllib.parse.unquote(h["Content-Disposition"].split("''")[1]) == os.path.basename(A), (c, len(b), h)); ok("and is ticked off", until(lambda: send()["items"][1][2]), send()); ok("only pictures are shown in the page", phone("GET", "get/" + f["id"] + "?show")[0] == 404); ok("nothing else can be fetched", all(phone("GET", "get/" + x)[0] == 404 for x in ("..%2f..%2fsettings.json", "0" * 24, "")))
# Phone to PC
ok("one file", give(("IMG_1.jpg", b"abc" * 1000)) == [200] and open(os.path.join(IN, "IMG_1.jpg"), "rb").read() == b"abc" * 1000); ok("with its own date", abs(os.path.getmtime(os.path.join(IN, "IMG_1.jpg")) - 1700000000) < 2); ok("marked as coming from outside", "ZoneId=3" in open(os.path.join(IN, "IMG_1.jpg:Zone.Identifier")).read()); ok("said on the island", until(lambda: (job("IMG_1") or {}).get("state") == "done") and job("IMG_1")["open"].endswith("IMG_1.jpg"), job("IMG_1"))
ok("the same name twice: both stay", give(("IMG_1.jpg", b"new")) == [200] and open(os.path.join(IN, "IMG_1.jpg"), "rb").read()[:3] == b"abc" and open(os.path.join(IN, "IMG_1 (2).jpg"), "rb").read() == b"new"); ok("three at once, one of them empty", give(("a.txt", b"1"), ("empty.txt", b""), ("c.txt", b"3")) == [200] * 3 and job("3 files")["state"] == "done", job("3 files"))
NASTY = {r"..\..\evil.txt": "evil.txt", "../../evil2.txt": "evil2.txt", r"C:\Windows\x.txt": "x.txt", "CON": "_CON", "nul.txt": "_nul.txt", "a<b>:c|?*.txt": "a_b__c___.txt", "stream.txt:hidden": "stream.txt_hidden", "dots... ": "dots", "": "file", "..": "file", "safe\u202egpj.exe": "safegpj.exe", "tab\tnew\nline.txt": "tabnewline.txt", "L" * 300 + ".jpeg": "L" * 115 + ".jpeg", "COM¹.txt": "_COM¹.txt"}
before = {p for p, _, _ in os.walk(ROOT + "\\.scratch")}; r = [give((n, b"x")) for n in NASTY]; here = set(os.listdir(IN)); ok("names cannot lead anywhere else", all(x == [200] for x in r) and all(v in here for v in NASTY.values()) and not any(os.path.exists(os.path.join(S, n)) or os.path.exists(os.path.join(ROOT, ".scratch", n)) for n in ("evil.txt", "evil2.txt")), (r, [v for v in NASTY.values() if v not in here]))
c, _, b = batch(("one.bin", b"12345")); i = js(b)["id"]; ok("another size than announced", phone("POST", f"put/{i}/0", b"123456789")[0] == 409); ok("one that was not announced", phone("POST", f"put/{i}/1", b"12345")[0] == 409 and phone("POST", f"put/{i}/-1", b"12345")[0] == 409 and phone("POST", "put/" + "0" * 24 + "/0", b"12345")[0] == 409); ok("the right one, and only once", phone("POST", f"put/{i}/0", b"12345")[0] == 200 and phone("POST", f"put/{i}/0", b"12345")[0] == 409)
ok("more than the drive holds", phone("POST", "batch", json.dumps([{"name": "x", "size": 10 ** 15}]))[0] == 507); ok("rubbish", [phone("POST", "batch", x)[0] for x in (b"", b"[]", b"{", b"[1]", json.dumps([{"name": "x", "size": 1}] * 501).encode(), b"x" * 300_000)] == [400] * 6); ok("other ways in", phone("PUT", "batch", b"x")[0] == 404 and phone("GET", "put")[0] == 404)
# A transfer that breaks off
c, _, b = batch(("half.bin", b"x" * 5_000_000)); i = js(b)["id"]; p = urllib.parse.urlsplit(URL); k = socket.create_connection((p.hostname, p.port), source_address=("127.0.0.2", 0)); k.sendall(f"POST {p.path}put/{i}/0 HTTP/1.1\r\nHost: x\r\nContent-Length: 5000000\r\n\r\n".encode() + b"x" * 1_000_000); time.sleep(.4); k.sendall(b"x" * 1_000_000); ok("its progress shows", until(lambda: .1 < ((job("half") or {}).get("progress") or 0) < .5), job("half")); ok("the link stays open meanwhile", send()["busy"] == 1); k.close()
ok("broken off: said, and nothing left behind", until(lambda: (job("half") or {}).get("state") == "failed") and not [n for n in os.listdir(IN) if n.endswith(".finishbell") or "half" in n], (job("half"), os.listdir(IN))); ok("the phone may try that one again", phone("POST", f"put/{i}/0", b"x" * 5_000_000)[0] == 200 and until(lambda: job("half")["state"] == "done"), job("half"))
c, _, b = batch(("p1", b"1"), ("p2", b"2")); i = js(b)["id"]; phone("POST", f"put/{i}/0", b"1"); ok("its page closed halfway: it does not run for ever", until(lambda: (job("2 files") or {}).get("state") == "failed", 9) and "1 of 2" in job("2 files")["detail"], job("2 files"))
# Text
phone("POST", "text", "Grüße 👋\nsecond line".encode()); n = note("sendtext"); ok("text waits on a card", n and n["rows"][0][1] == "Grüße 👋 second line" and n["rows"][0][3] == "Copy", n); phone("POST", "text", b"https://example.com/a"); phone("POST", "text", b"javascript:alert(1)"); phone("POST", "text", b"file:///c:/windows/system32/calc.exe"); ok("only secure links can be opened", [r[3] for r in note("sendtext")["rows"]] == ["Copy", "Copy", "Open", "Copy"], note("sendtext")); ok("a book is too much", phone("POST", "text", b"x" * 70_000)[0] == 413)
# A large file, and how fast
blob = os.urandom(1 << 20) * 200; t = time.time(); ok("200 MB in", give(("big.bin", blob)) == [200]); t = time.time() - t; ok(f"   at {200 / t:.0f} MB/s, unharmed", hashlib.sha256(open(os.path.join(IN, "big.bin"), "rb").read()).digest() == hashlib.sha256(blob).digest()); os.remove(os.path.join(IN, "big.bin"))
# Asking every time
sets(sendAsk=True); got = []; T = lambda *f: threading.Thread(target=lambda: got.append(batch(*f)), daemon=True)
t = T(("one.txt", b"1"), ("two.txt", b"2")); t.start(); ok("asks first", until(lambda: note("sendask")) and "2 files" in note("sendask")["title"] and [r[1] for r in note("sendask")["rows"]] == ["one.txt", "two.txt", "Save them"], note("sendask")); ok("accept", tap("note:sendask", "note:sendask:yes")); t.join(5); ok("then it may", got and got[0][0] == 200, got); got.clear(); t = T(("no.txt", b"1")); t.start(); until(lambda: note("sendask")); tap("note:sendask", "noteoff:sendask"); t.join(5); ok("decline", got and got[0][0] == 403 and note("sendask") is None, got); sets(sendAsk=False)
# The shelf
sets(shelf=True); give(("shelf.txt", b"1")); ok("lands on the shelf too, when that is on", until(lambda: note("shelf")) and note("shelf")["title"] == "shelf.txt", note("shelf")); sets(shelf=False)
# Photos somewhere else, and showing what arrived
PH = os.path.join(S, "phone-photos"); sets(sendPhotos=PH, sendOpen=True); give(("Beach.HEIC", b"1"), ("clip.mov", b"2"), ("list.pdf", b"3")); ok("photos and videos in their own folder", os.path.exists(os.path.join(PH, "Beach.HEIC")) and os.path.exists(os.path.join(PH, "clip.mov")) and os.path.exists(os.path.join(IN, "list.pdf")), os.listdir(PH) if os.path.isdir(PH) else "no folder"); ok("and shown once", until(lambda: open(os.path.join(HOME, "log.txt"), encoding="utf-8").read().count("shows ") == 1)); sets(sendPhotos="", sendOpen=False); shutil.rmtree(PH, ignore_errors=True)
# The end
old = URL; call("POST", "/v1/send", {"op": "end"}); ok("closed: nobody answers", phone("GET", "now", url=old)[0] == 0 and send() is None); link(); ok("a new link, and the old one stays dead", URL != old and phone("GET", "now", url=old)[0] == 404); [phone("GET", "now", url=old, who="127.0.0.6") for _ in range(25)]; ok("an old page left open does not lock anyone out", phone("GET", "", who="127.0.0.6")[0] == 200)
wrong = URL[:-9] + "%08x/"; [phone("GET", "now", url=wrong % i, who="127.0.0.7") for i in range(22)]; ok("guessing does", phone("GET", "now", url=wrong % 99, who="127.0.0.7")[0] == 0); call("POST", "/v1/send", {"op": "end"})
link(); sets(send=False); ok("switched off: gone", until(lambda: send() is None, 2)); [call("DELETE", "/v1/activities/" + j["id"]) for j in call("GET", "/v1/activities") if j["icon"] == "phone"]
until(lambda: note("sendtext") is None or (call("POST", "/v1/open", {}), time.sleep(.8), call("POST", "/v1/test", {"press": "noteoff:sendtext"})) and note("sendtext") is None, 8); ok("the text can be put away", not note("sendtext"))
sets(**{k: was[k] for k in ("send", "shelf", "sendAsk", "sendFolder", "sendMinutes")}); call("POST", "/v1/close", {})
