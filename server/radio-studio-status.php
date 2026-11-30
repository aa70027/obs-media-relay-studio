<?php
declare(strict_types=1);

header('Content-Type: application/json; charset=utf-8');
header('Cache-Control: no-store');
$context = stream_context_create(['http' => ['timeout' => 1]]);
$status = json_decode((string)@file_get_contents('http://127.0.0.1:18742/api/status', false, $context), true);
if (!is_array($status)) {
    http_response_code(503);
    echo json_encode(['ok' => false]);
    exit;
}
$audio = $status['audio'];
echo json_encode([
    'ok' => true,
    'playlist_exists' => !empty($status['segment_count']),
    'segment_count' => $status['segment_count'],
    'latest_segment' => $status['published_at'],
    'latest_segment_age_seconds' => $audio['last_received_age'],
    'services' => [
        'recording' => $audio['recording'],
        'uploading' => $status['connected'] && in_array($audio['state'], ['uploading', 'recording', 'waiting'], true),
    ],
]);
