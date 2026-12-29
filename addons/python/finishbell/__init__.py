"""Shows training runs and other long Python work in Finishbell, the island at the edge of your Windows screen.

    from finishbell import track, Job

    for batch in track(loader, "Training"):          # any loop
        ...

    with Job("Fine-tune") as job:                     # or by hand
        job.update(step / total, loss=loss, picture="samples/latest.png")

    from finishbell.huggingface import FinishbellCallback      # Trainer(..., callbacks=[FinishbellCallback()])
    from finishbell.lightning import FinishbellCallback        # Trainer(callbacks=[FinishbellCallback()])

It talks only to the Finishbell on this PC. When that is closed, or this is not Windows, every call does nothing.
"""
import atexit, json, os, queue, sys, threading, time, urllib.request

__all__ = ["Job", "track"]
_box = queue.Queue()
_lock = threading.Lock()
_on = False
_count = 0


def _worker():
    """Network calls stay off your thread. Only the newest update of each job matters, except for its last one."""
    while True:
        items = [_box.get()]
        while not _box.empty():
            items.append(_box.get())
        merged = {}
        for i in items:
            merged.setdefault(i["id"], {}).update(i)
        for body in merged.values():
            _send(body)
        for _ in items:
            _box.task_done()


def _send(body):
    try:
        home = os.environ.get("FINISHBELL_HOME") or os.path.join(os.environ.get("LOCALAPPDATA", ""), "Finishbell")
        with open(os.path.join(home, "api.json"), encoding="utf-8") as f:
            api = json.load(f)
        req = urllib.request.Request("http://127.0.0.1:%d/v1/activities" % api["port"], json.dumps(body).encode(), {"Authorization": "Bearer " + api["token"], "Content-Type": "application/json"})
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))  # never through a proxy
        opener.open(req, timeout=2).close()
    except Exception:
        pass  # Finishbell is closed; the work goes on


def _drain():
    """Give the last message a moment before Python exits."""
    t = time.time()
    while _box.unfinished_tasks and time.time() - t < 2:
        time.sleep(0.02)


def _value(v):
    try:
        v = float(v)
    except (TypeError, ValueError):
        return str(v)[:20]
    return "%.2e" % v if v and (abs(v) < 0.001 or abs(v) >= 100000) else ("%.4g" % v)


class Job:
    """One line in the island. Use it with ``with``, or call ``done()`` or ``fail()`` yourself."""

    def __init__(self, title=None, icon="train"):
        global _on, _count
        with _lock:
            _count += 1
            # Under "finishbell python train.py" there is a job for this script already; this one gives it better numbers.
            self._shared = bool(os.environ.get("FINISHBELL_JOB")) and _count == 1
            self.id = os.environ["FINISHBELL_JOB"] if self._shared else "py-%d-%d" % (os.getpid(), _count)
            if not _on and os.name == "nt":
                _on = True
                threading.Thread(target=_worker, name="finishbell", daemon=True).start()
                atexit.register(_drain)
        self.title = str(title or os.path.splitext(os.path.basename(sys.argv[0] or ""))[0] or "Python")
        self._last, self._over, self._detail = 0.0, False, ""
        self._post(title=self.title, icon=icon, state="running", progress=None, detail="Starting", pid=os.getpid())

    def _post(self, **k):
        if _on:
            _box.put(dict(k, id=self.id))

    def update(self, progress=None, detail=None, picture=None, eta=None, **numbers):
        """progress is 0 to 1. Anything else you name, such as loss=0.12, is shown next to the detail."""
        if self._over:
            return
        now = time.monotonic()
        if now - self._last < 0.25 and picture is None and (progress is None or progress < 1):
            return
        self._last = now
        parts = [str(detail)] if detail else []
        parts += ["%s %s" % (k.replace("_", " "), _value(v)) for k, v in numbers.items() if v is not None]
        k = {}
        if progress is not None:
            k["progress"] = max(0.0, min(1.0, float(progress)))
        if parts:
            k["detail"] = "  ·  ".join(parts)[:120]
        if picture:
            k["preview"] = os.path.abspath(picture)
        if eta is not None:
            k["eta"] = float(eta)
        self._post(title=self.title, state="running", **k)

    def done(self, open=None, note=None):
        """open is a file or folder that a click on the finished job opens."""
        self._finish("done", **{k: v for k, v in (("open", open and os.path.abspath(open)), ("note", note)) if v})

    def fail(self, why=""):
        self._finish("failed", detail=str(why)[:160])

    def _finish(self, state, **k):
        if self._over:
            return
        self._over = True
        if self._shared:  # the wrapper reports the end, because it also sees a crash
            k.pop("detail", None)
            if k:
                self._post(**k)
            return
        self._post(state=state, **k)

    def __enter__(self):
        return self

    def __exit__(self, kind, value, _):
        if kind is None:
            self.done()
        elif issubclass(kind, KeyboardInterrupt):
            self.fail("Stopped")
        else:
            self.fail("%s: %s" % (kind.__name__, value))
        return False


def track(items, title=None, total=None):
    """Goes through items as a plain ``for`` would, and shows how far it is."""
    if total is None:
        try:
            total = len(items)
        except TypeError:
            total = None
    with Job(title) as job:
        for i, x in enumerate(items):
            try:
                yield x
            except GeneratorExit:  # a break, or an error in the loop's body: a generator cannot tell which
                job.done(note="Ended at %d%s" % (i + 1, " of %d" % total if total else ""))
                raise
            job.update((i + 1) / total if total else None, "%d of %d" % (i + 1, total) if total else "%d done" % (i + 1))
