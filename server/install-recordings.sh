#!/usr/bin/env bash
# Install only the recording archive; do not change Windows releases or the manual recorder.
set -euo pipefail
source_dir="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
site_dir="${ZRMM_SITE_DIR:-/var/www/zrmm/public_html}"
nginx_site="${ZRMM_NGINX_SITE:-/etc/nginx/sites-enabled/zrmm}"
test "$(id -u)" = 0
test -f /opt/zrmm-studio/studio.py
backup="$(mktemp -d /var/backups/zrmm-recordings-XXXXXXXX)"
chmod 0700 "$backup"
install -d -m 0700 "$backup/live" "$backup/origin"
cp -a /opt/zrmm-studio/studio.py "$backup/origin/"
for name in live.php radio.php admin.php control-header.php control.php; do cp -a "$site_dir/live/$name" "$backup/live/"; done
cp -aL "$nginx_site" "$backup/nginx.conf"
for name in recordings.py; do [ ! -f "/opt/zrmm-studio/$name" ] || cp -a "/opt/zrmm-studio/$name" "$backup/origin/"; done
if [ -f /var/lib/zrmm-recordings/archive.sqlite3 ]; then
    python3 - "$backup/archive.sqlite3" <<'PY'
import sqlite3,sys
with sqlite3.connect('/var/lib/zrmm-recordings/archive.sqlite3') as src, sqlite3.connect(sys.argv[1]) as dst: src.backup(dst)
PY
fi
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
mkdir "$work/live"
cp "$backup/live/"* "$work/live/"
cp /opt/zrmm-studio/studio.py "$work/studio.py"
python3 "$source_dir/upgrade-recordings.py" "$work"
python3 "$source_dir/upgrade-recordings-origin.py" "$work/studio.py"
for file in "$work/live/"*.php "$source_dir"/recordings*.php; do php -l "$file"; done
python3 -m py_compile "$work/studio.py" "$source_dir/recordings.py"
install -d -m 0750 -o zrmm-studio -g www-data /var/lib/zrmm-recordings
install -d -m 2750 -o zrmm-studio -g www-data /var/lib/zrmm-recordings/media
install -d -m 0700 -o zrmm-studio -g zrmm-studio /var/lib/zrmm-recordings/raw
install -d -m 0755 /etc/systemd/system/zrmm-studio.service.d
cat > /etc/systemd/system/zrmm-studio.service.d/recordings.conf <<'EOF'
[Service]
Environment=ZRMM_RECORDINGS_ROOT=/var/lib/zrmm-recordings
ReadWritePaths=/var/lib/zrmm-recordings
EOF
install -m 0644 "$source_dir/nginx-recordings.conf" /etc/nginx/snippets/zrmm-recordings.conf
python3 - "$nginx_site" <<'PY'
from pathlib import Path
import sys
p=Path(sys.argv[1]).resolve();s=p.read_text();directive='include /etc/nginx/snippets/zrmm-recordings.conf;'
if directive not in s:
    marker='include /etc/nginx/snippets/zrmm-studio.conf;'
    if marker not in s: raise RuntimeError('Existing Studio nginx include was not found')
    s=s.replace(marker,marker+'\n    '+directive)
    p.write_text(s)
PY
if ! nginx -t; then cp "$backup/nginx.conf" "$(readlink -f "$nginx_site")"; exit 1; fi
install -m 0644 "$source_dir/recordings.py" /opt/zrmm-studio/recordings.py
install -m 0644 "$work/studio.py" /opt/zrmm-studio/studio.py
for name in recordings-lib.php recordings-api.php recordings-media.php recordings.php recordings-settings.php; do
    install -m 0644 "$source_dir/$name" "$site_dir/live/$name"
done
install -D -m 0644 "$source_dir/recordings.js" "$site_dir/live/assets/js/recordings.js"
install -D -m 0644 "$source_dir/recordings.css" "$site_dir/live/assets/css/recordings.css"
for name in live.php radio.php admin.php control-header.php control.php; do
    cp "$work/live/$name" "$site_dir/live/$name.archive-next"
    chown --reference="$site_dir/live/$name" "$site_dir/live/$name.archive-next"
    chmod --reference="$site_dir/live/$name" "$site_dir/live/$name.archive-next"
    mv -f "$site_dir/live/$name.archive-next" "$site_dir/live/$name"
done
systemctl daemon-reload
systemctl restart zrmm-studio
for attempt in 1 2 3 4 5; do
    if curl -fsS http://127.0.0.1:18742/api/status >/dev/null; then break; fi
    sleep 1
done
curl -fsS http://127.0.0.1:18742/api/status >/dev/null
systemctl reload nginx
systemctl reload php7.4-fpm
printf 'Recording archive installed. Backup: %s\n' "$backup"
