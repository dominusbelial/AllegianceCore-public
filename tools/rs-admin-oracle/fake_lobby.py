#!/usr/bin/env python3
"""RS-H65 scripted fake lobby directory.

Records every answered request (method, path, content type, raw body bytes)
as JSONL and answers the directory protocol the server speaks:

* ``POST /api/servers/register`` → ``200 {"id": "srv-1", "token": "tok-1"}``
  (the only listing identity the arms ever see — synthetic);
* ``DELETE /api/servers/{id}?token=...`` → ``204`` (the clean-shutdown
  deregistration);
* anything else → ``404``.

Prints one JSON line ``{"port": N}`` on stdout once listening, then serves
until SIGTERM. No sleeps; single-threaded request loop.
"""
import argparse
import json
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer


class Handler(BaseHTTPRequestHandler):
    out = None

    def _record(self, body: bytes):
        record = {
            "method": self.command,
            "path": self.path,
            "content_type": self.headers.get("Content-Type", ""),
            "body": body.hex(),
        }
        with open(self.out, "a") as handle:
            handle.write(json.dumps(record) + "\n")

    def _reply(self, status: int, body: bytes = b"", content_type: str = "application/json"):
        self.send_response(status)
        if body:
            self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        if body:
            self.wfile.write(body)

    def do_POST(self):
        length = int(self.headers.get("Content-Length", "0"))
        body = self.rfile.read(length)
        self._record(body)
        if self.path == "/api/servers/register":
            self._reply(200, b'{"id":"srv-1","token":"tok-1"}')
        else:
            self._reply(404, b"{}")

    def do_DELETE(self):
        self._record(b"")
        if self.path.startswith("/api/servers/"):
            self._reply(204)
        else:
            self._reply(404, b"{}")

    def do_GET(self):
        self._record(b"")
        self._reply(200, b"[]")

    def log_message(self, *args):
        pass


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--out", required=True)
    args = parser.parse_args()
    Handler.out = args.out
    server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    print(json.dumps({"port": server.server_address[1]}), flush=True)
    server.serve_forever()


if __name__ == "__main__":
    main()