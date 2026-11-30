<?php
declare(strict_types=1);
require_once __DIR__ . '/studio-admin.php';
session_write_close();
$manifest = json_decode(studio_admin_request('releases/latest.json'), true);
$filename = (string)($manifest['filename'] ?? '');
if (!preg_match('/\AZRMM-Studio-[0-9.]+-Setup\.exe\z/', $filename)) {
    http_response_code(503);
    exit('نسخهٔ نصب‌کننده در دسترس نیست.');
}
$context = stream_context_create(['http' => [
    'timeout' => 30,
    'header' => "Authorization: Bearer " . $studioAdminSecrets['control_token'] . "\r\n",
]]);
$stream = @fopen('http://127.0.0.1:18742/releases/' . $filename, 'rb', false, $context);
if ($stream === false) {
    http_response_code(503);
    exit('دریافت نصب‌کننده ناموفق بود.');
}
header('Content-Type: application/octet-stream');
header('Content-Disposition: attachment; filename="' . $filename . '"');
foreach (stream_get_meta_data($stream)['wrapper_data'] ?? [] as $line) {
    if (preg_match('/^Content-Length:\s*(\d+)$/i', $line, $match)) header('Content-Length: ' . $match[1]);
}
fpassthru($stream);
fclose($stream);
