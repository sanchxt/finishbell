"""The search: what is found, in which order, that it stays up to date, sums, timers and keys. Reads only .scratch/find-root. usage: find.py"""
import shutil
from mw import *
ROOT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), ".scratch", "find-root"); ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else str(x)[:400], flush=True)
def put(p, t="x", days=0):
    f = os.path.join(ROOT, p); os.makedirs(os.path.dirname(f), exist_ok=True); open(f, "w").write(t); os.utime(f, (time.time() - days * 86400,) * 2)
find = lambda **k: call("POST", "/v1/test", {"find": k}); rows = lambda: find()["rows"]
def ask(t, kind=None, want=None, s=4):
    """Types something anew and waits until the answer has settled."""
    call("POST", "/v1/search", {"text": t}); (find(kind=kind) if kind else None); end = time.time() + s; last = None
    while time.time() < end:
        r = find(); now = [x["id"] for x in r["rows"]]
        if r["text"] == t and r["answered"] and (want(r["rows"]) if want else now == last and now): return r["rows"]
        last = now; time.sleep(.12)
    r = find(); return r["rows"] if r["answered"] else [{"id": "old", "sort": "Old", "title": "an old answer", "what": ""}]
names = lambda r: [x["title"] for x in r if x["sort"] in ("File", "Folder")]
call("POST", "/v1/close"); shutil.rmtree(ROOT, ignore_errors=True); os.makedirs(ROOT)
put("Work/Invoice March.pdf", days=3); put("Work/old invoices/readme.txt", days=900); put("Work/reinvoiced.txt", days=3); put("node_modules/invoice/invoice.js"); put("Windows/invoice.dll"); put("Müller/Größe Übersicht.docx"); put("Photos/Sea.JPG", days=1); put("Photos/Hill.png", days=40); put("Photos/notes.txt"); put("Work/Plan (final) v2.docx"); put("日本/計画.txt"); put("Work/gone.txt"); put("Work/deep/er/still/treasure map.txt")
call("POST", "/v1/settings", {"search": True, "searchFiles": True, "searchSums": True, "searchDo": True, "searchLearn": True, "searchWeb": "google", "searchSkip": []}); call("POST", "/v1/search/forget"); call("POST", "/v1/search/again"); call("POST", "/v1/search", {"text": ""}); t = time.time()
while (find()["reading"] or find()["count"] < 20) and time.time() - t < 10: time.sleep(.1)
ok("the list is read", find()["count"] >= 20 and time.time() - t < 10, find())
r = ask("invoice", want=lambda r: "Invoice March.pdf" in names(r)); n = names(r); ok("own files first, tools last", n and n[0] == "Invoice March.pdf" and n.index("reinvoiced.txt") < n.index("invoice.js") and n.index("old invoices") < n.index("invoice.dll"), n)
ok("the web comes last and says so", r[-1]["sort"] == "Web" and "Google" in r[-1]["title"] and r[-1]["what"].endswith("q=invoice"), r[-1])
ok("the real name, with capitals", any(x["what"] == os.path.join(ROOT, "Work", "Invoice March.pdf") for x in r), r)
ok("words in any order, also of the folder", "treasure map.txt" in names(ask("map deep", want=lambda r: names(r)))); ok("other letters, without capitals", "Größe Übersicht.docx" in names(ask("größe", want=lambda r: names(r))) and "計画.txt" in names(ask("計画", want=lambda r: names(r))))
ok("the end of a name", set(names(ask(".docx", want=lambda r: names(r)))) == {"Größe Übersicht.docx", "Plan (final) v2.docx"}, names(rows()))
r = ask("", "Images", lambda r: len(names(r)) >= 2); ok("pictures, the newest first", names(r) == ["Sea.JPG", "Hill.png"], names(r)); ok("only folders", names(ask("work", "Folders", lambda r: names(r))) == ["Work"], names(rows()))
find(kind="All")
# Staying up to date, without the list being read again
call("POST", "/v1/close"); put("Work/Brand new thing.txt"); put("Fresh folder/inside it.txt"); os.remove(os.path.join(ROOT, "Work", "gone.txt")); os.rename(os.path.join(ROOT, "Work", "deep"), os.path.join(ROOT, "Moved away")); os.rename(os.path.join(ROOT, "Photos", "Hill.png"), os.path.join(ROOT, "Photos", "Mountain.png"))
ok("new files", "Brand new thing.txt" in names(ask("brand new", want=lambda r: names(r)))); ok("new folders and what is in them", "inside it.txt" in names(ask("inside it", want=lambda r: names(r)))); ok("deleted ones are gone", not names(ask("gone", s=1))); r = ask("treasure", want=lambda r: names(r)); ok("moved folders", any(x["what"].endswith(r"Moved away\er\still\treasure map.txt") for x in r), r); ok("new names", names(ask("mountain", want=lambda r: names(r))) == ["Mountain.png"] and not names(ask("hill", s=1)))
call("POST", "/v1/close"); time.sleep(5); ok("let go after a while", find()["count"] == 0, find()["count"]); ok("and back from the disk", "Brand new thing.txt" in names(ask("brand new", want=lambda r: names(r))))
# Nearly the right name
near = lambda t: [x["title"] for x in ask(t, want=lambda r: names(r), s=3) if x["sort"] in ("File", "Folder")]
for q, n in {"invocie": "Invoice March.pdf", "invoice mrach": "Invoice March.pdf", "invoise": "Invoice March.pdf", "tresure map": "treasure map.txt"}.items(): r = near(q); ok(f"{q} finds {n}", n in r, r)
r = near("invocie"); ok("not what tools keep for themselves", "invoice.js" not in r and "invoice.dll" not in r, r); ok("the right name needs no guessing", "reinvoiced.txt" in near("invoice")); ok("nothing like it: nothing", not near("qwertzuiop")); ok("four letters are not guessed", not near("sxea"))
# Sums, timers, settings, addresses
def first(t, sort):
    r = ask(t, want=lambda r: r and any(x["sort"] == sort for x in r), s=1.2); x = next((x for x in r if x["sort"] == sort), None); return x["title"] if x else None
for q, a in {"12*(3+4)": "84", "18% of 2400": "432", "2400 + 18%": "2,832", "0.1+0.2": "0.3", "2^10": "1,024", "-3^2": "-9", "sqrt(16)*2": "8", "5 miles in km": "8.04672 km", "72 f in c": "22.22222222 °C", "1 gb in mb": "1,000 MB", "90 min in h": "1.5 h", "3 x 4": "12", "1,000*2": "2,000", "1/0": None, "2026-12-31": None, "hello": None, "555-1234": "-679", "0 c in f": "32 °F", "100 kmh in mph": "62.13711922 mph"}.items(): got = first(q, "Sum"); ok(f"{q} = {a}", (got or "").replace("\u00a0", " ") == (a or "") or a and got and got.replace(",", "") == a.replace(",", ""), got)
for q, a in {"timer 10": "Start a timer for 10 minutes", "timer 5 tea": "Start a timer for 5 minutes", "1h 30m": "Start a timer for 1 hour 30 minutes", "20 min": "Start a timer for 20 minutes", "remind me in 20 minutes to call": "Start a timer for 20 minutes"}.items(): ok(q, first(q, "Do") == a, first(q, "Do"))
ok("10 alone is no timer", "timer" not in str(first("10", "Do")).lower()); ok("Windows settings", first("night light", "Page") == "Night light" and first("wallpaper", "Page") == "Background"); ok("actions", first("lock", "Do") == "Lock the PC"); ok("an address", first("example.com/a", "Web") == "Open example.com/a", rows()[:2]); ok("a file name is no address", "Open" not in str(first("notes.txt", "Web")))
r = ask("calculator", want=lambda r: any(x["sort"] == "App" for x in r), s=5); ok("apps", r[0]["sort"] == "App", r[:2]); r = ask("calcualtor", want=lambda r: any(x["sort"] == "App" for x in r)); ok("with a slip of the finger", r and r[0]["sort"] == "App", r[:2])
r = ask("down", want=lambda r: r); ok("Downloads for down", r[0]["title"] == "Downloads" and r[0]["sort"] == "Folder", r[:2]); ok("mute", ask("mute", want=lambda r: r)[0]["sort"] == "Do")
# Keys
ask("invoice", want=lambda r: len(names(r)) > 3); find(key=0x28); find(key=0x28); ok("arrow down", find()["at"] == 2, find()["at"]); find(key=0x26); ok("arrow up", find()["at"] == 1); [find(key=0x26) for _ in range(2)]; ok("round to the end", find()["at"] == len(find()["rows"]) - 1); find(key=9); ok("Tab", find()["kind"] == "Apps"); find(key=9, shift=True); ok("Shift Tab", find()["kind"] == "All")
ask(ROOT + "\\Ph", want=lambda r: names(r)); ok("a path", names(rows()) == ["Photos"], names(rows())); ask(ROOT + "\\Photos\\", want=lambda r: names(r)); ok("what is in a folder", names(rows()) == ["Mountain.png", "notes.txt", "Sea.JPG"], names(rows()))
# Learning: what was chosen for the same letters comes first the next time
ask("invoice", want=lambda r: len(names(r)) > 3); i = next(i for i, x in enumerate(rows()) if x["title"] == "reinvoiced.txt"); ok("a click opens it", call("POST", "/v1/test", {"press": f"find:{i}"})["pressed"]); time.sleep(.3); ok("and closes the search", not find()["on"] and not state()["open"]); r = ask("inv", want=lambda r: len(names(r)) > 3); ok("what you chose comes first next time", names(r)[0] == "reinvoiced.txt", names(r)); call("POST", "/v1/search/forget"); ok("until it is forgotten", names(ask("invoice", want=lambda r: len(names(r)) > 3))[0] == "Invoice March.pdf")
# Typing for real, into the text field
call("POST", "/v1/close"); call("POST", "/v1/search", {"text": ""}); find(typed="sea"); time.sleep(.6); ok("typing", find()["text"] == "sea" and "Sea.JPG" in names(rows()), find()["text"])
call("POST", "/v1/settings", {"searchSkip": [os.path.join(ROOT, "Photos")]}); time.sleep(1); ok("a folder can be left out", not names(ask("sea.jpg", s=1.5)), rows()); call("POST", "/v1/settings", {"searchSkip": [], "searchWeb": ""}); ok("without the web", all(x["sort"] != "Web" for x in ask("zzz", s=1)))
call("POST", "/v1/settings", {"search": False}); ok("switched off", not call("POST", "/v1/search", {"text": "a"})["open"]); call("POST", "/v1/settings", {"search": True, "searchWeb": "google"}); call("POST", "/v1/close")
