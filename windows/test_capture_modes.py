"""Exercise actual Windows RTMP capture/upload and prove unchanged mode preserves decoded frames."""
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import threading

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / 'server'))
from studio import Handler, Origin, ThreadingHTTPServer


def run(client, ffmpeg, ffprobe):
    with tempfile.TemporaryDirectory(prefix='zrmm-quality-') as folder:
        root = Path(folder)
        source = root / 'source.mkv'
        subprocess.run([ffmpeg, '-v', 'error', '-f', 'lavfi', '-i', 'testsrc2=s=640x360:r=25',
                        '-f', 'lavfi', '-i', 'sine=sample_rate=48000', '-t', '10', '-c:v', 'libx264',
                        '-threads', '2', '-preset', 'ultrafast', '-pix_fmt', 'yuv420p', '-g', '25', '-bf', '0',
                        '-b:v', '1300k', '-c:a', 'aac', str(source)], check=True, timeout=30)
        for mode in ('Original', '1080p'):
            origin = Origin(root / mode, 'capture-mode-test', ffmpeg, root / 'releases')
            server = ThreadingHTTPServer(('127.0.0.1', 0), Handler)
            server.origin = origin
            thread = threading.Thread(target=server.serve_forever, daemon=True)
            thread.start()
            with socket.socket() as free:
                free.bind(('127.0.0.1', 0))
                port = free.getsockname()[1]
            try:
                env = dict(os.environ, ZRMM_STUDIO_DATA=str(root / ('client-' + mode)))
                result = subprocess.run([client, f'http://127.0.0.1:{server.server_port}/', 'capture-mode-test', mode, str(source), str(port)],
                                        env=env, timeout=65, capture_output=True, text=True)
                assert result.returncode == 0, result.stdout + result.stderr
                videos = list(origin.spool.glob('video-*.ts'))
                assert videos, list(origin.spool.iterdir())
                probe = json.loads(subprocess.check_output([ffprobe, '-v', 'error', '-select_streams', 'v:0', '-show_streams', '-of', 'json', str(videos[0])]))['streams'][0]
                assert probe['height'] == (360 if mode == 'Original' else 1080), probe
                if mode == 'Original':
                    def hashes(path):
                        output = subprocess.check_output([ffmpeg, '-v', 'error', '-i', str(path), '-map', '0:v:0', '-f', 'framemd5', '-'])
                        return {line.split(b',')[-1].strip() for line in output.splitlines() if line and not line.startswith(b'#')}
                    original, received = hashes(source), hashes(videos[0])
                    assert received and received <= original, 'Unchanged video frames were modified'
                print(f'PASS: {mode}: real RTMP, segment upload, ACK, preview, {probe["width"]}x{probe["height"]}' + (' and identical decoded frames' if mode == 'Original' else ''))
            finally:
                server.shutdown()
                server.server_close()


if __name__ == '__main__':
    run(*sys.argv[1:])
