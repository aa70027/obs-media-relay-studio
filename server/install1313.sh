#!/usr/bin/env bash
set -euo pipefail
source_dir="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
site_dir="${ZRMM_SITE_DIR:-/var/www/zrmm/public_html}"
test "$(id -u)" = 0
backup="$(mktemp -d /var/backups/zrmm-1313-XXXXXXXX)"
chmod 0700 "$backup"
for name in helpers.php windows-camera.php camera-second-image.php; do cp -a "$site_dir/live/$name" "$backup/$name"; done
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
mkdir "$work/live"
cp "$backup/helpers.php" "$work/live/helpers.php"
python3 "$source_dir/upgrade1313.py" "$work"
cp "$source_dir/windows-camera.php" "$work/live/windows-camera.php"
cp "$source_dir/windows-camera-second.php" "$work/live/camera-second-image.php"
for name in helpers.php windows-camera.php camera-second-image.php; do php -l "$work/live/$name"; done
for name in helpers.php windows-camera.php camera-second-image.php; do
    cp "$work/live/$name" "$site_dir/live/$name.1313-next"
    chown --reference="$site_dir/live/$name" "$site_dir/live/$name.1313-next"
    chmod --reference="$site_dir/live/$name" "$site_dir/live/$name.1313-next"
    mv -f "$site_dir/live/$name.1313-next" "$site_dir/live/$name"
done
systemctl reload php7.4-fpm
printf 'Camera/history fixes installed. Backup: %s\n' "$backup"
