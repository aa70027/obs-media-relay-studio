"""Apply the Studio 1.1 UI integration to existing site pages."""
from pathlib import Path
import re
import sys


def add_source_panel(content):
    filename = "studio-source-panel.php"
    if filename in content:
        return content
    anchor = '            <section class="card" id="obsPanel"'
    if anchor not in content:
        return content
    return content.replace(anchor, "            <?php if (is_admin($user)) require __DIR__ . '/" + filename + "'; ?>\n" + anchor, 1)


def upgrade(root):
    root = Path(root)
    home = root / "index.html"
    content = home.read_text(encoding="utf-8")
    for href in ("/live/studio/", "/downloads/ZRMM-Studio-Setup.exe"):
        content = re.sub(r'<li\b[^>]*>\s*<a\b[^>]*href="' + re.escape(href) +
                         r'"[^>]*>.*?</a>\s*</li>', "", content, flags=re.DOTALL)
    home.write_text(content, encoding="utf-8")
    live = root / "live" / "live.php"
    content = live.read_text(encoding="utf-8")
    if 'href="/live/studio/"' not in content:
        content, count = re.subn(r'(<a\b[^>]*href="radio\.html"[^>]*>.*?</a>)',
                                r'\1\n        <a class="btn ghost" data-icon-ui-lock="1" href="/live/studio/">پخش تصویری</a>',
                                content, count=1, flags=re.DOTALL)
        if count != 1:
            raise ValueError("Live navigation could not be located")
    live.write_text(content, encoding="utf-8")
    radio = root / "live" / "radio.php"
    content = radio.read_text(encoding="utf-8")
    content = content.replace('<a href="/live/studio/">پخش زنده تصویری</a>', '')
    if "studio-radio-ui.php" not in content:
        content, count = re.subn(r"</body\s*>", "<?php require __DIR__ . '/studio-radio-ui.php'; ?>\n</body>",
                                content, count=1, flags=re.IGNORECASE)
        if count != 1:
            raise ValueError("Radio footer could not be located")
    radio.write_text(content, encoding="utf-8")
    control = root / "live" / "control.php"
    if control.is_file():
        content = control.read_text(encoding="utf-8")
        updated = add_source_panel(content)
        updated = re.sub(r'(/live/assets/js/obs-panel\.js)(?:\?[^"\s>]*)?', r'\1?v=20261223-1310', updated)
        if updated != content:
            control.write_text(updated, encoding="utf-8")


if __name__ == "__main__":
    upgrade(sys.argv[1])
