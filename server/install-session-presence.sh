#!/usr/bin/env bash
set -euo pipefail
source_dir="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
site_dir="${ZRMM_SITE_DIR:-/var/www/zrmm/public_html}"
test "$(id -u)" = 0
backup="$(mktemp -d /var/backups/zrmm-session-presence-XXXXXXXX)"
chmod 0700 "$backup"
install -d -m 0700 "$backup/live" "$backup/js" "$backup/css"
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
mkdir "$work/live"
cp -a "$site_dir/live/"*.php "$work/live/"
[ ! -f "$site_dir/live/radio.html" ] || cp -a "$site_dir/live/radio.html" "$work/live/"
python3 "$source_dir/upgrade-session-presence.py" "$work"
for file in "$work/live/"*.php; do
    name="$(basename -- "$file")"
    if ! cmp -s "$file" "$site_dir/live/$name"; then cp -a "$site_dir/live/$name" "$backup/live/"; php -l "$file"; fi
done
if [ -f "$work/live/radio.html" ] && ! cmp -s "$work/live/radio.html" "$site_dir/live/radio.html"; then cp -a "$site_dir/live/radio.html" "$backup/live/"; fi
pages=(session-presence.php presence-api.php access-lib.php access-api.php access.php control-header.php)
for name in "${pages[@]}"; do php -l "$source_dir/$name"; [ ! -f "$site_dir/live/$name" ] || cp -a "$site_dir/live/$name" "$backup/live/"; done
for name in presence.js access.js; do [ ! -f "$site_dir/live/assets/js/$name" ] || cp -a "$site_dir/live/assets/js/$name" "$backup/js/"; done
cp -a "$site_dir/live/assets/css/access.css" "$backup/css/"
# Install schema and the dependency before switching authentication entry points.
install -m 0644 "$source_dir/session-presence.php" "$site_dir/live/session-presence.php"
php -r 'require $argv[1]."/live/config.php";require $argv[1]."/live/db.php";require $argv[1]."/live/session-presence.php";zrmm_session_schema(get_pdo());echo "Session and presence schema ready\n";' "$site_dir"
for file in "$work/live/"*.php; do
    name="$(basename -- "$file")"
    if ! cmp -s "$file" "$site_dir/live/$name"; then
        cp "$file" "$site_dir/live/$name.presence-next"
        chown --reference="$site_dir/live/$name" "$site_dir/live/$name.presence-next"
        chmod --reference="$site_dir/live/$name" "$site_dir/live/$name.presence-next"
        mv -f "$site_dir/live/$name.presence-next" "$site_dir/live/$name"
    fi
done
if [ -f "$work/live/radio.html" ] && ! cmp -s "$work/live/radio.html" "$site_dir/live/radio.html"; then
    cp "$work/live/radio.html" "$site_dir/live/radio.html.presence-next"
    chown --reference="$site_dir/live/radio.html" "$site_dir/live/radio.html.presence-next"
    chmod --reference="$site_dir/live/radio.html" "$site_dir/live/radio.html.presence-next"
    mv -f "$site_dir/live/radio.html.presence-next" "$site_dir/live/radio.html"
fi
for name in "${pages[@]}"; do install -m 0644 "$source_dir/$name" "$site_dir/live/$name"; done
for name in presence.js access.js; do install -m 0644 "$source_dir/$name" "$site_dir/live/assets/js/$name"; done
install -m 0644 "$source_dir/access.css" "$site_dir/live/assets/css/access.css"
systemctl reload php7.4-fpm
printf '30-day logins and independent daily presence installed. Backup: %s\n' "$backup"
