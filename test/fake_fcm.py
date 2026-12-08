#!/usr/bin/env python3
"""Stand-in for Google's token and FCM endpoints, for test/e2e.sh only.

POST /token                       -> a fake access token
POST /v1/projects/<p>/messages:send -> 200, or 404 UNREGISTERED for token "gone-*"
Every message is appended as one JSON line to the log file given as argv[2].
"""
import json
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PORT, LOG = int(sys.argv[1]), sys.argv[2]


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def answer(self, code, body):
        data = json.dumps(body).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_POST(self):
        raw = self.rfile.read(int(self.headers.get("Content-Length", 0))).decode()
        if self.path == "/token":
            ok = "assertion=" in raw and raw.count(".") >= 2
            return self.answer(200 if ok else 400, {"access_token": "fake", "expires_in": 3600})
        if self.path.endswith("/messages:send"):
            if self.headers.get("Authorization") != "Bearer fake":
                return self.answer(401, {})
            msg = json.loads(raw)["message"]
            with open(LOG, "a") as f:
                f.write(json.dumps(msg) + "\n")
            if msg["token"].startswith("gone-"):
                return self.answer(404, {"error": {"status": "NOT_FOUND", "details": [{"errorCode": "UNREGISTERED"}]}})
            return self.answer(200, {"name": "projects/p/messages/1"})
        self.answer(404, {})


ThreadingHTTPServer(("0.0.0.0", PORT), Handler).serve_forever()
