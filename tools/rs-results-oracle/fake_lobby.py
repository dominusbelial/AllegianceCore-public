#!/usr/bin/env python3
"""RS-H64 — the scripted fake lobby.

Serves one scenario's response script (a FIFO of rules per method+path),
records every ANSWERED request (method, path, content type, raw body bytes)
to a JSON file, and can delay, close-early or chunk answers. Shared by the
C# and Rust differential arms: both are pointed at one instance of this
server with the same script.
"""
import argparse
import json
import threading
from collections import deque
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlsplit


def load_script(path):
    with open(path) as handle:
        script = json.load(handle)
    queues = {}
    for rule in script["rules"]:
        key = (rule.get("method", "GET").upper(), rule["path"])
        queues.setdefault(key, deque()).append(rule)
    return queues


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    queues = None
    out_path = None
    lock = threading.Lock()
    counter = 0

    def log_message(self, *args):
        pass

    def _handle(self):
        parsed = urlsplit(self.path)
        length = int(self.headers.get("Content-Length") or 0)
        if (self.headers.get("Transfer-Encoding") or "").lower() == "chunked":
            # C#'s HttpClient posts some bodies chunked; reassemble them.
            body = b""
            while True:
                line = self.rfile.readline().strip()
                size = int(line.split(b";")[0], 16)
                if size == 0:
                    # Drain the optional trailer block.
                    while self.rfile.readline() not in (b"\r\n", b"\n", b""):
                        pass
                    break
                body += self.rfile.read(size)
                self.rfile.read(2)
        else:
            body = self.rfile.read(length) if length else b""
        rule = None
        with self.lock:
            queue = self.queues.get((self.command, parsed.path))
            if queue:
                rule = queue.popleft()
        if rule is None:
            rule = {"status": 404, "json": {"error": "no scripted answer"}}
        if rule.get("close"):
            # The outage step: read the request, answer nothing.
            self.close_connection = True
            return
        if rule.get("delay_ms"):
            import time

            time.sleep(rule["delay_ms"] / 1000.0)
        status = rule.get("status", 200)
        if "json" in rule:
            body_out = json.dumps(rule["json"], separators=(",", ":")).encode()
        else:
            body_out = rule.get("body", "").encode()
        answered = True
        if rule.get("chunked"):
            self.send_response_only(status)
            self.send_header("Transfer-Encoding", "chunked")
            self.end_headers()
            for piece in (body_out[:1], body_out[1:3], body_out[3:]):
                if piece:
                    self.wfile.write(b"%x\r\n%s\r\n" % (len(piece), piece))
            self.wfile.write(b"0\r\n\r\n")
            self.close_connection = True
            answered = self._record(body)
            return
        try:
            self.send_response(status)
            if body_out or status < 200 or status == 204:
                self.send_header("Content-Length", str(len(body_out)))
            self.send_header("Connection", "close")
            self.end_headers()
            if body_out:
                self.wfile.write(body_out)
            self.wfile.flush()
        except (BrokenPipeError, ConnectionResetError, OSError):
            # The client went away before the answer (the slow-response
            # timeout): nothing was answered, nothing is recorded.
            answered = False
        self.close_connection = True
        if answered:
            self._record(body)

    def _record(self, body):
        with self.lock:
            Handler.counter += 1
            record = {
                "n": Handler.counter,
                "method": self.command,
                "path": self.path,
                "content_type": self.headers.get("Content-Type"),
                "body": body.hex(),
            }
            with open(self.out_path, "a") as handle:
                handle.write(json.dumps(record) + "\n")
        return True

    do_GET = _handle
    do_POST = _handle
    do_DELETE = _handle


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--script", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--port", type=int, default=0)
    args = parser.parse_args()
    Handler.queues = load_script(args.script)
    Handler.out_path = args.out
    server = ThreadingHTTPServer(("127.0.0.1", args.port), Handler)
    server.daemon_threads = True
    port = server.server_address[1]
    print(json.dumps({"port": port}), flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()