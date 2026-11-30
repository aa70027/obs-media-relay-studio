"""Run the real form API handler against local HTTP and OBS v5 fixtures."""
import json
import os
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import threading


def run(client, obs_port):
    acknowledgments = []
    actions = ['start', 'start', 'stop', 'stop', 'start']

    class Handler(BaseHTTPRequestHandler):
        def do_POST(self):
            data = json.loads(self.rfile.read(int(self.headers['Content-Length'])))
            assert self.headers['Authorization'] == 'Bearer remote-obs-test'
            result = {}
            if self.path == '/api/poll':
                i = len(acknowledgments)
                result = {'command': {'id': i + 1, 'action': actions[i]}} if i < len(actions) else {'command': None}
            elif self.path == '/api/command-ack':
                acknowledgments.append(data)
            elif self.path == '/api/errors':
                result = {'accepted': [entry['id'] for entry in data.get('errors', [])]}
            raw = json.dumps(result).encode()
            self.send_response(200)
            self.send_header('Content-Length', str(len(raw)))
            self.end_headers()
            self.wfile.write(raw)

    with ThreadingHTTPServer(('127.0.0.1', 0), Handler) as server, tempfile.TemporaryDirectory(prefix='zrmm-remote-obs-') as folder:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        with socket.socket() as free:
            free.bind(('127.0.0.1', 0))
            port = free.getsockname()[1]
        result = subprocess.run([client, f'http://127.0.0.1:{server.server_port}/', obs_port, str(port)],
                                env=dict(os.environ, ZRMM_STUDIO_DATA=folder), timeout=65, capture_output=True, text=True)
        server.shutdown()
        assert result.returncode == 0, result.stdout + result.stderr
        assert [item['ok'] for item in acknowledgments] == [True, True, True, True, False], acknowledgments
        assert acknowledgments[-1]['message'], acknowledgments
        print('PASS: web API commands control OBS; repeated commands are safe; authentication failure is acknowledged as failure')


if __name__ == '__main__':
    run(*sys.argv[1:])
