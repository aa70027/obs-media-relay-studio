"""Use real RTMP input and RTSP playback to exercise the Windows source switch."""
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import threading
import time
from urllib.request import Request, urlopen

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / 'server'))
from studio import Handler, Origin, ThreadingHTTPServer


def port():
    with socket.socket() as listener:
        listener.bind(('127.0.0.1', 0))
        return listener.getsockname()[1]


def run(client, ffmpeg, mediamtx, scheme='rtsp'):
    upload, admin = 'source-fixture-upload', 'source-fixture-admin'
    with tempfile.TemporaryDirectory(prefix='zrmm-sources-') as directory:
        root = Path(directory)
        rtmp, rtsp = port(), port()
        config = root / 'mediamtx.yml'
        config.write_text(f'logLevel: warn\nrtmpAddress: 127.0.0.1:{rtmp}\nrtspAddress: 127.0.0.1:{rtsp}\n'
                          'rtspTransports: [tcp]\nhls: false\nwebrtc: false\nsrt: false\nmoq: false\npaths:\n  obs: {}\n  camera: {}\n')
        origin = Origin(root / 'origin', upload, ffmpeg, root / 'releases', admin)
        server = ThreadingHTTPServer(('127.0.0.1', 0), Handler)
        server.origin = origin
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        base = f'http://127.0.0.1:{server.server_port}/'
        receiver = subprocess.Popen([mediamtx, str(config)])
        process = None
        try:
            time.sleep(1)
            environment = dict(os.environ, ZRMM_STUDIO_DATA=str(root / 'windows'))
            input_port = rtsp if scheme == 'rtsp' else rtmp
            process = subprocess.Popen([client, base, upload, f'rtmp://127.0.0.1:{rtmp}/obs', f'{scheme}://127.0.0.1:{input_port}/camera',
                                        f'rtmp://127.0.0.1:{rtmp}/camera'], env=environment, stdout=subprocess.PIPE, text=True)
            ready = process.stdout.readline().strip().split()
            assert len(ready) == 3 and ready[0] == 'READY', ready
            body = json.dumps({'action': 'video-source', 'source_id': ready[1], 'client_id': ready[2]}).encode()
            with urlopen(Request(base + 'api/command', data=body, headers={'Authorization': 'Bearer ' + admin}), timeout=5) as response:
                command = json.load(response)['id']
            output, _ = process.communicate(timeout=55)
            assert process.returncode == 0, output
            assert origin.command_status(command)['state'] == 'done'
            with origin.connection() as db:
                quality = [json.loads(row[0]) for row in db.execute("SELECT video_quality FROM uploads WHERE track='video' AND video_quality IS NOT NULL")]
            assert {int(item['height']) for item in quality} == {360, 450}, quality
            print(output.strip())
        finally:
            if process and process.poll() is None:
                process.kill()
                process.wait()
            receiver.terminate()
            receiver.wait(timeout=8)
            server.shutdown()
            server.server_close()
            thread.join()


if __name__ == '__main__':
    run(*sys.argv[1:])
