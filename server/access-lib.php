<?php
declare(strict_types=1);

function zrmm_access_sections(): array {
    return ['live'=>'پخش زنده و رادیو','general'=>'کلیات و کنترل پخش','sources'=>'کنترل OBS و سورس‌ها',
        'monitoring'=>'مانیتورینگ','radar'=>'رصد و مدیریت مقصدها','credit'=>'اعتبار اینترنت','history'=>'سوابق تغییرات',
        'archive'=>'آرشیو، فایل‌ها، پوشه‌ها و برچسب‌ها','recordings_settings'=>'تنظیمات ضبط خودکار',
        'clients'=>'تنظیمات کلاینت‌های ویندوزی','coding'=>'کدینگ','bonding'=>'باندینگ','users'=>'مدیریت کاربران',
        'settings'=>'تنظیمات سامانه','sessions'=>'سیستم‌های لاگین‌شده و IPهای مجاز','finance'=>'مالی و انبار','access'=>'مدیریت نقش‌ها و دسترسی‌ها'];
}
function zrmm_access_defaults(string $role): array {
    $p=array_fill_keys(array_keys(zrmm_access_sections()),0);
    if ($role==='admin_main') return array_fill_keys(array_keys($p),2);
    if ($role==='admin_sub') { $p=array_fill_keys(array_keys($p),2);$p['access']=0;$p['recordings_settings']=0;return $p; }
    $p['live']=1;$p['archive']=1;if($role==='user_sub')$p['finance']=2;return $p;
}
function zrmm_access_schema(PDO $pdo): void {
    static $done=false;if($done)return;
    try { if((int)$pdo->query('SELECT COUNT(*) FROM access_roles WHERE builtin=1')->fetchColumn()>=4){$pdo->query('SELECT user_id FROM access_user_roles LIMIT 0');$done=true;return;} }
    catch(PDOException $e){if($e->getCode()!=='42S02')throw $e;}
    $pdo->exec("CREATE TABLE IF NOT EXISTS access_roles (id INT UNSIGNED NOT NULL AUTO_INCREMENT PRIMARY KEY, code VARCHAR(64) NOT NULL UNIQUE, name VARCHAR(80) NOT NULL, permissions LONGTEXT NOT NULL, builtin TINYINT NOT NULL DEFAULT 0, revision INT NOT NULL DEFAULT 1, created_at TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS access_user_roles (user_id INT NOT NULL PRIMARY KEY, role_id INT UNSIGNED NOT NULL, KEY access_role_members(role_id)) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $stmt=$pdo->prepare('INSERT IGNORE INTO access_roles(code,name,permissions,builtin) VALUES(?,?,?,1)');
    foreach(['admin_main'=>'مدیر اصلی','admin_sub'=>'مدیر فرعی','user_sub'=>'کاربر فرعی','user'=>'کاربر عادی'] as $code=>$name)$stmt->execute([$code,$name,json_encode(zrmm_access_defaults($code))]);
    $done=true;
}
function zrmm_access_attach(PDO $pdo,array $user): array {
    zrmm_access_schema($pdo);
    $stmt=$pdo->prepare('SELECT r.* FROM access_roles r LEFT JOIN access_user_roles m ON m.role_id=r.id AND m.user_id=? WHERE m.user_id IS NOT NULL OR (r.code=? AND NOT EXISTS (SELECT 1 FROM access_user_roles WHERE user_id=?)) LIMIT 1');
    $stmt->execute([(int)$user['id'],(string)$user['role'],(int)$user['id']]);$role=$stmt->fetch();
    if(!$role)throw new RuntimeException('نقش حساب قابل خواندن نیست.');
    $p=json_decode($role['permissions'],true);
    $user['_access']=array_intersect_key(is_array($p)?$p:[],zrmm_access_sections());
    $user['_access_role']=(int)$role['id'];$user['_access_role_name']=$role['name'];$user['_access_custom']=!(bool)$role['builtin'];
    if($user['role']==='admin_main'){$user['_access']=zrmm_access_defaults('admin_main');$user['_access_custom']=false;}
    return $user;
}
function zrmm_access_level(array $user,string $section): int {
    if(($user['role']??'')==='admin_main')return 2;
    return max(0,min(2,(int)(($user['_access']??zrmm_access_defaults((string)($user['role']??'user')))[$section]??0)));
}
function zrmm_access_is_panel(array $user): bool {
    foreach(zrmm_access_sections() as $key=>$label)if(!in_array($key,['live','archive','finance'],true)&&zrmm_access_level($user,$key)>0)return true;
    return false;
}
function zrmm_access_home(array $user): string {
    foreach(['general','monitoring','radar','credit','history','settings','coding','bonding'] as $key)if(zrmm_access_level($user,$key))return 'control.php?tab='.$key;
    if(zrmm_access_level($user,'clients'))return 'control.php?tab=settings&settings_tab=windows';
    if(zrmm_access_level($user,'recordings_settings'))return 'control.php?tab=settings&settings_tab=recordings';
    foreach(['users'=>'access.php?view=users','access'=>'access.php','live'=>'live.php','archive'=>'recordings.php','finance'=>'finance.php'] as $key=>$url)if(zrmm_access_level($user,$key))return $url;
    return 'access-denied.php';
}
function zrmm_access_route(string $file,array $query,string $method,array $post=[]): array {
    $write=!in_array($method,['GET','HEAD'],true);$level=$write?2:1;$action=(string)($post['action']??$query['action']??'');
    if($file==='control.php'){
        $tab=(string)($query['tab']??$post['tab']??'general');
        if($write){
            if(preg_match('/^(toggle_login_device|delete_login_device|add_trusted_ip|toggle_trusted_ip|delete_trusted_ip)/',$action))return ['sessions',2];
            if(preg_match('/^(tci_|asiatech|irancell)/',$action))return ['credit',2];
            if($action==='save_bonding')return ['bonding',2];if($action==='save_video_encoding')return ['coding',2];
            if($action==='update_settings')return ['settings',2];
            if(in_array($action,['start','stop','reboot_device','shutdown_device','set_osd','set_live_recording','set_live_recording_modes'],true))return ['general',2];
            return ['settings',2]; // An unknown form action must never borrow a read-only tab's permission.
        }
        if($tab==='chart')$tab='monitoring';
        if($tab==='settings'&&in_array($query['settings_tab']??'',['windows','windows_clients'],true))return ['clients',1];
        if($tab==='settings'&&($query['settings_tab']??'')==='recordings')return ['recordings_settings',1];
        return [array_key_exists($tab,zrmm_access_sections())?$tab:'settings',1];
    }
    if(in_array($file,['access.php','access-api.php'],true))return [($query['view']??$post['view']??'roles')==='users'?'users':'access',$level];
    if($file==='admin.php')return ['users',$level];
    if($file==='radar_api.php')return ['radar',in_array($action,['status','list','logs','export_logs','hakam_link','hakam_ping',''],true)?1:2];
    if(strpos($file,'credit_api.php')!==false)return ['credit',$level];
    if($file==='recordings-api.php'&&($query['settings']??'')==='1')return ['recordings_settings',$level];
    if(in_array($file,['recordings.php','recordings-api.php','recordings-media.php','recordings-lib.php'],true))return ['archive',$level];
    if(in_array($file,['studio-client-settings.php','studio-client-settings-panel.php'],true))return ['clients',$level];
    if(in_array($file,['studio-sources.php','studio-source-panel.php','obs-panel-api.php','obs-panel-relay.php'],true))return ['sources',$level];
    if(in_array($file,['studio-media-settings.php','studio-control.php','radio-control-api.php'],true))return ['general',$level];
    if(in_array($file,['studio-traffic.php','dev_list_api.php'],true))return ['monitoring',$level];
    if($file==='bonding-monitor-api.php')return ['bonding',$level];
    if($file==='finance.php')return ['finance',$level];
    if(in_array($file,['snapshot.php','snapshot-copy-1.php','input-preview.php','windows-camera.php','camera-current-image.php','camera-second-image.php'],true))return ['general',$level];
    if(in_array($file,['live.php','radio.php','radio-temp.php','stream.php','radio-studio-status.php','radio-studio-stream.php','radio-status-proxy.php','studio-radio-ui.php'],true))return ['live',$level];
    if(in_array($file,['logout.php','studio-download.php','index.php','access-denied.php','push-api.php','push-client.php','presence-api.php'],true))return ['',0];
    return ['settings',$level];
}
function zrmm_access_allowed_route(array $user,string $file,array $query,string $method,array $post=[]): bool {
    [$section,$level]=zrmm_access_route($file,$query,$method,$post);
    if($section===''||zrmm_access_level($user,$section)>=$level)return true;
    // Both dashboard tabs use the same read APIs and camera previews; neither grants write access.
    if($level===1&&in_array($file,['radar_api.php','studio-traffic.php','dev_list_api.php','bonding-monitor-api.php','snapshot.php','input-preview.php','windows-camera.php','camera-current-image.php','camera-second-image.php','radio-studio-status.php'],true))
        return zrmm_access_level($user,'monitoring')>0||zrmm_access_level($user,'radar')>0||zrmm_access_level($user,'general')>0;
    return false;
}
function zrmm_access_deny(): void {
    http_response_code(403);header('Cache-Control: no-store');header('Content-Type: application/json; charset=utf-8');
    echo json_encode(['ok'=>false,'error'=>'دسترسی به این بخش یا عملیات مجاز نیست.','message'=>'دسترسی به این بخش یا عملیات مجاز نیست.'],JSON_UNESCAPED_UNICODE);exit;
}
function zrmm_access_enforce(PDO $pdo,array $user): void {
    $file=basename((string)($_SERVER['SCRIPT_FILENAME']??''));$method=$_SERVER['REQUEST_METHOD']??'GET';
    if(!zrmm_access_allowed_route($user,$file,$_GET,$method,$_POST))zrmm_access_deny();
    if($file==='admin.php'&&$user['role']!=='admin_main'){header('Location: access.php?view=users',true,303);exit;}
    if($file==='admin.php'&&$method==='POST'){
        $target=(int)($_POST['user_id']??0);
        if($target===(int)$user['id']&&in_array($_POST['action']??'',['toggle_active','delete_user'],true))zrmm_access_deny();
        if($target>0&&($_POST['action']??'')==='update_user'){
            $stmt=$pdo->prepare("SELECT id FROM users WHERE id=? AND role='admin_main' AND is_active=1");$stmt->execute([$target]);
            if($stmt->fetch()&&((string)($_POST['role']??'')!=='admin_main'||!isset($_POST['is_active'])))zrmm_access_deny();
        }
    }
    // Server checks above are authoritative; this script only presents the same policy in the UI.
    if(in_array($file,['control.php','admin.php','finance.php','live.php','radio.php','studio-control.php'],true)){
        static $buffer=false;if(!$buffer){$buffer=true;ob_start(static function($html)use($user){
            if(stripos($html,'</body>')===false)return $html;
            $policy=json_encode(['permissions'=>$user['_access'],'role'=>$user['_access_role_name'],'custom'=>$user['_access_custom']],JSON_HEX_TAG|JSON_HEX_AMP|JSON_HEX_QUOT|JSON_HEX_APOS|JSON_UNESCAPED_UNICODE);
            return str_replace('</body>','<script type="application/json" id="zrmmAccessPolicy">'.$policy.'</script><script src="/live/assets/js/access-policy.js?v=2" defer></script></body>',$html);
        });}
    }
}
function zrmm_access_check_ceiling(array $actor,array $permissions): void {
    foreach(zrmm_access_sections() as $key=>$name)if(($permissions[$key]??0)>zrmm_access_level($actor,$key))throw new RuntimeException('نمی‌توانید دسترسی بالاتر از نقش خودتان اختصاص دهید.',403);
}
function zrmm_access_permissions($value): array {
    if(!is_array($value)||array_diff(array_keys($value),array_keys(zrmm_access_sections())))throw new RuntimeException('فهرست مجوزها معتبر نیست.',400);
    $p=[];foreach(zrmm_access_sections() as $key=>$label){$v=$value[$key]??0;if(!is_int($v)||$v<0||$v>2)throw new RuntimeException('سطح دسترسی معتبر نیست.',400);$p[$key]=$v;}
    if($p['sources']>0&&$p['general']<1)throw new RuntimeException('برای کنترل سورس‌ها، دسترسی مشاهدهٔ کلیات نیز لازم است.',400);
    if($p['sessions']>0&&$p['settings']<1)throw new RuntimeException('برای سیستم‌های لاگین‌شده، دسترسی مشاهدهٔ تنظیمات نیز لازم است.',400);
    return $p;
}
function zrmm_access_name($value,int $max=80): string {
    if(!is_string($value)||mb_strlen(trim($value),'UTF-8')<1||mb_strlen(trim($value),'UTF-8')>$max||preg_match('/[\x00-\x1f]/u',$value))throw new RuntimeException('نام معتبر نیست.',400);return trim($value);
}
