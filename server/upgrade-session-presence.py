"""Patch fresh private site sources; no site credentials belong in the repository."""
from pathlib import Path
import sys

root=Path(sys.argv[1])/'live'
def once(s,old,new):
    if s.count(old)!=1:raise RuntimeError('Missing or ambiguous marker: '+old[:90])
    return s.replace(old,new,1)
def replace_function(s,name,body):
    start=s.index('function '+name+'(');end=s.find('\nfunction ',start+10)
    # auth.php has one require_once between the remember function and the next function.
    section=s[start:end if end>=0 else len(s)]
    suffix=''
    marker="require_once __DIR__ . '/access-lib.php';"
    if marker in section:suffix='\n'+marker+'\n'
    return s[:start]+body+'\n'+suffix+s[end if end>=0 else len(s):]
def update(name,fn):
    p=root/name;raw=p.read_bytes();s=raw.decode('utf-8-sig').replace('\r\n','\n');new=fn(s)
    if new!=s:p.write_bytes((b'\xef\xbb\xbf' if raw.startswith(b'\xef\xbb\xbf') else b'')+new.encode('utf-8'))
def helpers(s):
    if 'zrmm_start_session' in s:return s
    s=once(s,'function start_session(): void',"require_once __DIR__ . '/session-presence.php';\n\nfunction start_session(): void")
    s=replace_function(s,'start_session',"function start_session(): void\n{\n    zrmm_start_session();\n}")
    return replace_function(s,'today_login_count',"function today_login_count(PDO $pdo): int\n{\n    return zrmm_online_count($pdo);\n}")
def auth(s):
    if 'zrmm_prepare_user' in s:return s
    replacements={
        'login_user':"function login_user(array $user): void\n{\n    zrmm_begin_login($user);\n}",
        'logout_user':"function logout_user(PDO $pdo): void\n{\n    zrmm_logout($pdo);\n}",
        'set_remember_token':"function set_remember_token(PDO $pdo, int $user_id): void\n{\n    zrmm_set_remember($pdo, $user_id);\n}",
        'clear_remember_token':"function clear_remember_token(PDO $pdo, string $token): void\n{\n    zrmm_clear_remember($pdo, $token);\n}",
        'login_with_remember_token':"function login_with_remember_token(PDO $pdo): ?array\n{\n    return zrmm_restore_remember($pdo);\n}",
        'zrmm_original_current_user':"""function zrmm_original_current_user(PDO $pdo): ?array
{
    start_session();
    if (isset($_SESSION['user_id'])) {
        if (isset($_SESSION['auth_expires_at']) && (int)$_SESSION['auth_expires_at'] <= time()) {
            unset($_SESSION['user_id'], $_SESSION['role'], $_SESSION['auth_expires_at']);
        } else {
            $user = get_user_by_id($pdo, (int)$_SESSION['user_id']);
            if ($user) return $user;
        }
    }
    $remembered = login_with_remember_token($pdo);
    if ($remembered) return $remembered;
    if (!empty($_COOKIE['zrmm_signed_out'])) return null;
    return login_with_trusted_device($pdo) ?: login_with_trusted_ip($pdo);
}"""}
    for name,body in replacements.items():s=replace_function(s,name,body)
    return once(s,'return $user ? zrmm_access_attach($pdo, $user) : null;','return $user ? zrmm_prepare_user($pdo, zrmm_access_attach($pdo, $user)) : null;')
def admin(s):
    if 'zrmm_user_online($u)' in s:return s
    s=once(s,"'last_login_at' => 'last_login_at',","'last_login_at' => 'last_seen_at',\n    'last_seen_at' => 'last_seen_at',")
    s=s.replace("$sort = $_GET['sort'] ?? 'last_login_at';","$sort = $_GET['sort'] ?? 'last_seen_at';")
    s=s.replace("$sortable[$sort] ?? 'last_login_at'","$sortable[$sort] ?? 'last_seen_at'")
    s=once(s,'?sort=last_login_at&dir=','?sort=last_seen_at&dir=')
    s=once(s,'>آخرین لاگین</a>','>آخرین بازدید</a>')
    s=once(s,"$todayLogin = is_today($u['last_login_at']);","$todayLogin = zrmm_user_online($u);")
    return once(s,"to_jalali_string($u['last_login_at'])","to_jalali_string($u['last_seen_at'])")
for name,fn in [('helpers.php',helpers),('auth.php',auth),('admin.php',admin)]:update(name,fn)
# Change only display labels on other pages, preserving existing authentication-log fields.
for p in root.glob('*.php'):
    update(p.name,lambda s:s.replace('کاربران لاگین امروز','کاربران آنلاین').replace('کاربران وارد شده امروز','کاربران آنلاین').replace('لاگین امروز','کاربران آنلاین').replace('<strong><?php echo $todayLogins; ?></strong>','<strong data-online-count><?php echo $todayLogins; ?></strong>'))
if (root/'radio.html').exists():
    update('radio.html',lambda s:s if '/live/assets/js/presence.js' in s else once(s,'</body>','<script src="/live/assets/js/presence.js?v=1" defer></script>\n</body>'))
