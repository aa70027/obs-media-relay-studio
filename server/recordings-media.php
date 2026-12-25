<?php
declare(strict_types=1);
require_once __DIR__ . '/recordings-lib.php';
header('Cache-Control: private, no-store');
try {
    $id = (string)($_GET['id'] ?? ''); $kind = (string)($_GET['kind'] ?? 'video');
    if (!preg_match('/^[a-f0-9]{32}$/D', $id) || !in_array($kind, ['video','audio'], true)) throw new RuntimeException('فایل معتبر نیست.', 400);
    $file = zrmm_recordings_request(['action' => 'resolve', 'id' => $id, 'kind' => $kind]);
    if (!preg_match('/^[a-f0-9]{32}\.(mp4|m4a)$/D', (string)($file['file'] ?? '')) ||
        !preg_match('/^ZRMM-[0-9-]+\.(mp4|m4a)$/D', (string)($file['name'] ?? ''))) throw new RuntimeException('فایل آماده نیست.', 503);
    header('Content-Type: ' . ($kind === 'video' ? 'video/mp4' : 'audio/mp4'));
    header('Content-Disposition: ' . (($_GET['download'] ?? '') === '1' ? 'attachment' : 'inline') . '; filename="' . $file['name'] . '"');
    header('X-Content-Type-Options: nosniff');
    header('X-Accel-Redirect: /__zrmm_recordings/' . $file['file']);
} catch (Throwable $error) {
    $status = (int)$error->getCode(); http_response_code($status >= 400 && $status <= 599 ? $status : 503);
    header('Content-Type: text/plain; charset=utf-8'); echo $error->getMessage();
}
