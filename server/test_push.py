"""Isolated Web Push tests. No test sends to real subscribers or push providers."""
import base64
import json
import os
from pathlib import Path
import tempfile
from unittest.mock import patch

from cryptography.hazmat.primitives.asymmetric import ec
from cryptography.hazmat.primitives import serialization

from push_service import PushStore, keys, make_sender, playlist_live, player_live, subscription, studio_live, studio_status_live


def b64(value):return base64.urlsafe_b64encode(value).decode().rstrip('=')


def fixture(number=1):
    private=ec.generate_private_key(ec.SECP256R1());auth=os.urandom(16)
    public=private.public_key().public_bytes(serialization.Encoding.X962,serialization.PublicFormat.UncompressedPoint)
    return {'endpoint':f'https://fcm.googleapis.com/fcm/send/zrmm-unit-fixture-{number}',
            'keys':{'p256dh':b64(public),'auth':b64(auth)}},private,auth


def test():
    with tempfile.TemporaryDirectory(prefix='zrmm-push-test-') as directory:
        root=Path(directory)
        hls=root/'hls';hls.mkdir();stamp=1000
        assert not playlist_live(hls,now=stamp)
        (hls/'final.m3u8').write_text('#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1000000\nvideo.m3u8\n')
        (hls/'video.m3u8').write_text('#EXTM3U\n#EXT-X-TARGETDURATION:5\n#EXTINF:5,\nvideo-1.ts\n')
        (hls/'video-1.ts').write_bytes(b'fresh segment')
        for path in hls.iterdir():os.utime(path,(stamp,stamp))
        os.utime(hls/'final.m3u8',(1,1))  # Static master with fresh variants is a live stream.
        assert playlist_live(hls,now=1010)
        (hls/'final.m3u8').write_text('#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1000000\n/hls/video.m3u8\n')
        assert playlist_live(hls,now=1010)
        local=root/'local-hls';local.mkdir();(local/'final.m3u8').write_text('not a live playlist')
        assert not player_live(hls,local,now=1010)
        (local/'final.m3u8').unlink();assert player_live(hls,local,now=1010)
        assert not playlist_live(hls,now=1100)
        with (hls/'video.m3u8').open('a') as output:output.write('#EXT-X-ENDLIST\n')
        assert not playlist_live(hls,now=1010)
        assert not playlist_live(hls,'../secret.m3u8',now=1010)
        print('PASS: actual player master/variant freshness, stale/VOD rejection, path containment')
        live={'publishing':True,'published_at':870,'buffer_seconds':120,'segment_count':4,'video_enabled':True,'radio_enabled':True}
        assert studio_status_live(live,now=1000)
        assert not studio_status_live(dict(live,publishing=False),now=1000)
        assert not studio_status_live(live,now=1200)
        assert not studio_status_live(dict(live,published_at=2000),now=1000)
        assert not studio_status_live(dict(live,video_enabled=False,radio_enabled=False),now=1000)
        with patch('push_service.urlopen',side_effect=OSError('isolated timeout')):assert studio_live('http://127.0.0.1/fixture') is None

        info,device,auth=fixture()
        assert subscription(info)==info
        for endpoint in ('http://fcm.googleapis.com/a','https://127.0.0.1/a','https://fcm.googleapis.com.attacker.example/a','https://user@fcm.googleapis.com/a','https://web.push.apple.com:444/a'):
            try:subscription({**info,'endpoint':endpoint});raise AssertionError(endpoint)
            except ValueError:pass
        now=[1000.0];store=PushStore(root/'state','public-key',clock=lambda:now[0])
        store.set_enabled(False);store.subscribe(info,'client');store.subscribe(info,'client')
        assert store.config(admin=True)['subscribers']==1  # Subscription works even when sending is disabled.
        store.observe(False);now[0]=1005;assert store.observe(True) is None
        now[0]=1010;assert store.observe(True) is None
        store.set_enabled(True);now[0]=1015;assert store.observe(True) is None  # Enabling during a stream does not announce it.
        now[0]=1100;store.observe(False)
        now[0]=1105;store.observe(True);now[0]=1110;event=store.observe(True)
        assert event and len(store.due())==1
        sent=[]
        store.deliver(store.due()[0],lambda sub,payload,ttl:sent.append((sub,payload,ttl)) or 201)
        assert len(sent)==1 and sent[0][1]['url']=='/live/live.php' and 0<sent[0][2]<=300
        assert store.due()==[]
        restarted=PushStore(root/'state','public-key',clock=lambda:now[0])
        assert restarted.observe(True) is None
        now[0]=1120;store.observe(False);now[0]=1125;store.observe(True);now[0]=1130
        assert store.observe(True) is None  # Brief reconnection cannot spam start announcements.
        now[0]=1800;store.observe(False);now[0]=1805;store.observe(True);now[0]=1810
        assert store.observe(True) and store.due()
        store.set_enabled(False);assert store.due()==[]
        store.set_enabled(True);assert store.due()==[]  # Cancelled announcements cannot return later.
        with store.connection() as db:db.execute("INSERT OR REPLACE INTO rate_limits VALUES('limited',0,1000)")
        try:store.subscribe(fixture(2)[0],'limited');raise AssertionError('Rate limit not enforced')
        except ValueError:pass
        print('PASS: opt-in subscriptions while disabled, deduplication, real transitions, restart/brief-outage suppression, disable cancels pending sends')

        baseline=PushStore(root/'baseline','public',clock=lambda:now[0])
        baseline.subscribe(info);assert baseline.observe(True) is None and baseline.due()==[]
        modern=PushStore(root/'modern','public',clock=lambda:now[0]);modern.subscribe(info)
        assert modern.observe(True,source='studio') is None and modern.due()==[]
        now[0]+=50;modern.observe(False,source='studio')
        now[0]+=5;modern.observe(True,source='studio');now[0]+=5
        assert modern.observe(True,source='studio') and len(modern.due())==1
        assert modern.config(admin=True)['source']=='studio'
        assert modern.observe(True,source='studio') is None
        print('PASS: modern buffered playout readiness, API-outage handling, source migration baseline and one start event')
        private,public=keys(root/'vapid');assert keys(root/'vapid')[1]==public
        received=[]
        def transport(session,request,**kwargs):
            import http_ece,requests
            assert kwargs['allow_redirects'] is False
            assert request.url==info['endpoint'] and request.headers.get('Authorization','').startswith('vapid ')
            clear=http_ece.decrypt(request.body,private_key=device,auth_secret=auth,version='aes128gcm')
            received.append(json.loads(clear));response=requests.Response();response.status_code=201;response._content=b'';return response
        payload={'title':'پخش زنده آغاز شد','url':'/live/live.php'}
        with patch('requests.Session.send',transport):
            assert make_sender(private)(info,payload,120)==201
        assert received==[payload]
        print('PASS: stable VAPID identity and real encrypted Web Push round-trip with mocked HTTP (zero external sends)')


if __name__=='__main__':test()
