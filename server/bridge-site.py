"""Adapt the existing ZRMM radio and admin pages while keeping the legacy fallback."""
import argparse
from pathlib import Path
import re


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("site", type=Path)
    args = parser.parse_args()
    live = args.site / "live"
    radio = (live / "radio.php").read_text(encoding="utf-8")
    old = "const src = 'stream.php?path=audio%2Flive.m3u8';"
    new = """const src = <?= json_encode($zrmmStudioRadioReady ? 'radio-studio-stream.php?file=radio.m3u8' : 'stream.php?path=audio%2Flive.m3u8') ?>;"""
    old_status = "const radioStatusUrl = 'radio-status-proxy.php';"
    new_status = """const radioStatusUrl = <?= json_encode($zrmmStudioRadioReady ? '/live/radio-studio-status.php' : 'radio-status-proxy.php') ?>;"""
    marker = "ZRMM Studio radio bridge"
    if marker not in radio:
        if old not in radio or old_status not in radio:
            raise SystemExit("Existing radio.php player does not match the expected routes")
        radio = radio.replace(old, new, 1).replace(old_status, new_status, 1)
        radio = re.sub(r"<script>\s*(?=const src\s*=)", """<?php
// ZRMM Studio radio bridge
$studioContext = stream_context_create(['http' => ['timeout' => 0.5]]);
$studioStatus = json_decode((string)@file_get_contents('http://127.0.0.1:18742/api/status', false, $studioContext), true);
$zrmmStudioRadioReady = !empty($studioStatus['segment_count']) && !empty($studioStatus['radio_enabled']);
?>
<script>
    """, radio, count=1)
        if marker not in radio:
            raise SystemExit("Could not locate the radio script")
        # The origin already imposes the configured 120-second delay.
        radio = radio.replace("const clientBufferSeconds = 120;",
                              "const clientBufferSeconds = <?= $zrmmStudioRadioReady ? 10 : 120 ?>;")
        radio = radio.replace("const minimumPlaybackBufferSeconds = 60;",
                              "const minimumPlaybackBufferSeconds = <?= $zrmmStudioRadioReady ? 5 : 60 ?>;")
        radio = re.sub(r"</body\s*>", '<a href="/live/studio/">پخش زنده تصویری</a>\n</body>',
                       radio, count=1, flags=re.IGNORECASE)
        (live / "radio.php").write_text(radio, encoding="utf-8")

    script = '<script src="/live/studio/site-monitor.js" defer></script>'
    for filename in ("admin.php", "control.php"):
        page = live / filename
        if not page.is_file():
            continue
        content = page.read_text(encoding="utf-8")
        if filename == "control.php" and 'id="studioMonitoringMount"' not in content:
            pattern = r'<div class="monitoring-radio-status" aria-label="وضعیت رادیو">[\s\S]*?(?=\s*<\?php endif; \?>)'
            content, count = re.subn(pattern, '<div id="studioMonitoringMount" aria-label="وضعیت صدا و تصویر"></div>',
                                    content, count=1)
            if count != 1:
                raise SystemExit("Could not locate the existing stream monitoring panel")
        if script not in content:
            content, count = re.subn(r"</body\s*>", script + "\n</body>", content, count=1, flags=re.IGNORECASE)
            if not count:
                raise SystemExit("Could not locate the admin page footer")
        page.write_text(content, encoding="utf-8")

    # Home navigation is owned by the site design. Downloads stay admin-only.


if __name__ == "__main__":
    main()
