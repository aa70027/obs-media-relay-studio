"""Attach notification settings to the existing admin screen without replacing its settings form."""
from pathlib import Path
import re
import sys


def patch(root):
    root=Path(root)
    control=root/'live'/'control.php'
    text=control.read_text(encoding='utf-8')
    csrf="if (empty($_SESSION['zrmm_push_admin_csrf'])) $_SESSION['zrmm_push_admin_csrf'] = bin2hex(random_bytes(32));"
    if csrf not in text:
        anchor='$todayLogins = today_login_count($pdo);'
        if text.count(anchor)!=1:raise ValueError('Cannot locate active admin session setup')
        text=text.replace(anchor,anchor+'\n'+csrf,1)
    marker="<?php elseif ($activeTab === 'settings'): ?>"
    include="<?php require __DIR__ . '/push-settings.php'; ?>"
    if include not in text:
        if text.count(marker)!=1:raise ValueError('Cannot locate system settings tab')
        text=text.replace(marker,marker+'\n        '+include,1)
    control.write_text(text,encoding='utf-8')
    changed=[]
    for page in (root/'live').glob('*.php'):
        text=page.read_text(encoding='utf-8')
        revised=re.sub(r'(src=["\'](?:/live/)?assets/js/pwa\.js)(?:\?[^"\']*)?(["\'])',
                       r'\1?v=20261112-3\2',text)
        if revised!=text:
            page.write_text(revised,encoding='utf-8');changed.append(page.name)
    return changed


if __name__=='__main__':print('Updated PWA script references:',', '.join(patch(sys.argv[1])))
