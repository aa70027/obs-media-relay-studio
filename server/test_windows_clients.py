"""Run the actual Windows camera/policy client and FFmpeg sender against an isolated origin."""
import base64
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import time
from urllib.error import HTTPError
from urllib.request import Request, urlopen

from studio import Handler, Origin


def test(client):
    client = str(Path(client).resolve())
    with tempfile.TemporaryDirectory(prefix='zrmm-windows-clients-') as folder:
        root = Path(folder)
        image = root / 'fixture.jpg'
        subprocess.run([client, 'image', str(image)], check=True)
        camera_gets = []

        class Camera(BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def do_GET(self):
                if self.headers.get('Referer') != f'http://127.0.0.1:{self.server.server_port}/index.html?lang=en':
                    self.send_response(403)
                    self.send_header('Content-Length', '0')
                    self.end_headers()
                    return
                expected = 'Basic ' + base64.b64encode(b'fixture-user:fixture-camera-secret').decode()
                if self.headers.get('Authorization') != expected:
                    self.send_response(401)
                    self.send_header('WWW-Authenticate', 'Basic realm="Camera fixture"')
                    self.send_header('Content-Length', '0')
                    self.end_headers()
                    return
                camera_gets.append(self.path)
                if self.path == '/slow.jpg': time.sleep(7)
                data = image.read_bytes()
                self.send_response(200)
                self.send_header('Content-Type', 'image/jpeg')
                self.send_header('Content-Length', str(len(data)))
                self.end_headers()
                try: self.wfile.write(data)
                except ConnectionError: pass

        class QuietOrigin(Handler):
            def log_message(self, *args):
                pass

        origin = Origin(root / 'origin', 'test-agent', 'ffmpeg', root / 'releases', control_token='test-admin')
        with ThreadingHTTPServer(('127.0.0.1', 0), Camera) as source, ThreadingHTTPServer(('127.0.0.1', 0), QuietOrigin) as server:
            server.origin = origin
            for service in (source, server):
                threading.Thread(target=service.serve_forever, daemon=True).start()
            base = f'http://127.0.0.1:{server.server_port}/'
            data_folder = root / 'client-data'
            data_folder.mkdir()
            log = root / 'client.log'

            def api(route, payload=None, binary=False):
                request = Request(base + route, data=None if payload is None else json.dumps(payload).encode(),
                                  headers={'Authorization': 'Bearer test-admin', 'Content-Type': 'application/json'})
                with urlopen(request, timeout=10) as response:
                    return response.read() if binary else json.load(response)

            def wait_file(name):
                deadline = time.monotonic() + 30
                while time.monotonic() < deadline:
                    if (data_folder / name).exists():
                        return
                    assert process.poll() is None, log.read_text(encoding='utf-8', errors='replace')
                    time.sleep(.1)
                raise AssertionError('Client did not reach phase: ' + name + '\n' + log.read_text(encoding='utf-8', errors='replace'))

            with log.open('wb') as output:
                process = subprocess.Popen([client, 'run', base, f'http://127.0.0.1:{source.server_port}/', str(image)],
                                           stdout=output, stderr=subprocess.STDOUT, env=dict(os.environ, ZRMM_STUDIO_DATA=str(data_folder)))
                try:
                    wait_file('ready.json')
                    ready = json.loads((data_folder / 'ready.json').read_text(encoding='utf-8-sig'))
                    key = ready['client_id']
                    time.sleep(2)
                    assert camera_gets, 'Windows should prepare local frames even without viewers'
                    assert not origin.clients.images, 'Prepared images must not be uploaded without a viewer request'
                    assert not origin.clients.preview_images, 'Input previews must not be uploaded without a viewer request'
                    deadline = time.monotonic() + 7
                    while camera_gets.count('/fixture.jpg') < 2 and time.monotonic() < deadline:
                        time.sleep(.1)
                    assert camera_gets.count('/fixture.jpg') >= 2, 'A slow camera must not delay healthy-camera preparation'
                    jpeg = api('api/camera-image?id=' + ready['camera_id'], binary=True)
                    assert jpeg.startswith(b'\xff\xd8') and jpeg.endswith(b'\xff\xd9') and len(jpeg) <= 30720
                    preview = api('api/input-preview-image', binary=True)
                    assert preview.startswith(b'\xff\xd8') and preview.endswith(b'\xff\xd9') and len(preview) <= 30720 and preview != jpeg
                    (data_folder / 'preview-received.jpg').write_bytes(preview)
                    admin = api('api/client-admin')
                    settings = admin['clients'][key]['settings']
                    settings['AudioPauseVideoQueue'] = 7
                    settings['AudioResumeVideoQueue'] = 2
                    api('api/client-admin', {'action': 'apply', 'mode': 'server', 'settings': settings})
                    wait_file('managed')
                    (data_folder / 'start-engine').touch()
                    wait_file('streaming')
                    time.sleep(2)
                    settings['VideoRetentionSeconds'] = 95
                    api('api/client-admin', {'action': 'apply', 'mode': 'server', 'settings': settings})
                    wait_file('active-applied')
                    api('api/client-admin', {'action': 'read', 'client_id': key})
                    for _ in range(60):
                        current = api('api/client-admin')['clients'][key]
                        if not current.get('read_request') and current.get('settings', {}).get('VideoRetentionSeconds') == 95:
                            break
                        time.sleep(.2)
                    else:
                        raise AssertionError('Client did not return its actual current settings')
                    api('api/client-admin', {'action': 'apply', 'mode': 'client'})
                    wait_file('released')
                    (data_folder / 'stop').touch()
                    assert process.wait(timeout=20) == 0, log.read_text(encoding='utf-8', errors='replace')
                    print(log.read_text(encoding='utf-8', errors='replace'))
                    print('PASS: actual Windows JPEG preparation, authenticated on-demand transfer, managed UI, local bootstrap isolation and active sender restart')
                finally:
                    if process.poll() is None:
                        (data_folder / 'stop').touch()
                        try:
                            process.wait(timeout=10)
                        except subprocess.TimeoutExpired:
                            process.kill()
                    for service in (source, server):
                        service.shutdown()


if __name__ == '__main__':
    test(*sys.argv[1:])
