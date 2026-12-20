import hmac
import http.server
import os
import secrets
import socketserver
import stat
import sys

PORT = 8787
TOKEN = sys.argv[1] if len(sys.argv) > 1 else secrets.token_hex(8)
_DESKTOP_ROOT = os.path.join(os.path.expanduser("~"), "Desktop", "PCMan")
FILES = {
    "PCMan_v2.31.0_Standalone_win-x64.exe": os.path.join(
        _DESKTOP_ROOT, "v2.31.0", "PCMan_v2.31.0_Standalone_win-x64.exe"
    ),
    "PCMan_v2.31.0_Lite_win-x64.exe": os.path.join(
        _DESKTOP_ROOT, "v2.31.0", "PCMan_v2.31.0_Lite_win-x64.exe"
    ),
}


def _is_symlink_or_reparse(path: str) -> bool:
    try:
        if os.path.islink(path):
            return True
        st = os.lstat(path)
    except OSError:
        return True
    if stat.S_ISLNK(getattr(st, "st_mode", 0)):
        return True
    attrs = getattr(st, "st_file_attributes", 0)
    if attrs & 0x400:
        tag = getattr(st, "st_reparse_tag", 0)
        if tag in (0, 0xA0000003, 0xA000000C):
            return True
    return False


def _has_symlink_or_reparse_ancestor(path: str) -> bool:
    cur = os.path.abspath(path)
    while True:
        if _is_symlink_or_reparse(cur):
            return True
        parent = os.path.dirname(cur)
        if not parent or parent == cur:
            return False
        cur = parent


class PrivateShareHandler(http.server.BaseHTTPRequestHandler):
    def do_HEAD(self):
        self._handle(send_body=False)

    def do_GET(self):
        self._handle(send_body=True)

    def _send_security_headers(self):
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("X-Frame-Options", "DENY")
        self.send_header("Cache-Control", "no-store")

    def _handle(self, send_body: bool):
        raw_path = self.path.split("?", 1)[0].lstrip("/")
        parts = raw_path.split("/", 1)
        if len(parts) != 2 or not hmac.compare_digest(parts[0], TOKEN):
            self.send_response(404)
            self._send_security_headers()
            self.end_headers()
            if send_body:
                self.wfile.write(b"Not found")
            return

        target = FILES.get(parts[1])
        if not target or _has_symlink_or_reparse_ancestor(target) or not os.path.isfile(target):
            self.send_response(404)
            self._send_security_headers()
            self.end_headers()
            if send_body:
                self.wfile.write(b"Not found")
            return

        headers_sent = False
        try:
            size = os.path.getsize(target)
            with open(target, "rb") as f:
                self.send_response(200)
                self._send_security_headers()
                self.send_header("Content-Type", "application/octet-stream")
                filename = os.path.basename(target)
                self.send_header("Content-Disposition", f'attachment; filename="{filename}"')
                self.send_header("Content-Length", str(size))
                self.end_headers()
                headers_sent = True
                if send_body:
                    while chunk := f.read(1024 * 256):
                        self.wfile.write(chunk)
        except OSError:
            if not headers_sent:
                self.send_response(500)
                self._send_security_headers()
                self.end_headers()
                if send_body:
                    self.wfile.write(b"Read error")

    def log_message(self, format, *args):
        pass


if __name__ == "__main__":
    socketserver.ThreadingTCPServer.allow_reuse_address = True
    with socketserver.ThreadingTCPServer(("127.0.0.1", PORT), PrivateShareHandler) as httpd:
        print(f"Serving private token /{TOKEN}/ on 127.0.0.1:{PORT}", flush=True)
        httpd.serve_forever()
