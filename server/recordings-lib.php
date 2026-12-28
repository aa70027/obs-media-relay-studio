<?php
declare(strict_types=1);
require_once __DIR__ . '/config.php';
require_once __DIR__ . '/db.php';
require_once __DIR__ . '/helpers.php';
require_once __DIR__ . '/auth.php';
$recordingsUser = isset($user) && is_array($user) ? $user : require_login(get_pdo());
if (session_status() === PHP_SESSION_ACTIVE && empty($_SESSION['zrmm_push_admin_csrf']))
    $_SESSION['zrmm_push_admin_csrf'] = bin2hex(random_bytes(32));
$recordingsCsrf = (string)($_SESSION['zrmm_push_admin_csrf'] ?? '');
if (session_status() === PHP_SESSION_ACTIVE) session_write_close();

function zrmm_recording_actor(): array {
    global $recordingsUser;
    $name = trim((string)($recordingsUser['first_name'] ?? '') . ' ' . (string)($recordingsUser['last_name'] ?? ''));
    return ['id' => (int)$recordingsUser['id'], 'name' => $name !== '' ? $name : 'کاربر ' . (int)$recordingsUser['id'],
            'role' => (string)$recordingsUser['role'],
            'archive_level' => zrmm_access_level($recordingsUser, 'archive'),
            'recordings_settings_level' => zrmm_access_level($recordingsUser, 'recordings_settings'),
            'access_custom' => !empty($recordingsUser['_access_custom'])];
}
function zrmm_recordings_request(array $payload): array {
    $secrets = json_decode((string)file_get_contents(dirname(__DIR__, 2) . '/secure/studio-control.json'), true);
    if (!is_array($secrets) || empty($secrets['control_token'])) throw new RuntimeException('سرویس آرشیو در دسترس نیست.', 503);
    $payload['actor'] = zrmm_recording_actor();
    $options = ['http' => ['timeout' => 12, 'ignore_errors' => true, 'method' => 'POST',
        'header' => "Content-Type: application/json\r\nAuthorization: Bearer " . $secrets['control_token'] . "\r\n",
        'content' => json_encode($payload, JSON_UNESCAPED_UNICODE | JSON_THROW_ON_ERROR)]];
    $body = @file_get_contents('http://127.0.0.1:18742/api/recordings', false, stream_context_create($options));
    $status = isset($http_response_header[0]) && preg_match('/\s(\d{3})\s/', $http_response_header[0], $match) ? (int)$match[1] : 503;
    $result = $body !== false ? json_decode($body, true) : null;
    if (!is_array($result)) throw new RuntimeException('ارتباط با سرویس آرشیو برقرار نشد.', 503);
    if ($status >= 400) {
        $message = $status === 403 ? 'دسترسی به این بخش یا فایل مجاز نیست.' : ($status === 404 ? 'فایل در دسترس نیست.' : (string)($result['error'] ?? 'عملیات آرشیو ناموفق بود.'));
        throw new RuntimeException($message, $status);
    }
    return $result;
}
function zrmm_recording_navigation(): void {
    try {
        $data = zrmm_recordings_request(['action' => 'capabilities']);
        if (!empty($data['capabilities']['view'])) echo '<a class="btn ghost" href="/live/recordings.php">آرشیو ضبط‌ها</a>';
    } catch (Throwable $error) { /* Navigation remains available if the archive service is temporarily offline. */ }
}
