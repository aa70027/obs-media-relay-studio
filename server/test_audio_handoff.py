"""Late audio handoff must not turn a recoverable file race into silence while video advances."""
import json,subprocess,sys,tempfile,time
from pathlib import Path
from unittest.mock import patch
from studio import Origin

def test(ffmpeg):
    with tempfile.TemporaryDirectory() as working:
        root=Path(working);app=Origin(root,'test',ffmpeg,root/'releases');app.set('buffer',10)
        def encode(name,source,kind,seconds):
            path=root/name
            codec=['-c:a','aac','-ac','2','-b:a','128k'] if kind=='audio' else ['-c:v','libx264','-threads','2','-pix_fmt','yuv420p','-bf','0']
            app.run_ffmpeg(['-f','lavfi','-i',source,'-t',str(seconds),*codec,'-f','mpegts',str(path)])
            return path.read_bytes()
        sound=encode('sound.ts','sine=frequency=770:sample_rate=48000','audio',5)
        video=encode('picture.ts','testsrc2=s=320x180:r=25','video',10)
        start=int(time.time())//5*5-20;instant=start+20
        with patch('studio.time.time',return_value=instant):
            app.set('heartbeat',{'received':instant,'radio_enabled':True,'audio':{'recording':True,'queue':1}})
            app.store('audio',start,5,sound,2,5);app.store('video',start,10,video,2,5)
            with app.connection() as db:db.execute("INSERT INTO published(seq,stamp,duration,video,discontinuity,transport) VALUES (-1,?,5,'live',1,1)",(start-5,))
            app.render(app.next_slot())
            assert app.next_slot() is None,'Video advanced into a silent slot before the audio recovery grace elapsed'
            app.store('audio',start+5,5,sound,2,5)
            slot=app.next_slot();assert slot and 'audio' in slot[3]
            app.render(slot)
        paths=[str(app.media/f'360-{start+i*5}.ts') for i in range(2)]
        result=subprocess.run([ffmpeg,'-hide_banner','-nostats','-i','concat:'+'|'.join(paths),'-vn',
            '-af','silencedetect=noise=-50dB:d=0.1','-f','null','-'],capture_output=True,text=True,timeout=30)
        assert result.returncode==0,result.stderr
        assert 'silence_start:' not in result.stderr,result.stderr
        with app.connection() as db:
            rows=db.execute('SELECT video FROM published WHERE seq>=0').fetchall()
        assert rows==[('live',),('live',)],rows
        print('PASS: recovered late audio holds both tracks briefly, resumes at the matching time and produces no audio silence longer than 100 ms while video stays live')

if __name__=='__main__':test(sys.argv[1])
