# Shows Blender renders in Finishbell: progress, time left, and each finished frame.
# Installed into Blender's startup scripts by Finishbell > Settings, and removed the same way.
# It only reads render state and talks to 127.0.0.1; it never changes your scene.

import json, os, queue, re, subprocess, sys, tempfile, threading, time, urllib.request
import bpy
from bpy.app.handlers import persistent

HOME = os.environ.get("FINISHBELL_HOME") or os.path.join(os.environ.get("LOCALAPPDATA", ""), "Finishbell")
SHOWABLE = {".png", ".jpg", ".jpeg", ".tif", ".tiff", ".webp", ".bmp"}
_box = queue.Queue()
_s = {}


def _worker():
    """Network calls stay off Blender's threads. Only the newest update matters, except for the last one."""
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
        req = urllib.request.Request("http://127.0.0.1:%d/v1/activities" % api["port"], json.dumps(body).encode(), {"Authorization": "Bearer " + api["token"], "Content-Type": "application/json"})
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))  # never through a proxy
        opener.open(req, timeout=2).close()
    except Exception:
        pass  # Finishbell is closed; rendering is none the worse for it


def _post(**k):
    k["id"] = _s.get("id", "blender-%d" % os.getpid())
    _box.put(k)


def _title():
    return os.path.splitext(os.path.basename(bpy.data.filepath))[0] or "Untitled render"


def _update(scene, force=False):
    now = time.time()
    if not _s or (not force and now - _s["sent"] < 0.3):
        return
    _s["sent"] = now
    if _s["anim"]:
        done, total = _s["done"], _s["total"]
        k = {"progress": min((done + _s["part"]) / total, 1.0), "detail": "Frame %d of %d" % (min(done + 1, total), total)}
    else:
        # On the first frame of the range this may be a still or the start of an animation, and Blender does not say
        # which. Show the samples then, but no percentage that would fall back once a second frame begins.
        unsure = not bpy.app.background and _s["frames"] == 0 and _s["total"] > 1 and scene.frame_current == scene.frame_start
        k = {"progress": None if unsure or not _s["part"] else _s["part"], "detail": _s["text"] or "Frame %d" % scene.frame_current}
    _post(title=_title(), icon="blender", state="running", **k)


def _again():
    """How to start this once more, should Windows restart in the middle of it. Never done without a click."""
    if os.environ.get("FINISHBELL_JOB"):
        return {}  # the wrapper knows the whole command
    if bpy.app.background:
        return {"again": {"command": subprocess.list2cmdline([bpy.app.binary_path] + sys.argv[1:]), "dir": os.getcwd(), "shell": "cmd"}}
    return {"again": {"open": bpy.data.filepath}} if bpy.data.filepath else {}


@persistent
def _init(scene, *_):
    r = scene.render
    _s.clear()
    # -a renders the range; from the interface a second frame or a written file tells us it is an animation.
    argv = sys.argv[:sys.argv.index("--")] if "--" in sys.argv else sys.argv
    anim = bpy.app.background and ("-a" in argv or "--render-anim" in argv)
    _s.update(id=os.environ.get("FINISHBELL_JOB") or "blender-%d" % os.getpid(), anim=anim, done=0, part=0.0, text="", frames=0, sent=0.0, shot=0.0,
              total=max(1, len(range(scene.frame_start, scene.frame_end + 1, max(1, scene.frame_step)))))
    _post(title=_title(), icon="blender", state="running", progress=None, detail="Preparing", pid=os.getpid(), **_again())


@persistent
def _pre(scene, *_):
    if not _s:
        return
    _s["part"] = 0.0
    if _s["frames"] > 0:
        _s["anim"] = True
    if _s["anim"] and not getattr(scene.render, "is_movie_format", False):
        _post(frame=scene.frame_current)  # single pictures can go on from here; a film file starts over
    _update(scene, True)


@persistent
def _stats(text, *_):
    if not _s or not isinstance(text, str):
        return
    m = re.search(r"Sample (\d+)/(\d+)", text)
    if m:
        _s["part"] = min(int(m[1]) / max(1, int(m[2])), 1.0)
        _s["text"] = "Sample %s of %s" % (m[1], m[2])
    _update(bpy.context.scene)


@persistent
def _post_frame(scene, *_):
    if _s:
        _s["frames"] += 1
        _s["done"] = min(_s["frames"], _s["total"])
        _s["part"] = 0.0


@persistent
def _write(scene, *_):
    if not _s:
        return
    # From the interface only animations write their frames by themselves.
    _s["anim"] = _s["anim"] or _s["frames"] > 1 or not bpy.app.background
    path = bpy.path.abspath(scene.render.frame_path(frame=scene.frame_current))
    if os.path.splitext(path)[1].lower() in SHOWABLE and os.path.exists(path):
        _post(preview=os.path.abspath(path), open=os.path.abspath(path))
    elif bpy.app.background and time.time() - _s["shot"] > 3:
        _s["shot"] = time.time()
        _snapshot()
    _update(scene, True)


def _snapshot():
    """For EXR and video output: a small copy of the frame, written through a throwaway scene's settings."""
    try:
        tmp = bpy.data.scenes.new("_finishbell")
        try:
            tmp.render.image_settings.file_format = "JPEG"
            path = os.path.join(tempfile.gettempdir(), "finishbell-%d.jpg" % os.getpid())
            bpy.data.images["Render Result"].save_render(path, scene=tmp)
            _post(preview=path)
        finally:
            bpy.data.scenes.remove(tmp)
    except Exception:
        pass


def _end(state, **k):
    if not _s:
        return
    _post(state=state, **k)
    _s.clear()
    _drain()


def _drain():
    """Give the last message a moment before a background Blender exits."""
    t = time.time()
    while _box.unfinished_tasks and time.time() - t < 2:
        time.sleep(0.02)


@persistent
def _complete(scene, *_):
    # Under "finishbell blender ..." the wrapper reports the end, because it also sees a crash.
    if os.environ.get("FINISHBELL_JOB"):
        _update(scene, True)
        _s.clear()
        _drain()
        return
    _end("done")


@persistent
def _cancel(scene, *_):
    _end("failed", detail="Cancelled")


HANDLERS = {"render_init": _init, "render_pre": _pre, "render_post": _post_frame, "render_write": _write, "render_stats": _stats, "render_complete": _complete, "render_cancel": _cancel}


def register():
    unregister()  # also drops a second copy when both the wrapper and the startup folder load this file
    for name, fn in HANDLERS.items():
        h = getattr(bpy.app.handlers, name, None)
        if h is not None:
            h.append(fn)
    if not any(t.name == "finishbell" and t.is_alive() for t in threading.enumerate()) or not globals().get("_started"):
        globals()["_started"] = True
        threading.Thread(target=_worker, name="finishbell", daemon=True).start()


def unregister():
    for name in HANDLERS:
        h = getattr(bpy.app.handlers, name, None)
        if h is not None:
            for f in [f for f in h if getattr(f, "__module__", "") == __name__ or getattr(f, "__code__", None) and f.__code__.co_filename.endswith("finishbell_progress.py")]:
                h.remove(f)


if __name__ in ("__main__", "<run_path>"):
    register()
