<?php
declare(strict_types=1);
require_once __DIR__ . '/studio-admin.php';
session_write_close();
try {
    $inventory = null;
    $id = (string)($_GET['id'] ?? '');
    if (isset($_GET['first']) || isset($_GET['second']) || ($_GET['data'] ?? '') === '1') {
        $inventory = json_decode(studio_admin_request('api/cameras'), true);
        if (!is_array($inventory) || !isset($inventory['cameras'])) throw new RuntimeException('Invalid camera inventory');
        if (($_GET['data'] ?? '') === '1') {
            header('Content-Type: application/json; charset=utf-8');
            echo json_encode($inventory, JSON_UNESCAPED_UNICODE); exit;
        }
        $id = (string)($inventory['cameras'][isset($_GET['second']) ? 1 : 0]['id'] ?? '');
    }
    if (!preg_match('/^[a-f0-9]{32}$/D', $id)) {
        http_response_code(404); exit('دوربینی در کلاینت تعریف نشده است.');
    }
    if (($_GET['original'] ?? '') === '1') {
        $camera = json_decode(studio_admin_request('api/camera-original?id=' . $id), true);
        if (!is_array($camera) || empty($camera['Url']) || isset($camera['error'])) throw new RuntimeException('Camera unavailable');
        $url = trim((string)($camera['OriginalUrl'] ?? '')) ?: (string)$camera['Url'];
        $parts = parse_url($url);
        if (!is_array($parts) || !in_array($parts['scheme'] ?? '', ['http', 'https'], true) || empty($parts['host']) || isset($parts['user']) || isset($parts['pass']))
            throw new RuntimeException('Invalid camera URL');
        $cameraReferer = $parts['scheme'] . '://' . $parts['host'] . (isset($parts['port']) ? ':' . $parts['port'] : '') . '/index.html?lang=en';
        $curl = curl_init($url); $body = '';
        curl_setopt_array($curl, [CURLOPT_CONNECTTIMEOUT => 4, CURLOPT_TIMEOUT => 12, CURLOPT_FOLLOWLOCATION => false,
            CURLOPT_PROTOCOLS => CURLPROTO_HTTP | CURLPROTO_HTTPS, CURLOPT_HTTPAUTH => CURLAUTH_ANY,
            CURLOPT_USERPWD => (string)($camera['Username'] ?? '') . ':' . (string)($camera['Password'] ?? ''),
            CURLOPT_REFERER => $cameraReferer,
            CURLOPT_HTTPHEADER => ['Accept: image/jpeg,image/png', 'Cache-Control: no-cache'],
            CURLOPT_WRITEFUNCTION => static function ($handle, string $chunk) use (&$body): int {
                if (strlen($body) + strlen($chunk) > 8 * 1024 * 1024) return 0;
                $body .= $chunk; return strlen($chunk);
            }]);
        $ok = curl_exec($curl); $status = (int)curl_getinfo($curl, CURLINFO_HTTP_CODE); curl_close($curl);
        $info = $ok !== false && $status >= 200 && $status < 300 ? @getimagesizefromstring($body) : false;
        if (!$info || !in_array($info['mime'] ?? '', ['image/jpeg', 'image/png'], true)) throw new RuntimeException('Camera did not return an image');
        header('Content-Type: ' . $info['mime']);
    } else {
        $options = ['http' => ['timeout' => 8, 'ignore_errors' => true,
            'header' => "Authorization: Bearer " . $studioAdminSecrets['control_token'] . "\r\n"]];
        $body = @file_get_contents('http://127.0.0.1:18742/api/camera-image?id=' . $id, false, stream_context_create($options));
        if ($body === false || strlen($body) > 30720 || substr($body, 0, 2) !== "\xff\xd8" || substr($body, -2) !== "\xff\xd9")
            throw new RuntimeException('Windows snapshot not ready');
        header('Content-Type: image/jpeg');
    }
    header('Content-Length: ' . strlen($body));
    header('Cache-Control: private, no-store');
    header('X-Content-Type-Options: nosniff');
    echo $body;
} catch (Throwable $error) {
    http_response_code(503); header('Content-Type: text/plain; charset=utf-8');
    echo 'تصویر آماده نیست؛ اتصال کلاینت ویندوزی و دوربین را بررسی کنید.';
}
