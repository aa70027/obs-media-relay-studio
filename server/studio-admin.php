<?php
declare(strict_types=1);
require_once __DIR__ . '/config.php';
require_once __DIR__ . '/db.php';
require_once __DIR__ . '/helpers.php';
require_once __DIR__ . '/auth.php';
$studioAdminUser = require_login(get_pdo());
if (!is_admin($studioAdminUser)) {
    http_response_code(403);
    exit('دسترسی مدیریت لازم است.');
}
$studioAdminSecrets = json_decode((string)file_get_contents(dirname(__DIR__, 2) . '/secure/studio-control.json'), true);
if (!is_array($studioAdminSecrets)) {
    http_response_code(503);
    exit('تنظیمات سرویس در دسترس نیست.');
}
header('Cache-Control: private, no-store');
function studio_admin_request(string $route, ?array $payload = null): string {
    global $studioAdminSecrets;
    $options = [
        'timeout' => 8,
        'ignore_errors' => true,
        'method' => $payload === null ? 'GET' : 'POST',
        'header' => "Content-Type: application/json\r\nAuthorization: Bearer " .
                    $studioAdminSecrets['control_token'] . "\r\n",
    ];
    if ($payload !== null) $options['content'] = json_encode($payload);
    $data = @file_get_contents('http://127.0.0.1:18742/' . $route, false,
        stream_context_create(['http' => $options]));
    if ($data === false) throw new RuntimeException('سرویس استریم پاسخ نداد.');
    return $data;
}
