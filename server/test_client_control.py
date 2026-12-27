"""Exercise policy, credentials isolation and demand-only camera transport through the real HTTP origin."""
import base64
from concurrent.futures import ThreadPoolExecutor
import copy
import json
from pathlib import Path
import tempfile
import threading
import time
from urllib.error import HTTPError
from urllib.request import Request, urlopen

from client_control import SCHEMA
from studio import Handler, Origin, ThreadingHTTPServer


def test():
    with tempfile.TemporaryDirectory() as folder:
        root = Path(folder)
        seeded = {'Id': '2' * 32, 'Name': 'Migrated camera', 'Url': 'http://127.0.0.1/original.jpg',
                  'OriginalUrl': '', 'Username': 'fixture-user', 'Password': 'fixture-secret', 'Enabled': True}
        (root / 'camera-defaults.json').write_text(json.dumps([seeded]), encoding='utf-8')
        origin = Origin(root, 'test-agent', 'ffmpeg', root / 'releases', control_token='test-admin')
        with ThreadingHTTPServer(('127.0.0.1', 0), Handler) as server:
            server.origin = origin
            threading.Thread(target=server.serve_forever, daemon=True).start()
            base = f'http://127.0.0.1:{server.server_port}'
            assert origin.clients.inventory()['cameras'] == [{'id': seeded['Id'], 'name': seeded['Name']}]
            assert origin.clients.original(seeded['Id'])['Password'] == seeded['Password']
            assert not origin.clients.inventory()['connected']
            print('PASS: existing camera settings migrate at service startup without requiring a connected new client')

            def request(route, payload=None, token='test-admin', binary=False):
                req = Request(base + route, data=None if payload is None else json.dumps(payload).encode(),
                              headers={'Authorization': 'Bearer ' + token, 'Content-Type': 'application/json'})
                with urlopen(req, timeout=10) as response:
                    return response.read() if binary else json.load(response)

            def rejected(route, payload=None, token='test-admin', code=400):
                try:
                    request(route, payload, token)
                    raise AssertionError('Request unexpectedly accepted')
                except HTTPError as error:
                    assert error.code == code, error.read()

            try:
                rejected('/api/client-admin', token='test-agent', code=401)
                client = '1' * 32
                camera = {'Id': '2' * 32, 'Name': 'Fixture camera', 'Url': 'http://127.0.0.1/camera.jpg',
                          'OriginalUrl': '', 'Username': 'camera-user', 'Password': 'fixture-camera-secret', 'Enabled': True}
                settings = {name: copy.deepcopy(spec['default']) for name, spec in SCHEMA.items()}
                settings['Cameras'] = [camera]
                pulse = {'client_id': client, 'version': '1.3.12', 'cameras': [camera], 'applied_revision': 0, 'settings': settings}
                reply = request('/api/client-agent', pulse, token='test-agent')
                assert reply['policy']['mode'] == 'client' and reply['policy']['settings'] is None
                assert reply['camera_requests'] == []
                admin = request('/api/client-admin')
                assert admin['clients'][client]['settings'] == settings
                request('/api/client-admin', {'action': 'read', 'client_id': client})
                pulse['settings'] = None
                reply = request('/api/client-agent', pulse, token='test-agent')
                assert reply['read_request']
                pulse.update(settings=settings, read_request=reply['read_request'])
                request('/api/client-agent', pulse, token='test-agent')
                assert not request('/api/client-admin')['clients'][client].get('read_request')
                print('PASS: independent admin/agent authentication, complete settings report and explicit client read request')

                bad = dict(settings, Server='https://untrusted.invalid/')
                rejected('/api/client-admin', {'action': 'apply', 'mode': 'server', 'settings': bad})
                bad = dict(settings, AudioResumeVideoQueue=3)
                rejected('/api/client-admin', {'action': 'apply', 'mode': 'server', 'settings': bad})
                changed = dict(settings, VideoRetentionSeconds=95, AudioPauseVideoQueue=8, AudioResumeVideoQueue=2)
                policy = request('/api/client-admin', {'action': 'apply', 'mode': 'server', 'settings': changed})['policy']
                pulse['settings'] = None
                reply = request('/api/client-agent', pulse, token='test-agent')
                assert reply['policy']['settings'] == changed
                pulse['applied_revision'] = policy['revision']
                assert request('/api/client-agent', pulse, token='test-agent')['policy']['settings'] is None
                request('/api/client-admin', {'action': 'media', 'camera_interval_seconds': 9, 'recording_source': 'studio'})
                assert (root / 'recording-source').read_text() == 'studio\n' and origin.buffer() == 120
                assert request('/api/client-agent', pulse, token='test-agent')['camera_interval_seconds'] == 9
                print('PASS: validated complete policy, connection-field rejection, revision acknowledgement and media settings without changing buffer')

                inventory = request('/api/cameras')
                assert inventory['cameras'] == [{'id': camera['Id'], 'name': camera['Name']}]
                assert 'Password' not in json.dumps(inventory) and 'Url' not in json.dumps(inventory)
                original = request('/api/camera-original?id=' + camera['Id'])
                assert original['Url'] == camera['Url']
                jpeg = b'\xff\xd8' + b'0' * 120 + b'\xff\xd9'
                upload = {'id': '3' * 32, 'client_id': client, 'camera_id': camera['Id'], 'age_seconds': 1,
                          'image': base64.b64encode(jpeg).decode()}
                rejected('/api/camera-upload', upload, token='test-agent')
                with ThreadPoolExecutor(2) as pool:
                    images = [pool.submit(request, '/api/camera-image?id=' + camera['Id'], None, 'test-admin', True) for _ in range(2)]
                    for _ in range(20):
                        reply = request('/api/client-agent', pulse, token='test-agent')
                        if reply['camera_requests']:
                            break
                        time.sleep(.05)
                    assert len(reply['camera_requests']) == 1, 'Concurrent viewers must share one request'
                    upload['id'] = reply['camera_requests'][0]['id']
                    rejected('/api/camera-upload', dict(upload, client_id='4' * 32), token='test-agent')
                    rejected('/api/camera-upload', dict(upload, age_seconds=1000), token='test-agent')
                    rejected('/api/camera-upload', dict(upload, image=base64.b64encode(b'\xff\xd8' + b'0' * 30720 + b'\xff\xd9').decode()), token='test-agent')
                    request('/api/camera-upload', upload, token='test-agent')
                    assert [future.result() for future in images] == [jpeg, jpeg]
                assert request('/api/camera-image?id=' + camera['Id'], binary=True) == jpeg
                assert not request('/api/client-agent', pulse, token='test-agent')['camera_requests']
                rejected('/api/input-preview-image', code=503)
                pulse.update(input_preview_supported=True, input_preview_key='a' * 64)
                assert request('/api/client-agent', pulse, token='test-agent')['input_preview_requests'] == []
                assert not origin.clients.preview_images and not origin.clients.preview_pending
                preview_upload = {'id': '6' * 32, 'client_id': client, 'source_key': 'a' * 64, 'age_seconds': 1,
                                  'image': base64.b64encode(jpeg).decode()}
                rejected('/api/input-preview-upload', preview_upload, token='test-agent')
                rejected('/api/input-preview-image', token='test-agent', code=401)
                with ThreadPoolExecutor(2) as pool:
                    previews = [pool.submit(request, '/api/input-preview-image', None, 'test-admin', True) for _ in range(2)]
                    for _ in range(30):
                        reply = request('/api/client-agent', pulse, token='test-agent')
                        if reply['input_preview_requests']: break
                        time.sleep(.05)
                    assert len(reply['input_preview_requests']) == 1
                    preview_upload['id'] = reply['input_preview_requests'][0]['id']
                    rejected('/api/input-preview-upload', dict(preview_upload, client_id='4' * 32), token='test-agent')
                    rejected('/api/input-preview-upload', dict(preview_upload, source_key='b' * 64), token='test-agent')
                    rejected('/api/input-preview-upload', dict(preview_upload, age_seconds=31), token='test-agent')
                    rejected('/api/input-preview-upload', dict(preview_upload, image=base64.b64encode(b'\xff\xd8' + b'0' * 30720 + b'\xff\xd9').decode()), token='test-agent')
                    request('/api/input-preview-upload', preview_upload, token='test-agent')
                    assert [f.result() for f in previews] == [jpeg, jpeg]
                assert request('/api/input-preview-image', binary=True) == jpeg
                assert request('/api/client-agent', pulse, token='test-agent')['input_preview_requests'] == []
                pulse['input_preview_key'] = 'b' * 64
                request('/api/client-agent', pulse, token='test-agent')
                assert not origin.clients.preview_images
                rejected('/api/input-preview-upload', preview_upload, token='test-agent')
                pulse['input_preview_key'] = ''
                request('/api/client-agent', pulse, token='test-agent')
                rejected('/api/input-preview-image', code=503)
                print('PASS: isolated demand-only input preview, coalescing, authorization, size/freshness/source binding and cache invalidation')
                pulse['cameras'] = []
                request('/api/client-agent', pulse, token='test-agent')
                rejected('/api/camera-image?id=' + camera['Id'], code=503)
                request('/api/client-admin', {'action': 'apply', 'mode': 'client'})
                assert request('/api/client-agent', pulse, token='test-agent')['policy']['mode'] == 'client'
                print('PASS: no unsolicited images, coalesced viewer requests, 30-KiB cap, freshness and client binding, cache reuse and camera removal')
            finally:
                server.shutdown()


if __name__ == '__main__':
    test()
