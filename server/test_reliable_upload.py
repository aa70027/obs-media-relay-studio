"""Exercise the real Windows uploader against delayed responses, HTTP faults and a real origin."""
import json,os,socket,subprocess,sys,tempfile,threading,time
from pathlib import Path
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
from urllib.request import Request,urlopen
from unittest.mock import patch
from studio import Origin,Handler

def test(client,ffmpeg,ffprobe):
    with tempfile.TemporaryDirectory(prefix='zrmm-reliable-') as folder:
        root=Path(folder)
        source=root/'long.ts'
        subprocess.run([ffmpeg,'-v','error','-f','lavfi','-i','sine=frequency=770:sample_rate=48000','-t','22.656','-c:a','aac','-b:a','128k','-ac','2','-f','mpegts',str(source)],check=True)
        app=Origin(root/'origin','reliable-upload-test',ffmpeg,root/'releases')
        class Fault(Handler):
            def do_POST(self):
                if self.path.startswith('/slow/'):
                    self.rfile.read(int(self.headers['Content-Length']));time.sleep(18);return self.json(200,{'accepted':True})
                if self.path.startswith('/http-error/'):
                    self.rfile.read(int(self.headers['Content-Length']));return self.json(503,{'error':'Storage temporarily unavailable'})
                if self.path.startswith('/bad-ack/'):
                    self.rfile.read(int(self.headers['Content-Length']));return self.json(200,{'accepted':False,'reason':'expired'})
                if self.path.startswith('/disconnect/'):
                    self.rfile.read(int(self.headers['Content-Length']));self.connection.shutdown(socket.SHUT_RDWR);self.connection.close();return
                super().do_POST()
        with ThreadingHTTPServer(('127.0.0.1',0),Fault) as server:
            server.origin=app;threading.Thread(target=server.serve_forever,daemon=True).start()
            base=f'http://127.0.0.1:{server.server_port}/'
            try:
                for mode in ('long-audio','recover','slow','http-error','bad-ack','disconnect','archive','expired-queue'):
                    data=root/mode;listing=root/(mode+'.txt')
                    endpoint=base+mode+'/' if mode in ('slow','http-error','bad-ack','disconnect') else base
                    command=[client,mode,endpoint,str(source),str(listing),base]
                    result=subprocess.run(command,env=dict(os.environ,ZRMM_STUDIO_DATA=str(data)),capture_output=True,text=True,timeout=90)
                    assert result.returncode==0,result.stdout+result.stderr
                    if mode in ('long-audio','recover'):
                        def packets(path):
                            value=json.loads(subprocess.check_output([ffprobe,'-v','error','-count_packets','-select_streams','a:0','-show_entries','stream=nb_read_packets','-of','json',str(path)]))
                            return int(value['streams'][0]['nb_read_packets'])
                        assert sum(packets(path) for path in listing.read_text(encoding='utf-8-sig').splitlines())==packets(source),'AAC packets were lost during recovery split'
                    print(result.stdout.strip(),flush=True)
                with app.connection() as db:
                    rows=db.execute('SELECT filename FROM audio_archive').fetchall()
                    assert rows and all((app.audio_archive/name).is_file() for name, in rows)
                # Direct API accepts the previously rejected duration and archives late audio idempotently.
                body=source.read_bytes();stamp=time.time()-1000
                request=lambda: Request(base+'api/upload',data=body,headers={'Authorization':'Bearer reliable-upload-test','X-Track':'audio','X-Start':str(stamp),'X-Duration':'22.656','X-Timing':'2','X-Target-Duration':'5'})
                with urlopen(request()) as response:assert json.load(response)['archived']
                with urlopen(request()) as response:assert json.load(response)['duplicate']
                app.set('heartbeat',{'received':time.time()-80,'radio_enabled':True,'video_enabled':False,'audio':{'recording':True,'queue':5,'failure_code':'network_interface_offline','failure':'test interface offline'}})
                app.watch_uploads();assert any('network_interface_offline' in row['message'] for row in app.errors())
                print('PASS: late audio persisted on server, idempotent retry, 22.656-second acceptance and independent server no-upload watchdog')
            finally:server.shutdown()

if __name__=='__main__':test(*sys.argv[1:])
