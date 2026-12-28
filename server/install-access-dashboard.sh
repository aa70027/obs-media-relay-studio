#!/usr/bin/env bash
set -euo pipefail
source_dir="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
site_dir="${ZRMM_SITE_DIR:-/var/www/zrmm/public_html}"
test "$(id -u)" = 0
backup="$(mktemp -d /var/backups/zrmm-access-dashboard-XXXXXXXX)"
chmod 0700 "$backup"
install -d -m 0700 "$backup/live" "$backup/js" "$backup/css" "$backup/origin"
patched=(auth.php control.php radar_lib.php index.php admin.php)
pages=(access-lib.php access.php access-api.php access-denied.php control-header.php recordings.php recordings-api.php recordings-lib.php recordings-settings.php)
scripts=(access.js access-policy.js dashboard-views.js recordings.js status-cards.js)
styles=(access.css dashboard-views.css recordings.css)
for name in "${patched[@]}" "${pages[@]}"; do [ ! -f "$site_dir/live/$name" ] || cp -a "$site_dir/live/$name" "$backup/live/"; done
for name in "${scripts[@]}"; do [ ! -f "$site_dir/live/assets/js/$name" ] || cp -a "$site_dir/live/assets/js/$name" "$backup/js/"; done
for name in "${styles[@]}"; do [ ! -f "$site_dir/live/assets/css/$name" ] || cp -a "$site_dir/live/assets/css/$name" "$backup/css/"; done
cp -a /opt/zrmm-studio/{recordings.py,site-monitor.js} "$backup/origin/"
python3 - "$backup" <<'PY'
from pathlib import Path
import sqlite3,sys
with sqlite3.connect('/var/lib/zrmm-recordings/archive.sqlite3') as src, sqlite3.connect(Path(sys.argv[1])/'archive.sqlite3') as dst:src.backup(dst)
PY
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
mkdir "$work/live"
for name in "${patched[@]}"; do cp "$site_dir/live/$name" "$work/live/"; done
python3 "$source_dir/upgrade-access-dashboard.py" "$work"
for file in "$work/live/"*.php; do php -l "$file"; done
for name in "${pages[@]}"; do php -l "$source_dir/$name"; done
python3 -m py_compile "$source_dir/recordings.py"
php "$source_dir/test_access.php"
for name in "${pages[@]}"; do install -m 0644 "$source_dir/$name" "$site_dir/live/$name"; done
for name in "${scripts[@]}"; do install -m 0644 "$source_dir/$name" "$site_dir/live/assets/js/$name"; done
for name in "${styles[@]}"; do install -m 0644 "$source_dir/$name" "$site_dir/live/assets/css/$name"; done
php -r 'require $argv[1]."/live/config.php"; require $argv[1]."/live/db.php"; require $argv[1]."/live/access-lib.php"; zrmm_access_schema(get_pdo()); echo "Access schema ready\n";' "$site_dir"
for name in "${patched[@]}"; do
    cp "$work/live/$name" "$site_dir/live/$name.access-next"
    chown --reference="$site_dir/live/$name" "$site_dir/live/$name.access-next"
    chmod --reference="$site_dir/live/$name" "$site_dir/live/$name.access-next"
    mv -f "$site_dir/live/$name.access-next" "$site_dir/live/$name"
done
install -m 0644 "$source_dir/recordings.py" /opt/zrmm-studio/recordings.py
install -m 0644 "$source_dir/site-monitor.js" /opt/zrmm-studio/site-monitor.js
systemctl restart zrmm-studio
for attempt in 1 2 3 4 5; do
    if curl -fsS http://127.0.0.1:18742/api/status >/dev/null; then break; fi
    sleep 1
done
curl -fsS http://127.0.0.1:18742/api/status >/dev/null
systemctl reload php7.4-fpm
printf 'Archive, dashboard and access improvements installed. Backup: %s\n' "$backup"
