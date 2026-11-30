<?php
declare(strict_types=1);

function zrmm_push_request(string $route, ?array $body = null): array {
    $file = dirname(__DIR__, 2) . '/secure/push-control.json';
    $credentials = json_decode((string)@file_get_contents($file), true);
    if (!is_array($credentials) || empty($credentials['token'])) throw new RuntimeException('سرویس اعلان آماده نیست.');
    $options = ['timeout' => 8, 'ignore_errors' => true, 'method' => $body === null ? 'GET' : 'POST',
        'header' => "Content-Type: application/json\r\nAuthorization: Bearer " . $credentials['token'] . "\r\n"];
    if ($body !== null) $options['content'] = json_encode($body);
    $data = @file_get_contents('http://127.0.0.1:18743/' . $route, false, stream_context_create(['http' => $options]));
    $status = 0;
    foreach ($http_response_header ?? [] as $header) {
        if (preg_match('~^HTTP/\S+\s+(\d+)~', $header, $match)) $status = (int)$match[1];
    }
    $result = $data === false ? null : json_decode($data, true);
    if ($status !== 200 || !is_array($result)) throw new RuntimeException('ارتباط با سرویس اعلان انجام نشد.');
    return $result;
}
