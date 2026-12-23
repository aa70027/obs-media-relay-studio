"""Verify policy headers and cancellation in the real Windows uploader."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
import subprocess
import sys
import tempfile
import threading
import time


def test(client):
    seen = []

    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def do_POST(self):
            self.rfile.read(int(self.headers['Content-Length']))
            if self.path == '/api/upload':
                assert self.headers['Authorization'] == 'Bearer policy-fixture'
                track = self.headers['X-Track']
                seen.append(track)
                if track == 'video':
                    assert self.headers['X-Video-Retention'] == '90'
                    time.sleep(2.2)  # Exceeds a watchdog tick for a segment older than buffer + old 30-second limit.
                else:
                    assert self.headers.get('X-Video-Retention') is None
                    assert self.headers['X-Archive-Only'] == '1'
            data = json.dumps({'accepted': True, 'accepted_ids': []}).encode()
            self.send_response(200)
            self.send_header('Content-Length', str(len(data)))
            self.end_headers()
            self.wfile.write(data)

    with ThreadingHTTPServer(('127.0.0.1', 0), Handler) as server, tempfile.TemporaryDirectory(prefix='zrmm-policy-') as folder:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        try:
            result = subprocess.run([client, f'http://127.0.0.1:{server.server_port}/'],
                                    env=dict(os.environ, ZRMM_STUDIO_DATA=folder), timeout=30, capture_output=True, text=True)
            assert result.returncode == 0, result.stdout + result.stderr
            assert seen == ['video', 'audio', 'audio']
            print(result.stdout.strip())
            print('PASS: real uploader sends custom retention and honors the priority toggle for concurrent archived audio')
        finally:
            server.shutdown()


if __name__ == '__main__':
    test(*sys.argv[1:])
