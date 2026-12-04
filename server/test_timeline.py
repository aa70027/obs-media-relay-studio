"""Real media checks for variable input duration, fixed output, freeze and synchronized recovery."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import time
import threading
from urllib.request import Request, urlopen
from urllib.error import HTTPError
from unittest.mock import patch

from studio import Origin, Handler, ThreadingHTTPServer


def test(ffmpeg, ffprobe):
    with tempfile.TemporaryDirectory() as working:
        root = Path(working)
        app = Origin(root, "test-timeline-token", ffmpeg, root / "releases")
        app.set("buffer", 10)
        start = int(time.time()) - 25
        now = start + 35

        def media(name, kind, seconds, source):
            path = root / (name + ".ts")
            encode = ["-an", "-c:v", "libx264", "-threads", "2", "-pix_fmt", "yuv420p", "-g", "25", "-bf", "0"] if kind == "video" else ["-vn", "-c:a", "aac", "-ac", "2", "-b:a", "128k"]
            app.run_ffmpeg(["-f", "lavfi", "-i", source, "-t", str(seconds), *encode, "-f", "mpegts", str(path)])
            return path.read_bytes()

        red = media("red", "video", 4, "color=c=red:s=320x180:r=25")
        blue = media("blue", "video", 6, "color=c=blue:s=320x180:r=25")
        green = media("green", "video", 5, "color=c=lime:s=320x180:r=25")
        with patch("studio.time.time", return_value=now):
            for offset, duration, freq in ((0, 6, 440), (6, 4, 880), (10, 5, 660), (15, 5, 990)):
                sound = media(f"audio{offset}", "audio", duration, f"sine=frequency={freq}:sample_rate=48000")
                assert app.store("audio", start + offset, duration, sound, 2, 5)["accepted"]
            assert app.store("video", start, 4, red, 2, 5)["accepted"]
            assert app.store("video", start + 4, 6, blue, 2, 5)["accepted"]
            # Anchor this test's output grid on its chosen integer start.
            with app.connection() as db:
                db.execute("INSERT INTO published(seq,stamp,duration,video,discontinuity,transport) VALUES (-1,?,5,'frozen',1,1)", (start - 5,))
            for i in range(3):
                slot = app.next_slot()
                assert slot[1:3] == (start + i * 5, 5), slot
                app.render(slot)
            assert app.store("video", start + 4, 6, blue, 2, 5)["duplicate"]
            assert app.store("video", start + 5, 5, green, 2, 5)["reason"] == "published"
            assert app.store("video", start + 15, 5, green, 2, 5)["accepted"]
            app.render(app.next_slot())
            with app.connection() as db:
                rows = db.execute("SELECT stamp,duration,video FROM published WHERE seq>=0 ORDER BY seq").fetchall()
            assert rows == [(start, 5, "live"), (start + 5, 5, "live"), (start + 10, 5, "frozen"), (start + 15, 5, "live")], rows

            def pixel(stamp, offset):
                return subprocess.check_output([ffmpeg, "-v", "error", "-i", str(app.media / f"360-{stamp}.ts"), "-ss", str(offset),
                    "-map", "0:v", "-frames:v", "1", "-vf", "scale=1:1", "-pix_fmt", "rgb24", "-f", "rawvideo", "-"])[:3]

            for stamp, offset, channel in ((start, 1, 0), (start, 4.5, 2), (start + 5, 2, 2), (start + 10, 2, 2), (start + 15, 1, 1)):
                color = pixel(stamp, offset)
                assert len(color) == 3 and color[channel] > 170 and sum(color) - color[channel] < 100, (stamp, offset, list(color))
            last_pts = {"a": None, "v": None}
            for stamp, _, _ in rows:
                for kind in ("a", "v"):
                    packets = json.loads(subprocess.check_output([ffprobe, "-v", "error", "-select_streams", kind,
                        "-show_packets", "-show_entries", "packet=pts_time", "-of", "json", str(app.media / f"360-{stamp}.ts")]))["packets"]
                    pts = [float(p["pts_time"]) for p in packets]
                    if last_pts[kind] is not None:
                        gap = pts[0] - last_pts[kind]
                        assert abs(gap - (1024 / 48000 if kind == "a" else 0.04)) < 0.00001, (kind, gap)
                    last_pts[kind] = pts[-1]
            # A partially late file is still useful for its not-yet-published tail.
            assert app.store("video", start + 18.125, 6.25, blue, 2, 5)["accepted"]
            slot = app.next_slot()
            assert slot[1] == start + 20
            piece = slot[3]["video"][0]
            assert abs(piece["offset"] - 1.875) < 0.000001 and piece["at"] == 0, piece
            # Restart retains the real interval metadata and output position.
            restarted = Origin(root, "test-timeline-token", ffmpeg, root / "releases")
            assert restarted.next_slot() == slot
            with ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
                server.origin = app
                threading.Thread(target=server.serve_forever, daemon=True).start()
                try:
                    for i, duration in enumerate((0.01, 4, 6, 15, 20, 20.001, 0, float("nan"), float("inf"))):
                        request = Request(f"http://127.0.0.1:{server.server_port}/api/upload", data=blue,
                            headers={"Authorization": "Bearer test-timeline-token", "X-Track": "video", "X-Start": str(now - 1 + i * 0.001),
                                "X-Duration": str(duration), "X-Timing": "2", "X-Target-Duration": "5"})
                        try:
                            with urlopen(request, timeout=10) as response: assert json.load(response)["accepted"]
                            assert i < 5, duration
                        except HTTPError as error:
                            assert error.code == 400 and i >= 5, (duration, error.code)
                finally:
                    server.shutdown()
            print("PASS: HTTP accepts short and up-to-20-second input for target 5; rejects over-limit, zero, NaN and infinity")
        recovered_now = start + 100
        with patch("studio.time.time", return_value=recovered_now):
            assert app.store("video", start + 85, 10, blue, 2, 5)["accepted"]
            resumed = app.next_slot()
            assert recovered_now - 20 <= resumed[1] <= recovered_now - 15, resumed
        print("PASS: an overloaded/restarted worker resumes at the configured live-buffer deadline")
        print("PASS: variable 4/6-second video and 6/4-second audio, correct in-slot switch, no lost tail, fixed 5-second output, audio continuity during freeze, synchronized recovery, partially late seek and restart")


if __name__ == "__main__":
    test(*sys.argv[1:])
