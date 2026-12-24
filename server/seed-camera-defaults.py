"""Migrate existing camera URLs into a private file; never print camera credentials."""
import json
import os
from pathlib import Path
import pwd
import re
import sys
import uuid


def literal(code, name):
    match = re.search(r'^\s*\$' + re.escape(name) + r'\s*=\s*([\'\"])(.*?)\1\s*;', code, re.M)
    if not match or '{$' in match[2]:
        return ''
    return match[2].replace("\\'", "'").replace('\\\\', '\\')


def seed(site, state):
    site, state = Path(site), Path(state)
    target = state / 'camera-defaults.json'
    if target.exists():
        return
    cameras = []
    primary = site / 'live/snapshot.php'
    if primary.exists():
        code = primary.read_text(encoding='utf-8-sig')
        host, path = literal(code, 'deviceIp'), literal(code, 'devicePath')
        if host and path:
            cameras.append({'Id': uuid.uuid5(uuid.NAMESPACE_URL, 'zrmm-existing-primary-camera').hex, 'Name': 'دوربین فعلی',
                            'Url': 'http://' + host + path, 'OriginalUrl': '', 'Username': '', 'Password': '', 'Enabled': True})
    secondary = site / 'live/camera-second-image.php'
    if secondary.exists():
        code = secondary.read_text(encoding='utf-8-sig')
        base, path = literal(code, 'cameraBaseUrl'), literal(code, 'cameraImagePath')
        if base and path:
            cameras.append({'Id': uuid.uuid5(uuid.NAMESPACE_URL, 'zrmm-existing-secondary-camera').hex, 'Name': 'دوربین دوم',
                            'Url': base.rstrip('/') + '/' + path.lstrip('/'), 'OriginalUrl': '', 'Username': literal(code, 'cameraUser'),
                            'Password': literal(code, 'cameraPassword'), 'Enabled': True})
    state.mkdir(parents=True, exist_ok=True)
    temporary = target.with_suffix('.new')
    temporary.write_text(json.dumps(cameras, ensure_ascii=False), encoding='utf-8')
    os.chmod(temporary, 0o600)
    owner = pwd.getpwnam('zrmm-studio')
    os.chown(temporary, owner.pw_uid, owner.pw_gid)
    temporary.replace(target)


if __name__ == '__main__':
    seed(sys.argv[1], sys.argv[2])
