<?php
declare(strict_types=1);
require_once __DIR__.'/config.php';require_once __DIR__.'/db.php';require_once __DIR__.'/helpers.php';require_once __DIR__.'/auth.php';
$pdo=get_pdo();$user=require_login($pdo);header('Content-Type: application/json; charset=utf-8');header('Cache-Control: private, no-store');
$token=(string)($_SESSION['access_csrf']??'');session_write_close();
try {
    $usersView=($_GET['view']??'roles')==='users';$scope=$usersView?'users':'access';
    if($_SERVER['REQUEST_METHOD']==='GET'){
        $roles=$pdo->query('SELECT id,code,name,permissions,builtin,revision FROM access_roles ORDER BY builtin DESC,id')->fetchAll();
        foreach($roles as &$r){$r['id']=(int)$r['id'];$r['builtin']=(bool)$r['builtin'];$r['revision']=(int)$r['revision'];$r['permissions']=json_decode($r['permissions'],true);$r['editable']=!$r['builtin'];try{zrmm_access_check_ceiling($user,$r['permissions']);}catch(Throwable $e){$r['editable']=false;}}unset($r);
        zrmm_session_schema($pdo);
        $members=$pdo->query('SELECT u.id,u.first_name,u.last_name,u.mobile,u.city,u.gender,u.role,u.is_active,u.last_seen_at,COALESCE(m.role_id,r.id) AS access_role_id FROM users u LEFT JOIN access_user_roles m ON m.user_id=u.id LEFT JOIN access_roles r ON BINARY r.code=BINARY u.role ORDER BY u.id DESC')->fetchAll();
        foreach($members as &$m){$m['id']=(int)$m['id'];$m['access_role_id']=(int)$m['access_role_id'];$m['is_active']=(bool)$m['is_active'];$m['online']=zrmm_user_online($m);$m['last_seen_label']=$m['last_seen_at']?to_jalali_string($m['last_seen_at']):'—';}unset($m);
        echo json_encode(['ok'=>true,'roles'=>$roles,'members'=>$members,'sections'=>zrmm_access_sections(),'can_edit'=>zrmm_access_level($user,$scope)>=2,'user_id'=>(int)$user['id'],'ceiling'=>$user['_access']],JSON_UNESCAPED_UNICODE|JSON_THROW_ON_ERROR);exit;
    }
    if($_SERVER['REQUEST_METHOD']!=='POST')throw new RuntimeException('روش درخواست مجاز نیست.',405);
    if(!$token||!hash_equals($token,(string)($_SERVER['HTTP_X_CSRF_TOKEN']??'')))throw new RuntimeException('اعتبار درخواست منقضی شده است.',403);
    if((int)($_SERVER['CONTENT_LENGTH']??0)>32768)throw new RuntimeException('درخواست بیش از حد بزرگ است.',413);
    $v=json_decode((string)file_get_contents('php://input'),true);if(!is_array($v))throw new RuntimeException('درخواست معتبر نیست.',400);
    $action=(string)($v['action']??'');
    if(!in_array($action,$usersView?['user_save','user_delete','assign']:['role_save','role_delete'],true))throw new RuntimeException('عملیات معتبر نیست.',400);
    ensure_audit_logs_table($pdo);
    $pdo->beginTransaction();
    if($action==='role_save'){
        $id=(int)($v['id']??0);$name=zrmm_access_name($v['name']??'');$p=zrmm_access_permissions($v['permissions']??null);zrmm_access_check_ceiling($user,$p);
        if($id){
            $s=$pdo->prepare('SELECT * FROM access_roles WHERE id=? FOR UPDATE');$s->execute([$id]);$r=$s->fetch();
            if(!$r)throw new RuntimeException('نقش پیدا نشد.',404);if($r['builtin'])throw new RuntimeException('نقش‌های پایه قابل تغییر نیستند؛ یک نقش جدید بسازید.',403);
            zrmm_access_check_ceiling($user,json_decode($r['permissions'],true));
            if((int)$r['revision']!==(int)($v['revision']??0))throw new RuntimeException('نقش همزمان تغییر کرده است؛ فهرست را تازه کنید.',409);
            $s=$pdo->prepare('SELECT user_id FROM access_user_roles WHERE role_id=? AND user_id=?');$s->execute([$id,(int)$user['id']]);
            if($s->fetch()&&$p!==json_decode($r['permissions'],true))throw new RuntimeException('مجوزهای نقش حساب فعلی از همین حساب قابل تغییر نیست.',403);
            $pdo->prepare('UPDATE access_roles SET name=?,permissions=?,revision=revision+1 WHERE id=?')->execute([$name,json_encode($p),$id]);
        }else{
            $pdo->prepare('INSERT INTO access_roles(code,name,permissions) VALUES(?,?,?)')->execute(['custom_'.bin2hex(random_bytes(12)),$name,json_encode($p)]);$id=(int)$pdo->lastInsertId();
        }
        $label='ذخیره نقش';$details=['role_id'=>$id,'name'=>$name,'permissions'=>$p];
    }elseif($action==='role_delete'){
        $id=(int)($v['id']??0);$s=$pdo->prepare('SELECT * FROM access_roles WHERE id=? FOR UPDATE');$s->execute([$id]);$r=$s->fetch();
        if(!$r)throw new RuntimeException('نقش پیدا نشد.',404);if($r['builtin'])throw new RuntimeException('نقش‌های پایه قابل حذف نیستند.',403);zrmm_access_check_ceiling($user,json_decode($r['permissions'],true));
        $s=$pdo->prepare('SELECT user_id FROM access_user_roles WHERE role_id=? FOR UPDATE');$s->execute([$id]);$ids=array_map('intval',$s->fetchAll(PDO::FETCH_COLUMN));
        if(in_array((int)$user['id'],$ids,true))throw new RuntimeException('حذف نقش حساب فعلی مجاز نیست.',403);
        if($ids){$replacement=(int)($v['replacement_id']??0);$s=$pdo->prepare('SELECT * FROM access_roles WHERE id=? FOR UPDATE');$s->execute([$replacement]);$next=$s->fetch();if(!$next||$replacement===$id||$next['code']==='admin_main')throw new RuntimeException('برای اعضا یک نقش جایگزین انتخاب کنید.',400);zrmm_access_check_ceiling($user,json_decode($next['permissions'],true));$pdo->prepare('UPDATE users u JOIN access_user_roles m ON m.user_id=u.id SET u.role=? WHERE m.role_id=?')->execute([$next['builtin']?$next['code']:'user',$id]);$pdo->prepare('UPDATE access_user_roles SET role_id=? WHERE role_id=?')->execute([$replacement,$id]);}
        $pdo->prepare('DELETE FROM access_roles WHERE id=?')->execute([$id]);$label='حذف نقش';$details=['role_id'=>$id,'members'=>count($ids)];
    }else{
        $id=(int)($v['id']??0);$target=null;
        if($id){$s=$pdo->prepare('SELECT * FROM users WHERE id=? FOR UPDATE');$s->execute([$id]);$target=$s->fetch();if(!$target)throw new RuntimeException('کاربر پیدا نشد.',404);if($target['role']==='admin_main')throw new RuntimeException('مدیریت حساب مدیر اصلی از پنل مدیر اصلی انجام می‌شود.',403);$attached=zrmm_access_attach($pdo,$target);zrmm_access_check_ceiling($user,$attached['_access']);}
        if($action==='user_delete'){
            if(!$target||$id===(int)$user['id'])throw new RuntimeException('حذف این حساب مجاز نیست.',403);
            $pdo->prepare('DELETE FROM access_user_roles WHERE user_id=?')->execute([$id]);$pdo->prepare('DELETE FROM users WHERE id=?')->execute([$id]);$label='حذف کاربر';$details=['user_id'=>$id];
        }else{
            $roleId=(int)($v['role_id']??0);$s=$pdo->prepare('SELECT * FROM access_roles WHERE id=? FOR UPDATE');$s->execute([$roleId]);$role=$s->fetch();
            if(!$role||$role['code']==='admin_main')throw new RuntimeException('نقش انتخاب‌شده مجاز نیست.',403);zrmm_access_check_ceiling($user,json_decode($role['permissions'],true));
            if($id===(int)$user['id'])throw new RuntimeException('نقش و وضعیت حساب فعلی از همین بخش قابل تغییر نیست.',403);
            if($action==='user_save'){
                $first=zrmm_access_name($v['first_name']??'',80);$last=zrmm_access_name($v['last_name']??'',80);$city=zrmm_access_name($v['city']??'',80);$gender=$v['gender']??'';$mobile=sanitize_mobile((string)($v['mobile']??''));$active=$v['is_active']??true;
                if(!in_array($gender,['مرد','زن'],true)||!preg_match('/^09[0-9]{9}$/D',$mobile)||!is_bool($active))throw new RuntimeException('شماره موبایل یا مشخصات کاربر معتبر نیست.',400);
                $s=$pdo->prepare('SELECT id FROM users WHERE mobile=? AND id<>?');$s->execute([$mobile,$id]);if($s->fetch())throw new RuntimeException('این شماره موبایل قبلاً ثبت شده است.',409);
                // Custom roles keep the basic user classification; permissions are resolved server-side on every request.
                $base=$role['builtin']?$role['code']:'user';
                if($target)$pdo->prepare('UPDATE users SET first_name=?,last_name=?,city=?,gender=?,mobile=?,is_active=?,role=? WHERE id=?')->execute([$first,$last,$city,$gender,$mobile,(int)$active,$base,$id]);
                else{[$jy,$jm,$jd]=gregorian_to_jalali((int)date('Y'),(int)date('m'),(int)date('d'));$pdo->prepare('INSERT INTO users(first_name,last_name,city,gender,mobile,is_active,role,created_at,created_at_jalali) VALUES(?,?,?,?,?,?,?,NOW(),?)')->execute([$first,$last,$city,$gender,$mobile,(int)$active,$base,sprintf('%04d/%02d/%02d',$jy,$jm,$jd)]);$id=(int)$pdo->lastInsertId();}
            }elseif(!$target)throw new RuntimeException('کاربر پیدا نشد.',404);
            // Assign also updates the legacy classification to avoid inherited administrator checks on old routes.
            $pdo->prepare('UPDATE users SET role=? WHERE id=?')->execute([$role['builtin']?$role['code']:'user',$id]);
            $pdo->prepare('INSERT INTO access_user_roles(user_id,role_id) VALUES(?,?) ON DUPLICATE KEY UPDATE role_id=VALUES(role_id)')->execute([$id,$roleId]);
            $label=$action==='assign'?'اختصاص نقش':($target?'ویرایش کاربر':'افزودن کاربر');$details=['user_id'=>$id,'role_id'=>$roleId];
        }
    }
    // The legacy audit helper executes CREATE TABLE, which would implicitly commit this transaction in MySQL.
    $now=date('Y-m-d H:i:s');
    $pdo->prepare('INSERT INTO audit_logs(actor_user_id,actor_name,scope,action,target,details,created_at,created_at_jalali) VALUES(?,?,?,?,?,?,?,?)')->execute([(int)$user['id'],audit_full_name($user),'مدیریت دسترسی‌ها',$label,'',json_encode($details,JSON_UNESCAPED_UNICODE),$now,to_jalali_string($now)]);
    $pdo->commit();echo json_encode(['ok'=>true],JSON_UNESCAPED_UNICODE);
}catch(Throwable $e){if($pdo->inTransaction())$pdo->rollBack();$code=(int)$e->getCode();http_response_code($code>=400&&$code<=599?$code:500);if($code<400||$code>599)error_log('Access management failed: '.$e->getMessage());echo json_encode(['error'=>$code>=400&&$code<=599?$e->getMessage():'عملیات مدیریت دسترسی انجام نشد.'],JSON_UNESCAPED_UNICODE);}
