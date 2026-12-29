"""A stand-in for the model behind Claude Code and Codex, on this PC only. It asks for one harmless command, then finishes."""
import json, sys, time, threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
CMD = "node -e \"require('fs').writeFileSync('ran.txt','yes')\""
LOG = open(sys.argv[2], "a", encoding="utf-8") if len(sys.argv) > 2 else None
def log(*a): LOG and (LOG.write(" ".join(map(str, a)) + "\n"), LOG.flush())
class H(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    def log_message(s, *a): pass
    def j(s, o, code=200): b = json.dumps(o).encode(); s.send_response(code); s.send_header("content-type", "application/json"); s.send_header("content-length", str(len(b))); s.end_headers(); s.wfile.write(b)
    def do_GET(s): log("GET", s.path); s.j({"data": [], "models": [], "object": "list"})
    def do_HEAD(s): s.send_response(200); s.send_header("content-length", "0"); s.end_headers()
    def do_POST(s):
        raw = s.rfile.read(int(s.headers.get("content-length") or 0))
        if s.headers.get("content-encoding") == "zstd":
            try: import zstandard; raw = zstandard.ZstdDecompressor().stream_reader(raw).read()
            except ImportError: log("zstd body")
        try: b = json.loads(raw)
        except Exception: b = {}
        log("POST", s.path, "tools", [t.get("name") or t.get("type") for t in b.get("tools", [])][:40])
        if "count_tokens" in s.path: return s.j({"input_tokens": 10})
        if "/messages" in s.path: return s.claude(b)
        if s.path.endswith("/responses"): return s.codex(b)
        s.j({})
    def sse(s, evs):
        s.send_response(200); s.send_header("content-type", "text/event-stream"); s.send_header("connection", "close"); s.end_headers()
        for n, d in evs: s.wfile.write(f"event: {n}\ndata: {json.dumps(d)}\n\n".encode()); s.wfile.flush()
        s.close_connection = True
    def claude(s, b):
        names = [t.get("name") for t in b.get("tools", [])]; last = json.dumps(b.get("messages", [{}])[-1]); alltext = json.dumps(b.get("messages", []))
        use = None
        if "tool_result" in last: log("  result:", last[-600:])
        elif "Bash" in names or "PowerShell" in names:
            if "ZQUESTION" in alltext and "AskUserQuestion" in names: use = ("AskUserQuestion", {"questions": [{"question": "Which colour should the button be?", "header": "Colour", "multiSelect": False, "options": [{"label": "Black", "description": "Calm and quiet"}, {"label": "White", "description": "Bright and open"}]}]})
            else: use = ("Bash" if "Bash" in names else "PowerShell", {"command": CMD, "description": "Write a small marker file"})
        if use: block, deltas, stop = {"type": "tool_use", "id": "toolu_%d" % time.time_ns(), "name": use[0], "input": {}}, [{"type": "input_json_delta", "partial_json": json.dumps(use[1])}], "tool_use"
        else: block, deltas, stop = {"type": "text", "text": ""}, [{"type": "text_delta", "text": "All done. The marker file step is finished."}], "end_turn"
        msg = {"id": "msg_%d" % time.time_ns(), "type": "message", "role": "assistant", "model": b.get("model", "m"), "content": [], "stop_reason": None, "stop_sequence": None, "usage": {"input_tokens": 10, "output_tokens": 1}}
        if not b.get("stream"): return s.j({**msg, "content": [{"type": "text", "text": "ok"}], "stop_reason": "end_turn"})
        s.sse([("message_start", {"type": "message_start", "message": msg}), ("content_block_start", {"type": "content_block_start", "index": 0, "content_block": block})] +
              [("content_block_delta", {"type": "content_block_delta", "index": 0, "delta": d}) for d in deltas] +
              [("content_block_stop", {"type": "content_block_stop", "index": 0}), ("message_delta", {"type": "message_delta", "delta": {"stop_reason": stop, "stop_sequence": None}, "usage": {"output_tokens": 20}}), ("message_stop", {"type": "message_stop"})])
    def codex(s, b):
        inp = b.get("input", []); last = inp[-1] if inp else {}; rid = "resp_%d" % time.time_ns(); tools = {t.get("name"): t for t in b.get("tools", []) if t.get("name")}
        item = {"type": "message", "id": "msg_1", "role": "assistant", "content": [{"type": "output_text", "text": "All done. The marker file step is finished."}]}
        if "output" in str(last.get("type")): log("  result:", json.dumps(last)[:600])
        else:
            for n in ("exec_command", "shell_command", "shell"):
                if n in tools:
                    log("  schema", json.dumps(tools[n])[:1500]); props = tools[n].get("parameters", {}).get("properties", {}); a = {"cmd" if "cmd" in props else "command": CMD if n != "shell" else ["powershell", "-c", CMD]}
                    if "justification" in props: a["justification"] = "Write a small marker file"
                    if "sandbox_permissions" in props: a["sandbox_permissions"] = "require_escalated"
                    item = {"type": "function_call", "id": "fc_1", "call_id": "call_%d" % time.time_ns(), "name": n, "arguments": json.dumps(a)}; break
        r = {"id": rid, "object": "response", "status": "in_progress", "output": []}
        s.sse([("response.created", {"type": "response.created", "response": r}), ("response.output_item.added", {"type": "response.output_item.added", "output_index": 0, "item": item}),
               ("response.output_item.done", {"type": "response.output_item.done", "output_index": 0, "item": item}),
               ("response.completed", {"type": "response.completed", "response": {**r, "status": "completed", "output": [item], "usage": {"input_tokens": 10, "input_tokens_details": {"cached_tokens": 0}, "output_tokens": 5, "output_tokens_details": {"reasoning_tokens": 0}, "total_tokens": 15}}})])
if __name__ == "__main__": ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1])), H).serve_forever()
