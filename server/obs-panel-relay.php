<?php
declare(strict_types=1);

function obs_panel_origin_request(string $route, ?array $payload = null): array
{
    $secrets = json_decode((string)file_get_contents(dirname(__DIR__, 2) . '/secure/studio-control.json'), true);
    if (!is_array($secrets) || empty($secrets['control_token'])) {
        throw new RuntimeException('تنظیمات کنترل فرستنده در دسترس نیست.');
    }
    $options = [
        'timeout' => 5,
        'ignore_errors' => true,
        'method' => $payload === null ? 'GET' : 'POST',
        'header' => "Content-Type: application/json\r\nAuthorization: Bearer " . $secrets['control_token'] . "\r\n",
    ];
    if ($payload !== null) $options['content'] = json_encode($payload, JSON_UNESCAPED_UNICODE);
    $body = @file_get_contents('http://127.0.0.1:18742/' . $route, false, stream_context_create(['http' => $options]));
    $result = $body === false ? null : json_decode($body, true);
    if (!is_array($result)) throw new RuntimeException('ارتباط با فرستندهٔ ویندوز برقرار نشد.');
    if (isset($result['error'])) throw new RuntimeException((string)$result['error']);
    return $result;
}

function obs_panel_relay(string $action, string $method): bool
{
    $sender = obs_panel_origin_request('api/video-sources');
    if (isset($_GET['id'])) {
        $id = $_GET['id'];
        if ($method !== 'GET' || !is_string($id) || !preg_match('/^[1-9][0-9]{0,17}$/D', $id)) {
            obs_panel_response(['ok' => false, 'message' => 'شمارهٔ فرمان معتبر نیست.'], 400);
        }
        $command = obs_panel_origin_request('api/command?id=' . $id);
        if (($command['action'] ?? '') !== 'obs-panel') {
            obs_panel_response(['ok' => false, 'message' => 'فرمان کنترل OBS پیدا نشد.'], 404);
        }
        if (($command['client_id'] ?? null) !== ($sender['client_id'] ?? null) ||
            (is_array($sender['inventory'] ?? null) && ($sender['inventory']['kind'] ?? '') !== 'obs')) {
            throw new RuntimeException('فرستنده یا سورس تصویر تغییر کرده است. فهرست را دوباره دریافت کنید.');
        }
        if ($command['state'] === 'done') {
            $data = $command['response'] ?? [];
            if (($data['ok'] ?? false) !== true || !isset($data['scene'], $data['scenes'], $data['items'])) {
                throw new RuntimeException('پاسخ فهرست OBS معتبر نیست.');
            }
            obs_panel_response($data);
        }
        if ($command['state'] === 'pending') {
            obs_panel_response(['ok' => true, 'pending' => true, 'id' => (int)$id], 202);
        }
        throw new RuntimeException($command['result'] ?: 'برنامهٔ ویندوز پاسخ فرمان OBS را تأیید نکرد. دوباره تلاش کنید.');
    }
    if (is_array($sender['inventory'] ?? null) && ($sender['inventory']['kind'] ?? '') !== 'obs') {
        throw new RuntimeException('سورس تصویر جاری OBS نیست.');
    }
    if (($sender['obs_panel_version'] ?? 0) !== 1) return false;
    if (empty($sender['online'])) throw new RuntimeException('برنامهٔ ویندوز آنلاین نیست.');
    $payload = ['action' => $action];
    if ($action !== 'status') {
        foreach (['program', 'scene'] as $name) {
            $value = $_POST[$name] ?? null;
            if (!is_string($value) || $value === '' || strlen($value) > 4096) {
                throw new InvalidArgumentException('نام صحنه معتبر نیست.');
            }
            $payload[$name] = $value;
        }
    }
    if ($action === 'source' || $action === 'camera') {
        $id = filter_var($_POST['id'] ?? null, FILTER_VALIDATE_INT);
        $name = $_POST['name'] ?? null;
        if ($id === false || $id === null || $id < 0 || !is_string($name) || $name === '' || strlen($name) > 4096) {
            throw new InvalidArgumentException('سورس انتخاب‌شده معتبر نیست.');
        }
        $payload['id'] = $id;
        $payload['name'] = $name;
    }
    if ($action === 'source') {
        $enabled = $_POST['enabled'] ?? null;
        if (!in_array($enabled, ['0', '1'], true)) throw new InvalidArgumentException('وضعیت سورس نامعتبر است.');
        $payload['enabled'] = $enabled === '1';
    }
    $command = obs_panel_origin_request('api/command', [
        'action' => 'obs-panel', 'client_id' => $sender['client_id'], 'payload' => $payload,
    ]);
    obs_panel_response(['ok' => true, 'pending' => true, 'id' => $command['id']], 202);
    return true;
}
