"""Exercise the Windows background updater against a slow authenticated local release server."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import time


def test(client, release_directory):
    releases = Path(release_directory).resolve()
    manifest = json.loads((releases / 'latest.json').read_text(encoding='utf-8-sig'))
    requests = []

    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def do_GET(self):
            requests.append(self.path)
            filename = 'latest.json' if self.path.endswith('/latest.json') else manifest['filename']
            expected = None if filename == 'latest.json' else 'Bearer background-test-secret'
            assert self.headers.get('Authorization') == expected
            data = (releases / filename).read_bytes()
            self.send_response(200)
            self.send_header('Content-Length', str(len(data)))
            self.end_headers()
            for start in range(0, len(data), 1048576):
                self.wfile.write(data[start:start + 1048576])
                if filename != 'latest.json':
                    time.sleep(.015)

        def do_POST(self):
            body = json.loads(self.rfile.read(int(self.headers['Content-Length'])))
            data = json.dumps({'accepted_ids': [entry['id'] for entry in body.get('entries', [])]}).encode()
            self.send_response(200)
            self.send_header('Content-Length', str(len(data)))
            self.end_headers()
            self.wfile.write(data)

    with ThreadingHTTPServer(('127.0.0.1', 0), Handler) as server, tempfile.TemporaryDirectory(prefix='zrmm-background-') as folder:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        base = f'http://127.0.0.1:{server.server_port}/'
        try:
            counts = []
            for mode in ('download', 'restart', 'corrupt'):
                before = len(requests)
                result = subprocess.run([client, mode, base], timeout=100, capture_output=True, text=True,
                                        env=dict(os.environ, ZRMM_STUDIO_DATA=folder))
                assert result.returncode == 0, result.stdout + result.stderr
                print(result.stdout.strip(), flush=True)
                counts.append(len(requests) - before)
            assert counts[1] == 0, 'Restart should reuse the verified package offline'
            assert len([p for p in requests if p.endswith('.exe')]) == 3
            print('PASS: authenticated background download, offline restart, cache reuse, corruption recovery and deferred installation')
        finally:
            server.shutdown()


if __name__ == '__main__':
    test(*sys.argv[1:])
