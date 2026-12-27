<?php
declare(strict_types=1);
require_once __DIR__ . '/studio-admin.php';
session_write_close();
header('Cache-Control: private, no-store');
header('X-Content-Type-Options: nosniff');
try {
    $body = studio_admin_request('api/input-preview-image');
    if (strlen($body) < 100 || strlen($body) > 30720 || substr($body, 0, 2) !== "\xff\xd8" || substr($body, -2) !== "\xff\xd9")
        throw new RuntimeException('Input preview unavailable');
    header('Content-Type: image/jpeg'); header('Content-Length: ' . strlen($body));
    echo $body;
} catch (Throwable $error) {
    http_response_code(503); header('Content-Type: text/plain; charset=utf-8');
    echo 'پیش‌نمایش آماده نیست؛ کلاینت ویندوزی را آپدیت کنید و پیش‌نمایش زندهٔ سورس انتخاب‌شده را فعال کنید.';
}
