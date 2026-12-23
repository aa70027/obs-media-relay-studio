"""Check daily playback expiry, restricted downloads and remote command delivery."""
from datetime import datetime, timezone
import json
from pathlib import Path
import tempfile
import threading
import subprocess
import os
import sys
from unittest.mock import patch
from urllib.error import HTTPError
from urllib.request import Request, urlopen

from studio import Handler, Origin, ThreadingHTTPServer


def test(client=None):
    upload, admin = "test-upload-key-for-controls-12345", "test-admin-key-for-controls-12345"
    with tempfile.TemporaryDirectory() as directory:
        root = Path(directory)
        releases = root / "releases"
        releases.mkdir()
        file = "ZRMM-Studio-1.1.0-Setup.exe"
        (releases / file).write_bytes(b"test installer")
        (releases / "latest.json").write_text(json.dumps({"filename": file, "version": "1.1.0"}))
        origin = Origin(root, upload, "ffmpeg", releases, admin, "test-daily-signing-key")
        server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        server.origin = origin
        worker = threading.Thread(target=server.serve_forever, daemon=True)
        worker.start()
        base = f"http://127.0.0.1:{server.server_port}/"
        def request(path, key=None, payload=None):
            headers = {"Authorization": "Bearer " + key} if key else {}
            data = None if payload is None else json.dumps(payload).encode()
            with urlopen(Request(base + path, data=data, headers=headers), timeout=5) as response:
                return response.read()
        def call(path, key=None, payload=None):
            return json.loads(request(path, key, payload))
        def denied(path, key=None, status=401):
            try:
                request(path, key)
                raise AssertionError("Expected access restriction")
            except HTTPError as error:
                assert error.code == status
        try:
            denied("releases/" + file)
            denied("download")
            assert request("releases/" + file, upload) == b"test installer"
            now = datetime(2026, 11, 11, 20, 29, tzinfo=timezone.utc).timestamp()
            before, after = origin.playback(now), origin.playback(now + 120)
            assert before["day"] == "20261111" and after["day"] == "20261112"
            assert before["expires_at"] - now == 60
            current = origin.playback()
            assert request(current["url"]).startswith(b"#EXTM3U")
            with patch.object(origin, "playback", return_value=after):
                denied(before["url"], status=403)
            client_id = "a" * 32
            assert call("api/poll", upload, {"client_id": client_id})["command"] is None
            first = call("api/command", admin, {"action": "start"})["id"]
            assert call("api/poll", upload, {"client_id": client_id})["command"] == {"id": first, "action": "start"}
            second = call("api/command", admin, {"action": "stop"})["id"]
            assert origin.command_status(first)["state"] == "superseded"
            assert call("api/poll", upload, {"client_id": client_id})["command"]["id"] == second
            call("api/command-ack", upload, {"client_id": "b" * 32, "id": second, "ok": True})
            assert origin.command_status(second)["state"] == "pending"
            call("api/command-ack", upload, {"client_id": client_id, "id": second, "ok": True, "message": "stopped"})
            assert call("api/command?id=" + str(second), admin)["state"] == "done"
            assert call("api/poll", upload, {"client_id": client_id})["command"] is None
            third = call("api/command", admin, {"action": "start"})["id"]
            with origin.connection() as db:
                db.execute("UPDATE commands SET created=0 WHERE id=?", (third,))
            assert call("api/poll", upload, {"client_id": client_id})["command"] is None
            assert origin.command_status(third)["state"] == "expired"
            source = "1" * 32
            disabled = "2" * 32
            pulse = {"client_id": client_id, "selected_video_source": source, "video_sources": [
                {"id": source, "name": "Camera", "enabled": True, "kind": "device", "address": "private"},
                {"id": disabled, "name": "OBS", "enabled": False, "kind": "obs"},
            ]}
            call("api/poll", upload, pulse)
            denied("api/video-sources", upload)
            inventory = call("api/video-sources", admin)
            assert inventory["online"] and inventory["inventory"]["kind"] == "device"
            assert "address" not in inventory["inventory"]["sources"][0]
            for owner, item in (("b" * 32, source), (client_id, disabled)):
                try:
                    call("api/command", admin, {"action": "video-source", "client_id": owner, "source_id": item})
                    raise AssertionError("Expected an unavailable source to be rejected")
                except HTTPError as error:
                    assert error.code == 400
            switch = call("api/command", admin, {"action": "video-source", "client_id": client_id, "source_id": source})["id"]
            assert call("api/poll", upload, {"client_id": client_id})["command"] is None
            assert call("api/poll", upload, pulse)["command"] == {"id": switch, "action": "video-source", "source_id": source}
            call("api/command-ack", upload, {"client_id": client_id, "id": switch, "ok": True})
            assert origin.command_status(switch)["state"] == "done"
            obs_pulse = {"client_id": client_id, "selected_video_source": source, "obs_panel_version": 1,
                         "video_sources": [{"id": source, "name": "OBS", "enabled": True, "kind": "obs"}]}
            call("api/poll", upload, obs_pulse)
            command = call("api/command", admin, {"action": "obs-panel", "client_id": client_id,
                                                 "payload": {"action": "status"}})["id"]
            assert call("api/command", admin, {"action": "obs-panel", "client_id": client_id,
                                               "payload": {"action": "status"}})["id"] == command
            delivery = call("api/poll", upload, obs_pulse)["command"]
            assert delivery == {"id": command, "action": "obs-panel", "payload": {"action": "status"}}
            assert call("api/poll", upload, {"client_id": client_id})["command"] is None
            result = {"ok": True, "scene": "Program", "scenes": ["Program"], "items": []}
            call("api/command-ack", upload, {"client_id": "b" * 32, "id": command, "ok": True, "response": result})
            assert origin.command_status(command)["state"] == "pending"
            call("api/command-ack", upload, {"client_id": client_id, "id": command, "ok": True, "response": result})
            stored = call("api/command?id=" + str(command), admin)
            assert stored["state"] == "done" and stored["response"] == result and stored["client_id"] == client_id
            call("api/poll", upload, obs_pulse)
            command = call("api/command", admin, {"action": "obs-panel", "client_id": client_id,
                                                 "payload": {"action": "status"}})["id"]
            with origin.connection() as db:
                db.execute("UPDATE commands SET created=0 WHERE id=?", (command,))
            assert call("api/poll", upload, obs_pulse)["command"] is None
            assert origin.command_status(command)["state"] == "expired"
            for bad in ({"action": "DeleteScene"}, {"action": "source", "id": 1, "program": "Program", "scene": "Program", "name": "Cam", "enabled": "true"}):
                try:
                    call("api/command", admin, {"action": "obs-panel", "client_id": client_id, "payload": bad})
                    raise AssertionError("Invalid OBS control request was accepted")
                except HTTPError as error:
                    assert error.code == 400
            print("PASS: OBS relay command capability, client binding, idempotent enqueue, result storage, expiry and validation")
            if client:
                environment = dict(os.environ, ZRMM_STUDIO_DATA=str(root / "windows"))
                process = subprocess.Popen([str(Path(client).resolve()), base, upload],
                                           env=environment, stdout=subprocess.PIPE, text=True)
                try:
                    assert process.stdout.readline().strip() == "READY"
                    command = call("api/command", admin, {"action": "start"})["id"]
                    output, _ = process.communicate(timeout=20)
                    assert process.returncode == 0, output
                    assert origin.command_status(command)["state"] == "done"
                    print(output.strip())
                finally:
                    if process.poll() is None:
                        process.kill()
                        process.wait()
            print("PASS: protected downloads, Tehran midnight expiry, signed HLS, command delivery, targeting, acknowledgment and expiry")
        finally:
            server.shutdown()
            server.server_close()
            worker.join()


if __name__ == "__main__":
    test(sys.argv[1] if len(sys.argv) > 1 else None)
