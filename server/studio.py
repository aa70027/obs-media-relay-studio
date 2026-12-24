"""ZRMM Studio origin. Run behind the site's HTTPS reverse proxy."""
import argparse
from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager, suppress
from datetime import datetime, timezone, timedelta
import hashlib
import hmac
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import math
import os
from pathlib import Path
import re
import shutil
import sqlite3
import subprocess
import tempfile
import threading
import time
import traceback
import uuid
from urllib.parse import urlsplit
from transport import continue_transport
from traffic import TrafficMeter
from timeline import prepare as prepare_timeline


LEVELS = {"1080": (1920, 1080, 5000), "720": (1280, 720, 2800), "480": (854, 480, 1200), "360": (640, 360, 550)}
MEDIA = re.compile(r"(?:master|1080|720|480|360|radio)(?:-d[0-9]+)?\.m3u8|(?:1080|720|480|360|radio)-[0-9]+\.ts")
TRACKS = ("audio", "video")
ERROR_LOG_LIMIT = 5000
ERROR_PAGE_SIZE = 100
DURATIONS = (2, 3, 4, 5, 6, 8, 10, 12, 15, 20, 30)
SOURCE_ID = re.compile(r"[a-f0-9]{32}")
OBS_COMMAND_TTL = 30


def obs_panel_payload(payload):
    if not isinstance(payload, dict) or payload.get("action") not in ("status", "scene", "source", "camera"):
        raise ValueError("Invalid OBS panel command")
    action = payload["action"]
    result = {"action": action}
    if action == "status":
        return result
    keys = ("program", "scene", "name") if action in ("source", "camera") else ("program", "scene")
    for key in keys:
        value = payload.get(key)
        if not isinstance(value, str) or not 0 < len(value) <= 1024:
            raise ValueError("Invalid OBS scene or source")
        result[key] = value
    if action in ("source", "camera"):
        item = payload.get("id")
        if type(item) is not int or not 0 <= item <= 2147483647:
            raise ValueError("Invalid OBS scene item")
        result["id"] = item
    if action == "source":
        if not isinstance(payload.get("enabled"), bool):
            raise ValueError("Invalid OBS source state")
        result["enabled"] = payload["enabled"]
    return result


def source_inventory(values):
    records = values.get("video_sources")
    if not isinstance(records, list) or len(records) > 24:
        return None
    sources = []
    ids = set()
    for item in records:
        if not isinstance(item, dict):
            return None
        key, name, kind = item.get("id"), item.get("name"), item.get("kind")
        if (not isinstance(key, str) or not SOURCE_ID.fullmatch(key) or key in ids or
                not isinstance(name, str) or not name.strip() or len(name) > 80 or
                kind not in ("obs", "network", "device", "screen")):
            return None
        ids.add(key)
        sources.append({"id": key, "name": name, "kind": kind, "enabled": item.get("enabled") is True})
    active = next((item for item in sources if item["enabled"] and item["id"] == values.get("selected_video_source")), None)
    return {"sources": sources, "selected": active["id"] if active else "", "kind": active["kind"] if active else None}


from client_control import ClientControl, handle as handle_clients


class Origin:
    def __init__(self, root, token, ffmpeg, releases, control_token=None, link_secret=None):
        self.root, self.token, self.ffmpeg, self.releases = root, token, ffmpeg, releases
        self.control_token = control_token or token
        self.link_secret = link_secret or hashlib.sha256((self.control_token + "/view").encode()).hexdigest()
        self.spool, self.media, self.audio_archive = root / "spool", root / "media", root / "audio-archive"
        self.issue_times = {}
        self.quality_lock = threading.Lock()
        self.quality_cache = {}
        self.audio_gap_slot = None
        for folder in (self.spool, self.media, self.audio_archive):
            folder.mkdir(parents=True, exist_ok=True)
        self.db = root / "studio.sqlite3"
        with self.connection() as db:
            db.executescript("""
                PRAGMA journal_mode=WAL;
                CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT);
                CREATE TABLE IF NOT EXISTS uploads (
                    track TEXT, stamp INTEGER, duration INTEGER, filename TEXT,
                    digest TEXT, received INTEGER, PRIMARY KEY(track, stamp));
                CREATE TABLE IF NOT EXISTS published (
                    seq INTEGER PRIMARY KEY, stamp INTEGER UNIQUE, duration INTEGER,
                    video TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS error_logs (
                    serial INTEGER PRIMARY KEY AUTOINCREMENT,
                    uid TEXT UNIQUE NOT NULL, occurred TEXT NOT NULL, received INTEGER NOT NULL,
                    source TEXT NOT NULL, version TEXT NOT NULL, message TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS error_receipts (uid TEXT PRIMARY KEY, received INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS commands (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, client TEXT NOT NULL, action TEXT NOT NULL,
                    created INTEGER NOT NULL, state TEXT NOT NULL, result TEXT NOT NULL DEFAULT '');
                CREATE TABLE IF NOT EXISTS audio_archive (
                    stamp REAL, duration REAL NOT NULL, digest TEXT NOT NULL, filename TEXT NOT NULL,
                    received INTEGER NOT NULL, PRIMARY KEY(stamp,digest));
            """)
            columns = {row[1] for row in db.execute("PRAGMA table_info(published)")}
            if "discontinuity" not in columns:
                db.execute("ALTER TABLE published ADD COLUMN discontinuity INTEGER NOT NULL DEFAULT 1")
            if "transport" not in columns:
                db.execute("ALTER TABLE published ADD COLUMN transport INTEGER NOT NULL DEFAULT 1")
            columns = {row[1] for row in db.execute("PRAGMA table_info(uploads)")}
            if "timing" not in columns:
                db.execute("ALTER TABLE uploads ADD COLUMN timing INTEGER NOT NULL DEFAULT 1")
                db.execute("ALTER TABLE uploads ADD COLUMN target INTEGER NOT NULL DEFAULT 5")
            if "video_quality" not in columns:
                db.execute("ALTER TABLE uploads ADD COLUMN video_quality TEXT")
            db.execute("CREATE INDEX IF NOT EXISTS uploads_interval ON uploads(track,stamp,duration)")
            columns = {row[1] for row in db.execute("PRAGMA table_info(error_logs)")}
            for name in ("code", "operation", "details"):
                if name not in columns: db.execute(f"ALTER TABLE error_logs ADD COLUMN {name} TEXT NOT NULL DEFAULT ''")
            columns = {row[1] for row in db.execute("PRAGMA table_info(commands)")}
            if "source_id" not in columns:
                db.execute("ALTER TABLE commands ADD COLUMN source_id TEXT NOT NULL DEFAULT ''")
            for name in ("payload", "response"):
                if name not in columns:
                    db.execute(f"ALTER TABLE commands ADD COLUMN {name} TEXT NOT NULL DEFAULT '{{}}'")
        self.target_duration = 5
        self.traffic = TrafficMeter(self.db)
        self.write_playlists()
        self.clients = ClientControl(self)

    @contextmanager
    def connection(self):
        db = sqlite3.connect(self.db, timeout=10)
        try:
            with db:
                yield db
        finally:
            db.close()

    def get(self, key, fallback):
        with self.connection() as db:
            row = db.execute("SELECT value FROM settings WHERE key=?", (key,)).fetchone()
        return json.loads(row[0]) if row else fallback

    def set(self, key, value):
        with self.connection() as db:
            db.execute("INSERT OR REPLACE INTO settings VALUES (?, ?)", (key, json.dumps(value)))

    def buffer(self):
        return self.get("buffer", 120)

    def record_errors(self, entries):
        if not isinstance(entries, list) or not 1 <= len(entries) <= 10:
            raise ValueError("Expected 1–10 error entries")
        cleaned = []
        for entry in entries:
            if not isinstance(entry, dict) or entry.get("level") != "error":
                raise ValueError("Expected error entries")
            uid, occurred = entry.get("id"), entry.get("time")
            if not isinstance(uid, str) or not re.fullmatch(r"[a-fA-F0-9]{32}", uid):
                raise ValueError("Invalid error id")
            if not isinstance(occurred, str) or len(occurred) > 64:
                raise ValueError("Invalid error time")
            parsed = datetime.fromisoformat(occurred.replace("Z", "+00:00"))
            if parsed.tzinfo is None:
                raise ValueError("Error time must include timezone")
            values = []
            for name, limit in (("source", 64), ("version", 32), ("message", 2000), ("code", 128), ("operation", 256), ("details", 16384)):
                value = entry.get(name, "")
                if value is None and name in ("code", "operation", "details"): value = ""
                if not isinstance(value, str):
                    raise ValueError("Invalid error field")
                value = value.replace(self.token, "[redacted]").replace(self.control_token, "[redacted]")
                value = re.sub(r"(?i)(Bearer\s+)\S+", r"\1[redacted]", value)
                value = re.sub(r'(?i)((?:password|token|secret|stream[_ -]?key)\s*[:=]\s*)(?:"[^"]*"|\S+)',
                               r"\1[redacted]", value)
                values.append((value if name == "details" else value.replace("\r", " ").replace("\n", " "))[:limit])
            cleaned.append((uid, parsed.astimezone(timezone.utc).isoformat(), *values))
        with self.connection() as db:
            db.execute("BEGIN IMMEDIATE")
            for uid, occurred, source, version, message, code, operation, details in cleaned:
                inserted = db.execute("INSERT OR IGNORE INTO error_receipts VALUES (?, ?)", (uid, int(time.time())))
                if inserted.rowcount:
                    db.execute("INSERT INTO error_logs (uid,occurred,received,source,version,message,code,operation,details) "
                               "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)",
                               (uid, occurred, int(time.time()), source, version, message, code, operation, details))
            db.execute("DELETE FROM error_logs WHERE serial NOT IN "
                       "(SELECT serial FROM error_logs ORDER BY serial DESC LIMIT ?)", (ERROR_LOG_LIMIT,))
            db.execute("DELETE FROM error_receipts WHERE rowid NOT IN "
                       "(SELECT rowid FROM error_receipts ORDER BY rowid DESC LIMIT ?)", (4 * ERROR_LOG_LIMIT,))
        return [entry[0] for entry in cleaned]

    def errors(self, page=None):
        with self.connection() as db:
            db.execute("BEGIN")
            total = min(ERROR_LOG_LIMIT, db.execute("SELECT COUNT(*) FROM error_logs").fetchone()[0])
            pages = max(1, math.ceil(total / ERROR_PAGE_SIZE))
            current = min(page, pages) if page is not None else 1
            limit = ERROR_PAGE_SIZE if page is not None else ERROR_LOG_LIMIT
            rows = db.execute("SELECT uid,occurred,received,source,version,message,code,operation,details FROM error_logs "
                              "ORDER BY serial DESC LIMIT ? OFFSET ?", (limit, (current - 1) * limit)).fetchall()
        keys = ("id", "time", "received", "source", "version", "message", "code", "operation", "details")
        return {"entries": [dict(zip(keys, row)) for row in rows], "limit": ERROR_LOG_LIMIT,
                "total": total, "page": current, "pages": pages}

    def log_error(self, source, error):
        detail = str(error)
        if isinstance(error, subprocess.CalledProcessError) and error.stderr:
            detail = error.stderr.decode("utf-8", errors="replace")[-2000:]
        entry = {"id": uuid.uuid4().hex, "time": datetime.now(timezone.utc).isoformat(), "level": "error",
                 "source": "server/" + source, "version": "1.3.5", "message": detail,
                 "code": type(error).__name__ if isinstance(error, Exception) else "reported_error", "operation": source,
                 "details": "Source: server/" + source + "\nProcess: " + str(os.getpid()) + "\n" +
                    (''.join(traceback.format_exception(type(error), error, error.__traceback__)) if isinstance(error, Exception) else str(error)) + "\n" + detail}
        if isinstance(error, subprocess.CalledProcessError) and error.stderr:
            entry["details"] += "\nFFmpeg stderr:\n" + error.stderr.decode("utf-8", errors="replace")[-12000:]
        self.record_errors([entry])
        print(f"{source}: {entry['message']}", flush=True)

    def issue(self, source, message, interval=30, error=None):
        now = time.time()
        if now - self.issue_times.get(source, 0) >= interval:
            self.issue_times[source] = now
            if error is not None:
                wrapped = RuntimeError(message); wrapped.__cause__ = error
                self.log_error(source, wrapped)
            else: self.log_error(source, message)

    def archive_audio(self, stamp, duration, content):
        digest = hashlib.sha256(content).hexdigest()
        filename = f"audio-{stamp}-{digest[:16]}.ts"
        with self.connection() as db:
            db.execute("BEGIN IMMEDIATE")
            row = db.execute("SELECT filename FROM audio_archive WHERE stamp=? AND digest=?", (stamp, digest)).fetchone()
            if not row:
                atomic(self.audio_archive / filename, content)
                db.execute("INSERT INTO audio_archive VALUES (?,?,?,?,?)", (stamp, duration, digest, filename, int(time.time())))
        return {"accepted": True, "archived": True, "duplicate": bool(row)}

    def store(self, track, stamp, duration, content, timing=1, target=5, archive_only=False, video_quality="", video_retention=30):
        if type(video_retention) is not int or not 0 <= video_retention <= 3600:
            raise ValueError("Invalid video retention")
        now = int(time.time())
        if track == "audio":
            with self.connection() as db:
                end = db.execute("SELECT MAX(stamp+duration) FROM published").fetchone()[0]
            if archive_only or stamp + duration <= now - self.buffer() - 30 or end is not None and stamp + duration <= end:
                result = self.archive_audio(stamp, duration, content)
                self.traffic.segment(track, len(content), duration)
                return result
        if track != "audio" and stamp <= now - self.buffer() - video_retention:
            return {"accepted": False, "reason": "expired"}
        digest = hashlib.sha256(content).hexdigest()
        filename = f"{track}-{stamp}-{digest[:16]}.ts"
        quality = self.reported_video_quality(video_quality, len(content), duration) if track == "video" else None
        quality_json = json.dumps(quality) if quality else None
        with self.connection() as db:
            db.execute("BEGIN IMMEDIATE")
            row = db.execute("SELECT digest FROM uploads WHERE track=? AND stamp=?",
                             (track, stamp)).fetchone()
            if row:
                if hmac.compare_digest(row[0], digest):
                    if quality_json is not None:
                        db.execute("UPDATE uploads SET video_quality=? WHERE track=? AND stamp=? AND video_quality IS NULL",
                                   (quality_json, track, stamp))
                    return {"accepted": True, "duplicate": True}
                raise ValueError("Different segment already received for this slot")
            row = db.execute("SELECT MAX(stamp + duration) FROM published").fetchone()
            if row[0] is not None and (stamp + duration <= row[0] + 0.000001 if timing == 2 else stamp < row[0]):
                return {"accepted": False, "reason": "published"}
            atomic(self.spool / filename, content)
            db.execute("INSERT INTO uploads(track,stamp,duration,filename,digest,received,timing,target,video_quality) "
                       "VALUES (?,?,?,?,?,?,?,?,?)",
                       (track, stamp, duration, filename, digest, now, timing, target, quality_json))
            if timing == 2:
                db.execute("INSERT OR REPLACE INTO settings VALUES ('timeline_target',?)", (json.dumps(target),))
        self.traffic.segment(track, len(content), duration)
        return {"accepted": True}

    def write_playlists(self):
        with self.connection() as db:
            rows = db.execute("SELECT seq,stamp,duration,discontinuity,transport FROM published "
                              "ORDER BY seq DESC LIMIT 180").fetchall()[::-1]
            if rows:
                # A new target duration has its own playlist URI. Keep each rendition internally consistent.
                last_duration, last_transport = rows[-1][2], rows[-1][4]
                begin = len(rows) - 1
                while begin > 0 and rows[begin - 1][2] == last_duration and rows[begin - 1][4] == last_transport:
                    begin -= 1
                rows = rows[begin:]
            first = rows[0][0] if rows else 0
            before = db.execute("SELECT COALESCE(SUM(discontinuity),0) FROM published WHERE seq<?", (first,)).fetchone()[0]
            base = db.execute("SELECT value FROM settings WHERE key='discontinuity_base'").fetchone()
            before += json.loads(base[0]) if base else 0
        self.target_duration = max(row[2] for row in rows) if rows else 5
        master = "#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-INDEPENDENT-SEGMENTS\n"
        # Older published slots predate a newly added rendition. Advertise it only
        # once the entire playback window has its files, avoiding upgrade-time 404s.
        available = {name: profile for name, profile in LEVELS.items()
                     if not rows or all((self.media / f"{name}-{row[1]}.ts").is_file() for row in rows)}
        for name, (width, height, rate) in available.items():
            codec = "avc1.640029" if height > 720 else "avc1.64001F"
            master += (f'#EXT-X-STREAM-INF:BANDWIDTH={(rate+180)*1200},'
                       f'RESOLUTION={width}x{height},CODECS="{codec},mp4a.40.2"\n{name}-d{self.target_duration}.m3u8\n')
        atomic(self.media / "master.m3u8", master.encode())
        for name in (*LEVELS, "radio"):
            lines = ["#EXTM3U", "#EXT-X-VERSION:3", f"#EXT-X-TARGETDURATION:{self.target_duration}",
                     f"#EXT-X-MEDIA-SEQUENCE:{first}", f"#EXT-X-DISCONTINUITY-SEQUENCE:{before}",
                     "#EXT-X-INDEPENDENT-SEGMENTS"]
            for _, stamp, duration, discontinuity, _transport in rows:
                if discontinuity:
                    lines.append("#EXT-X-DISCONTINUITY")
                date = datetime.fromtimestamp(stamp, timezone.utc).isoformat(timespec="milliseconds")
                lines.extend([f"#EXT-X-PROGRAM-DATE-TIME:{date}", f"#EXTINF:{duration:.3f},", f"{name}-{stamp}.ts"])
            content = ("\n".join(lines) + "\n").encode()
            atomic(self.media / f"{name}.m3u8", content)
            atomic(self.media / f"{name}-d{self.target_duration}.m3u8", content)

    def playback(self, now=None):
        instant = datetime.fromtimestamp(time.time() if now is None else now, timezone(timedelta(hours=3, minutes=30)))
        day = instant.strftime("%Y%m%d")
        signature = hmac.new(self.link_secret.encode(), day.encode(), hashlib.sha256).hexdigest()
        end = instant.replace(hour=0, minute=0, second=0, microsecond=0) + timedelta(days=1)
        return {"url": f"view/{day}/{signature}/master.m3u8", "expires_at": int(end.timestamp()),
                "server_time": int(instant.timestamp()), "day": day}

    def video_sources(self):
        pulse = self.get("heartbeat", {})
        return {"online": time.time() - pulse.get("received", 0) < 20,
                "client_id": pulse.get("client_id"), "inventory": pulse.get("video_sources"),
                "obs_panel_version": pulse.get("obs_panel_version", 0)}

    def queue_command(self, action, source_id="", expected_client=None, payload=None):
        pulse = self.get("heartbeat", {})
        client = pulse.get("client_id")
        if not client:
            raise ValueError("برای کنترل تحت وب، فرستنده را به نسخهٔ ۱.۱.۰ به‌روز کنید.")
        if time.time() - pulse.get("received", 0) > 25:
            raise ValueError("برنامهٔ ویندوز آنلاین نیست.")
        if action == "video-source":
            inventory = pulse.get("video_sources") or {}
            if client != expected_client or not any(item["id"] == source_id and item["enabled"] for item in inventory.get("sources", [])):
                raise ValueError("فهرست سورس‌ها تغییر کرده است. دوباره تلاش کنید.")
        if action == "obs-panel":
            payload = obs_panel_payload(payload)
            if client != expected_client or pulse.get("obs_panel_version") != 1:
                raise ValueError("برنامهٔ ویندوز را برای کنترل OBS به نسخهٔ ۱.۳.۱۰ به‌روز کنید.")
            if (pulse.get("video_sources") or {}).get("kind") != "obs":
                raise ValueError("سورس تصویر جاری OBS نیست.")
        lane = "obs" if action == "obs-panel" else "video" if action == "video-source" else "stream"
        with self.connection() as db:
            db.execute("BEGIN IMMEDIATE")
            db.execute("UPDATE commands SET state='expired' WHERE action='obs-panel' AND state='pending' AND created<?",
                       (int(time.time()) - OBS_COMMAND_TTL,))
            if lane == "obs":
                pending = db.execute("SELECT id,payload FROM commands WHERE client=? AND action='obs-panel' AND state='pending'",
                                     (client,)).fetchone()
                if pending:
                    if json.loads(pending[1]) == payload:
                        return pending[0]
                    raise ValueError("فرمان دیگری برای OBS در حال اجراست. دوباره تلاش کنید.")
            else:
                db.execute("UPDATE commands SET state='superseded' WHERE state='pending' AND client=? AND "
                           "CASE WHEN action='obs-panel' THEN 'obs' WHEN action='video-source' THEN 'video' ELSE 'stream' END=?",
                           (client, lane))
            cursor = db.execute("INSERT INTO commands(client,action,created,state,source_id,payload) VALUES (?,?,?,'pending',?,?)",
                                (client, action, int(time.time()), source_id, json.dumps(payload or {})))
            command = cursor.lastrowid
            db.execute("DELETE FROM commands WHERE id NOT IN (SELECT id FROM commands ORDER BY id DESC LIMIT 100)")
        return command

    def command_status(self, command):
        with self.connection() as db:
            db.execute("UPDATE commands SET state='expired' WHERE id=? AND action='obs-panel' AND state='pending' AND created<?",
                       (command, int(time.time()) - OBS_COMMAND_TTL))
            row = db.execute("SELECT id,action,created,state,result,response,client FROM commands WHERE id=?", (command,)).fetchone()
        if not row:
            return None
        result = dict(zip(("id", "action", "created", "state", "result"), row[:5]))
        if row[1] == "obs-panel":
            result["response"] = json.loads(row[5])
            result["client_id"] = row[6]
        return result


    @staticmethod
    def reported_video_quality(value, size, duration):
        match = re.fullmatch(r"([0-9]{1,5})x([0-9]{1,5})(?:@([0-9]{1,9})/([0-9]{1,9}))?", value)
        if not match:
            return None
        width, height = map(int, match.group(1, 2))
        if not (0 < width <= 16384 and 0 < height <= 16384):
            return None
        numerator, denominator = (int(part or 0) for part in match.group(3, 4))
        fps = numerator / denominator if denominator else None
        bitrate = size * 8 / duration / 1000
        return {"width": width, "height": height, "fps": round(fps, 2) if fps and fps <= 1000 else None,
                "kbps": round(bitrate) if math.isfinite(bitrate) else 0}

    def inspect_video(self, path, duration):
        probe = Path(self.ffmpeg).with_name("ffprobe")
        size = path.stat().st_size
        key = (path, size)
        with self.quality_lock:
            if key not in self.quality_cache:
                try:
                    raw = subprocess.check_output([
                        str(probe), "-v", "error", "-probesize", "524288", "-analyzeduration", "1000000",
                        "-select_streams", "v:0", "-show_entries", "stream=width,height,avg_frame_rate",
                        "-of", "json", str(path)
                    ], stderr=subprocess.DEVNULL, timeout=2)
                    stream = json.loads(raw)["streams"][0]
                    width, height = int(stream["width"]), int(stream["height"])
                    numerator, denominator = map(int, stream.get("avg_frame_rate", "0/0").split("/"))
                    if width <= 0 or height <= 0:
                        return None
                    quality = {"width": width, "height": height,
                               "fps": round(numerator / denominator, 2) if denominator else None,
                               "kbps": round(size * 8 / duration / 1000)}
                except (OSError, subprocess.SubprocessError, ValueError, KeyError, IndexError):
                    quality = None
                if len(self.quality_cache) >= 8:
                    self.quality_cache.pop(next(iter(self.quality_cache)))
                self.quality_cache[key] = quality
            return self.quality_cache[key]

    def incoming_video_quality(self, latest_video, now):
        quality = {"studio": None, "live": None}
        if latest_video:
            filename, duration, received, reported = latest_video
            try:
                if duration > 0 and now - received <= max(15, 3 * duration):
                    quality["studio"] = json.loads(reported) if reported else self.inspect_video(self.spool / filename, duration)
            except OSError:
                pass

        # Read the newest completed segment from the hardware/OBS RTMP stream.
        playlist = Path("/var/www/zrmm-live-hls/final.m3u8")
        try:
            if now - playlist.stat().st_mtime <= 25:
                matches = re.findall(r"^#EXTINF:([0-9.]+),[^\n]*\n(final-[0-9]+\.ts)\s*$",
                                     playlist.read_text(), re.MULTILINE)
                if matches:
                    duration, filename = matches[-1]
                    if float(duration) > 0:
                        quality["live"] = self.inspect_video(playlist.parent / filename, float(duration))
        except (OSError, ValueError):
            pass
        return quality

    def status(self):
        with self.connection() as db:
            seen = dict(db.execute("SELECT track,MAX(received) FROM uploads GROUP BY track"))
            latest_video = db.execute("SELECT filename,duration,received,video_quality FROM uploads WHERE track='video' "
                                      "ORDER BY stamp DESC LIMIT 1").fetchone()
            published = db.execute("SELECT stamp, video, duration FROM published ORDER BY seq DESC LIMIT 1").fetchone()
            count = db.execute("SELECT COUNT(*) FROM published").fetchone()[0]
        heartbeat = self.get("heartbeat", {})
        now = int(time.time())
        connected = now - heartbeat.get("received", 0) < 20
        result = {"connected": connected, "last_contact": heartbeat.get("received"),
                  "obs_stream_status": heartbeat.get("obs_stream_status") if connected else None,
                  "obs_video_receiving": heartbeat.get("obs_video_receiving") if connected else None,
                  "buffer_seconds": self.buffer(), "published_at": published[0] if published else None,
                  "video_quality": self.incoming_video_quality(latest_video, now),
                  "segment_count": count, "radio_enabled": heartbeat.get("radio_enabled", True),
                  "video_enabled": heartbeat.get("video_enabled", True),
                  "publishing": bool(published and now - published[0] - self.buffer() <= max(25, 3 * published[2])),
                  "frozen": bool(published and published[1] != "live")}
        for track in TRACKS:
            item = heartbeat.get(track, {}) if connected else {}
            result[track] = {"recording": bool(item.get("recording")),
                             "state": item.get("state", "offline"),
                             "queue": item.get("queue", 0),
                             "last_received": seen.get(track),
                             "last_received_age": now - seen[track] if track in seen else None}
        return result

    def next_slot(self):
        if self.get("timeline_target", None) is not None:
            return self.next_timed_slot()
        cutoff = int(time.time()) - self.buffer()
        with self.connection() as db:
            previous = db.execute("SELECT seq,stamp,duration FROM published ORDER BY seq DESC LIMIT 1").fetchone()
            start = previous[1] + previous[2] if previous else cutoff - 60
            upcoming = db.execute(
                "SELECT stamp,duration FROM uploads WHERE stamp>=? AND stamp<=? ORDER BY stamp, track LIMIT 1",
                (start, cutoff)).fetchone()
            if not upcoming:
                return None
            stamp, duration = upcoming
            # Generate silent/frozen slots for short holes only. Long outages start a new time range.
            if previous and 0 < stamp - start <= 30:
                stamp, duration = start, min(previous[2], stamp - start)
            if stamp + duration > cutoff:
                return None
            sources = dict(db.execute("SELECT track,filename FROM uploads WHERE stamp=? AND duration=?",
                                      (stamp, duration)))
        return (previous[0] + 1 if previous else 0, stamp, duration, sources)

    def next_timed_slot(self):
        cutoff = time.time() - self.buffer()
        target = self.get("timeline_target", 5)
        with self.connection() as db:
            previous = db.execute("SELECT seq,stamp,duration FROM published ORDER BY seq DESC LIMIT 1").fetchone()
            start = previous[1] + previous[2] if previous else cutoff - 120
            if previous and cutoff - start > 30:
                # Resume at the current buffered deadline after a slow worker/restart, not minutes behind live.
                start = math.floor((cutoff - target) / target) * target
            available = db.execute("SELECT MIN(stamp) FROM uploads WHERE stamp+duration>? AND stamp<?",
                                   (start + 0.000001, cutoff)).fetchone()[0]
            if available is None:
                return None
            # Keep short outages on the same grid, but don't manufacture hours of silent playback.
            if not previous or available - start > 30:
                start = math.floor(max(start, available) / target) * target
                if previous: start = max(start, previous[1] + previous[2])
            if start + target > cutoff:
                return None
            rows = db.execute("SELECT track,stamp,duration,filename FROM uploads WHERE stamp<? AND stamp+duration>? ORDER BY stamp",
                              (start + target - 0.000001, start + 0.000001)).fetchall()
        sources = {}
        for track in TRACKS:
            cursor = float(start)
            pieces = []
            for kind, stamp, duration, filename in rows:
                if kind != track: continue
                begin, end = max(cursor, stamp, start), min(start + target, stamp + duration)
                if end - begin <= 0.000001: continue
                pieces.append({"filename": filename, "offset": begin - stamp, "at": begin - start, "duration": end - begin})
                cursor = end
            if pieces: sources[track] = pieces
        pulse = self.get("heartbeat", {})
        sound = pulse.get("audio", {})
        audio_expected = pulse.get("radio_enabled", True) and (sound.get("recording") or sound.get("queue", 0) > 0)
        missing_audio = target - sum(part["duration"] for part in sources.get("audio", []))
        if audio_expected and missing_audio > 0.1:
            # Keep both tracks on the same timeline while a late closed audio file is being retried.
            if time.time() < start + target + self.buffer() + min(5, target):
                return None
            if self.audio_gap_slot != start:
                self.audio_gap_slot = start
                self.log_error("audio-coverage", RuntimeError("Audio is missing at playback deadline; " + json.dumps({
                    "slot": start, "duration": target, "missing_seconds": round(missing_audio, 6),
                    "audio_parts": sources.get("audio", []), "sender_audio": sound, "buffer": self.buffer()}, ensure_ascii=False)))
        return (previous[0] + 1 if previous else 0, int(start), target, sources)

    def run_ffmpeg(self, args):
        subprocess.run([self.ffmpeg, "-hide_banner", "-loglevel", "error", "-nostdin", "-y", *args],
                       timeout=75, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)

    def render(self, slot):
        seq, stamp, duration, sources = slot
        if any(isinstance(value, list) for value in sources.values()):
            with tempfile.TemporaryDirectory(dir=self.root) as working:
                inputs = prepare_timeline(self, Path(working), duration, sources)
                return self.render_fixed((seq, stamp, duration, inputs), timed=True)
        return self.render_fixed(slot)

    def render_fixed(self, slot, timed=False):
        seq, stamp, duration, inputs = slot
        audio = ["-threads", "1", "-i", str(self.spool / inputs["audio"])] if "audio" in inputs else [
            "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo"]
        last_frame = self.root / "last.jpg"
        timed_video = inputs.get("video") if isinstance(inputs.get("video"), dict) else None
        video = timed_video["inputs"] if timed_video else ["-threads", "2", "-i", str(self.spool / inputs["video"])] if "video" in inputs else (
            ["-loop", "1", "-framerate", "25", "-i", str(last_frame)] if last_frame.exists()
            else ["-f", "lavfi", "-i", "color=c=0x121923:s=640x360:r=25"])
        seconds = str(duration)
        # A five-second slot is not an integer number of 1024-sample AAC frames.
        # Use the same global frame grid for every slot and every rendition.
        first_audio_frame = (stamp * 48000 + 512) // 1024
        last_audio_frame = ((stamp + duration) * 48000 + 512) // 1024
        audio_samples = (last_audio_frame - first_audio_frame) * 1024
        audio_offset = (first_audio_frame * 1024 - stamp * 48000) / 48000
        audio_duration = audio_samples / 48000
        tempo = 1.0
        if "audio" in inputs and not timed:
            probe = str(Path(self.ffmpeg).with_name("ffprobe.exe" if str(self.ffmpeg).lower().endswith(".exe") else "ffprobe"))
            measured = json.loads(subprocess.check_output([probe, "-v", "error", "-select_streams", "a:0",
                "-show_entries", "stream=duration:format=duration", "-of", "json", str(self.spool / inputs["audio"])], timeout=10))
            try:
                actual = float(measured["streams"][0].get("duration") or measured["format"]["duration"])
                if not 0 < actual <= duration + 2: raise ValueError("Invalid audio duration")
                tempo = max(0.5, min(2.0, actual / audio_duration))
            except (KeyError, IndexError, ValueError, TypeError) as error:
                raise subprocess.SubprocessError("Audio timing unavailable") from error
        if timed and "audio" in inputs:
            # Preserve natural speed; only adjust the sub-frame AAC grid offset.
            audio_filter = f"atrim=start={max(0, audio_offset):.9f},asetpts=PTS-STARTPTS,aresample=48000:first_pts=0,"
            if audio_offset < 0: audio_filter += f"adelay={round(-audio_offset * 48000)}S:all=1,"
        else:
            audio_filter = f"asetpts=PTS-STARTPTS,atempo={tempo:.9f},aresample=48000:first_pts=0,"
        audio_filter += (f"apad,atrim=end_sample={audio_samples}")
        with tempfile.TemporaryDirectory(dir=self.root) as working:
            tmp = Path(working)
            mux = ["-muxdelay", "0", "-muxpreload", "0", "-mpegts_copyts", "1",
                   "-output_ts_offset", str(stamp), "-f", "mpegts"]
            audio_encode = ["-af", audio_filter, "-c:a", "aac", "-ac", "2", "-b:a", "128k",
                            "-bsf:a", "noise=drop=lt(pts\\,0)"]
            audio_mux = [*mux]; audio_mux[audio_mux.index("-output_ts_offset") + 1] = f"{stamp + audio_offset:.6f}"
            audio_command = [*audio, "-vn", "-filter_threads", "1", *audio_encode, *audio_mux, str(tmp / "radio.ts")]
            def variant(item):
                name, (width, height, rate) = item
                encode_threads = str(max(2, min(12, (os.cpu_count() or 2) // 4)))
                vf = (f"fps=25,scale={width}:{height}:force_original_aspect_ratio=decrease,"
                      f"pad={width}:{height}:(ow-iw)/2:(oh-ih)/2,setsar=1,tpad=stop_mode=clone:stop_duration={seconds}")
                filter_threads = str(max(1, min(4, (os.cpu_count() or 2) // 16)))
                filters = ["-filter_complex_threads", filter_threads, "-filter_complex",
                           timed_video["filter"].replace("__WIDTH__", str(width)).replace("__HEIGHT__", str(height)),
                           "-map", "[out]"] if timed_video else ["-map", "0:v:0", "-filter_threads", "1", "-vf", vf]
                self.run_ffmpeg([*video, *filters, "-an", "-t", seconds, "-c:v", "libx264",
                                 "-threads", encode_threads, "-preset", "veryfast", "-profile:v", "high", "-level", "4.1" if height > 720 else "3.1",
                                 "-pix_fmt", "yuv420p", "-g", "50", "-bf", "0", "-b:v", f"{rate}k", "-maxrate", f"{rate}k",
                                 "-bufsize", f"{rate*2}k", *mux, str(tmp / f"{name}.video.ts")])
            with ThreadPoolExecutor(max_workers=5) as workers:
                sound = workers.submit(self.run_ffmpeg, audio_command)
                list(workers.map(variant, LEVELS.items()))
                sound.result()
            def combine(name):
                self.run_ffmpeg(["-copyts", "-threads", "1", "-i", str(tmp / f"{name}.video.ts"),
                    "-threads", "1", "-i", str(tmp / "radio.ts"), "-map", "0:v:0", "-map", "1:a:0", "-c", "copy",
                    "-muxdelay", "0", "-muxpreload", "0", "-mpegts_copyts", "1", "-f", "mpegts", str(tmp / f"{name}.ts")])
            def save_last_frame():
                if "video" not in inputs: return
                with suppress(subprocess.SubprocessError, OSError):
                    self.run_ffmpeg(["-threads", "1", "-i", str(tmp / "360.video.ts"), "-an", "-filter_threads", "1", "-vf", f"select=eq(n\\,{duration * 25 - 1})", "-frames:v", "1", "-q:v", "5",
                                     "-threads", "1", "-update", "1", str(tmp / "last.jpg")])
                    os.replace(tmp / "last.jpg", last_frame)
            with ThreadPoolExecutor(max_workers=5) as workers:
                picture = workers.submit(save_last_frame)
                list(workers.map(combine, LEVELS))
                picture.result()
            with self.connection() as db:
                previous = db.execute("SELECT stamp,duration,transport FROM published ORDER BY seq DESC LIMIT 1").fetchone()
            continuous = bool(previous and previous[0] + previous[1] == stamp and previous[2] == 2)
            for name in (*LEVELS, "radio"):
                last = self.media / f"{name}-{previous[0]}.ts" if continuous else None
                continue_transport(tmp / f"{name}.ts", last)
                os.replace(tmp / f"{name}.ts", self.media / f"{name}-{stamp}.ts")
        with self.connection() as db:
            db.execute("INSERT INTO published(seq,stamp,duration,video,discontinuity,transport) VALUES (?,?,?,?,?,2)",
                       (seq, stamp, duration, "live" if "video" in inputs else "frozen", int(not continuous)))
        self.write_playlists()

    def maintain(self):
        last_cleanup = 0
        while True:
            try:
                self.watch_uploads()
                slot = self.next_slot()
                if slot:
                    try:
                        try:
                            self.render(slot)
                        except subprocess.SubprocessError as exc:
                            seq, stamp, duration, sources = slot
                            if "video" not in sources or "audio" not in sources:
                                raise
                            self.log_error("video-fallback", exc)
                            self.render((seq, stamp, duration, {"audio": sources["audio"]}))
                    except subprocess.SubprocessError as exc:
                        # Invalid source media must not block every later slot.
                        audio = slot[3].get("audio", [])
                        names = [item["filename"] for item in audio] if isinstance(audio, list) else [audio]
                        for name in names:
                            with self.connection() as db:
                                row = db.execute("SELECT stamp,duration FROM uploads WHERE track='audio' AND filename=?", (name,)).fetchone()
                            if row: self.archive_audio(row[0], row[1], (self.spool / name).read_bytes())
                        with self.connection() as db:
                            for source in slot[3].values():
                                names = [item["filename"] for item in source] if isinstance(source, list) else [source]
                                db.executemany("DELETE FROM uploads WHERE filename=?", [(name,) for name in names])
                        self.log_error(f"slot-{slot[1]}", exc)
                if time.time() - last_cleanup > 60:
                    self.cleanup()
                    last_cleanup = time.time()
                if slot:
                    continue
            except Exception as exc:
                self.log_error("worker", exc)
            time.sleep(0.5)

    def watch_uploads(self):
        pulse = self.get("heartbeat", {})
        now = time.time()
        with self.connection() as db:
            seen = dict(db.execute("SELECT track,MAX(received) FROM uploads GROUP BY track"))
        for track in TRACKS:
            item = pulse.get(track, {})
            if not pulse.get(track == "audio" and "radio_enabled" or "video_enabled", True): continue
            active = item.get("recording") or item.get("queue", 0) > 0 or item.get("state") in ("waiting", "error", "uploading", "priority_audio")
            if not active:
                self.issue_times.pop("waiting-" + track, None)
                continue
            contact_age = now - pulse.get("received", now)
            waiting_since = self.issue_times.setdefault("waiting-" + track, now)
            age = now - seen.get(track, waiting_since)
            if contact_age > 30 or age > 30 and now - waiting_since > 30:
                self.issue("no-upload-" + track, "No recent live upload; track=" + track +
                    "; sender_contact_age=" + str(round(contact_age)) + "; last_upload_age=" + str(round(age)) +
                    "; queue=" + str(item.get("queue", 0)) + "; archive_queue=" + str(item.get("archive_queue", 0)) +
                    "; reported_reason=" + str(item.get("failure_code", "unknown_until_sender_reconnects")) +
                    "; detail=" + str(item.get("failure", "")), interval=60)

    def cleanup(self):
        now = int(time.time())
        with self.connection() as db:
            rows = db.execute("SELECT filename FROM uploads WHERE received<?", (now - 86400,)).fetchall()
            db.execute("DELETE FROM uploads WHERE received<?", (now - 86400,))
            old = db.execute("SELECT stamp,discontinuity FROM published WHERE stamp<? AND seq < "
                             "(SELECT COALESCE(MAX(seq),0)-200 FROM published)", (now - 86400,)).fetchall()
            if old:
                previous = db.execute("SELECT value FROM settings WHERE key='discontinuity_base'").fetchone()
                total = (json.loads(previous[0]) if previous else 0) + sum(row[1] for row in old)
                db.execute("INSERT OR REPLACE INTO settings VALUES ('discontinuity_base',?)", (json.dumps(total),))
            db.execute("DELETE FROM published WHERE stamp<? AND seq < "
                       "(SELECT COALESCE(MAX(seq),0)-200 FROM published)", (now - 86400,))
        for (name,) in rows:
            (self.spool / name).unlink(missing_ok=True)
        for stamp, _discontinuity in old:
            for name in (*LEVELS, "radio"):
                (self.media / f"{name}-{stamp}.ts").unlink(missing_ok=True)
        with self.connection() as db:
            referenced = {row[0] for row in db.execute("SELECT filename FROM uploads")}
        for path in self.spool.glob("*.ts"):
            if path.name not in referenced and now - path.stat().st_mtime > 3600:
                path.unlink(missing_ok=True)


def atomic(path, content):
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as file:
        tmp = Path(file.name)
        file.write(content)
    try:
        os.replace(tmp, path)
    finally:
        tmp.unlink(missing_ok=True)


class Handler(BaseHTTPRequestHandler):
    def setup(self):
        super().setup()
        self.connection.settimeout(90)

    def response(self, status, content, kind="application/json", cache="no-store"):
        self.send_response(status)
        self.send_header("Content-Type", kind)
        self.send_header("Cache-Control", cache)
        self.send_header("Content-Length", str(len(content)))
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(content)

    def json(self, status, content):
        self.response(status, json.dumps(content).encode())

    def do_HEAD(self):
        self.do_GET()

    def do_GET(self):
        if handle_clients(self, 'GET'): return
        origin = self.server.origin
        path = urlsplit(self.path).path
        signed_expiry = None
        if path == "/api/config":
            return self.json(200, {"buffer_seconds": origin.buffer(), "server_time": time.time()})
        if path == "/api/status":
            return self.json(200, origin.status())
        if path == "/api/playback":
            return self.json(200, origin.playback())
        if path == "/api/traffic":
            if not hmac.compare_digest(self.headers.get("Authorization", "").encode(),
                                       ("Bearer " + origin.control_token).encode()):
                return self.json(401, {"error": "Authentication required"})
            from urllib.parse import parse_qs
            try:
                seconds = int(parse_qs(urlsplit(self.path).query).get("seconds", ["300"])[0])
            except ValueError:
                return self.json(400, {"error": "Invalid interval"})
            result = origin.traffic.snapshot(seconds)
            result['status'] = origin.status()
            return self.json(200, result)
        if path.startswith("/view/"):
            match = re.fullmatch(r"/view/(\d{8})/([a-f0-9]{64})/(.+)", path)
            current = origin.playback()
            parts = current["url"].split("/")
            if not match or not hmac.compare_digest(match[1], parts[1]) or not hmac.compare_digest(match[2], parts[2]):
                return self.json(403, {"error": "پیوند پخش منقضی شده است."})
            path = "/media/" + match[3]
            signed_expiry = current["expires_at"]
            if match[3].startswith("radio"):
                return self.json(403, {"error": "Authentication required"})
        authorization = self.headers.get("Authorization", "").encode()
        if (path.startswith("/releases/") and not path.endswith("/latest.json")) or path == "/download":
            if not any(hmac.compare_digest(authorization, ("Bearer " + key).encode())
                       for key in (origin.token, origin.control_token)):
                return self.json(401, {"error": "دانلود از صفحهٔ مدیریتی در دسترس است."})
        if path == "/api/video-sources":
            if not hmac.compare_digest(authorization, ("Bearer " + origin.control_token).encode()):
                return self.json(401, {"error": "Authentication required"})
            return self.json(200, origin.video_sources())
        if path == "/api/command":
            if not hmac.compare_digest(authorization, ("Bearer " + origin.control_token).encode()):
                return self.json(401, {"error": "Authentication required"})
            from urllib.parse import parse_qs
            try:
                command = int(parse_qs(urlsplit(self.path).query).get("id", ["0"])[0])
            except ValueError:
                return self.json(400, {"error": "Invalid command"})
            value = origin.command_status(command)
            return self.json(200 if value else 404, value or {"error": "Command not found"})
        if path == "/api/errors":
            authorization = self.headers.get("Authorization", "").encode()
            if not hmac.compare_digest(authorization, ("Bearer " + origin.control_token).encode()):
                return self.json(401, {"error": "Authentication required"})
            from urllib.parse import parse_qs
            page = parse_qs(urlsplit(self.path).query).get("page", [None])[0]
            if page is not None and not re.fullmatch(r"[1-9][0-9]{0,3}", page):
                return self.json(400, {"error": "Invalid page"})
            return self.json(200, origin.errors(int(page) if page is not None else None))
        if path == "/download":
            try:
                manifest = json.loads((origin.releases / "latest.json").read_text(encoding="utf-8-sig"))
                filename = manifest["filename"]
                if not re.fullmatch(r"ZRMM-Studio-[0-9.]+-Setup\.exe", filename):
                    raise ValueError("Invalid release filename")
                if not (origin.releases / filename).is_file():
                    raise FileNotFoundError(filename)
                self.send_response(302)
                self.send_header("Location", "releases/" + filename)
                self.send_header("Cache-Control", "no-store")
                self.send_header("Content-Length", "0")
                self.end_headers()
                return
            except (OSError, ValueError, KeyError):
                return self.json(503, {"error": "Release unavailable"})
        if path.startswith("/media/") and MEDIA.fullmatch(path[7:]):
            variation = re.fullmatch(r"(1080|720|480|360|radio)-d([0-9]+)\.m3u8", path[7:])
            if variation and int(variation[2]) != origin.target_duration:
                self.send_response(302)
                self.send_header("Location", f"{variation[1]}-d{origin.target_duration}.m3u8")
                self.send_header("Cache-Control", "no-store")
                self.send_header("Content-Length", "0")
                self.end_headers()
                return
            file = origin.media / path[7:]
            if file.is_file():
                cache = "no-store"
                if file.suffix == ".ts":
                    lifetime = min(3600, max(0, int(signed_expiry - time.time()))) if signed_expiry else 3600
                    cache = f"public,max-age={lifetime},must-revalidate"
                return self.response(200, file.read_bytes(), "video/mp2t" if file.suffix == ".ts" else
                                     "application/vnd.apple.mpegurl", cache)
        if path in ("/", "/control", "/player.js", "/style.css", "/site-monitor.js", "/radio-player.js", "/radio-player.css", "/traffic.js", "/traffic.css"):
            name, kind = {
                "/": ("player.html", "text/html"), "/control": ("control.html", "text/html"),
                "/player.js": ("player.js", "application/javascript"), "/style.css": ("style.css", "text/css"),
                "/site-monitor.js": ("site-monitor.js", "application/javascript"),
                "/radio-player.js": ("radio-player.js", "application/javascript"),
                "/radio-player.css": ("radio-player.css", "text/css"),
                "/traffic.js": ("traffic.js", "application/javascript"),
                "/traffic.css": ("traffic.css", "text/css")
            }[path]
            return self.response(200, (Path(__file__).parent / name).read_bytes(), kind + "; charset=utf-8")
        if path.startswith("/releases/") and re.fullmatch(r"latest\.json|ZRMM-Studio-[0-9.]+-Setup\.exe", path[10:]):
            file = origin.releases / path[10:]
            if file.is_file():
                if file.suffix == ".json":
                    return self.response(200, file.read_bytes())
                self.send_response(200)
                self.send_header("Content-Type", "application/octet-stream")
                self.send_header("Cache-Control", "private, no-store")
                self.send_header("Content-Disposition", 'attachment; filename="' + file.name + '"')
                self.send_header("Content-Length", str(file.stat().st_size))
                self.end_headers()
                if self.command != "HEAD":
                    with file.open("rb") as source:
                        shutil.copyfileobj(source, self.wfile)
                return
        self.json(404, {"error": "Not found"})

    def do_POST(self):
        if handle_clients(self, 'POST'): return
        origin = self.server.origin
        path = urlsplit(self.path).path
        began = time.monotonic()
        token = origin.control_token if path in ("/api/config", "/api/command") else origin.token
        if not hmac.compare_digest(self.headers.get("Authorization", "").encode(), ("Bearer " + token).encode()):
            if path == "/api/upload": origin.issue("upload-auth", "Upload rejected: HTTP 401; sending key is not accepted")
            return self.json(401, {"error": "Authentication required"})
        try:
            size = int(self.headers.get("Content-Length", "0"))
            limits = {"/api/upload": 24 * 1024 * 1024, "/api/probe": 128 * 1024, "/api/errors": 256 * 1024,
                      "/api/heartbeat": 32768, "/api/poll": 32768, "/api/command-ack": 128 * 1024}
            limit = limits.get(path, 8192)
            if not 0 < size <= limit:
                if path == "/api/upload": origin.issue("upload-size", f"Upload rejected: HTTP 413; bytes={size}; limit={limit}")
                return self.json(413, {"error": "Invalid request size"})
            if path == "/api/upload":
                track = self.headers.get("X-Track")
                if track not in TRACKS:
                    raise ValueError("Invalid track")
                chunks, remaining = [], size
                while remaining:
                    chunk = self.rfile.read1(min(64 * 1024, remaining))
                    if not chunk:
                        raise ValueError("Incomplete request")
                    origin.traffic.record(track, len(chunk))
                    chunks.append(chunk)
                    remaining -= len(chunk)
                content = b''.join(chunks)
            else:
                content = self.rfile.read(size)
            if len(content) != size:
                raise ValueError("Incomplete request")
            if path == "/api/probe":
                return self.json(200, {"ok": True, "received": size})
            if path == "/api/upload":
                track = self.headers.get("X-Track")
                stamp = float(self.headers.get("X-Start", "0"))
                duration = float(self.headers.get("X-Duration", "0"))
                timing = int(self.headers.get("X-Timing", "1"))
                target = int(self.headers.get("X-Target-Duration", "5"))
                valid_duration = duration in DURATIONS if timing == 1 else target in DURATIONS and 0 < duration and (track == "audio" or duration <= 4 * target + 0.000001)
                if timing not in (1, 2) or track not in TRACKS or not math.isfinite(stamp) or not math.isfinite(duration) or not valid_duration or stamp < 1 or stamp > time.time() + 10:
                    raise ValueError("Invalid segment metadata")
                if timing == 1: stamp, duration = int(stamp), int(duration)
                if len(content) < 376 or content[0] != 0x47 or content[188] != 0x47:
                    raise ValueError("Expected MPEG-TS")
                return self.json(200, origin.store(track, stamp, duration, content, timing, target,
                                                   self.headers.get("X-Archive-Only") == "1",
                                                   self.headers.get("X-Video-Quality", ""),
                                                   int(self.headers.get("X-Video-Retention", "30"))))
            values = json.loads(content)
            if not isinstance(values, dict):
                raise ValueError("Expected object")
            if path == "/api/errors":
                return self.json(200, {"accepted_ids": origin.record_errors(values.get("entries"))})
            if path == "/api/command":
                action = values.get("action")
                if action == "obs-panel":
                    return self.json(200, {"ok": True, "id": origin.queue_command(action,
                        expected_client=values.get("client_id"), payload=values.get("payload"))})
                if action == "video-source":
                    source_id = values.get("source_id")
                    if not isinstance(source_id, str) or not SOURCE_ID.fullmatch(source_id):
                        raise ValueError("Invalid source ID")
                    return self.json(200, {"ok": True, "id": origin.queue_command(action, source_id, values.get("client_id"))})
                if action not in ("start", "stop", "pause"):
                    raise ValueError("Invalid command")
                return self.json(200, {"ok": True, "id": origin.queue_command(action)})
            if path == "/api/command-ack":
                client = values.get("client_id", "")
                response = values.get("response") or {}
                if not isinstance(response, dict) or len(json.dumps(response, ensure_ascii=False).encode()) > 100 * 1024:
                    raise ValueError("Invalid command response")
                with origin.connection() as db:
                    db.execute("UPDATE commands SET state=?,result=?,response=? WHERE id=? AND client=? AND state='pending'",
                               ("done" if values.get("ok") is True else "failed", str(values.get("message", ""))[:1000],
                                json.dumps(response), int(values["id"]), client))
                return self.json(200, {"ok": True})
            if path == "/api/config":
                value = int(values["buffer_seconds"])
                if not 10 <= value <= 900:
                    raise ValueError("Buffer must be 10–900 seconds")
                origin.set("buffer", value)
                return self.json(200, {"buffer_seconds": value})
            if path in ("/api/heartbeat", "/api/poll"):
                states = {"recording", "waiting", "paused", "stopped", "uploading", "error", "priority_audio"}
                pulse = {"received": int(time.time()), "radio_enabled": values.get("radio_enabled") is not False,
                         "video_enabled": values.get("video_enabled") is not False}
                if values.get("obs_panel_version") == 1:
                    pulse["obs_panel_version"] = 1
                obs_stream_status = values.get("obs_stream_status")
                if obs_stream_status in ("disabled", "unavailable", "reconnecting", "active", "stopped"):
                    pulse["obs_stream_status"] = obs_stream_status
                obs_video_receiving = values.get("obs_video_receiving")
                if isinstance(obs_video_receiving, bool):
                    pulse["obs_video_receiving"] = obs_video_receiving
                client = values.get("client_id", "")
                if client and (not isinstance(client, str) or not re.fullmatch(r"[a-f0-9]{32}", client)):
                    raise ValueError("Invalid client")
                if client:
                    pulse["client_id"] = client
                    pulse["version"] = str(values.get("version", ""))[:32]
                    inventory = source_inventory(values)
                    if inventory is not None:
                        pulse["video_sources"] = inventory
                for track in TRACKS:
                    item = values.get(track, {})
                    state = item.get("state")
                    pulse[track] = {"recording": item.get("recording") is True,
                                    "state": state if state in states else "waiting",
                                    "queue": min(100000, max(0, int(item.get("queue", 0)))),
                                    "archive_queue": min(1000000, max(0, int(item.get("archive_queue", 0)))),
                                    "failure_code": str(item.get("failure_code") or "")[:100],
                                    "failure": str(item.get("failure") or "")[:1000]}
                origin.set("heartbeat", pulse)
                if path == "/api/poll":
                    with origin.connection() as db:
                        db.execute("UPDATE commands SET state='expired' WHERE state='pending' AND created<?",
                                   (int(time.time()) - 120,))
                        db.execute("UPDATE commands SET state='expired' WHERE state='pending' AND action='obs-panel' AND created<?",
                                   (int(time.time()) - OBS_COMMAND_TTL,))
                        command = db.execute("SELECT id,action,source_id,payload FROM commands WHERE client=? AND state='pending' "
                                             "AND (action!='video-source' OR ?) AND (action!='obs-panel' OR ?) ORDER BY id LIMIT 1",
                                             (client, "video_sources" in pulse, pulse.get("obs_panel_version") == 1)).fetchone()
                    result = {"id": command[0], "action": command[1]} if command else None
                    if command and command[2]:
                        result["source_id"] = command[2]
                    if command and command[1] == "obs-panel":
                        result["payload"] = json.loads(command[3])
                    return self.json(200, {"command": result})
                return self.json(200, {"ok": True})
        except (ValueError, TypeError, AttributeError, KeyError, OSError) as exc:
            if path == "/api/upload":
                origin.issue("upload-" + str(self.headers.get("X-Track", "unknown"))[:16],
                    "Upload rejected/interrupted; request=" + str(self.headers.get("X-Upload-ID", ""))[:64] +
                    "; received=" + str(size - remaining if 'remaining' in locals() else 0) +
                    "; expected=" + str(size if 'size' in locals() else 0) +
                    "; elapsed=" + str(round(time.monotonic() - began, 1)) + "; cause=" + str(exc), error=exc)
            return self.json(503 if isinstance(exc, OSError) and exc.errno in (13, 28, 30) else 400, {"error": str(exc)})
        except sqlite3.Error as exc:
            origin.issue("upload-storage", "Storage/database unavailable: " + str(exc), error=exc)
            return self.json(503, {"error": "Storage/database temporarily unavailable"})
        self.json(404, {"error": "Not found"})


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--bind", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=18742)
    parser.add_argument("--data", type=Path, default=Path("/var/lib/zrmm-studio"))
    parser.add_argument("--releases", type=Path, default=Path("/var/lib/zrmm-studio/releases"))
    parser.add_argument("--ffmpeg", default="ffmpeg")
    args = parser.parse_args()
    token = os.environ.get("ZRMM_STUDIO_TOKEN", "")
    if len(token) < 32:
        parser.error("Configure ZRMM_STUDIO_TOKEN with at least 32 characters")
    origin = Origin(args.data, token, args.ffmpeg, args.releases, os.environ.get("ZRMM_STUDIO_CONTROL_TOKEN"),
                    os.environ.get("ZRMM_STUDIO_LINK_SECRET"))
    with ThreadingHTTPServer((args.bind, args.port), Handler) as server:
        server.origin = origin
        threading.Thread(target=origin.maintain, daemon=True).start()
        threading.Thread(target=origin.traffic.maintain, daemon=True).start()
        server.serve_forever()


if __name__ == "__main__":
    main()
