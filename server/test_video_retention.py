"""Verify backward-compatible and configurable retention through the actual upload API."""
import json
from pathlib import Path
import tempfile
import threading
import time
from urllib.error import HTTPError
from urllib.request import Request, urlopen

from studio import Handler, Origin, ThreadingHTTPServer


def test():
    with tempfile.TemporaryDirectory() as folder:
        app = Origin(Path(folder), 'retention-fixture', 'ffmpeg', Path(folder) / 'releases')
        with ThreadingHTTPServer(('127.0.0.1', 0), Handler) as server:
            server.origin = app
            threading.Thread(target=server.serve_forever, daemon=True).start()

            def upload(age, retention=None, track='video'):
                headers = {'Authorization': 'Bearer retention-fixture', 'X-Track': track,
                           'X-Start': str(time.time() - age), 'X-Duration': '5', 'X-Timing': '2', 'X-Target-Duration': '5'}
                if retention is not None:
                    headers['X-Video-Retention'] = str(retention)
                with urlopen(Request(f'http://127.0.0.1:{server.server_port}/api/upload',
                                     data=b'\x47' * 376, headers=headers), timeout=10) as response:
                    return json.load(response)

            try:
                assert upload(160)['reason'] == 'expired'
                assert upload(160, 90)['accepted']
                assert upload(125, 0)['reason'] == 'expired'
                assert upload(121)['accepted']
                assert upload(119, 0)['accepted']
                for value in (-1, 3601, 'invalid'):
                    try:
                        upload(5, value)
                        raise AssertionError('Invalid retention accepted')
                    except HTTPError as error:
                        assert error.code == 400
                assert upload(160, 90, track='audio')['archived'], 'Video policy must not extend audio live deadlines'
                print('PASS: default/custom/zero video retention, invalid values and unchanged late-audio archival via HTTP')
            finally:
                server.shutdown()


if __name__ == '__main__':
    test()
