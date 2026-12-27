#!/usr/bin/env bash
set -euo pipefail

source_dir="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
site_dir="${ZRMM_SITE_DIR:-/var/www/zrmm/public_html}"
release_dir="${1:-$source_dir/releases}"
nginx_site="${ZRMM_NGINX_SITE:-/etc/nginx/sites-enabled/zrmm}"

test "$(id -u)" = 0
for tool in ffmpeg ffprobe python3 php nginx systemctl curl; do
    command -v "$tool" >/dev/null
done
test -f "$site_dir/live/radio.php"
test -f "$site_dir/live/admin.php"
test -f "$release_dir/latest.json"
test -f "$nginx_site"

backup="$(mktemp -d /var/backups/zrmm-studio-XXXXXXXX)"
install -d -m 0700 "$backup/live"
for name in radio.php live.php admin.php control.php radio-control-api.php radio-studio-status.php radio-studio-stream.php studio-control.php control-header.php studio-admin.php studio-download.php studio-radio-ui.php studio-traffic.php studio-sources.php studio-source-panel.php obs-panel-api.php obs-panel-relay.php obs_websocket.php snapshot.php camera-current-image.php camera-second-image.php; do
    if [ -f "$site_dir/live/$name" ]; then
        cp -a "$site_dir/live/$name" "$backup/live/$name"
    fi
done
cp -a "$site_dir/index.html" "$backup/index.html"
cp -aL "$nginx_site" "$backup/nginx-zrmm.conf"
if [ -f /etc/nginx/snippets/zrmm-studio.conf ]; then
    cp -a /etc/nginx/snippets/zrmm-studio.conf "$backup/nginx-studio.conf"
fi
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
mkdir "$work/live"
cp "$site_dir/live/radio.php" "$site_dir/live/live.php" "$site_dir/live/admin.php" "$site_dir/live/control.php" "$work/live/"
for name in auth.php config.php finance.php radio-temp.php control-header.php; do
    if [ -f "$site_dir/live/$name" ]; then cp -a "$site_dir/live/$name" "$backup/live/$name"; cp "$site_dir/live/$name" "$work/live/$name"; fi
done
cp "$site_dir/index.html" "$work/index.html"
python3 "$source_dir/bridge-site.py" "$work"
python3 "$source_dir/upgrade-site.py" "$work"
python3 "$source_dir/upgrade1312.py" "$work"
php -l "$work/live/radio.php"
php -l "$work/live/admin.php"
php -l "$work/live/control.php"
php -l "$work/live/live.php"
php -l "$source_dir/radio-studio-status.php"
php -l "$source_dir/radio-studio-stream.php"
php -l "$source_dir/studio-control.php"
php -l "$source_dir/control-header.php"
php -l "$source_dir/studio-admin.php"
php -l "$source_dir/studio-sources.php"
php -l "$source_dir/studio-source-panel.php"
php -l "$source_dir/obs-panel-api.php"
php -l "$source_dir/obs-panel-relay.php"
php -l "$source_dir/obs_websocket.php"
php -l "$source_dir/studio-download.php"
php -l "$source_dir/radio-control-api.php"

if ! id zrmm-studio >/dev/null 2>&1; then
    useradd --system --no-create-home --shell /usr/sbin/nologin zrmm-studio
fi
if [ ! -f /etc/zrmm-studio.env ]; then
    (umask 077; python3 -c 'import secrets; print("ZRMM_STUDIO_TOKEN=" + secrets.token_urlsafe(40)); print("ZRMM_STUDIO_CONTROL_TOKEN=" + secrets.token_urlsafe(40))' > /etc/zrmm-studio.env)
fi
python3 - <<'PY'
from pathlib import Path
import secrets
file = Path("/etc/zrmm-studio.env")
if "ZRMM_STUDIO_LINK_SECRET=" not in file.read_text():
    with file.open("a") as output:
        output.write("\nZRMM_STUDIO_LINK_SECRET=" + secrets.token_hex(32) + "\n")
PY
if [ ! -d "$(dirname "$site_dir")/secure" ]; then
    install -d -m 0750 -o root -g www-data "$(dirname "$site_dir")/secure"
fi
python3 - "$site_dir" <<'PY'
import json
import os
from pathlib import Path
import sys
values = dict(line.split("=", 1) for line in Path("/etc/zrmm-studio.env").read_text().splitlines() if "=" in line)
target = Path(sys.argv[1]).parent / "secure" / "studio-control.json"
target.write_text(json.dumps({"upload_token": values["ZRMM_STUDIO_TOKEN"],
                              "control_token": values["ZRMM_STUDIO_CONTROL_TOKEN"]}))
os.chmod(target, 0o640)
PY
chown root:www-data "$(dirname "$site_dir")/secure/studio-control.json"
install -d -m 0755 /opt/zrmm-studio
install -d -o zrmm-studio -g zrmm-studio -m 0750 /var/lib/zrmm-studio/releases
install -m 0644 "$source_dir"/{studio.py,recordings.py,client_control.py,client-settings-schema.json,timeline.py,transport.py,traffic.py,player.html,player.js,control.html,style.css,site-monitor.js,radio-player.js,radio-player.css,traffic.js,traffic.css} /opt/zrmm-studio/
install -d -m 0750 -o zrmm-studio -g www-data /var/lib/zrmm-recordings
install -d -m 2750 -o zrmm-studio -g www-data /var/lib/zrmm-recordings/media
install -d -m 0700 -o zrmm-studio -g zrmm-studio /var/lib/zrmm-recordings/raw
install -d -m 0755 /etc/systemd/system/zrmm-studio.service.d
printf '[Service]\nEnvironment=ZRMM_RECORDINGS_ROOT=/var/lib/zrmm-recordings\nReadWritePaths=/var/lib/zrmm-recordings\n' > /etc/systemd/system/zrmm-studio.service.d/recordings.conf
install -m 0644 "$source_dir/zrmm-studio.service" /etc/systemd/system/
install -m 0644 "$release_dir"/ZRMM-Studio-*-Setup.exe /var/lib/zrmm-studio/releases/
install -m 0644 "$release_dir/latest.json" /var/lib/zrmm-studio/releases/
python3 "$source_dir/seed-camera-defaults.py" "$site_dir" /var/lib/zrmm-studio
systemctl daemon-reload
systemctl enable zrmm-studio.service
systemctl restart zrmm-studio.service
for attempt in 1 2 3 4 5; do
    if curl -fsS http://127.0.0.1:18742/api/config >/dev/null; then break; fi
    sleep 1
done
curl -fsS http://127.0.0.1:18742/api/status >/dev/null
install -m 0644 "$source_dir/nginx-zrmm-studio.conf" /etc/nginx/snippets/zrmm-studio.conf
python3 "$source_dir/configure-nginx.py" "$nginx_site"
if ! nginx -t; then
    cp -p "$backup/nginx-zrmm.conf" "$(readlink -f "$nginx_site")"
    if [ -f "$backup/nginx-studio.conf" ]; then
        cp -p "$backup/nginx-studio.conf" /etc/nginx/snippets/zrmm-studio.conf
    else
        rm -f /etc/nginx/snippets/zrmm-studio.conf
    fi
    exit 1
fi
systemctl reload nginx
for name in radio.php live.php admin.php control.php auth.php config.php finance.php radio-temp.php control-header.php; do
    [ -f "$work/live/$name" ] || continue
    chmod --reference="$site_dir/live/$name" "$work/live/$name"
    chown --reference="$site_dir/live/$name" "$work/live/$name"
    cp -p "$work/live/$name" "$site_dir/live/$name.studio-next"
    mv -f "$site_dir/live/$name.studio-next" "$site_dir/live/$name"
done
chmod --reference="$site_dir/index.html" "$work/index.html"
chown --reference="$site_dir/index.html" "$work/index.html"
cp -p "$work/index.html" "$site_dir/index.html.studio-next"
mv -f "$site_dir/index.html.studio-next" "$site_dir/index.html"
install -m 0644 "$source_dir/radio-studio-status.php" "$site_dir/live/radio-studio-status.php"
install -m 0644 "$source_dir/radio-studio-stream.php" "$site_dir/live/radio-studio-stream.php"
install -m 0644 "$source_dir/control-header.php" "$site_dir/live/control-header.php"
install -D -m 0644 "$source_dir/control-header.css" "$site_dir/live/assets/css/control-header.css"
install -D -m 0644 "$source_dir/control-header.js" "$site_dir/live/assets/js/control-header.js"
install -m 0644 "$source_dir/studio-control.php" "$site_dir/live/studio-control.php"
for name in studio-admin.php studio-download.php studio-radio-ui.php radio-control-api.php studio-traffic.php studio-sources.php studio-source-panel.php obs-panel-api.php obs-panel-relay.php obs_websocket.php; do
    install -m 0644 "$source_dir/$name" "$site_dir/live/$name"
done
install -D -m 0644 "$source_dir/studio-sources.js" "$site_dir/live/assets/js/studio-sources.js"
install -D -m 0644 "$source_dir/obs-panel.js" "$site_dir/live/assets/js/obs-panel.js"
for name in studio-client-settings.php studio-client-settings-panel.php studio-media-settings.php windows-camera.php; do
    php -l "$source_dir/$name"
    install -m 0644 "$source_dir/$name" "$site_dir/live/$name"
done
install -m 0644 "$source_dir/windows-snapshot.php" "$site_dir/live/snapshot.php"
install -m 0644 "$source_dir/windows-camera-current.php" "$site_dir/live/camera-current-image.php"
install -m 0644 "$source_dir/windows-camera-second.php" "$site_dir/live/camera-second-image.php"
for name in windows-clients.js windows-snapshot.js; do install -D -m 0644 "$source_dir/$name" "$site_dir/live/assets/js/$name"; done
install -D -m 0644 "$source_dir/windows-clients.css" "$site_dir/live/assets/css/windows-clients.css"
python3 "$source_dir/upgrade1312.py" "$site_dir" --retire-to "$backup/retired"
php "$source_dir/retire1312.php" "$site_dir" "$backup" --allow-empty-tables
if [ -f /usr/local/bin/zrmm-live-recorder-daemon.sh ]; then
    cp -a /usr/local/bin/zrmm-live-recorder-daemon.sh "$backup/recorder.sh"
    python3 "$source_dir/patch-recording-source.py" /usr/local/bin/zrmm-live-recorder-daemon.sh
    bash -n /usr/local/bin/zrmm-live-recorder-daemon.sh
    systemctl restart zrmm-live-recorder.service
fi
bash "$source_dir/install-recordings.sh"
bash "$source_dir/install1313.sh"
bash "$source_dir/install1314.sh"
bash "$source_dir/install-archive-ui.sh"
printf 'Installed ZRMM Studio. Site backup: %s\n' "$backup"
