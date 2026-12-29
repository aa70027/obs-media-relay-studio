<?php
declare(strict_types=1);

const ZRMM_LOGIN_SECONDS = 30 * 86400;

function zrmm_cookie_options(int $expires): array {
    // The public site is HTTPS; TLS is terminated upstream of PHP on this deployment.
    return ['expires'=>$expires,'path'=>'/','secure'=>true,'httponly'=>true,'samesite'=>'Lax'];
}
function zrmm_start_session(): void {
    if(session_status()===PHP_SESSION_ACTIVE)return;
    ini_set('session.use_strict_mode','1');ini_set('session.use_only_cookies','1');
    $opts=zrmm_cookie_options(time()+ZRMM_LOGIN_SECONDS);unset($opts['expires']);$opts['lifetime']=ZRMM_LOGIN_SECONDS;
    session_set_cookie_params($opts);session_start();
}
function zrmm_session_schema(PDO $pdo): void {
    static $done=false;if($done)return;
    try{$pdo->query('SELECT last_seen_at FROM users LIMIT 0');}
    catch(PDOException $e){
        if($e->getCode()!=='42S22')throw $e;
        try{$pdo->exec('ALTER TABLE users ADD COLUMN last_seen_at DATETIME NULL DEFAULT NULL, ADD INDEX idx_users_last_seen(last_seen_at)');}
        catch(PDOException $race){if((int)($race->errorInfo[1]??0)!==1060)throw $race;}
    }
    try{$pdo->query('SELECT selector FROM web_login_tokens LIMIT 0');}
    catch(PDOException $e){
        if($e->getCode()!=='42S02')throw $e;
        $pdo->exec("CREATE TABLE IF NOT EXISTS web_login_tokens (
            selector CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL PRIMARY KEY,
            user_id INT UNSIGNED NOT NULL,
            token_hash CHAR(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
            expires_at BIGINT UNSIGNED NOT NULL,
            created_at BIGINT UNSIGNED NOT NULL,
            KEY idx_web_login_expiry(expires_at),KEY idx_web_login_user(user_id),
            CONSTRAINT fk_web_login_user FOREIGN KEY(user_id) REFERENCES users(id) ON DELETE CASCADE
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci");
    }
    $done=true;
}
function zrmm_parse_remember(string $cookie): ?array {
    return preg_match('/^([a-f0-9]{32}):([a-f0-9]{64})$/D',$cookie,$m)?['selector'=>$m[1],'token'=>$m[2]]:null;
}
function zrmm_clear_remember(PDO $pdo,string $cookie): void {
    zrmm_session_schema($pdo);$value=zrmm_parse_remember($cookie);
    if($value){$pdo->prepare('DELETE FROM web_login_tokens WHERE selector=? AND token_hash=?')->execute([$value['selector'],hash('sha256',$value['token'])]);}
    elseif(preg_match('/^[a-f0-9]{64}$/D',$cookie))$pdo->prepare('UPDATE users SET remember_token_hash=NULL,remember_token_expires_at=NULL WHERE remember_token_hash=?')->execute([hash('sha256',$cookie)]);
}
function zrmm_set_remember(PDO $pdo,int $id,?int $expires=null): void {
    zrmm_session_schema($pdo);$now=time();$expires=min($expires??($now+ZRMM_LOGIN_SECONDS),$now+ZRMM_LOGIN_SECONDS);
    if($expires<=$now)throw new RuntimeException('Login has expired');
    $previous=(string)($_COOKIE['remember_token']??'');
    // Replace this browser's own token only; another browser's login remains valid.
    if(zrmm_parse_remember($previous))zrmm_clear_remember($pdo,$previous);
    $selector=bin2hex(random_bytes(16));$token=bin2hex(random_bytes(32));
    $pdo->prepare('INSERT INTO web_login_tokens(selector,user_id,token_hash,expires_at,created_at) VALUES(?,?,?,?,?)')->execute([$selector,$id,hash('sha256',$token),$expires,$now]);
    setcookie('remember_token',$selector.':'.$token,zrmm_cookie_options($expires));
    $_COOKIE['remember_token']=$selector.':'.$token;$_SESSION['auth_expires_at']=$expires;
    // At most once per issuance; indexed expiry cleanup does not run on page polling.
    $pdo->prepare('DELETE FROM web_login_tokens WHERE expires_at<=?')->execute([$now]);
}
function zrmm_restore_remember(PDO $pdo): ?array {
    $cookie=(string)($_COOKIE['remember_token']??'');if($cookie==='')return null;
    zrmm_session_schema($pdo);$value=zrmm_parse_remember($cookie);$expires=0;$user=null;
    if($value){
        $stmt=$pdo->prepare('SELECT u.*,t.token_hash AS web_token_hash,t.expires_at AS web_token_expires FROM web_login_tokens t JOIN users u ON u.id=t.user_id WHERE t.selector=? AND t.expires_at>? AND u.is_active=1 LIMIT 1');
        $stmt->execute([$value['selector'],time()]);$row=$stmt->fetch();
        if($row&&hash_equals((string)$row['web_token_hash'],hash('sha256',$value['token']))){$expires=(int)$row['web_token_expires'];unset($row['web_token_hash'],$row['web_token_expires']);$user=$row;}
    }elseif(preg_match('/^[a-f0-9]{64}$/D',$cookie)){
        // Migrate an existing valid cookie without asking its owner to log in again.
        $stmt=$pdo->prepare('SELECT *,TIMESTAMPDIFF(SECOND,NOW(),remember_token_expires_at) AS remaining_seconds FROM users WHERE remember_token_hash=? AND remember_token_expires_at>NOW() AND is_active=1 LIMIT 1');
        $stmt->execute([hash('sha256',$cookie)]);$row=$stmt->fetch();
        if($row){$expires=time()+min(ZRMM_LOGIN_SECONDS,(int)$row['remaining_seconds']);unset($row['remaining_seconds']);$user=$row;}
    }
    if(!$user)return null;
    login_user($user);$_SESSION['auth_expires_at']=$expires;
    if(!$value)zrmm_set_remember($pdo,(int)$user['id'],$expires);
    return $user;
}
function zrmm_begin_login(array $user): void {
    start_session();
    if((int)($_SESSION['user_id']??0)!==(int)$user['id']){session_regenerate_id(true);unset($_SESSION['presence_written_at']);}
    $_SESSION['user_id']=(int)$user['id'];$_SESSION['role']=$user['role'];$_SESSION['auth_expires_at']=time()+ZRMM_LOGIN_SECONDS;
    if(isset($_COOKIE['zrmm_signed_out'])){setcookie('zrmm_signed_out','',zrmm_cookie_options(time()-3600));unset($_COOKIE['zrmm_signed_out']);}
}
function zrmm_logout(PDO $pdo): void {
    start_session();
    if(isset($_COOKIE['remember_token']))zrmm_clear_remember($pdo,(string)$_COOKIE['remember_token']);
    setcookie('remember_token','',zrmm_cookie_options(time()-3600));
    setcookie(session_name(),'',zrmm_cookie_options(time()-3600));
    setcookie('zrmm_signed_out','1',zrmm_cookie_options(time()+ZRMM_LOGIN_SECONDS));
    unset($_COOKIE['remember_token']);$_SESSION=[];session_destroy();
}
function zrmm_presence_bounds(?DateTimeImmutable $now=null): array {
    $now=($now??new DateTimeImmutable('now',new DateTimeZone('Asia/Tehran')))->setTimezone(new DateTimeZone('Asia/Tehran'));
    $cutoff=max($now->modify('-6 hours'),$now->setTime(0,0));
    return ['now'=>$now->format('Y-m-d H:i:s'),'cutoff'=>$cutoff->format('Y-m-d H:i:s')];
}
function zrmm_user_online(array $user,?DateTimeImmutable $now=null): bool {
    $b=zrmm_presence_bounds($now);$seen=(string)($user['last_seen_at']??'');
    return !empty($user['is_active'])&&$seen!==''&&$seen>=$b['cutoff']&&$seen<=$b['now'];
}
function zrmm_online_count(PDO $pdo,?DateTimeImmutable $now=null): int {
    zrmm_session_schema($pdo);$b=zrmm_presence_bounds($now);
    $stmt=$pdo->prepare('SELECT COUNT(*) FROM users WHERE is_active=1 AND last_seen_at>=? AND last_seen_at<=?');$stmt->execute([$b['cutoff'],$b['now']]);return (int)$stmt->fetchColumn();
}
function zrmm_touch_presence(PDO $pdo,array $user): string {
    zrmm_session_schema($pdo);$now=time();$b=zrmm_presence_bounds();
    $last=(int)($_SESSION['presence_written_at']??0);
    if($now-$last>=60||date('Y-m-d',$last)!==date('Y-m-d',$now)){
        $pdo->prepare('UPDATE users SET last_seen_at=? WHERE id=? AND is_active=1 AND (last_seen_at IS NULL OR last_seen_at<?)')->execute([$b['now'],(int)$user['id'],$b['now']]);
        $_SESSION['presence_written_at']=$now;
    }
    return $b['now'];
}
function zrmm_is_document_visit(): bool {
    $file=basename((string)($_SERVER['SCRIPT_FILENAME']??''));$dest=(string)($_SERVER['HTTP_SEC_FETCH_DEST']??'');
    if($dest!=='')return in_array($dest,['document','iframe'],true);
    // Polling, snapshots, downloads and media do not themselves create visits.
    return in_array($file,['index.php','live.php','radio.php','radio-temp.php','control.php','admin.php','finance.php','access.php','recordings.php','studio-control.php','snapshot.php','studio-traffic.php','access-denied.php'],true)
        && strpos((string)($_SERVER['HTTP_ACCEPT']??'text/html'),'text/html')!==false;
}
function zrmm_prepare_user(PDO $pdo,array $user): array {
    if(empty($user['is_active']))return $user;
    start_session();
    if(empty($_SESSION['auth_expires_at']))zrmm_set_remember($pdo,(int)$user['id']);
    elseif(empty($_COOKIE['remember_token']))zrmm_set_remember($pdo,(int)$user['id'],(int)$_SESSION['auth_expires_at']);
    if(zrmm_is_document_visit())zrmm_touch_presence($pdo,$user);
    // Each authenticated HTML page gets a heartbeat; JSON/binary responses stay untouched.
    static $buffer=false;
    if(!$buffer&&zrmm_is_document_visit()){$buffer=true;ob_start(static function($html){
        if(stripos($html,'</body>')===false)return $html;
        return str_replace('</body>','<script src="/live/assets/js/presence.js?v=1" defer></script></body>',$html);
    });}
    return $user;
}
