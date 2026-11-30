<?php
declare(strict_types=1);
require_once __DIR__ . '/studio-admin.php';
header('Content-Type: application/json; charset=utf-8');
try {
    if ($_SERVER['REQUEST_METHOD'] === 'GET') {
        $id = max(0, (int)($_GET['id'] ?? 0));
        echo studio_admin_request('api/command?id=' . $id);
        exit;
    }
    if ($_SERVER['REQUEST_METHOD'] !== 'POST' ||
        !hash_equals((string)($_SESSION['studio_radio_csrf'] ?? ''), (string)($_POST['csrf'] ?? '')) ||
        empty($_SESSION['studio_radio_csrf'])) {
        http_response_code(403);
        echo json_encode(['ok' => false, 'message' => 'اعتبار فرم کافی نیست. صفحه را تازه‌سازی کنید.'], JSON_UNESCAPED_UNICODE);
        exit;
    }
    $action = (string)($_POST['action'] ?? '');
    $data = json_decode(studio_admin_request('api/command', ['action' => $action]), true);
    if (empty($data['ok'])) {
        http_response_code(409);
        echo json_encode(['ok' => false, 'message' => $data['error'] ?? 'ارسال فرمان ناموفق بود.'], JSON_UNESCAPED_UNICODE);
        exit;
    }
    echo json_encode(['ok' => true, 'id' => $data['id'], 'message' => 'فرمان برای برنامهٔ ویندوز ارسال شد.'], JSON_UNESCAPED_UNICODE);
} catch (Throwable $error) {
    http_response_code(503);
    echo json_encode(['ok' => false, 'message' => $error->getMessage()], JSON_UNESCAPED_UNICODE);
}
