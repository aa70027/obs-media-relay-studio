"""Exercise the normal Windows form command handler against the real origin API and an OBS fixture."""
import json
import os
from pathlib import Path
import socketserver
import subprocess
import sys
import tempfile
import threading
import time
from urllib.request import Request, urlopen

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / 'server'))
sys.path.insert(0, str(Path(__file__).resolve().parent))
from studio import Handler, Origin, ThreadingHTTPServer
import test_obs_fixture as fixture


def run(client):
    with tempfile.TemporaryDirectory(prefix='zrmm-obs-panel-') as folder:
        root = Path(folder)
        fixture.output_file = root / 'obs-state.json'
        with socketserver.ThreadingTCPServer(('127.0.0.1', 0), fixture.Handler) as obs, \
                ThreadingHTTPServer(('127.0.0.1', 0), Handler) as server:
            obs.daemon_threads = True
            server.origin = Origin(root / 'origin', 'obs-panel-test', 'ffmpeg', root / 'releases', 'obs-panel-admin')
            threads = [threading.Thread(target=service.serve_forever, daemon=True) for service in (server, obs)]
            for worker in threads:
                worker.start()
            base = f'http://127.0.0.1:{server.server_port}/'

            def call(path, payload=None):
                data = None if payload is None else json.dumps(payload).encode()
                request = Request(base + path, data=data, headers={'Authorization': 'Bearer obs-panel-admin'})
                with urlopen(request, timeout=5) as response:
                    return json.load(response)

            process = subprocess.Popen([client, base, str(obs.server_address[1])],
                                       env=dict(os.environ, ZRMM_STUDIO_DATA=str(root / 'windows')),
                                       stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
            try:
                ready = process.stdout.readline().strip()
                assert ready == 'READY', ready + (process.stderr.read() if process.poll() is not None else '')
                until = time.monotonic() + 10
                while not (sender := call('api/video-sources'))['online'] and time.monotonic() < until:
                    time.sleep(.15)
                assert sender['obs_panel_version'] == 1

                def command(action, ok=True, **fields):
                    result = call('api/command', {'action': 'obs-panel', 'client_id': sender['client_id'],
                                                 'payload': {'action': action, **fields}})
                    until = time.monotonic() + 16
                    while time.monotonic() < until:
                        reply = call('api/command?id=' + str(result['id']))
                        if reply['state'] != 'pending':
                            assert reply['state'] == ('done' if ok else 'failed'), reply
                            return reply.get('response', {})
                        time.sleep(.15)
                    raise AssertionError('No command acknowledgement')

                first = command('status')
                assert first['scene'] == 'Program' and first['scenes'] == ['Program', 'Backup']
                assert [item['name'] for item in first['items']] == ['Camera 1', 'Camera 2', 'Overlay', 'Cameras']
                assert first['items'][3]['children'][0]['name'] == 'NestedCam'
                assert command('scene', program='Program', scene='Backup')['scene'] == 'Backup'
                command('scene', program='Backup', scene='Program')
                changed = command('source', program='Program', scene='Program', id=3, name='Overlay', enabled=False)
                assert changed['items'][2]['enabled'] is False
                command('source', ok=False, program='Backup', scene='Program', id=3, name='Overlay', enabled=True)
                command('source', ok=False, program='Program', scene='Program', id=3, name='wrong name', enabled=True)
                camera = command('camera', program='Program', scene='Program', id=2, name='Camera 2')
                assert [item['enabled'] for item in camera['items'][:2]] == [False, True]
                with fixture.lock:
                    before = dict(fixture.state['sources'])
                    fixture.state['fail_item'] = 2
                command('camera', ok=False, program='Program', scene='Program', id=1, name='Camera 1')
                with fixture.lock:
                    assert fixture.state['sources'] == before, fixture.state
                command('status')
                assert fixture.state['starts'] == 0 and fixture.state['stops'] == 0
                (root / 'windows' / 'finished').touch()
                stdout, stderr = process.communicate(timeout=10)
                assert process.returncode == 0, stdout + stderr
                print('PASS: real form polling, authenticated OBS listing with groups, scene/source/camera controls, stale-request rejection and failed-switch rollback')
            finally:
                if process.poll() is None:
                    process.kill()
                    process.wait()
                for service in (server, obs):
                    service.shutdown()
                for worker in threads:
                    worker.join()


if __name__ == '__main__':
    run(sys.argv[1])
