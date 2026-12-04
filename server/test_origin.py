"""Integration check with real FFmpeg media and an isolated HTTP origin."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import time
from urllib.error import HTTPError
from urllib.request import Request, urlopen

from studio import Handler, Origin, ThreadingHTTPServer


def test(ffmpeg, ffprobe):
    token = "local-integration-test-token-not-for-deployment"
    with tempfile.TemporaryDirectory() as folder:
        root = Path(folder)
        app = Origin(root, token, ffmpeg, root / "releases")
        server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        server.origin = app
        http = threading.Thread(target=server.serve_forever, daemon=True)
        http.start()
        base = f"http://127.0.0.1:{server.server_port}"

        def post(path, body, headers=None, authorized=True):
            request = Request(base + path, data=body, method="POST", headers=headers or {})
            if authorized:
                request.add_header("Authorization", "Bearer " + token)
            with urlopen(request, timeout=15) as response:
                return json.load(response)

        def get(path):
            with urlopen(base + path, timeout=15) as response:
                return response.read()

        def media(source, kind, seconds=5):
            path = root / f"{kind}.ts"
            args = ["-c:v", "libx264", "-pix_fmt", "yuv420p", "-threads", "2"] if kind == "video" else ["-c:a", "aac"]
            app.run_ffmpeg(["-f", "lavfi", "-i", source, "-t", str(seconds), *args, "-f", "mpegts", str(path)])
            return path.read_bytes()

        def upload(track, stamp, content):
            return post("/api/upload", content, {"X-Track": track, "X-Start": str(stamp), "X-Duration": "5"})

        try:
            assert json.loads(get("/api/config"))["buffer_seconds"] == 120
            try:
                post("/api/config", b'{"buffer_seconds":10}', authorized=False)
                raise AssertionError("Unauthorized settings change")
            except HTTPError as error:
                assert error.code == 401
            assert post("/api/config", b'{"buffer_seconds":10}')["buffer_seconds"] == 10
            audio = media("sine=frequency=770:sample_rate=48000", "audio")
            video = media("testsrc2=s=640x360:r=25", "video")
            now = int(time.time())
            start = now - 26
            assert upload("audio", start - 50, audio)["reason"] == "expired"
            for slot in (start, start + 5, start + 10):
                assert upload("audio", slot, audio)["accepted"]
            assert upload("audio", start, audio)["duplicate"]
            assert upload("video", start, video)["accepted"]
            app.render(app.next_slot())
            assert (root / "last.jpg").is_file()
            app.render(app.next_slot())
            assert upload("video", start + 5, video)["reason"] == "published"
            assert upload("video", start + 10, video)["accepted"]
            app.render(app.next_slot())

            with app.connection() as db:
                published = list(db.execute("SELECT stamp, video FROM published ORDER BY seq"))
            assert published == [(start, "live"), (start + 5, "frozen"), (start + 10, "live")]
            master = get("/media/master.m3u8").decode()
            assert all(f"{level}-d5.m3u8" in master for level in (360, 480, 720, 1080))
            newer = next(app.media.glob("1080-*.ts"))
            saved = newer.read_bytes()
            newer.unlink()
            app.write_playlists()
            assert "1080-d5.m3u8" not in get("/media/master.m3u8").decode()
            newer.write_bytes(saved)
            app.write_playlists()
            assert "1080-d5.m3u8" in get("/media/master.m3u8").decode()
            playlist = get("/media/360.m3u8").decode()
            assert playlist.count("#EXTINF:") == 3 and playlist.count("#EXT-X-DISCONTINUITY\n") == 1
            assert "#EXT-X-TARGETDURATION:5" in playlist
            frozen = root / "media" / f"360-{start + 5}.ts"
            metadata = subprocess.check_output([ffprobe, "-v", "error", "-show_streams", "-of", "json", str(frozen)])
            streams = json.loads(metadata)["streams"]
            assert {stream["codec_name"] for stream in streams} == {"h264", "aac"}
            def packets(stamp, kind):
                return json.loads(subprocess.check_output([ffprobe, "-v", "error", "-select_streams", kind,
                    "-show_packets", "-show_entries", "packet=pts_time", "-of", "json",
                    str(root / "media" / f"360-{stamp}.ts")]))["packets"]
            for kind in ("v", "a"):
                first = packets(start, kind)
                second = packets(start + 5, kind)
                delta = float(second[0]["pts_time"]) - float(first[-1]["pts_time"])
                assert -0.025 <= delta <= 0.06, (kind, delta)
            counters = {}
            for stamp in (start, start + 5):
                data = (root / "media" / f"360-{stamp}.ts").read_bytes()
                for position in range(0, len(data), 188):
                    pid = ((data[position + 1] & 31) << 8) | data[position + 2]
                    payload = bool(data[position + 3] & 16)
                    value = data[position + 3] & 15
                    if pid in counters:
                        assert value == (counters[pid] + int(payload)) & 15
                    counters[pid] = value
            assert len(get(f"/media/radio-{start + 5}.ts")) > 10000
            assert json.loads(get("/api/status"))["frozen"] is False
            previous = start + 10
            for offset, actual_seconds in ((15, 4.85), (20, 5.15)):
                stamp = start + offset
                jittered = media("sine=frequency=770:sample_rate=48000", "audio", actual_seconds)
                assert upload("audio", stamp, jittered)["accepted"]
                assert upload("video", stamp, video)["accepted"]
                app.render(app.next_slot())
                first, second = packets(previous, "a"), packets(stamp, "a")
                delta = float(second[0]["pts_time"]) - float(first[-1]["pts_time"])
                assert 0.020 <= delta <= 0.023, ("AAC grid boundary with capture jitter", actual_seconds, delta)
                previous = stamp
            print("PASS: short/long captured audio is fitted to the global AAC frame grid without boundary gaps or duplicated priming packets")
            print("PASS: authorization, 120-second default, expiration, retries, HLS levels, audio during freeze, late video, synchronized recovery")
        finally:
            server.shutdown()
            server.server_close()
            http.join()


if __name__ == "__main__":
    test(sys.argv[1], sys.argv[2])
