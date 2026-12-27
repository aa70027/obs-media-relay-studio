"""Web Push subscriptions and start-only notifications for /live/live.php."""
import argparse
import base64
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing, contextmanager
import hashlib
import hmac
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import secrets
import sqlite3
import threading
import time
from urllib.parse import unquote, urlsplit
from urllib.request import urlopen
import uuid

TRACK_URL = '/live/live.php'
ALLOWED_HOSTS = {'fcm.googleapis.com', 'android.googleapis.com', 'updates.push.services.mozilla.com', 'web.push.apple.com'}


def b64decode(value, size):
    if not isinstance(value, str) or len(value) > 200:
        raise ValueError('Invalid subscription key')
    try:
        data = base64.b64decode(value + '=' * (-len(value) % 4), altchars=b'-_', validate=True)
    except (ValueError, TypeError):
        raise ValueError('Invalid subscription key') from None
    if len(data) != size:
        raise ValueError('Invalid subscription key size')
    return data


def subscription(value):
    if not isinstance(value, dict):
        raise ValueError('Invalid subscription')
    endpoint, keys = value.get('endpoint'), value.get('keys')
    if not isinstance(endpoint, str) or len(endpoint) > 4096 or not isinstance(keys, dict):
        raise ValueError('Invalid subscription')
    url = urlsplit(endpoint)
    host = (url.hostname or '').lower()
    if (url.scheme != 'https' or url.username or url.password or url.port not in (None,443) or url.fragment
            or not (host in ALLOWED_HOSTS or host.endswith('.notify.windows.com'))):
        raise ValueError('Unsupported push provider')
    public = b64decode(keys.get('p256dh'),65)
    b64decode(keys.get('auth'),16)
    from cryptography.hazmat.primitives.asymmetric import ec
    ec.EllipticCurvePublicKey.from_encoded_point(ec.SECP256R1(),public)
    return {'endpoint':endpoint,'keys':{'p256dh':keys['p256dh'],'auth':keys['auth']}}


def playlist_live(root, manifest='final.m3u8', now=None, depth=0):
    """Resolve the actual player's master playlist; reject stale/VOD/escaped media."""
    now = time.time() if now is None else now
    root = Path(root).resolve()
    file = (root / manifest).resolve()
    if depth > 2 or not file.is_relative_to(root):
        return False
    try:
        if file.stat().st_size > 128*1024:
            return False
        text = file.read_text()
        if not text.startswith('#EXTM3U') or '#EXT-X-ENDLIST' in text:
            return False
        lines = [line.strip() for line in text.splitlines() if line.strip()]
        target = 5
        for line in lines:
            if line.startswith('#EXT-X-TARGETDURATION:'):
                target = min(30,max(1,float(line.split(':',1)[1])))
        targets=[]
        for line in lines:
            if line.startswith('#'):continue
            uri=urlsplit(line);path=unquote(uri.path)
            if uri.scheme and (uri.scheme not in ('http','https') or uri.hostname not in ('zrmm.ir','www.zrmm.ir','127.0.0.1')):
                targets.append(None);continue
            candidate=(root/path[len('/hls/'):]) if path.startswith('/hls/') else (file.parent/path)
            candidate=candidate.resolve()
            targets.append(candidate if candidate.is_relative_to(root) else None)
        if '#EXTINF:' not in text:
            return any(playlist_live(root,str(candidate.relative_to(root)),now,depth+1)
                       for candidate in targets[:8] if candidate is not None and candidate.suffix=='.m3u8')
        if not targets or targets[-1] is None or now-file.stat().st_mtime > max(30,target*3):
            return False
        last = targets[-1]
        return last.is_relative_to(root) and last.is_file() and last.stat().st_size > 0 and now-last.stat().st_mtime <= max(30,target*3)
    except (OSError, ValueError, UnicodeError):
        return False


def player_live(upstream,local=None,now=None):
    # Match stream.php: a local live/hls/final.m3u8 takes precedence over the Nginx origin.
    if local is not None and (Path(local)/'final.m3u8').is_file():return playlist_live(local,now=now)
    return playlist_live(upstream,now=now)


def studio_status_live(data, now=None):
    now=time.time() if now is None else now
    if not isinstance(data,dict) or data.get('publishing') is not True:return False
    if data.get('video_enabled') is not True and data.get('radio_enabled') is not True:return False
    try:
        age=now-float(data['published_at'])-float(data['buffer_seconds'])
        return data.get('segment_count',0)>0 and -5<=age<=60
    except (ValueError,TypeError,KeyError):return False


def studio_live(endpoint,now=None):
    # Transport failures do not establish a stopped broadcast or create a false restart.
    try:
        with urlopen(endpoint,timeout=3) as response:
            content=response.read(65537)
            if len(content)>65536:return None
            return studio_status_live(json.loads(content),now)
    except (OSError,ValueError):return None


class PushStore:
    def __init__(self, root, public_key, clock=time.time):
        self.root, self.public_key, self.clock = Path(root),public_key,clock
        self.root.mkdir(parents=True,exist_ok=True)
        self.db = self.root/'push.sqlite3'
        with self.connection() as db:
            db.executescript('''PRAGMA journal_mode=WAL;
                CREATE TABLE IF NOT EXISTS config (id INTEGER PRIMARY KEY CHECK(id=1), enabled INTEGER NOT NULL);
                INSERT OR IGNORE INTO config VALUES (1,1);
                CREATE TABLE IF NOT EXISTS subscriptions (endpoint TEXT PRIMARY KEY, payload TEXT NOT NULL,
                    created REAL NOT NULL, updated REAL NOT NULL);
                CREATE TABLE IF NOT EXISTS state (id INTEGER PRIMARY KEY CHECK(id=1), initialized INTEGER NOT NULL DEFAULT 0,
                    online INTEGER NOT NULL DEFAULT 0, last_live REAL NOT NULL DEFAULT 0, good INTEGER NOT NULL DEFAULT 0,
                    last_event REAL NOT NULL DEFAULT 0, checked REAL NOT NULL DEFAULT 0);
                INSERT OR IGNORE INTO state(id) VALUES(1);
                CREATE TABLE IF NOT EXISTS events(id TEXT PRIMARY KEY, created REAL NOT NULL, expires REAL NOT NULL);
                CREATE TABLE IF NOT EXISTS deliveries(event TEXT NOT NULL, endpoint TEXT NOT NULL,
                    state TEXT NOT NULL DEFAULT 'pending', attempts INTEGER NOT NULL DEFAULT 0,
                    next_attempt REAL NOT NULL, error TEXT NOT NULL DEFAULT '', PRIMARY KEY(event,endpoint));
                CREATE INDEX IF NOT EXISTS deliveries_due ON deliveries(state,next_attempt);
                CREATE TABLE IF NOT EXISTS rate_limits(client TEXT PRIMARY KEY, day INTEGER NOT NULL, amount INTEGER NOT NULL);
            ''')
            if 'source' not in {r['name'] for r in db.execute('PRAGMA table_info(state)')}:
                db.execute("ALTER TABLE state ADD COLUMN source TEXT NOT NULL DEFAULT 'legacy'")

    @contextmanager
    def connection(self):
        with closing(sqlite3.connect(self.db,timeout=10)) as db:
            db.row_factory=sqlite3.Row
            with db:yield db

    def config(self, admin=False):
        with self.connection() as db:
            enabled=bool(db.execute('SELECT enabled FROM config WHERE id=1').fetchone()[0])
            result={'enabled':enabled,'public_key':self.public_key}
            if admin:
                state=dict(db.execute('SELECT * FROM state WHERE id=1').fetchone())
                result.update(subscribers=db.execute('SELECT COUNT(*) FROM subscriptions').fetchone()[0],
                    online=bool(state['online']),last_checked=state['checked'],last_event=state['last_event'],
                    pending=db.execute("SELECT COUNT(*) FROM deliveries WHERE state='pending'").fetchone()[0],
                    failed=db.execute("SELECT COUNT(*) FROM deliveries WHERE state='failed'").fetchone()[0],
                    source=state['source'],
                    accepted=db.execute("SELECT COUNT(*) FROM deliveries WHERE state='sent'").fetchone()[0])
        return result

    def set_enabled(self, enabled):
        if not isinstance(enabled,bool):raise ValueError('Invalid enabled state')
        with self.connection() as db:
            db.execute('UPDATE config SET enabled=? WHERE id=1',(int(enabled),))
            if not enabled:db.execute("UPDATE deliveries SET state='cancelled' WHERE state='pending'")

    def subscribe(self, value, client=''):
        value=subscription(value)
        now=self.clock();day=int(now)//86400
        with self.connection() as db:
            db.execute('BEGIN IMMEDIATE')
            exists=db.execute('SELECT 1 FROM subscriptions WHERE endpoint=?',(value['endpoint'],)).fetchone()
            if not exists:
                count=db.execute('SELECT day,amount FROM rate_limits WHERE client=?',(client,)).fetchone()
                if count and count['day']==day and count['amount']>=1000:raise ValueError('Subscription rate limit reached')
                if db.execute('SELECT COUNT(*) FROM subscriptions').fetchone()[0]>=20000:raise ValueError('Subscription capacity reached')
                db.execute('''INSERT INTO rate_limits VALUES(?,?,1) ON CONFLICT(client) DO UPDATE SET
                    amount=CASE WHEN day=excluded.day THEN amount+1 ELSE 1 END,day=excluded.day''',(client,day))
            db.execute('''INSERT INTO subscriptions VALUES(?,?,?,?) ON CONFLICT(endpoint) DO UPDATE SET
                payload=excluded.payload,updated=excluded.updated''',(value['endpoint'],json.dumps(value),now,now))
        return True

    def unsubscribe(self,value):
        value=subscription(value)
        with self.connection() as db:
            row=db.execute('SELECT payload FROM subscriptions WHERE endpoint=?',(value['endpoint'],)).fetchone()
            if row and hmac.compare_digest(json.loads(row['payload'])['keys']['auth'],value['keys']['auth']):
                db.execute('DELETE FROM subscriptions WHERE endpoint=?',(value['endpoint'],))
                db.execute("UPDATE deliveries SET state='cancelled' WHERE endpoint=? AND state='pending'",(value['endpoint'],))

    def observe(self,active,source='legacy'):
        now=self.clock();event=None
        with self.connection() as db:
            db.execute('BEGIN IMMEDIATE')
            state=dict(db.execute('SELECT * FROM state WHERE id=1').fetchone())
            if state['source']!=source:
                db.execute('UPDATE state SET source=?,initialized=1,online=?,last_live=?,good=0,checked=? WHERE id=1',
                           (source,int(active),now if active else 0,now))
                db.execute("UPDATE deliveries SET state='cancelled' WHERE state='pending'")
                return None
            if not state['initialized']:
                db.execute('UPDATE state SET initialized=1,online=?,last_live=?,checked=? WHERE id=1',
                           (int(active),now if active else 0,now))
                return None  # Service startup must not announce an already-running broadcast.
            good=state['good']+1 if active else 0
            online=bool(state['online']);last_live=now if active else state['last_live'];last_event=state['last_event']
            if active and not online and good>=2:
                online=True
                enabled=bool(db.execute('SELECT enabled FROM config WHERE id=1').fetchone()[0])
                if enabled:
                    event=uuid.uuid4().hex;last_event=now
                    db.execute('INSERT INTO events VALUES(?,?,?)',(event,now,now+300))
                    db.execute('INSERT INTO deliveries(event,endpoint,next_attempt) SELECT ?,endpoint,? FROM subscriptions',(event,now))
            elif not active and online and now-last_live>=45:
                online=False
            db.execute('UPDATE state SET online=?,last_live=?,good=?,last_event=?,checked=? WHERE id=1',
                       (int(online),last_live,min(good,2),last_event,now))
        return event

    def due(self):
        now=self.clock()
        with self.connection() as db:
            db.execute("UPDATE deliveries SET state='expired' WHERE state='pending' AND event IN (SELECT id FROM events WHERE expires<?)",(now,))
            db.execute('DELETE FROM deliveries WHERE event IN (SELECT id FROM events WHERE created<?)',(now-7*86400,))
            db.execute('DELETE FROM events WHERE created<?',(now-7*86400,))
            db.execute('DELETE FROM rate_limits WHERE day<?',(int(now)//86400-1,))
            if not db.execute('SELECT enabled FROM config WHERE id=1').fetchone()[0]:return []
            rows=db.execute('''SELECT d.event,d.endpoint,d.attempts,s.payload,e.created,e.expires FROM deliveries d
                JOIN subscriptions s ON s.endpoint=d.endpoint JOIN events e ON e.id=d.event
                WHERE d.state='pending' AND d.next_attempt<=? ORDER BY e.created LIMIT 8''',(now,)).fetchall()
        return [dict(row) for row in rows]

    def deliver(self,item,sender):
        if self.clock()>item['expires']:return
        with self.connection() as db:
            ready=db.execute('''SELECT 1 FROM deliveries d JOIN subscriptions s ON s.endpoint=d.endpoint
                JOIN config c ON c.id=1 WHERE d.event=? AND d.endpoint=? AND d.state='pending' AND c.enabled=1''',
                (item['event'],item['endpoint'])).fetchone()
        if not ready:return
        payload={'title':'پخش زنده آغاز شد','body':'پخش زندهٔ حسینیه احمدی شروع شد. برای تماشا لمس کنید.',
                 'url':TRACK_URL,'event':item['event'],'created':item['created'],'expires':item['expires']}
        status=0
        try:
            status=sender(json.loads(item['payload']),payload,max(1,int(item['expires']-self.clock())))
            if status not in (200,201,202):raise ValueError('Push provider rejected request')
            state,error='sent',''
        except Exception as exc:
            response=getattr(exc,'response',None)
            status=getattr(response,'status_code',status) or 0
            # Never log endpoints, auth keys, provider response bodies or subscription data.
            error=f'{type(exc).__name__}: provider HTTP {status}'
            state='gone' if status in (404,410) else 'failed' if item['attempts']>=2 or 400<=status<500 and status!=429 else 'pending'
        with self.connection() as db:
            db.execute('''UPDATE deliveries SET state=?,attempts=attempts+1,next_attempt=?,error=?
                WHERE event=? AND endpoint=? AND state='pending' ''',
                (state,self.clock()+min(120,15*2**item['attempts']),error,item['event'],item['endpoint']))
            if state=='gone':db.execute('DELETE FROM subscriptions WHERE endpoint=?',(item['endpoint'],))


def keys(root):
    from cryptography.hazmat.primitives.asymmetric import ec
    from cryptography.hazmat.primitives import serialization
    file=Path(root)/'vapid.pem'
    file.parent.mkdir(parents=True,exist_ok=True)
    if not file.exists():
        private=ec.generate_private_key(ec.SECP256R1())
        with file.open('xb') as output:
            os.chmod(file,0o600)
            output.write(private.private_bytes(serialization.Encoding.PEM,serialization.PrivateFormat.PKCS8,serialization.NoEncryption()))
    else:private=serialization.load_pem_private_key(file.read_bytes(),password=None)
    public=private.public_key().public_bytes(serialization.Encoding.X962,serialization.PublicFormat.UncompressedPoint)
    return file,base64.urlsafe_b64encode(public).decode().rstrip('=')


def make_sender(private):
    import requests
    from pywebpush import webpush
    class DirectSession(requests.Session):
        def request(self,*args,**kwargs):
            kwargs['allow_redirects']=False
            return super().request(*args,**kwargs)
    def send(info,payload,ttl):
        with DirectSession() as session:
            session.trust_env=False
            response=webpush(info,json.dumps(payload,ensure_ascii=False),vapid_private_key=str(private),
                vapid_claims={'sub':'https://www.zrmm.ir'},timeout=8,ttl=ttl,
                headers={'Urgency':'high','Topic':'zrmm-live-start'},requests_session=session)
            return response.status_code
    return send


class Handler(BaseHTTPRequestHandler):
    def log_message(self,*args):pass
    def answer(self,status,value):
        data=json.dumps(value).encode()
        self.send_response(status);self.send_header('Content-Type','application/json');self.send_header('Cache-Control','no-store')
        self.send_header('Content-Length',str(len(data)));self.end_headers();self.wfile.write(data)
    def authorized(self):
        return hmac.compare_digest(self.headers.get('Authorization','').encode(),('Bearer '+self.server.token).encode())
    def do_GET(self):
        if not self.authorized():return self.answer(401,{'error':'Unauthorized'})
        if self.path=='/config':return self.answer(200,self.server.store.config(admin=True))
        if self.path=='/public-config':return self.answer(200,self.server.store.config())
        self.answer(404,{'error':'Not found'})
    def do_POST(self):
        if not self.authorized():return self.answer(401,{'error':'Unauthorized'})
        try:
            length=int(self.headers.get('Content-Length','0'))
            if not 0<length<=8192:raise ValueError('Invalid size')
            body=json.loads(self.rfile.read(length))
            if not isinstance(body,dict):raise ValueError('Invalid request')
            if self.path=='/subscribe':self.server.store.subscribe(body.get('subscription'),str(body.get('client',''))[:64])
            elif self.path=='/unsubscribe':self.server.store.unsubscribe(body.get('subscription'))
            elif self.path=='/config':self.server.store.set_enabled(body.get('enabled'))
            else:return self.answer(404,{'error':'Not found'})
            return self.answer(200,{'ok':True})
        except (ValueError,TypeError,KeyError):return self.answer(400,{'error':'Invalid request'})
        except sqlite3.Error:return self.answer(503,{'error':'Storage unavailable'})


def main():
    parser=argparse.ArgumentParser();parser.add_argument('--data',type=Path,default=Path('/var/lib/zrmm-push'))
    parser.add_argument('--hls',type=Path,default=Path('/var/www/zrmm-live-hls'))
    parser.add_argument('--local-hls',type=Path,default=Path('/var/www/zrmm/public_html/live/hls'))
    parser.add_argument('--studio-status',default='http://127.0.0.1:18742/api/status')
    parser.add_argument('--port',type=int,default=18743)
    args=parser.parse_args();token=os.environ.get('ZRMM_PUSH_TOKEN','')
    if len(token)<32:parser.error('Configure ZRMM_PUSH_TOKEN')
    private,public=keys(args.data);store=PushStore(args.data,public);sender=make_sender(private)
    def monitor():
        while True:
            try:
                active=studio_live(args.studio_status)
                if active is not None:store.observe(active,source='studio')
            except Exception as exc:print('Live monitor error: '+type(exc).__name__,flush=True)
            time.sleep(5)
    def dispatch():
        with ThreadPoolExecutor(max_workers=8) as pool:
            while True:
                try:list(pool.map(lambda item:store.deliver(item,sender),store.due()))
                except Exception as exc:print('Dispatch error: '+type(exc).__name__,flush=True)
                time.sleep(2)
    with ThreadingHTTPServer(('127.0.0.1',args.port),Handler) as server:
        server.store,server.token=store,token
        threading.Thread(target=monitor,daemon=True).start();threading.Thread(target=dispatch,daemon=True).start()
        server.serve_forever()


if __name__=='__main__':main()
