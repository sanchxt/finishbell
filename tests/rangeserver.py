"""Static server with Range support, so a browser can seek inside audio files."""
import os, re, sys
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
class H(SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        p = self.translate_path(self.path); m = re.match(r"bytes=(\d+)-(\d*)", self.headers.get("Range", ""))
        if not m or not os.path.isfile(p): return super().do_GET()
        n = os.path.getsize(p); a = int(m[1]); b = int(m[2] or n - 1)
        self.send_response(206); self.send_header("Content-Type", self.guess_type(p)); self.send_header("Accept-Ranges", "bytes")
        self.send_header("Content-Range", f"bytes {a}-{b}/{n}"); self.send_header("Content-Length", str(b - a + 1)); self.end_headers()
        with open(p, "rb") as f: pass
        with open(p, "rb") as f:
            f.seek(a)
            try: self.wfile.write(f.read(b - a + 1))
            except ConnectionError: pass
os.chdir(sys.argv[1]); ThreadingHTTPServer(("127.0.0.1", int(sys.argv[2])), H).serve_forever()
