<?php
declare(strict_types=1);
require_once __DIR__ . '/recordings-lib.php';
header('Content-Type: application/json; charset=utf-8');
header('Cache-Control: private, no-store');
try {
    if ($_SERVER['REQUEST_METHOD'] === 'GET') {
        $payload = ['action' => ($_GET['settings'] ?? '') === '1' ? 'settings_read' : 'list'];
    } elseif ($_SERVER['REQUEST_METHOD'] === 'POST') {
        if ($recordingsCsrf === '' || !hash_equals($recordingsCsrf, (string)($_SERVER['HTTP_X_CSRF_TOKEN'] ?? '')))
            throw new RuntimeException('اعتبار درخواست منقضی شده است. صفحه را تازه کنید.', 403);
        if ((int)($_SERVER['CONTENT_LENGTH'] ?? 0) > 16384) throw new RuntimeException('درخواست بیش از حد بزرگ است.', 413);
        $payload = json_decode((string)file_get_contents('php://input'), true);
        if (!is_array($payload) || !in_array($payload['action'] ?? '', ['bulk','pin','unpin','visibility','settings','retry','delete','organize',
            'folder_create','folder_rename','folder_delete','tag_create','tag_rename','tag_delete'], true))
            throw new RuntimeException('درخواست معتبر نیست.', 400);
        if (isset($payload['declared_at_local'])) {
            $date = DateTimeImmutable::createFromFormat('!Y-m-d\TH:i', (string)$payload['declared_at_local'], new DateTimeZone('Asia/Tehran'));
            if (!$date || $date->format('Y-m-d\TH:i') !== $payload['declared_at_local']) throw new RuntimeException('تاریخ و ساعت معتبر نیست.', 400);
            $payload['declared_at'] = $date->getTimestamp(); unset($payload['declared_at_local']);
        }
        $scope = ($payload['action'] ?? '') === 'settings' ? 'recordings_settings' : 'archive';
        if (zrmm_access_level($recordingsUser, $scope) < 2) throw new RuntimeException('اجازهٔ ویرایش این بخش را ندارید.', 403);
    } else throw new RuntimeException('روش درخواست مجاز نیست.', 405);
    $result = zrmm_recordings_request($payload);
    if ($_SERVER['REQUEST_METHOD'] === 'POST') {
        $labels = ['bulk'=>'عملیات گروهی آرشیو','pin'=>'ذخیره نهایی ضبط','unpin'=>'تبدیل ضبط به موقت','delete'=>'حذف ضبط','organize'=>'پوشه و برچسب ضبط',
            'visibility'=>'نمایش ضبط به کاربران','settings'=>'تنظیمات ضبط','retry'=>'بازسازی ضبط',
            'folder_create'=>'ساخت پوشه','folder_rename'=>'ویرایش پوشه','folder_delete'=>'حذف پوشه',
            'tag_create'=>'ساخت برچسب','tag_rename'=>'ویرایش برچسب','tag_delete'=>'حذف برچسب'];
        $details = array_intersect_key($payload, array_flip(['id','ids','mode','name','title','folder_id','tags','visible']));
        try { add_audit_log(get_pdo(), $recordingsUser, 'آرشیو ضبط‌ها', $labels[$payload['action']] ?? 'مدیریت ضبط', (string)($payload['id'] ?? $result['id'] ?? ''), $details); }
        catch (Throwable $auditError) { error_log('Recording operation completed; audit mirror unavailable'); }
    }
    echo json_encode($result, JSON_UNESCAPED_UNICODE | JSON_THROW_ON_ERROR);
} catch (Throwable $error) {
    $status = (int)$error->getCode(); http_response_code($status >= 400 && $status <= 599 ? $status : 503);
    echo json_encode(['error' => $error->getMessage()], JSON_UNESCAPED_UNICODE | JSON_INVALID_UTF8_SUBSTITUTE);
}
