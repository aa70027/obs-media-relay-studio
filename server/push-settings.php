<?php
declare(strict_types=1);
// Included by the authenticated admin-only control page.
if (!isset($user) || !is_admin($user)) { http_response_code(403); exit; }
require_once __DIR__ . '/push-client.php';
$pushMessage = '';
$pushError = '';
try {
    if (empty($_SESSION['zrmm_push_admin_csrf'])) throw new RuntimeException('صفحه را یک‌بار تازه‌سازی کنید.');
    if ($_SERVER['REQUEST_METHOD'] === 'POST' && ($_POST['action'] ?? '') === 'push_notifications_save') {
        if (!hash_equals($_SESSION['zrmm_push_admin_csrf'], (string)($_POST['push_csrf'] ?? '')) ||
            !in_array($_POST['push_enabled'] ?? '', ['0','1'], true)) throw new RuntimeException('اعتبار فرم صحیح نیست.');
        $pushEnabled = $_POST['push_enabled'] === '1';
        zrmm_push_request('config', ['enabled' => $pushEnabled]);
        add_audit_log($pdo, $user, 'مرکز کنترل', 'تنظیم اعلان شروع پخش زنده', 'settings', ['enabled' => $pushEnabled]);
        $pushMessage = 'تنظیمات اعلان ذخیره شد.';
    }
    $pushConfig = zrmm_push_request('config');
} catch (Throwable $error) { $pushError = $error->getMessage(); $pushConfig = null; }
?>
<section class="card" id="pushNotificationSettings" style="margin-bottom:16px">
  <h2>فعال سازی نوتیفکشن</h2>
  <p class="hint">اطلاع‌رسانی شروع پخش سامانهٔ جدید به مرورگر و PWA کاربرانی که مجوز داده‌اند؛ اعلان پس از آماده‌شدن پخش ارسال می‌شود.</p>
  <?php if ($pushMessage !== ''): ?><div role="status" style="color:#10b981;margin-bottom:12px"><?= h($pushMessage) ?></div><?php endif; ?>
  <?php if ($pushError !== ''): ?><div role="alert" style="color:#ef4444;margin-bottom:12px"><?= h($pushError) ?></div><?php endif; ?>
  <?php if ($pushConfig !== null): ?>
  <form method="post" class="form grid">
    <input type="hidden" name="action" value="push_notifications_save">
    <input type="hidden" name="tab" value="settings">
    <input type="hidden" name="push_csrf" value="<?= h($_SESSION['zrmm_push_admin_csrf']) ?>">
    <label>وضعیت اعلان شروع پخش زنده
      <select name="push_enabled"><option value="1" <?= $pushConfig['enabled'] ? 'selected' : '' ?>>فعال</option><option value="0" <?= !$pushConfig['enabled'] ? 'selected' : '' ?>>غیرفعال</option></select>
    </label>
    <div class="hint" style="align-self:center">دستگاه‌های ثبت‌شده: <?= h((string)$pushConfig['subscribers']) ?> · وضعیت پخش: <?= !empty($pushConfig['online']) ? 'در حال پخش' : 'متوقف' ?></div>
    <div class="hint" style="grid-column:1/-1">خاموش کردن این گزینه، ارسال اعلان را متوقف می‌کند. درخواست مجوز و ثبت دستگاه همچنان فعال است.</div>
    <?php if (!empty($pushConfig['failed'])): ?><div class="hint" style="grid-column:1/-1;color:#f59e0b">ارسال ناموفق به سرویس اعلان: <?= h((string)$pushConfig['failed']) ?></div><?php endif; ?>
    <div class="form-actions"><button type="submit" class="btn primary">ذخیره تنظیمات اعلان</button></div>
  </form>
  <?php endif; ?>
</section>
