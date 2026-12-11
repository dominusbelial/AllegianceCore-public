"""Synthetic loopback lobby/feed; record every ordered request, no accounts."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import threading


class Service:
    def __init__(self, feed=None):
        self.records = []
        owner = self

        class Handler(BaseHTTPRequestHandler):
            protocol_version = 'HTTP/1.1'

            def log_message(self, *args):
                pass

            def request(self):
                if 'chunked' in self.headers.get('Transfer-Encoding', '').lower():
                    chunks = []
                    while True:
                        size = int(self.rfile.readline().split(b';', 1)[0].strip(), 16)
                        if not size:
                            while self.rfile.readline().strip():
                                pass
                            break
                        chunks.append(self.rfile.read(size))
                        if self.rfile.read(2) != b'\r\n' or sum(map(len, chunks)) > 1024 * 1024:
                            raise ValueError('invalid synthetic request body')
                    raw = b''.join(chunks)
                else:
                    size = int(self.headers.get('Content-Length', '0'))
                    if size > 1024 * 1024:
                        raise ValueError('oversized synthetic request')
                    raw = self.rfile.read(size)
                owner.records.append(dict(method=self.command, path=self.path, body=json.loads(raw) if raw else None))
                if self.command == 'GET' and feed is not None:
                    path = feed / self.path.removeprefix('/feed/')
                    if path.is_file() and path.parent == feed:
                        payload, status = path.read_bytes(), 200
                    else:
                        payload, status = b'{}', 404
                elif self.command in ('POST', 'DELETE'):
                    payload, status = json.dumps(dict(id='h69b-public', token='synthetic-lobby-token')).encode() if self.command == 'POST' else b'{}', 200
                else:
                    payload, status = b'{}', 404
                self.send_response(status)
                self.send_header('Content-Length', str(len(payload)))
                self.send_header('Content-Type', 'application/json')
                self.end_headers()
                self.wfile.write(payload)

            do_POST = request
            do_DELETE = request
            do_GET = request

        self.server = ThreadingHTTPServer(('127.0.0.1', 0), Handler)
        self.server.daemon_threads = True
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()

    @property
    def url(self):
        return 'http://127.0.0.1:' + str(self.server.server_port) + '/'

    def close(self):
        self.server.shutdown(); self.server.server_close(); self.thread.join(timeout=2)
