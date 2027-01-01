"""Reading calendars: the odd things real ones contain, and random repeating events compared with the dateutil library.
usage: ics.py [seed]   The random part needs a Python that has dateutil."""
import random
from datetime import datetime, timedelta, timezone
from mw import *
ok = lambda n, v, x="": print(("PASS " if v else "FAIL ") + n, "" if v else x, flush=True)
cal = lambda *ev, head="": "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + head + "".join("BEGIN:VEVENT\r\n" + "\r\n".join(e) + "\r\nEND:VEVENT\r\n" for e in ev) + "END:VCALENDAR\r\n"
read = lambda t, a, b: call("POST", "/v1/test", {"ics": t, "from": a, "to": b})
ev = lambda *a, **k: read(cal(*a, head=k.get("head", "")), k.get("a", "2027-01-01T00:00:00Z"), k.get("b", "2027-02-01T00:00:00Z"))["events"]
e = ev(["UID:1", "SUMMARY:Stand-up\\, team", "DTSTART;TZID=Europe/Berlin:20270104T093000", "DTEND;TZID=Europe/Berlin:20270104T094500"]); ok("a time in another zone, and a comma", e and e[0][:3] == ["Stand-up, team", "2027-01-04T08:30:00", "2027-01-04T08:45:00"], e)
e = ev(["SUMMARY:Call", 'DTSTART;TZID="Pacific Standard Time":20270104T090000', "DURATION:PT1H30M"]); ok("Outlook's names for zones, and a length instead of an end", e and e[0][1:3] == ["2027-01-04T17:00:00", "2027-01-04T18:30:00"], e)
e = ev(["SUMMARY:A very long ti", " tle that goes on", "DTSTART:20270104T090000Z", "BEGIN:VALARM", "SUMMARY:Alarm", "DTSTART:20200101T000000Z", "TRIGGER:-PT10M", "END:VALARM"]); ok("broken lines, and an alarm inside", len(e) == 1 and e[0][0] == "A very long title that goes on", e)
e = ev(["SUMMARY:Holiday", "DTSTART;VALUE=DATE:20270105"]); ok("a whole day", e and e[0][1:4] == ["2027-01-05T00:00:00", "2027-01-06T00:00:00", True], e)
e = ev(["SUMMARY:Off", "DTSTART:20270104T090000Z", "STATUS:CANCELLED"]); ok("cancelled is left out", e == [], e)
W = ["UID:w", "SUMMARY:Weekly", "DTSTART;TZID=Europe/Berlin:20261201T100000", "DTEND;TZID=Europe/Berlin:20261201T110000", "RRULE:FREQ=WEEKLY;BYDAY=TU", "EXDATE;TZID=Europe/Berlin:20270112T100000"]
e = ev(W, ["UID:w", "SUMMARY:Moved", "RECURRENCE-ID;TZID=Europe/Berlin:20270119T100000", "DTSTART;TZID=Europe/Berlin:20270120T150000", "DTEND;TZID=Europe/Berlin:20270120T160000"]); ok("one left out, one moved", [x[:2] for x in e] == [["Weekly", "2027-01-05T09:00:00"], ["Moved", "2027-01-20T14:00:00"], ["Weekly", "2027-01-26T09:00:00"]], e)
e = ev(W[:4] + ["RRULE:FREQ=WEEKLY"], a="2027-03-20T00:00:00Z", b="2027-04-01T00:00:00Z"); ok("summer time keeps the clock time", [x[1] for x in e] == ["2027-03-23T09:00:00", "2027-03-30T08:00:00"], e)
e = ev(["SUMMARY:Old", "DTSTART:19990101T080000Z", "RRULE:FREQ=DAILY"], a="2027-01-01T00:00:00Z", b="2027-01-03T00:00:00Z"); ok("a series from long ago", len(e) == 2, e)
J = lambda *l: (ev(["SUMMARY:x", "DTSTART:20270104T090000Z", *l]) or [[""] * 5])[0][4]
ok("Meet", J("X-GOOGLE-CONFERENCE:https://meet.google.com/abc-defg-hij") == "https://meet.google.com/abc-defg-hij"); ok("Teams in the text", J("DESCRIPTION:Join here <https://teams.microsoft.com/l/meetup-join/19%3ameeting?x=1>\\nThanks") == "https://teams.microsoft.com/l/meetup-join/19%3ameeting?x=1", J("DESCRIPTION:Join here <https://teams.microsoft.com/l/meetup-join/19%3ameeting?x=1>\\nThanks")); ok("Zoom as the place", J("LOCATION:https://us02web.zoom.us/j/123?pwd=a") == "https://us02web.zoom.us/j/123?pwd=a")
ok("no button for other links", not any(map(J, ["DESCRIPTION:https://evil.example/zoom.us/j/1", "LOCATION:https://zoom.us.evil.example/j/1", "LOCATION:http://zoom.us/j/1", "LOCATION:https://zoom.us@evil.example/j/1", "LOCATION:https://notzoom.us/j/1"])))
for junk in ("", "BEGIN:VEVENT", "BEGIN:VCALENDAR\nBEGIN:VEVENT\nDTSTART:x\nRRULE:FREQ=\nEND:VEVENT", "BEGIN:VCALENDAR\nBEGIN:VEVENT\nDTSTART:99991231T000000Z\nRRULE:FREQ=YEARLY;INTERVAL=999999999\nDURATION:P999999999W\nEND:VEVENT", "END:VEVENT\nEND:X\n:\n;;;:::"): read(junk, "2027-01-01T00:00:00Z", "2027-02-01T00:00:00Z")
ok("rubbish does not break it", True)
try: from dateutil.rrule import rrulestr; from dateutil.zoneinfo import get_zonefile_instance
except ImportError: print("SKIP random repeating events: this Python has no dateutil"); sys.exit()
Z = get_zonefile_instance(); R = random.Random(int(sys.argv[1]) if len(sys.argv) > 1 else 7); D = ["MO", "TU", "WE", "TH", "FR", "SA", "SU"]; bad = n = 0; t0 = time.time()
while n < 400 and time.time() - t0 < 40:
    tz = R.choice(["Europe/Berlin", "America/New_York", "Asia/Kolkata", "Australia/Sydney"]); s = datetime(R.randint(2019, 2026), R.randint(1, 12), R.randint(1, 28), R.randint(4, 22), R.choice([0, 15, 30])); f = R.choice(["DAILY", "WEEKLY", "MONTHLY", "YEARLY"]); p = [f"FREQ={f}"]
    if R.random() < .4: p.append(f"INTERVAL={R.randint(2, 4)}")
    if f == "WEEKLY" and R.random() < .7: p.append("BYDAY=" + ",".join(R.sample(D, R.randint(1, 4))))
    if f == "WEEKLY" and R.random() < .3: p.append("WKST=" + R.choice(["SU", "MO"]))
    if f == "MONTHLY": p += R.choice([[], [f"BYDAY={R.choice([1, 2, 3, 4, -1, -2])}{R.choice(D)}"], ["BYMONTHDAY=" + ",".join(map(str, R.sample([1, 15, 28, 30, 31, -1], 2)))], ["BYDAY=MO,TU,WE,TH,FR", f"BYSETPOS={R.choice([1, -1])}"]])
    if f == "YEARLY": p += R.choice([[], [f"BYMONTH={R.randint(1, 12)}", f"BYDAY={R.choice([1, 2, -1])}{R.choice(D)}"], [f"BYMONTH={R.randint(1, 12)}"]])
    if f == "DAILY" and R.random() < .3: p.append("BYDAY=MO,TU,WE,TH,FR")
    k = R.random(); rule = ";".join(p)
    if k < .25: rule += f";COUNT={R.randint(3, 300)}"
    elif k < .5: rule += f";UNTIL={(s + timedelta(days=R.randint(100, 3000))):%Y%m%dT%H%M%SZ}"
    a = datetime(2026, 1, 1, tzinfo=timezone.utc) + timedelta(days=R.randint(0, 700)); b = a + timedelta(days=R.choice([2, 40, 400])); z = Z.get(tz)
    want = [d.astimezone(timezone.utc) for d in rrulestr("RRULE:" + rule, dtstart=s.replace(tzinfo=z)).between(a - timedelta(days=2), b + timedelta(days=2), inc=True)]; want = [f"{d:%Y-%m-%dT%H:%M:%S}" for d in want if a <= d < b]
    # By the standard the first one always counts, even when it does not fit the rule; dateutil leaves it out. Neither matters to calendars that are written correctly, so these are skipped.
    first = rrulestr("RRULE:" + rule, dtstart=s.replace(tzinfo=z))[0:1]
    if not first or first[0].replace(tzinfo=None) != s: continue
    got = [x[1] for x in read(cal(["SUMMARY:r", f"DTSTART;TZID={tz}:{s:%Y%m%dT%H%M%S}", "DURATION:PT30M", "RRULE:" + rule]), f"{a:%Y-%m-%dT%H:%M:%SZ}", f"{b:%Y-%m-%dT%H:%M:%SZ}")["events"]]; n += 1
    if got != want: bad += 1; bad < 4 and print("  ", tz, s, rule, a, b, "\n   got ", got[:6], len(got), "\n   want", want[:6], len(want))
ok(f"{n} random repeating events like the library has them", n > 100 and bad == 0, f"{bad} differ")
