<?php
declare(strict_types=1);
require_once __DIR__ . '/recordings-lib.php';
header('Content-Type: application/json; charset=utf-8');
header('Cache-Control: private, no-store');
try {
    if ($_SERVER['REQUEST_METHOD'] === 'GET') {
        $payload = ['action' => 'list'];
    } elseif ($_SERVER['REQUEST_METHOD'] === 'POST') {
        if ($recordingsCsrf === '' || !hash_equals($recordingsCsrf, (string)($_SERVER['HTTP_X_CSRF_TOKEN'] ?? '')))
            throw new RuntimeException('اعتبار درخواست منقضی شده است. صفحه را تازه کنید.', 403);
        if ((int)($_SERVER['CONTENT_LENGTH'] ?? 0) > 16384) throw new RuntimeException('درخواست بیش از حد بزرگ است.', 413);
        $payload = json_decode((string)file_get_contents('php://input'), true);
        if (!is_array($payload) || !in_array($payload['action'] ?? '', ['pin','unpin','visibility','settings','retry'], true))
            throw new RuntimeException('درخواست معتبر نیست.', 400);
        if (isset($payload['declared_at_local'])) {
            $date = DateTimeImmutable::createFromFormat('!Y-m-d\TH:i', (string)$payload['declared_at_local'], new DateTimeZone('Asia/Tehran'));
            if (!$date || $date->format('Y-m-d\TH:i') !== $payload['declared_at_local']) throw new RuntimeException('تاریخ و ساعت معتبر نیست.', 400);
            $payload['declared_at'] = $date->getTimestamp(); unset($payload['declared_at_local']);
        }
    } else throw new RuntimeException('روش درخواست مجاز نیست.', 405);
    echo json_encode(zrmm_recordings_request($payload), JSON_UNESCAPED_UNICODE | JSON_THROW_ON_ERROR);
} catch (Throwable $error) {
    $status = (int)$error->getCode(); http_response_code($status >= 400 && $status <= 599 ? $status : 503);
    echo json_encode(['error' => $error->getMessage()], JSON_UNESCAPED_UNICODE | JSON_INVALID_UTF8_SUBSTITUTE);
}
