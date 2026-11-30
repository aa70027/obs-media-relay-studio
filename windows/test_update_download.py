"""End-to-end update download using a signed release and an isolated authenticated origin."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import threading


def run(client, obs_port, release_directory):
    releases = Path(release_directory).resolve()
    manifest = json.loads((releases / 'latest.json').read_text(encoding='utf-8-sig'))
    seen = []

    class Handler(BaseHTTPRequestHandler):
        def do_GET(self):
            seen.append((self.path, self.headers.get('Authorization')))
            if self.path.endswith('/latest.json'):
                assert self.headers.get('Authorization') is None
                raw = (releases / 'latest.json').read_bytes()
            else:
                assert self.headers.get('Authorization') == 'Bearer secret-upload'
                raw = b'corrupt installer' if self.path.startswith('/bad/') else (releases / manifest['filename']).read_bytes()
            self.send_response(200)
            self.send_header('Content-Length', str(len(raw)))
            self.end_headers()
            self.wfile.write(raw)

    with ThreadingHTTPServer(('127.0.0.1', 0), Handler) as server, tempfile.TemporaryDirectory(prefix='zrmm-update-test-') as folder:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        result = subprocess.run([client, obs_port, str(releases / 'latest.json'), f'http://127.0.0.1:{server.server_port}/'],
                                env=dict(os.environ, ZRMM_STUDIO_DATA=folder), timeout=80, capture_output=True, text=True)
        server.shutdown()
        assert result.returncode == 0, result.stdout + result.stderr
        assert any(path.startswith('/bad/') and path.endswith('.exe') for path, _ in seen)
        print(result.stdout)


if __name__ == '__main__':
    run(*sys.argv[1:])
