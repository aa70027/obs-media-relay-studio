<?php
if (!isset($user) || !is_admin($user)) { http_response_code(403); exit; }
?>
<section class="card" id="windowsMediaSettings" style="margin-bottom:16px" data-csrf="<?php echo h((string)($_SESSION['zrmm_push_admin_csrf'] ?? '')); ?>">
    <h2>منبع ضبط و تصاویر دوربین</h2>
    <div class="form grid">
        <label>منبع جهت ضبط
            <select id="windowsRecordingSource"><option value="studio">نرم‌افزار ویندوزی</option><option value="legacy">سیستم پخش قدیم</option></select>
        </label>
        <label>فاصلهٔ آماده‌سازی عکس در کلاینت (ثانیه)
            <input id="windowsCameraInterval" type="number" min="2" max="300" step="1" value="5">
        </label>
        <div class="form-actions"><button type="button" class="btn primary" id="windowsSaveMedia">ذخیره تنظیمات</button></div>
    </div>
    <p class="hint">عکس‌ها در ویندوز آماده می‌شوند و فقط هنگام درخواست صفحه به سرور منتقل می‌شوند. عکس اصلی با کلیک روی تصویر، مستقیماً از دوربین دریافت می‌شود.</p>
    <p id="windowsMediaMessage" role="status"></p>
</section>
<script src="assets/js/windows-clients.js?v=1312" defer></script>
