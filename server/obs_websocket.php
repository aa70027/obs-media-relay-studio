<?php
declare(strict_types=1);

function obs_ws_read_exact($socket, int $length): string
{
    $buffer = '';
    while (strlen($buffer) < $length) {
        $chunk = fread($socket, $length - strlen($buffer));
        if ($chunk === false || $chunk === '') {
            $meta = stream_get_meta_data($socket);
            throw new RuntimeException(!empty($meta['timed_out']) ? 'مهلت دریافت پاسخ OBS تمام شد' : 'ارتباط با OBS قطع شد');
        }
        $buffer .= $chunk;
    }
    return $buffer;
}

function obs_ws_send_frame($socket, string $payload, int $opcode = 0x1): void
{
    $length = strlen($payload);
    $header = chr(0x80 | ($opcode & 0x0f));
    if ($length <= 125) {
        $header .= chr(0x80 | $length);
    } elseif ($length <= 65535) {
        $header .= chr(0x80 | 126) . pack('n', $length);
    } else {
        $header .= chr(0x80 | 127) . pack('NN', 0, $length);
    }
    $mask = random_bytes(4);
    $maskedPayload = '';
    for ($i = 0; $i < $length; $i++) {
        $maskedPayload .= $payload[$i] ^ $mask[$i % 4];
    }
    $frame = $header . $mask . $maskedPayload;
    $written = 0;
    $frameLength = strlen($frame);
    while ($written < $frameLength) {
        $result = fwrite($socket, substr($frame, $written));
        if ($result === false || $result === 0) {
            throw new RuntimeException('ارسال درخواست به OBS ناموفق بود');
        }
        $written += $result;
    }
}

function obs_ws_read_frame($socket): array
{
    $header = obs_ws_read_exact($socket, 2);
    $first = ord($header[0]);
    $second = ord($header[1]);
    $finished = ($first & 0x80) !== 0;
    $opcode = $first & 0x0f;
    $masked = ($second & 0x80) !== 0;
    $length = $second & 0x7f;
    if ($length === 126) {
        $length = unpack('nlength', obs_ws_read_exact($socket, 2))['length'];
    } elseif ($length === 127) {
        $parts = unpack('Nhigh/Nlow', obs_ws_read_exact($socket, 8));
        if ((int)$parts['high'] !== 0) {
            throw new RuntimeException('پاسخ OBS بیش از حد بزرگ است');
        }
        $length = (int)$parts['low'];
    }
    if ($length > 4 * 1024 * 1024) {
        throw new RuntimeException('پاسخ OBS بیش از حد بزرگ است');
    }
    $mask = $masked ? obs_ws_read_exact($socket, 4) : '';
    $payload = $length > 0 ? obs_ws_read_exact($socket, $length) : '';
    if ($masked) {
        $decoded = '';
        for ($i = 0; $i < $length; $i++) {
            $decoded .= $payload[$i] ^ $mask[$i % 4];
        }
        $payload = $decoded;
    }
    return ['finished' => $finished, 'opcode' => $opcode, 'payload' => $payload];
}

function obs_ws_read_json($socket): array
{
    $message = '';
    $messageOpcode = null;
    while (true) {
        $frame = obs_ws_read_frame($socket);
        if ($frame['opcode'] === 0x8) {
            throw new RuntimeException('OBS اتصال WebSocket را بست');
        }
        if ($frame['opcode'] === 0x9) {
            obs_ws_send_frame($socket, $frame['payload'], 0xA);
            continue;
        }
        if ($frame['opcode'] === 0xA) {
            continue;
        }
        if ($frame['opcode'] === 0x1 || $frame['opcode'] === 0x2) {
            $messageOpcode = $frame['opcode'];
            $message = $frame['payload'];
        } elseif ($frame['opcode'] === 0x0 && $messageOpcode !== null) {
            $message .= $frame['payload'];
        } else {
            continue;
        }
        if (!$frame['finished']) {
            continue;
        }
        if ($messageOpcode !== 0x1) {
            throw new RuntimeException('نوع پاسخ OBS پشتیبانی نمی‌شود');
        }
        $decoded = json_decode($message, true);
        if (!is_array($decoded)) {
            throw new RuntimeException('پاسخ JSON از OBS معتبر نیست');
        }
        return $decoded;
    }
}

function obs_ws_connect(string $host, int $port, string $password)
{
    if ($host === '' || filter_var($host, FILTER_VALIDATE_IP) === false) {
        throw new RuntimeException('آی‌پی OBS تنظیم نشده یا معتبر نیست');
    }
    if ($port < 1 || $port > 65535) {
        throw new RuntimeException('پورت OBS تنظیم نشده یا معتبر نیست');
    }
    $socketHost = strpos($host, ':') !== false ? '[' . $host . ']' : $host;
    $errno = 0;
    $error = '';
    $socket = @stream_socket_client('tcp://' . $socketHost . ':' . $port, $errno, $error, 5, STREAM_CLIENT_CONNECT);
    if (!is_resource($socket)) {
        throw new RuntimeException('اتصال به OBS برقرار نشد' . ($error !== '' ? ': ' . $error : ''));
    }
    stream_set_timeout($socket, 8);

    $key = base64_encode(random_bytes(16));
    $request = "GET / HTTP/1.1\r\n"
        . 'Host: ' . $socketHost . ':' . $port . "\r\n"
        . "Upgrade: websocket\r\n"
        . "Connection: Upgrade\r\n"
        . 'Sec-WebSocket-Key: ' . $key . "\r\n"
        . "Sec-WebSocket-Version: 13\r\n"
        . "Sec-WebSocket-Protocol: obswebsocket.json\r\n\r\n";
    fwrite($socket, $request);
    $statusLine = fgets($socket);
    if (!is_string($statusLine) || strpos($statusLine, ' 101 ') === false) {
        fclose($socket);
        throw new RuntimeException('ارتقای WebSocket در OBS ناموفق بود');
    }
    $headers = [];
    while (($line = fgets($socket)) !== false) {
        $line = rtrim($line, "\r\n");
        if ($line === '') {
            break;
        }
        if (strpos($line, ':') !== false) {
            [$name, $value] = explode(':', $line, 2);
            $headers[strtolower(trim($name))] = trim($value);
        }
    }
    $expectedAccept = base64_encode(sha1($key . '258EAFA5-E914-47DA-95CA-C5AB0DC85B11', true));
    if (!hash_equals($expectedAccept, (string)($headers['sec-websocket-accept'] ?? ''))) {
        fclose($socket);
        throw new RuntimeException('پاسخ WebSocket از OBS معتبر نیست');
    }

    $hello = obs_ws_read_json($socket);
    if ((int)($hello['op'] ?? -1) !== 0) {
        fclose($socket);
        throw new RuntimeException('پیام اولیه OBS معتبر نیست');
    }
    $identifyData = ['rpcVersion' => 1, 'eventSubscriptions' => 0];
    $authentication = $hello['d']['authentication'] ?? null;
    if (is_array($authentication)) {
        $salt = (string)($authentication['salt'] ?? '');
        $challenge = (string)($authentication['challenge'] ?? '');
        if ($password === '' || $salt === '' || $challenge === '') {
            fclose($socket);
            throw new RuntimeException('رمز OBS تنظیم نشده یا اطلاعات احراز هویت ناقص است');
        }
        $secret = base64_encode(hash('sha256', $password . $salt, true));
        $identifyData['authentication'] = base64_encode(hash('sha256', $secret . $challenge, true));
    }
    obs_ws_send_frame($socket, json_encode(['op' => 1, 'd' => $identifyData], JSON_UNESCAPED_SLASHES));
    $identified = obs_ws_read_json($socket);
    if ((int)($identified['op'] ?? -1) !== 2) {
        fclose($socket);
        throw new RuntimeException('احراز هویت OBS ناموفق بود');
    }
    return $socket;
}

function obs_ws_request($socket, string $requestType, array $requestData = []): array
{
    $requestId = bin2hex(random_bytes(12));
    $data = ['requestType' => $requestType, 'requestId' => $requestId];
    if ($requestData) {
        $data['requestData'] = $requestData;
    }
    obs_ws_send_frame($socket, json_encode(['op' => 6, 'd' => $data], JSON_UNESCAPED_SLASHES));
    while (true) {
        $response = obs_ws_read_json($socket);
        if ((int)($response['op'] ?? -1) !== 7 || ($response['d']['requestId'] ?? '') !== $requestId) {
            continue;
        }
        $status = $response['d']['requestStatus'] ?? [];
        if (empty($status['result'])) {
            $comment = trim((string)($status['comment'] ?? ''));
            throw new RuntimeException('فرمان ' . $requestType . ' در OBS ناموفق بود' . ($comment !== '' ? ': ' . $comment : ''));
        }
        return is_array($response['d']['responseData'] ?? null) ? $response['d']['responseData'] : [];
    }
}

function obs_stream_status(string $host, int $port, string $password): array
{
    $socket = null;
    try {
        $socket = obs_ws_connect($host, $port, $password);
        $status = obs_ws_request($socket, 'GetStreamStatus');
        obs_ws_send_frame($socket, '', 0x8);
        fclose($socket);
        return ['ok' => true, 'active' => !empty($status['outputActive'])];
    } catch (Throwable $e) {
        if (is_resource($socket)) {
            fclose($socket);
        }
        return ['ok' => false, 'error' => $e->getMessage()];
    }
}

function obs_stream_set_enabled(string $host, int $port, string $password, bool $enabled): array
{
    $socket = null;
    try {
        $socket = obs_ws_connect($host, $port, $password);
        $before = obs_ws_request($socket, 'GetStreamStatus');
        $beforeActive = !empty($before['outputActive']);
        if ($beforeActive === $enabled) {
            obs_ws_send_frame($socket, '', 0x8);
            fclose($socket);
            return ['ok' => true, 'changed' => false, 'before_active' => $beforeActive, 'after_active' => $beforeActive];
        }

        obs_ws_request($socket, $enabled ? 'StartStream' : 'StopStream');
        $afterActive = $beforeActive;
        for ($attempt = 0; $attempt < 12; $attempt++) {
            if ($attempt > 0) {
                usleep(500000);
            }
            $after = obs_ws_request($socket, 'GetStreamStatus');
            $afterActive = !empty($after['outputActive']);
            if ($afterActive === $enabled) {
                break;
            }
        }
        obs_ws_send_frame($socket, '', 0x8);
        fclose($socket);
        if ($afterActive !== $enabled) {
            return ['ok' => false, 'error' => 'وضعیت نهایی Stream در OBS تأیید نشد'];
        }
        return ['ok' => true, 'changed' => true, 'before_active' => $beforeActive, 'after_active' => $afterActive];
    } catch (Throwable $e) {
        if (is_resource($socket)) {
            fclose($socket);
        }
        return ['ok' => false, 'error' => $e->getMessage()];
    }
}
