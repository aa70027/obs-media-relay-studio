"""Add archive navigation/settings to the existing site without copying its credentials."""
from pathlib import Path
import sys

root = Path(sys.argv[1]) / 'live'
for name in ('live.php', 'radio.php', 'admin.php', 'control-header.php'):
    path = root / name
    if not path.exists(): continue
    text = path.read_text(encoding='utf-8')
    marker = '<div class="top-actions">'
    insertion = "\n<?php require_once __DIR__ . '/recordings-lib.php'; zrmm_recording_navigation(); ?>"
    if 'zrmm_recording_navigation' not in text:
        if marker not in text: raise RuntimeError('Navigation marker missing: ' + name)
        text = text.replace(marker, marker + insertion, 1)
    path.write_bytes(text.encode('utf-8'))
path = root / 'control.php'
text = path.read_text(encoding='utf-8')
if "'/recordings-settings.php'" not in text:
    marker = "<?php if (($_GET['settings_tab'] ?? '') === 'windows'): ?>"
    replacement = "<?php if (($_GET['settings_tab'] ?? '') === 'recordings'): ?>\n<?php require __DIR__ . '/recordings-settings.php'; ?>\n<?php elseif (($_GET['settings_tab'] ?? '') === 'windows'): ?>"
    if marker not in text: raise RuntimeError('Settings marker missing')
    text = text.replace(marker, replacement, 1)
    marker = '<a class="btn ghost" href="?tab=settings&amp;settings_tab=windows">تنظیمات کلاینت‌های ویندوزی</a>'
    if marker not in text: raise RuntimeError('Settings navigation missing')
    text = text.replace(marker, marker + '<?php if (is_main_admin($user)): ?><a class="btn ghost" href="?tab=settings&amp;settings_tab=recordings">ضبط خودکار و آرشیو</a><?php endif; ?>', 1)
path.write_bytes(text.encode('utf-8'))
