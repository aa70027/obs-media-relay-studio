"""Apply generic changes to a private, fresh site copy without publishing credentials."""
from pathlib import Path
import re
import sys

root=Path(sys.argv[1])/'live'
def update(name, fn):
    p=root/name;raw=p.read_bytes();s=raw.decode('utf-8-sig').replace('\r\n','\n');new=fn(s)
    if new!=s:p.write_bytes((b'\xef\xbb\xbf' if raw.startswith(b'\xef\xbb\xbf') else b'')+new.encode('utf-8'))
def once(s,old,new):
    if s.count(old)!=1:raise RuntimeError('Missing or ambiguous patch marker: '+old[:90])
    return s.replace(old,new,1)
def auth(s):
    if 'zrmm_access_attach' in s:return s
    s=once(s,'function current_user(PDO $pdo): ?array',"require_once __DIR__ . '/access-lib.php';\n\nfunction zrmm_original_current_user(PDO $pdo): ?array")
    s=once(s,'function require_login(PDO $pdo): array',"function current_user(PDO $pdo): ?array\n{\n    $user = zrmm_original_current_user($pdo);\n    return $user ? zrmm_access_attach($pdo, $user) : null;\n}\n\nfunction require_login(PDO $pdo): array")
    start=s.index('function require_login(');end=s.index('function is_admin(',start)
    section=s[start:end];section=once(section,'    return $user;', '    zrmm_access_enforce($pdo, $user);\n    return $user;');s=s[:start]+section+s[end:]
    s=once(s,"return in_array($user['role'], ['admin_main', 'admin_sub'], true);","return isset($user['_access']) ? zrmm_access_is_panel($user) : in_array($user['role'], ['admin_main', 'admin_sub'], true);")
    s=once(s,"return in_array($user['role'], ['admin_main', 'admin_sub', 'user_sub'], true);","return isset($user['_access']) ? zrmm_access_level($user, 'finance') > 0 : in_array($user['role'], ['admin_main', 'admin_sub', 'user_sub'], true);")
    return s
def control(s):
    if 'dashboard-views.js' in s:return s
    s=once(s,'</head>','<link rel="stylesheet" href="assets/css/dashboard-views.css?v=1">\n</head>')
    s=once(s,'</body>','<script src="assets/js/dashboard-views.js?v=1" defer></script>\n</body>')
    s=s.replace('status-cards.js?v=2','status-cards.js?v=3').replace('site-monitor.js?v=archive-ui-2','site-monitor.js?v=access-dashboard-1')
    # Keep the existing tables and forms, but do not disclose sessions to roles without this scope.
    start=s.index('        <section class="card" style="margin-top:16px;">\n            <h2>سیستم‌های لاگین‌شده</h2>')
    end=s.index('    <?php endif; ?>\n    <?php else: ?>',start)
    section=s[start:end]
    section=section.replace('<section class="card" style="margin-top:16px;">\n            <h2>سیستم‌های لاگین‌شده</h2>', '<details class="card settings-collapsed" style="margin-top:16px;"><summary>سیستم‌های لاگین‌شده</summary>',1)
    close=section.index('        </section>');section=section[:close]+section[close:].replace('        </section>','        </details>',1)
    s=s[:start]+"        <?php if (zrmm_access_level($user, 'sessions') > 0): ?>\n"+section+"        <?php endif; ?>\n"+s[end:]
    s=s.replace("<?php if (is_main_admin($user)): ?><a class=\"btn ghost\" href=\"?tab=settings&amp;settings_tab=recordings\">", "<?php if (zrmm_access_level($user, 'recordings_settings') > 0): ?><a class=\"btn ghost\" href=\"?tab=settings&amp;settings_tab=recordings\">")
    s=s.replace("<?php if (is_admin($user)) require __DIR__ . '/studio-source-panel.php'; ?>", "<?php if (zrmm_access_level($user, 'sources') > 0) require __DIR__ . '/studio-source-panel.php'; ?>")
    s=s.replace("<?php require __DIR__ . '/studio-media-settings.php'; ?>", "<?php if (zrmm_access_level($user, 'clients') > 0) require __DIR__ . '/studio-media-settings.php'; ?>")
    # OBS controls must not disclose a separate scope on a general-only account.
    marker='<section class="card" id="obsPanel"'
    if marker in s:
        a=s.index(marker);b=s.index('</section>',a)+len('</section>');s=s[:a]+"<?php if (zrmm_access_level($user, 'sources') > 0): ?>"+s[a:b]+"<?php endif; ?>"+s[b:]
    return s
def radar(s):
    if "'link_peer'" in s:return s
    start=s.index('function radar_status_card_labels(');end=s.index('\nfunction ',start+10)
    part=s[start:end];part=once(part,"'upload' =>", "'link_peer' => 'لینک حکم ۲ تا حکم ۳', 'link_asia' => 'لینک از آسیاتک تا حکم', 'link_hakam' => 'لینک از حکم ۱ تا حکم ۳',\n        'upload' =>")
    return s[:start]+part+s[end:]
def index(s):
    s=s.replace("redirect(is_admin($existing) ? 'admin.php' : 'live.php');","redirect(zrmm_access_home($existing));")
    s=s.replace("redirect(is_admin($user) ? 'admin.php' : 'live.php');","redirect(zrmm_access_home(zrmm_access_attach($pdo, $user)));")
    return s
for name,fn in [('auth.php',auth),('control.php',control),('radar_lib.php',radar),('index.php',index)]:update(name,fn)
# Main-admin legacy edits must relinquish old custom assignments so the selected base role takes effect.
def admin(s):
    if 'access_user_roles WHERE user_id' in s:return s
    marker="    if (!$errors && $targetUser) {"
    s=once(s,marker,marker+"\n        $pdo->prepare('DELETE FROM access_user_roles WHERE user_id=?')->execute([$targetId]);")
    marker="    <?php"  # Navigation is handled by the shared header and policy script.
    return s
update('admin.php',admin)
