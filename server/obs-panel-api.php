<?php
declare(strict_types=1);

require_once __DIR__ . '/config.php';
require_once __DIR__ . '/db.php';
require_once __DIR__ . '/helpers.php';
require_once __DIR__ . '/auth.php';
require_once __DIR__ . '/obs_websocket.php';

function obs_panel_response(array $data, int $status = 200): void
{
    http_response_code($status);
    header('Content-Type: application/json; charset=utf-8');
    header('Cache-Control: no-store');
    echo json_encode($data, JSON_UNESCAPED_UNICODE | JSON_INVALID_UTF8_SUBSTITUTE);
    exit;
}

function obs_panel_items($socket, string $scene, bool $group = false): array
{
    $result = obs_ws_request($socket, $group ? 'GetGroupSceneItemList' : 'GetSceneItemList', ['sceneName' => $scene]);
    $items = [];
    foreach (array_reverse($result['sceneItems'] ?? []) as $item) {
        $name = (string)$item['sourceName'];
        $kind = $item['inputKind'] ?? '';
        $items[] = [
            'scene' => $scene,
            'id' => (int)$item['sceneItemId'],
            'name' => $name,
            'enabled' => (bool)$item['sceneItemEnabled'],
            'camera' => in_array($kind, ['dshow_input', 'av_capture_input', 'v4l2_input', 'decklink-input', 'aja_input'], true)
                || preg_match('/camera|webcam|cam[\s_-]*\d|دوربین/iu', $name) === 1,
            'children' => !$group && !empty($item['isGroup']) ? obs_panel_items($socket, $name, true) : [],
        ];
    }
    return $items;
}

function obs_panel_set_item($socket, array $item, bool $enabled): void
{
    obs_ws_request($socket, 'SetSceneItemEnabled', [
        'sceneName' => $item['scene'],
        'sceneItemId' => $item['id'],
        'sceneItemEnabled' => $enabled,
    ]);
}

$pdo = get_pdo();
$user = require_login($pdo);
if (!is_admin($user)) {
    obs_panel_response(['ok' => false, 'message' => 'دسترسی مدیریت لازم است.'], 403);
}
$token = (string)($_SESSION['obs_panel_csrf'] ?? '');
session_write_close();

$method = $_SERVER['REQUEST_METHOD'];
$action = $method === 'GET' ? 'status' : ($_POST['action'] ?? '');
if ($method === 'POST') {
    $submitted = $_POST['csrf'] ?? null;
    if ($token === '' || !is_string($submitted) || !hash_equals($token, $submitted)) {
        obs_panel_response(['ok' => false, 'message' => 'اعتبار درخواست منقضی شده است. صفحه را تازه کنید.'], 403);
    }
    if (!in_array($action, ['scene', 'source', 'camera'], true)) {
        obs_panel_response(['ok' => false, 'message' => 'فرمان نامعتبر است.'], 400);
    }
} elseif ($method !== 'GET') {
    obs_panel_response(['ok' => false, 'message' => 'روش درخواست مجاز نیست.'], 405);
}

$socket = null;
$lock = false;
$legacyObs = false;
try {
    require_once __DIR__ . '/obs-panel-relay.php';
    obs_panel_relay($action, $method);
    $legacyObs = true;
    if ($method === 'POST') {
        $lock = (int)$pdo->query("SELECT GET_LOCK('zrmm_obs_program_control', 2)")->fetchColumn() === 1;
        if (!$lock) {
            throw new InvalidArgumentException('فرمان دیگری در حال اجراست. دوباره تلاش کنید.');
        }
    }
    $settings = $pdo->query('SELECT obs_ip, obs_port, obs_password FROM settings LIMIT 1')->fetch() ?: [];
    $socket = obs_ws_connect((string)($settings['obs_ip'] ?? ''), (int)($settings['obs_port'] ?? 0), (string)($settings['obs_password'] ?? ''));
    $list = obs_ws_request($socket, 'GetSceneList');
    $scene = (string)($list['currentProgramSceneName'] ?? '');
    $scenes = array_reverse(array_column($list['scenes'] ?? [], 'sceneName'));
    if ($method === 'POST' && ($_POST['program'] ?? null) !== $scene) {
        throw new InvalidArgumentException('صحنهٔ جاری تغییر کرده است. فهرست را تازه کنید.');
    }
    if ($action === 'scene') {
        $target = $_POST['scene'] ?? null;
        if (!in_array($target, $scenes, true)) {
            throw new InvalidArgumentException('صحنهٔ انتخاب‌شده در OBS پیدا نشد.');
        }
        obs_ws_request($socket, 'SetCurrentProgramScene', ['sceneName' => $target]);
        $scene = $target;
    }

    $items = $scene === '' ? [] : obs_panel_items($socket, $scene);
    if ($action === 'source' || $action === 'camera') {
        $id = filter_var($_POST['id'] ?? null, FILTER_VALIDATE_INT);
        $parent = $_POST['scene'] ?? null;
        $choices = $items;
        foreach ($items as $group) {
            $choices = array_merge($choices, $group['children']);
        }
        $selected = null;
        foreach ($choices as $item) {
            if ($item['id'] === $id && $item['scene'] === $parent && $item['name'] === ($_POST['name'] ?? null)) {
                $selected = $item;
                break;
            }
        }
        if ($selected === null || ($action === 'camera' && (!$selected['camera'] || $selected['children']))) {
            throw new InvalidArgumentException('سورس در صحنهٔ جاری پیدا نشد. فهرست را تازه کنید.');
        }
        if ($action === 'source') {
            $enabled = $_POST['enabled'] ?? '';
            if (!in_array($enabled, ['0', '1'], true)) {
                throw new InvalidArgumentException('وضعیت سورس نامعتبر است.');
            }
            obs_panel_set_item($socket, $selected, $enabled === '1');
        } else {
            $changed = [];
            try {
                foreach (array_merge([$selected], $choices) as $item) {
                    if (!$item['camera'] || $item['children'] || $item['scene'] !== $selected['scene']) {
                        continue;
                    }
                    $enabled = $item['id'] === $selected['id'];
                    if ($enabled !== $item['enabled'] && !isset($changed[$item['id']])) {
                        obs_panel_set_item($socket, $item, $enabled);
                        $changed[$item['id']] = $item;
                    }
                }
            } catch (Throwable $error) {
                foreach (array_reverse($changed) as $item) {
                    try {
                        obs_panel_set_item($socket, $item, $item['enabled']);
                    } catch (Throwable $rollbackError) {
                        error_log('OBS camera rollback failed: ' . $rollbackError->getMessage());
                        throw new RuntimeException('تغییر دوربین کامل نشد. وضعیت سورس‌ها را در OBS بررسی کنید.', 0, $error);
                    }
                }
                throw $error;
            }
        }
        $items = obs_panel_items($socket, $scene);
    }
    $payload = ['ok' => true, 'scene' => $scene, 'scenes' => $scenes, 'items' => $items];
    $httpStatus = 200;
} catch (InvalidArgumentException $error) {
    $payload = ['ok' => false, 'message' => $error->getMessage()];
    $httpStatus = 409;
} catch (Throwable $error) {
    $message = $error->getMessage();
    if ($legacyObs && !is_resource($socket)) {
        $message .= '؛ برای کنترل OBS از طریق فرستنده، برنامهٔ ویندوز را به نسخهٔ ۱.۳.۱۰ به‌روز کنید.';
    }
    $payload = ['ok' => false, 'message' => $message];
    $httpStatus = 502;
} finally {
    if (is_resource($socket)) {
        fclose($socket);
    }
    if ($lock) {
        $pdo->query("SELECT RELEASE_LOCK('zrmm_obs_program_control')");
    }
}
obs_panel_response($payload, $httpStatus);
