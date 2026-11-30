<?php
declare(strict_types=1);

require_once __DIR__ . '/config.php';
require_once __DIR__ . '/db.php';
require_once __DIR__ . '/helpers.php';
require_once __DIR__ . '/auth.php';
require_login(get_pdo());
if (session_status() === PHP_SESSION_ACTIVE) {
    session_write_close();
}

$file = (string)($_GET['file'] ?? 'radio.m3u8');
if (!preg_match('/\A(?:radio(?:-d[0-9]+)?\.m3u8|radio-[0-9]+\.ts)\z/', $file)) {
    http_response_code(404);
    exit;
}
$context = stream_context_create(['http' => ['timeout' => 4]]);
$content = @file_get_contents('http://127.0.0.1:18742/media/' . $file, false, $context);
if ($content === false) {
    http_response_code(503);
    exit;
}
if (substr($file, -5) === '.m3u8') {
    header('Content-Type: application/vnd.apple.mpegurl');
    header('Cache-Control: no-store');
    echo preg_replace('/^radio-([0-9]+)\.ts$/m', 'radio-studio-stream.php?file=radio-$1.ts', $content);
} else {
    header('Content-Type: video/mp2t');
    header('Cache-Control: private, max-age=3600');
    echo $content;
}
