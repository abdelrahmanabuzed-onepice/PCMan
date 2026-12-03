import http.server
import os
import secrets
import socketserver
import sys

PORT = 8787
TOKEN = sys.argv[1] if len(sys.argv) > 1 else secrets.token_hex(8)
FILES = {
    f"/{TOKEN}/PCMan_v1.24.2_Standalone_win-x64.exe": r"C:\Users\nuns\Desktop\PCMan\v1.24.2\PCMan_v1.24.2_Standalone_win-x64.exe",
    f"/{TOKEN}/PCMan_v1.24.2_Standalone_linux-x64": r"C:\Users\nuns\Desktop\PCMan\v1.24.2-Linux\PCMan_v1.24.2_Standalone_linux-x64",
}


class PrivateShareHandler(http.server.BaseHTTPRequestHandler):
    def do_HEAD(self):
        self._handle(send_body=False)

    def do_GET(self):
        self._handle(send_body=True)

    def _handle(self, send_body: bool):
        path = self.path.split("?", 1)[0]
        target = FILES.get(path)
        if not target or not os.path.isfile(target):
            self.send_response(404)
            self.end_headers()
            if send_body:
                self.wfile.write(b"Not found")
            return

        size = os.path.getsize(target)
        filename = os.path.basename(target)
        self.send_response(200)
        self.send_header("Content-Type", "application/octet-stream")
        self.send_header("Content-Disposition", f'attachment; filename="{filename}"')
        self.send_header("Content-Length", str(size))
        self.end_headers()
        if send_body:
            with open(target, "rb") as f:
                while chunk := f.read(1024 * 256):
                    self.wfile.write(chunk)

    def log_message(self, format, *args):
        pass


if __name__ == "__main__":
    socketserver.ThreadingTCPServer.allow_reuse_address = True
    with socketserver.ThreadingTCPServer(("127.0.0.1", PORT), PrivateShareHandler) as httpd:
        print(f"Serving private token /{TOKEN}/ on 127.0.0.1:{PORT}", flush=True)
        httpd.serve_forever()
