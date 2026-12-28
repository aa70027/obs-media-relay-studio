<?php
if (!isset($user) || zrmm_access_level($user, 'recordings_settings') < 1) { http_response_code(403); exit('دسترسی به تنظیمات ضبط خودکار مجاز نیست.'); }
require_once __DIR__ . '/recordings-lib.php';
?>
<section class="card recording-settings" id="recordingSettings" data-csrf="<?php echo h($recordingsCsrf); ?>">
<h2>ضبط خودکار و نگهداری فایل‌های اخیر</h2>
<p class="hint">هر نوبت ارسال پیوسته یک ضبط است. داده‌ها از زمان دریافت نگهداری می‌شوند و فایل قابل پخش پس از آماده شدن خروجی پخش ساخته می‌شود. تعداد نگهداری فقط برای ضبط‌های موقت است؛ فایل‌های ذخیره‌شدهٔ نهایی خودکار حذف نمی‌شوند.</p>
<p class="hint">اجازهٔ مشاهده و مدیریت آرشیو برای کاربران و مدیران فرعی از «مدیریت دسترسی‌ها» تعیین می‌شود. تعداد فایل قابل نمایش و نمایش یا مخفی بودن هر فایل همچنان در این بخش و آرشیو تنظیم می‌شود.</p>
<form id="recordingSettingsForm" class="form grid">
<label><span>فعال بودن ضبط خودکار</span><input name="enabled" type="checkbox"></label>
<label>منبع ضبط خودکار<select name="source"><option value="studio">نرم‌افزار ویندوزی</option><option value="legacy">سیستم پخش قدیم</option></select></label>
<label>تعداد فایل موقت قابل نگهداری<input name="keep_recent" type="number" min="1" max="200" required></label>
<label>تعداد فایل موقت قابل نمایش به کاربران<input name="user_recent" type="number" min="0" max="200" required></label>
<label>سقف زمان هر فایل (دقیقه)<input name="max_minutes" type="number" min="1" max="1440" required></label>
<label>قطع دریافت برای پایان یک نوبت (ثانیه)<input name="gap_seconds" type="number" min="10" max="300" required></label>
<label hidden><span>نمایش آرشیو به کاربران عادی — سازگاری قدیمی</span><input name="show_users" type="checkbox"></label>
<label hidden><span>نمایش آرشیو به ادمین‌های فرعی — سازگاری قدیمی</span><input name="show_subadmins" type="checkbox"></label>
<label hidden><span>مدیریت آرشیو توسط ادمین‌های فرعی — سازگاری قدیمی</span><input name="subadmins_manage" type="checkbox"></label>
<div class="form-actions"><button class="btn primary" type="submit">ذخیره تنظیمات ضبط</button><a class="btn ghost" href="recordings.php">مدیریت و مشاهدهٔ ضبط‌ها</a></div>
</form><p id="recordingSettingsMessage" role="status">در حال دریافت تنظیمات…</p>
</section>
<script src="assets/js/recordings.js?v=4" defer></script>
