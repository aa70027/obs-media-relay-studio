"""Regression checks for bounded and authenticated remote diagnostics."""
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import tempfile
import subprocess
import sys
import threading
from urllib.error import HTTPError
from urllib.request import Request, urlopen
import uuid

from studio import Handler, Origin, ThreadingHTTPServer


def test(client=None):
    upload = "integration-test-upload-token-for-diagnostics"
    control = "integration-test-control-token-for-diagnostics"
    with tempfile.TemporaryDirectory() as folder:
        root = Path(folder)
        origin = Origin(root, upload, "ffmpeg", root / "releases", control)
        server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        server.origin = origin
        worker = threading.Thread(target=server.serve_forever, daemon=True)
        worker.start()
        url = f"http://127.0.0.1:{server.server_port}/api/errors"

        def call(token, entries=None):
            request = Request(url, headers={"Authorization": "Bearer " + token})
            if entries is not None:
                request.data = json.dumps({"entries": entries}).encode()
            with urlopen(request, timeout=5) as response:
                return json.load(response)

        def entry(i):
            return {"id": uuid.uuid4().hex, "time": datetime.now(timezone.utc).isoformat(),
                    "level": "error", "source": "video", "version": "1.0.1",
                    "message": f"{i} Error Bearer {upload} password=private"}

        try:
            for key in ("", upload):
                try:
                    call(key)
                    raise AssertionError("Unauthorized read")
                except HTTPError as error:
                    assert error.code == 401
            entries = [entry(i) for i in range(510)]
            for start in range(0, 510, 10):
                batch = entries[start:start + 10]
                assert call(upload, batch)["accepted_ids"] == [item["id"] for item in batch]
            rows = call(control)["entries"]
            assert len(rows) == 500
            assert rows[0]["message"].startswith("509 ") and rows[-1]["message"].startswith("10 ")
            assert all(upload not in row["message"] and "private" not in row["message"] for row in rows)
            detailed = entry(511)
            detailed.update(code="segment_empty", operation="capture.file_ready",
                details="Observed file size: 0\nInner exception: IOException\npassword=private\n" + "x" * 6000 + "\nCAUSE-END")
            call(upload, [detailed])
            saved = call(control)["entries"][0]
            assert saved["code"] == "segment_empty" and saved["operation"] == "capture.file_ready"
            assert saved["details"].endswith("CAUSE-END") and "private" not in saved["details"] and "\n" in saved["details"]
            legacy = entry(512);legacy.update(code=None,operation=None,details=None)
            call(upload,[legacy])
            rows = call(control)["entries"]
            print("PASS: full multiline error details, cause codes and operation survive authenticated transport and secret redaction; legacy pending logs remain compatible")
            call(upload, entries[:10])
            assert call(control)["entries"] == rows
            if client:
                environment = dict(os.environ, ZRMM_STUDIO_DATA=str(root / "client"))
                subprocess.run([str(Path(client).resolve()), str(root / "local-logs"),
                                f"http://127.0.0.1:{server.server_port}/", upload],
                               env=environment, timeout=35, check=True)
                assert any(row["source"] == "test" for row in call(control)["entries"])
                print("PASS: Windows reports offline errors to authenticated origin while capture is stopped")
                rows = call(control)["entries"]
            restored = Origin(root, upload, "ffmpeg", root / "releases", control)
            assert len(restored.errors()) == 500
            malformed = entry(999)
            malformed["level"] = "info"
            try:
                call(upload, [entry(998), malformed])
                raise AssertionError("Invalid batch accepted")
            except HTTPError as error:
                assert error.code == 400
            assert call(control)["entries"] == rows
            print("PASS: 500 server errors, authenticated reads, redaction, idempotent retries, restart persistence, atomic rejection")
        finally:
            server.shutdown()
            server.server_close()
            worker.join()


if __name__ == "__main__":
    test(sys.argv[1] if len(sys.argv) > 1 else None)
