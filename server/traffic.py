"""Count compressed upload body bytes as they arrive, independently of segment completion."""
from collections import deque
from contextlib import closing
import sqlite3
import threading
import time


class TrafficMeter:
    def __init__(self, database, clock=time.time):
        self.database, self.clock = database, clock
        self.lock = threading.Lock()
        self.buckets, self.pending = {}, {}
        self.segments = {track: deque(maxlen=120) for track in ('audio', 'video')}
        self.pending_segments = []
        self.last_tick = int(clock()) - 1
        self.persisted = True
        self.stopping = threading.Event()
        with closing(sqlite3.connect(database, timeout=10)) as db, db:
            db.executescript('''
                CREATE TABLE IF NOT EXISTS traffic_seconds (
                    second INTEGER PRIMARY KEY, audio INTEGER NOT NULL, video INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS traffic_segments (
                    id INTEGER PRIMARY KEY, received REAL NOT NULL, track TEXT NOT NULL,
                    bytes INTEGER NOT NULL, duration INTEGER NOT NULL);
                CREATE INDEX IF NOT EXISTS traffic_segments_received ON traffic_segments(received);
                CREATE INDEX IF NOT EXISTS traffic_segments_track ON traffic_segments(track,id);
            ''')
            for second, audio, video in db.execute('SELECT * FROM traffic_seconds WHERE second>=?', (int(clock()) - 900,)):
                self.buckets[second] = {'audio': audio, 'video': video}
            for track in self.segments:
                rows = db.execute('SELECT received,bytes,duration FROM traffic_segments WHERE track=? ORDER BY id DESC LIMIT 120',
                                  (track,)).fetchall()
                self.segments[track].extend(reversed(rows))

    def _tick(self, now):
        second = int(now)
        for stamp in range(max(self.last_tick + 1, second - 900), second + 1):
            self.buckets.setdefault(stamp, {'audio': 0, 'video': 0})
            self.pending.setdefault(stamp, {'audio': 0, 'video': 0})
        self.last_tick = max(self.last_tick, second)
        for stamp in list(self.buckets):
            if stamp < second - 900:
                del self.buckets[stamp]

    def record(self, track, size, now=None):
        if track not in self.segments or size <= 0:
            return
        now = self.clock() if now is None else now
        with self.lock:
            self._tick(now)
            self.buckets[int(now)][track] += size
            self.pending.setdefault(int(now), {'audio': 0, 'video': 0})[track] += size

    def segment(self, track, size, duration):
        now = self.clock()
        with self.lock:
            self.segments[track].append((now, size, duration))
            self.pending_segments.append((now, track, size, duration))

    def snapshot(self, seconds=300):
        now = self.clock()
        end = int(now) - 1  # Only complete seconds: never extrapolate an unfinished second.
        seconds = max(10, min(900, int(seconds)))
        with self.lock:
            self._tick(now)
            points = [{'time': stamp, **self.buckets.get(stamp, {'audio': None, 'video': None})}
                      for stamp in range(end - seconds + 1, end + 1)]
            details = {}
            for track, entries in self.segments.items():
                recent = [item for item in entries if item[0] >= now - 120]
                duration = sum(item[2] for item in recent)
                latest = entries[-1] if entries else None
                details[track] = {
                    'encoded_bps': sum(item[1] for item in recent) * 8 / duration if duration else None,
                    'last_segment_bytes': latest[1] if latest else None,
                    'last_segment_duration': latest[2] if latest else None,
                    'last_segment_at': latest[0] if latest else None,
                }
            return {'server_time': now, 'interval_seconds': 1, 'seconds': seconds, 'points': points,
                    'tracks': details, 'persisted': self.persisted,
                    'measurement': 'compressed_upload_body_bytes_including_retries'}

    def flush(self):
        with self.lock:
            self._tick(self.clock())
            pending, segments = self.pending, self.pending_segments
            self.pending, self.pending_segments = {}, []
        try:
            with closing(sqlite3.connect(self.database, timeout=10)) as db, db:
                db.executemany('''INSERT INTO traffic_seconds VALUES (?,?,?) ON CONFLICT(second) DO UPDATE SET
                    audio=audio+excluded.audio, video=video+excluded.video''',
                    [(stamp, item['audio'], item['video']) for stamp, item in pending.items()])
                db.executemany('INSERT INTO traffic_segments(received,track,bytes,duration) VALUES (?,?,?,?)', segments)
                db.execute('DELETE FROM traffic_seconds WHERE second<?', (int(self.clock()) - 86400,))
                db.execute('DELETE FROM traffic_segments WHERE received<?', (self.clock() - 86400,))
            self.persisted = True
        except (sqlite3.Error, OSError):
            with self.lock:
                for stamp, item in pending.items():
                    target = self.pending.setdefault(stamp, {'audio': 0, 'video': 0})
                    for track in ('audio', 'video'):
                        target[track] += item[track]
                self.pending_segments = segments + self.pending_segments
                self.persisted = False

    def maintain(self):
        while not self.stopping.wait(1):
            self.flush()
        self.flush()
