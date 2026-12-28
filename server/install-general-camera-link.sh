#!/usr/bin/env bash
set -euo pipefail
source_dir="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
site_dir="${ZRMM_SITE_DIR:-/var/www/zrmm/public_html}"
test "$(id -u)" = 0
backup="$(mktemp -d /var/backups/zrmm-general-camera-link-XXXXXXXX)"
chmod 0700 "$backup"
cp -a "$site_dir/live/control.php" "$backup/control.php"
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
mkdir "$work/live"
cp "$backup/control.php" "$work/live/control.php"
python3 "$source_dir/upgrade-general-camera-link.py" "$work"
php -l "$work/live/control.php"
cp "$work/live/control.php" "$site_dir/live/control.php.camera-link-next"
chown --reference="$site_dir/live/control.php" "$site_dir/live/control.php.camera-link-next"
chmod --reference="$site_dir/live/control.php" "$site_dir/live/control.php.camera-link-next"
mv -f "$site_dir/live/control.php.camera-link-next" "$site_dir/live/control.php"
systemctl reload php7.4-fpm
printf 'General camera gallery link restored. Backup: %s\n' "$backup"
