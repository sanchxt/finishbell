# Shows Unreal's Movie Render Queue in Finishbell: progress, frames, the shot, and the newest finished frame.
# Installed into Documents/UnrealEngine/Python by Finishbell > Settings, and removed the same way.
# It only looks at the render while it runs and talks to 127.0.0.1; it never changes your project.

import json, os, queue, threading, time, urllib.request
import unreal

HOME = os.environ.get("FINISHBELL_HOME") or os.path.join(os.environ.get("LOCALAPPDATA", ""), "Finishbell")
SHOWABLE = (".png", ".jpg", ".jpeg", ".bmp")
_box = queue.Queue()
_s = {}
_next = 0.0


def _worker():
    """Network calls and folder listings stay off the editor's thread. Only the newest update matters, except for the last one."""
    while True:
        items = [_box.get()]
        while not _box.empty():
            items.append(_box.get())
        merged = {}
        for i in items:
            merged.update(i)
            if i.get("state") in ("done", "failed"):
                _send(merged)
                merged = {}
        if merged:
            _send(merged)
        for _ in items:
            _box.task_done()


def _send(body):
    try:
        with open(os.path.join(HOME, "api.json"), encoding="utf-8") as f:
            api = json.load(f)
        folder, since = body.pop("folder", None), body.pop("since", 0)
        newest = _newest(folder, since) if folder else None
        if newest:
            body["preview"] = body["open"] = newest
        req = urllib.request.Request("http://127.0.0.1:%d/v1/activities" % api["port"], json.dumps(body).encode(), {"Authorization": "Bearer " + api["token"], "Content-Type": "application/json"})
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))  # never through a proxy
        opener.open(req, timeout=2).close()
    except Exception:
        pass  # Finishbell is closed; rendering is none the worse for it


def _newest(folder, since):
    """The last picture this render wrote. Looks at most three folders deep and never at more than a few thousand names."""
    best, when, left = None, since, 5000
    todo = [(folder, 0)]
    while todo and left > 0:
        d, depth = todo.pop()
        try:
            for e in os.scandir(d):
                left -= 1
                if left <= 0:
                    break
                if e.is_dir():
                    if depth < 3:
                        todo.append((e.path, depth + 1))
                elif e.name.lower().endswith(SHOWABLE):
                    t = e.stat().st_mtime
                    if t > when and time.time() - t > 0.3:  # the newest one may still be half written
                        best, when = e.path, t
        except OSError:
            pass
    return best


def _post(**k):
    k["id"] = "unreal-%d" % os.getpid()
    _box.put(k)


def _live(kind):
    """Every object of this class that is in use, leaving out Unreal's own templates."""
    try:
        return [o for o in unreal.ObjectIterator(kind) if not o.get_name().startswith("Default__")]
    except Exception:
        return []


def _job(executor):
    """The job being rendered: the first that is under way, whether it came from the queue window or from a script."""
    try:
        jobs = list(unreal.get_editor_subsystem(unreal.MoviePipelineQueueSubsystem).get_queue().get_jobs())
    except Exception:
        jobs = []
    if not any(0 < j.get_status_progress() < 1 for j in jobs):
        jobs += [j for j in _live(unreal.MoviePipelineExecutorJob) if j not in jobs]
    under = [j for j in jobs if 0 < j.get_status_progress() < 1]
    return (under or [None])[0], jobs


def _folder(job):
    """Where the frames go, up to the first part of the path that changes from shot to shot."""
    try:
        path = job.get_configuration().find_setting_by_class(unreal.MoviePipelineOutputSetting).output_directory.path
    except Exception:
        path = ""
    root = unreal.Paths.convert_relative_path_to_full(unreal.Paths.project_dir())
    path = (path or "{project_dir}/Saved/MovieRenders").replace("{project_dir}", root).split("{")[0]
    path = os.path.normpath(path)
    return path if len(path) > 3 and os.path.isdir(path) else None


def _frames():
    """(finished, all) for the pipeline that is producing frames now."""
    for name, lib in (("MoviePipeline", "MoviePipelineLibrary"), ("MovieGraphPipeline", "MovieGraphLibrary")):
        kind, lib = getattr(unreal, name, None), getattr(unreal, lib, None)
        if kind is None or not hasattr(lib, "get_overall_output_frames"):
            continue
        for p in _live(kind):
            try:
                a = lib.get_overall_output_frames(p)
                if a and a[1] > 0:
                    return a
            except Exception:
                pass
    return None


def _tick(_delta):
    global _next
    now = time.monotonic()
    if now < _next:
        return
    _next = now + (0.5 if _s else 1.0)
    try:
        sub = unreal.get_editor_subsystem(unreal.MoviePipelineQueueSubsystem)
        ex = sub.get_active_executor() if sub and sub.is_rendering() else None
        if ex is None:
            if _s:
                _end()
            return
        if not _s:
            _s.update(at=time.time(), best=0.0, job=None, bad=False, title="Unreal render")
            ex.on_executor_errored_delegate.add_callable(_failed)
            ex.on_executor_finished_delegate.add_callable(_finished)
            _post(title=_s["title"], icon="render", state="running", progress=None, detail="Preparing", pid=os.getpid())
        job, jobs = _job(ex)
        if job is None:
            return
        name = str(job.job_name) or "Unreal render"
        if name != _s["job"]:
            _s.update(job=name, best=0.0, folder=_folder(job))
        n = max(_s["best"], min(1.0, float(job.get_status_progress())))
        _s["best"] = n
        f, k = _frames(), {}
        detail = "Frame %d of %d" % (min(f[0] + 1, f[1]), f[1]) if f else ""
        mine = [j for j in jobs if j.is_enabled()] if hasattr(job, "is_enabled") else jobs
        if job in mine and len(mine) > 1:
            detail += ("  ·  " if detail else "") + "job %d of %d" % (mine.index(job) + 1, len(mine))
        if _s.get("folder"):
            k = {"folder": _s["folder"], "since": _s["at"] - 1}
        _post(title=name, icon="render", state="running", progress=n if n > 0 else None, detail=detail or "Rendering", pid=os.getpid(), **k)
    except Exception as e:
        if not _s.get("told"):
            _s["told"] = True
            unreal.log("Finishbell: " + str(e))


def _failed(_executor, _pipeline, fatal, text):
    if _s:
        _s["bad"] = str(text)[:160] or "The render stopped with an error"


def _finished(_executor, success):
    if _s and not success and not _s["bad"]:
        _s["bad"] = "Cancelled"


def _end():
    k = {"folder": _s["folder"], "since": _s["at"] - 1} if _s.get("folder") else {}
    if _s["bad"]:
        _post(state="failed", detail=_s["bad"], **k)
    else:
        _post(state="done", **k)
    _s.clear()


def _bye():
    if _s:
        _end()
    t = time.time()
    while _box.unfinished_tasks and time.time() - t < 2:
        time.sleep(0.02)


def start():
    if getattr(unreal, "_finishbell", None) or not hasattr(unreal, "MoviePipelineQueueSubsystem"):
        return  # already on, or this project does not use the Movie Render Queue
    unreal._finishbell = unreal.register_slate_post_tick_callback(_tick)
    unreal.register_python_shutdown_callback(_bye)
    threading.Thread(target=_worker, name="finishbell", daemon=True).start()


start()
