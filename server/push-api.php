<?php
declare(strict_types=1);
require_once __DIR__ . '/push-client.php';
header('Content-Type: application/json; charset=utf-8');
header('Cache-Control: private, no-store');
header('X-Content-Type-Options: nosniff');
if (session_status() !== PHP_SESSION_ACTIVE) session_start(['cookie_secure' => true, 'cookie_httponly' => true, 'cookie_samesite' => 'Lax', 'use_strict_mode' => true]);
if (empty($_SESSION['zrmm_push_csrf'])) $_SESSION['zrmm_push_csrf'] = bin2hex(random_bytes(32));
$csrf = $_SESSION['zrmm_push_csrf'];
session_write_close();
try {
    $method = $_SERVER['REQUEST_METHOD'];
    if ($method === 'GET') {
        $config = zrmm_push_request('public-config');
        $config['csrf'] = $csrf;
        echo json_encode($config, JSON_UNESCAPED_UNICODE);
        exit;
    }
    if ($method !== 'POST') { http_response_code(405); exit('{"error":"Method not allowed"}'); }
    $origin = $_SERVER['HTTP_ORIGIN'] ?? '';
    if (!in_array($origin, ['https://www.zrmm.ir', 'https://zrmm.ir'], true) ||
        !hash_equals($csrf, (string)($_SERVER['HTTP_X_CSRF_TOKEN'] ?? ''))) {
        http_response_code(403);exit('{"error":"Invalid request origin or token"}');
    }
    $length = (int)($_SERVER['CONTENT_LENGTH'] ?? 0);
    if ($length <= 0 || $length > 8192) { http_response_code(413); exit('{"error":"Invalid request size"}'); }
    $body = json_decode((string)file_get_contents('php://input'), true);
    if (!is_array($body) || !isset($body['subscription'])) { http_response_code(400);exit('{"error":"Invalid subscription"}'); }
    $operation = $body['operation'] ?? 'subscribe';
    if (!in_array($operation, ['subscribe', 'unsubscribe'], true)) { http_response_code(400);exit('{"error":"Invalid operation"}'); }
    $result = zrmm_push_request($operation, ['subscription' => $body['subscription'],
        'client' => hash('sha256', (string)($_SERVER['REMOTE_ADDR'] ?? 'unknown'))]);
    echo json_encode($result);
} catch (Throwable $error) {
    http_response_code(503);
    echo json_encode(['error' => 'ثبت اعلان انجام نشد؛ چند لحظه بعد دوباره تلاش کنید.'], JSON_UNESCAPED_UNICODE);
}
