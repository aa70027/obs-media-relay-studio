"""Verify per-second accounting, persistence, authentication and in-flight HTTP uploads."""
from http.server import ThreadingHTTPServer
import json
from pathlib import Path
import socket
import tempfile
import threading
import time
from urllib.error import HTTPError
from urllib.request import Request, urlopen

from studio import Origin, Handler
from traffic import TrafficMeter


def test():
    with tempfile.TemporaryDirectory(prefix='zrmm-traffic-') as folder:
        root = Path(folder)
        now = [1000.1]
        meter = TrafficMeter(root / 'traffic.sqlite3', clock=lambda: now[0])
        meter.record('audio', 700)
        meter.record('video', 1300)
        meter.segment('video', 50000, 5)
        meter.flush()
        meter.record('audio', 300)  # Same second after a flush must add, never overwrite/double count.
        now[0] = 1001.1
        snapshot = meter.snapshot(10)
        assert snapshot['points'][-1] == {'time':1000, 'audio':1000, 'video':1300}
        assert snapshot['points'][0]['audio'] is None  # Unknown history is not fabricated as zero.
        assert snapshot['tracks']['video']['encoded_bps'] == 80000
        meter.flush()
        now[0] = 1002.1
        meter.flush()
        now[0] = 1005.1
        restarted = TrafficMeter(root / 'traffic.sqlite3', clock=lambda:now[0])
        history = {item['time']:item for item in restarted.snapshot(10)['points']}
        assert history[1000]['audio'] == 1000 and history[1001]['audio'] == 0
        assert history[1003]['audio'] is None  # Offline interval remains a gap.
        now[0] = 1205.1
        assert restarted.snapshot()['tracks']['video']['encoded_bps'] is None
        assert restarted.snapshot()['tracks']['video']['last_segment_bytes'] == 50000
        print('PASS: exact buckets, independent audio/video, complete seconds, zero vs unknown, encoded bitrate, restart history')

        app = Origin(root / 'origin', 'u' * 40, 'ffmpeg', root / 'releases', 'c' * 40)
        app.traffic.clock = lambda: now[0]
        app.traffic.last_tick = int(now[0]) - 1
        server = ThreadingHTTPServer(('127.0.0.1',0),Handler)
        server.origin = app
        thread = threading.Thread(target=server.serve_forever,daemon=True);thread.start()
        base = 'http://127.0.0.1:' + str(server.server_port)
        def snapshot(token='c' * 40):
            with urlopen(Request(base+'/api/traffic?seconds=10',headers={'Authorization':'Bearer '+token})) as response:
                return json.load(response)
        try:
            for token in ('', 'u' * 40):
                try: snapshot(token);raise AssertionError('Traffic metadata must be admin-only')
                except HTTPError as error: assert error.code == 401
            content = (b'\x47' + b'\0' * 187) * 20
            headers = ('POST /api/upload HTTP/1.1\r\nHost: localhost\r\nAuthorization: Bearer '+ 'u'*40 +
                       '\r\nX-Track: video\r\nX-Start: '+str(int(time.time()))+
                       '\r\nX-Duration: 5\r\nContent-Length: '+str(len(content))+'\r\nConnection: close\r\n\r\n')
            with socket.create_connection(server.server_address,timeout=5) as client:
                client.sendall(headers.encode()+content[:376])
                deadline = time.monotonic()+3
                while sum(bucket['video'] for bucket in app.traffic.buckets.values()) < 376:
                    assert time.monotonic()<deadline, 'Upload bytes must be visible before request completion'
                    time.sleep(.01)
                now[0]+=1
                assert snapshot()['points'][-1]['video'] == 376
                assert snapshot()['tracks']['video']['last_segment_bytes'] is None
                client.sendall(content[376:])
                body=b''
                while True:
                    data=client.recv(65536)
                    if not data:break
                    body+=data
                assert b'"accepted": true' in body
            now[0]+=1
            result=snapshot()
            assert result['points'][-1]['video'] == len(content)-376
            assert result['tracks']['video']['last_segment_bytes'] == len(content)
            assert result['tracks']['video']['encoded_bps'] == len(content)*8/5
            assert result['measurement']=='compressed_upload_body_bytes_including_retries'
            print('PASS: authenticated metrics and live byte accounting while the upload request is still incomplete')
        finally:
            server.shutdown();server.server_close();thread.join()


if __name__ == '__main__':test()
