# ZRMM Studio 1.3.4 — 2026-12-11

## فارسی

در آزمون بازتولید، نام‌گذاری قبلی بر پایهٔ ثانیهٔ ساعت برای ۱۷ قطعه فقط یک نام یکتا ایجاد کرد. نام‌ها اکنون در پوشهٔ اختصاصی هر اجرای ضبط به‌صورت شمارندهٔ یکتا ساخته می‌شوند. این نقص می‌توانست فایل‌های صوتی را بازنویسی کند؛ لاگ‌های قدیمی برای اثبات علت قطعیِ هر رخداد مشخص کافی نیستند.

تحویل قطعه تا ایجاد، بسته‌شدن و معتبرشدن هدر فایل منتظر می‌ماند. زمان‌بندی قطعهٔ بسته‌شدهٔ صوتی روی دیسک نگهداری و قطعهٔ موقتاً خالی یا قفل‌شده دوباره بررسی می‌شود؛ خرابی بازیابی باعث حذف اصل صدا نمی‌شود. سرور برای صدای دیررس حداکثر یک قطعه، تا سقف پنج ثانیه، مهلت اضافی می‌دهد و صدا و تصویر را با هم نگه می‌دارد. صدای واقعاً نرسیده همراه با جزئیات پوشش زمانی ثبت می‌شود. بافر تنظیم‌شده تغییر نمی‌کند.

جزئیات خطا شامل کد، عملیات، مسیر و اندازهٔ فایل، مرحلهٔ آماده‌شدن، زمان انتظار، خطای داخلی، پشتهٔ اجرا، پردازش و خروجی اخیر FFmpeg است؛ اطلاعات متناسب با محل خطا ثبت می‌شود. متن کامل در گزارش‌های ویندوز با دکمهٔ «جزئیات خطا» یا دوبار کلیک، و در مانیتورینگ سایت با بازکردن جزئیات قابل مشاهده و کپی است. اطلاعات حساس پاک‌سازی و گزارش‌های ارسال‌نشده برای تلاش بعدی نگهداری می‌شوند. محدودیت ۲۰۰۰ رویداد و ۵۰۰ خطا حفظ شده است.

نصب‌کنندهٔ امضاشده و اطلاعات آپدیت روی سرور منتشر شدند؛ دانلود نصب‌کننده همچنان مدیریتی است. انتشار گیت‌هاب طبق درخواست کاربر به مرحلهٔ دیگری موکول شد. برای استفاده از اصلاح فرستنده، نسخهٔ ویندوز باید به ۱.۳.۴ ارتقا یابد.

## English

Unique numeric segment names replace wall-clock-second filenames. Capture waits for closed, readable MPEG-TS files and persists completed audio timing for retries and restart recovery. The origin waits both tracks briefly for late expected audio and records actual missing coverage after that grace period.

Structured diagnostics preserve nested exceptions, stack traces, operation/code, file readiness observations and relevant FFmpeg output. Windows and administrator monitoring expose copyable details. Diagnostic fields are redacted and bounded; legacy senders remain compatible. Server-only publication was requested for this release.

## العربية

استُبدلت أسماء المقاطع الزمنية بأسماء تسلسلية فريدة، مع انتظار اكتمال الملف وحفظ توقيت الصوت لإعادة المحاولة والاستعادة. ينتظر الخادم الصوت المتأخر فترة قصيرة مع مزامنة الفيديو، ويسجل تفاصيل التغطية الصوتية المفقودة. تعرض واجهة ويندوز والمراقبة تفاصيل الأخطاء والأسباب الداخلية مع إخفاء البيانات الحساسة. نُشر التحديث على الخادم فقط حسب طلب المستخدم.

## Validation

- Reproduced 17 completed segments sharing one legacy filename. New naming queued all 17 exactly once and preserved every AAC packet.
- Delayed creation, an active writer, an empty closed file, persisted retry and detailed failure context passed.
- Real FFmpeg late-audio rendering resumed in sync with no decoded silence longer than 100 ms in the test output. Existing timeline, freeze/recovery and AAC continuity checks passed on Windows and Linux.
- Real RTMP original/1080p capture, both-track upload, durable audio recovery and upload fault tests passed.
- Log persistence/retention, redaction, authenticated error transfer, controls, traffic and three-language Windows build checks passed.
- Production HTTPS accepted and returned a 7,253-byte multiline validation diagnostic with secret redaction. Origin and nginx remained active; the configured buffer remained 120 seconds.
- Full authenticated installer download matched 110,365,696 bytes and SHA-256 `e11f419cf1ff89aead1e7b004242f3aff795d51e6b52c2e31c94bdd856962766`. Unauthenticated installer download remained blocked.
- No production capture was started or test media injected during this release validation. External input loss and network outages remain observable failures rather than guarantees of uninterrupted output.
