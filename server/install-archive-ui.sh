#!/usr/bin/env bash
set -euo pipefail
source_dir="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
site_dir="${ZRMM_SITE_DIR:-/var/www/zrmm/public_html}"
test "$(id -u)" = 0
backup="$(mktemp -d /var/backups/zrmm-archive-ui-XXXXXXXX)"
chmod 0700 "$backup"
install -d -m 0700 "$backup/live" "$backup/origin" "$backup/push"
for name in control.php radar_lib.php helpers.php admin.php live.php recordings.php recordings-api.php push-settings.php history-filters.php; do
    [ ! -f "$site_dir/live/$name" ] || cp -a "$site_dir/live/$name" "$backup/live/"
done
for name in recordings.js status-cards.js; do [ ! -f "$site_dir/live/assets/js/$name" ] || cp -a "$site_dir/live/assets/js/$name" "$backup/"; done
cp -a "$site_dir/live/assets/css/recordings.css" "$backup/"
cp -a /opt/zrmm-studio/{recordings.py,site-monitor.js} "$backup/origin/"
cp -a /opt/zrmm-push/push_service.py "$backup/push/"
python3 - "$backup" <<'PY'
from pathlib import Path
import sqlite3,sys
for source,name in [('/var/lib/zrmm-recordings/archive.sqlite3','archive.sqlite3'),('/var/lib/zrmm-push/push.sqlite3','push.sqlite3')]:
    with sqlite3.connect(source) as src, sqlite3.connect(Path(sys.argv[1])/name) as dst:src.backup(dst)
PY
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
mkdir "$work/live"
for name in control.php radar_lib.php helpers.php admin.php live.php; do cp "$site_dir/live/$name" "$work/live/"; done
python3 "$source_dir/upgrade-archive-ui.py" "$work"
for file in "$work/live/"*.php "$source_dir"/recordings*.php "$source_dir/history-filters.php" "$source_dir/push-settings.php"; do php -l "$file"; done
python3 -m py_compile "$source_dir/recordings.py" "$source_dir/push_service.py"
install -m 0644 "$source_dir/recordings.py" /opt/zrmm-studio/recordings.py
install -m 0644 "$source_dir/site-monitor.js" /opt/zrmm-studio/site-monitor.js
install -m 0644 "$source_dir/push_service.py" /opt/zrmm-push/push_service.py
for name in recordings.php recordings-api.php history-filters.php push-settings.php; do install -m 0644 "$source_dir/$name" "$site_dir/live/$name"; done
for name in recordings.js status-cards.js; do install -m 0644 "$source_dir/$name" "$site_dir/live/assets/js/$name"; done
install -m 0644 "$source_dir/recordings.css" "$site_dir/live/assets/css/recordings.css"
for name in control.php radar_lib.php helpers.php admin.php live.php; do
    cp "$work/live/$name" "$site_dir/live/$name.archive-ui-next"
    chown --reference="$site_dir/live/$name" "$site_dir/live/$name.archive-ui-next"
    chmod --reference="$site_dir/live/$name" "$site_dir/live/$name.archive-ui-next"
    mv -f "$site_dir/live/$name.archive-ui-next" "$site_dir/live/$name"
done
systemctl restart zrmm-studio
for attempt in 1 2 3 4 5; do
    if curl -fsS http://127.0.0.1:18742/api/status >/dev/null; then break; fi
    sleep 1
done
curl -fsS http://127.0.0.1:18742/api/status >/dev/null
systemctl restart zrmm-push
systemctl reload php7.4-fpm
printf 'Archive and notification improvements installed. Backup: %s\n' "$backup"
