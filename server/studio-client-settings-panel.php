<?php
if (!isset($user) || !is_admin($user)) { http_response_code(403); exit; }
?>
<section class="card windows-client-settings" id="windowsClientSettings" data-csrf="<?php echo h((string)($_SESSION['zrmm_push_admin_csrf'] ?? '')); ?>">
    <h2>تنظیمات کلاینت‌های ویندوزی</h2>
    <label>دریافت تنظیمات
        <select id="windowsSettingsMode"><option value="client">از خود کلاینت</option><option value="server">از سرور</option></select>
    </label>
    <div id="windowsManagedFields" hidden>
        <div class="windows-settings-actions">
            <label>کلاینت ویندوزی <select id="windowsClientSelect"></select></label>
            <button type="button" class="btn ghost" id="windowsReadSettings">خواندن تنظیمات</button>
        </div>
        <p class="hint">آدرس سرور، رمز و گزینه‌های اتصال به سرور و مخزن آپدیت در خود کلاینت تنظیم می‌شوند. تغییر تنظیمات حین ارسال با توقف و شروع مجدد همان نشست اعمال می‌شود.</p>
        <div id="windowsSettingFields" class="windows-settings-grid"></div>
    </div>
    <div class="form-actions"><button type="button" class="btn primary" id="windowsApplySettings">اعمال تنظیمات</button></div>
    <p id="windowsSettingsMessage" role="status" aria-live="polite">در حال دریافت تنظیمات…</p>
</section>
<link rel="stylesheet" href="assets/css/windows-clients.css?v=1312">
<script src="assets/js/windows-clients.js?v=1312" defer></script>
