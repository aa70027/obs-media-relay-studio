<?php
declare(strict_types=1);

require_once __DIR__ . '/studio-admin.php';
header('Content-Type: application/json; charset=utf-8');

$csrf = (string)($_SESSION['obs_panel_csrf'] ?? '');
session_write_close();

function studio_sources_response(array $data, int $status = 200): void {
    http_response_code($status);
    echo json_encode($data, JSON_UNESCAPED_UNICODE | JSON_INVALID_UTF8_SUBSTITUTE);
    exit;
}

try {
    if ($_SERVER['REQUEST_METHOD'] === 'GET') {
        $id = $_GET['id'] ?? null;
        if ($id !== null && (!is_string($id) || !preg_match('/^[1-9][0-9]{0,17}$/D', $id))) {
            studio_sources_response(['error' => 'شمارهٔ فرمان معتبر نیست.'], 400);
        }
        echo studio_admin_request($id === null ? 'api/video-sources' : 'api/command?id=' . $id);
        exit;
    }
    if ($_SERVER['REQUEST_METHOD'] !== 'POST') {
        studio_sources_response(['error' => 'روش درخواست مجاز نیست.'], 405);
    }
    $submitted = $_POST['csrf'] ?? null;
    if ($csrf === '' || !is_string($submitted) || !hash_equals($csrf, $submitted)) {
        studio_sources_response(['error' => 'اعتبار درخواست منقضی شده است. صفحه را تازه کنید.'], 403);
    }
    $source = $_POST['source_id'] ?? null;
    $client = $_POST['client_id'] ?? null;
    if (!is_string($source) || !is_string($client) || !preg_match('/^[a-f0-9]{32}$/D', $source) ||
        !preg_match('/^[a-f0-9]{32}$/D', $client)) {
        studio_sources_response(['error' => 'سورس یا فرستنده معتبر نیست.'], 400);
    }
    echo studio_admin_request('api/command', ['action' => 'video-source', 'client_id' => $client, 'source_id' => $source]);
} catch (Throwable $error) {
    studio_sources_response(['error' => 'سرویس کنترل فرستنده در دسترس نیست.'], 503);
}
