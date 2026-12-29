# Shows ComfyUI's work in Finishbell: progress, the picture while it forms, and the finished image.
# Installed into ComfyUI's custom_nodes by Finishbell > Settings, and removed the same way.
# It adds no nodes and changes no results: it listens to the messages ComfyUI already sends to its own page,
# and talks only to 127.0.0.1.

import json, logging, os, queue, tempfile, threading, time, urllib.request

NODE_CLASS_MAPPINGS = {}
HOME = os.environ.get("FINISHBELL_HOME") or os.path.join(os.environ.get("LOCALAPPDATA", ""), "Finishbell")
SHOWABLE = (".png", ".jpg", ".jpeg", ".webp", ".bmp")
_box = queue.Queue()
_s = {}


def _worker():
    """Network calls and picture files stay off ComfyUI's threads. Only the newest update matters, except for the last one."""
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


def _send(body):
    try:
        with open(os.path.join(HOME, "api.json"), encoding="utf-8") as f:
            api = json.load(f)
        picture = body.pop("picture", None)
        if picture is not None:
            path = os.path.join(tempfile.gettempdir(), "finishbell-comfy-%d.jpg" % os.getpid())
            small = picture.convert("RGB")
            small.thumbnail((640, 640))
            small.save(path, quality=85)
            body["preview"] = path
        req = urllib.request.Request("http://127.0.0.1:%d/v1/activities" % api["port"], json.dumps(body).encode(), {"Authorization": "Bearer " + api["token"], "Content-Type": "application/json"})
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))  # never through a proxy
        opener.open(req, timeout=2).close()
    except Exception:
        pass  # Finishbell is closed; the image is none the worse for it


def _post(**k):
    _box.put({"id": "comfyui-%d" % os.getpid(), **k})


def _sampler(node):
    kind = str(node.get("class_type", ""))
    return "ampler" in kind and "Select" not in kind and "Preview" not in kind and any(k in node.get("inputs", {}) for k in ("steps", "sigmas", "latent_image", "latent"))


def _title(prompt):
    """The name given to the saved file says more than "ComfyUI", when there is one."""
    for n in prompt.values():
        p = n.get("inputs", {}).get("filename_prefix")
        if isinstance(p, str):
            p = p.replace("\\", "/").rstrip("/").split("/")[-1].strip("_- ")
            if p and "%" not in p and p.lower() != "comfyui":
                return p
    return "ComfyUI"


def _start(prompt):
    _s.clear()
    _s.update(prompt=prompt, samplers={k for k, n in prompt.items() if _sampler(n)}, seen=set(), over=set(), node=None, at=0.0, best=0.0)
    _post(title=_title(prompt), icon="image", state="running", progress=None, detail="Preparing", pid=os.getpid())


def _say(node, value, top, picture=None):
    now = time.monotonic()
    if not _s or (now - _s["at"] < 0.25 and value < top):
        return
    _s["at"] = now
    # Nearly all the time goes into sampling, so that is what the bar measures. Without a sampler it counts the steps of the workflow.
    s, part = _s["samplers"], value / top if top else 0
    base = str(node).split(":")[0].split(".")[0]
    if s:
        p = (len(_s["over"] & s) + (part if base in s and base not in _s["over"] else 0)) / len(s)
    else:
        p = (len(_s["over"]) + part) / max(1, len(_s["prompt"]))
    _s["best"] = p = max(_s["best"], min(p, 1.0))
    k = {"picture": picture} if picture is not None else {}
    if top > 1:
        k["detail"] = "Step %d of %d" % (value, top)
    _post(state="running", progress=p if p > 0 else None, **k)


def _heard(event, data):
    if not _s:
        return
    if event == "progress":
        _say(data.get("node"), data.get("value", 0), data.get("max", 0))
    elif event == "progress_state":
        for i, n in data.get("nodes", {}).items():
            if n.get("state") == "finished":
                _s["over"].add(str(n.get("display_node_id") or i))
    elif event == "executing" and data.get("node") is not None:
        if _s["node"] is not None:
            _s["over"].add(str(_s["node"]))
        _s["node"] = data["node"]
        kind = _s["prompt"].get(str(data["node"]), {})
        name = (kind.get("_meta") or {}).get("title") or kind.get("class_type")
        if name:
            _post(state="running", detail=str(name)[:60])
    elif event == "execution_cached":
        _s["samplers"] -= set(map(str, data.get("nodes", [])))
        _s["over"] |= set(map(str, data.get("nodes", [])))
    elif not isinstance(event, str):  # a picture of the image so far: (format, image, size), newer versions add where it came from
        while isinstance(data, tuple) and data and isinstance(data[0], tuple):
            data = data[0]
        if isinstance(data, tuple) and len(data) > 1 and hasattr(data[1], "thumbnail"):
            now = time.monotonic()
            if now - _s.get("pic", 0) > 0.6:
                _s["pic"] = now
                _post(state="running", picture=data[1].copy())


def _made(result):
    """The last saved picture, or the last thing saved at all."""
    import folder_paths
    any_file = image = None
    for out in ((result or {}).get("outputs") or {}).values():
        for files in out.values():
            for f in files if isinstance(files, (list, tuple)) else ():
                if not isinstance(f, dict) or "filename" not in f:
                    continue
                path = os.path.abspath(os.path.join(folder_paths.get_directory_by_type(f.get("type") or "output") or "", f.get("subfolder") or "", f["filename"]))
                if os.path.isfile(path):
                    any_file = path if f.get("type") == "output" or any_file is None else any_file
                    if path.lower().endswith(SHOWABLE):
                        image = path
    return any_file, image


def _end(executor, server):
    k = {}
    for event, data in reversed(getattr(executor, "status_messages", [])):
        if event == "execution_interrupted":
            _post(state="failed", detail="Stopped")
            _s.clear()
            return
        if event == "execution_error":
            _post(state="failed", detail=("%s: %s" % (data.get("node_type", ""), str(data.get("exception_message", "")).strip().split("\n")[0]))[:160])
            _s.clear()
            return
    any_file, image = _made(getattr(executor, "history_result", None))
    if any_file:
        k["open"] = any_file
    if image:
        k["preview"] = image
    try:
        left = server.prompt_queue.get_tasks_remaining() - 1
        if left > 0:
            k["note"] = "%d more waiting" % left
    except Exception:
        pass
    _post(state="done", **k)
    _s.clear()


def _listen():
    import execution
    from server import PromptServer
    send, run = PromptServer.send_sync, execution.PromptExecutor.execute

    def send_sync(self, event, data, sid=None):
        try:
            _heard(event, data)
        except Exception:
            logging.debug("finishbell", exc_info=True)
        return send(self, event, data, sid)

    def execute(self, prompt, *a, **k):
        try:
            _start(prompt)
        except Exception:
            logging.debug("finishbell", exc_info=True)
        try:
            return run(self, prompt, *a, **k)
        finally:
            try:
                _end(self, self.server)
            except Exception:
                logging.debug("finishbell", exc_info=True)

    PromptServer.send_sync, execution.PromptExecutor.execute = send_sync, execute
    threading.Thread(target=_worker, name="finishbell", daemon=True).start()


try:
    _listen()
except Exception as e:  # a version of ComfyUI that is laid out differently must still start
    logging.warning("Finishbell could not follow this version of ComfyUI: %s", e)
