<?php
declare(strict_types=1);
require_once __DIR__.'/config.php';require_once __DIR__.'/db.php';require_once __DIR__.'/helpers.php';require_once __DIR__.'/auth.php';
$pdo=get_pdo();$user=require_login($pdo);header('Content-Type: application/json; charset=utf-8');header('Cache-Control: private, no-store');
if(($_SERVER['REQUEST_METHOD']??'')!=='POST'){http_response_code(405);exit('{"error":"Method not allowed"}');}
$origin=(string)($_SERVER['HTTP_ORIGIN']??'');$site=(string)($_SERVER['HTTP_SEC_FETCH_SITE']??'');
if(($_SERVER['HTTP_X_ZRMM_PRESENCE']??'')!=='1'||($origin!==''&&!in_array($origin,['https://www.zrmm.ir','https://zrmm.ir'],true))||in_array($site,['cross-site','none'],true)){
    http_response_code(403);exit('{"error":"Invalid presence request"}');
}
try{$seen=zrmm_touch_presence($pdo,$user);session_write_close();echo json_encode(['ok'=>true,'last_seen_at'=>$seen,'online_count'=>zrmm_online_count($pdo),'server_time'=>time()],JSON_UNESCAPED_UNICODE);}
catch(Throwable $e){if(session_status()===PHP_SESSION_ACTIVE)session_write_close();http_response_code(503);echo '{"error":"Presence temporarily unavailable"}';error_log('Presence update failed');}
