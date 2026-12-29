# Shows Houdini's renders in Finishbell: progress, frames, and the newest finished picture.
# Houdini finds this folder through the package file that Finishbell > Settings puts into your packages folder, and removes the same way.
# It only listens to render events and talks to 127.0.0.1; it never changes your scene.

import json, os, threading, time
try:
    import queue
    import urllib.request as web
except ImportError:  # Houdini builds with Python 2
    import Queue as queue
    import urllib2 as web
import hou

HOME = os.environ.get("FINISHBELL_HOME") or os.path.join(os.environ.get("LOCALAPPDATA", ""), "Finishbell")
SHOWABLE = (".png", ".jpg", ".jpeg", ".tif", ".tiff", ".bmp")
PICTURES = ("picture", "vm_picture", "outputimage", "ar_picture", "RS_outputFileNamePrefix", "copoutput", "sopoutput", "file", "filename", "lopoutput")
_box = queue.Queue()
_s = {}
_heard = set()


def _worker():
    """Network calls stay off Houdini's threads. Only the newest update matters, except for the last one."""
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
        with open(os.path.join(HOME, "api.json")) as f:
            api = json.load(f)
        req = web.Request("http://127.0.0.1:%d/v1/activities" % api["port"], json.dumps(body).encode("utf-8"), {"Authorization": "Bearer " + str(api["token"]), "Content-Type": "application/json"})
        web.build_opener(web.ProxyHandler({})).open(req, timeout=2).close()  # never through a proxy
    except Exception:
        pass  # Finishbell is closed; rendering is none the worse for it


def _post(**k):
    k["id"] = "houdini-%d" % os.getpid()
    _box.put(k)


def _drain():
    """Give the last message a moment before a background Houdini exits."""
    t = time.time()
    while _box.unfinished_tasks and time.time() - t < 2:
        time.sleep(0.02)


def _frames(node):
    try:
        if node.parm("trange") is not None and node.parm("trange").eval() == 0:
            return 1
        a, b, step = node.parmTuple("f").eval()
        return max(1, int((b - a) / (step or 1)) + 1)
    except Exception:
        return 1


def _made(node, when):
    for p in PICTURES:
        parm = node.parm(p)
        if parm is None:
            continue
        try:
            path = os.path.abspath(parm.evalAsStringAtTime(when))
        except Exception:
            continue
        if os.path.isfile(path):
            return path
    return None


def _event(node, kind, when):
    try:
        T = hou.ropRenderEventType
        if kind == T.PreRender:
            if _s:  # a render that another one depends on; the outer one is what you are waiting for
                _s["depth"] += 1
                return
            _s.update(node=node.path(), total=_frames(node), done=0, depth=0, name=os.path.splitext(hou.hipFile.basename())[0])
            _post(title="%s  %s" % (_s["name"], node.name()), icon="render", state="running", progress=None, detail="Preparing", pid=os.getpid())
        elif not _s:
            return
        elif kind == T.PostFrame and node.path() == _s["node"]:
            _s["done"] = min(_s["done"] + 1, _s["total"])
            k = {}
            made = _made(node, when)
            if made:
                k["open"] = made
                if made.lower().endswith(SHOWABLE):
                    k["preview"] = made
            _post(state="running", progress=_s["done"] / float(_s["total"]), detail="Frame %d of %d" % (_s["done"], _s["total"]), **k)
        elif kind == T.PostRender:
            if _s["depth"] > 0 and node.path() != _s["node"]:
                _s["depth"] -= 1
                return
            _post(state="done")
            _s.clear()
            if not hou.isUIAvailable():
                _drain()
    except Exception:
        pass


def _listen(*_):
    """Render events belong to single nodes, so every output node is asked once."""
    try:
        for kind in hou.ropNodeTypeCategory().nodeTypes().values():
            for node in kind.instances():
                key = node.sessionId()
                if key not in _heard and hasattr(node, "addRenderEventCallback"):
                    node.addRenderEventCallback(_event)
                    _heard.add(key)
    except Exception:
        pass


_last = [0.0]


def _now_and_then():
    if time.time() - _last[0] > 3:
        _last[0] = time.time()
        _listen()


def _file(event):
    if event in (hou.hipFileEventType.AfterLoad, hou.hipFileEventType.AfterMerge, hou.hipFileEventType.AfterClear):
        _listen()


def start():
    if getattr(hou, "_finishbell", False):
        return
    hou._finishbell = True
    t = threading.Thread(target=_worker, name="finishbell")
    t.daemon = True
    t.start()
    hou.hipFile.addEventCallback(_file)
    _listen()


def window():
    """New output nodes are found while you work; Houdini calls this only when it has a window."""
    hou.ui.addEventLoopCallback(_now_and_then)
