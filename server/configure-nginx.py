"""Insert the Studio snippet into the existing ZRMM virtual host."""
from pathlib import Path
import re
import sys

path = Path(sys.argv[1]).resolve(strict=True)
text = path.read_text(encoding="utf-8")
directive = "include /etc/nginx/snippets/zrmm-studio.conf;"
if directive not in text:
    name = re.search(r"(?m)^[ \t]*server_name\s+[^;]*\bzrmm\.ir\b[^;]*;", text)
    if name is None:
        raise SystemExit("ZRMM virtual host was not found")
    text = text[:name.end()] + "\n    " + directive + text[name.end():]
    path.write_text(text, encoding="utf-8")
