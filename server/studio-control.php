<?php
declare(strict_types=1);

require_once __DIR__ . '/config.php';
require_once __DIR__ . '/db.php';
require_once __DIR__ . '/helpers.php';
require_once __DIR__ . '/auth.php';
$user = require_login(get_pdo());
if (!is_admin($user)) {
    http_response_code(403);
    exit('دسترسی مدیریت لازم است.');
}
header('Cache-Control: no-store, private');
$secrets = json_decode((string)file_get_contents(dirname(__DIR__, 2) . '/secure/studio-control.json'), true);
if (!is_array($secrets)) {
    http_response_code(503);
    exit('تنظیمات سرویس در دسترس نیست.');
}
if (($_GET['logs'] ?? '') === '1') {
    session_write_close();
    header('Content-Type: application/json; charset=utf-8');
    $context = stream_context_create(['http' => [
        'timeout' => 4,
        'header' => "Authorization: Bearer " . $secrets['control_token'] . "\r\n",
    ]]);
    $data = @file_get_contents('http://127.0.0.1:18742/api/errors', false, $context);
    if ($data === false) {
        http_response_code(503);
        echo json_encode(['error' => 'گزارش خطاها در دسترس نیست.'], JSON_UNESCAPED_UNICODE);
    } else {
        echo $data;
    }
    exit;
}
if (empty($_SESSION['studio_csrf'])) {
    $_SESSION['studio_csrf'] = bin2hex(random_bytes(32));
}
$message = '';
if ($_SERVER['REQUEST_METHOD'] === 'POST') {
    $value = filter_var($_POST['buffer'] ?? null, FILTER_VALIDATE_INT);
    if (!hash_equals($_SESSION['studio_csrf'], (string)($_POST['csrf'] ?? '')) ||
        $value === false || $value < 10 || $value > 900) {
        http_response_code(400);
        $message = 'مقدار بافر یا اعتبار فرم صحیح نیست.';
    } else {
        $context = stream_context_create(['http' => [
            'method' => 'POST',
            'timeout' => 4,
            'header' => "Content-Type: application/json\r\nAuthorization: Bearer " . $secrets['control_token'] . "\r\n",
            'content' => json_encode(['buffer_seconds' => $value]),
        ]]);
        $saved = @file_get_contents('http://127.0.0.1:18742/api/config', false, $context);
        $message = $saved === false ? 'ذخیره انجام نشد.' : 'بافر ذخیره شد. برنامهٔ ویندوز با اجرای مجدد مقدار تازه را می‌گیرد.';
    }
}
$context = stream_context_create(['http' => ['timeout' => 2]]);
$config = json_decode((string)@file_get_contents('http://127.0.0.1:18742/api/config', false, $context), true);
$buffer = (int)($config['buffer_seconds'] ?? 120);
function studio_escape(string $value): string {
    return htmlspecialchars($value, ENT_QUOTES, 'UTF-8');
}
?>
<!doctype html>
<html lang="fa" dir="rtl">
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>مرکز کنترل صدا و تصویر | ZRMM</title>
<link rel="stylesheet" href="/live/studio/style.css">
<main>
<header><div class="brand">ZRMM <span>LIVE STUDIO</span></div><a href="/live/control.php?tab=monitoring">مانیتورینگ</a></header>
<h1>مرکز کنترل صدا و تصویر</h1>
<div id="studioMonitoringMount"></div>
<form class="links" method="post">
    <input type="hidden" name="csrf" value="<?= studio_escape($_SESSION['studio_csrf']) ?>">
    <label>بافر سرور (ثانیه) <input name="buffer" type="number" min="10" max="900" required value="<?= $buffer ?>"></label>
    <button>ذخیرهٔ بافر</button>
    <p role="status"><?= studio_escape($message) ?></p>
</form>
<section class="links">
    <h2>اتصال برنامهٔ ویندوز</h2>
    <label>آدرس سرویس <input readonly dir="ltr" value="https://www.zrmm.ir/live/studio/"></label>
    <label>کلید اتصال <input id="connectionToken" type="password" readonly dir="ltr" value="<?= studio_escape($secrets['upload_token']) ?>"></label>
    <button type="button" id="copyToken">کپی کلید اتصال</button>
</section>
<section class="links error-panel">
    <h2>۵۰۰ خطای اخیر ویندوز و سرور</h2>
    <p id="errorState" role="status">در حال دریافت گزارش…</p>
    <div class="error-table-wrap">
        <table class="error-table">
            <thead><tr><th>زمان</th><th>بخش</th><th>نسخه</th><th>خطا</th></tr></thead>
            <tbody id="errorRows"></tbody>
        </table>
    </div>
</section>
<a href="/live/studio/">صفحهٔ پخش تصویری</a>
</main>
<script src="/live/studio/site-monitor.js" defer></script>
<script>
document.getElementById('copyToken').addEventListener('click', async event => {
    const input = document.getElementById('connectionToken');
    try {
        await navigator.clipboard.writeText(input.value);
        event.target.textContent = 'کپی شد';
    } catch {
        input.type = 'text';
        input.select();
        event.target.textContent = 'کلید انتخاب شد';
    }
});
const errorState = document.getElementById('errorState');
const errorRows = document.getElementById('errorRows');
let errorFingerprint = '';
async function refreshErrors() {
    try {
        const response = await fetch('studio-control.php?logs=1', {cache:'no-store', credentials:'same-origin'});
        if (!response.ok) throw new Error('logs');
        const data = await response.json();
        const entries = data.entries;
        if (!Array.isArray(entries)) throw new Error('entries');
        errorState.textContent = entries.length ? entries.length + ' خطا · به‌روزرسانی خودکار هر ۵ ثانیه' : 'خطایی ثبت نشده است.';
        const fingerprint = JSON.stringify(entries.map(entry => entry.id));
        if (fingerprint === errorFingerprint) return;
        errorFingerprint = fingerprint;
        errorRows.replaceChildren();
        for (const entry of entries) {
            const row = document.createElement('tr');
            const values = [new Date(entry.time).toLocaleString('fa-IR'), entry.source, entry.version, entry.message];
            for (const value of values) {
                const cell = document.createElement('td');
                cell.textContent = value;
                row.append(cell);
            }
            if (entry.details || entry.code || entry.operation) {
                const diagnostic = document.createElement('details');
                const summary = document.createElement('summary'); summary.textContent = 'نمایش دلیل و جزئیات کامل';
                const text = ['id: ' + entry.id, 'code: ' + (entry.code || '—'), 'operation: ' + (entry.operation || entry.source), entry.details || entry.message].join('\n');
                const pre = document.createElement('pre'); pre.textContent = text;
                pre.style.cssText = 'white-space:pre-wrap;overflow-wrap:anywhere;direction:ltr;text-align:left;max-height:420px;overflow:auto';
                const copy = document.createElement('button'); copy.type = 'button'; copy.textContent = 'کپی جزئیات';
                copy.addEventListener('click', async () => { try { await navigator.clipboard.writeText(text); copy.textContent = 'کپی شد'; } catch { copy.textContent = 'متن را انتخاب و کپی کنید'; } });
                diagnostic.append(summary, copy, pre); row.lastElementChild.append(diagnostic);
            }
            errorRows.append(row);
        }
    } catch {
        errorState.textContent = 'دریافت خطاها ناموفق بود. ارتباط سرور یا ورود مدیریتی را بررسی کنید.';
    }
}
refreshErrors();
setInterval(refreshErrors, 5000);
</script>
</html>
