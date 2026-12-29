<?php
declare(strict_types=1);
// Run against an authorized private staging copy. Creates and removes one QA-only user.
$root=$argv[1]??'';require $root.'/live/config.php';require $root.'/live/db.php';require $root.'/live/helpers.php';require $root.'/live/auth.php';
$pdo=get_pdo();zrmm_session_schema($pdo);start_session();$checks=0;$id=0;
function verify($ok,$label){global $checks;if(!$ok)throw new RuntimeException('Failed: '.$label);$checks++;}
try{
    $tz=new DateTimeZone('Asia/Tehran');
    foreach([['2026-12-28 15:00:00','2026-12-28 09:00:00'],['2026-12-28 02:00:00','2026-12-28 00:00:00'],['2026-12-29 00:00:00','2026-12-29 00:00:00']] as [$at,$cutoff]){
        $now=new DateTimeImmutable($at,$tz);verify(zrmm_presence_bounds($now)['cutoff']===$cutoff,'six hours clipped at midnight');
        verify(zrmm_user_online(['is_active'=>1,'last_seen_at'=>$cutoff],$now),'inclusive cutoff');
        verify(!zrmm_user_online(['is_active'=>1,'last_seen_at'=>(new DateTimeImmutable($cutoff,$tz))->modify('-1 second')->format('Y-m-d H:i:s')],$now),'older sample excluded');
        verify(!zrmm_user_online(['is_active'=>0,'last_seen_at'=>$at],$now),'disabled user excluded');
        verify(!zrmm_user_online(['is_active'=>1,'last_seen_at'=>$now->modify('+1 second')->format('Y-m-d H:i:s')],$now),'future sample excluded');
    }
    $o=zrmm_cookie_options(time()+ZRMM_LOGIN_SECONDS);verify(ZRMM_LOGIN_SECONDS===2592000&&$o['httponly']&&$o['samesite']==='Lax','30-day cookie options');
    $key=bin2hex(random_bytes(5));$mobile='09'.str_pad((string)random_int(0,999999999),9,'0',STR_PAD_LEFT);
    $pdo->prepare("INSERT INTO users(first_name,last_name,gender,mobile,city,role,is_active,last_login_at) VALUES(?,?,?,?,?,'user',1,'2020-01-01 01:02:03')")->execute(['QA_PRESENCE_'.$key,'QA','مرد',$mobile,'QA']);$id=(int)$pdo->lastInsertId();$u=get_user_by_id($pdo,$id);
    login_user($u);unset($_COOKIE['remember_token']);set_remember_token($pdo,$id);$first=$_COOKIE['remember_token'];$deadline=$_SESSION['auth_expires_at'];
    verify(abs($deadline-time()-2592000)<=2,'absolute token expiry is 30 days');
    unset($_COOKIE['remember_token']);set_remember_token($pdo,$id);$second=$_COOKIE['remember_token'];
    verify($first!==$second,'independent browser tokens');
    $_COOKIE['remember_token']=$first;$_SESSION=[];$restored=login_with_remember_token($pdo);verify((int)$restored['id']===$id,'first browser survives second login');verify($_SESSION['auth_expires_at']===$deadline,'restoring does not extend deadline');
    clear_remember_token($pdo,$first);verify(login_with_remember_token($pdo)===null,'logout token revoked');
    $_COOKIE['remember_token']=$second;verify((int)login_with_remember_token($pdo)['id']===$id,'other browser remains logged in');
    $secondParsed=zrmm_parse_remember($second);$pdo->prepare('UPDATE web_login_tokens SET expires_at=? WHERE selector=?')->execute([time()-1,$secondParsed['selector']]);verify(login_with_remember_token($pdo)===null,'expired token rejected');
    set_remember_token($pdo,$id);$pdo->prepare('UPDATE users SET is_active=0 WHERE id=?')->execute([$id]);verify(login_with_remember_token($pdo)===null,'disabled remembered user rejected');$pdo->prepare('UPDATE users SET is_active=1 WHERE id=?')->execute([$id]);
    $legacy=bin2hex(random_bytes(32));$pdo->prepare('UPDATE users SET remember_token_hash=?,remember_token_expires_at=DATE_ADD(NOW(),INTERVAL 1 DAY) WHERE id=?')->execute([hash('sha256',$legacy),$id]);$_COOKIE['remember_token']=$legacy;verify((int)login_with_remember_token($pdo)['id']===$id,'legacy cookie migration');verify(zrmm_parse_remember($_COOKIE['remember_token'])!==null,'legacy cookie exchanged');verify(abs($_SESSION['auth_expires_at']-time()-86400)<5,'legacy deadline preserved');
    unset($_SESSION['presence_written_at']);zrmm_touch_presence($pdo,$u);$seen=get_user_by_id($pdo,$id);verify($seen['last_seen_at']===zrmm_presence_bounds()['now'],'last visit recorded');verify($seen['last_login_at']==='2020-01-01 01:02:03','visit does not change last login');
    $now=new DateTimeImmutable('2026-12-28 01:00:00',$tz);$pdo->prepare('UPDATE users SET last_seen_at=? WHERE id=?')->execute(['2026-12-27 23:59:59',$id]);verify(!zrmm_user_online(get_user_by_id($pdo,$id),$now),'yesterday excluded at 01:00');
    $baseline=zrmm_online_count($pdo,$now);$pdo->prepare('UPDATE users SET last_seen_at=? WHERE id=?')->execute(['2026-12-28 00:00:00',$id]);verify(zrmm_online_count($pdo,$now)===$baseline+1,'SQL daily online count includes midnight');$pdo->prepare('UPDATE users SET last_seen_at=? WHERE id=?')->execute(['2026-12-27 23:59:59',$id]);verify(zrmm_online_count($pdo,$now)===$baseline,'SQL daily count excludes yesterday');
    $_SERVER['SCRIPT_FILENAME']='/live/live.php';$_SERVER['HTTP_ACCEPT']='text/html';verify(zrmm_is_document_visit(),'HTML visit detected');$_SERVER['SCRIPT_FILENAME']='/live/recordings-api.php';$_SERVER['HTTP_ACCEPT']='*/*';verify(!zrmm_is_document_visit(),'polling not a visit');$_SERVER['HTTP_SEC_FETCH_DEST']='image';verify(!zrmm_is_document_visit(),'snapshot not a visit');
    $_COOKIE['remember_token']=bin2hex(random_bytes(16)).':'.bin2hex(random_bytes(32));verify(login_with_remember_token($pdo)===null,'unknown token rejected');
    $_COOKIE['zrmm_signed_out']='1';$_SESSION['user_id']=$id;$_SESSION['auth_expires_at']=time()-1;verify(zrmm_original_current_user($pdo)===null,'expired session cannot outlive invalid remembered cookie');verify(!isset($_SESSION['user_id']),'expired session identity removed');unset($_COOKIE['zrmm_signed_out']);
    echo json_encode(['ok'=>true,'checks'=>$checks]),"\n";
}finally{
    if($id){$pdo->prepare('DELETE FROM users WHERE id=? AND first_name LIKE ?')->execute([$id,'QA_PRESENCE_%']);}
    $_SESSION=[];session_destroy();
}
