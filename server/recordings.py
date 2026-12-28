"""Bounded, authenticated recording archive. Capture receipts immediately; reuse normalized live media."""
from contextlib import contextmanager, suppress
import hashlib
import hmac
import json
import os
from pathlib import Path
import re
import shutil
import sqlite3
import subprocess
import threading
import time
from urllib.parse import urlsplit
import uuid
import unicodedata

DEFAULTS = {'enabled': True, 'keep_recent': 5, 'user_recent': 3, 'show_users': False,
            'show_subadmins': True, 'subadmins_manage': False, 'max_minutes': 60, 'gap_seconds': 30, 'source': 'studio'}
IDENTIFIER = re.compile(r'[a-f0-9]{32}')


def identifier(value):
    if not isinstance(value, str) or not IDENTIFIER.fullmatch(value):
        raise ValueError('Invalid recording identifier')
    return value


class Recordings:
    def __init__(self, origin, folder=None):
        self.origin = origin
        self.root = Path(folder or os.environ.get('ZRMM_RECORDINGS_ROOT') or origin.root / 'recordings')
        self.media, self.raw = self.root / 'media', self.root / 'raw'
        for folder in (self.root, self.media, self.raw): folder.mkdir(parents=True, exist_ok=True)
        self.db = self.root / 'archive.sqlite3'
        self.lock = threading.RLock()
        self.processing = False
        with self.connection() as db:
            db.executescript('''
                PRAGMA journal_mode=WAL;
                CREATE TABLE IF NOT EXISTS options (id INTEGER PRIMARY KEY CHECK(id=1), value TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS recordings (
                    id TEXT PRIMARY KEY, started REAL NOT NULL, ended REAL NOT NULL, received REAL NOT NULL,
                    state TEXT NOT NULL, source TEXT NOT NULL DEFAULT 'studio', has_video INTEGER NOT NULL DEFAULT 0, has_audio INTEGER NOT NULL DEFAULT 0,
                    pinned INTEGER NOT NULL DEFAULT 0, visible INTEGER NOT NULL DEFAULT 1,
                    finalized_at REAL, finalized_by TEXT, finalizer_id INTEGER,
                    declared_at REAL, declared_by TEXT, title TEXT NOT NULL DEFAULT '', error TEXT NOT NULL DEFAULT '',
                    video_bytes INTEGER NOT NULL DEFAULT 0, audio_bytes INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE IF NOT EXISTS receipts (
                    recording TEXT NOT NULL, track TEXT NOT NULL, stamp REAL NOT NULL, duration REAL NOT NULL, filename TEXT NOT NULL,
                    PRIMARY KEY(recording,track,stamp));
                CREATE TABLE IF NOT EXISTS chunks (
                    recording TEXT NOT NULL, stamp REAL NOT NULL, duration REAL NOT NULL, filename TEXT NOT NULL,
                    PRIMARY KEY(recording,stamp));
                CREATE TABLE IF NOT EXISTS legacy_seen (key TEXT PRIMARY KEY, received REAL NOT NULL);
                CREATE TABLE IF NOT EXISTS audit (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, recording TEXT, at REAL NOT NULL,
                    actor_id INTEGER NOT NULL, actor_name TEXT NOT NULL, action TEXT NOT NULL, details TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS recording_order ON recordings(started DESC);
                CREATE TABLE IF NOT EXISTS folders(id TEXT PRIMARY KEY,name TEXT NOT NULL,label_key TEXT NOT NULL UNIQUE);
                CREATE TABLE IF NOT EXISTS tags(id TEXT PRIMARY KEY,name TEXT NOT NULL,label_key TEXT NOT NULL UNIQUE);
                CREATE TABLE IF NOT EXISTS recording_tags(recording TEXT NOT NULL,tag TEXT NOT NULL,PRIMARY KEY(recording,tag));
            ''')
            if 'folder_id' not in {r['name'] for r in db.execute('PRAGMA table_info(recordings)')}:
                db.execute('ALTER TABLE recordings ADD COLUMN folder_id TEXT')
            db.execute("UPDATE recordings SET state='waiting' WHERE state='processing'")
        os.chmod(self.db, 0o600)
        self.last_error = ''
        self.legacy_tracks = None
        self.legacy_probe_at = 0

    @contextmanager
    def connection(self):
        db = sqlite3.connect(self.db, timeout=10)
        db.row_factory = sqlite3.Row
        try:
            with db: yield db
        finally: db.close()

    def settings(self):
        with self.connection() as db: row = db.execute('SELECT value FROM options WHERE id=1').fetchone()
        return dict(DEFAULTS, **(json.loads(row[0]) if row else {}))

    @staticmethod
    def actor(values):
        value = values.get('actor', {})
        if not isinstance(value, dict) or value.get('role') not in ('admin_main', 'admin_sub', 'user', 'user_sub'):
            raise PermissionError('Login required')
        key, name = value.get('id'), value.get('name', '')
        if type(key) is not int or key <= 0 or not isinstance(name, str) or not 0 < len(name) <= 160 or any(ord(c) < 32 for c in name):
            raise PermissionError('Invalid account')
        return value

    def capabilities(self, actor):
        settings = self.settings()
        role = actor['role']
        main = role == 'admin_main'
        sub = role == 'admin_sub'
        legacy_view = main or (settings['show_subadmins'] if sub else settings['show_users'])
        legacy_manage = main or sub and settings['show_subadmins'] and settings['subadmins_manage']
        level = actor.get('archive_level', 2 if main or sub else 1)
        custom = actor.get('access_custom') is True
        return {'view': level >= 1 and (custom or legacy_view),
                'manage': level >= 2 and (custom or legacy_manage),
                'configure': actor.get('recordings_settings_level', 2 if main else 0) >= 2,
                'settings_view': actor.get('recordings_settings_level', 2 if main else 0) >= 1}

    def configure(self, values, actor):
        if not self.capabilities(actor)['configure']: raise PermissionError('Recording settings management is disabled')
        if not isinstance(values, dict) or set(values) != set(DEFAULTS): raise ValueError('Incomplete recording settings')
        for key in ('enabled', 'show_users', 'show_subadmins', 'subadmins_manage'):
            if type(values[key]) is not bool: raise ValueError('Invalid switch: ' + key)
        for key, low, high in [('keep_recent', 1, 200), ('user_recent', 0, 200), ('max_minutes', 1, 1440), ('gap_seconds', 10, 300)]:
            if type(values[key]) is not int or not low <= values[key] <= high: raise ValueError('Invalid value: ' + key)
        if values['source'] not in ('studio', 'legacy'): raise ValueError('Invalid recording source')
        if values['user_recent'] > values['keep_recent']: raise ValueError('Visible recent count exceeds retention count')
        old = self.settings()
        with self.lock, self.connection() as db:
            db.execute('INSERT OR REPLACE INTO options VALUES(1,?)', (json.dumps(values),))
            if not values['enabled'] or old['source'] != values['source']: db.execute("UPDATE recordings SET state='waiting' WHERE state='recording'")
            self.audit(db, '', actor, 'settings', values)
        return {'ok': True}

    @staticmethod
    def audit(db, key, actor, action, details):
        db.execute('INSERT INTO audit(recording,at,actor_id,actor_name,action,details) VALUES(?,?,?,?,?,?)',
                   (key, time.time(), actor['id'], actor['name'], action, json.dumps(details, ensure_ascii=False)))

    def media_path(self, key, kind):
        identifier(key)
        if kind not in ('video', 'audio'): raise ValueError('Invalid media type')
        return self.media / (key + ('.mp4' if kind == 'video' else '.m4a'))

    def list(self, actor):
        capabilities, settings = self.capabilities(actor), self.settings()
        if not capabilities['view']: raise PermissionError('Archive access is disabled')
        with self.lock, self.connection() as db:
            if capabilities['manage'] or (not actor.get('access_custom') and actor['role'] in ('admin_main', 'admin_sub')):
                rows = db.execute("SELECT * FROM recordings WHERE state!='deleting' ORDER BY started DESC,id DESC").fetchall()
            else:
                rows = db.execute("SELECT * FROM recordings WHERE state='ready' AND visible=1 AND (pinned=1 OR id IN "
                                  "(SELECT id FROM recordings WHERE state='ready' AND visible=1 AND pinned=0 ORDER BY started DESC,id DESC LIMIT ?)) "
                                  "ORDER BY started DESC,id DESC", (settings['user_recent'],)).fetchall()
            folders = [dict(r) for r in db.execute('SELECT id,name FROM folders ORDER BY name')]
            tags = {r['id']: dict(r) for r in db.execute('SELECT id,name FROM tags ORDER BY name')}
            memberships = list(db.execute('SELECT recording,tag FROM recording_tags'))
        allowed_ids = {r['id'] for r in rows}
        record_tags = {}
        tag_counts, folder_counts = {}, {}
        for member in memberships:
            if member['recording'] in allowed_ids and member['tag'] in tags:
                record_tags.setdefault(member['recording'], []).append(tags[member['tag']])
                tag_counts[member['tag']] = tag_counts.get(member['tag'], 0) + 1
        items = []
        for row in rows:
            item = {key: row[key] for key in ('id', 'started', 'ended', 'state', 'has_audio', 'has_video', 'pinned', 'visible',
                                             'title', 'source', 'video_bytes', 'audio_bytes', 'declared_at', 'declared_by', 'folder_id')}
            item['tags'] = record_tags.get(row['id'], [])
            folder_counts[row['folder_id']] = folder_counts.get(row['folder_id'], 0) + 1
            if capabilities['manage'] or (not actor.get('access_custom') and actor['role'] in ('admin_main', 'admin_sub')):
                item.update({key: row[key] for key in ('finalized_at', 'finalized_by', 'finalizer_id', 'error')})
            items.append(item)
        usage = shutil.disk_usage(self.root)
        return {'items': items, 'capabilities': capabilities, 'settings': settings if capabilities['configure'] else None,
                'folders': [dict(f, count=folder_counts.get(f['id'], 0)) for f in folders if capabilities['manage'] or folder_counts.get(f['id'])],
                'tags': [dict(t, count=tag_counts.get(t['id'], 0)) for t in tags.values() if capabilities['manage'] or tag_counts.get(t['id'])],
                'server_time': time.time(), 'free_bytes': usage.free if capabilities['manage'] else None,
                'last_error': self.last_error if capabilities['manage'] else ''}

    def allowed(self, key, actor):
        return next((row for row in self.list(actor)['items'] if row['id'] == key), None)

    @staticmethod
    def label(value):
        if not isinstance(value, str): raise ValueError('Invalid label')
        value = unicodedata.normalize('NFKC', value).strip()
        if not 1 <= len(value) <= 60 or any(ord(c) < 32 for c in value): raise ValueError('Label must contain 1 to 60 characters')
        return value, value.replace('ي', 'ی').replace('ك', 'ک').casefold()

    def collection_action(self, values, actor):
        if not self.capabilities(actor)['manage']: raise PermissionError('Archive management is disabled')
        action = values['action']; table = 'folders' if action.startswith('folder_') else 'tags'
        with self.lock, self.connection() as db:
            if action.endswith('_create'):
                name, normalized = self.label(values.get('name'))
                old = db.execute('SELECT id FROM ' + table + ' WHERE label_key=?', (normalized,)).fetchone()
                key = old['id'] if old else uuid.uuid4().hex
                if not old: db.execute('INSERT INTO ' + table + ' VALUES(?,?,?)', (key, name, normalized))
            else:
                key = identifier(values.get('id'))
                if not db.execute('SELECT 1 FROM ' + table + ' WHERE id=?', (key,)).fetchone(): raise FileNotFoundError('Collection not found')
                if action.endswith('_rename'):
                    name, normalized = self.label(values.get('name'))
                    if db.execute('SELECT 1 FROM ' + table + ' WHERE label_key=? AND id!=?', (normalized, key)).fetchone(): raise ValueError('A label with this name already exists')
                    db.execute('UPDATE ' + table + ' SET name=?,label_key=? WHERE id=?', (name, normalized, key))
                elif action.endswith('_delete'):
                    if table == 'folders': db.execute('UPDATE recordings SET folder_id=NULL WHERE folder_id=?', (key,))
                    else: db.execute('DELETE FROM recording_tags WHERE tag=?', (key,))
                    db.execute('DELETE FROM ' + table + ' WHERE id=?', (key,))
                else: raise ValueError('Invalid collection action')
            self.audit(db, '', actor, action, {k:v for k,v in values.items() if k!='actor'})
        return {'ok': True, 'id': key}

    def bulk(self, values, actor):
        if not self.capabilities(actor)['manage']: raise PermissionError('Archive management is disabled')
        keys, mode = values.get('ids'), values.get('mode')
        if not isinstance(keys, list) or not 1 <= len(keys) <= 200: raise ValueError('Select 1 to 200 recordings')
        keys = list(dict.fromkeys(identifier(k) for k in keys))
        if mode not in ('delete', 'move', 'tags_add', 'tags_remove'): raise ValueError('Invalid bulk operation')
        with self.lock, self.connection() as db:
            rows = db.execute('SELECT id,state FROM recordings WHERE id IN (' + ','.join('?' for _ in keys) + ')', keys).fetchall()
            if len(rows) != len(keys) or any(r['state'] == 'deleting' for r in rows): raise FileNotFoundError('Some recordings are no longer available; refresh the list')
            if mode == 'delete':
                if any(r['state'] in ('recording','processing') for r in rows): raise ValueError('Wait until recording or conversion finishes before deleting')
                db.executemany("UPDATE recordings SET pinned=0,state='deleting' WHERE id=?", [(k,) for k in keys])
            elif mode == 'move':
                folder = values.get('folder_id') or None
                if folder is not None:
                    identifier(folder)
                    if not db.execute('SELECT 1 FROM folders WHERE id=?', (folder,)).fetchone(): raise FileNotFoundError('Folder not found')
                db.executemany('UPDATE recordings SET folder_id=? WHERE id=?', [(folder,k) for k in keys])
            else:
                labels = values.get('tags')
                if not isinstance(labels, list) or not 1 <= len(labels) <= 12: raise ValueError('Select 1 to 12 tags')
                selected = set()
                for value in labels:
                    name, normalized = self.label(value)
                    old = db.execute('SELECT id FROM tags WHERE label_key=?', (normalized,)).fetchone()
                    if old: selected.add(old['id'])
                    elif mode == 'tags_add':
                        tag = uuid.uuid4().hex; db.execute('INSERT INTO tags VALUES(?,?,?)', (tag,name,normalized)); selected.add(tag)
                for key in keys:
                    if mode == 'tags_add':
                        existing = {r[0] for r in db.execute('SELECT tag FROM recording_tags WHERE recording=?', (key,))}
                        if len(existing | selected) > 12: raise ValueError('A recording would exceed the 12-tag limit; no changes were saved')
                        db.executemany('INSERT OR IGNORE INTO recording_tags VALUES(?,?)', [(key,t) for t in selected])
                    else:
                        db.executemany('DELETE FROM recording_tags WHERE recording=? AND tag=?', [(key,t) for t in selected])
            self.audit(db, '', actor, 'bulk_' + mode, {k:v for k,v in values.items() if k != 'actor'})
        if mode == 'delete': self.prune()
        return {'ok': True, 'count': len(keys)}

    def action(self, values):
        actor = self.actor(values)
        action = values.get('action')
        if action == 'capabilities': return {'capabilities': self.capabilities(actor)}
        if action == 'settings_read':
            caps = self.capabilities(actor)
            if not caps['settings_view']: raise PermissionError('Recording settings access is disabled')
            return {'settings': self.settings(), 'capabilities': caps}
        if action == 'list': return self.list(actor)
        if action == 'settings': return self.configure(values.get('settings'), actor)
        if action == 'bulk': return self.bulk(values, actor)
        if action in ('folder_create','folder_rename','folder_delete','tag_create','tag_rename','tag_delete'):
            return self.collection_action(values, actor)
        key = identifier(values.get('id'))
        if action == 'resolve':
            item = self.allowed(key, actor)
            if not item or item['state'] != 'ready': raise PermissionError('Recording is not available')
            kind = values.get('kind')
            path = self.media_path(key, kind)
            if not item['video_bytes' if kind == 'video' else 'audio_bytes'] or not path.is_file(): raise FileNotFoundError('Media not available')
            return {'file': path.name, 'bytes': path.stat().st_size, 'kind': kind,
                    'name': 'ZRMM-' + time.strftime('%Y%m%d-%H%M%S', time.gmtime(item['started'])) + ('.mp4' if kind == 'video' else '.m4a')}
        if not self.capabilities(actor)['manage']: raise PermissionError('Archive management is disabled')
        with self.lock, self.connection() as db:
            row = db.execute('SELECT * FROM recordings WHERE id=?', (key,)).fetchone()
            if not row or row['state'] == 'deleting': raise FileNotFoundError('Recording not found')
            if action == 'pin':
                declared_by = values.get('declared_by') or actor['name']
                declared_at = values.get('declared_at') or time.time()
                title = values.get('title', row['title'])
                if not isinstance(declared_by, str) or not 0 < len(declared_by) <= 160 or not isinstance(title, str) or len(title) > 160:
                    raise ValueError('Invalid finalization details')
                if any(ord(c) < 32 for c in declared_by + title) or type(declared_at) not in (int, float) or not 946684800 <= declared_at <= 4102444800:
                    raise ValueError('Invalid finalization date')
                db.execute('UPDATE recordings SET pinned=1,finalized_at=?,finalized_by=?,finalizer_id=?,declared_at=?,declared_by=?,title=? WHERE id=?',
                           (time.time(), actor['name'], actor['id'], declared_at, declared_by, title, key))
            elif action == 'unpin':
                db.execute('UPDATE recordings SET pinned=0 WHERE id=?', (key,))
            elif action == 'visibility':
                if type(values.get('visible')) is not bool: raise ValueError('Invalid visibility')
                db.execute('UPDATE recordings SET visible=? WHERE id=?', (int(values['visible']), key))
            elif action == 'retry':
                if row['state'] not in ('failed', 'waiting'): raise ValueError('Recording is not waiting for conversion')
                db.execute("UPDATE recordings SET state='waiting',error='__rebuild_raw__' WHERE id=?", (key,))
            elif action == 'organize':
                title = values.get('title', row['title'])
                if not isinstance(title, str) or len(title) > 160 or any(ord(c) < 32 for c in title): raise ValueError('Invalid recording title')
                folder = values.get('folder_id') or None
                if folder is not None:
                    identifier(folder)
                    if not db.execute('SELECT 1 FROM folders WHERE id=?', (folder,)).fetchone(): raise FileNotFoundError('Folder not found')
                labels = values.get('tags', [])
                if not isinstance(labels, list) or len(labels) > 12: raise ValueError('At most 12 tags are allowed')
                selected = []
                for value in labels:
                    name, normalized = self.label(value)
                    tag = db.execute('SELECT id FROM tags WHERE label_key=?', (normalized,)).fetchone()
                    tag = tag['id'] if tag else uuid.uuid4().hex
                    db.execute('INSERT OR IGNORE INTO tags VALUES(?,?,?)', (tag, name, normalized))
                    selected.append(tag)
                db.execute('UPDATE recordings SET folder_id=?,title=? WHERE id=?', (folder, title.strip(), key))
                db.execute('DELETE FROM recording_tags WHERE recording=?', (key,))
                db.executemany('INSERT OR IGNORE INTO recording_tags VALUES(?,?)', [(key, tag) for tag in selected])
            elif action == 'delete':
                if row['state'] in ('recording','processing'): raise ValueError('Wait until recording or conversion finishes before deleting')
                db.execute("UPDATE recordings SET pinned=0,state='deleting' WHERE id=?", (key,))
            else: raise ValueError('Invalid archive action')
            self.audit(db, key, actor, action, {k: v for k, v in values.items() if k != 'actor'})
        if action == 'delete': self.prune()
        return {'ok': True}

    def receive(self, track, stamp, duration, path, source='studio'):
        settings = self.settings()
        if not settings['enabled'] or settings['source'] != source: return
        now = time.time()
        if shutil.disk_usage(self.root).free < 2 * 1024 ** 3: raise OSError('Recording paused: less than 2 GiB free disk space')
        with self.lock, self.connection() as db:
            # Late matching packets can enrich a waiting session, but cannot reopen a finished file.
            row = db.execute("SELECT * FROM recordings WHERE state IN ('recording','waiting') AND source=? AND started<? AND ended>? "
                             "ORDER BY started DESC LIMIT 1", (source, stamp + duration, stamp)).fetchone()
            if row is None:
                row = db.execute("SELECT * FROM recordings WHERE state='recording' AND source=? ORDER BY started DESC LIMIT 1", (source,)).fetchone()
                if row and (stamp > row['ended'] + settings['gap_seconds'] or stamp >= row['started'] + settings['max_minutes'] * 60 or now - row['received'] > settings['gap_seconds']):
                    db.execute("UPDATE recordings SET state='waiting' WHERE id=?", (row['id'],)); row = None
            if row is not None and row['state'] == 'recording' and stamp >= row['started'] + settings['max_minutes'] * 60:
                db.execute("UPDATE recordings SET state='waiting' WHERE id=?", (row['id'],)); row = None
            if row is None:
                key = uuid.uuid4().hex
                db.execute('INSERT INTO recordings(id,started,ended,received,state,source) VALUES(?,?,?,?,?,?)', (key, stamp, stamp + duration, now, 'recording', source))
            else: key = row['id']
            folder = self.raw / key; folder.mkdir(exist_ok=True, mode=0o700)
            name = track + '-' + hashlib.sha256((str(stamp) + str(path.name)).encode()).hexdigest()[:32] + '.ts'
            target = folder / name
            if not target.exists():
                try: os.link(path, target)
                except OSError: shutil.copyfile(path, target)
            db.execute('INSERT OR IGNORE INTO receipts VALUES(?,?,?,?,?)', (key, track, stamp, duration, name))
            db.execute('UPDATE recordings SET started=MIN(started,?),ended=MAX(ended,?),received=?,has_video=MAX(has_video,?),has_audio=MAX(has_audio,?) WHERE id=?',
                       (stamp, stamp + duration, now, int(track == 'video'), int(track == 'audio'), key))

    def published(self, stamp, duration, path, source='studio'):
        with self.lock, self.connection() as db:
            rows = db.execute("SELECT id FROM recordings WHERE state IN ('recording','waiting') AND source=? AND started<? AND ended>?", (source, stamp + duration, stamp)).fetchall()
            for row in rows:
                key = row['id']; folder = self.raw / key; folder.mkdir(exist_ok=True, mode=0o700)
                name = 'mux-' + str(stamp) + '.ts'; target = folder / name
                if not target.exists():
                    try: os.link(path, target)
                    except OSError: shutil.copyfile(path, target)
                db.execute('INSERT OR IGNORE INTO chunks VALUES(?,?,?,?)', (key, stamp, duration, name))

    def prune(self):
        # Reserve deletion atomically against finalization, then release the ingest lock before filesystem work.
        with self.lock:
            settings = self.settings()
            with self.connection() as db:
                rows = db.execute("SELECT id,state FROM recordings WHERE pinned=0 AND state!='deleting' ORDER BY started DESC,id DESC").fetchall()
                doomed = [row['id'] for row in rows[settings['keep_recent']:] if row['state'] not in ('recording','processing')]
                db.executemany("UPDATE recordings SET state='deleting' WHERE id=? AND pinned=0", [(key,) for key in doomed])
                doomed = [row['id'] for row in db.execute("SELECT id FROM recordings WHERE state='deleting' AND pinned=0")]
        for key in doomed:
            for kind in ('video', 'audio'):
                final = self.media_path(key, kind)
                for path in (final, final.with_name(key + '.partial' + final.suffix)):
                    with suppress(FileNotFoundError): path.unlink()
            folder = self.raw / identifier(key)
            if folder.exists() and not folder.is_symlink(): shutil.rmtree(folder)
            with self.lock, self.connection() as db:
                db.execute('DELETE FROM receipts WHERE recording=?', (key,))
                db.execute('DELETE FROM chunks WHERE recording=?', (key,))
                db.execute('DELETE FROM recording_tags WHERE recording=?', (key,))
                db.execute("DELETE FROM recordings WHERE id=? AND pinned=0 AND state='deleting'", (key,))

    def scan_legacy(self, base=None):
        base = Path(base or '/var/www/zrmm-live-hls').resolve()
        playlist = base / 'final.m3u8'
        if not playlist.is_file() or time.time() - playlist.stat().st_mtime > 30: return
        content = playlist.read_text(encoding='utf-8')[:262144]
        if '#EXT-X-STREAM-INF' in content:
            variants = re.findall(r'#EXT-X-STREAM-INF:([^\n]*)\n([^#\n]+)', content)
            if not variants: return
            variant = max(variants, key=lambda pair: int((re.search(r'BANDWIDTH=(\d+)', pair[0]) or [None, '0'])[1]))[1].strip()
            playlist = (base / variant).resolve()
            if base not in playlist.parents or playlist.suffix != '.m3u8': return
            content = playlist.read_text(encoding='utf-8')[:262144]
        for duration, name in re.findall(r'#EXTINF:([0-9.]+),[^\n]*\n([^#\n]+)', content):
            path = (playlist.parent / name.strip()).resolve()
            if base not in path.parents or path.suffix != '.ts' or not path.is_file(): continue
            info = path.stat(); duration = float(duration)
            if not 0 < duration <= 60 or time.time() - info.st_mtime > self.settings()['gap_seconds'] + duration: continue
            key = hashlib.sha256((str(path) + str(info.st_mtime_ns) + str(info.st_size)).encode()).hexdigest()
            with self.connection() as db:
                if db.execute('SELECT 1 FROM legacy_seen WHERE key=?', (key,)).fetchone(): continue
            if self.legacy_tracks is None or time.time() - self.legacy_probe_at > 60:
                probe = str(Path(self.origin.ffmpeg).with_name('ffprobe.exe' if str(self.origin.ffmpeg).endswith('.exe') else 'ffprobe'))
                result = subprocess.check_output([probe, '-v', 'error', '-show_entries', 'stream=codec_type', '-of', 'json', str(path)], timeout=8)
                self.legacy_tracks = {stream['codec_type'] for stream in json.loads(result).get('streams', [])}
                self.legacy_probe_at = time.time()
            stamp = info.st_mtime - duration
            for track in ('video', 'audio'):
                if track in self.legacy_tracks: self.receive(track, stamp, duration, path, source='legacy')
            self.published(stamp, duration, path, source='legacy')
            with self.connection() as db:
                db.execute('INSERT OR IGNORE INTO legacy_seen VALUES(?,?)', (key, time.time()))
                db.execute('DELETE FROM legacy_seen WHERE received<?', (time.time() - 86400,))

    def tick(self):
        settings, now = self.settings(), time.time()
        if settings['enabled'] and settings['source'] == 'legacy': self.scan_legacy()
        with self.lock, self.connection() as db:
            db.execute("UPDATE recordings SET state='waiting' WHERE state='recording' AND received<?", (now - settings['gap_seconds'],))
            rows = db.execute("SELECT * FROM recordings WHERE state='waiting' ORDER BY started DESC").fetchall()
            chosen = None
            for row in rows:
                chunks = db.execute('SELECT stamp,duration FROM chunks WHERE recording=? ORDER BY stamp', (row['id'],)).fetchall()
                cursor = row['started']; complete = bool(chunks)
                for chunk in chunks:
                    if chunk['stamp'] > cursor + .15: complete = False; break
                    cursor = max(cursor, chunk['stamp'] + chunk['duration'])
                complete = complete and cursor >= row['ended'] - .1
                recover = row['error'] == '__rebuild_raw__' or now - row['received'] > self.origin.buffer() + 120
                if complete or recover:
                    chosen = dict(row); chosen['_raw'] = not complete
                    db.execute("UPDATE recordings SET state='processing',error='' WHERE id=?", (row['id'],))
                    break
        if chosen: self.convert(chosen)
        self.prune()

    def convert(self, row):
        key = row['id']; folder = self.raw / key
        try:
            with self.connection() as db: chunks = db.execute('SELECT * FROM chunks WHERE recording=? ORDER BY stamp', (key,)).fetchall()
            listing = folder / 'concat.txt'
            listing.write_text(''.join("file '" + c['filename'] + "'\n" for c in chunks), encoding='utf-8')
            args = [self.origin.ffmpeg, '-hide_banner', '-loglevel', 'error', '-nostdin', '-y', '-threads', '1',
                    '-f', 'concat', '-safe', '1', '-i', str(listing)]
            raw_mode = row.get('_raw', False)
            if raw_mode:
                args = [self.origin.ffmpeg, '-hide_banner', '-loglevel', 'error', '-nostdin', '-y']
                input_indices, offsets = {}, {}
                with self.connection() as db:
                    for track in ('video', 'audio'):
                        if not row['has_' + track]: continue
                        parts = db.execute('SELECT * FROM receipts WHERE recording=? AND track=? ORDER BY stamp', (key, track)).fetchall()
                        if not parts: continue
                        raw_list = folder / (track + '.concat.txt')
                        lines = []
                        for index, part in enumerate(parts):
                            length = max(part['duration'], parts[index + 1]['stamp'] - part['stamp']) if index + 1 < len(parts) else part['duration']
                            lines.append("file '" + part['filename'] + "'\nduration " + str(length) + '\n')
                        raw_list.write_text(''.join(lines), encoding='utf-8')
                        input_indices[track] = len(input_indices); offsets[track] = max(0, parts[0]['stamp'] - row['started'])
                        args += ['-threads', '1', '-f', 'concat', '-safe', '1', '-i', str(raw_list)]
                total = str(row['ended'] - row['started'])
            outputs = []
            for kind, enabled in [('video', row['has_video']), ('audio', row['has_audio'])]:
                if not enabled: continue
                final = self.media_path(key, kind); temporary = final.with_name(key + '.partial' + final.suffix)
                if raw_mode:
                    if kind == 'video':
                        args += ['-map', str(input_indices['video']) + ':v:0']
                        if row['has_audio']: args += ['-map', str(input_indices['audio']) + ':a:0']
                        args += ['-filter_threads', '1', '-vf', 'setpts=PTS-STARTPTS,scale=1920:1080:force_original_aspect_ratio=decrease,pad=1920:1080:(ow-iw)/2:(oh-ih)/2,setsar=1,tpad=start_mode=clone:start_duration=' + str(offsets['video']) + ':stop_mode=clone:stop_duration=' + total + ',fps=25',
                                 '-c:v', 'libx264', '-preset', 'veryfast', '-crf', '22', '-threads', '2', '-pix_fmt', 'yuv420p']
                    else: args += ['-map', str(input_indices['audio']) + ':a:0', '-vn']
                    if row['has_audio']:
                        args += ['-af', 'asetpts=PTS-STARTPTS,adelay=' + str(round(offsets['audio'] * 1000)) + ':all=1,aresample=async=1:first_pts=0,apad', '-c:a', 'aac', '-b:a', '128k', '-ac', '2']
                    args += ['-t', total]
                else:
                    args += (['-map', '0:v:0', '-map', '0:a:0?', '-c', 'copy'] if kind == 'video' else ['-map', '0:a:0', '-vn', '-c:a', 'copy'])
                args += ['-movflags', '+faststart', '-avoid_negative_ts', 'make_zero', str(temporary)]
                outputs.append((temporary, final))
            if not outputs: raise ValueError('No media was received')
            if os.name != 'nt': args = ['/usr/bin/nice', '-n', '10'] + args
            result = subprocess.run(args, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, timeout=max(120, (row['ended'] - row['started']) * (3 if raw_mode else .5)))
            if result.returncode: raise RuntimeError(result.stderr.decode('utf-8', 'replace')[-1000:])
            if any(temporary.stat().st_size < 100 for temporary, final in outputs): raise ValueError('Empty recording output')
            for temporary, final in outputs:
                os.chmod(temporary, 0o640); os.replace(temporary, final)
            with self.lock, self.connection() as db:
                db.execute("UPDATE recordings SET state='ready',error='',video_bytes=?,audio_bytes=? WHERE id=?", (
                    self.media_path(key, 'video').stat().st_size if row['has_video'] else 0,
                    self.media_path(key, 'audio').stat().st_size if row['has_audio'] else 0, key))
                self.last_error = ''
            # Only archive-owned links are removed. Live spool files remain available.
            if folder.exists() and not folder.is_symlink(): shutil.rmtree(folder)
        except Exception as error:
            for kind in ('video', 'audio'):
                final = self.media_path(key, kind)
                with suppress(FileNotFoundError): final.with_name(key + '.partial' + final.suffix).unlink()
            with self.lock, self.connection() as db:
                db.execute("UPDATE recordings SET state='failed',error=? WHERE id=?", (str(error)[-1000:], key))
            self.last_error = 'آماده‌سازی یک ضبط ناموفق بود؛ فایل‌های دریافتی حفظ شده‌اند.'

    def maintain(self):
        while True:
            try: self.tick()
            except Exception as error:
                self.last_error = str(error)[-500:]
                self.origin.issue('recording-archive', 'Recording archive maintenance failed', error=error)
            time.sleep(2)


def handle(handler):
    if urlsplit(handler.path).path != '/api/recordings': return False
    origin = handler.server.origin
    if not hmac.compare_digest(handler.headers.get('Authorization', '').encode(), ('Bearer ' + origin.control_token).encode()):
        handler.json(401, {'error': 'Authentication required'}); return True
    try:
        size = int(handler.headers.get('Content-Length', 0))
        if not 0 < size <= 16384: raise ValueError('Invalid request size')
        values = json.loads(handler.rfile.read(size))
        if not isinstance(values, dict): raise ValueError('Invalid request')
        handler.json(200, origin.recordings.action(values))
    except PermissionError as error: handler.json(403, {'error': str(error)})
    except FileNotFoundError as error: handler.json(404, {'error': str(error)})
    except (ValueError, KeyError, TypeError) as error: handler.json(400, {'error': str(error)})
    except (OSError, sqlite3.Error) as error: handler.json(503, {'error': 'Recording archive storage unavailable'})
    return True
