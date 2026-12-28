#!/usr/bin/env bash
set -euo pipefail
source_dir="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
site_dir="${ZRMM_SITE_DIR:-/var/www/zrmm/public_html}"
test "$(id -u)" = 0
backup="$(mktemp -d /var/backups/zrmm-1314-XXXXXXXX)"
chmod 0700 "$backup"
cp -a "$site_dir/live/control.php" "$backup/control.php"
cp -a /opt/zrmm-studio/client_control.py "$backup/client_control.py"
if [ -f "$site_dir/live/input-preview.php" ]; then cp -a "$site_dir/live/input-preview.php" "$backup/"; fi
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
mkdir "$work/live"
cp "$backup/control.php" "$work/live/control.php"
python3 "$source_dir/upgrade1314.py" "$work"
python3 "$source_dir/upgrade-general-camera-link.py" "$work"
php -l "$work/live/control.php"
php -l "$source_dir/input-preview.php"
python3 -m py_compile "$source_dir/client_control.py"
install -m 0644 "$source_dir/client_control.py" /opt/zrmm-studio/client_control.py
install -m 0644 "$source_dir/input-preview.php" "$site_dir/live/input-preview.php"
cp "$work/live/control.php" "$site_dir/live/control.php.1314-next"
chown --reference="$site_dir/live/control.php" "$site_dir/live/control.php.1314-next"
chmod --reference="$site_dir/live/control.php" "$site_dir/live/control.php.1314-next"
mv -f "$site_dir/live/control.php.1314-next" "$site_dir/live/control.php"
systemctl restart zrmm-studio
for attempt in 1 2 3 4 5; do
    if curl -fsS http://127.0.0.1:18742/api/status >/dev/null; then break; fi
    sleep 1
done
curl -fsS http://127.0.0.1:18742/api/status >/dev/null
systemctl reload php7.4-fpm
printf 'Input preview installed. Backup: %s\n' "$backup"
