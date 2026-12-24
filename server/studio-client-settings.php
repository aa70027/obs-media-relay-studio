<?php
declare(strict_types=1);
require_once __DIR__ . '/studio-admin.php';
header('Content-Type: application/json; charset=utf-8');
$csrf = (string)($_SESSION['zrmm_push_admin_csrf'] ?? '');
session_write_close();
try {
    $payload = null;
    if ($_SERVER['REQUEST_METHOD'] === 'POST') {
        $submitted = (string)($_SERVER['HTTP_X_CSRF_TOKEN'] ?? '');
        if ($csrf === '' || !hash_equals($csrf, $submitted)) {
            http_response_code(403);
            echo json_encode(['error' => 'اعتبار درخواست منقضی شده است. صفحه را تازه کنید.'], JSON_UNESCAPED_UNICODE);
            exit;
        }
        if ((int)($_SERVER['CONTENT_LENGTH'] ?? 0) > 196608) throw new RuntimeException('Request too large');
        $payload = json_decode((string)file_get_contents('php://input'), true);
        if (!is_array($payload)) throw new RuntimeException('Invalid request');
    } elseif ($_SERVER['REQUEST_METHOD'] !== 'GET') {
        http_response_code(405); exit;
    }
    $body = studio_admin_request('api/client-admin', $payload);
    $data = json_decode($body, true);
    if (!is_array($data)) throw new RuntimeException('Invalid response');
    if (isset($data['error'])) http_response_code(400);
    echo $body;
} catch (Throwable $error) {
    http_response_code(503);
    echo json_encode(['error' => 'ارتباط با سرویس تنظیمات کلاینت برقرار نشد.'], JSON_UNESCAPED_UNICODE);
}
