"""Real encoding/upload with synthetic hardware input, failed OBS paths, and process lifetime cleanup."""
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import threading
import time

sys.path.insert(0,str(Path(__file__).resolve().parent.parent/'server'))
from studio import Handler, Origin, ThreadingHTTPServer

def free_port():
    with socket.socket() as sock:
        sock.bind(('127.0.0.1',0));return sock.getsockname()[1]

def run(client, ffmpeg, selection='all'):
    with tempfile.TemporaryDirectory(prefix='zrmm-isolation-') as folder:
        root=Path(folder)
        for mode in (() if selection=='receiver-only' else ('occupied-port','websocket-failure','audio-only','video-only')):
            origin=Origin(root/mode,'isolation-test',ffmpeg,root/'releases')
            with ThreadingHTTPServer(('127.0.0.1',0),Handler) as server:
                server.origin=origin;threading.Thread(target=server.serve_forever,daemon=True).start()
                try:
                    result=subprocess.run([client,mode,f'http://127.0.0.1:{server.server_port}/',str(free_port()),str(free_port())],
                        env=dict(os.environ,ZRMM_STUDIO_DATA=str(root/('client-'+mode))),capture_output=True,text=True,timeout=65)
                    assert result.returncode==0,result.stdout+result.stderr
                    with origin.connection() as db: tracks={row[0] for row in db.execute('SELECT DISTINCT track FROM uploads')}
                    assert ('audio' in tracks) == (mode!='video-only'),tracks
                    if mode=='video-only':assert tracks=={'video'},tracks
                    print(result.stdout.strip(),flush=True)
                finally:server.shutdown()
        port=free_port()
        owner=subprocess.Popen([client,'receiver-owner',str(port)],env=dict(os.environ,ZRMM_STUDIO_DATA=str(root/'job-owner')),
                               stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
        try:
            line=owner.stdout.readline().strip()
            if line!='READY':
                output,error=owner.communicate(timeout=10)
                raise AssertionError(f'Receiver startup failed: {line} {output} {error}')
            owner.kill();owner.communicate(timeout=10)
            for attempt in range(30):
                with socket.socket() as check:
                    if check.connect_ex(('127.0.0.1',port))!=0:break
                time.sleep(.1)
            else:raise AssertionError('Owned MediaMTX survived sender termination')
            print('PASS: forced sender termination releases its RTMP receiver port through the Windows job')
        finally:
            if owner.poll() is None:owner.kill();owner.wait(timeout=5)

if __name__=='__main__':run(*sys.argv[1:])
