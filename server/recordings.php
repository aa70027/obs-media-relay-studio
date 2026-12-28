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
<link rel="stylesheet" href="assets/css/style.css"><link rel="stylesheet" href="assets/css/recordings.css?v=3">
</head><body class="recordings-page"><header class="archive-header"><div class="archive-brand"><span class="archive-brand-mark" data-icon="library"></span><div><h1>آرشیو ضبط‌ها</h1><p>فایل‌ها، پوشه‌ها و برچسب‌ها</p></div></div><nav class="archive-header-actions" aria-label="منوی آرشیو">
<a class="archive-icon" data-icon="live" data-tooltip="پخش زنده" aria-label="پخش زنده" href="live.php"></a>
<?php if (!empty($caps['configure'])): ?><a class="archive-icon" data-icon="settings" data-tooltip="تنظیمات ضبط خودکار" aria-label="تنظیمات ضبط خودکار" href="control.php?tab=settings&amp;settings_tab=recordings"></a><?php endif; ?>
<a class="archive-icon" data-icon="back" data-tooltip="بازگشت به پنل" aria-label="بازگشت به پنل" href="<?php echo is_admin($recordingsUser) ? 'control.php?tab=general' : 'radio.php'; ?>"></a></nav></header>
<main class="recordings-container">
<?php if ($play !== ''): ?>
<section class="card recording-player"><h2><?php echo $kind === 'audio' ? 'پخش صوتی' : 'پخش تصویری و صوتی'; ?></h2>
<?php $url = 'recordings-media.php?id=' . h($play) . '&amp;kind=' . h($kind); ?>
<?php if ($kind === 'video'): ?><video controls playsinline preload="metadata" src="<?php echo $url; ?>"></video>
<?php else: ?><audio controls preload="metadata" src="<?php echo $url; ?>"></audio><?php endif; ?>
<p><a class="archive-icon" data-icon="download" data-tooltip="دانلود فایل" aria-label="دانلود فایل" href="<?php echo $url; ?>&amp;download=1"></a></p></section>
<?php endif; ?>
<section id="recordingsArchive" class="archive-layout" data-csrf="<?php echo h($recordingsCsrf); ?>" data-person="<?php echo h(zrmm_recording_actor()['name']); ?>">
<aside class="archive-sidebar" aria-label="پوشه‌ها و برچسب‌ها">
<a class="archive-nav-all" href="recordings.php"><span data-icon="library"></span>همهٔ فایل‌ها</a>
<div class="archive-side-heading"><h2>پوشه‌ها</h2><button class="archive-icon" data-manager data-create="folder" data-icon="folderPlus" data-tooltip="ساخت پوشه" aria-label="ساخت پوشه" type="button" hidden></button></div><div id="recordingFolders"></div>
<div class="archive-side-heading"><h2>برچسب‌ها</h2><button class="archive-icon" data-manager data-create="tag" data-icon="plus" data-tooltip="ساخت برچسب" aria-label="ساخت برچسب" type="button" hidden></button></div><div id="recordingTags"></div>
</aside>
<div class="archive-content"><div class="archive-stats" id="recordingStats"></div>
<section class="archive-panel"><div class="recordings-toolbar"><div><h2 id="recordingsHeading">فایل‌های ضبط‌شده</h2><p id="recordingsMessage" role="status" aria-live="polite">در حال دریافت فهرست…</p></div>
<button class="archive-icon" type="button" id="recordingsRefresh" data-icon="refresh" data-tooltip="بروزرسانی فهرست" aria-label="بروزرسانی فهرست"></button></div>
<div class="archive-filters"><label class="archive-search"><span data-icon="search"></span><input type="search" id="recordingsSearch" placeholder="جست‌وجوی فایل، پوشه یا برچسب…" aria-label="جست‌وجوی آرشیو"></label>
<select id="recordingsState" aria-label="نوع فایل"><option value="">همهٔ فایل‌ها</option value="final">ذخیره‌شدهٔ نهایی</option><option value="temporary">موقت</option><option value="ready">آمادهٔ پخش</option><option value="recording">در حال ضبط</option><option value="failed">نیازمند بررسی</option></select>
<select id="recordingsOrder" aria-label="ترتیب فایل‌ها"><option value="newest">جدیدترین ابتدا</option><option value="oldest">قدیمی‌ترین ابتدا</option></select></div>
<div id="archiveBulk" class="archive-bulk" hidden><strong id="archiveSelectedCount"></strong><div class="archive-row-actions">
<button id="archiveBulkMove" class="archive-icon" data-icon="folder" data-tooltip="انتقال انتخاب‌شده‌ها به پوشه" aria-label="انتقال به پوشه" type="button"></button>
<button id="archiveBulkAddTag" class="archive-icon" data-icon="tag" data-tooltip="افزودن برچسب به انتخاب‌شده‌ها" aria-label="افزودن برچسب" type="button"></button>
<button id="archiveBulkRemoveTag" class="archive-icon" data-icon="tagRemove" data-tooltip="حذف برچسب از انتخاب‌شده‌ها" aria-label="حذف برچسب" type="button"></button>
<button id="archiveBulkDelete" class="archive-icon danger" data-icon="trash" data-tooltip="حذف گروهی فایل‌های انتخاب‌شده" aria-label="حذف گروهی" type="button"></button>
<button id="archiveClearSelection" class="archive-icon" data-icon="close" data-tooltip="لغو انتخاب همه" aria-label="لغو انتخاب" type="button"></button></div></div>
<div class="archive-table-wrap"><table class="archive-table"><thead><tr><th class="archive-select-cell"><input id="archiveSelectPage" type="checkbox" data-manager hidden aria-label="انتخاب همهٔ فایل‌های این صفحه"></th><th>فایل</th><th>تاریخ و ساعت</th><th>مدت / حجم</th><th>وضعیت</th><th>پوشه و برچسب</th><th>عملیات</th></tr></thead><tbody id="recordingsList"></tbody></table></div>
<div class="archive-pagination"><label>تعداد نمایش <select id="recordingsPageSize"><option>25</option><option>50</option><option>100</option></select></label><span id="recordingsPageInfo"></span><div><button class="archive-icon" id="recordingsPrevious" type="button" data-icon="previous" aria-label="صفحهٔ قبل" data-tooltip="صفحهٔ قبل"></button><button class="archive-icon" id="recordingsNext" type="button" data-icon="next" aria-label="صفحهٔ بعد" data-tooltip="صفحهٔ بعد"></button></div></div>
</section></div>
</section>
<dialog id="recordingDialog" class="archive-dialog" aria-labelledby="recordingDialogTitle"><div class="archive-dialog-head"><h2 id="recordingDialogTitle"></h2><button class="archive-icon" type="button" id="recordingDialogClose" data-icon="close" aria-label="بستن" data-tooltip="بستن"></button></div><div id="recordingDialogBody"></div><p id="recordingDialogError" class="error" role="alert"></p></dialog>
</main><script src="assets/js/recordings.js?v=4" defer></script><script src="assets/js/pwa.js?v=20261112-3" defer></script></body></html>
