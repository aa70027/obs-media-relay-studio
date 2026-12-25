<?php
declare(strict_types=1);
require_once __DIR__ . '/recordings-lib.php';
header('Cache-Control: private, no-store');
try {
    $caps = zrmm_recordings_request(['action' => 'capabilities'])['capabilities'];
    if (empty($caps['view'])) throw new RuntimeException('نمایش آرشیو برای این حساب فعال نیست.', 403);
    $play = (string)($_GET['play'] ?? ''); $kind = (string)($_GET['kind'] ?? 'video');
    if ($play !== '') {
        if (!preg_match('/^[a-f0-9]{32}$/D', $play) || !in_array($kind, ['video','audio'], true)) throw new RuntimeException('فایل معتبر نیست.', 400);
        zrmm_recordings_request(['action' => 'resolve', 'id' => $play, 'kind' => $kind]);
    }
} catch (Throwable $error) {
    $status = (int)$error->getCode(); http_response_code($status >= 400 && $status <= 599 ? $status : 503);
    exit(h($error->getMessage()));
}
?>
<!doctype html><html lang="fa" dir="rtl"><head>
<meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>آرشیو ضبط‌ها</title>
<link rel="stylesheet" href="assets/css/style.css"><link rel="stylesheet" href="assets/css/recordings.css?v=1">
</head><body><header class="topbar"><h1>آرشیو ضبط‌ها</h1><nav class="top-actions"><a class="btn ghost" href="live.php">پخش زنده</a>
<?php if (!empty($caps['configure'])): ?><a class="btn ghost" href="control.php?tab=settings&amp;settings_tab=recordings">تنظیمات ضبط خودکار</a><?php endif; ?>
<a class="btn ghost" href="<?php echo is_admin($recordingsUser) ? 'control.php?tab=general' : 'radio.php'; ?>">بازگشت</a></nav></header>
<main class="recordings-container">
<?php if ($play !== ''): ?>
<section class="card recording-player"><h2><?php echo $kind === 'audio' ? 'پخش صوتی' : 'پخش تصویری و صوتی'; ?></h2>
<?php $url = 'recordings-media.php?id=' . h($play) . '&amp;kind=' . h($kind); ?>
<?php if ($kind === 'video'): ?><video controls playsinline preload="metadata" src="<?php echo $url; ?>"></video>
<?php else: ?><audio controls preload="metadata" src="<?php echo $url; ?>"></audio><?php endif; ?>
<p><a class="btn primary" href="<?php echo $url; ?>&amp;download=1">دانلود فایل</a></p></section>
<?php endif; ?>
<section class="card" id="recordingsArchive" data-csrf="<?php echo h($recordingsCsrf); ?>" data-person="<?php echo h(zrmm_recording_actor()['name']); ?>">
<div class="recordings-toolbar"><h2>ضبط‌های ذخیره‌شده و موقت اخیر</h2><button class="btn ghost" type="button" id="recordingsRefresh">بروزرسانی</button></div>
<p id="recordingsMessage" role="status" aria-live="polite">در حال دریافت فهرست…</p><div id="recordingsList"></div>
</section>
</main><script src="assets/js/recordings.js?v=1" defer></script></body></html>
